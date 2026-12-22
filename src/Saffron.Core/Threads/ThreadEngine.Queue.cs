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

    private enum QueueStep
    {
        /// <summary>The thread works.</summary>
        Begun,

        /// <summary>Its own folder is gone: it is failed, and the next is tried.</summary>
        Failed,

        /// <summary>It is no longer queued, or is being deleted, or the app is closing: nothing was done.</summary>
        Gone,

        /// <summary>The provider is blocked, so nothing queued can begin.</summary>
        Held,

        /// <summary>No slot is free after all.</summary>
        NoSlot,

        /// <summary>The store refused the begin: the thread is as it was.</summary>
        NotSaved,
    }

    /// <param name="Block">The block the thread at the head met.</param>
    /// <param name="Before">What the provider's settings held just before it was looked for, so any change since is seen.</param>
    private sealed record QueueHold(SendBlock Block, QueueGate Before);

    /// <summary>Once the engine is ready (AC-6): the loop, with a first pass for the threads that were queued when the app was last closed.</summary>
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
        await _queueLoop.ConfigureAwait(false);
    }

    /// <summary>A slot was freed, a thread was queued or the cap was raised: a pass is owed. Returns at once; may be called under a thread's lock.</summary>
    private void WakeQueue()
    {
        Volatile.Write(ref _queuePassDue, 1);
        _queueWakes.Writer.TryWrite(true);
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
                if (Interlocked.Exchange(ref _queuePassDue, 0) == 0 && !HoldMayBeOver())
                {
                    Signals.QueueWakePassedOver?.Invoke();
                    continue;
                }

                await QueuePassAsync().ConfigureAwait(false);
                Signals.QueuePassEnded?.Invoke();
            }
        }
        catch (OperationCanceledException) when (_queueStop.IsCancellationRequested)
        {
            // The app is closing: what is still queued starts by itself next time.
        }
    }

    private bool HoldMayBeOver()
    {
        if (_queueHold is not QueueHold hold)
        {
            return false;
        }

        // The second part: the block came and went between two looks. The two blocks left out are not on the provider's card, so they
        // can never equal it; what lifts them (another pin, a check in a worktree) shows in the gate.
        QueueGate now = settings.QueueGate;
        return now != hold.Before || (now.Block != hold.Block && hold.Block is not (SendBlock.IsolationNotChecked or SendBlock.RuntimeNotTrusted));
    }

    /// <summary>Begins the oldest queued thread for as long as there is one and a slot for it.</summary>
    private async Task QueuePassAsync()
    {
        QueueHold? hold = null;
        try
        {
            ThreadEntry? last = null;
            while (lifecycle.IsReady && Slots.Next() is ThreadEntry entry)
            {
                // A start claims its place before it is written, and wakes the loop once it is. The last line of defence against
                // going round for ever: a thread tried and still at the head is not tried twice in a pass.
                if (ReferenceEquals(entry, last) || !ReferenceEquals(catalog.Find(new ThreadId(entry.Id)), entry))
                {
                    break;
                }

                last = entry;
                QueueGate before = settings.QueueGate;
                (QueueStep step, SendBlock block) = await BeginQueuedAsync(entry, byUser: false, _queueStop.Token).ConfigureAwait(false);
                if (step == QueueStep.Held)
                {
                    hold = new QueueHold(block, before);
                    if (_queueHold?.Block != block)
                    {
                        QueueHeld(logger, entry.Id, block);
                    }
                }

                if (step is QueueStep.Held or QueueStep.NoSlot or QueueStep.NotSaved)
                {
                    break;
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
            QueuePassFailed(logger, failure.GetType().Name);
        }

        bool changed = _queueHold?.Block != hold?.Block;
        _queueHold = hold;
        if (changed)
        {
            // Each queued thread's row and view say what holds it (AC-11, AC-13).
            catalog.AllRowsChanged.Publish(null);
            PostComposers(catalog.All().Where(static entry => entry.State == ThreadState.Queued));
        }
    }

    /// <summary>
    /// Begins a queued thread at the step its walk came to, with <c>queued</c> to <c>working</c> and <c>step_started</c> in one write, once
    /// the provider and the folder are checked as a message's start checks them. Whether it is still queued, and whether the app is
    /// still open, is decided under the thread's lock with the change itself, so the loop, Start now, a deletion and a quit each see the
    /// thread either queued or with a turn.
    /// </summary>
    /// <param name="byUser">Start now: over the cap if need be, and a folder that is gone refuses instead of failing the thread.</param>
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
        (RuntimeApproval? approval, SendBlock block) = ownStep ? (null, SendBlock.None) : await TurnBlockAsync(entry, cancellationToken).WaitAsync(cancellationToken).ConfigureAwait(false);
        string? typed = agentThread ? await LastTypedMessageAsync(entry.Id, cancellationToken).ConfigureAwait(false) : null;
        List<WriteOp> ops = [];
        CommandsUndo undo;
        long firstSeq;
        HeldStep? begun = null;
        string? problem;
        List<ThreadItem> shown = [];
        ValueTask written;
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
            problem = !providerBlocked && !byUser ? QueuedProblem(entry, folder, unsendable: agentThread && typed is null) : null;
            if (problem is null)
            {
                block = block != SendBlock.None ? block : folder;
                if (block != SendBlock.None)
                {
                    return (QueueStep.Held, block);
                }

                if (agentThread && typed is null)
                {
                    return (QueueStep.Gone, SendBlock.None);
                }

                // Last, so that nothing after it can refuse and leave the slot taken.
                if (!byUser && !Slots.Claim(entry))
                {
                    return (QueueStep.NoSlot, SendBlock.None);
                }
            }

            undo = new CommandsUndo(entry);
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

            written = Queue(new WriteCommand(ops, Flush: true));
        }

        if (!await HeldStepWrittenAsync(entry, written, undo, begun?.Turn).ConfigureAwait(false))
        {
            QueuedNotSaved(logger, entry.Id);
            return (QueueStep.NotSaved, SendBlock.NotSaved);
        }

        ShowHeldStep(entry, shown, firstSeq, begun?.Turn);
        catalog.RowChanged(entry);
        if (begun is null)
        {
            LogTurnFailed(logger, KindOf(problem!), problem!);
            return (QueueStep.Failed, SendBlock.None);
        }

        QueuedBegun(logger, entry.Id, byUser);
        RunHeldStep(entry, begun);
        return (QueueStep.Begun, SendBlock.None);
    }

    /// <summary>
    /// Why the thread can never begin as it is, whatever is done elsewhere: its project's folder or its worktree is gone, or its own
    /// message cannot be read back. Null when it can. Under the thread's lock.
    /// </summary>
    private static string? QueuedProblem(ThreadEntry entry, SendBlock folder, bool unsendable) =>
        folder != SendBlock.None ? ProjectMissingCode
        : entry.Workspace is { Kind: WorkspaceKind.Worktree } workspace && !Directory.Exists(workspace.WorkingDirectory) ? WorkspaceMissingCode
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

    [LoggerMessage(EventId = 1294, Level = LogLevel.Information, Message = "The queue holds at thread {QueuedThreadId}: {Block}")]
    private static partial void QueueHeld(ILogger logger, string queuedThreadId, SendBlock block);

    [LoggerMessage(EventId = 1295, Level = LogLevel.Information, Message = "The running cap is now {Cap}")]
    private static partial void CapChanged(ILogger logger, int cap);

    [LoggerMessage(EventId = 1296, Level = LogLevel.Warning, Message = "Queued thread {QueuedThreadId} could not be written as begun; it stays queued until the next wake")]
    private static partial void QueuedNotSaved(ILogger logger, string queuedThreadId);

    [LoggerMessage(EventId = 1297, Level = LogLevel.Error, Message = "A pass of the queue threw {ExceptionType}; the queue waits for the next wake")]
    private static partial void QueuePassFailed(ILogger logger, string exceptionType);
}
