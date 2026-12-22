using Saffron.Core.Storage;
using Saffron.Engine.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Storage.Sqlite.Tests;

/// <summary>
/// The store closes for good (the code review of slice 5d's join): a read on its way is waited for, a later one is refused, and once
/// it has closed no connection of its own holds the file or can come back to it.
/// </summary>
public sealed class StoreCloseTests : IAsyncDisposable
{
    private readonly StoreFixture _fixture = new();
    private readonly TaskCompletionSource _reading = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource _letGo = new(TaskCreationOptions.RunContinuationsAsynchronously);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public async ValueTask DisposeAsync()
    {
        _letGo.TrySetResult();
        await _fixture.DisposeAsync();
    }

    [Fact]
    public async Task Closing_waits_for_a_read_that_is_on_its_way_and_leaves_only_the_database()
    {
        SqliteThreadStore store = await ReadingAsync();
        Task<IReadOnlyList<ThreadRecord>> read = store.ReadThreadsAsync(Token);
        await _reading.Task.WaitAsync(Patience.Limit, Token);

        Task close = store.DisposeAsync().AsTask();
        await CloseWaitsAsync(close);
        _letGo.SetResult();
        await close.WaitAsync(Patience.Limit, Token);

        (await read).ShouldHaveSingleItem().Id.ShouldBe("t");
        Directory.GetFiles(_fixture.Directory).Select(Path.GetFileName).ShouldBe(["saffron.db"]);
    }

    [Fact]
    public async Task A_read_asked_for_once_the_store_closes_is_cancelled_and_opens_nothing()
    {
        SqliteThreadStore store = await ReadingAsync();
        Task<IReadOnlyList<ThreadRecord>> read = store.ReadThreadsAsync(Token);
        await _reading.Task.WaitAsync(Patience.Limit, Token);
        int opened = 0;
        store.ReadOpened = () => opened++;
        Task close = store.DisposeAsync().AsTask();

        // As the store closes, then once it has.
        await Should.ThrowAsync<OperationCanceledException>(() => store.ReadThreadsAsync(Token));
        _letGo.SetResult();
        await close.WaitAsync(Patience.Limit, Token);
        await read;
        await Should.ThrowAsync<OperationCanceledException>(() => store.ReadEventsAsync("t", long.MaxValue, 1, [], Token));

        opened.ShouldBe(0);
        Directory.GetFiles(_fixture.Directory).Select(Path.GetFileName).ShouldBe(["saffron.db"]);
    }

    [Fact]
    public async Task A_read_asked_for_while_the_last_write_is_on_its_way_is_refused()
    {
        SqliteThreadStore store = await _fixture.OpenAsync();
        TaskCompletionSource writing = new(TaskCreationOptions.RunContinuationsAsynchronously);
        store.BatchCommitted = _ =>
        {
            writing.TrySetResult();
            Patience.Block(_letGo.Task, "the writer was let go", Token);
        };
        ValueTask written = store.WriteAsync(new WriteCommand([new InsertThread(_fixture.Thread("t"))], Flush: true), Token);
        await writing.Task.WaitAsync(Patience.Limit, Token);

        Task close = store.DisposeAsync().AsTask();
        await Should.ThrowAsync<OperationCanceledException>(() => store.ReadThreadsAsync(Token));
        close.IsCompleted.ShouldBeFalse();

        _letGo.SetResult();
        await written;
        await close.WaitAsync(Patience.Limit, Token);
        _fixture.Count("thread").ShouldBe(1);
    }

    [Fact]
    public async Task A_read_that_never_ends_holds_the_close_up_for_a_moment_only()
    {
        SqliteThreadStore store = await ReadingAsync();
        Task<IReadOnlyList<ThreadRecord>> read = store.ReadThreadsAsync(Token);
        await _reading.Task.WaitAsync(Patience.Limit, Token);

        Task close = store.DisposeAsync().AsTask();
        await CloseWaitsAsync(close);
        _fixture.Time.Advance(SqliteThreadStore.ReadsPatience);

        await close.WaitAsync(Patience.Limit, Token);
        read.IsCompleted.ShouldBeFalse();
        _letGo.SetResult();
        await read;
    }

    [Fact]
    public async Task A_read_that_fails_or_is_given_up_is_not_waited_for()
    {
        SqliteThreadStore store = await _fixture.OpenAsync();
        store.ReadOpened = () => throw new InvalidOperationException("The test broke this read.");
        await Should.ThrowAsync<InvalidOperationException>(() => store.ReadThreadsAsync(Token));
        store.ReadOpened = null;
        await Should.ThrowAsync<OperationCanceledException>(() => store.ReadThreadsAsync(new CancellationToken(canceled: true)));

        // The clock never moves: a close that waited for either would not end.
        await store.DisposeAsync().AsTask().WaitAsync(Patience.Limit, Token);
    }

    /// <summary>A store with one thread, whose next read stands still with its connection open.</summary>
    private async Task<SqliteThreadStore> ReadingAsync()
    {
        SqliteThreadStore store = await _fixture.OpenAsync();
        await store.WriteAsync(new WriteCommand([new InsertThread(_fixture.Thread("t"))], Flush: true), Token);
        store.ReadOpened = () =>
        {
            store.ReadOpened = null;
            _reading.SetResult();
            Patience.Block(_letGo.Task, "the read was let go", Token);
        };
        return store;
    }

    /// <summary>The close has come to its wait for the reads: its clock is armed. One that does not wait ends instead.</summary>
    private async Task CloseWaitsAsync(Task close)
    {
        Task armed = _fixture.Time.ArmedAtAsync(_fixture.Time.GetTimestamp() + SqliteThreadStore.ReadsPatience.Ticks, Token);
        (await Task.WhenAny(armed, close).WaitAsync(Patience.Limit, Token)).ShouldBeSameAs(armed, "the store closed with a read on its way");
    }
}
