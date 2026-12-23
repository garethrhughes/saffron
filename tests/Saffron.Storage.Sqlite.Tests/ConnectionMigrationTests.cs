using Saffron.Core.Storage;
using Saffron.Storage.Sqlite.Migrations;
using Shouldly;
using Xunit;

namespace Saffron.Storage.Sqlite.Tests;

/// <summary>
/// Feature 0039 (ADR 0083): how a connection's tool was described on Allow is Saffron's own and no thread's; what a thread allows of it, and
/// its calls that were cut off, are the thread's and go with it.
/// </summary>
public sealed class ConnectionMigrationTests : IAsyncDisposable
{
    private static readonly DateTimeOffset At = new(2026, 12, 23, 9, 0, 0, TimeSpan.Zero);
    private static readonly ConnectionToolKey Find = new("notes", "find");
    private static readonly ConnectionToolKey Send = new("notes", "send");

    private readonly StoreFixture _fixture = new();

    public ValueTask DisposeAsync() => _fixture.DisposeAsync();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public void The_script_is_the_seventeenth_and_its_hash_is_in_the_shipped_list()
    {
        MigrationScripts.Embedded[16].Name.ShouldBe("0017_connections");
        MigrationScripts.ShippedSha256[17].ShouldBe(MigrationScripts.Embedded[16].Sha256);
    }

    [Fact]
    public async Task What_is_kept_of_a_tool_is_read_back_replaced_and_forgotten()
    {
        await using (SqliteThreadStore first = await _fixture.OpenAsync())
        {
            await WriteAsync(first, new KeepConnectionDefinition(new(Find, "run", "one", "d1", "s1"), At), new KeepConnectionDefinition(new(Send, "run", "one", "d1", "s1"), At));
            await WriteAsync(first, new KeepConnectionDefinition(new(Find, "run2", "two", "d2", "s2"), At), new ForgetConnectionDefinition(Send));
        }

        SqliteThreadStore again = _fixture.Create();
        (await again.OpenAsync(Token)).ShouldBe(StoreOpenOutcome.Ready);

        (await again.ReadConnectionDefinitionsAsync(Token)).ShouldBe([new(Find, "run2", "two", "d2", "s2")]);
    }

    [Fact]
    public async Task A_threads_allowances_and_cut_off_calls_are_its_own_and_go_with_it()
    {
        SqliteThreadStore store = await _fixture.OpenAsync();
        await WriteAsync(
            store, new InsertThread(_fixture.Thread("t1")), new InsertThread(_fixture.Thread("t2")), new GiveConnectionAllowance("t1", Send, "one", At, 4), new GiveConnectionAllowance("t1", Find, "one", At, 5),
            new GiveConnectionAllowance("t2", Find, "one", At, 4), new NoteConnectionCall("t1", 7, Find), new NoteConnectionCall("t1", 8, Send), new NoteConnectionCall("t2", 7, Find));

        await WriteAsync(store, new GiveConnectionAllowance("t1", Send, "two", At, 9), new ForgetConnectionCall("t1", 8));
        (await store.ReadConnectionAllowancesAsync("t1", Token)).ShouldBe([(Find, "one"), (Send, "two")]);
        (await store.ReadConnectionCallsAsync("t1", Token)).ShouldBe([(7, Find)]);
        await WriteAsync(store, new WithdrawConnectionAllowance("t1", Find));
        (await store.ReadConnectionAllowancesAsync("t1", Token)).ShouldBe([(Send, "two")]);

        await WriteAsync(store, new DeleteThread("t1"));
        _fixture.Count("thread_connection_allowance", "thread_id = 't1'").ShouldBe(0);
        _fixture.Count("thread_connection_call", "thread_id = 't1'").ShouldBe(0);
        (await store.ReadConnectionAllowancesAsync("t2", Token)).ShouldBe([(Find, "one")]);
        (await store.ReadConnectionCallsAsync("t2", Token)).ShouldBe([(7, Find)]);
    }

    private static async Task WriteAsync(SqliteThreadStore store, params WriteOp[] ops) => await store.WriteAsync(new WriteCommand([.. ops], Flush: true), Token);
}
