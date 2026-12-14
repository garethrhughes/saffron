using System.Globalization;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Saffron.Contracts.Changes;
using Saffron.Contracts.Commits;
using Saffron.Contracts.Threads;
using Saffron.Core.Changes;
using Saffron.Core.Commits;
using Saffron.Core.Git;
using Saffron.Core.Storage;

namespace Saffron.Core.Threads;

/// <summary>
/// A thread's commit (feature 0020; ADR 0063, point 2; ADR 0052). What it would commit is what the thread changed: from its first
/// snapshot, or the tree of its last commit, to the folder as it is now, captured into the thread's own store. The project's
/// review rule is checked for that very tree. The commit is Saffron's git, with the user's identity, hooks and signing, behind the
/// thread's snapshot gate, so no turn's snapshot (and so no turn) starts while it runs. Logs codes and counts only: never the
/// message, a path, a branch or git's words.
/// </summary>
internal sealed partial class ThreadEngine : ICommitService
{
    /// <summary>One page of the events a commit's check reads.</summary>
    private const int CommitEventPage = 500;

    private const int ShortCommitLength = 7;

    /// <summary>The project review rules, for the commit's check. Null: no rule service, and no rule is met.</summary>
    public ReviewRuleService? ReviewRules { get; init; }

    private static readonly IReadOnlyList<string> CommitEventKinds =
        [EventKinds.StepStarted, EventKinds.StepFinished, EventKinds.Snapshot, EventKinds.CommitMade];

    public async Task<CommitState> ReadStateAsync(ThreadId thread, CancellationToken cancellationToken)
    {
        if (catalog.Find(thread) is not ThreadEntry entry)
        {
            return CommitState.Without(thread, CommitUnavailable.NotFound);
        }

        Looked looked = await LookAsync(entry, cancellationToken).ConfigureAwait(false);
        if (looked.Unavailable != CommitUnavailable.None)
        {
            return CommitState.Without(thread, looked.Unavailable, looked.History?.LastCommit);
        }

        await entry.SnapshotGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            Prepared prepared = await PrepareAsync(entry, looked, cancellationToken).ConfigureAwait(false);
            return prepared.State;
        }
        finally
        {
            entry.SnapshotGate.Release();
        }
    }

    public Task<CommitResult> CommitAsync(CommitRequest request, CancellationToken cancellationToken) => CommitCoreAsync(request, waived: false, cancellationToken);

    public Task<CommitResult> CommitWithoutReviewAsync(CommitRequest request, CancellationToken cancellationToken) => CommitCoreAsync(request, waived: true, cancellationToken);

    private async Task<CommitResult> CommitCoreAsync(CommitRequest request, bool waived, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        string message = Normalised(request.Message ?? string.Empty);
        if (message.Length == 0)
        {
            return Refused(CommitRefusal.EmptyMessage);
        }

        if (message.Length > CommitRequest.MostMessageCharacters)
        {
            return Refused(CommitRefusal.MessageTooLong);
        }

        if (catalog.Find(request.Thread) is not ThreadEntry entry)
        {
            return new CommitRefused(CommitRefusal.Unavailable, Unavailable: CommitUnavailable.NotFound);
        }

        Looked looked = await LookAsync(entry, cancellationToken).ConfigureAwait(false);
        if (looked.Unavailable != CommitUnavailable.None)
        {
            return new CommitRefused(CommitRefusal.Unavailable, Unavailable: looked.Unavailable);
        }

        await entry.SnapshotGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (Working(entry))
            {
                // A Send came while the gate was waited for: its turn is about to be given the folder.
                return new CommitRefused(CommitRefusal.Unavailable, Unavailable: CommitUnavailable.ThreadWorking);
            }

            Prepared prepared = await PrepareAsync(entry, looked, cancellationToken).ConfigureAwait(false);
            CommitState state = prepared.State;
            if (state.Unavailable != CommitUnavailable.None)
            {
                return new CommitRefused(CommitRefusal.Unavailable, Unavailable: state.Unavailable);
            }

            if (!string.Equals(state.Tree, request.Tree, StringComparison.Ordinal))
            {
                return Refused(CommitRefusal.TreeChanged);
            }

            if (prepared.Paths.Count == 0)
            {
                return Refused(CommitRefusal.NothingToCommit);
            }

            if (!waived && !state.Review.Met)
            {
                return Refused(CommitRefusal.ReviewRequired);
            }

            WorkspaceRecord workspace = looked.Workspace!;
            CommitPlace place = new(
                looked.Place!.WorkTree, workspace.GitDirectory!, workspace.CommonDirectory!, workspace.Kind == WorkspaceKind.Worktree ? workspace.Branch : null);
            GitCommitOutcome outcome = await git.CommitAsync(place, prepared.Paths, message, cancellationToken).ConfigureAwait(false);
            if (outcome is not GitCommitMade made)
            {
                GitCommitRefused refused = (GitCommitRefused)outcome;
                CommitNotMade(logger, refused.Code);
                return new CommitRefused(RefusalOf(refused.Code), refused.Reason);
            }

            CommitMade recorded = await RecordCommitAsync(entry, made, state.Tree!, message, waived ? null : prepared.Covering).ConfigureAwait(false);
            CommitWritten(logger, prepared.Paths.Count, waived);
            return new Committed(recorded);
        }
        finally
        {
            entry.SnapshotGate.Release();
        }
    }

    /// <summary>Writes <c>review_waived</c> (without review) and <c>commit_made</c> in one flushed command, after git made the commit.</summary>
    private async Task<CommitMade> RecordCommitAsync(ThreadEntry entry, GitCommitMade made, string tree, string message, IReadOnlyList<ReviewerExecution>? covering)
    {
        CommitMadePayload payload = new(
            made.Commit, tree, made.Branch, message,
            covering is null ? null : [.. covering.Select(review => new CommitReviewPayload(review.Agent, review.Id, review.Step))],
            WithoutReview: covering is null ? true : null);
        ValueTask stored;
        DateTimeOffset at;
        using (entry.Enter())
        {
            List<WriteOp> ops = [];
            if (covering is null)
            {
                ops.Add(new AppendEvent(NewEvent(entry, EventKinds.ReviewWaived, JsonSerializer.Serialize(new ReviewWaivedPayload(tree), EventJson.Default.ReviewWaivedPayload), null)));
            }

            StoredEvent commit = NewEvent(entry, EventKinds.CommitMade, JsonSerializer.Serialize(payload, EventJson.Default.CommitMadePayload), null);
            at = commit.At;
            ops.Add(new AppendEvent(commit));
            stored = Queue(new WriteCommand(ops, Flush: true, entry.Id));
        }

        try
        {
            await stored.ConfigureAwait(false);
        }
        catch (Exception failure) when (failure is not OperationCanceledException)
        {
            // The commit is made in the user's repository and cannot be taken back: it is reported, and the next check finds the
            // files committed. What the thread could not record is logged by its code alone.
            CommitNotRecorded(logger);
        }

        return MadeOf(payload, covering?.Select(review => new ReviewRef(review.Id, review.Step, review.At)).ToList() ?? [], at);
    }

    /// <summary>What a commit needs from the thread before the gate, under its lock.</summary>
    private sealed record Looked(CommitUnavailable Unavailable, WorkspaceRecord? Workspace, SnapshotPlace? Place, string? ProjectId, CommitHistory? History);

    /// <summary>The thread's commit, worked out, and what committing it needs.</summary>
    private sealed record Prepared(CommitState State, IReadOnlyList<ReadOnlyMemory<byte>> Paths, IReadOnlyList<ReviewerExecution> Covering);

    /// <summary>The thread's events a commit reads: reviewer executions, failed snapshots, and its commits.</summary>
    private sealed record CommitHistory(IReadOnlyList<ReviewerExecution> Executions, IReadOnlyList<long> FailedSnapshotSeqs, CommitMade? LastCommit, string? LastTree);

    private static bool Working(ThreadEntry entry)
    {
        lock (entry.Gate)
        {
            return entry.Turn is not null || entry.State is ThreadState.Working or ThreadState.Queued;
        }
    }

    /// <summary>Whether the thread has a commit to offer, after the snapshot its last turn left owed.</summary>
    private async Task<Looked> LookAsync(ThreadEntry entry, CancellationToken cancellationToken)
    {
        WorkspaceRecord? workspace;
        string? projectId;
        Task tail;
        bool working;
        lock (entry.Gate)
        {
            workspace = entry.Workspace;
            projectId = entry.ProjectId;
            tail = entry.SnapshotTail;
            working = entry.Turn is not null || entry.State is ThreadState.Working or ThreadState.Queued;
        }

        if (workspace is null || workspace.Kind == WorkspaceKind.Scratchpad || projectId is null)
        {
            return new Looked(CommitUnavailable.Scratchpad, null, null, null, null);
        }

        if (PlaceOf(entry) is not SnapshotPlace place)
        {
            return new Looked(CommitUnavailable.NotARepository, workspace, null, projectId, null);
        }

        CommitHistory history = await ReadCommitHistoryAsync(entry, cancellationToken).ConfigureAwait(false);
        if (working)
        {
            return new Looked(CommitUnavailable.ThreadWorking, workspace, place, projectId, history);
        }

        await tail.WaitAsync(cancellationToken).ConfigureAwait(false);
        return new Looked(CommitUnavailable.None, workspace, place, projectId, history);
    }

    /// <summary>Behind the snapshot gate: the folder captured now, the files since the last commit, and the rule's check.</summary>
    private async Task<Prepared> PrepareAsync(ThreadEntry entry, Looked looked, CancellationToken cancellationToken)
    {
        SnapshotPlace place = looked.Place!;
        SnapshotRecord[] rows;
        lock (entry.Gate)
        {
            rows = [.. entry.Snapshots.OrderBy(row => row.N)];
        }

        // The events again, behind the gate: the snapshot the last turn owed is written now.
        CommitHistory history = await ReadCommitHistoryAsync(entry, cancellationToken).ConfigureAwait(false);
        CommitState Without(CommitUnavailable why) => CommitState.Without(new ThreadId(entry.Id), why, history.LastCommit);
        if (rows.Length == 0)
        {
            return new Prepared(Without(CommitUnavailable.NothingRecorded), [], []);
        }

        string tree;
        ChangeList list;
        try
        {
            TreeCapture capture = await git.CaptureTreeAsync(place, cancellationToken).ConfigureAwait(false);
            tree = capture.Tree;
            string from = history.LastTree ?? rows[0].CommitId;
            list = await git.ListChangesAsync(place, from, tree, CommitState.MostFiles + 1, cancellationToken).ConfigureAwait(false);
        }
        catch (GitOperationException failure)
        {
            CommitStateNotRead(logger, failure.Code);
            return new Prepared(Without(failure.Code is SnapshotCodes.GitMissing or SnapshotCodes.GitChanged ? CommitUnavailable.GitUnavailable : CommitUnavailable.Unreadable), [], []);
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            CommitStateNotRead(logger, SnapshotCodes.StoreFailed);
            return new Prepared(Without(CommitUnavailable.Unreadable), [], []);
        }

        if (list.TooLargeToList || list.Total > CommitState.MostFiles)
        {
            return new Prepared(Without(CommitUnavailable.TooManyFiles), [], []);
        }

        IReadOnlyList<ReviewRequirement>? rule = ReviewRules is null ? null : await ReviewRules.RuleAsync(looked.ProjectId!, cancellationToken).ConfigureAwait(false);
        (ReviewCheck check, IReadOnlyList<ReviewerExecution> covering) = ReviewCoverage.Check(rule, new ReviewHistory(history.Executions, rows, history.FailedSnapshotSeqs), tree);

        List<ChangedFile> files = [];
        List<ReadOnlyMemory<byte>> paths = [];
        for (int ordinal = 0; ordinal < list.Entries.Count; ordinal++)
        {
            ChangedEntry changed = list.Entries[ordinal];
            paths.Add(changed.Path);
            if (changed.Change == RawChange.Renamed)
            {
                paths.Add(changed.OldPath);
            }

            if (files.Count < CommitState.MostListed)
            {
                files.Add(new ChangedFile(
                    string.Create(CultureInfo.InvariantCulture, $"commit:{ordinal}"), KindOf(changed.Change), DiffText.Path(changed.Path.Span, changes.MostLineCharacters),
                    changed.Change == RawChange.Renamed ? DiffText.Path(changed.OldPath.Span, changes.MostLineCharacters) : null));
            }
        }

        CommitState state = new(new ThreadId(entry.Id), CommitUnavailable.None, tree, files, list.Entries.Count - files.Count, check, history.LastCommit);
        return new Prepared(state, paths, covering);
    }

    private static ChangeKind KindOf(RawChange change) => change switch
    {
        RawChange.Added => ChangeKind.Added,
        RawChange.Deleted => ChangeKind.Deleted,
        RawChange.Renamed => ChangeKind.Renamed,
        _ => ChangeKind.Modified,
    };

    /// <summary>
    /// The thread's reviewer executions, its failed snapshots and its last commit, from its events. An execution is the agent its
    /// <c>step_started</c> names; a one-agent thread's turn is fresh only when nothing finished before it but replies asked for again.
    /// </summary>
    private async Task<CommitHistory> ReadCommitHistoryAsync(ThreadEntry entry, CancellationToken cancellationToken)
    {
        Dictionary<string, (StepStartedPayload Started, long Seq, bool Fresh)> started = new(StringComparer.Ordinal);
        List<ReviewerExecution> executions = [];
        List<long> failed = [];
        StoredEvent? lastCommit = null;
        bool finishedBefore = false;
        long after = 0;
        while (true)
        {
            IReadOnlyList<StoredEvent> page = await store.ReadEventsAfterAsync(entry.Id, after, CommitEventPage, CommitEventKinds, cancellationToken).ConfigureAwait(false);
            foreach (StoredEvent stored in page)
            {
                switch (stored.Kind)
                {
                    case EventKinds.StepStarted when stored.StepExecutionId is string id && ReadPayload(stored.PayloadJson, EventJson.Default.StepStartedPayload) is { } payload:
                        started[id] = (payload, stored.Seq, payload.Step is not null || !finishedBefore);
                        break;
                    case EventKinds.StepFinished when ReadPayload(stored.PayloadJson, EventJson.Default.StepFinishedPayload) is { } finished:
                        if (stored.StepExecutionId is string ended && started.TryGetValue(ended, out (StepStartedPayload Started, long Seq, bool Fresh) begun))
                        {
                            executions.Add(new ReviewerExecution(
                                ended, begun.Started.Agent, begun.Started.Step, begun.Seq, stored.Seq, finished.Outcome,
                                finished.Outcome == StepOutcomes.Completed ? finished.Output : null, stored.At, begun.Fresh, begun.Started.AgentRoot, begun.Started.WorkflowRoot));
                        }

                        finishedBefore |= finished.Outcome != StepOutcomes.OutputInvalid;
                        break;
                    case EventKinds.Snapshot when ReadPayload(stored.PayloadJson, EventJson.Default.SnapshotPayload) is { Outcome: SnapshotOutcomes.Failed }:
                        failed.Add(stored.Seq);
                        break;
                    case EventKinds.CommitMade:
                        lastCommit = stored;
                        break;
                    default:
                        break;
                }
            }

            if (page.Count < CommitEventPage)
            {
                break;
            }

            after = page[^1].Seq;
        }

        CommitMadePayload? commit = lastCommit is null ? null : ReadPayload(lastCommit.PayloadJson, EventJson.Default.CommitMadePayload);
        CommitMade? made = null;
        if (commit is not null)
        {
            List<ReviewRef> reviews = [.. (commit.Reviews ?? []).Select(review =>
                new ReviewRef(review.StepExecutionId, review.Step, executions.FirstOrDefault(execution => execution.Id == review.StepExecutionId)?.At ?? lastCommit!.At))];
            made = MadeOf(commit, reviews, lastCommit!.At);
        }

        return new CommitHistory(executions, failed, made, commit?.Tree);
    }

    private static CommitMade MadeOf(CommitMadePayload payload, IReadOnlyList<ReviewRef> reviews, DateTimeOffset at)
    {
        string firstLine = payload.Message.Split('\n', 2)[0];
        string shortCommit = payload.Commit.Length <= ShortCommitLength ? payload.Commit : payload.Commit[..ShortCommitLength];
        return new CommitMade(payload.Commit, shortCommit, payload.Branch, firstLine, payload.WithoutReview == true, reviews, at);
    }

    /// <summary>The message as git is given it: line ends as LF, blank space at either end dropped.</summary>
    internal static string Normalised(string message) => message.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').Trim();

    private static CommitRefused Refused(CommitRefusal reason) => new(reason);

    private static CommitRefusal RefusalOf(string code) => code switch
    {
        CommitCodes.NothingToCommit => CommitRefusal.NothingToCommit,
        CommitCodes.NoIdentity => CommitRefusal.NoIdentity,
        CommitCodes.IndexLocked => CommitRefusal.IndexLocked,
        CommitCodes.AlreadyStaged => CommitRefusal.AlreadyStaged,
        CommitCodes.Conflict => CommitRefusal.Conflict,
        CommitCodes.NotOnBranch => CommitRefusal.NotOnBranch,
        CommitCodes.NoCommits => CommitRefusal.NoCommits,
        CommitCodes.HooksChanged => CommitRefusal.HooksChanged,
        CommitCodes.SigningFailed => CommitRefusal.SigningFailed,
        CommitCodes.RepositoryUnsupported => CommitRefusal.RepositoryUnsupported,
        CommitCodes.GitUnavailable => CommitRefusal.GitUnavailable,
        CommitCodes.TimedOut => CommitRefusal.TimedOut,
        _ => CommitRefusal.Failed,
    };

    // Codes and counts: never the message, a path, a branch, a reviewer's output or git's words.
    [LoggerMessage(EventId = 1240, Level = LogLevel.Information, Message = "Commit made: {Paths} paths, without review {WithoutReview}")]
    private static partial void CommitWritten(ILogger logger, int paths, bool withoutReview);

    [LoggerMessage(EventId = 1241, Level = LogLevel.Warning, Message = "Commit not made: {Code}")]
    private static partial void CommitNotMade(ILogger logger, string code);

    [LoggerMessage(EventId = 1242, Level = LogLevel.Warning, Message = "Commit state not read: {Code}")]
    private static partial void CommitStateNotRead(ILogger logger, string code);

    [LoggerMessage(EventId = 1243, Level = LogLevel.Error, Message = "A commit was made and the thread could not record it")]
    private static partial void CommitNotRecorded(ILogger logger);
}
