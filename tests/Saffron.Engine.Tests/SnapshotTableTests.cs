using System.Text.Json;
using Saffron.Contracts.Threads;
using Saffron.Core.Git;
using Saffron.Core.Storage;
using Saffron.Core.Threads;
using Shouldly;
using Xunit;

namespace Saffron.Engine.Tests;

/// <summary>
/// What step 0 of slice 2d gives the engine stream to build on (feature 0005, section 15): the fixture's database already
/// has <c>git_snapshot</c>, from the script still in <c>Migrations/Pending/</c>, and a thread with no snapshot runs as before.
/// </summary>
public sealed class SnapshotTableTests : IAsyncDisposable
{
    private readonly EngineFixture _fixture = new();

    public ValueTask DisposeAsync() => _fixture.DisposeAsync();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_thread_that_ran_a_turn_has_no_snapshot_and_none_was_asked_of_git()
    {
        await _fixture.StartAsync();
        ThreadId thread = await _fixture.RunThreadAsync();

        (await _fixture.Store.ReadSnapshotsAsync(thread.Value, Token)).ShouldBeEmpty();
        _fixture.Git.Calls.ShouldNotContain("capture");
    }

    [Fact]
    public async Task A_snapshot_row_written_with_its_event_is_read_back_after_a_restart()
    {
        await _fixture.StartAsync();
        ThreadId thread = await _fixture.RunThreadAsync();
        long seq = (await _fixture.Store.ReadHighestSeqAsync(Token))[thread.Value] + 1;
        SnapshotRecord row = new(
            thread.Value, 0, SnapshotKinds.Baseline, new string('a', 40), new string('b', 40), null, null, seq, Gap: false, SnapshotSkips.None,
            DateTimeOffset.FromUnixTimeMilliseconds(1_800_000_000_000));
        string payload = JsonSerializer.Serialize(new SnapshotPayload(row.Kind, SnapshotOutcomes.Written, row.N, row.CommitId, Changed: false), EventJson.Default.SnapshotPayload);

        await _fixture.Store.WriteAsync(
            new WriteCommand([new AppendEvent(new StoredEvent(thread.Value, seq, null, EventKinds.Snapshot, row.CreatedAt, payload)), new InsertSnapshot(row)], Flush: true), Token);
        await _fixture.RestartAsync();

        (await _fixture.Store.ReadSnapshotsAsync(thread.Value, Token)).ShouldBe([row]);
    }
}
