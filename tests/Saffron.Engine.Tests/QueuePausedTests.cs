using Saffron.Contracts.Common;
using Saffron.Contracts.Threads;
using Saffron.Contracts.Workspace;
using Saffron.Core.Providers;
using Saffron.Core.Storage;
using Saffron.Engine.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Engine.Tests;

/// <summary>
/// Feature 0037, AC-18 (ADR 0077, point 8 as changed by the owner on 2026-12-22): "if I re-open the app it pauses until I resume".
/// Threads that were queued when Saffron last closed begin only by Resume, or one at a time by Start now.
/// </summary>
public sealed class QueuePausedTests : IAsyncDisposable
{
    private readonly ShiftableTimeProvider _time = new();
    private readonly QueueWorld _world;

    public QueuePausedTests() => _world = new QueueWorld(_time);

    private static CancellationToken Token => QueueWorld.Token;

    private EngineFixture Fixture => _world.Fixture;

    private IThreadService Threads => _world.Threads;

    public ValueTask DisposeAsync() => _world.DisposeAsync();

    [Fact]
    public async Task A_relaunch_begins_none_of_them_and_says_each_is_paused()
    {
        ThreadId[] queued = await ReopenedAsync(3);
        int begun = Fixture.Provider.Requests.Count;

        await QuietPassAsync();

        queued.Select(_world.Stored).ShouldAllBe(state => state == "queued");
        queued.Select(_world.StepsStarted).ShouldAllBe(steps => steps == 0);
        Fixture.Provider.Requests.Count.ShouldBe(begun);
        Fixture.Notifier.Sent.ShouldBeEmpty();
        foreach (ThreadId thread in queued)
        {
            (await RowAsync(thread)).QueueBlock.ShouldBe(SendBlock.PausedSinceReopened);
            await BlockAsync(thread, SendBlock.PausedSinceReopened);
        }
    }

    [Fact]
    public async Task A_relaunch_asks_the_provider_and_the_keychain_nothing_for_them()
    {
        // What a launch asks with nothing queued, then with two paused.
        await _world.StartAsync();
        ThreadId[] stopped = [await _world.WorkingAsync("One"), await _world.WorkingAsync("Two")];
        await Fixture.CloseAsync();
        (int Looks, int Checks) before = await AskedAsync();
        await _world.WorkingAsync("Three");
        await _world.WorkingAsync("Four");
        await _world.QueuedAsync("Five");
        await _world.QueuedAsync("Six");
        await Fixture.CloseAsync();

        (await AskedAsync()).ShouldBe(before);
        stopped.Select(_world.Stored).ShouldAllBe(state => state == "stopped");

        async Task<(int Looks, int Checks)> AskedAsync()
        {
            int looks = 0;
            int checks = Fixture.Provider.Preflights.Count;
            Fixture.Secrets.HoldExists = () =>
            {
                Interlocked.Increment(ref looks);
                return null;
            };
            await _world.StartAsync();
            await QuietPassAsync();
            await Fixture.Engine.LookAgainForQueueAsync();
            Fixture.Secrets.HoldExists = null;
            return (looks, Fixture.Provider.Preflights.Count - checks);
        }
    }

    [Fact]
    public async Task Resume_begins_them_oldest_first_under_the_cap()
    {
        ThreadId[] queued = await ReopenedAsync(3);
        TurnGate first = _world.HoldNextTurn();
        TurnGate second = _world.HoldNextTurn();
        TurnGate third = _world.HoldNextTurn();

        await Threads.ResumeQueueAsync(Token);

        await QueueWorld.WithinAsync(first.Reached, "the first turn");
        await QueueWorld.WithinAsync(second.Reached, "the second turn");
        queued.Select(_world.Stored).ShouldBe(["working", "working", "queued"]);
        await BlockAsync(queued[2], SendBlock.None);
        (await RowAsync(queued[2])).QueueBlock.ShouldBe(SendBlock.None);

        first.Release();
        await QueueWorld.WithinAsync(third.Reached, "the third turn");
        _world.Stored(queued[2]).ShouldBe("working");
    }

    [Fact]
    public async Task Resume_tells_an_open_thread_and_all_threads_that_it_only_waits_for_a_slot()
    {
        ThreadId[] queued = await ReopenedAsync(1);
        await _world.WorkingAsync("This run, one");
        await _world.WorkingAsync("This run, two");
        await using ThreadView view = Fixture.Observe(queued[0]);
        await view.WaitForAsync(seen => seen.Composer is { QueueBlock: SendBlock.PausedSinceReopened });
        await using IAsyncEnumerator<AllThreadsDeltaBatch> batches = Fixture.Engine.Workspace.ObserveAllThreadsAsync(Token).GetAsyncEnumerator(Token);
        (await batches.MoveNextAsync()).ShouldBeTrue();

        await Threads.ResumeQueueAsync(Token);

        await view.WaitForAsync(seen => seen.Composer is { Block: SendBlock.Queued, QueueBlock: SendBlock.None });
        (await batches.MoveNextAsync().AsTask().WaitAsync(Patience.Limit, Token)).ShouldBeTrue();
        batches.Current.Deltas.OfType<AllThreadsRowChanged>().ShouldContain(delta => delta.Row.Id == queued[0] && delta.Row.QueueBlock == SendBlock.None);
    }

    [Fact]
    public async Task Resume_once_the_engine_has_stopped_does_nothing()
    {
        ThreadId[] queued = await ReopenedAsync(1);
        await Fixture.Engine.StopAsync(Token);

        await Threads.ResumeQueueAsync(Token);
        await Fixture.CloseAsync();

        _world.Stored(queued[0]).ShouldBe("queued");
        Directory.EnumerateFiles(Fixture.LogDirectory).SelectMany(File.ReadAllLines).ShouldAllBe(line => !line.Contains("The queue is resumed", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Resume_goes_through_the_providers_gate_as_any_begin_does()
    {
        ThreadId[] queued = await ReopenedAsync(1);
        Fixture.Secrets.Problem = SecretStoreProblem.Locked;

        await Threads.ResumeQueueAsync(Token);
        await BlockAsync(queued[0], SendBlock.SecretStoreLocked);

        _world.Stored(queued[0]).ShouldBe("queued");
        TurnGate begun = _world.HoldNextTurn();
        Fixture.Secrets.Problem = SecretStoreProblem.None;
        await Fixture.Engine.LookAgainForQueueAsync();
        await QueueWorld.WithinAsync(begun.Reached, "the turn");
    }

    [Fact]
    public async Task Resume_twice_at_once_and_again_begins_each_once()
    {
        ThreadId[] queued = await ReopenedAsync(2);
        TurnGate first = _world.HoldNextTurn();
        TurnGate second = _world.HoldNextTurn();

        await Task.WhenAll(Threads.ResumeQueueAsync(Token), Threads.ResumeQueueAsync(Token));
        await QueueWorld.WithinAsync(first.Reached, "a turn");
        await Threads.ResumeQueueAsync(Token);
        await QueueWorld.WithinAsync(second.Reached, "a turn");
        await QuietPassAsync();

        queued.Select(_world.StepsStarted).ShouldBe([1, 1]);
    }

    [Fact]
    public async Task Resume_while_a_pass_is_beginning_another_thread_begins_them_too()
    {
        ThreadId[] queued = await ReopenedAsync(1);
        ThreadId one = await _world.WorkingAsync("This run, one");
        await _world.WorkingAsync("This run, two");
        await _world.QueuedAsync("This run, three");
        (Task reached, TaskCompletionSource release) = _world.HoldWriteTo(ThreadState.Working);
        await _world.EndAsync(one);
        await reached;
        _world.HoldNextTurn();
        _world.HoldNextTurn();
        await Fixture.Engine.RunSettings.SetRunningCapAsync(3, Token);

        await Threads.ResumeQueueAsync(Token);
        release.SetResult();

        await _world.StateAsync(queued[0], ThreadState.Working);
    }

    [Fact]
    public async Task Start_now_begins_that_one_alone()
    {
        ThreadId[] queued = await ReopenedAsync(3);
        TurnGate begun = _world.HoldNextTurn();

        (await Threads.StartNowAsync(queued[1], Token)).ShouldBe(SendBlock.None);

        await QueueWorld.WithinAsync(begun.Reached, "the turn");
        await QuietPassAsync();
        queued.Select(_world.Stored).ShouldBe(["queued", "working", "queued"]);
        await BlockAsync(queued[0], SendBlock.PausedSinceReopened);
        begun.Release();
        await _world.StateAsync(queued[1], ThreadState.Done);
        await QuietPassAsync();
        queued.Select(_world.Stored).ShouldBe(["queued", "done", "queued"]);
    }

    [Theory]
    [InlineData("the store refuses the begin")]
    [InlineData("the store refuses the deletion")]
    [InlineData("the keychain is locked")]
    public async Task A_paused_thread_that_could_not_be_begun_or_deleted_is_still_paused(string how)
    {
        ThreadId[] queued = await ReopenedAsync(1);
        if (how == "the keychain is locked")
        {
            Fixture.Secrets.Problem = SecretStoreProblem.Locked;
            (await Threads.StartNowAsync(queued[0], Token)).ShouldBe(SendBlock.SecretStoreLocked);
            Fixture.Secrets.Problem = SecretStoreProblem.None;
            await Fixture.Engine.Providers.RefreshAsync(Fixture.Provider.Id, mayPrompt: false, Token);
        }
        else if (how == "the store refuses the begin")
        {
            _world.Store.FailWrite = command => command.Ops.OfType<UpdateThreadState>().Any();
            (await Threads.StartNowAsync(queued[0], Token)).ShouldBe(SendBlock.NotSaved);
        }
        else
        {
            _world.Store.FailWrite = command => command.Ops.OfType<DeleteThread>().Any();
            await Should.ThrowAsync<StoreWriteException>(() => Threads.DeleteAsync(queued[0], Token));
        }

        _world.Store.FailWrite = null;
        await QuietPassAsync();

        _world.Stored(queued[0]).ShouldBe("queued");
        await BlockAsync(queued[0], SendBlock.PausedSinceReopened);
        TurnGate begun = _world.HoldNextTurn();
        await Threads.ResumeQueueAsync(Token);
        await QueueWorld.WithinAsync(begun.Reached, "the turn");
    }

    [Fact]
    public async Task Threads_started_in_this_run_go_by_the_paused_ones_which_keep_their_places()
    {
        ThreadId[] queued = await ReopenedAsync(2);
        await using IAsyncEnumerator<NewThreadState> form = Fixture.Engine.Workspace.ObserveNewThreadAsync(new ScratchpadSource(), Token).GetAsyncEnumerator(Token);
        (await form.MoveNextAsync()).ShouldBeTrue();
        form.Current.WouldQueue.ShouldBeFalse();

        ThreadId one = await _world.WorkingAsync("This run, one");
        ThreadId two = await _world.WorkingAsync("This run, two");
        _time.Advance(TimeSpan.FromSeconds(1));
        ThreadId waits = await _world.QueuedAsync("This run, three");
        await BlockAsync(waits, SendBlock.None);
        TurnGate begun = _world.HoldNextTurn();
        await _world.EndAsync(one);
        await QueueWorld.WithinAsync(begun.Reached, "the turn of the one started in this run");
        queued.Select(_world.Stored).ShouldBe(["queued", "queued"]);
        _time.Advance(TimeSpan.FromSeconds(1));
        ThreadId last = await _world.QueuedAsync("This run, four");

        // Resumed, the two are first again, being older.
        await Threads.ResumeQueueAsync(Token);
        TurnGate older = _world.HoldNextTurn();
        await _world.EndAsync(two);
        await QueueWorld.WithinAsync(older.Reached, "the older's turn");
        (_world.Stored(queued[0]), _world.Stored(queued[1]), _world.Stored(last)).ShouldBe(("working", "queued", "queued"));
    }

    [Theory]
    [InlineData("a slot freed")]
    [InlineData("the cap raised")]
    [InlineData("the provider changed")]
    [InlineData("git checked again")]
    [InlineData("the window gained focus")]
    [InlineData("a thread deleted")]
    public async Task Nothing_but_resume_or_start_now_begins_a_paused_thread(string wake)
    {
        ThreadId[] queued = await ReopenedAsync(2);
        ThreadId working = await _world.WorkingAsync("This run");
        int begun = Fixture.Provider.Requests.Count;
        switch (wake)
        {
            case "a slot freed":
                await _world.EndAsync(working);
                break;
            case "the cap raised":
                await CapAsync(5);
                break;
            case "the provider changed":
                Fixture.Secrets.Problem = SecretStoreProblem.Locked;
                await Fixture.Engine.Providers.RefreshAsync(Fixture.Provider.Id, mayPrompt: false, Token);
                Fixture.Secrets.Problem = SecretStoreProblem.None;
                await Fixture.Engine.Providers.RefreshAsync(Fixture.Provider.Id, mayPrompt: false, Token);
                break;
            case "git checked again":
                Fixture.Git.Available = false;
                await Fixture.Engine.Providers.CheckGitAsync(findAgain: true, Token);
                Fixture.Git.Available = true;
                await Fixture.Engine.Providers.CheckGitAsync(findAgain: true, Token);
                break;
            case "the window gained focus":
                await Fixture.Engine.LookAgainForQueueAsync();
                break;
            default:
                await Threads.DeleteAsync(queued[0], Token);
                break;
        }

        await QuietPassAsync();

        _world.Stored(queued[1]).ShouldBe("queued");
        await BlockAsync(queued[1], SendBlock.PausedSinceReopened);
        Fixture.Provider.Requests.Count.ShouldBe(begun);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Opened_twice_or_after_a_crash_without_a_resume_they_are_paused_again(bool crash)
    {
        ThreadId[] queued = await ReopenedAsync(2);
        if (crash)
        {
            int passes = _world.Passes;
            await Fixture.StartAfterAKillAsync();
            await _world.PassAsync(passes + 1);
        }
        else
        {
            await Fixture.CloseAsync();
            await _world.StartAsync();
        }

        await QuietPassAsync();
        queued.Select(_world.Stored).ShouldBe(["queued", "queued"]);
        await BlockAsync(queued[0], SendBlock.PausedSinceReopened);
        TurnGate first = _world.HoldNextTurn();
        await Threads.ResumeQueueAsync(Token);
        await QueueWorld.WithinAsync(first.Reached, "the first turn");
    }

    [Fact]
    public async Task With_the_paused_ones_deleted_nothing_is_paused_any_more()
    {
        ThreadId[] queued = await ReopenedAsync(2);

        await Threads.DeleteAsync(queued[0], Token);
        (await RowsAsync()).Count(row => row.QueueBlock == SendBlock.PausedSinceReopened).ShouldBe(1);
        await Threads.DeleteAsync(queued[1], Token);

        (await RowsAsync()).ShouldAllBe(row => row.QueueBlock == SendBlock.None);
        await Threads.ResumeQueueAsync(Token);
        await _world.WorkingAsync("This run, one");
        await _world.WorkingAsync("This run, two");
        await BlockAsync(await _world.QueuedAsync("This run, three"), SendBlock.None);
    }

    [Fact]
    public async Task Quitting_while_resume_begins_the_first_waits_for_it_and_the_rest_are_paused_next_time()
    {
        ThreadId[] queued = await ReopenedAsync(2);
        (Task reached, TaskCompletionSource release) = _world.HoldWriteTo(ThreadState.Working);
        await Threads.ResumeQueueAsync(Token);
        await reached;

        IThreadService closing = Threads;
        Task close = Fixture.CloseAsync();
        close.IsCompleted.ShouldBeFalse();
        await closing.ResumeQueueAsync(Token);
        release.SetResult();
        await QueueWorld.WithinAsync(close, "the quit");

        queued.Select(_world.Stored).ShouldBe(["stopped", "queued"]);
        await closing.ResumeQueueAsync(Token);
        _world.Stored(queued[1]).ShouldBe("queued");
        await _world.StartAsync();
        await BlockAsync(queued[1], SendBlock.PausedSinceReopened);
    }

    [Fact]
    public async Task The_pause_and_the_resume_are_logged_as_counts_once_each()
    {
        await ReopenedAsync(2);
        await Threads.ResumeQueueAsync(Token);
        await Threads.ResumeQueueAsync(Token);
        await Fixture.CloseAsync();

        string[] lines = [.. Directory.EnumerateFiles(Fixture.LogDirectory, "*", SearchOption.AllDirectories).SelectMany(File.ReadAllLines)];
        lines.Where(line => line.Contains("paused until the queue is resumed", StringComparison.Ordinal)).ShouldHaveSingleItem().ShouldContain("\"Paused\":2");
        lines.Count(line => line.Contains("The queue is resumed", StringComparison.Ordinal)).ShouldBe(1);
        lines.ShouldAllBe(line => !line.Contains("Canary", StringComparison.Ordinal));
    }

    /// <summary>Two threads working and <paramref name="count"/> queued behind them, oldest first; then Saffron closed and opened again.</summary>
    private async Task<ThreadId[]> ReopenedAsync(int count)
    {
        await _world.StartAsync();
        await _world.WorkingAsync("One");
        await _world.WorkingAsync("Two");
        List<ThreadId> queued = [];
        for (int index = 0; index < count; index++)
        {
            // The store keeps the time to the millisecond: two of the same one are taken by id after a restart.
            _time.Advance(TimeSpan.FromSeconds(1));
            queued.Add(await _world.QueuedAsync($"Canary {index}"));
        }

        await Fixture.CloseAsync();
        await _world.StartAsync();
        _time.Advance(TimeSpan.FromSeconds(1));
        return [.. queued];
    }

    /// <summary>A pass asked for after everything before it: whatever was going to begin has, or has been left.</summary>
    private async Task QuietPassAsync()
    {
        int cap = (await Fixture.Engine.RunSettings.ReadAsync(Token)).RunningCap;
        await CapAsync(cap + 1);
        await CapAsync(cap);
    }

    private async Task CapAsync(int cap)
    {
        int before = _world.Passes;
        await Fixture.Engine.RunSettings.SetRunningCapAsync(cap, Token);
        await _world.PassAsync(before + 1);
    }

    private async Task<IReadOnlyList<AllThreadsRow>> RowsAsync()
    {
        await using IAsyncEnumerator<AllThreadsDeltaBatch> batches = Fixture.Engine.Workspace.ObserveAllThreadsAsync(Token).GetAsyncEnumerator(Token);
        (await batches.MoveNextAsync()).ShouldBeTrue();
        return batches.Current.Deltas.OfType<AllThreadsReset>().Single().Rows;
    }

    private async Task<AllThreadsRow> RowAsync(ThreadId thread) => (await RowsAsync()).Single(row => row.Id == thread);

    private async Task BlockAsync(ThreadId thread, SendBlock block)
    {
        await using ThreadView view = Fixture.Observe(thread);
        await view.WaitForAsync(seen => seen.Composer is { Block: SendBlock.Queued } composer && composer.QueueBlock == block);
    }
}
