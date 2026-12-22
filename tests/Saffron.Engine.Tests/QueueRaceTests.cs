using Saffron.Contracts.Common;
using Saffron.Contracts.Threads;
using Saffron.Core.Providers;
using Saffron.Core.Storage;
using Saffron.Engine.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Engine.Tests;

/// <summary>
/// Feature 0037, AC-1 and AC-4 to AC-7: the queue's races, each held open at the moment it turns on until the test lets it go. The loop
/// is held at its look at the keychain (after it has chosen a thread, before it takes the thread's lock) or at the write of the begin.
/// </summary>
public sealed class QueueRaceTests : IAsyncDisposable
{
    private readonly QueueWorld _world = new();

    private static CancellationToken Token => QueueWorld.Token;

    private EngineFixture Fixture => _world.Fixture;

    private IThreadService Threads => _world.Threads;

    public ValueTask DisposeAsync() => _world.DisposeAsync();

    [Fact]
    public async Task Two_starts_at_once_with_one_slot_free_give_one_working_and_one_queued()
    {
        await _world.StartAsync();
        await _world.WorkingAsync("One");
        int here = 0;
        TaskCompletionSource both = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource go = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Fixture.Signals.BeforeSlotClaim = () =>
        {
            if (Interlocked.Increment(ref here) == 2)
            {
                both.SetResult();
            }

            return go.Task;
        };
        TurnGate begun = _world.HoldNextTurn();

        Task<ThreadId> first = Fixture.StartThreadAsync("Two");
        Task<ThreadId> second = Fixture.StartThreadAsync("Three");
        await QueueWorld.WithinAsync(both.Task, "both starts at their claim");
        go.SetResult();
        ThreadId[] made = await Task.WhenAll(first, second);
        await QueueWorld.WithinAsync(begun.Reached, "the turn");

        made.Select(_world.Stored).Order(StringComparer.Ordinal).ShouldBe(["queued", "working"]);
        Fixture.Provider.Requests.Count.ShouldBe(2);
    }

    [Fact]
    public async Task A_slot_freed_before_a_queued_thread_is_written_begins_it_once_it_is()
    {
        await _world.StartAsync();
        ThreadId first = await _world.WorkingAsync("One");
        await _world.WorkingAsync("Two");
        (Task reached, TaskCompletionSource release) = HoldInsert();
        Task<ThreadId> start = Fixture.StartThreadAsync("Three");
        await reached;
        int passes = _world.Passes;
        TurnGate begun = _world.HoldNextTurn();

        await _world.EndAsync(first);
        await _world.PassAsync(passes + 1);
        Fixture.Provider.Requests.Count.ShouldBe(2);

        release.SetResult();
        ThreadId thread = await start;
        await QueueWorld.WithinAsync(begun.Reached, "the turn");
        _world.StepsStarted(thread).ShouldBe(1);
    }

    [Fact]
    public async Task Start_now_while_the_loop_is_beginning_the_same_thread_begins_it_once()
    {
        (ThreadId first, ThreadId thread) = await OneQueuedAsync();
        (Task looking, TaskCompletionSource answer) = HoldTheLook();
        await _world.EndAsync(first);
        await looking;
        int passes = _world.Passes;
        TurnGate begun = _world.HoldNextTurn();

        // The loop has chosen it and waits for the keychain; Start now overtakes it, and its turn is even over by then.
        (await Threads.StartNowAsync(thread, Token)).ShouldBe(SendBlock.None);
        await QueueWorld.WithinAsync(begun.Reached, "the turn");
        begun.Release();
        await _world.StateAsync(thread, ThreadState.Done);
        answer.SetResult();
        await _world.PassAsync(passes + 1);

        _world.StepsStarted(thread).ShouldBe(1);
        Fixture.Provider.Requests.Count.ShouldBe(3);
    }

    [Fact]
    public async Task Start_now_while_the_loops_begin_is_being_written_is_refused()
    {
        (ThreadId first, ThreadId thread) = await OneQueuedAsync();
        (Task reached, TaskCompletionSource release) = _world.HoldWriteTo(ThreadState.Working);
        TurnGate begun = _world.HoldNextTurn();
        await _world.EndAsync(first);
        await reached;

        (await Threads.StartNowAsync(thread, Token)).ShouldBe(SendBlock.ThreadBusy);

        release.SetResult();
        await QueueWorld.WithinAsync(begun.Reached, "the turn");
        _world.StepsStarted(thread).ShouldBe(1);
    }

    [Fact]
    public async Task Deleting_a_thread_the_loop_has_chosen_leaves_no_turn_and_the_next_begins()
    {
        (ThreadId first, ThreadId thread) = await OneQueuedAsync();
        ThreadId next = await _world.QueuedAsync("Next");
        (Task looking, TaskCompletionSource answer) = HoldTheLook();
        await _world.EndAsync(first);
        await looking;
        TurnGate begun = _world.HoldNextTurn();
        int begins = 0;
        _world.Store.BeforeWrite = command => begins += command.Ops.OfType<UpdateThreadState>().Count(op => op.ThreadId == thread.Value);

        await Threads.DeleteAsync(thread, Token);
        answer.SetResult();

        await QueueWorld.WithinAsync(begun.Reached, "the turn");
        _world.Stored(next).ShouldBe("working");
        begins.ShouldBe(0);
        Fixture.Provider.Requests.Count.ShouldBe(3);
        Fixture.Column($"SELECT count(*) FROM event WHERE thread_id = '{thread.Value}'").ShouldBe(["0"]);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Deleting_a_thread_while_its_begin_is_being_written_leaves_nothing_running(bool saved)
    {
        (ThreadId first, ThreadId thread) = await OneQueuedAsync();
        (Task reached, TaskCompletionSource release) = _world.HoldWriteTo(ThreadState.Working);
        await _world.EndAsync(first);
        await reached;
        TaskCompletionSource waits = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Fixture.Signals.TurnEndAwaited = () => waits.TrySetResult();

        Task delete = Threads.DeleteAsync(thread, Token);
        await QueueWorld.WithinAsync(waits.Task, "the deletion to wait for the turn");
        if (saved)
        {
            release.SetResult();
        }
        else
        {
            release.SetException(new StoreWriteException("The test refused this write."));
        }

        await QueueWorld.WithinAsync(delete, "the deletion");
        Fixture.Column($"SELECT count(*) FROM thread WHERE id = '{thread.Value}'").ShouldBe(["0"]);
        Fixture.Provider.RunningTurns.ShouldBe(1);

        // Its slot is free again: a new thread takes it.
        _world.Stored(await _world.WorkingAsync("After")).ShouldBe("working");
    }

    [Fact]
    public async Task Quitting_while_the_loop_looks_at_the_keychain_leaves_the_thread_queued()
    {
        (ThreadId first, ThreadId thread) = await OneQueuedAsync();
        (Task looking, _) = HoldTheLook();
        await _world.EndAsync(first);
        await looking;

        // The look is never answered: the quit must not wait for it.
        await Fixture.CloseAsync();

        _world.Stored(thread).ShouldBe("queued");
        _world.StepsStarted(thread).ShouldBe(0);
        Fixture.Provider.Requests.Count.ShouldBe(2);
    }

    [Fact]
    public async Task Quitting_while_start_now_looks_at_the_keychain_begins_nothing()
    {
        (_, ThreadId thread) = await OneQueuedAsync();
        (Task looking, TaskCompletionSource answer) = HoldTheLook();
        Task<SendBlock> start = Threads.StartNowAsync(thread, Token);
        await looking;

        await Fixture.CloseAsync();
        answer.SetResult();

        // Gone: decided under the thread's lock, before anything is handed to the closed store.
        (await start).ShouldBe(SendBlock.ThreadBusy);
        _world.Stored(thread).ShouldBe("queued");
        Fixture.Provider.Requests.Count.ShouldBe(2);
    }

    [Fact]
    public async Task Quitting_while_the_loop_writes_a_failure_waits_for_it()
    {
        // No turn stands for this write, so nothing but the wait for the loop keeps the store open for it.
        await _world.StartAsync();
        (string project, _) = await _world.ProjectAsync();
        ThreadId first = await _world.WorkingAsync("One");
        await _world.WorkingAsync("Two");
        ThreadId gone = await _world.StartAsync(new ProjectSource(project), "The task", new Placement(WorkspaceKind.Worktree, "main"));
        Directory.Delete(Fixture.Paths.WorktreeDirectory(project, gone.Value), recursive: true);
        (Task reached, TaskCompletionSource release) = _world.HoldWriteTo(ThreadState.Failed);
        await _world.EndAsync(first);
        await reached;
        TaskCompletionSource waits = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Fixture.Signals.QueueEndAwaited = () => waits.TrySetResult();

        Task close = Fixture.CloseAsync();
        await QueueWorld.WithinAsync(waits.Task, "the quit to wait for the loop");
        release.SetResult();
        await QueueWorld.WithinAsync(close, "the quit");

        _world.Stored(gone).ShouldBe("failed");
    }

    [Fact]
    public async Task A_slot_freed_while_start_now_is_being_written_goes_to_the_queue_when_that_write_is_refused()
    {
        // The slot is freed while the thread begun by hand is over the cap, so the pass it wakes finds none.
        (ThreadId first, ThreadId thread) = await OneQueuedAsync();
        (Task reached, TaskCompletionSource release) = _world.HoldWriteTo(ThreadState.Working);
        Task<SendBlock> start = Threads.StartNowAsync(thread, Token);
        await reached;
        int passes = _world.Passes;
        await _world.EndAsync(first);
        await _world.PassAsync(passes + 1);
        TurnGate begun = _world.HoldNextTurn();

        release.SetException(new StoreWriteException("The test refused this write."));

        (await start).ShouldBe(SendBlock.NotSaved);
        await QueueWorld.WithinAsync(begun.Reached, "the turn");
        _world.Stored(thread).ShouldBe("working");
    }

    [Fact]
    public async Task Quitting_while_a_begin_is_being_written_waits_for_it_and_pauses_its_turn()
    {
        (ThreadId first, ThreadId thread) = await OneQueuedAsync();
        (Task reached, TaskCompletionSource release) = _world.HoldWriteTo(ThreadState.Working);
        await _world.EndAsync(first);
        await reached;

        Task close = Fixture.CloseAsync();
        close.IsCompleted.ShouldBeFalse();
        release.SetResult();
        await QueueWorld.WithinAsync(close, "the quit");

        _world.Events(thread).ShouldContain("state_changed queued>working");
        _world.Stored(thread).ShouldBe("stopped");
        Fixture.Provider.RunningTurns.ShouldBe(0);
    }

    [Fact]
    public async Task A_deletion_the_store_refuses_puts_a_queued_thread_back_in_its_place()
    {
        (ThreadId first, ThreadId thread) = await OneQueuedAsync();
        ThreadId behind = await _world.QueuedAsync("Behind");
        _world.Store.FailWrite = command => command.Ops.Any(op => op is DeleteThread);
        await Should.ThrowAsync<StoreWriteException>(() => Threads.DeleteAsync(thread, Token));
        TurnGate begun = _world.HoldNextTurn();

        await _world.EndAsync(first);

        await QueueWorld.WithinAsync(begun.Reached, "the turn");
        (_world.Stored(thread), _world.Stored(behind)).ShouldBe(("working", "queued"));
    }

    [Fact]
    public async Task While_a_queued_thread_is_being_deleted_those_behind_it_do_not_wait_for_it()
    {
        (ThreadId first, ThreadId thread) = await OneQueuedAsync();
        ThreadId behind = await _world.QueuedAsync("Behind");
        (Task reached, TaskCompletionSource release) = HoldWriteOf<DeleteThread>("the deletion's write");
        Task delete = Threads.DeleteAsync(thread, Token);
        await reached;
        TurnGate begun = _world.HoldNextTurn();

        await _world.EndAsync(first);

        await QueueWorld.WithinAsync(begun.Reached, "the turn of the one behind");
        _world.Stored(behind).ShouldBe("working");
        release.SetResult();
        await QueueWorld.WithinAsync(delete, "the deletion");
    }

    [Fact]
    public async Task An_answer_to_the_commands_card_that_begins_a_turn_after_the_quit_paused_the_others_is_paused_too()
    {
        // Quit has stopped every turn it found and waits for a title call; only then does the answer, let in before the quit, begin.
        TaskCompletionSource turnsStopped = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource title = new(TaskCreationOptions.RunContinuationsAsynchronously);
        await _world.StartAsync();
        (string project, string folder) = await _world.ProjectAsync();
        WorkflowFiles.Write(Path.Combine(folder, Contracts.Hosting.AppIdentity.ProjectFolderName, "commands.yml"), "check: \"true\"\n");
        Fixture.Provider.Titles = async (_, _, stopped) =>
        {
            await using CancellationTokenRegistration quit = stopped.Register(() => turnsStopped.TrySetResult());
            await title.Task;
            return null;
        };
        await Fixture.RunThreadAsync("One");
        Fixture.Provider.Titles = null;
        ThreadId asking = await _world.StartAsync(new ProjectSource(project), "The task", new Placement(WorkspaceKind.Checkout, null));
        await using ThreadView view = Fixture.Observe(asking);
        await view.WaitForAsync(seen => seen.Gate is { Kind: GateCardKind.ProjectCommands });
        (Task looking, TaskCompletionSource answer) = HoldTheLook();
        _world.HoldNextTurn();
        Task<SendBlock> answered = Threads.AnswerGateAsync(asking, view.Gate!.RequestSeq, new GateAnswer(GateAnswers.NotNow), Token);
        await looking;

        Task close = Fixture.CloseAsync();
        try
        {
            await QueueWorld.WithinAsync(turnsStopped.Task, "the quit to have stopped the turns");
            answer.SetResult();
            (await answered).ShouldBe(SendBlock.None);
            await Fixture.CommittedAsync(() => _world.Stored(asking) == "stopped", "the turn that began to be paused");
        }
        finally
        {
            title.SetResult();
        }

        await QueueWorld.WithinAsync(close, "the quit");
        Fixture.Provider.RunningTurns.ShouldBe(0);
    }

    [Fact]
    public async Task A_wake_that_comes_during_a_pass_is_not_lost()
    {
        // The pass is held at the keychain, which was locked as it looked; it is unlocked, and says so, before the pass has held.
        (ThreadId first, ThreadId thread) = await OneQueuedAsync();
        Fixture.Secrets.Problem = SecretStoreProblem.Locked;
        (Task looking, TaskCompletionSource answer) = HoldTheLook();
        await _world.EndAsync(first);
        await looking;
        Fixture.Secrets.Problem = SecretStoreProblem.None;
        TurnGate begun = _world.HoldNextTurn();
        await Fixture.Engine.Providers.RefreshAsync(Fixture.Provider.Id, mayPrompt: false, Token);

        answer.SetResult();

        await QueueWorld.WithinAsync(begun.Reached, "the turn");
        _world.Stored(thread).ShouldBe("working");
    }

    [Fact]
    public async Task A_block_that_came_and_went_before_the_loop_looks_again_lets_the_queue_go()
    {
        // The settings say what they said before the pass; only the pass itself saw the locked keychain.
        (ThreadId first, ThreadId thread) = await OneQueuedAsync();
        TaskCompletionSource held = new(TaskCreationOptions.RunContinuationsAsynchronously);
        using ManualResetEventSlim goOn = new();
        Action passEnded = Fixture.Signals.QueuePassEnded!;
        Fixture.Signals.QueuePassEnded = () =>
        {
            passEnded();
            if (held.TrySetResult())
            {
                goOn.Wait(Patience.Limit);
            }
        };
        Fixture.Secrets.Problem = SecretStoreProblem.Locked;
        await _world.EndAsync(first);
        await QueueWorld.WithinAsync(held.Task, "the pass that holds");
        Fixture.Secrets.Problem = SecretStoreProblem.None;
        await Fixture.Engine.Providers.RefreshAsync(Fixture.Provider.Id, mayPrompt: false, Token);
        TurnGate begun = _world.HoldNextTurn();

        goOn.Set();

        await QueueWorld.WithinAsync(begun.Reached, "the turn");
        _world.Stored(thread).ShouldBe("working");
    }

    /// <summary>Two threads working, the cap, and one queued behind them.</summary>
    private async Task<(ThreadId First, ThreadId Queued)> OneQueuedAsync()
    {
        await _world.StartAsync();
        ThreadId first = await _world.WorkingAsync("One");
        await _world.WorkingAsync("Two");
        return (first, await _world.QueuedAsync("Three"));
    }

    /// <summary>Holds the next look at the keychain, and only that one, at the answer it had when it was asked.</summary>
    private (Task Looking, TaskCompletionSource Answer) HoldTheLook()
    {
        TaskCompletionSource looking = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource answer = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Fixture.Secrets.HoldExists = () =>
        {
            Fixture.Secrets.HoldExists = null;
            looking.SetResult();
            return answer.Task;
        };
        return (QueueWorld.WithinAsync(looking.Task, "the loop to look at the keychain"), answer);
    }

    private (Task Reached, TaskCompletionSource Release) HoldInsert() => HoldWriteOf<InsertThread>("the thread's write");

    /// <summary>Holds the first write with a <typeparamref name="T"/> in it before the store has it.</summary>
    private (Task Reached, TaskCompletionSource Release) HoldWriteOf<T>(string what)
        where T : WriteOp
    {
        TaskCompletionSource reached = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _world.Store.HoldWrite = command =>
        {
            if (!command.Ops.Any(op => op is T))
            {
                return null;
            }

            _world.Store.HoldWrite = null;
            reached.SetResult();
            return release.Task;
        };
        return (QueueWorld.WithinAsync(reached.Task, what), release);
    }
}
