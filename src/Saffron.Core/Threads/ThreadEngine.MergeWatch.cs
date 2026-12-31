using System.Text.Json;
using Microsoft.Extensions.Logging;
using Saffron.Contracts.Commits;
using Saffron.Contracts.Threads;
using Saffron.Core.Git;
using Saffron.Core.PullRequests;
using Saffron.Core.Storage;

namespace Saffron.Core.Threads;

/// <summary>
/// Feature 0036, AC-11 and AC-12: the merge watch and the removal after the merge. Only threads with "Remove the worktree once merged"
/// on are watched: every 10 minutes while Saffron runs, once soon after start, and when the user opens the thread; for 14 days from the
/// opening. Every check is quiet. A merged pull request's worktree is removed, with its local branch, only when the pull request's head
/// and the branch are at the commit Saffron last pushed and git finds the work tree clean (never forced: infosec M-1); never anything on
/// the remote. Each kept reason is recorded.
/// </summary>
internal sealed partial class ThreadEngine
{
    /// <summary>How often the merge watch checks (AC-11; owner, "Every 10 min while open").</summary>
    internal static readonly TimeSpan MergeInterval = TimeSpan.FromMinutes(10);

    private readonly SemaphoreSlim _mergeRound = new(1, 1);

    public async Task<bool> SetRemoveWhenMergedAsync(ThreadId thread, bool removeOn, CancellationToken cancellationToken)
    {
        if (catalog.Find(thread) is not ThreadEntry entry)
        {
            return false;
        }

        PullRequestRecord? record;
        lock (entry.Gate)
        {
            if (entry.Workspace is not { Kind: WorkspaceKind.Worktree } || entry.PullRequest is { State: not PullRequestStates.Open })
            {
                return false;
            }

            record = entry.PullRequest;
            if (record is null)
            {
                // Before the opening: held for the thread until the opening writes it.
                entry.RemoveWhenMerged = removeOn;
            }
        }

        bool held = record is null || await SavePullRequestAsync(
            entry, stored => stored with { RemoveWhenMerged = removeOn }, before: () => entry.WatchProblem = null).ConfigureAwait(false);
        RemoveSwitchSet(logger, removeOn, held);
        if (held && removeOn && record is not null)
        {
            CheckMergeSoon(entry);
        }

        return held && removeOn;
    }

    /// <summary>The user opened the thread (AC-11): a watched pull request is checked once, quietly, unless a round is under way.</summary>
    private void CheckMergeSoon(ThreadEntry entry, bool waitForRound = false)
    {
        if (!lifecycle.IsReady || !Watched(entry))
        {
            return;
        }

        Track(Task.Run(() => MergeRoundAsync(only: entry, waitForRound, _pullRequestStop.Token), CancellationToken.None));
    }

    private static bool Watched(ThreadEntry entry)
    {
        lock (entry.Gate)
        {
            return !entry.Deleted && entry.PullRequest is { State: PullRequestStates.Open, RemoveWhenMerged: true };
        }
    }

    /// <summary>The watch: a round at once, then one every 10 minutes on the engine's clock, until the engine stops.</summary>
    private async Task WatchMergesAsync(CancellationToken stop)
    {
        try
        {
            while (true)
            {
                try
                {
                    await MergeRoundAsync(only: null, waitForRound: true, stop).ConfigureAwait(false);
                }
#pragma warning disable CA1031 // A round that fails outside its threads' own checks is logged by its type; the watch goes on (review of stream B).
                catch (Exception failure) when (failure is not OperationCanceledException)
#pragma warning restore CA1031
                {
                    string kind = failure.GetType().Name;
                    MergeCheckFailed(logger, 0, kind);
                }

                await Task.Delay(MergeInterval, time, stop).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
            // The engine is stopping.
        }
    }

    /// <summary>
    /// One round (AC-11): each watched thread checked in turn, with one quiet token per repository for the round, dropped at its end.
    /// </summary>
    /// <param name="only">The one thread the user opened; null for every watched thread.</param>
    private async Task MergeRoundAsync(ThreadEntry? only, bool waitForRound, CancellationToken stop)
    {
        if (!await _mergeRound.WaitAsync(waitForRound ? Timeout.InfiniteTimeSpan : TimeSpan.Zero, stop).ConfigureAwait(false))
        {
            return;
        }

        Dictionary<string, TokenChain> chains = new(StringComparer.Ordinal);
        int checkedThreads = 0;
        try
        {
            foreach (ThreadEntry entry in only is null ? catalog.All().ToList() : [only])
            {
                if (!Watched(entry) || PullRequestOf(entry) is not PullRequestRecord record || HostOf(record.Host) is not IPullRequestHost host
                    || RepositoryOf(record) is not PullRequestRepository repository)
                {
                    continue;
                }

                string key = record.Host + "\n" + record.Repository;
                if (!chains.TryGetValue(key, out TokenChain? chain))
                {
                    chain = Tokens.Begin(HelperPlaceOf(entry), repository, quiet: true);
                    chains[key] = chain;
                }

                try
                {
                    await CheckMergeAsync(entry, record, host, repository, chain, stop).ConfigureAwait(false);
                }
#pragma warning disable CA1031 // One thread's failed check never ends the round or the watch (review of stream B): logged by its type, and checked again next round.
                catch (Exception failure) when (failure is not OperationCanceledException || !stop.IsCancellationRequested)
#pragma warning restore CA1031
                {
                    string kind = failure.GetType().Name;
                    MergeCheckFailed(logger, record.Number, kind);
                }

                checkedThreads++;
                if (Signals.AfterMergeLooked is { } looked)
                {
                    await looked().ConfigureAwait(false);
                }
            }
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
            // The engine is stopping: the next start checks again.
        }
        finally
        {
            foreach (TokenChain chain in chains.Values)
            {
                chain.Dispose();
            }

            _mergeRound.Release();
            MergeRound(logger, checkedThreads);
            Signals.MergeRoundEnded?.Invoke();
        }
    }

    private async Task CheckMergeAsync(ThreadEntry entry, PullRequestRecord record, IPullRequestHost host, PullRequestRepository repository, TokenChain chain, CancellationToken stop)
    {
        if (time.GetUtcNow() >= record.WatchUntil)
        {
            await KeepAsync(entry, WorktreeKeptReasons.WatchExpired, PullRequestStates.Kept).ConfigureAwait(false);
            return;
        }

        HostResult<PullRequestStatus> read = await chain.RunAsync(
            (token, inner) => BoundedAsync((_, bound) => host.ReadPullRequestAsync(repository, record.Number, token, bound), inner), stop).ConfigureAwait(false);
        stop.ThrowIfCancellationRequested();
        if (read is not HostSucceeded<PullRequestStatus> { Value: PullRequestStatus status })
        {
            string code = ((HostFailed<PullRequestStatus>)read).Code;
            MergeChecked(logger, record.Number, code);
            using (entry.Enter())
            {
                if (!entry.Deleted && entry.PullRequest is not null)
                {
                    entry.WatchProblem = code;
                    Post(entry, new PullRequestChanged(ViewOf(entry)!));
                }
            }

            return;
        }

        string outcome = status.State.ToString();
        MergeChecked(logger, record.Number, outcome);
        switch (status.State)
        {
            case PullRequestState.Merged when !string.Equals(status.HeadCommit, record.PushedCommit, StringComparison.Ordinal):
                // Infosec over feature 0036, L-3: the pull request's head is not the commit Saffron pushed (a commit added on GitHub, or
                // another head merged): what was merged is not what this worktree holds.
                await KeepAsync(entry, WorktreeKeptReasons.BranchMoved, PullRequestStates.Kept).ConfigureAwait(false);
                break;
            case PullRequestState.Merged:
                await RemoveAfterMergeAsync(entry, stop).ConfigureAwait(false);
                break;
            case PullRequestState.Closed:
                await KeepAsync(entry, WorktreeKeptReasons.ClosedUnmerged, PullRequestStates.Closed).ConfigureAwait(false);
                break;
            default:
                using (entry.Enter())
                {
                    if (!entry.Deleted && entry.PullRequest is not null && entry.WatchProblem is not null)
                    {
                        entry.WatchProblem = null;
                        Post(entry, new PullRequestChanged(ViewOf(entry)!));
                    }
                }

                break;
        }
    }

    /// <summary>
    /// The removal (AC-12): with the push gate and the commit folder held and no turn running (else nothing, and the next check tries
    /// again); the branch at the commit Saffron last pushed; the work tree clean; its <c>HEAD</c> with nothing the branch lacks (feature 0057, AC-3); then git's own clean removal, never forced, branch and
    /// all (infosec over feature 0036, M-1).
    /// </summary>
    private async Task RemoveAfterMergeAsync(ThreadEntry entry, CancellationToken stop)
    {
        SemaphoreSlim gate = entry.PushGate;
        if (!await gate.WaitAsync(0, CancellationToken.None).ConfigureAwait(false))
        {
            return;
        }

        try
        {
            WorkspaceRecord? workspace;
            PullRequestRecord? record;
            lock (entry.Gate)
            {
                workspace = entry.Workspace;
                record = entry.PullRequest;
            }

            if (workspace is not { Kind: WorkspaceKind.Worktree } || record is not { State: PullRequestStates.Open })
            {
                return;
            }

            if (Signals.BeforeMergeRemovalHold is { } window)
            {
                await window().ConfigureAwait(false);
            }

            // The push gate keeps a turn from starting now (PushRunning); one already running is looked for under the hold. A worktree is
            // its one thread's folder: no other thread can be working in it.
            string workTree = PlaceOf(entry)?.WorkTree ?? workspace.WorkingDirectory;
            using CommitFolderHold folderHold = await HoldCommitFolderAsync(workTree, stop).ConfigureAwait(false);
            if (Working(entry))
            {
                return;
            }

            // Feature 0045, AC-5a: never under the user's own shell, and none starts from here until this is over. The last one's end looks again.
            IDisposable? held = Shells.HoldForRemoval(new ThreadId(entry.Id));
            if (held is null)
            {
                if (Signals.AfterMergeFoundShell is { } found)
                {
                    await found().ConfigureAwait(false);
                }

                SetWaitsFor(entry, WhatWorksIn(entry));

                // One that closed before that was shown told nobody to look again.
                held = Shells.HoldForRemoval(new ThreadId(entry.Id));
            }

            using IDisposable? noShell = held;
            if (noShell is null)
            {
                SetWaitsFor(entry, WhatWorksIn(entry));
                return;
            }

            // Nor under anything else that works there, such as a program that left its shell's session. The next round looks again.
            if (ShellHost.IsUsed(workTree))
            {
                SetWaitsFor(entry, MergeWatchStatus.WaitsForProgram);
                return;
            }

            SetWaitsFor(entry, null);

            WorktreeRecord worktree = WorktreeOf(workspace);
            string? tip = await git.BranchTipAsync(worktree, stop).ConfigureAwait(false);
            if (!string.Equals(tip, record.PushedCommit, StringComparison.Ordinal))
            {
                await KeepAsync(entry, WorktreeKeptReasons.BranchMoved, PullRequestStates.Kept).ConfigureAwait(false);
                return;
            }

            WorktreeFacts facts = await git.InspectAsync(worktree, stop).ConfigureAwait(false);
            if (!facts.ChangesChecked || facts.UncommittedChanges > 0)
            {
                string why = facts.SettingsInProject ? WorktreeKeptReasons.SettingsInProject : facts.FiltersReachTree ? WorktreeKeptReasons.FiltersReachTree : WorktreeKeptReasons.WorkTreeChanged;
                await KeepAsync(entry, why, PullRequestStates.Kept).ConfigureAwait(false);
                return;
            }

            // A deletion that began after the checks above settles the worktree as the user chose: nothing is removed here.
            lock (entry.Gate)
            {
                if (entry.Deleted)
                {
                    return;
                }
            }

            if (Signals.BeforeMergeRemovalGit is { } before)
            {
                await before().ConfigureAwait(false);
            }

            // Never a push, a push --delete or any call on the remote. Infosec over feature 0036, M-1: never forced and never a direct
            // deletion either. Git removes the worktree only when it finds it clean itself, whatever changed since the checks above;
            // every refusal keeps everything. The branch goes only at the commit last pushed.
            GitOutcome removed = await git.RemoveCleanAsync(worktree with { BranchTip = record.PushedCommit }, stop).ConfigureAwait(false);
            if (!removed.WorktreeRemoved)
            {
                MergeChecked(logger, record.Number, removed.Code ?? WorktreeKeptReasons.RemovalFailed);
                string reason = removed.Code switch
                {
                    WorktreeCodes.HooksReachTree => WorktreeKeptReasons.HooksReachTree,
                    WorktreeCodes.FiltersReachTree => WorktreeKeptReasons.FiltersReachTree,
                    WorktreeCodes.SettingsInProject => WorktreeKeptReasons.SettingsInProject,
                    WorktreeCodes.HeadElsewhere => WorktreeKeptReasons.HeadElsewhere,
                    _ => WorktreeKeptReasons.RemovalFailed,
                };
                await KeepAsync(entry, reason, PullRequestStates.Kept).ConfigureAwait(false);
                return;
            }

            bool saved = await SavePullRequestAsync(
                entry, stored => stored with { State = PullRequestStates.Removed, ChecksUntil = null }, EventKinds.WorktreeRemovedAfterMerge,
                JsonSerializer.Serialize(new WorktreeRemovedPayload(removed.BranchDeleted), EventJson.Default.WorktreeRemovedPayload),
                before: () => entry.ChecksWait?.Cancel()).ConfigureAwait(false);
            RemovedAfterMerge(logger, record.Number, removed.BranchDeleted, saved);
            using (entry.Enter())
            {
                if (!entry.Deleted)
                {
                    Post(entry, new ComposerChanged(Composer(entry)));
                }
            }

            catalog.RowChanged(entry);
        }
        catch (GitOperationException failure)
        {
            MergeChecked(logger, PullRequestOf(entry)?.Number ?? 0, failure.Code);
            await KeepAsync(entry, WorktreeKeptReasons.RemovalFailed, PullRequestStates.Kept).ConfigureAwait(false);
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>The watch ends keeping everything (AC-11, AC-12): <c>worktree_kept</c> with its reason, and the row's state.</summary>
    private async Task KeepAsync(ThreadEntry entry, string reason, string state)
    {
        bool saved = await SavePullRequestAsync(
            entry, stored => stored with { State = state }, EventKinds.WorktreeKept,
            JsonSerializer.Serialize(new WorktreeKeptPayload(reason), EventJson.Default.WorktreeKeptPayload),
            before: () =>
            {
                entry.KeptReason = reason;
                entry.WatchProblem = null;
            }).ConfigureAwait(false);
        Kept(logger, reason, saved);
    }

    [LoggerMessage(EventId = 1278, Level = LogLevel.Information, Message = "Remove once merged set: {On}, held {Held}")]
    private static partial void RemoveSwitchSet(ILogger logger, bool on, bool held);

    [LoggerMessage(EventId = 1283, Level = LogLevel.Debug, Message = "Merge watch round: {Threads} checked")]
    private static partial void MergeRound(ILogger logger, int threads);

    [LoggerMessage(EventId = 1284, Level = LogLevel.Information, Message = "Merge check for #{Number}: {Outcome}")]
    private static partial void MergeChecked(ILogger logger, int number, string outcome);

    [LoggerMessage(EventId = 1290, Level = LogLevel.Warning, Message = "Merge check for #{Number} failed: {Kind}")]
    private static partial void MergeCheckFailed(ILogger logger, int number, string kind);

    [LoggerMessage(EventId = 1285, Level = LogLevel.Information, Message = "Worktree removed after #{Number} merged: branch deleted {BranchDeleted}, recorded {Recorded}")]
    private static partial void RemovedAfterMerge(ILogger logger, int number, bool branchDeleted, bool recorded);

    [LoggerMessage(EventId = 1286, Level = LogLevel.Information, Message = "Worktree kept: {Reason}, recorded {Recorded}")]
    private static partial void Kept(ILogger logger, string reason, bool recorded);
}
