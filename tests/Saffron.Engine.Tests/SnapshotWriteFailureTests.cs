using Saffron.Contracts.Changes;
using Saffron.Contracts.Threads;
using Saffron.Core.Git;
using Saffron.Core.Storage;
using Saffron.Core.Threads;
using Saffron.Engine.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Engine.Tests;

/// <summary>Feature 0005, sections 6.3 and 11.1: what a write the database refuses does to a thread's snapshots.</summary>
public sealed class SnapshotWriteFailureTests : IAsyncDisposable
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan Window = TimeSpan.FromMilliseconds(300);

    private readonly SnapshotWorld _world;
    private InterceptingStore _store = null!;

    public SnapshotWriteFailureTests() => _world = new SnapshotWorld(new EngineFixture { WrapStore = store => _store = new InterceptingStore(store) });

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private EngineFixture Fixture => _world.Fixture;

    public ValueTask DisposeAsync() => _world.DisposeAsync();

    [Fact]
    public async Task A_row_that_cannot_be_written_is_a_failed_snapshot_and_its_ref_is_pruned_by_the_next()
    {
        await _world.StartAsync();
        Fixture.Provider.Enqueue(_world.Editing(folder =>
        {
            SnapshotWorld.Write(folder, "notes.txt", "one\n");
            _store.FailWrite = command => command.Ops.OfType<InsertSnapshot>().Any();
        }));

        ThreadId thread = await _world.RunAsync(SnapshotWorld.Worktree);
        List<SnapshotPayload> attempts = await _world.AttemptsAsync(thread, 2);

        // The turn ended as it would have: the snapshot's own failure is an event, and the ref git wrote has no row.
        attempts[1].ShouldBe(new SnapshotPayload(SnapshotKinds.AfterTurn, SnapshotOutcomes.Failed, Code: SnapshotCodes.StoreWriteFailed));
        (await Fixture.Store.ReadSnapshotsAsync(thread.Value, Token)).Select(row => row.N).ShouldBe([0]);
        _world.Git.SnapshotRefs(_world.Place(thread)).Keys.Order().ShouldBe([0, 1]);
        (await _world.ListAsync(thread, ChangesScope.ThisRound)).Recording.ShouldBe(RecordingState.Failed);

        await _world.SendAsync(thread, turn: 2);
        IReadOnlyList<SnapshotRecord> rows = await _world.RowsAsync(thread, attempts: 4);

        // The marker before the next turn took the number: the ref left behind was pruned first (section 3.4, step 10).
        rows.Select(row => (row.N, row.Kind, row.Gap)).ShouldBe([(0, SnapshotKinds.Baseline, false), (1, SnapshotKinds.BeforeTurn, true), (2, SnapshotKinds.AfterTurn, false)]);
        _world.Git.Calls.Count(call => call == "prune").ShouldBe(1);
        _world.Git.SnapshotRefs(_world.Place(thread)).ShouldBe(rows.ToDictionary(row => row.N, row => row.CommitId), ignoreOrder: true);
    }

    [Fact]
    public async Task The_round_counts_a_turn_whose_end_could_not_be_recorded()
    {
        // Review 0001, design answers m-1 (DQ-82): the round is the turns ended, not the turn ends recorded.
        await _world.StartAsync();
        Fixture.Provider.Enqueue(_world.Editing(folder =>
        {
            SnapshotWorld.Write(folder, "notes.txt", "one\n");
            _store.FailWrite = command => command.Ops.OfType<InsertSnapshot>().Any();
        }));
        ThreadId thread = await _world.RunAsync(SnapshotWorld.Worktree);
        await _world.AttemptsAsync(thread, 2);

        await _world.SendAsync(thread, turn: 2);
        await _world.RowsAsync(thread, attempts: 4);

        (await _world.ListAsync(thread, ChangesScope.ThisRound)).Round.ShouldBe(2);
    }

    [Fact]
    public async Task A_turn_whose_end_could_not_be_written_takes_no_snapshot_of_it()
    {
        await _world.StartAsync();
        Fixture.Provider.Enqueue(_world.Editing(folder =>
        {
            SnapshotWorld.Write(folder, "notes.txt", "one\n");
            _store.FailWrite = command => command.Ops.OfType<AppendEvent>().Any(op => op.Event.Kind == EventKinds.StepFinished);
        }));
        ThreadId thread = await _world.RunAsync(SnapshotWorld.Worktree);

        await _world.SendAsync(thread, turn: 2);
        List<SnapshotPayload> attempts = await _world.AttemptsAsync(thread, 3);

        // Section 6.3: a snapshot follows a committed end only. The first turn's change is taken up by the marker before the second.
        attempts.Select(attempt => (attempt.Kind, attempt.Changed)).ShouldBe(
            [(SnapshotKinds.Baseline, null), (SnapshotKinds.BeforeTurn, true), (SnapshotKinds.AfterTurn, false)]);
    }

    [Fact]
    public async Task A_send_before_the_turns_end_is_committed_still_waits_for_its_snapshot()
    {
        // The one test that holds SnapshotTail and not the gate: the end is in memory and its write is held, so the
        // snapshot of it is owed, has not started and holds no gate. (Review R3: everything held here is let go in the
        // finally, and every wait has a bound, so a break in the engine is red in seconds and never a hang.)
        await _world.StartAsync();
        TaskCompletionSource hold = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TurnGate second = new();
        List<string> recordedWhenTheSecondTurnBegan = [];
        try
        {
            Fixture.Provider.Enqueue(_world.Editing(folder =>
            {
                SnapshotWorld.Write(folder, "notes.txt", "one\n");
                _store.BeforeFlushBlocking = hold.Task;
            }));
            Fixture.Provider.Enqueue(_world.Acting(_ => recordedWhenTheSecondTurnBegan.AddRange(_world.Git.Calls.Where(call => call is "capture" or "snapshot")))
                .Wait(second).Emit(new Saffron.Core.Providers.TurnCompleted()));
            ThreadId thread = await _world.BeginAsync(SnapshotWorld.Worktree);
            await using ThreadView view = Fixture.Observe(thread);
            await view.WaitForAsync(seen => seen.Header?.State == ThreadState.Done && _store.BeforeFlushBlocking is null);

            (await _world.Threads.SendAsync(thread, "More", Token)).ShouldBe(SendBlock.None);

            // The window in which a turn that did not wait would be given the folder. It cannot be an assertion on order
            // alone: once the write is let go, a turn that did not wait and the owed snapshot race for the gate, and
            // either may win. A slow machine can only make a broken engine pass here, never a sound one fail.
            await Task.WhenAny(second.Reached, Task.Delay(Window, Token));
            bool givenTheFolderEarly = second.Reached.IsCompleted;
            int capturesWhileHeld = _world.Git.Calls.Count(call => call == "capture");

            hold.SetResult();
            await second.Reached.WaitAsync(Patience, Token);
            second.Release();
            await view.WaitForTurnAsync(2, ThreadState.Done);
            List<SnapshotPayload> attempts = await _world.AttemptsAsync(thread, 3);

            givenTheFolderEarly.ShouldBeFalse("the next turn was given the folder before the snapshot of the turn before");

            // Recorded order. While the write was held nothing but the baseline had been captured: the next turn had not
            // taken its own snapshot ahead of the one owed. When the provider was handed the second turn, the snapshot of
            // the first turn's end was already captured and written. And no before-turn marker was ever needed.
            capturesWhileHeld.ShouldBe(1);
            recordedWhenTheSecondTurnBegan.ShouldBe(["capture", "snapshot", "capture", "snapshot", "capture"]);
            attempts.Select(attempt => (attempt.Kind, attempt.Changed)).ShouldBe(
                [(SnapshotKinds.Baseline, null), (SnapshotKinds.AfterTurn, true), (SnapshotKinds.AfterTurn, false)]);
        }
        finally
        {
            hold.TrySetResult();
            second.Release();
        }
    }

    [Fact]
    public async Task A_deletion_that_could_not_be_written_leaves_the_thread_with_its_snapshots_and_able_to_take_more()
    {
        await _world.StartAsync();
        Fixture.Provider.Enqueue(_world.Editing(folder => SnapshotWorld.Write(folder, "notes.txt", "one\n")));
        ThreadId thread = await _world.RunAsync(SnapshotWorld.Worktree);
        await _world.AttemptsAsync(thread, 2);
        _store.FailWrite = command => command.Ops.OfType<DeleteThread>().Any();

        await Should.ThrowAsync<StoreWriteException>(() => _world.Threads.DeleteAsync(thread, WorkspaceRemoval.Keep, Token));

        Directory.Exists(_world.StoreFolder(thread)).ShouldBeTrue();
        Fixture.Provider.Enqueue(_world.Editing(folder => SnapshotWorld.Write(folder, "notes.txt", "two\n")));
        await _world.SendAsync(thread, turn: 2);
        (await _world.RowsAsync(thread, attempts: 3)).Count.ShouldBe(3);
        (await _world.ListAsync(thread, ChangesScope.ThisRound)).Files.Count.ShouldBe(1);
    }
}
