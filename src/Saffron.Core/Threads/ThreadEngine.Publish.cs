using System.Text.Json;
using System.Threading.Channels;
using Microsoft.Extensions.Logging;
using Saffron.Contracts.Commits;
using Saffron.Contracts.Threads;
using Saffron.Core.Git;
using Saffron.Core.Providers;
using Saffron.Core.Storage;
using Saffron.Core.Text;
using Saffron.Core.Workflows;

namespace Saffron.Core.Threads;

/// <summary>
/// Feature 0035 (slice 5b; ADR 0075): pushing the thread's branch from the Commit panel, and a workflow's <c>publish</c> step.
/// The push is Saffron's own git with the user's credentials, never forced, and only on the user's press: agents never push
/// (ADR 0012). A <c>publish</c> step holds the thread at <c>needs_you</c> (<c>held_publish</c>) with its step open, and the
/// user's commit, push, "Finish without publishing" or "Stop" ends it. The hold keeps nothing in memory that is not in the
/// store: a restart reads the open step again. Logs codes, the remote's name, whether hooks ran and durations only: never a
/// URL, a credential, a branch, git's words or a hook's output.
/// </summary>
internal sealed partial class ThreadEngine
{
    /// <summary>The outcome word a held publish step's turn end logs: it writes no <c>step_finished</c>.</summary>
    private const string HeldOutcome = "held";

    public async Task<PushResult> PushAsync(PushRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (catalog.Find(request.Thread) is not ThreadEntry entry)
        {
            return new PushRefused(PushRefusal.Unavailable, Unavailable: PushUnavailable.NoCommitPlace);
        }

        PushResult result = await PushCoreAsync(entry, request.Commit, request.Shown, request.PullRequest, request.WithoutHooks, cancellationToken).ConfigureAwait(false);
        if (result is BranchPushed pushed)
        {
            // Feature 0036, AC-7: "Push and open PR" opens it once the push is made; the push stands whatever the opening comes to. "Push without hooks" opens none (ADR 0075,
            // amendment 8).
            if (request.PullRequest is PullRequestEdit edit && !request.WithoutHooks)
            {
                result = pushed with { PullRequest = await OpenAfterPushAsync(entry, edit, cancellationToken).ConfigureAwait(false) };
            }

            // AC-2: with nothing to commit, Push completes the publish step the thread is held at.
            await CompleteHeldPublishAsync(entry, pushed.Push).ConfigureAwait(false);
        }

        return result;
    }

    public async Task<bool> SetPushSwitchAsync(ThreadId thread, bool pushOn, CancellationToken cancellationToken)
    {
        string? projectId = catalog.Find(thread) is ThreadEntry entry ? ProjectOf(entry) : null;
        if (projectId is null || PushSwitches is null)
        {
            return false;
        }

        await PushSwitches.SetAsync(projectId, pushOn, cancellationToken).ConfigureAwait(false);
        PushSwitchSet(logger, pushOn);
        return pushOn;
    }

    public Task<SendBlock> FinishWithoutPublishingAsync(ThreadId thread, CancellationToken cancellationToken)
    {
        lifecycle.EnsureReady();
        return catalog.Find(thread) is ThreadEntry entry
            ? CompletePublishAsync(entry, pushed: null, cancellationToken)
            : Task.FromResult(SendBlock.ThreadBusy);
    }

    public Task<SendBlock> StopAtPublishAsync(ThreadId thread, CancellationToken cancellationToken)
    {
        lifecycle.EnsureReady();
        return catalog.Find(thread) is ThreadEntry entry ? StopPublishAsync(entry) : Task.FromResult(SendBlock.ThreadBusy);
    }

    /// <summary>
    /// The <c>publish</c> step the thread is held at, or null. Under the thread's lock. Not until the store holds the stop, as a
    /// gate's card is shown only then: an answer before it could not be kept.
    /// </summary>
    private static PublishBlock? HeldPublishStep(ThreadEntry entry) =>
        entry is { State: ThreadState.NeedsYou, Reason: ThreadStateReason.HeldPublish, QuestionUnsaved: false, Workflow: { Current: PublishBlock step } } ? step : null;

    /// <summary>
    /// Where the thread's branch would be pushed (AC-5), read locally, and whether the user's <c>pre-push</c> hook would run. The
    /// names are drawn with each hidden character as U+FFFD; the commit is handed back as it is.
    /// </summary>
    private async Task<(PushFacts Facts, PushDestinationRead Read)> ReadPushFactsAsync(CommitPlace place, HooksFacts hooks, CancellationToken cancellationToken)
    {
        PushDestinationRead read = await git.ReadPushDestinationAsync(place, cancellationToken).ConfigureAwait(false);
        PushShown? shown = read is PushDestinationFound { Destination: var found } ? ShownOf(found) : null;
        return (read switch
        {
            PushDestinationFound { Destination: var destination } => new PushFacts(
                PushUnavailable.None, shown!.Remote, shown.Branch, shown.DestinationBranch, destination.Commit, destination.SomethingToPush, destination.UpstreamSet)
            {
                PrePushHookWillRun = hooks.PrePushWillRun,

                // Infosec over feature 0035, L-4: where git really pushes, its host alone; never the URL, which is neither stored nor logged.
                Host = shown.Host,
                LocalFolder = shown.LocalFolder,
            },
            PushDestinationUnavailable none => PushFacts.None with
            {
                Unavailable = UnavailableOf(none.Code),
                Setting = none.Setting,
                Cause = none.Cause,
                PrePushHookWillRun = hooks.PrePushWillRun,
            },
            _ => PushFacts.None,
        }, read);
    }

    /// <summary>The destination as the panel shows it, each hidden character as U+FFFD: read for it, and compared with it before a push.</summary>
    private static PushShown ShownOf(PushDestination destination) => new(
        HiddenCharacters.Replace(destination.Remote), HiddenCharacters.Replace(destination.Branch), HiddenCharacters.Replace(destination.DestinationBranch),
        destination.Host is string host ? HiddenCharacters.Replace(host) : null, destination.LocalFolder);

    /// <summary>
    /// The push itself (AC-6): the thread's place looked at again, its destination read again, then Saffron's git. Refused,
    /// sending nothing, when the thread is working or pushing already, the branch moved from <paramref name="expectedCommit"/>,
    /// it would go elsewhere than <paramref name="shown"/> or than the repository <paramref name="opens"/> names,
    /// there is nothing to push, or a <c>pre-push</c> hook would run unanswered (AC-8). On success, <c>branch_pushed</c> is
    /// written in one flushed write (AC-11).
    /// </summary>
    private async Task<PushResult> PushCoreAsync(ThreadEntry entry, string expectedCommit, PushShown? shown, PullRequestEdit? opens, bool withoutHooks, CancellationToken cancellationToken)
    {
        SemaphoreSlim gate = entry.PushGate;
        if (!await gate.WaitAsync(0, CancellationToken.None).ConfigureAwait(false))
        {
            return new PushRefused(PushRefusal.ThreadWorking);
        }

        long started = time.GetTimestamp();
        try
        {
            Looked looked = await LookAsync(entry, cancellationToken).ConfigureAwait(false);
            if (looked.Unavailable == CommitUnavailable.ThreadWorking)
            {
                return RefusedBefore(PushRefusal.ThreadWorking);
            }

            if (looked.Unavailable != CommitUnavailable.None)
            {
                return new PushRefused(PushRefusal.Unavailable, Unavailable: PushUnavailable.NoCommitPlace);
            }

            // Infosec over feature 0035, L-1: as a commit (Commits.cs), the folder is held for the whole push, and the thread and any other
            // thread in the same folder looked at again under it: no turn is given the folder while git runs its hooks and connects, and a
            // message to this thread is refused while its push gate is held (ContinueAsync).
            using CommitFolderHold folderHold = await HoldCommitFolderAsync(looked.Place!.WorkTree, cancellationToken).ConfigureAwait(false);
            if (Working(entry) || AnotherWorkingIn(entry, looked.Place!.WorkTree))
            {
                return RefusedBefore(PushRefusal.ThreadWorking);
            }

            CommitPlace place = CommitPlaceOf(looked.Workspace!, looked.Place!);
            PushDestinationRead read = await git.ReadPushDestinationAsync(place, cancellationToken).ConfigureAwait(false);
            if (read is not PushDestinationFound { Destination: PushDestination destination })
            {
                PushDestinationUnavailable? none = read as PushDestinationUnavailable;
                PushUnavailable why = none is null ? PushUnavailable.Failed : UnavailableOf(none.Code);
                return new PushRefused(PushRefusal.Unavailable, Unavailable: why) { Setting = none?.Setting, Cause = none?.Cause ?? ProgramCause.InTree };
            }

            if ((shown is not null && ShownOf(destination) != shown) || (opens is not null && LeadsElsewhere(read, opens)))
            {
                return RefusedBefore(PushRefusal.DestinationChanged);
            }

            if (!string.Equals(destination.Commit, expectedCommit, StringComparison.Ordinal))
            {
                return RefusedBefore(PushRefusal.BranchMoved);
            }

            if (!destination.SomethingToPush)
            {
                return RefusedBefore(PushRefusal.NothingToPush);
            }

            // ADR 0075, point 6: the project's one hooks answer covers the push; asked first when a pre-push hook would run.
            HooksFacts hooks = await git.ReadHooksAsync(place, cancellationToken).ConfigureAwait(false);
            HooksAnswer answer = HooksAnswers is null ? HooksAnswer.NotAsked : await HooksAnswers.ReadAsync(looked.ProjectId!, cancellationToken).ConfigureAwait(false);
            if (hooks.PrePushWillRun && answer == HooksAnswer.NotAsked)
            {
                return RefusedBefore(PushRefusal.HooksNotAnswered);
            }

            if (withoutHooks && answer != HooksAnswer.Run)
            {
                // As for the commit: the project's answer changed since the refusal.
                return RefusedBefore(PushRefusal.HooksAnswerChanged);
            }

            string remote = HiddenCharacters.Replace(destination.Remote);
            PushOptions options = new(answer == HooksAnswer.Run, looked.History?.HooksBaseline) { LfsBaseline = StartOf(entry, looked), WithoutChangedHooks = withoutHooks };
            GitPushOutcome outcome = await git.PushAsync(place, destination, options, cancellationToken).ConfigureAwait(false);
            long milliseconds = (long)time.GetElapsedTime(started).TotalMilliseconds;
            if (outcome is not GitPushed pushed)
            {
                GitPushRefused refused = (GitPushRefused)outcome;
                PushNotMade(logger, refused.Code, remote, answer == HooksAnswer.Run, milliseconds);
                return new PushRefused(PushRefusalOf(refused.Code), refused.Reason) { Setting = refused.Setting, Cause = refused.Cause, LfsHost = refused.LfsHost, OffersWithoutHooks = refused.CanLeaveHooksOut };
            }

            PushMade made = await RecordPushAsync(entry, pushed, withoutHooks).ConfigureAwait(false);
            PushWritten(logger, made.Remote, pushed.HooksRan, pushed.SetUpstream, milliseconds);
            return new BranchPushed(made);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Cancelled before git started, or while the place was read: nothing was sent.
            return RefusedBefore(PushRefusal.Cancelled);
        }
        finally
        {
            gate.Release();
        }

        PushRefused RefusedBefore(PushRefusal reason)
        {
            PushNotMade(logger, CodeOf(reason), remote: string.Empty, hooksRan: false, (long)time.GetElapsedTime(started).TotalMilliseconds);
            return new PushRefused(reason);
        }
    }

    private PushRefused PushLeftForItsOwnPress()
    {
        PushNotMade(logger, CodeOf(PushRefusal.CommitsNotMadeBySaffron), remote: string.Empty, hooksRan: false, milliseconds: 0);
        return new PushRefused(PushRefusal.CommitsNotMadeBySaffron);
    }

    /// <summary>The project as the thread found it: a worktree's base commit, or a checkout's first snapshot, the user's own uncommitted files with it. Null when not recorded.</summary>
    private static ConfigBaseline? StartOf(ThreadEntry entry, Looked looked)
    {
        if (looked.Workspace is { Kind: WorkspaceKind.Worktree } worktree)
        {
            return worktree is { CommonDirectory: string common, BaseCommit: string from } ? new ConfigBaseline(common, from) : null;
        }

        lock (entry.Gate)
        {
            SnapshotRecord? first = entry.Snapshots.MinBy(row => row.N);
            return first is { Kind: SnapshotKinds.Baseline } ? new ConfigBaseline(looked.Place!.StoreDirectory, first.CommitId) : null;
        }
    }

    /// <summary>
    /// Writes <c>branch_pushed</c> in one flushed command, after git reported success (AC-11), and shows its row once the store
    /// holds it.
    /// </summary>
    private async Task<PushMade> RecordPushAsync(ThreadEntry entry, GitPushed pushed, bool withoutHooks)
    {
        BranchPushedPayload payload = new(pushed.Remote, pushed.Branch, pushed.DestinationBranch, pushed.Commit, pushed.HooksRan, pushed.SetUpstream, withoutHooks ? true : null);
        ValueTask stored;
        StoredEvent push;
        using (entry.Enter())
        {
            push = NewEvent(entry, EventKinds.BranchPushed, JsonSerializer.Serialize(payload, EventJson.Default.BranchPushedPayload), null);
            stored = Queue(new WriteCommand([new AppendEvent(push)], Flush: true, entry.Id));
        }

        DateTimeOffset at = push.At;
        try
        {
            await stored.ConfigureAwait(false);
            using (entry.Enter())
            {
                if (!entry.Deleted)
                {
                    Post(entry, new ItemsAppended([EventProjection.PushOf(push.Seq, payload, push.At)]));
                }
            }
        }
        catch (Exception failure) when (failure is StoreWriteException or InvalidOperationException or ChannelClosedException)
        {
            // The push is made on the remote and cannot be taken back: it is reported; the thread could not record it.
            PushNotRecorded(logger);
        }

        // Feature 0036, AC-12: the commit Saffron last pushed for the thread is the one a removal after the merge checks the branch against.
        if (PullRequestOf(entry) is { State: PullRequestStates.Open })
        {
            await SavePullRequestAsync(entry, record => record with { PushedCommit = pushed.Commit }).ConfigureAwait(false);
        }

        PushItem row = EventProjection.PushOf(0, payload, at);
        return new PushMade(row.Remote, row.Branch, row.Destination, pushed.Commit, row.ShortCommit, pushed.HooksRan, pushed.SetUpstream, at) { WithoutHooks = withoutHooks };
    }

    /// <summary>
    /// A publish step, run as Saffron's own step (AC-1, AC-3): skipped with <c>nothing_to_publish</c> when the thread has nothing
    /// to commit and nothing to push (or no remote); otherwise the thread is held for the user. A thread with no commit to offer
    /// at all (the Scratchpad, a folder that is not a repository) has nothing to publish either; any other reason the state
    /// cannot be read holds the thread, so the panel can say why.
    /// </summary>
    private async Task<TurnEnd> RunPublishStepAsync(ThreadEntry entry, ActiveTurn turn)
    {
        Looked looked = await LookAsync(entry, turn.Token, withinTurn: true).ConfigureAwait(false);
        CommitState state;
        if (looked.Unavailable != CommitUnavailable.None)
        {
            state = CommitState.Without(new ThreadId(entry.Id), looked.Unavailable);
        }
        else
        {
            await entry.SnapshotGate.WaitAsync(turn.Token).ConfigureAwait(false);
            try
            {
                state = (await PrepareAsync(entry, looked, turn.Token).ConfigureAwait(false)).State;
            }
            finally
            {
                entry.SnapshotGate.Release();
            }
        }

        bool nothing = state.Unavailable switch
        {
            CommitUnavailable.Scratchpad or CommitUnavailable.NotARepository => true,
            CommitUnavailable.None => !state.HasChanges
                && (state.Push.Unavailable == PushUnavailable.NoRemote || (state.Push.Unavailable == PushUnavailable.None && !state.Push.SomethingToPush)),
            _ => false,
        };
        PublishStepReached(logger, nothing ? SkipReasons.NothingToPublish : HeldOutcome);
        return nothing ? new Completed(Returned: PublishOutput.Nothing) { Skipped = SkipReasons.NothingToPublish } : new HeldAtPublish();
    }

    /// <summary>
    /// After a commit or push the panel made: when the thread is held at a publish step, the step completes with what was done
    /// (AC-2). A completion the store refuses leaves the stop in place, and is logged.
    /// </summary>
    private async Task CompleteHeldPublishAsync(ThreadEntry entry, PushMade? pushed)
    {
        bool held;
        lock (entry.Gate)
        {
            // Feature 0036, AC-9: a step that asks for a pull request completes only once the thread has one.
            held = HeldPublishStep(entry) is not null && !PublishWaitsForPullRequest(entry);
        }

        if (held && lifecycle.IsReady)
        {
            SendBlock block = await CompletePublishAsync(entry, pushed, CancellationToken.None).ConfigureAwait(false);
            if (block != SendBlock.None)
            {
                PublishNotCompleted(logger, block);
            }
        }
    }

    /// <summary>
    /// The publish step the thread is held at completes (AC-2): its <c>step_finished</c> with <c>{ committed, commit, pushed,
    /// remote, branch }</c>, the walk on and the cursor, in one command, as a gate's answer is. The next step begins at once; when
    /// it could not start now (the provider or the folder blocks it) the thread stops before it, as a handoff does. Shown, and
    /// the next turn run, only once the store holds it; a refused write puts memory back and returns <see cref="SendBlock.NotSaved"/>.
    /// </summary>
    /// <param name="pushed">The push that ends the stop; null for a commit alone or "Finish without publishing".</param>
    private async Task<SendBlock> CompletePublishAsync(ThreadEntry entry, PushMade? pushed, CancellationToken cancellationToken)
    {
        JsonElement output = await PublishOutputAsync(entry, pushed, cancellationToken).ConfigureAwait(false);
        await MeasureRoundAsync(entry, workflow => workflow.Current is PublishBlock ? workflow.AfterStep(output) : null, cancellationToken).ConfigureAwait(false);
        (RuntimeApproval approval, SendBlock block) = await TurnBlockAsync(entry, cancellationToken).ConfigureAwait(false);

        ActiveTurn? turn = null;
        string sent = string.Empty;
        string stepExecutionId = string.Empty;
        RunId runId = default;
        ValueTask written;
        RoundsUndo undo;
        long firstSeq;
        OwedNotification owed;
        List<ThreadItem> shown = [];
        StepHeaderItem? handedOff = null;
        using (entry.Enter())
        {
            if (entry.Deleted || entry.Turn is not null || PushRunning(entry) || HeldPublishStep(entry) is not PublishBlock step || entry.Workflow is not ThreadWorkflow workflow)
            {
                return SendBlock.ThreadBusy;
            }

            Walk walk = workflow.AfterStep(output);
            ThreadState from = entry.State;
            undo = new RoundsUndo(entry, workflow);
            try
            {
                firstSeq = entry.NextSeq;
                string? execution = entry.PublishExecution;
                List<WriteOp> ops = [];
                StepFinishedPayload finished = new(StepOutcomes.Completed, output, new Dictionary<string, string>(PublishOutput.Types, StringComparer.Ordinal), Step: step.StepId);
                StoredEvent stepEnd = NewEvent(entry, EventKinds.StepFinished, JsonSerializer.Serialize(finished, EventJson.Default.StepFinishedPayload), execution);
                ops.Add(new AppendEvent(stepEnd));
                if (EventProjection.ReturnedOf(stepEnd.Seq, finished) is ReturnedItem returned)
                {
                    shown.Add(returned);
                }

                entry.PublishExecution = null;
                if (walk.Stop == WalkStop.Step)
                {
                    WriteHandOff(entry, workflow, walk, output, execution ?? string.Empty, ops, out handedOff);
                    if (block != SendBlock.None)
                    {
                        // As a handoff whose next step is blocked (infosec I-3): the thread stops before it, and a message or Run
                        // it again begins it.
                        SetRestingState(entry, from, ThreadState.Stopped, ThreadStateReason.None, ops);
                    }
                    else
                    {
                        turn = new ActiveTurn(new CancellationTokenSource()) { Approval = approval };
                        entry.Turn = turn;
                        entry.State = ThreadState.Working;
                        entry.Reason = ThreadStateReason.None;

                        // A run or report step is sent nothing; Saffron runs it as the turn goes on.
                        sent = workflow.ToSend();
                        (stepExecutionId, runId, _) = BeginTurn(entry, text: null, from, ops, given: workflow.Running is null ? null : sent.Length);
                        ops.Add(new UpdateThreadState(entry.Id, ThreadState.Working, ThreadStateReason.None, time.GetUtcNow()));
                        if (workflow.Running is not null)
                        {
                            shown.Add(workflow.Header!);
                        }
                    }
                }
                else
                {
                    workflow.Apply(walk, output);
                    AppendWalk(entry, walk, execution, ops);
                    ops.Add(new SetWorkflowCursor(entry.Id, workflow.CursorJson()));
                    (ThreadState to, ThreadStateReason reason) = RestAfterWalk(entry, workflow, walk, execution, ops, shown);
                    SetRestingState(entry, from, to, reason, ops);
                }

                owed = OweNotification(entry);
                written = Queue(new WriteCommand(ops, Flush: true));
            }
#pragma warning disable CA1031 // As in HeldStepWrittenAsync: whatever was thrown, the thread waits as it did (issue #56). Under the lock, so no other answer comes between.
            catch (Exception failure)
#pragma warning restore CA1031
            {
                PutBackHeldStep(entry, undo.Apply, turn, failure);
                return SendBlock.NotSaved;
            }
        }

        if (!await MoveWrittenAsync(entry, written, undo, turn).ConfigureAwait(false))
        {
            return SendBlock.NotSaved;
        }

        ShowAnswered(entry, undo, shown, firstSeq, turn);
        if (handedOff is not null)
        {
            using (entry.Enter())
            {
                Post(entry, new ItemReplaced(handedOff));
            }
        }

        await NotifyAsync(entry, owed).ConfigureAwait(false);
        PublishCompleted(logger, pushed is not null);
        catalog.RowChanged(entry);
        if (turn is not null)
        {
            ActiveTurn running = turn;
            _ = Task.Run(() => RunTurnAsync(entry, running, sent, stepExecutionId, runId), CancellationToken.None);
        }

        return SendBlock.None;
    }

    /// <summary>
    /// "Stop" at a publish stop (AC-2): the step ends interrupted and the thread stops at it, as a gate's Stop does. Run it again
    /// holds it there once more.
    /// </summary>
    private async Task<SendBlock> StopPublishAsync(ThreadEntry entry)
    {
        ValueTask written;
        RoundsUndo undo;
        OwedNotification owed;
        using (entry.Enter())
        {
            if (entry.Deleted || entry.Turn is not null || PushRunning(entry) || HeldPublishStep(entry) is not PublishBlock step || entry.Workflow is not ThreadWorkflow workflow)
            {
                return SendBlock.ThreadBusy;
            }

            undo = new RoundsUndo(entry, workflow);
            string? execution = entry.PublishExecution;
            List<WriteOp> ops = [];
            StepFinishedPayload finished = new(StepOutcomes.Interrupted, Step: step.StepId);
            ops.Add(new AppendEvent(NewEvent(entry, EventKinds.StepFinished, JsonSerializer.Serialize(finished, EventJson.Default.StepFinishedPayload), execution)));
            entry.PublishExecution = null;
            SetRestingState(entry, entry.State, ThreadState.Stopped, ThreadStateReason.None, ops);
            entry.StoppedByUser = true;
            owed = OweNotification(entry);
            written = Queue(new WriteCommand(ops, Flush: true));
        }

        if (!await HeldStepWrittenAsync(entry, written, undo.Apply, null).ConfigureAwait(false))
        {
            return SendBlock.NotSaved;
        }

        ShowAnswered(entry, undo, [], firstSeq: long.MaxValue, turn: null);
        await NotifyAsync(entry, owed).ConfigureAwait(false);
        PublishStopped(logger);
        catalog.RowChanged(entry);
        return SendBlock.None;
    }

    /// <summary>
    /// The step's output (AC-2): whether a commit was made since the step began (the newest <c>commit_made</c> after its
    /// <c>step_started</c>), and the push that ends it. Read from the store, so a commit whose push was refused still counts.
    /// <c>without_hooks</c> is of every commit and push since then, not of the newest alone: the earlier ones are published too.
    /// </summary>
    private async Task<JsonElement> PublishOutputAsync(ThreadEntry entry, PushMade? pushed, CancellationToken cancellationToken)
    {
        IReadOnlyList<StoredEvent> started = await store.ReadEventsAsync(entry.Id, long.MaxValue, 1, [EventKinds.StepStarted], cancellationToken).ConfigureAwait(false);
        IReadOnlyList<StoredEvent> published = started.Count == 1 ? await ReadPublishedAsync(entry.Id, started[0].Seq, cancellationToken).ConfigureAwait(false) : [];
        CommitMadePayload? made = published.LastOrDefault(stored => stored.Kind == EventKinds.CommitMade) is StoredEvent commit
            ? ReadPayload(commit.PayloadJson, EventJson.Default.CommitMadePayload)
            : null;

        // Feature 0036, AC-9: a push made at the stop before an opening that was refused still counts, as does a pull request opened there.
        if (pushed is null && published.LastOrDefault(stored => stored.Kind == EventKinds.BranchPushed) is StoredEvent push
            && ReadPayload(push.PayloadJson, EventJson.Default.BranchPushedPayload) is BranchPushedPayload payload)
        {
            PushItem row = EventProjection.PushOf(0, payload, push.At);
            pushed = new PushMade(row.Remote, row.Branch, row.Destination, payload.Commit, row.ShortCommit, payload.HooksRan, payload.SetUpstream, push.At) { WithoutHooks = row.WithoutHooks };
        }

        IReadOnlyList<StoredEvent> openings = started.Count == 1
            ? await store.ReadEventsAsync(entry.Id, long.MaxValue, 1, [EventKinds.PullRequestOpened], cancellationToken).ConfigureAwait(false)
            : [];
        PublishedPullRequest? pullRequest = PublishedOf(entry, openedAtStop: openings.Count == 1 && openings[0].Seq > started[0].Seq);
        bool withoutHooks = pushed?.WithoutHooks == true || published.Any(LeftHooksOut);
        return pushed is null
            ? PublishOutput.Of(made is not null, made?.Commit, pushed: false, remote: null, made?.Branch, pullRequest, withoutHooks)
            : PublishOutput.Of(made is not null, pushed.Commit, pushed: true, pushed.Remote, pushed.Branch, pullRequest, withoutHooks);
    }

    /// <summary>Every commit and push recorded after <paramref name="afterSeq"/>, oldest first.</summary>
    private async Task<IReadOnlyList<StoredEvent>> ReadPublishedAsync(string threadId, long afterSeq, CancellationToken cancellationToken)
    {
        List<StoredEvent> found = [];
        long before = long.MaxValue;
        while (true)
        {
            IReadOnlyList<StoredEvent> page = await store.ReadEventsAsync(threadId, before, WorkflowEventPage, [EventKinds.CommitMade, EventKinds.BranchPushed], cancellationToken).ConfigureAwait(false);
            found.InsertRange(0, page.Where(stored => stored.Seq > afterSeq));
            if (page.Count < WorkflowEventPage || page[0].Seq <= afterSeq)
            {
                return found;
            }

            before = page[0].Seq;
        }
    }

    private static bool LeftHooksOut(StoredEvent stored) => stored.Kind == EventKinds.CommitMade
        ? ReadPayload(stored.PayloadJson, EventJson.Default.CommitMadePayload)?.WithoutHooks == true
        : ReadPayload(stored.PayloadJson, EventJson.Default.BranchPushedPayload)?.WithoutHooks == true;

    /// <summary>
    /// A thread held at a publish step when the app stopped (AC-2): the step's execution again, from its <c>step_started</c>.
    /// False when the cursor is not at a publish step or that is not the last step begun, and the thread is recovered as any
    /// other thread that needed the user.
    /// </summary>
    private async Task<bool> LoadPublishAsync(ThreadEntry entry, CancellationToken cancellationToken)
    {
        if (entry.Workflow is not { Current: PublishBlock step })
        {
            return false;
        }

        IReadOnlyList<StoredEvent> started = await store.ReadEventsAsync(entry.Id, long.MaxValue, 1, [EventKinds.StepStarted], cancellationToken).ConfigureAwait(false);
        if (started.Count == 0 || ReadPayload(started[0].PayloadJson, EventJson.Default.StepStartedPayload) is not { Step: string begun } || begun != step.StepId)
        {
            return false;
        }

        entry.PublishExecution = started[0].StepExecutionId;
        return true;
    }

    /// <summary>A push of the thread's is running: Finish and Stop at its publish stop wait for its outcome, refused until then.</summary>
    private static bool PushRunning(ThreadEntry entry) => entry.PushGate.CurrentCount == 0;

    private static PushUnavailable UnavailableOf(string code) => code switch
    {
        PushUnavailableCodes.NoRemote => PushUnavailable.NoRemote,
        PushUnavailableCodes.SeveralRemotes => PushUnavailable.SeveralRemotes,
        PushUnavailableCodes.UpstreamNameDiffers => PushUnavailable.UpstreamNameDiffers,
        PushUnavailableCodes.Detached => PushUnavailable.Detached,
        PushUnavailableCodes.NotOnBranch => PushUnavailable.NotOnBranch,
        PushUnavailableCodes.NoCommits => PushUnavailable.NoCommits,
        PushUnavailableCodes.InvalidName => PushUnavailable.InvalidName,
        PushUnavailableCodes.GitUnavailable => PushUnavailable.GitUnavailable,
        PushUnavailableCodes.RepositoryUnsupported => PushUnavailable.RepositoryUnsupported,
        PushUnavailableCodes.ConfigurationInTree => PushUnavailable.ConfigurationInTree,
        PushUnavailableCodes.ProgramInTree => PushUnavailable.ProgramInTree,
        PushUnavailableCodes.TimedOut => PushUnavailable.TimedOut,
        _ => PushUnavailable.Failed,
    };

    internal static PushRefusal PushRefusalOf(string code) => code switch
    {
        PushCodes.RejectedNonFastForward => PushRefusal.RejectedNonFastForward,
        PushCodes.RejectedRemote => PushRefusal.RejectedRemote,
        PushCodes.AuthFailed => PushRefusal.AuthFailed,
        PushCodes.Unreachable => PushRefusal.Unreachable,
        PushCodes.TimedOut => PushRefusal.TimedOut,
        PushCodes.Cancelled => PushRefusal.Cancelled,
        PushCodes.NoDestination => PushRefusal.Unavailable,
        PushCodes.BranchMoved => PushRefusal.BranchMoved,
        PushCodes.HooksChanged => PushRefusal.HooksChanged,
        PushCodes.HooksNotChanged => PushRefusal.HooksNotChanged,
        PushCodes.GitUnavailable => PushRefusal.GitUnavailable,
        PushCodes.RepositoryUnsupported => PushRefusal.RepositoryUnsupported,
        PushCodes.ConfigurationInTree => PushRefusal.ConfigurationInTree,
        PushCodes.ProgramInTree => PushRefusal.ProgramInTree,
        PushCodes.ProgramLeftOut => PushRefusal.ProgramLeftOut,
        PushCodes.DestinationChanged => PushRefusal.DestinationChanged,
        PushCodes.LfsAddressChanged => PushRefusal.LfsAddressChanged,
        _ => PushRefusal.Failed,
    };

    /// <summary>The fixed code a refusal Saffron made itself is logged under, before git ran.</summary>
    private static string CodeOf(PushRefusal reason) => reason switch
    {
        PushRefusal.Unavailable => "unavailable",
        PushRefusal.NothingToPush => "nothing_to_push",
        PushRefusal.ThreadWorking => "thread_working",
        PushRefusal.HooksNotAnswered => "hooks_not_answered",
        PushRefusal.HooksAnswerChanged => "hooks_answer_changed",
        PushRefusal.BranchMoved => PushCodes.BranchMoved,
        PushRefusal.DestinationChanged => PushCodes.DestinationChanged,
        PushRefusal.Cancelled => PushCodes.Cancelled,
        PushRefusal.CommitsNotMadeBySaffron => "commits_not_made_by_saffron",
        _ => PushCodes.Failed,
    };

    // Feature 0035, AC-14: outcome codes, the remote's name, whether hooks ran and milliseconds; never a URL, a credential, a
    // branch, git's words or a hook's output.
    [LoggerMessage(EventId = 1253, Level = LogLevel.Information, Message = "Branch pushed to remote {Remote}: hooks ran {HooksRan}, set upstream {SetUpstream}, {Milliseconds} ms")]
    private static partial void PushWritten(ILogger logger, string remote, bool hooksRan, bool setUpstream, long milliseconds);

    [LoggerMessage(EventId = 1254, Level = LogLevel.Warning, Message = "Branch not pushed: {Code}, remote {Remote}, hooks ran {HooksRan}, {Milliseconds} ms")]
    private static partial void PushNotMade(ILogger logger, string code, string remote, bool hooksRan, long milliseconds);

    [LoggerMessage(EventId = 1255, Level = LogLevel.Error, Message = "A branch was pushed and the thread could not record it")]
    private static partial void PushNotRecorded(ILogger logger);

    [LoggerMessage(EventId = 1256, Level = LogLevel.Information, Message = "Push switch set for a project: {On}")]
    private static partial void PushSwitchSet(ILogger logger, bool on);

    [LoggerMessage(EventId = 1257, Level = LogLevel.Information, Message = "A publish step was reached: {Outcome}")]
    private static partial void PublishStepReached(ILogger logger, string outcome);

    [LoggerMessage(EventId = 1258, Level = LogLevel.Information, Message = "A publish step completed: pushed {Pushed}")]
    private static partial void PublishCompleted(ILogger logger, bool pushed);

    [LoggerMessage(EventId = 1259, Level = LogLevel.Information, Message = "A publish step was stopped")]
    private static partial void PublishStopped(ILogger logger);

    [LoggerMessage(EventId = 1260, Level = LogLevel.Warning, Message = "A publish step held after a commit or push could not complete: {Block}")]
    private static partial void PublishNotCompleted(ILogger logger, SendBlock block);
}
