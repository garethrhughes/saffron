using System.Text.Json;
using Microsoft.Extensions.Logging;
using Saffron.Contracts.Threads;
using Saffron.Contracts.Workspace;
using Saffron.Core.Providers;
using Saffron.Core.Storage;
using Saffron.Core.Workflows;

namespace Saffron.Core.Threads;

/// <summary>
/// Feature 0016, section 4: a workflow thread whose loop's rounds ran out. With <c>on_exhausted: ask</c> it needs the user
/// (<c>rounds_exhausted</c>) until One more round, Accept as it is, or Stop; with <c>fail</c> it is Failed, and Retry, or a
/// message, runs one more round. The card that asks is stream B's.
/// </summary>
internal sealed partial class ThreadEngine
{
    public Task<SendBlock> AnswerRoundsAsync(ThreadId thread, long requestSeq, RoundsAnswer answer, string? note, CancellationToken cancellationToken) =>
        AnswerRoundsAsync(thread, requestSeq, answer, new UserWords(note, []), cancellationToken);

    private Task<SendBlock> AnswerRoundsAsync(ThreadId thread, long requestSeq, RoundsAnswer answer, UserWords note, CancellationToken cancellationToken)
    {
        lifecycle.EnsureReady();
        ThreadEntry? entry = catalog.Find(thread);

        // Issue #36: only One more round takes a note.
        UserWords? message = answer == RoundsAnswer.OneMoreRound && !note.IsEmpty ? note : null;
        return entry is null
            ? Task.FromResult(SendBlock.ThreadBusy)
            : Task.Run(() => ResumeRoundsAsync(entry, answer, RoundsCaller.Answer, requestSeq, message, origin: null, cancellationToken), cancellationToken);
    }

    /// <summary>Who moves a thread whose loop ran out of rounds.</summary>
    private enum RoundsCaller
    {
        /// <summary>The user's answer to the thread's <c>needs_you</c> (<c>rounds_exhausted</c>).</summary>
        Answer,

        /// <summary>Retry on the thread Failed with <c>rounds_exhausted</c>.</summary>
        Retry,

        /// <summary>A message to the thread at rest Failed or Stopped.</summary>
        Message,
    }

    /// <summary>
    /// True when the thread's loop has run out of rounds and the thread is at rest Failed or Stopped: a message runs one more
    /// round (review of stream A, minor 5: read under the lock).
    /// </summary>
    private static bool RoundsRanOut(ThreadEntry entry)
    {
        lock (entry.Gate)
        {
            return CanResumeRounds(entry, RoundsCaller.Message, requestSeq: null);
        }
    }

    /// <summary>
    /// Whether <paramref name="caller"/> may move the thread now: an answer only to the question it asks now, whose
    /// <c>request</c> is <paramref name="requestSeq"/> (infosec L-1 of streams A and B). Under the thread's lock.
    /// </summary>
    private static bool CanResumeRounds(ThreadEntry entry, RoundsCaller caller, long? requestSeq) =>
        !entry.Deleted && !PushRunning(entry) && entry is { Turn: null, Workflow.AwaitsRounds: true } && caller switch
        {
            RoundsCaller.Answer => entry is { QuestionUnsaved: false, State: ThreadState.NeedsYou, Reason: ThreadStateReason.RoundsExhausted }
                && requestSeq is long asked && entry.RoundsRequestSeq == asked,
            RoundsCaller.Retry => entry is { State: ThreadState.Failed, Failure.CanRetry: true },
            _ => entry.State is ThreadState.Failed or ThreadState.Stopped,
        };

    /// <summary>The words of a rounds answer in its <c>decision</c> event.</summary>
    private static string RoundsWord(RoundsAnswer answer) => answer switch
    {
        RoundsAnswer.OneMoreRound => WorkflowDecisions.OneMoreRound,
        RoundsAnswer.Accept => WorkflowDecisions.Accept,
        _ => WorkflowDecisions.Stop,
    };

    /// <summary>
    /// Moves a thread whose loop ran out of rounds (feature 0016, section 4). An answer is written as a <c>decision</c>; a
    /// Retry or a message runs one more round. The user's words (<paramref name="message"/>), with any of the three, are stored as
    /// their message in the same command, and the cursor names them until the round's first agent step has completed: that step is
    /// sent them after what it is given (issue #36). The walk's conditions, skips and cursor go in the same command as the
    /// step's start or the new state. Memory is shown, and the step run, only once the store holds the command; a command the
    /// store refuses puts memory back as it was and the failure goes back to the caller, as an approval's answer does (review of
    /// stream A, Major 1).
    /// </summary>
    /// <param name="waiting">For a Retry: the messages that go with the round, which are in the thread already.</param>
    /// <param name="card">For a Retry: the failure it read, which must still be the thread's.</param>
    private async Task<SendBlock> ResumeRoundsAsync(
        ThreadEntry entry, RoundsAnswer answer, RoundsCaller caller, long? requestSeq, UserWords? message, string? origin, CancellationToken cancellationToken,
        IReadOnlyList<WaitingWords>? waiting = null, FailureCard? card = null)
    {
        // Stop runs nothing, so the provider is not checked for it.
        (RuntimeApproval? approval, SendBlock block) = answer == RoundsAnswer.Stop
            ? (null, SendBlock.None)
            : await TurnBlockAsync(entry, cancellationToken).ConfigureAwait(false);
        ActiveTurn? turn = null;
        string sent = string.Empty;
        string stepExecutionId = string.Empty;
        RunId runId = default;
        ValueTask written;
        RoundsUndo undo;
        long firstSeq;
        OwedNotification owed;
        List<ThreadItem> shown = [];
        using (entry.Enter())
        {
            // A Retry: when the thread has failed again since it was read, what was read there may have been sent (issue #80).
            if (!CanResumeRounds(entry, caller, requestSeq) || (caller == RoundsCaller.Retry && !ReferenceEquals(entry.Failure, card)) || entry.Workflow is not ThreadWorkflow workflow)
            {
                return SendBlock.ThreadBusy;
            }

            ThreadState from = entry.State;
            // Feature 0028, AC-5: at a step held because it is blocked, One more round runs it again and Accept goes on past it.
            Walk? walk = (answer, workflow.Held) switch
            {
                (RoundsAnswer.OneMoreRound, true) => new Walk(workflow.Frames, [], WalkStop.Step),
                (RoundsAnswer.Accept, true) => workflow.Walker.Advance(workflow.Frames, workflow, heedBlocked: false),
                (RoundsAnswer.OneMoreRound, _) => workflow.Walker.NextRound(workflow.Frames, workflow),
                (RoundsAnswer.Accept, _) => workflow.Walker.LeaveLoop(workflow.Frames, workflow),
                _ => null,
            };
            if (walk is { Stop: WalkStop.Step } && block != SendBlock.None)
            {
                return block;
            }

            undo = new RoundsUndo(entry, workflow);
            try
            {
                firstSeq = entry.NextSeq;
                entry.RoundsRequestSeq = null;
                List<WriteOp> ops = [];
                if (caller == RoundsCaller.Answer)
                {
                    DecisionPayload decision = new(CallId: null, requestSeq, RoundsWord(answer), Permissions.PermissionBy.User, Rule: null, Scope: null, NoteChars: message?.Words.Length ?? 0, Note: null, WorkflowDecisions.RoundsExhausted);
                    ops.Add(new AppendEvent(NewEvent(entry, EventKinds.Decision, JsonSerializer.Serialize(decision, EventJson.Default.DecisionPayload), stepExecutionId: null)));
                }

                // The card goes only once the store holds the move (below).
                entry.Failure = null;
                if (walk is null)
                {
                    // Stop: the thread stops where it is; a later message runs one more round.
                    SetRestingState(entry, from, ThreadState.Stopped, ThreadStateReason.None, ops);
                    entry.StoppedByUser = true;
                }
                else
                {
                    workflow.Apply(walk, returned: null);
                    foreach (WaitingWords words in waiting ?? [])
                    {
                        // ADR 0069, amendment 6: a message that failed here is in the thread already; its round takes its words now.
                        if (!workflow.Notes.Any(note => note.Seq == words.Seq))
                        {
                            (workflow.Notes, workflow.NotesGiven) = ([.. workflow.Notes, new RoundNote(words.Seq, words.Said.ToSend())], false);
                        }
                    }

                    if (message is not null)
                    {
                        SayForNextAgent(entry, workflow, message, origin, ops, shown);
                    }

                    if (walk.Stop == WalkStop.Step)
                    {
                        turn = new ActiveTurn(new CancellationTokenSource()) { Approval = approval };
                        entry.Turn = turn;
                        entry.State = ThreadState.Working;
                        entry.Reason = ThreadStateReason.None;
                        PrepareStep(entry, begins: true, ops);
                        ops.Add(new SetWorkflowCursor(entry.Id, workflow.CursorJson()));
                        sent = workflow.ToSend();
                        (stepExecutionId, runId, _) = BeginTurn(entry, text: null, from, ops, given: workflow.Running is null ? null : sent.Length, walked: walk);
                        ops.Add(new UpdateThreadState(entry.Id, ThreadState.Working, ThreadStateReason.None, time.GetUtcNow()));
                        if (workflow.Running is not null)
                        {
                            // A run or report step has no header; the last agent step's is shown already.
                            shown.Add(workflow.Header!);
                        }
                    }
                    else
                    {
                        AppendWalk(entry, walk, stepExecutionId: null, ops);
                        ops.Add(new SetWorkflowCursor(entry.Id, workflow.CursorJson()));
                        (ThreadState to, ThreadStateReason reason) = RestAfterWalk(entry, workflow, walk, stepExecutionId: null, ops, shown);
                        SetRestingState(entry, from, to, reason, ops);
                    }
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

        // Shown once stored, in one batch; an observer that subscribed after the seqs were given out read the rows from the store.
        ShowAnswered(entry, undo, shown, firstSeq, turn);
        bool failed;
        string failedCode;
        using (entry.Enter())
        {
            failed = entry.Failure is not null;
            failedCode = FailedLoopCode(entry.Workflow);
        }

        await NotifyAsync(entry, owed).ConfigureAwait(false);

        // Logged once the store holds the move (review of stream A, nit).
        string word = RoundsWord(caller == RoundsCaller.Answer ? answer : RoundsAnswer.OneMoreRound);
        RoundsAnswered(logger, word, caller == RoundsCaller.Answer);
        if (failed)
        {
            LogTurnFailed(logger, RunErrorKind.RoundsExhausted, failedCode);
        }

        catalog.RowChanged(entry);
        if (turn is not null)
        {
            ActiveTurn running = turn;
            _ = Task.Run(() => RunTurnAsync(entry, running, sent, stepExecutionId, runId), CancellationToken.None);
        }

        return SendBlock.None;
    }

    /// <summary>
    /// The user's words as a message, which wait as a note for the next agent step to run (issue #36); empty ones are shown and sent
    /// to none. The caller writes the cursor. Under the thread's lock.
    /// </summary>
    private void SayForNextAgent(ThreadEntry entry, ThreadWorkflow workflow, UserWords message, string? origin, List<WriteOp> ops, List<ThreadItem> shown)
    {
        bool retried = origin == MessageOrigins.Retry;
        MessagePayload words = new(MessageRoles.User, message.Words, Origin: origin, Note: retried ? message.Words : null) { Attachments = message.Kept() };
        StoredEvent said = NewEvent(entry, EventKinds.Message, JsonSerializer.Serialize(words, EventJson.Default.MessagePayload), stepExecutionId: null);
        ops.Add(new AppendEvent(said));
        shown.Add(EventProjection.UserItem(said.Seq, message, retried ? said.At : null));
        if (!message.IsEmpty)
        {
            (workflow.Notes, workflow.NotesGiven) = ([.. workflow.Notes, new RoundNote(said.Seq, message.ToSend())], false);
        }
    }

    /// <summary>Where a Failed thread's cursor waits for the user (ADR 0069, amendment 6).</summary>
    private enum QuestionPlace
    {
        /// <summary>At none: the thread is not at rest Failed, or its cursor is at a step or the end.</summary>
        None,

        /// <summary>At a gate.</summary>
        Gate,

        /// <summary>At a loop that asks how to go on, or at a blocked step outside a loop.</summary>
        Rounds,

        /// <summary>At a loop whose file says <c>on_exhausted: fail</c>, which never asks: its Retry is one more round.</summary>
        FailingLoop,
    }

    /// <summary>As <see cref="FailedPlace"/>, taking the thread's lock.</summary>
    private static QuestionPlace FailedAt(ThreadEntry entry)
    {
        lock (entry.Gate)
        {
            return FailedPlace(entry);
        }
    }

    /// <summary>
    /// The question the thread is Failed at, from its cursor and the loop's own <c>on_exhausted</c>, never from what failed last.
    /// Under the thread's lock.
    /// </summary>
    private static QuestionPlace FailedPlace(ThreadEntry entry)
    {
        if (entry.Deleted || PushRunning(entry) || entry is not { Turn: null, State: ThreadState.Failed, Workflow: ThreadWorkflow workflow })
        {
            return QuestionPlace.None;
        }

        if (workflow.Gate is not null)
        {
            return QuestionPlace.Gate;
        }

        return !workflow.AwaitsRounds ? QuestionPlace.None
            : workflow.Walker.ExhaustedLoop(workflow.Frames) is { OnExhausted: OnExhausted.Fail } ? QuestionPlace.FailingLoop
            : QuestionPlace.Rounds;
    }

    /// <summary>What the user said that a turn of the thread was to send, by its message's seq.</summary>
    private sealed record WaitingWords(long Seq, UserWords Said);

    /// <summary>What a failed thread's turns were to send since it last got somewhere.</summary>
    /// <param name="Words">
    /// The user's words to send again, oldest first: typed as a message or with a Retry, had by no session, with no newer turn that began or
    /// may have, and not stopped by the user.
    /// </param>
    /// <param name="Newest">The newest message the user typed, whether or not a session has it; null for none.</param>
    /// <param name="GivenNeverHad">The running workflow step's agent never had what the step is given.</param>
    private readonly record struct Waiting(IReadOnlyList<WaitingWords> Words, WaitingWords? Newest, bool GivenNeverHad);

    /// <summary>
    /// The user's words that may have to be sent again (issue #80). At a question: those after its <c>request</c>, or after the
    /// <c>error</c> of a loop that fails. Elsewhere: those after the last step that completed, if no question came later.
    /// </summary>
    /// <param name="workflow">The thread is a workflow's: its first message is the task, which a step is given and is not such words.</param>
    private async Task<Waiting> WaitingAsync(string threadId, QuestionPlace at, bool workflow, CancellationToken cancellationToken)
    {
        // The turn that just failed is in memory before its end is in the store.
        await store.FlushAsync(cancellationToken).ConfigureAwait(false);
        long before = long.MaxValue;
        List<WaitingWords> words = [];
        WaitingWords? newest = null;
        WaitingWords? first = null;
        bool? givenNeverHad = null;

        // Read newest first. Of the turn whose events are being read: how it ended, and whether the step was sent all it is given again.
        StepFinishedPayload? end = null;
        bool refused = false;
        bool whole = false;

        // Of the turns after it: one may have begun, and the user has moved on from what is older; the same of one that had what
        // the step is given (a Retry, or a message that took it along); the user stopped a Retry, which carried all that waited.
        bool movedOn = false;
        bool givenHad = false;
        bool retryStopped = false;
        while (true)
        {
            IReadOnlyList<StoredEvent> page = await store.ReadEventsAsync(
                threadId, before, UserMessagePage, [EventKinds.Message, EventKinds.Request, EventKinds.Error, EventKinds.StepStarted, EventKinds.StepFinished], cancellationToken).ConfigureAwait(false);
            foreach (StoredEvent stored in page.Reverse())
            {
                // A copy an earlier build could not read started nothing, though that build recorded no more than the error.
                bool neverBegan = refused || end?.SessionBegan == false;
                switch (stored.Kind)
                {
                    case EventKinds.Message when ReadPayload(stored.PayloadJson, EventJson.Default.MessagePayload) is { Role: MessageRoles.User } message && message.Origin != MessageOrigins.AskedAgain:
                        bool typed = message.Origin is null;
                        bool stopped = end?.Stopped == true;
                        movedOn |= !neverBegan;
                        givenHad |= (!typed || whole) && !neverBegan;
                        retryStopped |= !typed && stopped;
                        UserWords read = message.Said();
                        WaitingWords? said = !typed && read.IsEmpty ? null : new WaitingWords(stored.Seq, read);
                        newest ??= typed ? said : null;
                        first = typed ? said : first;
                        if (said is not null && !movedOn && !stopped && !retryStopped)
                        {
                            words.Add(said);
                        }

                        (end, refused, whole) = (null, false, false);
                        break;
                    case EventKinds.StepStarted when ReadPayload(stored.PayloadJson, EventJson.Default.StepStartedPayload) is { } started:
                        whole |= started.Resumed == false;
                        if (started.Begins == true)
                        {
                            givenNeverHad ??= (neverBegan || started.Resumed == true) && !givenHad;
                        }

                        break;
                    case EventKinds.StepFinished:
                        end = ReadPayload(stored.PayloadJson, EventJson.Default.StepFinishedPayload);
                        if (at == QuestionPlace.None && end?.Outcome == StepOutcomes.Completed)
                        {
                            return Found();
                        }

                        break;
                    case EventKinds.Error when ReadPayload(stored.PayloadJson, EventJson.Default.ErrorPayload) is ErrorPayload error:
                        RunErrorKind? kind = RunErrorNames.Parse(error.Kind);
                        if (kind == RunErrorKind.RoundsExhausted)
                        {
                            return Found();
                        }

                        refused |= kind == RunErrorKind.WorkflowCopyUnreadable;
                        break;
                    case EventKinds.Request when ReadPayload(stored.PayloadJson, EventJson.Default.RequestPayload) is { Kind: WorkflowDecisions.Gate or WorkflowDecisions.RoundsExhausted }:
                        return Found();
                    default:
                        break;
                }
            }

            if (page.Count < UserMessagePage)
            {
                if (at != QuestionPlace.None)
                {
                    return new Waiting([], Newest: null, GivenNeverHad: false);
                }

                if (workflow && first is not null)
                {
                    words.Remove(first);
                }

                return Found();
            }

            before = page[0].Seq;
        }

        Waiting Found()
        {
            words.Reverse();
            return new Waiting(words, newest, givenNeverHad == true);
        }
    }

    /// <summary>
    /// ADR 0069, amendment 6: Retry where the user's answer is due, with no message of theirs waiting, asks again, with a new
    /// <c>request</c>, and starts nothing: no task begins before the sign-off that stands before it. The note is for the next agent step to run. In one write; one the
    /// store refuses leaves the thread as it was.
    /// </summary>
    private async Task<SendBlock> AskAgainAsync(ThreadEntry entry, UserWords note, CancellationToken cancellationToken)
    {
        (long, RequestPayload Request)? last = await LastRoundsRequestAsync(entry.Id, cancellationToken).ConfigureAwait(false);
        ValueTask written;
        RoundsUndo undo;
        long firstSeq;
        OwedNotification owed;
        List<ThreadItem> shown = [];
        using (entry.Enter())
        {
            if (FailedPlace(entry) is not (QuestionPlace.Gate or QuestionPlace.Rounds) || entry.Workflow is not ThreadWorkflow workflow)
            {
                return SendBlock.ThreadBusy;
            }

            undo = new RoundsUndo(entry, workflow);
            try
            {
                firstSeq = entry.NextSeq;
                List<WriteOp> ops = [];
                SayForNextAgent(entry, workflow, note, MessageOrigins.Retry, ops, shown);
                ops.Add(new SetWorkflowCursor(entry.Id, workflow.CursorJson()));
                entry.Failure = null;
                ThreadStateReason reason = ThreadStateReason.Gate;
                if (workflow.Gate is not null)
                {
                    EnterGate(entry, workflow, ops);
                }
                else
                {
                    if (last is not null)
                    {
                        TakeLoopEnd(workflow, last.Value.Request);
                    }

                    AskRounds(entry, stepExecutionId: null, ops);
                    reason = ThreadStateReason.RoundsExhausted;
                }

                SetRestingState(entry, ThreadState.Failed, ThreadState.NeedsYou, reason, ops);
                owed = OweNotification(entry);
                written = Queue(new WriteCommand(ops, Flush: true));
            }
#pragma warning disable CA1031 // As in ResumeRoundsAsync: whatever was thrown, the thread stays as it was (issue #56).
            catch (Exception failure)
#pragma warning restore CA1031
            {
                PutBackHeldStep(entry, undo.Apply, turn: null, failure);
                return SendBlock.NotSaved;
            }
        }

        if (!await MoveWrittenAsync(entry, written, undo, turn: null).ConfigureAwait(false))
        {
            return SendBlock.NotSaved;
        }

        ShowAnswered(entry, undo, shown, firstSeq, turn: null);
        await NotifyAsync(entry, owed).ConfigureAwait(false);
        catalog.RowChanged(entry);
        return SendBlock.None;
    }

    /// <summary>
    /// What a move of a thread at rest at a workflow's question (a loop whose rounds ran out, a gate or a publish step) changes, as it was
    /// before, to put back when the store refuses it.
    /// </summary>
    private sealed class RoundsUndo(ThreadEntry entry, ThreadWorkflow workflow)
    {
        private readonly WorkflowMemory _memory = new(workflow);
        private readonly ThreadState _state = entry.State;
        private readonly ThreadStateReason _reason = entry.Reason;
        private readonly bool _stoppedByUser = entry.StoppedByUser;
        private readonly FailureCard? _failure = entry.Failure;
        private readonly GateCard? _gate = entry.GateCard;
        private readonly string? _gateExecution = entry.GateExecution;
        private readonly string? _publishExecution = entry.PublishExecution;
        private readonly long? _roundsRequest = entry.RoundsRequestSeq;
        private readonly bool _questionUnsaved = entry.QuestionUnsaved;
        private readonly string? _notification = entry.Notification;
        private readonly UserWait? _wait = entry.Wait;

        /// <summary>The thread had a card, which the stored move takes away.</summary>
        public bool HadFailure => _failure is not null;

        public void Apply()
        {
            _memory.Restore();
            entry.State = _state;
            entry.Reason = _reason;
            entry.StoppedByUser = _stoppedByUser;
            entry.Failure = _failure;
            entry.GateCard = _gate;
            entry.GateExecution = _gateExecution;
            entry.PublishExecution = _publishExecution;
            entry.RoundsRequestSeq = _roundsRequest;
            entry.QuestionUnsaved = _questionUnsaved;
            entry.Notification = _notification;
            TakeUpWait(entry, _wait);
            entry.Turn = null;
        }
    }

    /// <summary>A thread at rest moves to <paramref name="to"/>, written when the state or its reason changes. Under the thread's lock.</summary>
    private void SetRestingState(ThreadEntry entry, ThreadState from, ThreadState to, ThreadStateReason reason, List<WriteOp> ops)
    {
        if (from != to || entry.Reason != reason)
        {
            ops.Add(new AppendEvent(NewEvent(entry, EventKinds.StateChanged, StateChanged(from, to, reason), stepExecutionId: null)));
            ops.Add(new UpdateThreadState(entry.Id, to, reason, time.GetUtcNow()));
        }

        entry.State = to;
        entry.Reason = reason;
    }

    // Feature 0016, AC-12: the answer's word only; never a step id, a condition or a value.
    [LoggerMessage(EventId = 1106, Level = LogLevel.Information, Message = "A workflow loop whose rounds ran out goes on: {Answer} (asked: {Asked})")]
    private static partial void RoundsAnswered(ILogger logger, string answer, bool asked);
}
