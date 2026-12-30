using System.Diagnostics;
using System.Text.Json;
using System.Threading.Channels;
using Microsoft.Extensions.Logging;
using Saffron.Contracts.Threads;
using Saffron.Contracts.Workspace;
using Saffron.Core.Changes;
using Saffron.Core.Git;
using Saffron.Core.Providers;
using Saffron.Core.Storage;

namespace Saffron.Core.Threads;

/// <summary>
/// When a thread's snapshots are taken, and what is recorded of them (feature 0005, sections 5 to 7): the baseline
/// before a thread's first turn, a marker before any later turn when the folder moved, a snapshot after every turn's end,
/// and at start the one a quit or a crash left untaken. One at a time per thread, behind <see cref="ThreadEntry.SnapshotGate"/>.
/// A snapshot never changes a turn (AC-7): a failure is a <c>snapshot</c> event with a code, a flag on the thread and a
/// log line, and the turn goes on.
/// </summary>
internal sealed partial class ThreadEngine
{
    private readonly List<CatchUp> _catchUps = [];

    private enum SnapshotMoment { BeforeTurn, AfterTurn }

    private enum SnapshotResult { Skipped, Written, NotNeeded, Failed }

    /// <summary>A thread whose newest turn ended with no snapshot attempt after it (section 6.1, the fourth moment).</summary>
    private sealed record CatchUp(ThreadEntry Entry, string? StepExecutionId, TaskCompletionSource Tail);

    /// <summary>Null for a thread that takes no snapshot: the Scratchpad, a folder that is not a repository (AC-9).</summary>
    private SnapshotPlace? PlaceOf(ThreadEntry entry) => SnapshotPlaces.For(paths, entry.Workspace);

    /// <summary>
    /// At load: the thread's rows, whether its last attempt failed, and whether its newest turn's end still has no
    /// attempt after it, in which case the snapshot is owed and the thread's next turn waits for it.
    /// </summary>
    private async Task LoadSnapshotsAsync(ThreadEntry entry, CancellationToken cancellationToken)
    {
        if (PlaceOf(entry) is null)
        {
            return;
        }

        entry.Snapshots.AddRange(await store.ReadSnapshotsAsync(entry.Id, cancellationToken).ConfigureAwait(false));
        IReadOnlyList<StoredEvent> attempts = await store.ReadEventsAsync(entry.Id, long.MaxValue, 1, [EventKinds.Snapshot], cancellationToken).ConfigureAwait(false);
        IReadOnlyList<StoredEvent> ends = await store.ReadEventsAsync(entry.Id, long.MaxValue, 1, [EventKinds.StepFinished], cancellationToken).ConfigureAwait(false);
        if (attempts.Count > 0 && ReadPayload(attempts[0].PayloadJson, EventJson.Default.SnapshotPayload) is { Outcome: SnapshotOutcomes.Failed })
        {
            entry.SnapshotGap = true;
            entry.ChangesNotRecorded = true;
        }

        if (ends.Count > 0 && (attempts.Count == 0 || attempts[0].Seq < ends[0].Seq))
        {
            // The turn the snapshot brackets: a recovered turn's end carries no step when no message was in flight.
            IReadOnlyList<StoredEvent> steps = await store.ReadEventsAsync(entry.Id, long.MaxValue, 1, [EventKinds.StepStarted], cancellationToken).ConfigureAwait(false);
            TaskCompletionSource tail = new(TaskCreationOptions.RunContinuationsAsynchronously);
            entry.SnapshotTail = tail.Task;
            entry.WorkedSinceSnapshot = true;
            _catchUps.Add(new CatchUp(entry, ends[0].StepExecutionId ?? (steps.Count == 0 ? null : steps[0].StepExecutionId), tail));
        }
    }

    /// <summary>
    /// After the engine is ready, off every caller's thread: the snapshots owed from the last run, one thread at a time.
    /// Before each, the provider tidies what a cut-short turn's runtime left in the folder (section 6.2, D-12), so it is
    /// not recorded as a change.
    /// </summary>
    public async Task CatchUpSnapshotsAsync()
    {
        int written = 0;
        int failures = 0;
        try
        {
            foreach (CatchUp owed in _catchUps)
            {
                try
                {
                    SnapshotResult result = lifecycle.IsReady ? await CatchUpAsync(owed).ConfigureAwait(false) : SnapshotResult.Skipped;
                    written += result == SnapshotResult.Written ? 1 : 0;
                    failures += result == SnapshotResult.Failed ? 1 : 0;
                }
                catch (OperationCanceledException)
                {
                    // The thread was deleted or the app is leaving: the next start looks again.
                }
#pragma warning disable CA1031 // Review R8: whatever one thread's catch-up throws, the threads after it are still caught up; the next start looks at this one again.
                catch (Exception)
#pragma warning restore CA1031
                {
                    failures++;
                    using IDisposable? scope = logger.BeginScope(SnapshotScope(owed.Entry.Id, owed.StepExecutionId));
                    SnapshotNotWritten(logger, SnapshotKinds.AfterTurn, SnapshotCodes.GitFailed);
                }
                finally
                {
                    owed.Tail.TrySetResult();
                }
            }
        }
        finally
        {
            // Whatever ended the loop, no thread keeps a tail nobody completes: its next turn, and a clean quit, wait on it.
            foreach (CatchUp owed in _catchUps)
            {
                owed.Tail.TrySetResult();
            }

            _catchUps.Clear();
        }

        if (written + failures > 0)
        {
            SnapshotsCaughtUp(logger, written, failures);
        }
    }

    private Task<SnapshotResult> CatchUpAsync(CatchUp owed)
    {
        ThreadEntry entry = owed.Entry;
        if (PlaceOf(entry) is not SnapshotPlace place || entry.Workspace is not WorkspaceRecord workspace)
        {
            return Task.FromResult(SnapshotResult.Skipped);
        }

        CancellationToken stop;
        string? session;
        using (entry.Enter())
        {
            stop = entry.SnapshotStop.Token;
            session = entry.Session;
        }

        SessionDataRef data = new(session, workspace.WorkingDirectory, paths.ProviderStateDirectory(entry.ProviderId, entry.Id), entry.Id, workspace.Kind == WorkspaceKind.Checkout);
        return SnapshotAsync(entry, place, SnapshotMoment.AfterTurn, owed.StepExecutionId, stop, token => TidyQuietlyAsync(entry, data, token));
    }

    /// <summary>The tidy-up is the provider's own; whatever it throws, the snapshot is still taken.</summary>
    private async Task TidyQuietlyAsync(ThreadEntry entry, SessionDataRef data, CancellationToken cancellationToken)
    {
        if (entry.ProviderId != provider.Id.Value)
        {
            return;
        }

        try
        {
            await provider.TidyAsync(data, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
#pragma warning disable CA1031 // Whatever an adapter throws while tidying, the outcome is the same: the folder is recorded as it is.
        catch (Exception failure)
#pragma warning restore CA1031
        {
            AdapterThrew(logger, failure.GetType().Name);
        }
    }

    /// <summary>
    /// Before a turn is handed its folder (section 6.1): the turn waits for the snapshot the turn before left running,
    /// then for its own. Stopping the turn ends the wait and kills git; the turn then ends as stopped.
    /// </summary>
    /// <returns>What the turn's own attempt came to (feature 0016, section 7: <c>thread.diff</c> is given only from a snapshot of this step's start); Skipped where none is taken.</returns>
    private async Task<SnapshotResult> SnapshotBeforeTurnAsync(ThreadEntry entry, ActiveTurn turn, string stepExecutionId)
    {
        if (PlaceOf(entry) is not SnapshotPlace place)
        {
            return SnapshotResult.Skipped;
        }

        Task tail;
        using (entry.Enter())
        {
            tail = entry.SnapshotTail;
        }

        await new Hosting.SignalledAwait(tail.WaitAsync(turn.Token), Signals.OwedSnapshotAwaited);
        await WaitForCommitInFolderAsync(place.WorkTree, turn.Token).ConfigureAwait(false);
        Task<SnapshotResult> taking = SnapshotAsync(entry, place, SnapshotMoment.BeforeTurn, stepExecutionId, turn.Token);
        await new Hosting.SignalledAwait(taking, Signals.BeforeTurnSnapshotAwaited);
        return await taking.ConfigureAwait(false);
    }

    /// <summary>
    /// Under the thread's lock, where a turn is taken off its thread: the snapshot of the turn's end is owed from this
    /// moment, so a Send that comes at once finds it and waits. Not owed when the thread is being deleted or the app is
    /// leaving; the next start catches the second up.
    /// </summary>
    private void OweAfterTurnSnapshot(ThreadEntry entry, ActiveTurn turn)
    {
        if (entry.Deleted || !lifecycle.IsReady || PlaceOf(entry) is null)
        {
            return;
        }

        // A turn whose end is made twice (issue #67) owes one: what waits for the first is told.
        turn.AfterTurn ??= new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        entry.SnapshotTail = turn.AfterTurn.Task;
    }

    /// <summary>
    /// After the turn's end is committed (section 6.3), and waited for by nobody but the thread's next turn. When the end
    /// could not be written nothing is taken: the store still says working, and the next start recovers and catches up.
    /// </summary>
    private void StartAfterTurnSnapshot(ThreadEntry entry, ActiveTurn turn, string stepExecutionId)
    {
        if (turn.AfterTurn is not TaskCompletionSource tail)
        {
            return;
        }

        if (!turn.EndCommitted || PlaceOf(entry) is not SnapshotPlace place)
        {
            tail.TrySetResult();
            return;
        }

        _ = Task.Run(
            async () =>
            {
                try
                {
                    CancellationToken stop;
                    using (entry.Enter())
                    {
                        stop = entry.SnapshotStop.Token;
                    }

                    if (lifecycle.IsReady)
                    {
                        await SnapshotAsync(entry, place, SnapshotMoment.AfterTurn, stepExecutionId, stop).ConfigureAwait(false);
                    }
                }
                catch (OperationCanceledException)
                {
                    // Deleted, or the app is leaving: no event is written for a cancelled attempt.
                }
                finally
                {
                    tail.TrySetResult();
                }
            },
            CancellationToken.None);
    }

    /// <summary>
    /// At a clean quit, after every turn is paused (section 6.1): a snapshot that is running is given
    /// <see cref="ChangesOptions.QuitGrace"/>, then killed. What is then still owed is caught up at the next start.
    /// </summary>
    public async Task EndSnapshotsAsync()
    {
        List<Task> running = [];
        foreach (ThreadEntry entry in catalog.All())
        {
            using (entry.Enter())
            {
                if (!entry.SnapshotTail.IsCompleted)
                {
                    running.Add(entry.SnapshotTail);
                }
            }
        }

        if (running.Count == 0)
        {
            return;
        }

        Task all = Task.WhenAll(running);
        try
        {
            await all.WaitAsync(changes.QuitGrace, time).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            foreach (ThreadEntry entry in catalog.All())
            {
                CancellationTokenSource stop;
                using (entry.Enter())
                {
                    stop = entry.SnapshotStop;
                }

                await stop.CancelAsync().ConfigureAwait(false);
            }

            await all.ConfigureAwait(false);
        }
    }

    /// <summary>
    /// One attempt, behind the thread's gate. Throws only <see cref="OperationCanceledException"/>, and only when
    /// <paramref name="cancellationToken"/> is cancelled.
    /// </summary>
    /// <param name="prepare">Run behind the gate before the capture: the provider's tidy-up at a catch-up.</param>
    private async Task<SnapshotResult> SnapshotAsync(
        ThreadEntry entry, SnapshotPlace place, SnapshotMoment moment, string? stepExecutionId, CancellationToken cancellationToken,
        Func<CancellationToken, Task>? prepare = null)
    {
        using IDisposable? scope = logger.BeginScope(SnapshotScope(entry.Id, stepExecutionId));
        await entry.SnapshotGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            string kind;
            SnapshotRecord[] rows;
            bool gapPending;
            WorkspaceRecord? workspace;
            using (entry.Enter())
            {
                if (entry.Deleted)
                {
                    return SnapshotResult.Skipped;
                }

                workspace = entry.Workspace;
                rows = [.. entry.Snapshots];
                gapPending = entry.SnapshotGap;
                kind = (moment, rows.Length, entry.AwaitsBaseline) switch
                {
                    (SnapshotMoment.BeforeTurn, 0, true) => SnapshotKinds.Baseline,
                    (_, 0, _) => SnapshotKinds.LateBaseline,
                    (SnapshotMoment.BeforeTurn, _, _) => SnapshotKinds.BeforeTurn,
                    _ => SnapshotKinds.AfterTurn,
                };
                entry.AwaitsBaseline = false;
                entry.Recording = true;
            }

            entry.ChangeTicks.Publish(true);
            SnapshotResult result = SnapshotResult.Skipped;
            try
            {
                if (prepare is not null)
                {
                    await prepare(cancellationToken).ConfigureAwait(false);
                }

                // ADR 0063, point 9: a hooks folder inside the work tree, as the thread starts, before any turn could write it.
                string? hooks = kind == SnapshotKinds.Baseline && workspace is { GitDirectory: not null, CommonDirectory: not null }
                    ? (await git.ReadHooksAsync(CommitPlaceOf(workspace, place), cancellationToken).ConfigureAwait(false)).Fingerprint
                    : null;
                TimeSpan budget = kind == SnapshotKinds.Baseline ? changes.BaselineBudget
                    : moment == SnapshotMoment.BeforeTurn ? changes.BeforeTurnBudget
                    : changes.AfterTurnBudget;
                long started = Stopwatch.GetTimestamp();
                SnapshotAttempt attempt = await recorder.TakeAsync(place, kind, rows, gapPending, budget, cancellationToken).ConfigureAwait(false);
                result = attempt switch
                {
                    SnapshotTaken taken => await RecordSnapshotAsync(entry, taken, stepExecutionId, started, hooks).ConfigureAwait(false),
                    SnapshotFailed failed => await RecordSnapshotFailureAsync(entry, failed.Kind, failed.Code, stepExecutionId).ConfigureAwait(false),
                    _ => SnapshotResult.NotNeeded,
                };
                return result;
            }
            finally
            {
                using (entry.Enter())
                {
                    entry.Recording = false;

                    // Not written: the next one has what the thread did meanwhile. One that wasn't needed is taken before a step, which sets it again at once.
                    entry.WorkedSinceSnapshot &= result != SnapshotResult.Written;
                }

                entry.ChangeTicks.Publish(true);
            }
        }
        finally
        {
            entry.SnapshotGate.Release();
        }
    }

    /// <summary>The correlation fields of a snapshot's log lines (review R12): the thread, and the turn it brackets when there is one.</summary>
    private static Dictionary<string, object> SnapshotScope(string threadId, string? stepExecutionId)
    {
        Dictionary<string, object> fields = new(StringComparer.Ordinal) { ["threadId"] = threadId };
        if (stepExecutionId is not null)
        {
            fields["stepExecutionId"] = stepExecutionId;
        }

        return fields;
    }

    /// <summary>Section 6.3: the row and its <c>snapshot</c> event in one flushed command. Git's ref is already written.</summary>
    private async Task<SnapshotResult> RecordSnapshotAsync(ThreadEntry entry, SnapshotTaken taken, string? stepExecutionId, long started, string? hooks = null)
    {
        SnapshotSkips skips = taken.Capture.Skips;
        SnapshotRecord row;
        ValueTask written;
        using (entry.Enter())
        {
            if (entry.Deleted)
            {
                return SnapshotResult.Skipped;
            }

            SnapshotPayload payload = new(
                taken.Kind, SnapshotOutcomes.Written, taken.N, taken.Commit, taken.Changed, Code: null, taken.Gap ? true : null,
                Count(skips.TooLarge), Count(skips.Nested), Count(skips.Other), hooks);
            StoredEvent stored = NewEvent(entry, EventKinds.Snapshot, JsonSerializer.Serialize(payload, EventJson.Default.SnapshotPayload), stepExecutionId);
            row = new SnapshotRecord(entry.Id, taken.N, taken.Kind, taken.Commit, taken.Capture.Tree, taken.Capture.Head, stepExecutionId, stored.Seq, taken.Gap, skips, taken.At)
            {
                HoldsUnseen = taken.Capture.HoldsUnseen,
                OwnWork = entry.WorkedSinceSnapshot,
            };
            entry.Snapshots.Add(row);
            written = Queue(new WriteCommand([new AppendEvent(stored), new InsertSnapshot(row)], Flush: true));
        }

        try
        {
            await written.ConfigureAwait(false);
        }
        catch (Exception failure) when (failure is StoreWriteException or InvalidOperationException or ChannelClosedException)
        {
            // The ref has no row: the next write finds it there, prunes it and takes its number (section 3.4, step 10).
            using (entry.Enter())
            {
                entry.Snapshots.Remove(row);
            }

            return await RecordSnapshotFailureAsync(entry, taken.Kind, SnapshotCodes.StoreWriteFailed, stepExecutionId).ConfigureAwait(false);
        }

        using (entry.Enter())
        {
            entry.SnapshotGap = false;
            if (entry.ChangesNotRecorded)
            {
                entry.ChangesNotRecorded = false;
                Post(entry, new ChangesRecordingChanged(NotRecorded: false));
            }
        }

        long milliseconds = (long)Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        SnapshotWritten(logger, taken.Kind, taken.N, taken.Changed ?? false, taken.Gap, skips.TooLarge, skips.Nested, skips.Other, milliseconds);
        return SnapshotResult.Written;

        static int? Count(int skipped) => skipped == 0 ? null : skipped;
    }

    /// <summary>Section 6.3: a <c>snapshot</c> event with the code, the thread's flag, and the log line. Never a path or git's words.</summary>
    private async Task<SnapshotResult> RecordSnapshotFailureAsync(ThreadEntry entry, string kind, string code, string? stepExecutionId)
    {
        ValueTask written;
        using (entry.Enter())
        {
            if (entry.Deleted)
            {
                return SnapshotResult.Skipped;
            }

            SnapshotPayload payload = new(kind, SnapshotOutcomes.Failed, Code: code);
            StoredEvent stored = NewEvent(entry, EventKinds.Snapshot, JsonSerializer.Serialize(payload, EventJson.Default.SnapshotPayload), stepExecutionId);
            entry.SnapshotGap = true;
            if (!entry.ChangesNotRecorded)
            {
                entry.ChangesNotRecorded = true;
                Post(entry, new ChangesRecordingChanged(NotRecorded: true));
            }

            // DQ-75: the end of a turn whose changes weren't recorded is a row of the transcript.
            if (EventProjection.NotRecordedOf(stored) is ChangesNotRecordedItem notRecorded)
            {
                Post(entry, new ItemsAppended([notRecorded]));
            }

            written = Queue(new WriteCommand([new AppendEvent(stored)], Flush: true));
        }

        SnapshotNotWritten(logger, kind, code);
        try
        {
            await written.ConfigureAwait(false);
        }
        catch (Exception failure) when (failure is StoreWriteException or InvalidOperationException or ChannelClosedException)
        {
            StoreWriteFailed(logger, (failure as StoreWriteException)?.ResultCode ?? 0);
        }

        return SnapshotResult.Failed;
    }

    // Section 12: counts, codes, kinds and milliseconds. Never a path, a file name, a branch, a ref, a commit or tree id, or git's words.
    [LoggerMessage(EventId = 1068, Level = LogLevel.Information, Message = "Snapshot written: {Kind}, n {N}, changed {Changed}, gap {Gap}, skipped {TooLarge} too large, {Nested} nested, {Other} other, {Milliseconds} ms")]
    private static partial void SnapshotWritten(ILogger logger, string kind, int n, bool changed, bool gap, int tooLarge, int nested, int other, long milliseconds);

    [LoggerMessage(EventId = 1069, Level = LogLevel.Warning, Message = "Snapshot not written: {Kind}, code {Code}")]
    private static partial void SnapshotNotWritten(ILogger logger, string kind, string code);

    [LoggerMessage(EventId = 1070, Level = LogLevel.Information, Message = "Snapshots caught up at start: {Count}, failures {Failures}")]
    private static partial void SnapshotsCaughtUp(ILogger logger, int count, int failures);
}
