using System.Globalization;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Saffron.Contracts.Changes;
using Saffron.Contracts.Commits;
using Saffron.Contracts.Threads;
using Saffron.Core.Changes;
using Saffron.Core.Commits;
using Saffron.Core.Git;
using Saffron.Core.Storage;
using Saffron.Core.Text;
using Saffron.Core.Workflows;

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

    /// <summary>The projects' answers to running the user's hooks (ADR 0063, point 9). Null: never asked, and hooks never run.</summary>
    public HooksAnswers? HooksAnswers { get; init; }

    /// <summary>The projects' push switches (feature 0035, AC-9). Null: every switch reads off and none is kept.</summary>
    public PushSwitches? PushSwitches { get; init; }

    /// <summary>
    /// For tests only (review of stream A, m1): run after a commit's first look and before it waits for the snapshot gate, as a
    /// Send arriving then would. Flows with the caller's async context.
    /// </summary>
    internal static readonly AsyncLocal<Func<Task>?> BeforeCommitGate = new();

    /// <summary>For tests only (risk R-073): run once the paths are staged, before the second look at the folder.</summary>
    internal static readonly AsyncLocal<Func<Task>?> BeforeSecondLook = new();

    private static readonly IReadOnlyList<string> CommitEventKinds =
        [EventKinds.StepStarted, EventKinds.StepFinished, EventKinds.Snapshot, EventKinds.CommitMade, EventKinds.BranchPushed];

    public async Task<CommitState> ReadStateAsync(ThreadId thread, CancellationToken cancellationToken)
    {
        if (catalog.Find(thread) is not ThreadEntry entry)
        {
            return CommitState.Without(thread, CommitUnavailable.NotFound);
        }

        Looked looked = await LookAsync(entry, cancellationToken).ConfigureAwait(false);
        CommitState state;
        ActionsTouch actions = ActionsTouch.None;
        PushDestinationRead? destination = null;
        if (looked.Unavailable != CommitUnavailable.None)
        {
            state = CommitState.Without(thread, looked.Unavailable, looked.History?.LastCommit) with { EarlierCommits = looked.History?.EarlierCommits ?? 0 };
        }
        else
        {
            await entry.SnapshotGate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                Prepared prepared = await PrepareAsync(entry, looked, cancellationToken).ConfigureAwait(false);
                state = prepared.State;
                destination = prepared.Destination;
                actions = TouchesActions(prepared.Paths) ? ActionsTouch.Changed : await PushTouchesActionsAsync(looked, prepared, cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                entry.SnapshotGate.Release();
            }
        }

        // Feature 0036: the pull request part, whatever the commit's state; a thread with a pull request shows it.
        // AC-9: at a step whose pull_request: asks for one, the push switch starts on too, for this stop; the project's value is not saved.
        PullRequestFacts pullRequest = await PullRequestFactsAsync(entry, looked, destination, actions, cancellationToken).ConfigureAwait(false);
        state = state with { PullRequest = pullRequest, PushOn = state.PushOn || pullRequest.StepAsks };

        // Feature 0035, AC-1: the publish stop's answers are offered whatever the commit's state.
        string? publishStep;
        lock (entry.Gate)
        {
            publishStep = HeldPublishStep(entry)?.StepId;
        }

        return state with { PublishStep = publishStep };
    }

    public Task<CommitResult> CommitAsync(CommitRequest request, CancellationToken cancellationToken) => CommitCoreAsync(request, waived: false, cancellationToken);

    public Task<CommitResult> CommitWithoutReviewAsync(CommitRequest request, CancellationToken cancellationToken) => CommitCoreAsync(request, waived: true, cancellationToken);

    /// <summary>
    /// The commit, then for "Commit and push" the push (feature 0035, AC-9): a push refused leaves the commit made and says why.
    /// At a publish stop, a commit (and its push, when asked for) that succeeded completes the step (AC-2).
    /// </summary>
    private async Task<CommitResult> CommitCoreAsync(CommitRequest request, bool waived, CancellationToken cancellationToken)
    {
        CommitResult result = await CommitOnceAsync(request, waived, cancellationToken).ConfigureAwait(false);
        if (result is not Committed committed || catalog.Find(request.Thread) is not ThreadEntry entry)
        {
            return result;
        }

        // Infosec over feature 0035, L-3: Commit without review never pushes, whatever the request says. Nor does Commit without hooks (ADR 0075,
        // amendment 8): its press is for the one commit, and the push is judged afresh when the user asks for it.
        bool pushes = request.Push && !waived && !request.WithoutHooks;

        // Feature 0057, AC-2: with a commit in the branch that Saffron didn't make, the push is a press of its own, after its line was there to read. Looked at now: one may have been made
        // since the panel was read.
        bool waits = false;
        PushResult? push = null;
        PullRequestResult? opened = null;
        try
        {
            waits = !waived && (pushes || IsHeldAtPublish(entry)) && await HasOutsideCommitsAsync(entry, cancellationToken).ConfigureAwait(false);
            push = !pushes ? null
                : waits ? PushLeftForItsOwnPress()
                : await PushCoreAsync(entry, committed.Commit.Commit, request.PushShown, request.PullRequest, withoutHooks: false, cancellationToken).ConfigureAwait(false);

            // Feature 0036, AC-7: "Commit, push and open PR" opens it once the push is made; each part stands.
            opened = push is BranchPushed && request.PullRequest is PullRequestEdit edit ? await OpenAfterPushAsync(entry, edit, cancellationToken).ConfigureAwait(false) : null;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // The commit is made, and a push that was made stands: only what came after is cancelled. A publish step is then left for the push.
            if (push is null)
            {
                waits = true;
                push = pushes ? new PushRefused(PushRefusal.Cancelled) : null;
            }
            else
            {
                opened = new PullRequestRefused(PullRequestRefusal.Cancelled);
            }
        }

        bool pushStillWanted = request is { Push: true, WithoutHooks: true } && !waived;
        if (push is BranchPushed || (push is null && !pushStillWanted && !waits))
        {
            await CompleteHeldPublishAsync(entry, (push as BranchPushed)?.Push).ConfigureAwait(false);
        }

        return push is null ? committed : committed with { Push = push, PullRequest = opened };
    }

    public async Task<HooksAnswer> SetHooksAnswerAsync(ThreadId thread, bool runHooks, CancellationToken cancellationToken)
    {
        string? projectId = catalog.Find(thread) is ThreadEntry entry ? ProjectOf(entry) : null;
        if (projectId is null || HooksAnswers is null)
        {
            return HooksAnswer.NotAsked;
        }

        HooksAnswer answer = runHooks ? HooksAnswer.Run : HooksAnswer.Skip;
        await HooksAnswers.SetAsync(projectId, answer, cancellationToken).ConfigureAwait(false);
        HooksAnswerSet(logger, answer);
        return answer;
    }

    private static string? ProjectOf(ThreadEntry entry)
    {
        lock (entry.Gate)
        {
            return entry.ProjectId;
        }
    }

    private async Task<CommitResult> CommitOnceAsync(CommitRequest request, bool waived, CancellationToken cancellationToken)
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

        if (BeforeCommitGate.Value is { } window)
        {
            await window().ConfigureAwait(false);
        }

        await entry.SnapshotGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (Working(entry))
            {
                // A Send came while the gate was waited for: its turn is about to be given the folder.
                return new CommitRefused(CommitRefusal.Unavailable, Unavailable: CommitUnavailable.ThreadWorking);
            }

            // Held to the end of the commit (infosec re-review, L-4): a turn of any thread to be given this folder waits for it.
            using CommitFolderHold folderHold = await HoldCommitFolderAsync(looked.Place!.WorkTree, cancellationToken).ConfigureAwait(false);
            if (AnotherWorkingIn(entry, looked.Place!.WorkTree))
            {
                // Risk R-073: a thread working in the same folder (My checkout) would have its files committed with these.
                return Refused(CommitRefusal.AnotherThreadWorking);
            }

            Prepared prepared = await PrepareAsync(entry, looked, cancellationToken).ConfigureAwait(false);
            CommitState state = prepared.State;
            if (state.Unavailable != CommitUnavailable.None)
            {
                return new CommitRefused(CommitRefusal.Unavailable, Unavailable: state.Unavailable);
            }

            // Feature 0057, AC-1: the same files are committed otherwise once the branch is at another commit, or the list is another.
            if (!string.Equals(state.Tree, request.Tree, StringComparison.Ordinal) || !string.Equals(state.Listed, request.Listed, StringComparison.Ordinal))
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

            CommitPlace place = CommitPlaceOf(looked.Workspace!, looked.Place!);
            if (state.HooksWillRun && state.Hooks == HooksAnswer.NotAsked)
            {
                return Refused(CommitRefusal.HooksNotAnswered);
            }

            SnapshotPlace snapshots = looked.Place!;
            string tree = state.Tree!;
            if (request.WithoutHooks && state.Hooks != HooksAnswer.Run)
            {
                // The project's answer changed since the refusal: nothing is left out that was not refused.
                return Refused(CommitRefusal.HooksAnswerChanged);
            }

            CommitOptions options = new(RunHooks: state.Hooks == HooksAnswer.Run, prepared.HooksBaseline)
            {
                WithoutChangedHooks = request.WithoutHooks,
                Deleted = [.. prepared.Changes.Where(change => change.Change == RawChange.Deleted).Select(change => change.Path)],
                StillTheTree = async token =>
                {
                    if (BeforeSecondLook.Value is { } window)
                    {
                        await window().ConfigureAwait(false);
                    }

                    TreeCapture now = await git.CaptureTreeAsync(snapshots, token).ConfigureAwait(false);
                    return string.Equals(now.Tree, tree, StringComparison.Ordinal) && string.Equals(now.Head, prepared.Head, StringComparison.Ordinal)
                        && string.Equals(await git.ReadHeadRefAsync(place, token).ConfigureAwait(false), prepared.HeadRef, StringComparison.Ordinal)
                        // A file that a snapshot passes over leaves the tree as it was, whatever was staged of it.
                        && (await git.ListNotHeldAsync(snapshots, prepared.Changes, token).ConfigureAwait(false)).Count == 0;
                },
            };
            GitCommitOutcome outcome = await git.CommitAsync(place, prepared.Paths, message, options, cancellationToken).ConfigureAwait(false);

            if (outcome is not GitCommitMade made)
            {
                GitCommitRefused refused = (GitCommitRefused)outcome;
                CommitNotMade(logger, refused.Code);
                return new CommitRefused(RefusalOf(refused.Code), refused.Reason) { Setting = refused.Setting, Cause = refused.Cause, OffersWithoutHooks = refused.CanLeaveHooksOut };
            }

            CommitMade recorded = await RecordCommitAsync(entry, made, state, message, waived ? null : prepared.Covering, request.WithoutHooks).ConfigureAwait(false);
            CommitWritten(logger, prepared.Paths.Count, waived, request.WithoutHooks);
            return new Committed(recorded);
        }
        finally
        {
            entry.SnapshotGate.Release();
        }
    }

    /// <summary>The folders a commit is being made in, one gate each; a gate is kept for the app's life (one per folder used).</summary>
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, SemaphoreSlim> _commitFolders = new(StringComparer.Ordinal);

    private SemaphoreSlim CommitFolderGate(string workTree) =>
        _commitFolders.GetOrAdd(Path.TrimEndingDirectorySeparator(workTree), _ => new SemaphoreSlim(1, 1));

    private async Task<CommitFolderHold> HoldCommitFolderAsync(string workTree, CancellationToken cancellationToken, Action? awaited = null)
    {
        SemaphoreSlim gate = CommitFolderGate(workTree);
        await new Hosting.SignalledAwait(gate.WaitAsync(cancellationToken), awaited);
        return new CommitFolderHold(gate);
    }

    /// <summary>
    /// Before a turn is given <paramref name="workTree"/>: waits for a commit under way there to end. The turn is already Working,
    /// so a commit that takes the gate later refuses <see cref="CommitRefusal.AnotherThreadWorking"/>.
    /// </summary>
    private async Task WaitForCommitInFolderAsync(string workTree, CancellationToken cancellationToken)
    {
        SemaphoreSlim gate = CommitFolderGate(workTree);
        await new Hosting.SignalledAwait(gate.WaitAsync(cancellationToken), Signals.CommitInFolderAwaited);
        gate.Release();
    }

    /// <summary>A held commit folder gate, released when disposed.</summary>
    private sealed class CommitFolderHold(SemaphoreSlim gate) : IDisposable
    {
        public void Dispose() => gate.Release();
    }

    /// <summary>Where the thread's commit is made: its work tree, its git folders, and for a worktree its branch.</summary>
    private static CommitPlace CommitPlaceOf(WorkspaceRecord workspace, SnapshotPlace place) =>
        new(place.WorkTree, workspace.GitDirectory!, workspace.CommonDirectory!, workspace.Kind == WorkspaceKind.Worktree ? workspace.Branch : null) { Checkout = workspace.RepositoryRoot };

    /// <summary>Whether a thread other than <paramref name="entry"/> is working, or about to, in <paramref name="workTree"/>.</summary>
    private bool AnotherWorkingIn(ThreadEntry entry, string workTree) =>
        catalog.All().Any(other => !ReferenceEquals(other, entry) && Working(other) && PlaceOf(other) is SnapshotPlace place
            && string.Equals(Path.TrimEndingDirectorySeparator(place.WorkTree), Path.TrimEndingDirectorySeparator(workTree), StringComparison.Ordinal));

    /// <summary>Writes <c>review_waived</c> (without review) and <c>commit_made</c> in one flushed command, after git made the commit.</summary>
    private async Task<CommitMade> RecordCommitAsync(ThreadEntry entry, GitCommitMade made, CommitState state, string message, IReadOnlyList<ReviewerExecution>? covering, bool withoutHooks)
    {
        string tree = state.Tree!;
        CommitMadePayload payload = new(
            made.Commit, made.Tree ?? tree, made.Branch, message,
            covering is null ? null : [.. covering.Select(review => new CommitReviewPayload(review.Agent, review.Id, review.Step))],
            WithoutReview: covering is null ? true : null, HooksRan: made.HooksRan, ChangedByHooks: made.ChangedByHooks ? true : null, ReviewedTree: tree,
            Steps: state.Steps.Count == 0 ? null : [.. state.Steps.Select(step => new CommitStepPayload(step.Name, step.Status))], WithoutHooks: withoutHooks ? true : null);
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

            // AC-7: the commit's row, to the thread's observers with the rest of what this command writes.
            Post(entry, new ItemsAppended([EventProjection.CommitOf(commit.Seq, payload, commit.At)]));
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
    /// <param name="Head">The commit the branch was at when the folder was captured.</param>
    /// <param name="First">The thread's first snapshot.</param>
    /// <param name="Destination">The push destination as read for the state (feature 0036: read once for the panel); null when not read.</param>
    private sealed record Prepared(
        CommitState State, IReadOnlyList<ReadOnlyMemory<byte>> Paths, IReadOnlyList<ReviewerExecution> Covering, string? HooksBaseline = null, PushDestinationRead? Destination = null, string? Head = null, SnapshotRecord? First = null)
    {
        /// <summary>The ref <c>HEAD</c> named then.</summary>
        public string? HeadRef { get; init; }

        /// <summary>What is committed, a rename as its two files.</summary>
        public IReadOnlyList<ChangedEntry> Changes { get; init; } = [];

        /// <summary>What a push sends; null when it can't be told, or there is no destination.</summary>
        public CommitsToSend? Sent { get; init; }
    }

    /// <summary>The thread's events a commit reads: reviewer executions, failed snapshots, its commits, and its hooks as it started.</summary>
    /// <param name="LastTree">The snapshot tree the last commit was checked against: the next commit's files are counted from it.</param>
    private sealed record CommitHistory(
        IReadOnlyList<ReviewerExecution> Executions, IReadOnlyList<long> FailedSnapshotSeqs, CommitMade? LastCommit, string? LastTree,
        string? HooksBaseline = null)
    {
        /// <summary>The sequence number of the thread's last <c>commit_made</c>, or 0 when it has made none.</summary>
        public long LastCommitSeq { get; init; }

        /// <summary>The commit the thread's last push sent, when the user pressed "Push without hooks" for it; null otherwise.</summary>
        public string? PushedWithoutHooks { get; init; }

        /// <summary>The thread's commits before its last.</summary>
        public int EarlierCommits { get; init; }

        /// <summary>The ids of every commit Saffron made for the thread (feature 0057, AC-2).</summary>
        public IReadOnlySet<string> Made { get; init; } = new HashSet<string>();

        /// <summary>The thread's pushes, oldest first.</summary>
        public List<BranchPushedPayload> Pushes { get; init; } = [];
    }

    private static bool Working(ThreadEntry entry)
    {
        lock (entry.Gate)
        {
            return entry.Turn is not null || entry.State is ThreadState.Working or ThreadState.Queued;
        }
    }

    /// <summary>Whether the thread has a commit to offer, after the snapshot its last turn left owed.</summary>
    /// <param name="withinTurn">Feature 0035: a publish step's own look, from inside the thread's turn, which is not refused as working.</param>
    private async Task<Looked> LookAsync(ThreadEntry entry, CancellationToken cancellationToken, bool withinTurn = false)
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
        if (working && !withinTurn)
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
        CommitState Without(CommitUnavailable why) => CommitState.Without(new ThreadId(entry.Id), why, history.LastCommit) with { EarlierCommits = history.EarlierCommits };
        if (rows.Length == 0)
        {
            return new Prepared(Without(CommitUnavailable.NothingRecorded), [], []);
        }

        string tree;
        string? head;
        string? headRef;
        CommitPlace commitPlace = CommitPlaceOf(looked.Workspace!, place);
        CommitList? found;
        try
        {
            TreeCapture capture = await git.CaptureTreeAsync(place, cancellationToken).ConfigureAwait(false);
            tree = capture.Tree;
            head = capture.Head;
            headRef = head is null ? null : await git.ReadHeadRefAsync(commitPlace, cancellationToken).ConfigureAwait(false);
            found = await ListToCommitAsync(place, commitPlace, rows[0], history, capture, cancellationToken).ConfigureAwait(false);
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

        if (found is not { Files: { Count: <= CommitState.MostFiles } list })
        {
            return new Prepared(Without(CommitUnavailable.TooManyFiles), [], []);
        }

        IReadOnlyList<ReviewRequirement>? rule = ReviewRules is null ? null : await ReviewRules.RuleAsync(looked.ProjectId!, cancellationToken).ConfigureAwait(false);
        ReviewHistory reviewHistory = new(history.Executions, rows, history.FailedSnapshotSeqs);
        (ReviewCheck check, IReadOnlyList<ReviewerExecution> covering) = ReviewCoverage.Check(rule, reviewHistory, tree);

        List<ChangedFile> files = [];
        List<ReadOnlyMemory<byte>> paths = [];
        for (int ordinal = 0; ordinal < list.Count; ordinal++)
        {
            ChangedEntry changed = list[ordinal].Change;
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

        HooksFacts hooks = await git.ReadHooksAsync(commitPlace, cancellationToken).ConfigureAwait(false);
        HooksAnswer answer = HooksAnswers is null ? HooksAnswer.NotAsked : await HooksAnswers.ReadAsync(looked.ProjectId!, cancellationToken).ConfigureAwait(false);
        (PushFacts push, PushDestinationRead destination) = await ReadPushFactsAsync(commitPlace, hooks, cancellationToken).ConfigureAwait(false);
        (OutsideCommits? outside, CommitsToSend? sending) = await OutsideCommitsAsync(entry, looked, commitPlace, rows[0], history, destination, cancellationToken).ConfigureAwait(false);
        push = push with { Outside = outside };
        bool pushOn = PushSwitches is not null && await PushSwitches.ReadAsync(looked.ProjectId!, cancellationToken).ConfigureAwait(false);
        CommitState state = new(new ThreadId(entry.Id), CommitUnavailable.None, tree, files, list.Count - files.Count, check, history.LastCommit)
        {
            ProjectId = looked.ProjectId,
            Listed = FingerprintOf(head, headRef, list),
            NoCopy = [.. found.NoCopy.Take(CommitState.MostNoCopy).Select(path => DiffText.Path(path.Span, changes.MostLineCharacters))],
            MoreNoCopy = Math.Max(0, found.NoCopy.Count - CommitState.MostNoCopy),
            Steps = StepsRan.Summarise(check, reviewHistory, tree, history.LastCommitSeq),
            HooksWillRun = hooks.WillRun,
            Hooks = answer,
            TouchesHooksOrAttributes = paths.Any(path => TouchesHooksOrAttributes(path.Span, hooks.InsideTree)),
            TouchesProjectCommands = paths.Any(path => IsProjectCommandsFile(path.Span, place)),
            Push = push,
            EarlierCommits = history.EarlierCommits,
            PushedWithoutHooks = history.PushedWithoutHooks is { } sent && string.Equals(sent, push.Commit, StringComparison.Ordinal),
            PushOn = pushOn,
            HasPushed = history.Pushes.Count > 0,
        };
        return new Prepared(state, paths, covering, history.HooksBaseline, destination, head, rows[0]) { HeadRef = headRef, Changes = [.. list.SelectMany(file => HalvesOf(file.Change))], Sent = sending };
    }

    /// <summary>Whether <paramref name="path"/> is a <c>.gitattributes</c> file, or is under the hooks folder inside the tree.</summary>
    private static bool TouchesHooksOrAttributes(ReadOnlySpan<byte> path, string? hooksInsideTree)
    {
        const string attributes = ".gitattributes";
        string text = Encoding.UTF8.GetString(path);
        string name = text[(text.LastIndexOf('/') + 1)..];
        if (string.Equals(name, attributes, StringComparison.Ordinal))
        {
            return true;
        }

        return hooksInsideTree is { } hooks
            && (string.Equals(text, hooks, StringComparison.Ordinal) || text.StartsWith(hooks.TrimEnd('/') + "/", StringComparison.Ordinal));
    }

    /// <summary>
    /// Feature 0034, AC-10: whether <paramref name="path"/> is exactly the project's own commands file
    /// (<see cref="CommandsFile.ProjectCommandsPath"/>). Bytes, compared exactly and case-sensitively.
    /// </summary>
    private static bool IsProjectCommandsFile(ReadOnlySpan<byte> path, SnapshotPlace place) =>
        path.SequenceEqual(Encoding.UTF8.GetBytes(CommandsFile.ProjectCommandsPath(place)));

    private static ChangeKind KindOf(RawChange change) => change switch
    {
        RawChange.Added => ChangeKind.Added,
        RawChange.Deleted => ChangeKind.Deleted,
        RawChange.Renamed => ChangeKind.Renamed,
        _ => ChangeKind.Modified,
    };

    /// <summary>
    /// The thread's reviewer executions, its failed snapshots and its last commit, from its events. An execution is the agent its
    /// <c>step_started</c> names; a one-agent thread's turn is fresh only when nothing ran before it but replies asked for again.
    /// </summary>
    private async Task<CommitHistory> ReadCommitHistoryAsync(ThreadEntry entry, CancellationToken cancellationToken)
    {
        Dictionary<string, (StepStartedPayload Started, long Seq, bool Fresh)> started = new(StringComparer.Ordinal);
        List<ReviewerExecution> executions = [];
        List<long> failed = [];
        StoredEvent? lastCommit = null;
        string? hooksBaseline = null;
        bool ranBefore = false;
        SessionInputs inputs = new(FreshSteps(entry));
        string? pushedWithoutHooks = null;
        HashSet<string> commitsMade = new(StringComparer.Ordinal);
        List<BranchPushedPayload> pushes = [];
        int commits = 0;
        long after = 0;
        while (true)
        {
            IReadOnlyList<StoredEvent> page = await store.ReadEventsAfterAsync(entry.Id, after, CommitEventPage, CommitEventKinds, cancellationToken).ConfigureAwait(false);
            foreach (StoredEvent stored in page)
            {
                switch (stored.Kind)
                {
                    case EventKinds.StepStarted when stored.StepExecutionId is string id && ReadPayload(stored.PayloadJson, EventJson.Default.StepStartedPayload) is { } payload:
                        ranBefore |= inputs.AnyOpen;
                        started[id] = (payload, stored.Seq, payload.Step is not null || !ranBefore);
                        inputs.Started(id, payload);
                        break;
                    case EventKinds.StepFinished when ReadPayload(stored.PayloadJson, EventJson.Default.StepFinishedPayload) is { } finished:
                        inputs.Finished(stored.StepExecutionId, stored.Seq, finished);
                        if (stored.StepExecutionId is string ended && started.TryGetValue(ended, out (StepStartedPayload Started, long Seq, bool Fresh) begun))
                        {
                            executions.Add(new ReviewerExecution(
                                ended, begun.Started.Agent, begun.Started.Step, begun.Seq, stored.Seq, finished.Outcome,
                                finished.Outcome == StepOutcomes.Completed ? finished.Output : null, stored.At, begun.Fresh, begun.Started.AgentRoot, begun.Started.WorkflowRoot)
                            {
                                InputSeq = begun.Started.Step is null ? stored.Seq : inputs.SeqOf(ended),
                            });
                        }

                        ranBefore |= finished.Outcome != StepOutcomes.OutputInvalid;
                        break;
                    case EventKinds.Snapshot when ReadPayload(stored.PayloadJson, EventJson.Default.SnapshotPayload) is { } snapshot:
                        if (snapshot.Outcome == SnapshotOutcomes.Failed)
                        {
                            failed.Add(stored.Seq);
                        }
                        else if (snapshot.Kind == SnapshotKinds.Baseline)
                        {
                            hooksBaseline = snapshot.Hooks;
                        }

                        break;
                    case EventKinds.CommitMade:
                        lastCommit = stored;
                        commits++;
                        if (ReadPayload(stored.PayloadJson, EventJson.Default.CommitMadePayload) is { } own)
                        {
                            commitsMade.Add(own.Commit);
                        }

                        break;
                    case EventKinds.BranchPushed:
                        BranchPushedPayload? pushed = ReadPayload(stored.PayloadJson, EventJson.Default.BranchPushedPayload);
                        pushedWithoutHooks = pushed is { WithoutHooks: true } ? pushed.Commit : null;
                        if (pushed is not null)
                        {
                            pushes.Add(pushed);
                        }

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

        return new CommitHistory(executions, failed, made, commit?.ReviewedTree ?? commit?.Tree, hooksBaseline)
        {
            LastCommitSeq = lastCommit?.Seq ?? 0,
            PushedWithoutHooks = pushedWithoutHooks,
            EarlierCommits = Math.Max(0, commits - 1),
            Made = commitsMade,
            Pushes = pushes,
        };
    }

    /// <summary>The steps with <c>context: fresh</c> in the thread's own copy of its workflow; none for a copy that cannot be read.</summary>
    private static HashSet<string> FreshSteps(ThreadEntry entry) =>
        entry.Workflow is not { } workflow
            ? []
            : workflow.Definition.AllBlocks().OfType<AgentBlock>().Where(step => step.Context == StepContext.Fresh).Select(step => step.StepId).ToHashSet(StringComparer.Ordinal);

    private static CommitMade MadeOf(CommitMadePayload payload, IReadOnlyList<ReviewRef> reviews, DateTimeOffset at)
    {
        // What the panel draws: the branch and the first line with each hidden character as U+FFFD (infosec, L-3).
        string firstLine = HiddenCharacters.Replace(payload.Message.Split('\n', 2)[0]);
        string shortCommit = payload.Commit.Length <= ShortCommitLength ? payload.Commit : payload.Commit[..ShortCommitLength];
        return new CommitMade(payload.Commit, shortCommit, HiddenCharacters.Replace(payload.Branch), firstLine, payload.WithoutReview == true, reviews, at)
        {
            HooksRan = payload.HooksRan == true,
            ChangedByHooks = payload.ChangedByHooks == true,
            WithoutHooks = payload.WithoutHooks == true,
        };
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
        CommitCodes.HooksNotChanged => CommitRefusal.HooksNotChanged,
        CommitCodes.TreeChanged => CommitRefusal.TreeChanged,
        CommitCodes.SigningFailed => CommitRefusal.SigningFailed,
        CommitCodes.RepositoryUnsupported => CommitRefusal.RepositoryUnsupported,
        CommitCodes.ConfigurationInTree => CommitRefusal.ConfigurationInTree,
        CommitCodes.ProgramInTree => CommitRefusal.ProgramInTree,
        CommitCodes.ProgramLeftOut => CommitRefusal.ProgramLeftOut,
        CommitCodes.GitUnavailable => CommitRefusal.GitUnavailable,
        CommitCodes.TimedOut => CommitRefusal.TimedOut,
        _ => CommitRefusal.Failed,
    };

    // Codes and counts: never the message, a path, a branch, a reviewer's output or git's words.
    [LoggerMessage(EventId = 1240, Level = LogLevel.Information, Message = "Commit made: {Paths} paths, without review {WithoutReview}, without hooks {WithoutHooks}")]
    private static partial void CommitWritten(ILogger logger, int paths, bool withoutReview, bool withoutHooks);

    [LoggerMessage(EventId = 1241, Level = LogLevel.Warning, Message = "Commit not made: {Code}")]
    private static partial void CommitNotMade(ILogger logger, string code);

    [LoggerMessage(EventId = 1242, Level = LogLevel.Warning, Message = "Commit state not read: {Code}")]
    private static partial void CommitStateNotRead(ILogger logger, string code);

    [LoggerMessage(EventId = 1243, Level = LogLevel.Error, Message = "A commit was made and the thread could not record it")]
    private static partial void CommitNotRecorded(ILogger logger);

    [LoggerMessage(EventId = 1244, Level = LogLevel.Information, Message = "Hooks answer set for a project: {Answer}")]
    private static partial void HooksAnswerSet(ILogger logger, HooksAnswer answer);
}
