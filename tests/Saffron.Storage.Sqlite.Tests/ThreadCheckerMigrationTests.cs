using Saffron.Core.Storage;
using Saffron.Storage.Sqlite.Migrations;
using Shouldly;
using Xunit;

namespace Saffron.Storage.Sqlite.Tests;

/// <summary>Feature 0046, AC-1: a thread's checker is off until the user turns it on, is kept with the thread and goes with it.</summary>
public sealed class ThreadCheckerMigrationTests : IAsyncDisposable
{
    private readonly StoreFixture _fixture = new();

    public ValueTask DisposeAsync() => _fixture.DisposeAsync();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static readonly DateTimeOffset At = new(2026, 12, 28, 9, 0, 0, TimeSpan.Zero);

    private static readonly ThreadCheckerRecord Checker = new("medium", "m-1", Untested: false);

    [Fact]
    public void The_script_is_the_twentieth_and_its_hash_is_in_the_shipped_list()
    {
        MigrationScripts.Embedded[19].Name.ShouldBe("0020_thread_checker");
        MigrationScripts.ShippedSha256[20].ShouldBe(MigrationScripts.Embedded[19].Sha256);
    }

    [Fact]
    public async Task It_is_off_in_a_new_thread_and_kept_once_it_is_on()
    {
        await using (SqliteThreadStore first = await _fixture.OpenAsync())
        {
            await first.WriteAsync(new WriteCommand([new InsertThread(_fixture.Thread("t1")), new InsertThread(_fixture.Thread("t2")), new TurnCheckerOn("t1", Checker, At)], Flush: true), Token);
        }

        SqliteThreadStore again = _fixture.Create();
        await again.OpenAsync(Token);

        (await again.ReadCheckerAsync("t1", Token)).ShouldBe(Checker);
        (await again.ReadCheckerAsync("t2", Token)).ShouldBeNull();
    }

    [Fact]
    public async Task Another_confirmed_model_takes_the_firsts_place_and_off_removes_it()
    {
        SqliteThreadStore store = await _fixture.OpenAsync();
        await store.WriteAsync(new WriteCommand([new InsertThread(_fixture.Thread("t1")), new TurnCheckerOn("t1", Checker, At)], Flush: true), Token);
        await store.WriteAsync(new WriteCommand([new TurnCheckerOn("t1", new ThreadCheckerRecord("large", null, Untested: true), At)], Flush: true), Token);

        (await store.ReadCheckerAsync("t1", Token)).ShouldBe(new ThreadCheckerRecord("large", null, Untested: true));

        await store.WriteAsync(new WriteCommand([new TurnCheckerOff("t1")], Flush: true), Token);
        (await store.ReadCheckerAsync("t1", Token)).ShouldBeNull();
    }

    [Fact]
    public async Task It_goes_with_a_deleted_thread()
    {
        SqliteThreadStore store = await _fixture.OpenAsync();
        await store.WriteAsync(new WriteCommand([new InsertThread(_fixture.Thread("t1")), new TurnCheckerOn("t1", Checker, At)], Flush: true), Token);
        await store.WriteAsync(new WriteCommand([new DeleteThread("t1")], Flush: true), Token);

        _fixture.Count("thread_checker").ShouldBe(0);
    }
}
