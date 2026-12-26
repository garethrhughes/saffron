using System.Threading.Channels;
using Microsoft.Extensions.Logging;
using Saffron.Contracts.Threads;
using Saffron.Contracts.Workspace;
using Saffron.Core.Providers;
using Saffron.Core.Storage;

namespace Saffron.Core.Threads;

/// <summary>
/// The queue (feature 0037; ADR 0077 points 4 to 10): a new thread with no slot is written and waits, having begun nothing; one loop
/// begins the oldest as slots free; Start now begins one over the cap. The loop and Start now meet under the thread's lock, so a
/// thread begins once.
/// </summary>
internal sealed partial class ThreadEngine
{
    /// <summary>The error event's code when a queued thread's own first message cannot be read back: it has nothing to be sent.</summary>
    private const string FirstMessageUnreadableCode = "first_message_unreadable";

    /// <summary>One wake is enough for any number of reasons: a pass looks at everything.</summary>
    private readonly Channel<bool> _queueWakes = Channel.CreateBounded<bool>(new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropWrite, SingleReader = true });

    private readonly CancellationTokenSource _queueStop = new();

    private Task _queueLoop = Task.CompletedTask;

    /// <summary>1 when a pass is owed whatever the provider says; 0 when the wake is only that the provider's card changed.</summary>
    private int _queuePassDue;

    /// <summary>What the last pass held the whole queue for; null when it did not hold. Written by the loop only.</summary>
    private volatile QueueHold? _queueHold;

    /// <summary>What the worktree threads passed over wait for (point 7); null when there is nothing. The loop's own.</summary>
    private QueueHold? _queueAside;

    /// <summary>What the provider's settings held before a begin that could not be written, or that threw; null when none did. The loop's own.</summary>
    private QueueGate? _queueUndone;

    /// <summary>1 while a look for a queue held by the provider is on its way.</summary>
    private int _lookingAgain;

    private enum QueueStep
    {
        /// <summary>The thread works.</summary>
        Begun,

        /// <summary>It can never begin as it is: it is failed, and the next is tried.</summary>
        Failed,

        /// <summary>It is no longer queued, or is being deleted, or the app is closing: nothing was done.</summary>
        Gone,

        /// <summary>The provider is blocked; so is every thread that needs it, or, for the check in a worktree, each that needs that.</summary>
        Held,

        /// <summary>No slot is free after all.</summary>
        NoSlot,

        /// <summary>The store refused the begin: the thread is as it was.</summary>
        NotSaved,
    }

    /// <param name="Block">The block the thread at the head met.</param>
    /// <param name="Before">What the provider's settings held just before it was looked for, so any change since is seen.</param>
    private sealed record QueueHold(SendBlock Block, QueueGate Before);

    /// <summary>
    /// Once the engine is ready (AC-6): the loop, with a pass of its own for a thread the user queues before it runs. The threads that were
    /// queued when the app was last closed are paused by then (AC-18), so it begins none of them.
    /// </summary>
    public void StartQueue()
    {
        WakeQueue();
        _queueLoop = Task.Run(RunQueueAsync, CancellationToken.None);
    }

    /// <summary>
    /// The engine is stopping, and is already marked stopped: no thread begins from here on, a check the loop waits for is given up, and a
    /// begin whose write is on its way is waited for, so the turn it started is there for <see cref="PauseAllAsync"/> to stop.
    /// </summary>
    public async Task EndQueueAsync()
    {
        _queueWakes.Writer.TryComplete();
        await _queueStop.CancelAsync().ConfigureAwait(false);
        await new Hosting.SignalledAwait(_queueLoop, Signals.QueueEndAwaited);
    }

    /// <summary>A slot was freed, a thread was queued or the cap was raised: a pass is owed. Returns at once; may be called under a thread's lock.</summary>
    private void WakeQueue()
    {
        Volatile.Write(ref _queuePassDue, 1);
        _queueWakes.Writer.TryWrite(true);
    }

    /// <summary>
    /// Looks once, quietly, for what the user may have put right outside Saffron, such as a keychain unlocked elsewhere (AC-4): nothing
    /// tells Saffron of it. Only while the queue is held by the provider, and one look at a time. What it finds wakes the loop as any
    /// change of the provider's does.
    /// </summary>
    public Task LookAgainForQueueAsync() =>
        lifecycle.IsReady && _queueHold is not null && Interlocked.CompareExchange(ref _lookingAgain, 1, 0) == 0
            ? Task.Run(LookAgainCoreAsync, CancellationToken.None)
            : Task.CompletedTask;

    private async Task LookAgainCoreAsync()
    {
        try
        {
            await settings.LookAgainAsync(_queueStop.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (_queueStop.IsCancellationRequested)
        {
            // The app is closing.
        }
#pragma warning disable CA1031 // The window gained focus: nobody waits for this, and the next time it does looks again.
        catch (Exception failure)
#pragma warning restore CA1031
        {
            QueueLookFailed(logger, failure.GetType().Name);
        }
        finally
        {
            Volatile.Write(ref _lookingAgain, 0);
        }
    }

    private void OnSlotsChanged() => catalog.WorkingChanged.Publish(true);

    /// <summary>Raised, it may start threads at once; lowered, the pass finds nothing to do and stops none (ADR 0077 point 9).</summary>
    private void OnCapChanged(int cap)
    {
        CapChanged(logger, cap);
        OnSlotsChanged();
        catalog.AllRowsChanged.Publish(null);
        WakeQueue();
    }

    public Task<SendBlock> StartNowAsync(ThreadId thread, CancellationToken cancellationToken)
    {
        lifecycle.EnsureReady();
        ThreadEntry? entry = catalog.Find(thread);
        return entry is null ? Task.FromResult(SendBlock.None) : Task.Run(() => StartNowCoreAsync(entry, cancellationToken), cancellationToken);
    }

    public Task ResumeQueueAsync(CancellationToken cancellationToken) =>
        lifecycle.IsReady ? Task.Run(ResumeQueue, cancellationToken) : Task.CompletedTask;

    /// <summary>
    /// The user resumed what was queued when Saffron last closed (AC-18): the slots wake the loop, which begins them as any other. Safe while
    /// a pass runs, and again: only the first finds any paused.
    /// </summary>
    private void ResumeQueue()
    {
        if (Slots.Resume())
        {
            QueueResumed(logger);
            TellTheQueue();
        }
    }

    private async Task<SendBlock> StartNowCoreAsync(ThreadEntry entry, CancellationToken cancellationToken)
    {
        lock (entry.Gate)
        {
            if (entry.State != ThreadState.Queued || entry.Deleted)
            {
                return SendBlock.ThreadBusy;
            }
        }

        (QueueStep step, SendBlock block) = await BeginQueuedAsync(entry, byUser: true, cancellationToken).ConfigureAwait(false);
        switch (step)
        {
            case QueueStep.Begun:
            case QueueStep.Failed:
                // Failed: its row and its view now say why; there is nothing to refuse. Either way the threads behind it need not wait
                // for it any more, when a refused write had left it at the head with a slot free.
                WakeQueue();
                return SendBlock.None;
            case QueueStep.Held:
                return block;
            case QueueStep.NotSaved:
                // The slot it held for a moment may be one the loop looked for meanwhile (putting it back wakes nothing by itself).
                WakeQueue();
                return SendBlock.NotSaved;
            default:
                return SendBlock.ThreadBusy;
        }
    }

    private async Task RunQueueAsync()
    {
        try
        {
            while (await _queueWakes.Reader.WaitToReadAsync(_queueStop.Token).ConfigureAwait(false))
            {
                while (_queueWakes.Reader.TryRead(out _))
                {
                }

                // The provider's card changes for many reasons, a pass's own look at the keychain among them: only a change that
                // could let a held queue go makes a pass (AC-4).
                bool due = Interlocked.Exchange(ref _queuePassDue, 0) == 1;
                if (!due && !HoldMayBeOver())
                {
                    Signals.QueueWakePassedOver?.Invoke();
                    continue;
                }

                await QueuePassAsync(due).ConfigureAwait(false);
                Signals.QueuePassEnded?.Invoke();
            }
        }
        catch (OperationCanceledException) when (_queueStop.IsCancellationRequested)
        {
            // The app is closing: what is still queued is paused when it is opened again (AC-18).
        }
    }

    /// <summary>Whether anything the last pass stopped at may have gone since: what held the queue, what threads were passed over for, or a begin undone.</summary>
    private bool HoldMayBeOver()
    {
        QueueGate now = settings.QueueGate;

        // The second part: the block came and went between two looks. A runtime not trusted is left out: it is not always on the
        // provider's card, so the two need never be equal; what lifts it (another pin) shows in the gate.
        bool held = _queueHold is QueueHold hold && (now != hold.Before || (now.Block != hold.Block && hold.Block != SendBlock.RuntimeNotTrusted));
        return held || (_queueAside is QueueHold aside && now != aside.Before) || (_queueUndone is QueueGate undone && now != undone);
    }

    /// <summary>
    /// Begins the oldest queued thread for as long as there is one and a slot for it. A worktree thread whose check cannot be made is
    /// passed over, and so is every other that needs it, without asking again: those behind them go on (ADR 0077 points 2 and 7).
    /// </summary>
    /// <param name="due">A slot was freed, a thread was queued or the cap was raised: once no other thread can begin, the oldest passed over is tried again.</param>
    private async Task QueuePassAsync(bool due)
    {
        QueueHold? hold = null;

        // Only while a thread is passed over: once the last of them is deleted or begun by hand, the next one is checked for itself.
        QueueHold? aside = Slots.HasPassedOver ? _queueAside : null;
        QueueGate? undone = null;
        QueueGate before = settings.QueueGate;
        bool told = false;
        if (aside is not null && before != aside.Before)
        {
            // The provider's settings, or git, are not what they were: each is looked at again, in its place.
            Slots.LookAgain();
            (aside, told) = (null, true);
        }

        try
        {
            bool again = due;
            ThreadEntry? last = null;
            while (lifecycle.IsReady && (Slots.Next() ?? (again ? Slots.NextPassedOver() : null)) is ThreadEntry entry)
            {
                // A start claims its place before it is written, and wakes the loop once it is. The last line of defence against
                // going round for ever: a thread tried and still at the head is not tried twice in a pass.
                if (ReferenceEquals(entry, last) || !ReferenceEquals(catalog.Find(new ThreadId(entry.Id)), entry))
                {
                    break;
                }

                last = entry;
                bool triedAgain = Slots.IsPassedOver(entry);
                if (aside is not null && !triedAgain && NeedsTheCheckInAWorktree(entry))
                {
                    Slots.PassOver(entry);
                    told = true;
                    continue;
                }

                before = settings.QueueGate;
                (QueueStep step, SendBlock block) = await BeginQueuedAsync(entry, byUser: false, _queueStop.Token).ConfigureAwait(false);
                if (step == QueueStep.Held && block == SendBlock.IsolationNotChecked)
                {
                    if (_queueAside is null)
                    {
                        QueueHeld(logger, entry.Id, block);
                    }

                    Slots.PassOver(entry);
                    (aside, told, again) = (new QueueHold(block, before), true, false);
                    continue;
                }

                if (step == QueueStep.Held)
                {
                    hold = new QueueHold(block, before);
                    if (_queueHold?.Block != block)
                    {
                        QueueHeld(logger, entry.Id, block);
                    }
                }

                if (step == QueueStep.NotSaved)
                {
                    undone = before;
                }

                if (step is QueueStep.Held or QueueStep.NoSlot or QueueStep.NotSaved)
                {
                    break;
                }

                if (step == QueueStep.Begun && triedAgain)
                {
                    // The check was made after all: the others wait like any thread again.
                    Slots.LookAgain();
                    (aside, told) = (null, true);
                }
            }
        }
        catch (OperationCanceledException) when (_queueStop.IsCancellationRequested)
        {
            // As in the loop.
        }
#pragma warning disable CA1031 // A pass that throws must not end the loop: the threads stay queued, and the next wake tries again.
        catch (Exception failure)
#pragma warning restore CA1031
        {
            undone = before;
            QueuePassFailed(logger, failure.GetType().Name);
        }

        told |= _queueHold?.Block != hold?.Block;
        _queueHold = hold;
        _queueAside = aside;
        _queueUndone = undone;
        if (told)
        {
            TellTheQueue();
        }
    }

    /// <summary>Each queued thread's row and view say what holds it (AC-11, AC-13).</summary>
    private void TellTheQueue()
    {
        catalog.AllRowsChanged.Publish(null);
        PostComposers(catalog.All().Where(static entry => entry.State == ThreadState.Queued));
    }

    /// <summary>As <see cref="TurnBlockAsync"/> asks for it: only an agent's step in a worktree.</summary>
    private static bool NeedsTheCheckInAWorktree(ThreadEntry entry)
    {
        lock (entry.Gate)
        {
            return entry.Workspace is { Kind: WorkspaceKind.Worktree } && !AtOwnStep(entry);
        }
    }

    /// <summary>
    /// Begins a queued thread at the step its walk came to, with <c>queued</c> to <c>working</c> and <c>step_started</c> in one write, once
    /// the provider and the folder are checked as a message's start checks them. Whether it is still queued, and whether the app is
    /// still open, is decided under the thread's lock with the change itself, so the loop, Start now, a deletion and a quit each see the
    /// thread either queued or with a turn.
    /// </summary>
    /// <param name="byUser">
    /// Start now: over the cap if need be, and a project whose folder is gone refuses, leaving the thread queued, as the user is there to
    /// put it back. A worktree that is gone, or a message that cannot be read, fails the thread as the loop does.
    /// </param>
    private async Task<(QueueStep Step, SendBlock Block)> BeginQueuedAsync(ThreadEntry entry, bool byUser, CancellationToken cancellationToken)
    {
        bool agentThread;
        bool ownStep;
        lock (entry.Gate)
        {
            agentThread = entry.Workflow is null;
            ownStep = AtOwnStep(entry);
        }

        // As for the commands card's answer: a run or report step never uses the provider, so only an agent's step checks it. The
        // wait is given up when the app closes: a keychain that does not answer must not hold up the quit.
        RuntimeApproval? approval;
        SendBlock block;
        string? typed;
        try
        {
            (approval, block) = ownStep ? (null, SendBlock.None) : await TurnBlockAsync(entry, cancellationToken).WaitAsync(cancellationToken).ConfigureAwait(false);
            typed = agentThread ? (await LastTypedMessageAsync(entry.Id, cancellationToken).ConfigureAwait(false))?.Said.ToSend() : null;
        }
        catch (OperationCanceledException) when (byUser && !lifecycle.IsReady)
        {
            // Saffron is closing, and its store refuses to be read: the thread stays queued, as one found so under its lock does.
            return (QueueStep.Gone, SendBlock.None);
        }

        List<WriteOp> ops = [];
        CommandsUndo? undo = null;
        long firstSeq = 0;
        HeldStep? begun = null;
        string? problem = null;
        OwedNotification owed = default;
        List<ThreadItem> shown = [];
        ValueTask written;
        try
        {
            using (entry.Enter())
            {
                if (entry.Deleted || entry.State != ThreadState.Queued || entry.Turn is not null || !lifecycle.IsReady)
                {
                    return (QueueStep.Gone, SendBlock.None);
                }

                // The folder is looked at here, not where the provider's check looked, so a folder that has just gone holds up nobody else.
                bool providerBlocked = approval is { Block: not SendBlock.None };
                SendBlock folder = WorkspaceBlock(entry);
                block = block is SendBlock.ProjectMissing or SendBlock.WorktreeRemoved ? SendBlock.None : block;
                problem = providerBlocked || (byUser && folder != SendBlock.None) ? null : QueuedProblem(entry, folder, unsendable: agentThread && typed is null);
                undo = new CommandsUndo(entry);
                if (problem is null)
                {
                    block = block != SendBlock.None ? block : folder;
                    if (block != SendBlock.None)
                    {
                        return (QueueStep.Held, block);
                    }

                    // Last, so that nothing after it can refuse and leave the slot taken.
                    if (!byUser && !Slots.Claim(entry))
                    {
                        return (QueueStep.NoSlot, SendBlock.None);
                    }
                }

                firstSeq = entry.NextSeq;
                if (problem is string code)
                {
                    shown.Add(FailQueued(entry, code, ops));
                }
                else
                {
                    begun = BeginHeldStep(entry, approval, typed, ops);
                    if (begun.Header is StepHeaderItem header)
                    {
                        shown.Add(header);
                    }
                }

                // AC-14: a failure is told; a begin sends nothing, and gives up one an earlier run may have left up.
                owed = OweNotification(entry);
                written = Queue(new WriteCommand(ops, Flush: true));
            }
        }
#pragma warning disable CA1031 // As in HeldStepWrittenAsync: whatever was thrown, the thread is queued again and not left with a slot (infosec, L-3).
        catch (Exception failure) when (undo is not null)
#pragma warning restore CA1031
        {
            PutBackHeldStep(entry, undo.Apply, entry.Turn, failure);
            return NotSaved();
        }

        if (!await HeldStepWrittenAsync(entry, written, undo.Apply, begun?.Turn).ConfigureAwait(false))
        {
            return NotSaved();
        }

        ShowHeldStep(entry, shown, firstSeq, begun?.Turn);
        catalog.RowChanged(entry);
        if (begun is null)
        {
            LogTurnFailed(logger, KindOf(problem!), problem!);
            await NotifyAsync(entry, owed).ConfigureAwait(false);
            return (QueueStep.Failed, SendBlock.None);
        }

        QueuedBegun(logger, entry.Id, byUser);
        RunHeldStep(entry, begun);
        Withdraw(entry, owed.Replaces);
        return (QueueStep.Begun, SendBlock.None);

        (QueueStep Step, SendBlock Block) NotSaved()
        {
            QueuedNotSaved(logger, entry.Id);
            if (problem is not null)
            {
                DropNotification(entry, owed);
            }

            return (QueueStep.NotSaved, SendBlock.NotSaved);
        }
    }

    /// <summary>
    /// Why the thread can never begin as it is, whatever is done elsewhere: its project's folder or its worktree is gone, or is
    /// not the folder it was (<see cref="WorktreeIntact"/>), or its own message cannot be read back. Null when it can. Under the thread's lock.
    /// </summary>
    private string? QueuedProblem(ThreadEntry entry, SendBlock folder, bool unsendable) =>
        folder != SendBlock.None ? ProjectMissingCode
        : entry.Workspace is { Kind: WorkspaceKind.Worktree } workspace && !WorktreeIntact(workspace) ? WorkspaceMissingCode
        : unsendable ? FirstMessageUnreadableCode
        : null;

    private static RunErrorKind KindOf(string problem) => problem == FirstMessageUnreadableCode ? RunErrorKind.StorageFailed : RunErrorKind.WorkspaceMissing;

    /// <summary>
    /// ADR 0077 point 7: a queued thread that cannot begin is failed, having begun nothing: the error and the change of state. Under the
    /// thread's lock; the caller shows it once the store holds it.
    /// </summary>
    private RunErrorItem FailQueued(ThreadEntry entry, string code, List<WriteOp> ops)
    {
        RunErrorKind kind = KindOf(code);
        StoredEvent error = NewEvent(entry, EventKinds.Error, Error(kind, retryable: false, retryAfter: null, code), stepExecutionId: null);
        ops.Add(new AppendEvent(error));
        ops.Add(new AppendEvent(NewEvent(entry, EventKinds.StateChanged, StateChanged(ThreadState.Queued, ThreadState.Failed), stepExecutionId: null)));
        ops.Add(new UpdateThreadState(entry.Id, ThreadState.Failed, ThreadStateReason.None, time.GetUtcNow()));
        entry.State = ThreadState.Failed;
        entry.Reason = ThreadStateReason.None;
        entry.Failure = Card(kind, retryable: false, retryAfter: null, finished: 0, entry.Agent, code);
        return new RunErrorItem(error.Seq, kind, Retryable: false, RetryAfter: null);
    }

    /// <summary>
    /// A new thread with no slot (AC-2): the user's message, <c>draft</c> to <c>queued</c>, and the walk to the first step, in the thread's
    /// own command; nothing is sent and no step begins. Before the thread is shared.
    /// </summary>
    private void HoldForASlot(ThreadEntry entry, string text, ThreadWorkflow? workflow, List<WriteOp> ops) => HoldAtStart(entry, text, workflow, ops);

    [LoggerMessage(EventId = 1292, Level = LogLevel.Information, Message = "Thread {QueuedThreadId} waits for a slot")]
    private static partial void ThreadQueued(ILogger logger, string queuedThreadId);

    [LoggerMessage(EventId = 1293, Level = LogLevel.Information, Message = "Queued thread {QueuedThreadId} begins (Start now: {ByUser})")]
    private static partial void QueuedBegun(ILogger logger, string queuedThreadId, bool byUser);

    [LoggerMessage(EventId = 1294, Level = LogLevel.Information, Message = "Queued thread {QueuedThreadId} cannot begin yet: {Block}")]
    private static partial void QueueHeld(ILogger logger, string queuedThreadId, SendBlock block);

    [LoggerMessage(EventId = 1295, Level = LogLevel.Information, Message = "The running cap is now {Cap}")]
    private static partial void CapChanged(ILogger logger, int cap);

    [LoggerMessage(EventId = 1296, Level = LogLevel.Warning, Message = "Queued thread {QueuedThreadId} could not be written as begun; it stays queued until the next wake")]
    private static partial void QueuedNotSaved(ILogger logger, string queuedThreadId);

    [LoggerMessage(EventId = 1297, Level = LogLevel.Error, Message = "A pass of the queue threw {ExceptionType}; the queue waits for the next wake")]
    private static partial void QueuePassFailed(ILogger logger, string exceptionType);

    [LoggerMessage(EventId = 1300, Level = LogLevel.Error, Message = "The look for a queue the provider holds threw {ExceptionType}; the next one is made when the window gains focus")]
    private static partial void QueueLookFailed(ILogger logger, string exceptionType);

    [LoggerMessage(EventId = 1301, Level = LogLevel.Information, Message = "{Paused} threads queued when Saffron last closed are paused until the queue is resumed")]
    private static partial void QueuePaused(ILogger logger, int paused);

    [LoggerMessage(EventId = 1302, Level = LogLevel.Information, Message = "The queue is resumed")]
    private static partial void QueueResumed(ILogger logger);
}
