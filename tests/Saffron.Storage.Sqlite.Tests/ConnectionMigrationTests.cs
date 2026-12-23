using Saffron.Contracts.Connections;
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
    private static readonly ConnectionToolKey Find = new(ConnectionRef.User("notes"), "find");
    private static readonly ConnectionToolKey Send = new(ConnectionRef.User("notes"), "send");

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

    [Fact]
    public void The_scopes_script_is_the_eighteenth_and_its_hash_is_in_the_shipped_list()
    {
        MigrationScripts.Embedded[17].Name.ShouldBe("0018_connection_scope");
        MigrationScripts.ShippedSha256[18].ShouldBe(MigrationScripts.Embedded[17].Sha256);
    }

    /// <summary>Feature 0040, AC-22: a project's connection of the same name is another connection, in all three tables.</summary>
    [Fact]
    public async Task Two_connections_of_one_name_in_two_files_have_rows_of_their_own()
    {
        ConnectionToolKey projects = new(new ConnectionRef("p1", "notes"), "find");
        ConnectionToolKey others = new(new ConnectionRef("p2", "notes"), "find");
        SqliteThreadStore store = await _fixture.OpenAsync();
        await WriteAsync(store, new InsertThread(_fixture.Thread("t1")));
        foreach ((ConnectionToolKey key, string text) in ((ConnectionToolKey, string)[])[(Find, "user"), (projects, "first"), (others, "second")])
        {
            await WriteAsync(store, new KeepConnectionDefinition(new(key, "run", text, "d", "s"), At), new GiveConnectionAllowance("t1", key, text, At, 4), new NoteConnectionCall("t1", text.Length, key));
        }

        (await store.ReadConnectionDefinitionsAsync(Token)).Select(kept => (kept.Key, kept.Definition)).ShouldBe([(projects, "first"), (others, "second"), (Find, "user")], ignoreOrder: true);
        (await store.ReadConnectionAllowancesAsync("t1", Token)).ShouldBe([(projects, "first"), (others, "second"), (Find, "user")], ignoreOrder: true);
        (await store.ReadConnectionCallsAsync("t1", Token)).ShouldBe([(4, Find), (5, projects), (6, others)]);

        await WriteAsync(store, new ForgetConnectionDefinition(projects), new WithdrawConnectionAllowance("t1", projects));

        (await store.ReadConnectionDefinitionsAsync(Token)).Select(kept => kept.Key).ShouldBe([others, Find], ignoreOrder: true);
        (await store.ReadConnectionAllowancesAsync("t1", Token)).Select(held => held.Key).ShouldBe([others, Find], ignoreOrder: true);
    }

    [Fact]
    public async Task What_was_kept_before_there_were_scopes_is_the_users()
    {
        await using (SqliteThreadStore old = _fixture.Create([.. MigrationScripts.Embedded.Take(17)]))
        {
            (await old.OpenAsync(Token)).ShouldBe(StoreOpenOutcome.Ready);
        }

        _fixture.InsertOldThread("t1");
        _fixture.Execute("""
            INSERT INTO connection_definition VALUES ('notes', 'find', 'run', 'one', 'd1', 's1', 7);
            INSERT INTO thread_connection_allowance VALUES ('t1', 'notes', 'send', 'two', 8, 5);
            INSERT INTO thread_connection_call VALUES ('t1', 9, 'notes', 'find');
            """);

        SqliteThreadStore store = await _fixture.OpenAsync();

        (await store.ReadConnectionDefinitionsAsync(Token)).ShouldBe([new(Find, "run", "one", "d1", "s1")]);
        (await store.ReadConnectionAllowancesAsync("t1", Token)).ShouldBe([(Send, "two")]);
        (await store.ReadConnectionCallsAsync("t1", Token)).ShouldBe([(9, Find)]);
        _fixture.Count("connection_definition", "kept_at = 7").ShouldBe(1);
        _fixture.Count("thread_connection_allowance", "given_at = 8 AND decision_seq = 5").ShouldBe(1);

        await WriteAsync(store, new DeleteThread("t1"));
        _fixture.Count("thread_connection_allowance").ShouldBe(0);
        _fixture.Count("thread_connection_call").ShouldBe(0);
    }

    private static async Task WriteAsync(SqliteThreadStore store, params WriteOp[] ops) => await store.WriteAsync(new WriteCommand([.. ops], Flush: true), Token);
}
