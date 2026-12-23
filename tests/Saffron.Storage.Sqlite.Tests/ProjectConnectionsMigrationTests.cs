using Saffron.Contracts.Connections;
using Saffron.Core.Connections;
using Saffron.Core.Definitions;
using Saffron.Core.Storage;
using Saffron.Storage.Sqlite.Migrations;
using Shouldly;
using Xunit;

namespace Saffron.Storage.Sqlite.Tests;

/// <summary>Feature 0040, AC-20 to AC-25: what the user accepted of a project's connections file, and set for its connections, is the project's, and goes with it.</summary>
public sealed class ProjectConnectionsMigrationTests : IAsyncDisposable
{
    private static readonly DateTimeOffset At = new(2026, 12, 24, 9, 0, 0, TimeSpan.Zero);
    private static readonly ConnectionRef Notes = new("p1", "notes");
    private static readonly ConnectionRef Mail = new("p1", "mail");
    private static readonly ConnectionRef OthersNotes = new("p2", "notes");
    private static readonly ConnectionAgent Reviewer = new(DefinitionRootKind.Home, "reviewer");
    private static readonly ConnectionAgent Theirs = ConnectionAgent.OfProject("p1", "reviewer");

    private readonly StoreFixture _fixture = new();

    public ValueTask DisposeAsync() => _fixture.DisposeAsync();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public void The_script_is_the_nineteenth_and_its_hash_is_in_the_shipped_list()
    {
        MigrationScripts.Embedded[18].Name.ShouldBe("0019_project_connections");
        MigrationScripts.ShippedSha256[19].ShouldBe(MigrationScripts.Embedded[18].Sha256);
    }

    [Fact]
    public async Task What_the_user_accepted_and_set_is_read_back_after_a_restart()
    {
        await using (SqliteThreadStore first = await SetAsync())
        {
        }

        SqliteThreadStore again = _fixture.Create();
        (await again.OpenAsync(Token)).ShouldBe(StoreOpenOutcome.Ready);

        KeptProjectConnections kept = await again.ReadProjectConnectionsAsync(Token);
        kept.Files.Select(file => (file.ProjectId, file.Digest, Text: string.Join(',', file.Content.ToArray()))).ShouldBe([("p1", "one", "1,0,255"), ("p2", "other", "2")]);
        kept.Switches.ShouldBe([Set(Mail, "send", "m", ConnectionSwitch.Off), Set(Notes, "find", "n", ConnectionSwitch.Allow), Set(OthersNotes, "find", "n", ConnectionSwitch.Allow)]);
        kept.Folders.ShouldBe([new(Notes, "n", "/p/docs")]);
        kept.Agents.ShouldBe(
            [new(Notes, "n", ConnectionAgent.Assistant), new(Notes, "n", Reviewer), new(Notes, "n", Theirs), new(ConnectionRef.User("notes"), "u", Theirs)], ignoreOrder: true);
    }

    /// <summary>AC-21: in the write that accepts the new content, and only for the connection that is run in another way.</summary>
    [Fact]
    public async Task Accepting_another_content_keeps_only_what_was_set_for_a_connection_that_is_run_as_before()
    {
        await using SqliteThreadStore store = await SetAsync();

        await WriteAsync(store, new AcceptProjectConnections(new("p1", "two", new byte[] { 3 }), [("notes", "changed"), ("mail", "m")], At));

        KeptProjectConnections kept = await store.ReadProjectConnectionsAsync(Token);
        kept.Files.Select(file => file.Digest).ShouldBe(["two", "other"]);
        kept.Switches.ShouldBe([Set(Mail, "send", "m", ConnectionSwitch.Off), Set(OthersNotes, "find", "n", ConnectionSwitch.Allow)]);
        kept.Folders.ShouldBeEmpty();
        kept.Agents.ShouldBe([new(ConnectionRef.User("notes"), "u", Theirs)]);
    }

    /// <summary>One id that ends as another does, and one way of running that begins as another does, are not the same.</summary>
    [Fact]
    public async Task A_connection_stands_only_by_its_whole_name_and_way_of_running()
    {
        await using SqliteThreadStore store = await SetAsync();

        await WriteAsync(store, new AcceptProjectConnections(new("p1", "two", new byte[] { 3 }), [("my-notes", "n"), ("notes", "nn"), ("mail", "mm")], At));

        (await store.ReadProjectConnectionsAsync(Token)).Switches.Select(each => each.Key.Connection.ProjectId).ShouldBe(["p2"]);
    }

    [Fact]
    public async Task Stopping_the_use_of_a_file_forgets_all_the_user_set_for_its_connections_and_nothing_else()
    {
        await using SqliteThreadStore store = await SetAsync();

        await WriteAsync(store, new ForgetProjectConnections("p1"));

        KeptProjectConnections kept = await store.ReadProjectConnectionsAsync(Token);
        kept.Files.Select(file => file.ProjectId).ShouldBe(["p2"]);
        kept.Switches.Select(each => each.Key.Connection).ShouldBe([OthersNotes]);
        kept.Folders.ShouldBeEmpty();
        kept.Agents.ShouldBe([new(ConnectionRef.User("notes"), "u", Theirs)]);
    }

    /// <summary>A press that comes after Stop, or for a project that is gone, sets nothing for a later acceptance to find.</summary>
    [Fact]
    public async Task Nothing_is_set_where_nothing_is_accepted()
    {
        await using SqliteThreadStore store = await SetAsync();
        await WriteAsync(store, new ForgetProjectConnections("p1"), new DeleteProject("p2"));

        await WriteAsync(
            store, new SetConnectionSwitch(Set(Notes, "find", "n", ConnectionSwitch.Allow)), new SetConnectionFolder(new(Notes, "n", "/p"), Allowed: true), new SetConnectionAgent(new(Notes, "n", Reviewer), Given: true),
            new AcceptProjectConnections(new("p2", "other", new byte[] { 2 }), [], At), new SetConnectionAgent(new(ConnectionRef.User("mail"), "u", ConnectionAgent.OfProject("p2", "reviewer")), Given: true));

        KeptProjectConnections kept = await store.ReadProjectConnectionsAsync(Token);
        (kept.Files.Count, kept.Switches.Count, kept.Folders.Count, kept.Agents.Count).ShouldBe((0, 0, 0, 1));
    }

    [Fact]
    public async Task What_is_set_is_changed_and_taken_back_one_at_a_time()
    {
        await using SqliteThreadStore store = await SetAsync();

        await WriteAsync(
            store, new SetConnectionSwitch(Set(Notes, "find", "n", ConnectionSwitch.Ask)), new SetConnectionSwitch(Set(Mail, "send", "m", ConnectionSwitch.Allow)), new SetConnectionFolder(new(Notes, "n", "/p/docs"), Allowed: false),
            new SetConnectionAgent(new(Notes, "n", Theirs), Given: false), new SetConnectionAgent(new(Notes, "n", ConnectionAgent.Assistant), Given: false));

        KeptProjectConnections kept = await store.ReadProjectConnectionsAsync(Token);
        kept.Switches.ShouldBe([Set(Mail, "send", "m", ConnectionSwitch.Allow), Set(OthersNotes, "find", "n", ConnectionSwitch.Allow)]);
        kept.Folders.ShouldBeEmpty();
        kept.Agents.ShouldBe([new(Notes, "n", Reviewer), new(ConnectionRef.User("notes"), "u", Theirs)], ignoreOrder: true);

        // Changed on the page: what was given for another way of running stays behind.
        await WriteAsync(store, new CarryConnectionAgents(ConnectionRef.User("notes"), "u", "v"), new CarryConnectionAgents(ConnectionRef.User("notes"), "another", "x"));
        (await store.ReadProjectConnectionsAsync(Token)).Agents.ShouldBe([new(Notes, "n", Reviewer), new(ConnectionRef.User("notes"), "v", Theirs)], ignoreOrder: true);

        await WriteAsync(store, new ForgetConnectionAgents(ConnectionRef.User("notes")));
        (await store.ReadProjectConnectionsAsync(Token)).Agents.ShouldBe([new(Notes, "n", Reviewer)]);
    }

    /// <summary>AC-23: with the project's row, in one write: also what its agents were given of the user's own, and what is known of its tools.</summary>
    [Fact]
    public async Task All_of_it_goes_with_the_project()
    {
        await using SqliteThreadStore store = await SetAsync();
        ConnectionToolKey users = new(ConnectionRef.User("notes"), "find");
        await WriteAsync(
            store, new KeepConnectionDefinition(new(new(Notes, "find"), "n", "d", "d", "s"), At), new KeepConnectionDefinition(new(new(OthersNotes, "find"), "n", "d", "d", "s"), At), new KeepConnectionDefinition(new(users, "n", "d", "d", "s"), At),
            new InsertThread(_fixture.Thread("t1")), new GiveConnectionAllowance("t1", new(Notes, "find"), "d", At, 4), new GiveConnectionAllowance("t1", users, "d", At, 5));

        await WriteAsync(store, new DeleteProject("p1"));

        KeptProjectConnections kept = await store.ReadProjectConnectionsAsync(Token);
        (kept.Files.Single().ProjectId, kept.Switches.Single().Key.Connection, kept.Folders.Count, kept.Agents.Count).ShouldBe(("p2", OthersNotes, 0, 0));
        (await store.ReadConnectionDefinitionsAsync(Token)).Select(each => each.Key.Connection).ShouldBe([OthersNotes, ConnectionRef.User("notes")], ignoreOrder: true);
        (await store.ReadConnectionAllowancesAsync("t1", Token)).Select(each => each.Key).ShouldBe([users]);
    }

    /// <summary>Two projects, each with an accepted file, and the user's own connection given to an agent of the first.</summary>
    private async Task<SqliteThreadStore> SetAsync()
    {
        SqliteThreadStore store = await _fixture.OpenAsync();
        await WriteAsync(
            store, new InsertProject(new ProjectRecord("p1", "/p", "p", 1, 1, 0, At)), new InsertProject(new ProjectRecord("p2", "/q", "q", 1, 2, 1, At)),
            new AcceptProjectConnections(new("p1", "one", new byte[] { 1, 0, 255 }), [], At), new AcceptProjectConnections(new("p2", "other", new byte[] { 2 }), [], At),
            new SetConnectionSwitch(Set(Notes, "find", "n", ConnectionSwitch.Allow)), new SetConnectionSwitch(Set(Mail, "send", "m", ConnectionSwitch.Off)), new SetConnectionSwitch(Set(OthersNotes, "find", "n", ConnectionSwitch.Allow)),
            new SetConnectionFolder(new(Notes, "n", "/p/docs"), Allowed: true),
            new SetConnectionAgent(new(Notes, "n", ConnectionAgent.Assistant), Given: true), new SetConnectionAgent(new(Notes, "n", Reviewer), Given: true), new SetConnectionAgent(new(Notes, "n", Theirs), Given: true),
            new SetConnectionAgent(new(ConnectionRef.User("notes"), "u", Theirs), Given: true));
        return store;
    }

    private static KeptConnectionSwitch Set(ConnectionRef connection, string tool, string runsAs, ConnectionSwitch choice) => new(new ConnectionToolKey(connection, tool), runsAs, choice);

    private static async Task WriteAsync(SqliteThreadStore store, params WriteOp[] ops) => await store.WriteAsync(new WriteCommand([.. ops], Flush: true), Token);
}
