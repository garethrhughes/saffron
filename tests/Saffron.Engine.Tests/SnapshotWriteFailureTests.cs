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
        await _world.StartAsync();
        TaskCompletionSource hold = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TurnGate second = new();
        Fixture.Provider.Enqueue(_world.Editing(folder =>
        {
            SnapshotWorld.Write(folder, "notes.txt", "one\n");
            _store.BeforeFlushBlocking = hold.Task;
        }));
        Fixture.Provider.Enqueue(new FakeTurn().Session().Wait(second).Emit(new Saffron.Core.Providers.TurnCompleted()));
        ThreadId thread = await _world.BeginAsync(SnapshotWorld.Worktree);
        await using ThreadView view = Fixture.Observe(thread);
        await view.WaitForAsync(seen => seen.Header?.State == ThreadState.Done && _store.BeforeFlushBlocking is null);

        // The end is in memory and its write is held: the snapshot of it is owed but has not started, and holds no gate.
        (await _world.Threads.SendAsync(thread, "More", Token)).ShouldBe(SendBlock.None);
        await Task.WhenAny(second.Reached, Task.Delay(TimeSpan.FromMilliseconds(300), Token));
        second.Reached.IsCompleted.ShouldBeFalse("the next turn was given the folder before the snapshot of the turn before");

        hold.SetResult();
        await second.Reached;
        second.Release();
        await view.WaitForTurnAsync(2, ThreadState.Done);
        List<SnapshotPayload> attempts = await _world.AttemptsAsync(thread, 3);
        attempts.Select(attempt => (attempt.Kind, attempt.Changed)).ShouldBe(
            [(SnapshotKinds.Baseline, null), (SnapshotKinds.AfterTurn, true), (SnapshotKinds.AfterTurn, false)]);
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
