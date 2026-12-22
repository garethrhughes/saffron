using System.Text.Json;
using System.Threading.Channels;
using Microsoft.Extensions.Logging;
using Saffron.Contracts.Commits;
using Saffron.Contracts.Threads;
using Saffron.Core.PullRequests;
using Saffron.Core.Storage;

namespace Saffron.Core.Threads;

/// <summary>
/// Feature 0036, AC-10: waiting for a pull request's checks. Every 30 seconds on the engine's clock, for at most 60 minutes, with one
/// token for the whole wait. The wait never changes the thread's state; it ends with <c>checks_finished</c> (counts, never a check's
/// name). A wait with time left resumes, quietly, when the engine starts.
/// </summary>
[System.Diagnostics.CodeAnalysis.SuppressMessage(
    "Design", "CA1001:Types that own disposable fields should be disposable",
    Justification = "_mergeRound is a SemaphoreSlim whose wait handle is never asked for, and _pullRequestStop a source with no timer: neither holds anything to free, and the engine lives as long as the app.")]
internal sealed partial class ThreadEngine
{
    /// <summary>How often the checks are read (AC-10).</summary>
    internal static readonly TimeSpan ChecksInterval = TimeSpan.FromSeconds(30);

    /// <summary>The misses in a row, with no token, after which a quiet wait reads at <see cref="MergeInterval"/> instead.</summary>
    private const int QuietMissesBeforeBackOff = 2;

    /// <summary>The longest one wait lasts (AC-10); "Wait again" starts another.</summary>
    internal static readonly TimeSpan ChecksWaitLength = TimeSpan.FromMinutes(60);

    /// <summary>With no check reported this long into a wait, it ends: "No checks reported" (AC-10).</summary>
    internal static readonly TimeSpan NoChecksAfter = TimeSpan.FromMinutes(5);

    private readonly CancellationTokenSource _pullRequestStop = new();
    private readonly Lock _pullRequestWorkGate = new();
    private readonly HashSet<Task> _pullRequestWork = [];

    public async Task<bool> WaitForChecksAgainAsync(ThreadId thread, CancellationToken cancellationToken)
    {
        if (catalog.Find(thread) is not ThreadEntry entry || PullRequestOf(entry) is null)
        {
            return false;
        }

        DateTimeOffset until = time.GetUtcNow() + ChecksWaitLength;
        bool saved = await SavePullRequestAsync(entry, record => record with { ChecksUntil = until }).ConfigureAwait(false);
        if (saved)
        {
            using (entry.Enter())
            {
                entry.Checks = ChecksLine.Waiting;
                Post(entry, new PullRequestChanged(ViewOf(entry)!));
            }

            StartChecksWait(entry, quiet: false);
        }

        return saved;
    }

    /// <summary>
    /// Begins the thread's checks wait, in place of one running (AC-10): its own task, tracked so the engine's stop waits for it.
    /// </summary>
    /// <param name="quiet">A wait the user did not start (a resumed one): the helper and the keychain may not ask.</param>
    private void StartChecksWait(ThreadEntry entry, bool quiet)
    {
        CancellationTokenSource stop;
        lock (entry.Gate)
        {
            if (entry.Deleted || entry.PullRequest is not { ChecksUntil: not null })
            {
                return;
            }

            entry.ChecksWait?.Cancel();
            stop = CancellationTokenSource.CreateLinkedTokenSource(_pullRequestStop.Token);
            entry.ChecksWait = stop;
        }

        Track(Task.Run(() => WaitForChecksAsync(entry, quiet, stop), CancellationToken.None));
    }

    /// <summary>After a token is saved: a wait that ended for want of one, with time left, begins again.</summary>
    private void ResumeChecksIfOwed(ThreadEntry entry)
    {
        bool owed;
        lock (entry.Gate)
        {
            owed = entry.PullRequest is { ChecksUntil: DateTimeOffset until } && until > time.GetUtcNow() && entry.ChecksWait is null;
        }

        if (owed)
        {
            StartChecksWait(entry, quiet: false);
        }
    }

    private async Task WaitForChecksAsync(ThreadEntry entry, bool quiet, CancellationTokenSource stop)
    {
        try
        {
            await WaitForChecksCoreAsync(entry, quiet, stop).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
            // Wait again, a deletion or the engine's stop: the next wait, if any, is already under way.
        }
#pragma warning disable CA1031 // A wait that fails ends, logged by its type; "Wait again" begins another (review of stream B).
        catch (Exception failure) when (failure is not OperationCanceledException || !stop.IsCancellationRequested)
#pragma warning restore CA1031
        {
            string kind = failure.GetType().Name;
            ChecksWaitFailed(logger, kind);
        }
        finally
        {
            lock (entry.Gate)
            {
                if (ReferenceEquals(entry.ChecksWait, stop))
                {
                    entry.ChecksWait = null;
                }
            }

            stop.Dispose();
        }
    }

    private async Task WaitForChecksCoreAsync(ThreadEntry entry, bool quiet, CancellationTokenSource source)
    {
        CancellationToken stop = source.Token;
        if (PullRequestOf(entry) is not { ChecksUntil: DateTimeOffset until } record || HostOf(record.Host) is not IPullRequestHost host
            || RepositoryOf(record) is not PullRequestRepository repository)
        {
            return;
        }

        DateTimeOffset began = time.GetUtcNow();
        long started = time.GetTimestamp();
        ChecksStarted(logger, record.Host, record.Number, quiet);

        // AC-3: one token for the whole wait, dropped when it ends; a quiet wait that found none begins another chain at its next read.
        TokenChain chain = Tokens.Begin(HelperPlaceOf(entry), repository, quiet);
        int missedInARow = 0;
        try
        {
            while (true)
            {
                string commit = PullRequestOf(entry)?.PushedCommit ?? record.PushedCommit;
                HostResult<ChecksReport> read = await chain.RunAsync((token, inner) => BoundedAsync((_, bound) => host.ReadChecksAsync(repository, commit, token, bound), inner), stop)
                    .ConfigureAwait(false);
                stop.ThrowIfCancellationRequested();
                DateTimeOffset now = time.GetUtcNow();
                DateTimeOffset next = now + ChecksInterval;
                if (read is HostSucceeded<ChecksReport> { Value: ChecksReport report })
                {
                    missedInARow = 0;
                    CheckTally tally = CheckTally.Of(report);
                    ChecksReadLog(logger, record.Number, tally.Total, tally.Passed, tally.Failed, tally.Running);
                    if (tally.Finished)
                    {
                        await FinishChecksAsync(entry, tally.Failed > 0 ? ChecksConclusions.Failed : ChecksConclusions.Passed, tally, started).ConfigureAwait(false);
                        return;
                    }

                    if (tally.Total == 0 && now >= began + NoChecksAfter)
                    {
                        await FinishChecksAsync(entry, ChecksConclusions.None, tally, started).ConfigureAwait(false);
                        return;
                    }

                    ShowChecks(entry, tally.Line());
                }
                else
                {
                    HostFailed<ChecksReport> failed = (HostFailed<ChecksReport>)read;
                    ChecksNotRead(logger, failed.Code);
                    bool noToken = failed.Code is PullRequestCodes.NoToken || TokenChain.MovesOn(failed.Code);
                    if (noToken && !quiet)
                    {
                        // The panel asks for a token; the wait keeps its time, and a saved token begins it again. It is no longer the
                        // thread's wait before the line is shown, so a token saved on seeing it finds none running.
                        lock (entry.Gate)
                        {
                            if (ReferenceEquals(entry.ChecksWait, source))
                            {
                                entry.ChecksWait = null;
                            }
                        }

                        ShowChecks(entry, CouldNotCheck(entry, failed.Code));
                        if (Signals.ChecksAskedForToken is { } window)
                        {
                            await window().ConfigureAwait(false);
                        }

                        return;
                    }

                    ShowChecks(entry, CouldNotCheck(entry, failed.Code));
                    if (noToken)
                    {
                        // A quiet wait cannot ask: it reads again with a new chain until its time is up; after its second miss in a row,
                        // at the merge watch's interval rather than every 30 seconds (decided on record, ADR 0076 point 18).
                        chain.Dispose();
                        chain = Tokens.Begin(HelperPlaceOf(entry), repository, quiet);
                        missedInARow++;
                        if (missedInARow >= QuietMissesBeforeBackOff)
                        {
                            next = now + MergeInterval;
                        }
                    }

                    if (failed.RetryAt is DateTimeOffset reset && reset > next)
                    {
                        next = reset;
                    }
                }

                if (now >= until)
                {
                    CheckTally last = CheckTally.Of(new ChecksReport([], MoreThanRead: false));
                    ChecksLine shown;
                    lock (entry.Gate)
                    {
                        shown = entry.Checks;
                    }

                    await FinishChecksAsync(entry, ChecksConclusions.StoppedWaiting, last with { Total = shown.Total, Passed = shown.Passed, Failed = shown.Failed, Running = shown.Running }, started)
                        .ConfigureAwait(false);
                    return;
                }

                DateTimeOffset wake = next < until ? next : until;
                await Task.Delay(wake - now, time, stop).ConfigureAwait(false);
            }
        }
        finally
        {
            chain.Dispose();
        }
    }

    /// <summary>The line for a read that failed (AC-10): the counts last shown, with the code.</summary>
    private static ChecksLine CouldNotCheck(ThreadEntry entry, string code)
    {
        lock (entry.Gate)
        {
            return entry.Checks with { Status = ChecksStatus.CouldNotCheck, Problem = code };
        }
    }

    private void ShowChecks(ThreadEntry entry, ChecksLine line)
    {
        using (entry.Enter())
        {
            if (!entry.Deleted && entry.PullRequest is not null)
            {
                entry.Checks = line;
                Post(entry, new PullRequestChanged(ViewOf(entry)!));
            }
        }

        Signals.ChecksRead?.Invoke();
    }

    /// <summary>The wait's end (AC-10): <c>checks_finished</c> and the row's wait cleared, in one flushed write; the line shown.</summary>
    private async Task FinishChecksAsync(ThreadEntry entry, string conclusion, CheckTally tally, long started)
    {
        long waited = (long)time.GetElapsedTime(started).TotalMilliseconds;
        ChecksFinishedPayload payload = new(conclusion, tally.Total, tally.Passed, tally.Failed, tally.Running, waited);
        ChecksLine line = conclusion switch
        {
            ChecksConclusions.None => new ChecksLine(ChecksStatus.NoChecks, 0, 0, 0, 0, []),
            ChecksConclusions.StoppedWaiting => new ChecksLine(ChecksStatus.StoppedWaiting, tally.Total, tally.Passed, tally.Failed, tally.Running, []),
            _ => tally.Line(),
        };
        await SavePullRequestAsync(
            entry, record => record with { ChecksUntil = null }, EventKinds.ChecksFinished, JsonSerializer.Serialize(payload, EventJson.Default.ChecksFinishedPayload),
            before: () => entry.Checks = line).ConfigureAwait(false);
        ChecksEnded(logger, conclusion, tally.Total, tally.Passed, tally.Failed, waited);
        Signals.ChecksRead?.Invoke();
    }

    /// <summary>
    /// Changes the thread's pull request row, and writes <paramref name="kind"/> with it when given, in one flushed write; then shows the
    /// panel's part and, for a row kind, the event's row. False when the thread has no pull request, is deleted, or the store refused:
    /// memory is then put back.
    /// </summary>
    /// <param name="before">Run under the thread's lock with the change, before the panel's part is drawn.</param>
    private async Task<bool> SavePullRequestAsync(
        ThreadEntry entry, Func<PullRequestRecord, PullRequestRecord> change, string? kind = null, string? payloadJson = null, Action? before = null)
    {
        ValueTask written;
        PullRequestRecord was;
        PullRequestRecord now;
        StoredEvent? stored = null;
        using (entry.Enter())
        {
            if (entry.Deleted || entry.PullRequest is not PullRequestRecord record)
            {
                return false;
            }

            was = record;
            now = change(record);
            entry.PullRequest = now;
            List<WriteOp> ops = [new SetThreadPullRequest(now)];
            if (kind is not null)
            {
                stored = NewEvent(entry, kind, payloadJson!, null);
                ops.Add(new AppendEvent(stored));
            }

            written = Queue(new WriteCommand(ops, Flush: true, entry.Id));
        }

        try
        {
            await written.ConfigureAwait(false);
        }
        catch (Exception failure) when (failure is StoreWriteException or InvalidOperationException or ChannelClosedException)
        {
            PullRequestStoreFailed(logger, (failure as StoreWriteException)?.ResultCode ?? 0);
            lock (entry.Gate)
            {
                if (ReferenceEquals(entry.PullRequest, now))
                {
                    entry.PullRequest = was;
                }
            }

            return false;
        }

        using (entry.Enter())
        {
            if (entry.Deleted)
            {
                return false;
            }

            before?.Invoke();
            if (stored is not null && EventProjection.ToItem(stored) is ThreadItem item)
            {
                PostItem(entry, item);
            }

            Post(entry, new PullRequestChanged(ViewOf(entry)!));
        }

        return true;
    }

    /// <summary>
    /// At load: the thread's pull request row, the line its last wait ended with (from <c>checks_finished</c>; never a check's name), and
    /// why its watch kept everything (from the newest <c>worktree_kept</c>).
    /// </summary>
    private async Task LoadPullRequestAsync(ThreadEntry entry, PullRequestRecord record, CancellationToken cancellationToken)
    {
        entry.PullRequest = record;
        if (record.State == PullRequestStates.Kept)
        {
            IReadOnlyList<StoredEvent> kept = await store.ReadEventsAsync(entry.Id, long.MaxValue, 1, [EventKinds.WorktreeKept], cancellationToken).ConfigureAwait(false);
            entry.KeptReason = kept.Count == 1 ? ReadPayload(kept[0].PayloadJson, EventJson.Default.WorktreeKeptPayload)?.Reason : null;
        }

        if (record.ChecksUntil is null)
        {
            IReadOnlyList<StoredEvent> ended = await store.ReadEventsAsync(entry.Id, long.MaxValue, 1, [EventKinds.ChecksFinished], cancellationToken).ConfigureAwait(false);
            if (ended.Count == 1 && ReadPayload(ended[0].PayloadJson, EventJson.Default.ChecksFinishedPayload) is ChecksFinishedPayload finished)
            {
                ChecksStatus status = finished.Conclusion switch
                {
                    ChecksConclusions.Passed => ChecksStatus.Passed,
                    ChecksConclusions.Failed => ChecksStatus.Failed,
                    ChecksConclusions.None => ChecksStatus.NoChecks,
                    _ => ChecksStatus.StoppedWaiting,
                };
                entry.Checks = new ChecksLine(status, finished.Total, finished.Passed, finished.Failed, finished.Running, []);
            }
        }
    }

    /// <summary>A pull request's background work (a checks wait, the merge watch), tracked so the engine's stop waits for it.</summary>
    private void Track(Task work)
    {
        lock (_pullRequestWorkGate)
        {
            _pullRequestWork.Add(work);
        }

        _ = work.ContinueWith(
            done =>
            {
                lock (_pullRequestWorkGate)
                {
                    _pullRequestWork.Remove(done);
                }
            },
            CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
    }

    /// <summary>
    /// After the engine is ready (AC-10, AC-11): every wait with time left resumes quietly, and the merge watch begins, with one round
    /// at once.
    /// </summary>
    internal void StartPullRequestWork()
    {
        foreach (ThreadEntry entry in catalog.All())
        {
            bool owed;
            lock (entry.Gate)
            {
                owed = entry.PullRequest is { ChecksUntil: DateTimeOffset until, State: not PullRequestStates.Removed } && until > time.GetUtcNow();
            }

            if (owed)
            {
                StartChecksWait(entry, quiet: true);
            }
        }

        Track(Task.Run(() => WatchMergesAsync(_pullRequestStop.Token), CancellationToken.None));
    }

    /// <summary>Stops every wait and the merge watch, and waits for them to end.</summary>
    internal async Task EndPullRequestWorkAsync()
    {
        await _pullRequestStop.CancelAsync().ConfigureAwait(false);
        Task[] running;
        lock (_pullRequestWorkGate)
        {
            running = [.. _pullRequestWork];
        }

        // Each ends at its own cancellation; one that failed (each catches its own, so none should) does not stop the engine's stop.
        foreach (Task work in running)
        {
            try
            {
                await work.ConfigureAwait(false);
            }
#pragma warning disable CA1031 // The engine is stopping: a failed piece of background work is logged by its type, never thrown.
            catch (Exception failure) when (failure is not OperationCanceledException)
#pragma warning restore CA1031
            {
                string kind = failure.GetType().Name;
                ChecksWaitFailed(logger, kind);
            }
            catch (OperationCanceledException)
            {
                // Ended at its cancellation.
            }
        }
    }

    [LoggerMessage(EventId = 1279, Level = LogLevel.Information, Message = "Checks wait started on {Host} #{Number}: quiet {Quiet}")]
    private static partial void ChecksStarted(ILogger logger, string host, int number, bool quiet);

    [LoggerMessage(EventId = 1280, Level = LogLevel.Debug, Message = "Checks read for #{Number}: {Total} total, {Passed} passed, {Failed} failed, {Running} running")]
    private static partial void ChecksReadLog(ILogger logger, int number, int total, int passed, int failed, int running);

    [LoggerMessage(EventId = 1281, Level = LogLevel.Information, Message = "Checks wait ended: {Conclusion}, {Total} total, {Passed} passed, {Failed} failed, {Milliseconds} ms")]
    private static partial void ChecksEnded(ILogger logger, string conclusion, int total, int passed, int failed, long milliseconds);

    [LoggerMessage(EventId = 1282, Level = LogLevel.Warning, Message = "Checks not read: {Code}")]
    private static partial void ChecksNotRead(ILogger logger, string code);

    [LoggerMessage(EventId = 1291, Level = LogLevel.Warning, Message = "Pull request background work failed: {Kind}")]
    private static partial void ChecksWaitFailed(ILogger logger, string kind);

    [LoggerMessage(EventId = 1289, Level = LogLevel.Error, Message = "The thread's pull request could not be stored: {ResultCode}")]
    private static partial void PullRequestStoreFailed(ILogger logger, int resultCode);
}
