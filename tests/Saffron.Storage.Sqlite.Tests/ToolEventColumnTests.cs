using Saffron.Core.Storage;
using Shouldly;
using Xunit;

namespace Saffron.Storage.Sqlite.Tests;

/// <summary>The two columns of <c>0002_tool_events.sql</c> and the read by reference (feature 0002, sections 4.3 to 4.5; AC-11, AC-12).</summary>
public sealed class ToolEventColumnTests : IAsyncDisposable
{
    private readonly StoreFixture _fixture = new();

    public ValueTask DisposeAsync() => _fixture.DisposeAsync();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task An_events_blob_ref_and_ref_seq_are_kept_and_read_back()
    {
        SqliteThreadStore store = await _fixture.OpenAsync();
        StoredEvent call = _fixture.Event("t1", 1, "tool_call") with { BlobRef = "ab12" };
        StoredEvent result = _fixture.Event("t1", 2, "tool_result") with { RefSeq = 1 };

        await store.WriteAsync(new WriteCommand([new InsertThread(_fixture.Thread("t1")), new AppendEvent(call), new AppendEvent(result)], Flush: true), Token);

        IReadOnlyList<StoredEvent> read = await store.ReadEventsAsync("t1", long.MaxValue, 10, [], Token);
        read.Select(stored => (stored.BlobRef, stored.RefSeq)).ShouldBe([("ab12", (long?)null), (null, 1)]);
        _fixture.Count("event", "blob_ref = 'ab12' AND ref_seq IS NULL").ShouldBe(1);
        _fixture.Count("event", "blob_ref IS NULL AND ref_seq = 1").ShouldBe(1);
    }

    [Fact]
    public async Task Reading_by_reference_returns_only_that_kind_with_a_ref_seq_in_the_range()
    {
        SqliteThreadStore store = await _fixture.OpenAsync();
        await store.WriteAsync(
            new WriteCommand(
                [
                    new InsertThread(_fixture.Thread("t1")),
                    new InsertThread(_fixture.Thread("t2")),
                    new AppendEvent(_fixture.Event("t1", 1, "tool_call")),
                    new AppendEvent(_fixture.Event("t1", 2, "tool_call")),
                    new AppendEvent(_fixture.Event("t1", 3, "tool_call")),
                    new AppendEvent(_fixture.Event("t1", 4, "tool_result") with { RefSeq = 3 }),
                    new AppendEvent(_fixture.Event("t1", 5, "tool_result") with { RefSeq = 1 }),
                    new AppendEvent(_fixture.Event("t1", 6, "other") with { RefSeq = 2 }),
                    new AppendEvent(_fixture.Event("t1", 7, "tool_result") with { RefSeq = 2 }),
                    new AppendEvent(_fixture.Event("t2", 1, "tool_result") with { RefSeq = 2 }),
                ],
                Flush: true),
            Token);

        IReadOnlyList<StoredEvent> read = await store.ReadByRefAsync("t1", 2, 3, "tool_result", Token);

        read.Select(stored => (stored.Seq, stored.RefSeq)).ShouldBe([(4L, (long?)3), (7L, 2)]);
    }
}
