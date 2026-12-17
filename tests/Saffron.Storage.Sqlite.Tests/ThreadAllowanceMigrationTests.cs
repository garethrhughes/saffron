using Saffron.Contracts.Threads;
using Saffron.Core.Storage;
using Saffron.Storage.Sqlite.Migrations;
using Shouldly;
using Xunit;

namespace Saffron.Storage.Sqlite.Tests;

/// <summary>
/// Feature 0031, AC-6 (ADR 0072, point 1): a thread's allowances are kept with the thread, read back after a restart,
/// withdrawn, and go with the thread when it is deleted.
/// </summary>
public sealed class ThreadAllowanceMigrationTests : IAsyncDisposable
{
    private readonly StoreFixture _fixture = new();

    public ValueTask DisposeAsync() => _fixture.DisposeAsync();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static readonly DateTimeOffset At = new(2026, 12, 17, 9, 0, 0, TimeSpan.Zero);

    [Fact]
    public void The_script_is_the_twelfth_and_its_hash_is_in_the_shipped_list()
    {
        MigrationScripts.Embedded[11].Name.ShouldBe("0012_thread_allowance");
        MigrationScripts.ShippedSha256[12].ShouldBe(MigrationScripts.Embedded[11].Sha256);
    }

    [Fact]
    public async Task A_given_allowance_is_read_back_after_the_store_is_opened_again()
    {
        await using (SqliteThreadStore first = await _fixture.OpenAsync())
        {
            await first.WriteAsync(
                new WriteCommand([new InsertThread(_fixture.Thread("t1")), new GiveThreadAllowance("t1", ThreadAllowance.BuildsAndTests, At, DecisionSeq: 4)], Flush: true), Token);
        }

        SqliteThreadStore again = _fixture.Create();
        (await again.OpenAsync(Token)).ShouldBe(StoreOpenOutcome.Ready);

        (await again.ReadAllowancesAsync("t1", Token)).ShouldBe([ThreadAllowance.BuildsAndTests]);
    }

    [Fact]
    public async Task Giving_the_same_allowance_twice_keeps_one()
    {
        SqliteThreadStore store = await _fixture.OpenAsync();
        await store.WriteAsync(new WriteCommand([new InsertThread(_fixture.Thread("t1")), new GiveThreadAllowance("t1", ThreadAllowance.Reading, At, 4)], Flush: true), Token);
        await store.WriteAsync(new WriteCommand([new GiveThreadAllowance("t1", ThreadAllowance.Reading, At, 9)], Flush: true), Token);

        (await store.ReadAllowancesAsync("t1", Token)).ShouldBe([ThreadAllowance.Reading]);
    }

    [Fact]
    public async Task A_withdrawn_allowance_is_gone_and_the_other_stays()
    {
        SqliteThreadStore store = await _fixture.OpenAsync();
        await store.WriteAsync(
            new WriteCommand(
                [new InsertThread(_fixture.Thread("t1")), new GiveThreadAllowance("t1", ThreadAllowance.Reading, At, 4), new GiveThreadAllowance("t1", ThreadAllowance.BuildsAndTests, At, 6)],
                Flush: true),
            Token);
        await store.WriteAsync(new WriteCommand([new WithdrawThreadAllowance("t1", ThreadAllowance.Reading)], Flush: true), Token);

        (await store.ReadAllowancesAsync("t1", Token)).ShouldBe([ThreadAllowance.BuildsAndTests]);
    }

    [Fact]
    public async Task Another_threads_allowances_are_its_own()
    {
        SqliteThreadStore store = await _fixture.OpenAsync();
        await store.WriteAsync(
            new WriteCommand([new InsertThread(_fixture.Thread("t1")), new InsertThread(_fixture.Thread("t2")), new GiveThreadAllowance("t1", ThreadAllowance.Reading, At, 4)], Flush: true),
            Token);

        (await store.ReadAllowancesAsync("t2", Token)).ShouldBeEmpty();
    }

    [Fact]
    public async Task A_deleted_threads_allowances_go_with_it()
    {
        SqliteThreadStore store = await _fixture.OpenAsync();
        await store.WriteAsync(new WriteCommand([new InsertThread(_fixture.Thread("t1")), new GiveThreadAllowance("t1", ThreadAllowance.Reading, At, 4)], Flush: true), Token);
        await store.WriteAsync(new WriteCommand([new DeleteThread("t1")], Flush: true), Token);

        _fixture.Count("thread_allowance").ShouldBe(0);
    }

    [Fact]
    public async Task An_allowance_of_any_other_name_is_refused_by_the_table()
    {
        await _fixture.OpenAsync();

        Should.Throw<Microsoft.Data.Sqlite.SqliteException>(() =>
        {
            _fixture.Execute("PRAGMA foreign_keys = OFF; INSERT INTO thread_allowance (thread_id, allowance, given_at, decision_seq) VALUES ('t1', 'everything', 0, 1)");
        });
    }
}
