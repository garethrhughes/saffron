using Saffron.Contracts.Changes;
using Saffron.Contracts.Hosting;
using Saffron.Contracts.Threads;
using Saffron.Core.Git;
using Saffron.Core.Providers;
using Saffron.Core.Storage;
using Saffron.Engine.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Engine.Tests;

/// <summary>
/// DQ-82 (review of the 0001 fixes, item 2): the round counts turns, not steps. An answer asked for again is one turn,
/// though its end's snapshot carries the second attempt's step (review 0001, 3b m2).
/// </summary>
public sealed class RoundAfterAskAgainTests : IAsyncDisposable
{
    private const string Developer = """
        ---
        name: developer
        description: Makes the change
        returns:
          summary: { type: text }
        ---
        Make the change.
        """;

    private const string Valid = """{"summary":"Done"}""";

    private const string Wrong = """{"summary":7}""";

    private readonly SnapshotWorld _world;

    private InterceptingStore _store = null!;

    public RoundAfterAskAgainTests()
    {
        EngineFixture fixture = new() { WrapStore = store => _store = new InterceptingStore(store) };
        fixture.HomeDirectory = Path.Combine(fixture.Root, "home");
        string agents = Path.Combine(fixture.HomeDirectory, AppIdentity.GlobalFolderName, "agents");
        Directory.CreateDirectory(agents);
        File.WriteAllText(Path.Combine(agents, "developer.md"), Developer + "\n");
        _world = new SnapshotWorld(fixture);
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private EngineFixture Fixture => _world.Fixture;

    public ValueTask DisposeAsync() => _world.DisposeAsync();

    /// <summary>A reply that does <paramref name="act"/> to the folder, then returns <paramref name="json"/>.</summary>
    private FakeTurn Returning(string json, Action<string>? act = null) => _world.Acting(act ?? (_ => { }))
        .Emit(new MessageStarted()).Emit(new TextDelta("Done.")).Emit(new MessageCompleted("Done.")).Emit(new OutputReturned(json)).Emit(new TurnCompleted());

    private async Task<ThreadId> StartAsync()
    {
        StartThreadResult result = await _world.Threads.StartAsync(new ProjectSource(_world.ProjectId), "Change it", SnapshotWorld.Checkout, "developer", Token);
        return result.ShouldBeOfType<ThreadStarted>().Id;
    }

    [Fact]
    public async Task An_answer_asked_for_again_is_one_round_in_both_scopes()
    {
        await _world.StartAsync();
        Fixture.Provider.Enqueue(Returning(Wrong, folder => SnapshotWorld.Write(folder, "a.txt", "one\n")));
        Fixture.Provider.Enqueue(Returning(Valid));
        ThreadId thread = await StartAsync();

        IReadOnlyList<SnapshotRecord> rows = await _world.RowsAsync(thread, attempts: 2);

        rows.Select(row => row.Kind).ShouldBe([SnapshotKinds.Baseline, SnapshotKinds.AfterTurn]);
        rows[0].StepExecutionId.ShouldNotBe(rows[1].StepExecutionId);
        (await _world.ListAsync(thread, ChangesScope.ThisRound)).Round.ShouldBe(1);
        (await _world.ListAsync(thread, ChangesScope.WholeThread)).Round.ShouldBe(1);
    }

    [Fact]
    public async Task An_answer_asked_for_again_after_a_turn_whose_end_was_not_recorded_is_the_second_round()
    {
        await _world.StartAsync();
        Fixture.Provider.Enqueue(Returning(Valid, folder =>
        {
            SnapshotWorld.Write(folder, "a.txt", "one\n");
            _store.FailWrite = command => command.Ops.OfType<InsertSnapshot>().Any();
        }));
        ThreadId thread = await StartAsync();
        await _world.AttemptsAsync(thread, 2);

        Fixture.Provider.Enqueue(Returning(Wrong, folder => SnapshotWorld.Write(folder, "a.txt", "two\n")));
        Fixture.Provider.Enqueue(Returning(Valid));
        (await _world.Threads.SendAsync(thread, "More", Token)).ShouldBe(SendBlock.None);
        IReadOnlyList<SnapshotRecord> rows = await _world.RowsAsync(thread, attempts: 4);

        rows.Select(row => (row.Kind, row.Gap)).ShouldBe([(SnapshotKinds.Baseline, false), (SnapshotKinds.BeforeTurn, true), (SnapshotKinds.AfterTurn, false)]);
        (await _world.ListAsync(thread, ChangesScope.ThisRound)).Round.ShouldBe(2);
        (await _world.ListAsync(thread, ChangesScope.WholeThread)).Round.ShouldBe(2);
    }
}
