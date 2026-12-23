using Saffron.Contracts.Threads;
using Saffron.Core.Providers;
using Saffron.Core.Storage;
using Saffron.Core.Workflows;

namespace Saffron.Core.Threads;

/// <summary>
/// The end of a turn that could not be made as it was (issue #67; ADR 0069, amendment 8). A question the store does not take is not
/// asked: the workflow goes back to the step that ran, and the thread is Failed there, with Retry.
/// </summary>
internal sealed partial class ThreadEngine
{
    private const string TurnThrewCode = "turn_threw";

    /// <summary>What a turn's end that must be made again leaves to the one made in its place.</summary>
    /// <param name="Closes">The writes that close the turn's message, calls and requests, which are closed in memory already.</param>
    /// <param name="Leaves">The state the store has the thread in.</param>
    /// <param name="Threw">It threw as it was made; else the store did not take it.</param>
    private sealed record UnmadeEnd(IReadOnlyList<WriteOp> Closes, ThreadState Leaves, bool Threw);

    /// <summary>The project commands card <c>command-finder</c>'s end asks: its writes, and what puts the thread's commands back.</summary>
    private sealed record CardAsked(IReadOnlyList<WriteOp> Ops, Action Undo);

    /// <summary>
    /// Ends a turn: never throws, and never leaves the thread working, or at a question that is not in the store.
    /// </summary>
    /// <remarks>What it is given is as for <see cref="MakeEndAsync"/>.</remarks>
    private async Task FinishAsync(
        ThreadEntry entry, ActiveTurn turn, string stepExecutionId, TurnEnd end, int characters, ThreadStateReason? between = null, IReadOnlyList<WriteOp>? carried = null,
        CardAsked? asksCard = null)
    {
        if (await MakeEndAsync(entry, turn, stepExecutionId, end, characters, between, carried, asksCard).ConfigureAwait(false) is not UnmadeEnd unmade)
        {
            return;
        }

        if (Signals.BeforeEndMadeAgain is Func<Task> before)
        {
            await before().ConfigureAwait(false);
        }

        TurnEnd failed = !unmade.Threw ? new Failed(RunErrorKind.StorageFailed, Retryable: true, RetryAfter: null, StoreWriteFailedCode)
            : end is Failed ? end
            : new Failed(RunErrorKind.Interrupted, Retryable: true, RetryAfter: null, TurnThrewCode);
        if (await MakeEndAsync(entry, turn, stepExecutionId, failed, characters, carried: unmade.Closes, leaves: unmade.Leaves).ConfigureAwait(false) is null)
        {
            return;
        }

        // It throws however it is made: nothing is written. A restart finds the thread working, and ends it as failed too.
        OwedNotification owed;
        using (entry.Enter())
        {
            entry.State = ThreadState.Failed;
            entry.Reason = ThreadStateReason.None;
            entry.Turn = null;
            entry.QuestionUnsaved = false;
            entry.Failure = Card(RunErrorKind.Interrupted, retryable: true, retryAfter: null, entry.FinishedCalls, entry.Agent, TurnThrewCode);
            owed = OweNotification(entry);
            Post(entry, new FailureChanged(entry.Failure));
            Post(entry, new HeaderChanged(Header(entry)));
            Post(entry, new ComposerChanged(Composer(entry)));
        }

        catalog.RowChanged(entry);
        await NotifyAsync(entry, owed).ConfigureAwait(false);
    }

    /// <summary>What a turn's end changes that the next one must find as it was, taken before it is made. Under the thread's lock.</summary>
    private sealed class EndUndo(ThreadEntry entry)
    {
        private readonly WorkflowMemory? _memory = entry.Workflow is ThreadWorkflow workflow ? new WorkflowMemory(workflow) : null;
        private readonly StepHeaderItem? _header = entry.Workflow?.Header;
        private readonly string? _session = entry.Session;

        /// <remarks>
        /// <see cref="ThreadEntry.QuestionUnsaved"/> stays: the thread still says it waits at the question until the end made in this one's
        /// place, and an answer taken before then would begin a step under it.
        /// </remarks>
        public void Apply()
        {
            entry.GateCard = null;
            entry.GateExecution = null;
            entry.PublishExecution = null;
            entry.RoundsRequestSeq = null;
            _memory?.Restore();
            entry.Session = _session;
            if (_header is not null)
            {
                // An open view may have been shown the step handed off, or its loop ended.
                Post(entry, new ItemReplaced(_header));
            }
        }
    }
}
