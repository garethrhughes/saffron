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
    public Task<SendBlock> AnswerRoundsAsync(ThreadId thread, RoundsAnswer answer, CancellationToken cancellationToken)
    {
        lifecycle.EnsureReady();
        ThreadEntry? entry = catalog.Find(thread);
        return entry is null
            ? Task.FromResult(SendBlock.ThreadBusy)
            : Task.Run(() => ResumeRoundsAsync(entry, answer, asked: true, message: null, origin: null, note: null, cancellationToken), cancellationToken);
    }

    /// <summary>True when the thread's loop has run out of rounds and the thread is resting Failed or Stopped: a Retry or a message runs one more round.</summary>
    private static bool RoundsRanOut(ThreadEntry entry)
    {
        lock (entry.Gate)
        {
            return entry is { Turn: null, State: ThreadState.Failed or ThreadState.Stopped, Workflow.Exhausted: true };
        }
    }

    /// <summary>The words of a rounds answer in its <c>decision</c> event.</summary>
    private static string RoundsWord(RoundsAnswer answer) => answer switch
    {
        RoundsAnswer.OneMoreRound => WorkflowDecisions.OneMoreRound,
        RoundsAnswer.Accept => WorkflowDecisions.Accept,
        _ => WorkflowDecisions.Stop,
    };

    /// <summary>
    /// Moves a thread whose loop ran out of rounds (feature 0016, section 4). <paramref name="asked"/>: the user's answer to
    /// the thread's <c>needs_you</c>, written as a <c>decision</c>; otherwise a Retry or a message to the thread resting Failed
    /// or Stopped, which runs one more round and is stored as the user's message (<paramref name="message"/>) and sent after
    /// the step's own. The walk's conditions, skips and cursor go in the same command as the step's start or the new state.
    /// </summary>
    private async Task<SendBlock> ResumeRoundsAsync(
        ThreadEntry entry, RoundsAnswer answer, bool asked, string? message, string? origin, string? note, CancellationToken cancellationToken)
    {
        (RuntimeApproval approval, SendBlock block) = await TurnBlockAsync(entry, cancellationToken).ConfigureAwait(false);
        ActiveTurn? turn = null;
        string sent = string.Empty;
        string stepExecutionId = string.Empty;
        RunId runId = default;
        ThreadRow row;
        ValueTask written;
        using (entry.Enter())
        {
            bool waiting = entry is { State: ThreadState.NeedsYou, Reason: ThreadStateReason.RoundsExhausted };
            if (entry.Deleted || entry.Turn is not null || entry.Workflow is not { Exhausted: true } workflow
                || asked != waiting || (!asked && entry.State is not (ThreadState.Failed or ThreadState.Stopped)))
            {
                return SendBlock.ThreadBusy;
            }

            ThreadState from = entry.State;
            Walk? walk = answer switch
            {
                RoundsAnswer.OneMoreRound => workflow.Walker.NextRound(workflow.Frames, workflow),
                RoundsAnswer.Accept => workflow.Walker.LeaveLoop(workflow.Frames, workflow),
                _ => null,
            };
            if (walk is { Stop: WalkStop.Step } && block != SendBlock.None)
            {
                return block;
            }

            List<WriteOp> ops = [];
            if (asked)
            {
                DecisionPayload decision = new(CallId: null, RequestSeq: null, RoundsWord(answer), Permissions.PermissionBy.User, Rule: null, Scope: null, NoteChars: 0, Note: null, WorkflowDecisions.RoundsExhausted);
                ops.Add(new AppendEvent(NewEvent(entry, EventKinds.Decision, JsonSerializer.Serialize(decision, EventJson.Default.DecisionPayload), stepExecutionId: null)));
            }

            ClearFailure(entry);
            if (walk is null)
            {
                // Stop: the thread stops where it is; a later message runs one more round.
                SetRestingState(entry, from, ThreadState.Stopped, ThreadStateReason.None, ops);
            }
            else
            {
                workflow.Apply(walk, returned: null);
                if (walk.Stop == WalkStop.Step)
                {
                    turn = new ActiveTurn(new CancellationTokenSource()) { Approval = approval };
                    entry.Turn = turn;
                    entry.State = ThreadState.Working;
                    entry.Reason = ThreadStateReason.None;
                    PrepareStep(entry, begins: true, ops);
                    ops.Add(new SetWorkflowCursor(entry.Id, workflow.CursorJson()));
                    string composed = workflow.Compose();
                    sent = string.IsNullOrEmpty(message) ? composed : composed + "\n\n" + message;
                    long userSeq = entry.NextSeq;
                    (stepExecutionId, runId, DateTimeOffset sentAt) = BeginTurn(entry, message, from, ops, origin, note, given: sent.Length, walked: walk);
                    ops.Add(new UpdateThreadState(entry.Id, ThreadState.Working, ThreadStateReason.None, time.GetUtcNow()));
                    if (message is not null)
                    {
                        Post(entry, new ItemsAppended([origin == MessageOrigins.Retry ? new UserMessageItem(userSeq, note ?? string.Empty, IsRetry: true, sentAt) : new UserMessageItem(userSeq, message)]));
                    }

                    Post(entry, new ItemsAppended([workflow.Header!]));
                }
                else
                {
                    AppendWalk(entry, walk, stepExecutionId: null, ops);
                    ops.Add(new SetWorkflowCursor(entry.Id, workflow.CursorJson()));
                    if (walk.Stop == WalkStop.Fail)
                    {
                        FailRoundsExhausted(entry, stepExecutionId: null, ops);
                    }

                    (ThreadState to, ThreadStateReason reason) = walk.Stop switch
                    {
                        WalkStop.Ask => (ThreadState.NeedsYou, ThreadStateReason.RoundsExhausted),
                        WalkStop.Fail => (ThreadState.Failed, ThreadStateReason.None),
                        _ => (ThreadState.Done, ThreadStateReason.None),
                    };
                    SetRestingState(entry, from, to, reason, ops);
                }
            }

            string word = RoundsWord(asked ? answer : RoundsAnswer.OneMoreRound);
            RoundsAnswered(logger, word, asked);
            Post(entry, new HeaderChanged(Header(entry)));
            Post(entry, new ComposerChanged(Composer(entry)));
            row = entry.Row;
            written = Queue(new WriteCommand(ops, Flush: true));
            if (turn is not null && !lifecycle.IsReady)
            {
                turn.Stop(StopReason.Pause);
            }
        }

        catalog.RowChanged(entry, row);
        if (turn is null)
        {
            await written.ConfigureAwait(false);
            return SendBlock.None;
        }

        ActiveTurn running = turn;
        _ = Task.Run(
            async () =>
            {
                try
                {
                    await written.ConfigureAwait(false);
                }
                catch (StoreWriteException)
                {
                    running.Stop(StopReason.StorageFailed);
                }

                await RunTurnAsync(entry, running, sent, stepExecutionId, runId).ConfigureAwait(false);
            },
            CancellationToken.None);
        return SendBlock.None;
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
