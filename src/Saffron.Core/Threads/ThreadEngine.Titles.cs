using Microsoft.Extensions.Logging;
using Saffron.Contracts.Threads;
using Saffron.Core.Bridge;
using Saffron.Core.Diagnostics;
using Saffron.Core.Providers;
using Saffron.Core.Storage;

namespace Saffron.Core.Threads;

/// <summary>
/// A thread's title (feature 0029, ADR 0070): a new thread starts with the first line of its task, and straight after, in the
/// background, its provider is asked once for a title of a few words through <see cref="IProvider.TitleAsync"/>. A usable answer
/// replaces the first-line title in the store, the side panel and the header; any failure, a timeout, a cancel or an answer with
/// nothing usable in it leaves the first-line title and shows the user nothing. The call runs in a folder of its own, removed
/// after it with every file the provider's runtime kept for it. Deleting the thread and quitting stop it and wait for it. Logs an
/// outcome code and a duration only: never the task, the answer or the title.
/// </summary>
internal sealed partial class ThreadEngine
{
    /// <summary>The longest a title call may take before it is given up (AC-5).</summary>
    public static readonly TimeSpan TitlePatience = TimeSpan.FromSeconds(20);

    /// <summary>
    /// Starts the thread's title call, once, as the thread is made (AC-1, AC-2). The call is recorded on the thread before it
    /// runs, so deletion and quit always find it. The caller runs this before it queues the thread's first turn: deletion and
    /// quit find a thread's call through the thread, so it must be recorded by the time either can reach the thread.
    /// </summary>
    /// <param name="approval">The check the thread was started on: the call runs the same pin, with the same allowance.</param>
    private void StartNaming(ThreadEntry entry, string task, RuntimeApproval approval)
    {
        Signals.NamingStarting?.Invoke();
        CancellationTokenSource stop = new();
        TaskCompletionSource<bool> recorded = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Task done = Task.Run(
            async () =>
            {
                try
                {
                    if (await recorded.Task.ConfigureAwait(false))
                    {
                        await NameAsync(entry, task, approval, stop.Token).ConfigureAwait(false);
                    }
                }
                finally
                {
                    // Marked ended under the thread's lock, where it is stopped, so nothing cancels the source once it is disposed.
                    using (entry.Enter())
                    {
                        entry.Naming = entry.Naming! with { Ended = true };
                    }

                    stop.Dispose();
                }
            },
            CancellationToken.None);
        bool ready;
        using (entry.Enter())
        {
            entry.Naming = new TitleCall(stop, done);

            // Infosec L-1: quit marks the engine stopped and then stops each thread's call under this lock. Read here, after the
            // call is recorded, either quit's stop finds the call or the call sees quit and never runs. A thread already marked
            // deleted is not named either (infosec re-check, 2026-12-21).
            ready = lifecycle.IsReady && !entry.Deleted;
        }

        recorded.SetResult(ready);
    }

    /// <summary>Stops the thread's title call, if it has one, and waits until it is over and its folders are gone (AC-5).</summary>
    private static async Task StopNamingAsync(ThreadEntry entry)
    {
        Task done;
        Task cancelling = Task.CompletedTask;
        using (entry.Enter())
        {
            if (entry.Naming is not TitleCall call)
            {
                return;
            }

            done = call.Done;
            if (!call.Ended)
            {
                // Its callbacks run on another thread, not under this lock.
                cancelling = call.Stop.CancelAsync();
            }
        }

        await cancelling.ConfigureAwait(false);
        await done.ConfigureAwait(false);
    }

    /// <summary>The call, its outcome and the clean-up. Never throws: whatever goes wrong leaves the first-line title.</summary>
    private async Task NameAsync(ThreadEntry entry, string task, RuntimeApproval approval, CancellationToken stopped)
    {
        long started = time.GetTimestamp();
        string outcome = TitleOutcomes.Failed;
        string code = TitleOutcomes.NoCode;
        string key = Guid.NewGuid().ToString("N");
        string folder = paths.ScratchDirectory(key);
        string state = paths.ProviderStateDirectory(provider.Id.Value, key);
        bool called = false;
        using CancellationTokenSource patience = new(TitlePatience, time);
        using CancellationTokenSource linked = CancellationTokenSource.CreateLinkedTokenSource(stopped, patience.Token);
        try
        {
            TitleRequest request = new()
            {
                Message = ThreadTitles.Message(task),
                WorkingDirectory = folder,
                ProviderStateDirectory = state,
                Credential = settings.Credential,
                Runtime = approval.Pin,
                RuntimeUntestedAllowed = approval.UntestedAllowed,
                Timeouts = new TurnTimeouts(TitlePatience, TitlePatience),
            };
            called = true;
            TitleReply? reply = await provider.TitleAsync(request, new TitleHost(this, entry), linked.Token).ConfigureAwait(false);
            // A provider with no such operation made nothing to remove.
            called = reply is not null;
            (outcome, code) = await OutcomeAsync(entry, reply, stopped, patience.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (stopped.IsCancellationRequested)
        {
            outcome = TitleOutcomes.Cancelled;
        }
        catch (OperationCanceledException) when (patience.IsCancellationRequested)
        {
            outcome = TitleOutcomes.TimedOut;
        }
#pragma warning disable CA1031 // A background call that fails in any way leaves the first-line title; nothing is shown, and the kind is logged.
        catch (Exception failure)
#pragma warning restore CA1031
        {
            (outcome, code) = (TitleOutcomes.Failed, failure.GetType().Name);
        }
        finally
        {
            if (called)
            {
                // The call keeps nothing: what the runtime kept of it (a copy of the task) and its folder go now. Left behind by a
                // crash, both are swept at the next start as folders of no thread.
                await RemoveProviderFilesAsync(key, provider.Id.Value, session: null, folder).ConfigureAwait(false);
                TryDelete(folder);
            }

            long milliseconds = (long)time.GetElapsedTime(started).TotalMilliseconds;
            TitleCallEnded(logger, entry.Id, outcome, code, milliseconds);
            Signals.TitleSettled?.Invoke();
        }
    }

    /// <summary>
    /// What the reply comes to: an answer that came back after the call was stopped or ran out of time is not used, nor one with
    /// nothing usable in it (AC-4, AC-5); otherwise the title is applied. Stopped and timed out are read before the provider's
    /// failure code, so the log names a stopped call <c>cancelled</c> and a timed-out one <c>timed_out</c> (reviewer re-check,
    /// 2026-12-21).
    /// </summary>
    private async Task<(string Outcome, string Code)> OutcomeAsync(ThreadEntry entry, TitleReply? reply, CancellationToken stopped, CancellationToken patience)
    {
        if (reply is null)
        {
            return (TitleOutcomes.Unsupported, TitleOutcomes.NoCode);
        }

        if (Ended(stopped, patience) is string ended)
        {
            return (ended, TitleOutcomes.NoCode);
        }

        if (reply.FailureCode is string failed)
        {
            return (TitleOutcomes.Failed, failed);
        }

        if (ThreadTitles.Cleaned(reply.Text) is not string title)
        {
            return (TitleOutcomes.Empty, TitleOutcomes.NoCode);
        }

        return (await ApplyTitleAsync(entry, title, stopped, patience).ConfigureAwait(false), TitleOutcomes.NoCode);
    }

    /// <summary>The outcome of a call that was stopped or ran out of time, or null while it was neither.</summary>
    private static string? Ended(CancellationToken stopped, CancellationToken patience) =>
        stopped.IsCancellationRequested ? TitleOutcomes.Cancelled
        : patience.IsCancellationRequested ? TitleOutcomes.TimedOut
        : null;

    /// <summary>
    /// The title, stored and shown at once (AC-2). Nothing changes for a thread already deleted, or for a call stopped or out of
    /// time by the moment the thread's lock is taken (AC-5): deletion and quit stop the call under that lock, so a stop that
    /// lands after the check in <see cref="OutcomeAsync"/> is still seen here (reviewer re-check, 2026-12-21).
    /// </summary>
    private async Task<string> ApplyTitleAsync(ThreadEntry entry, string title, CancellationToken stopped, CancellationToken patience)
    {
        ValueTask written;
        using (entry.Enter())
        {
            // Saffron has no rename yet (AC-6): the first-line title is the only one a call may replace.
            if (entry.Deleted)
            {
                return TitleOutcomes.Gone;
            }

            if (Ended(stopped, patience) is string ended)
            {
                return ended;
            }

            // Infosec over stream C, L-1: an answer that is the first line again is still task text, so the thread keeps its
            // first-line title and its source, and no notification carries it.
            if (IsFirstLine(entry.Title, title))
            {
                return TitleOutcomes.FirstLine;
            }

            entry.Title = title;
            entry.TitleSource = ThreadTitleSource.Named;
            Post(entry, new HeaderChanged(Header(entry)));
            written = Queue(new WriteCommand([new SetThreadTitle(entry.Id, title)], Flush: true));
        }

        // Shown before the write completes: if it fails, this session shows the new title and the first-line title returns
        // after a restart. Cosmetic, accepted on record (brief 0029, re-check of 2026-12-21, item 7).
        catalog.TitleChanged(entry);
        await written.ConfigureAwait(false);
        return TitleOutcomes.Named;
    }

    /// <summary>The model's title is the first-line title again: ignoring case, the space around it, and what cleaning takes off both.</summary>
    private static bool IsFirstLine(string firstLine, string title) =>
        string.Equals(firstLine.Trim(), title.Trim(), StringComparison.OrdinalIgnoreCase)
        || string.Equals(ThreadTitles.Cleaned(firstLine), title.Trim(), StringComparison.OrdinalIgnoreCase);

    /// <summary>The title call's host: the credential as a turn reads it, its process recorded against the thread, no bridge and every tool refused.</summary>
    private sealed class TitleHost(ThreadEngine engine, ThreadEntry entry) : ITurnHost
    {
        public ValueTask<Secrets.SecretReadResult> ReadCredentialAsync(CredentialKind kind, CancellationToken cancellationToken) => engine.ReadCredentialAsync(kind, cancellationToken);

        public ValueTask<PermissionDecision> RequestPermissionAsync(PermissionRequest request, CancellationToken cancellationToken) =>
            ValueTask.FromResult<PermissionDecision>(new PermissionDenied("No tool is given to the title call."));

        public BridgeRun OpenBridge(RunId run, IBridgeHandler handler) => throw new InvalidOperationException("The title call has no bridge.");

        public ValueTask NoteProcessAsync(ProcessMark mark, CancellationToken cancellationToken) => engine.NoteProcessAsync(entry, mark);

        public ValueTask ForgetProcessAsync(RunId run, CancellationToken cancellationToken) => engine.ForgetProcessAsync(entry, run);
    }

    /// <summary>How a title call ended, for the log: a closed set.</summary>
    private static class TitleOutcomes
    {
        public const string FirstLine = "first_line";
        public const string Named = "named";
        public const string Unsupported = "unsupported";
        public const string Failed = "failed";
        public const string Empty = "empty";
        public const string TimedOut = "timed_out";
        public const string Cancelled = "cancelled";
        public const string Gone = "thread_gone";
        public const string NoCode = "none";
    }

    // AC-7: an outcome, the provider's machine code and a duration. Never the task, the answer or the title.
    [LoggerMessage(EventId = 1249, Level = LogLevel.Information, Message = "Thread title call ended: {Outcome}, code {Code}, {Milliseconds} ms, thread {ThreadId}")]
    private static partial void TitleCallEnded(ILogger logger, string threadId, string outcome, string code, long milliseconds);
}
