using Microsoft.Data.Sqlite;
using Saffron.Core.Projects;
using Saffron.Core.Storage;
using Saffron.Storage.Sqlite.Migrations;
using Shouldly;
using Xunit;

namespace Saffron.Storage.Sqlite.Tests;

/// <summary>
/// Feature 0034, Storage: a project's commands and their state in Saffron's own store, and a thread's copy of its project's
/// effective commands with their sources and acceptance. Everything of a project goes with it, and a thread's copy with the thread.
/// </summary>
public sealed class ProjectCommandsMigrationTests : IAsyncDisposable
{
    private static readonly DateTimeOffset At = new(2026, 12, 21, 9, 0, 0, TimeSpan.Zero);

    private readonly StoreFixture _fixture = new();

    public ValueTask DisposeAsync() => _fixture.DisposeAsync();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public void The_script_is_the_thirteenth_and_its_hash_is_in_the_shipped_list()
    {
        MigrationScripts.Embedded[12].Name.ShouldBe("0013_project_commands");
        MigrationScripts.ShippedSha256[13].ShouldBe(MigrationScripts.Embedded[12].Sha256);
    }

    [Fact]
    public async Task A_database_from_before_keeps_its_projects_and_gains_the_tables()
    {
        await using (SqliteThreadStore old = _fixture.Create([.. MigrationScripts.Embedded.Take(12)]))
        {
            (await old.OpenAsync(Token)).ShouldBe(StoreOpenOutcome.Ready);
            await old.WriteAsync(new WriteCommand([new InsertProject(Project("p1"))], Flush: true), Token);
        }

        (await _fixture.Create().OpenAsync(Token)).ShouldBe(StoreOpenOutcome.Ready);

        _fixture.Count("sqlite_master", "type = 'table' AND name IN ('project_command', 'project_commands_state', 'thread_project_commands', 'thread_project_command')").ShouldBe(4);
        _fixture.Count("project").ShouldBe(1);
    }

    [Fact]
    public async Task A_project_with_nothing_stored_reads_as_none()
    {
        SqliteThreadStore store = await OpenWithProjectAsync();

        StoredProjectCommands read = await store.ReadProjectCommandsAsync("p1", Token);

        read.Commands.ShouldBeEmpty();
        read.State.ShouldBe(ProjectCommandsState.None);
    }

    [Fact]
    public async Task Detected_commands_are_read_back_in_order_with_their_fingerprint()
    {
        SqliteThreadStore store = await OpenWithProjectAsync();

        await WriteAsync(store, new ReplaceDetectedProjectCommands("p1", [Line("build", "dotnet build"), Line("test", "dotnet test")], "fp-1", At));
        StoredProjectCommands read = await store.ReadProjectCommandsAsync("p1", Token);

        read.Commands.ShouldBe([Detected("build", "dotnet build"), Detected("test", "dotnet test")]);
        (read.State.Fingerprint, read.State.DetectedAt).ShouldBe(("fp-1", (DateTimeOffset?)At));
    }

    [Fact]
    public async Task Detecting_again_replaces_only_the_detected_commands()
    {
        SqliteThreadStore store = await OpenWithProjectAsync();
        await WriteAsync(store, new ReplaceDetectedProjectCommands("p1", [Line("build", "make"), Line("lint", "make lint")], "fp-1", At));
        await WriteAsync(store, new SetAgentProjectCommands("p1", [Line("test", "npm test")]));
        await WriteAsync(store, new SetUserProjectCommand("p1", "check", "make all"));

        await WriteAsync(store, new ReplaceDetectedProjectCommands("p1", [Line("build", "cargo build")], "fp-2", At));
        StoredProjectCommands read = await store.ReadProjectCommandsAsync("p1", Token);

        read.Commands.OrderBy(command => command.Name).ShouldBe(
            [new StoredProjectCommand("build", "cargo build", ProjectCommandSource.Detected), new StoredProjectCommand("check", "make all", ProjectCommandSource.User),
             new StoredProjectCommand("test", "npm test", ProjectCommandSource.Agent)]);
        read.State.Fingerprint.ShouldBe("fp-2");
    }

    [Fact]
    public async Task A_detected_command_is_kept_beside_an_agents_and_the_users_of_its_name()
    {
        SqliteThreadStore store = await OpenWithProjectAsync();
        await WriteAsync(store, new SetAgentProjectCommands("p1", [Line("test", "npm test")]));
        await WriteAsync(store, new SetUserProjectCommand("p1", "build", "make"));

        await WriteAsync(store, new ReplaceDetectedProjectCommands("p1", [Line("build", "dotnet build"), Line("test", "dotnet test")], "fp-1", At));

        (await store.ReadProjectCommandsAsync("p1", Token)).Commands.OrderBy(command => command.Name).ThenBy(command => command.Source).ShouldBe(
            [Detected("build", "dotnet build"), new StoredProjectCommand("build", "make", ProjectCommandSource.User),
             Detected("test", "dotnet test"), new StoredProjectCommand("test", "npm test", ProjectCommandSource.Agent)]);
    }

    [Fact]
    public async Task An_agents_set_replaces_only_the_agents_set_before()
    {
        SqliteThreadStore store = await OpenWithProjectAsync();
        await WriteAsync(store, new ReplaceDetectedProjectCommands("p1", [Line("build", "dotnet build")], "fp-1", At));
        await WriteAsync(store, new SetAgentProjectCommands("p1", [Line("lint", "old lint")]));

        await WriteAsync(store, new SetAgentProjectCommands("p1", [Line("build", "make"), Line("test", "make test")]));
        StoredProjectCommands read = await store.ReadProjectCommandsAsync("p1", Token);

        read.Commands.OrderBy(command => command.Name).ThenBy(command => command.Source).ShouldBe(
            [Detected("build", "dotnet build"), new StoredProjectCommand("build", "make", ProjectCommandSource.Agent),
             new StoredProjectCommand("test", "make test", ProjectCommandSource.Agent)]);
        read.State.Fingerprint.ShouldBe("fp-1");
    }

    [Fact]
    public async Task An_agents_set_is_kept_beside_the_users_override_of_its_name()
    {
        SqliteThreadStore store = await OpenWithProjectAsync();
        await WriteAsync(store, new SetUserProjectCommand("p1", "test", "mine"));

        await WriteAsync(store, new SetAgentProjectCommands("p1", [Line("test", "npm test")]));

        (await store.ReadProjectCommandsAsync("p1", Token)).Commands.OrderBy(command => command.Source).ShouldBe(
            [new StoredProjectCommand("test", "npm test", ProjectCommandSource.Agent), new StoredProjectCommand("test", "mine", ProjectCommandSource.User)]);
    }

    [Fact]
    public async Task The_users_command_replaces_only_the_users_own_of_its_name()
    {
        SqliteThreadStore store = await OpenWithProjectAsync();
        await WriteAsync(store, new ReplaceDetectedProjectCommands("p1", [Line("test", "dotnet test")], "fp-1", At));
        await WriteAsync(store, new SetUserProjectCommand("p1", "test", "first"));

        await WriteAsync(store, new SetUserProjectCommand("p1", "test", "dotnet test --no-build"));

        (await store.ReadProjectCommandsAsync("p1", Token)).Commands.OrderBy(command => command.Source).ShouldBe(
            [Detected("test", "dotnet test"), new StoredProjectCommand("test", "dotnet test --no-build", ProjectCommandSource.User)]);
    }

    [Fact]
    public async Task Clearing_the_users_command_removes_only_it_and_keeps_the_fingerprint()
    {
        SqliteThreadStore store = await OpenWithProjectAsync();
        await WriteAsync(store, new ReplaceDetectedProjectCommands("p1", [Line("test", "make test")], "fp-1", At));
        await WriteAsync(store, new SetUserProjectCommand("p1", "test", "mine"));

        await WriteAsync(store, new ClearUserProjectCommand("p1", "test"));
        StoredProjectCommands read = await store.ReadProjectCommandsAsync("p1", Token);

        read.Commands.ShouldBe([Detected("test", "make test")]);
        read.State.Fingerprint.ShouldBe("fp-1");
    }

    [Fact]
    public async Task A_users_override_of_an_agents_name_keeps_the_agent_sets_acceptance_and_clearing_it_brings_the_agents_line_back()
    {
        SqliteThreadStore store = await OpenWithProjectAsync();
        ProjectCommandLine[] agents = [Line("build", "make"), Line("test", "make test")];
        await WriteAsync(store, new SetAgentProjectCommands("p1", agents), new AcceptAgentProjectCommands("p1", ProjectCommandSets.AgentSetSha256(agents)));

        await WriteAsync(store, new SetUserProjectCommand("p1", "test", "mine"));
        ProjectCommandSet overridden = ProjectCommandSets.Effective(await store.ReadProjectCommandsAsync("p1", Token), repositoryFile: null);
        await WriteAsync(store, new ClearUserProjectCommand("p1", "test"));
        ProjectCommandSet cleared = ProjectCommandSets.Effective(await store.ReadProjectCommandsAsync("p1", Token), repositoryFile: null);

        overridden.Find("build").ShouldBe(new ProjectCommand("build", "make", ProjectCommandSource.Agent, Accepted: true));
        overridden.Find("test").ShouldBe(new ProjectCommand("test", "mine", ProjectCommandSource.User, Accepted: true));
        cleared.Find("test").ShouldBe(new ProjectCommand("test", "make test", ProjectCommandSource.Agent, Accepted: true));
    }

    [Fact]
    public async Task Clearing_a_name_the_user_does_not_hold_leaves_the_detected_command()
    {
        SqliteThreadStore store = await OpenWithProjectAsync();
        await WriteAsync(store, new ReplaceDetectedProjectCommands("p1", [Line("build", "make")], "fp-1", At));

        await WriteAsync(store, new ClearUserProjectCommand("p1", "build"));

        (await store.ReadProjectCommandsAsync("p1", Token)).Commands.ShouldBe([Detected("build", "make")]);
    }

    [Fact]
    public async Task Accepting_the_file_and_the_agents_set_keeps_both_hashes_with_the_fingerprint()
    {
        SqliteThreadStore store = await OpenWithProjectAsync();
        await WriteAsync(store, new ReplaceDetectedProjectCommands("p1", [], "fp-1", At));

        await WriteAsync(store, new AcceptProjectCommandsFile("p1", "file-hash"));
        await WriteAsync(store, new AcceptAgentProjectCommands("p1", "agent-hash"));
        ProjectCommandsState state = (await store.ReadProjectCommandsAsync("p1", Token)).State;

        state.ShouldBe(new ProjectCommandsState("fp-1", At, "file-hash", "agent-hash"));
    }

    [Fact]
    public async Task Accepting_before_anything_was_detected_keeps_the_hash_and_no_fingerprint()
    {
        SqliteThreadStore store = await OpenWithProjectAsync();

        await WriteAsync(store, new AcceptProjectCommandsFile("p1", "file-hash"));

        (await store.ReadProjectCommandsAsync("p1", Token)).State.ShouldBe(new ProjectCommandsState(null, null, "file-hash", null));
    }

    [Fact]
    public async Task Nothing_is_stored_for_a_project_that_is_not_there_and_the_rest_of_the_batch_is_written()
    {
        SqliteThreadStore store = await OpenWithProjectAsync();

        await store.WriteAsync(
            new WriteCommand(
                [new ReplaceDetectedProjectCommands("gone", [Line("build", "make")], "fp", At), new SetAgentProjectCommands("gone", [Line("test", "t")]),
                 new SetUserProjectCommand("gone", "lint", "l"), new AcceptProjectCommandsFile("gone", "h"), new AcceptAgentProjectCommands("gone", "h"),
                 new ReplaceDetectedProjectCommands("p1", [Line("build", "make")], "fp", At)],
                Flush: true),
            Token);

        _fixture.Count("project_command", "project_id = 'gone'").ShouldBe(0);
        _fixture.Count("project_commands_state", "project_id = 'gone'").ShouldBe(0);
        _fixture.Count("project_command", "project_id = 'p1'").ShouldBe(1);
    }

    [Fact]
    public async Task Deleting_the_project_deletes_its_commands_and_their_state_and_keeps_another_projects()
    {
        SqliteThreadStore store = await OpenWithProjectAsync();
        await WriteAsync(store, new InsertProject(Project("p2")));
        foreach (string project in new[] { "p1", "p2" })
        {
            await WriteAsync(store, new ReplaceDetectedProjectCommands(project, [Line("build", "make")], "fp", At));
            await WriteAsync(store, new SetUserProjectCommand(project, "test", "mine"));
            await WriteAsync(store, new AcceptProjectCommandsFile(project, "h"));
        }

        await WriteAsync(store, new DeleteProject("p1"));

        _fixture.Count("project_command", "project_id = 'p1'").ShouldBe(0);
        _fixture.Count("project_commands_state", "project_id = 'p1'").ShouldBe(0);
        _fixture.Count("project_command", "project_id = 'p2'").ShouldBe(2);
        _fixture.Count("project_commands_state", "project_id = 'p2'").ShouldBe(1);
    }

    [Fact]
    public async Task A_stored_command_has_one_of_the_three_sources()
    {
        await OpenWithProjectAsync();

        Should.Throw<SqliteException>(() => _fixture.Execute("INSERT INTO project_command (project_id, name, command, source, position) VALUES ('p1', 'test', 'x', 'repository', 0)"));
    }

    [Fact]
    public async Task A_threads_copy_is_read_back_in_order_with_each_source_and_acceptance()
    {
        SqliteThreadStore store = await OpenWithProjectAsync();
        ProjectCommand[] copy =
        [
            new("test", "npm test", ProjectCommandSource.Repository, Accepted: false), new("build", "npm run build", ProjectCommandSource.Detected, Accepted: true),
            new("lint", "npm run lint", ProjectCommandSource.Agent, Accepted: true), new("check", "make", ProjectCommandSource.User, Accepted: true),
        ];

        await WriteAsync(store, new InsertThread(_fixture.Thread("t1")), new InsertThreadProjectCommands("t1", copy));

        (await store.ReadThreadProjectCommandsAsync("t1", Token)).ShouldBe(copy);
    }

    [Fact]
    public async Task Replacing_a_threads_copy_replaces_every_row_with_the_new_ones()
    {
        // Feature 0034, AC-7: the card's Accept marks the copy accepted; AC-8: a step of Saffron's own names commands mid-thread.
        SqliteThreadStore store = await OpenWithProjectAsync();
        await WriteAsync(
            store, new InsertThread(_fixture.Thread("t1")),
            new InsertThreadProjectCommands("t1", [new("test", "npm test", ProjectCommandSource.Repository, false), new("build", "b", ProjectCommandSource.Detected, true)]));
        ProjectCommand[] replaced = [new("test", "npm test", ProjectCommandSource.Repository, true), new("lint", "l", ProjectCommandSource.Agent, true)];

        await WriteAsync(store, new ReplaceThreadProjectCommands("t1", replaced));

        (await store.ReadThreadProjectCommandsAsync("t1", Token)).ShouldBe(replaced);
    }

    [Fact]
    public async Task Replacing_the_copy_of_a_thread_that_had_none_gives_it_one()
    {
        SqliteThreadStore store = await OpenWithProjectAsync();
        await WriteAsync(store, new InsertThread(_fixture.Thread("t1")));

        await WriteAsync(store, new ReplaceThreadProjectCommands("t1", [new("check", "c", ProjectCommandSource.Agent, false)]));

        (await store.ReadThreadProjectCommandsAsync("t1", Token)).ShouldBe([new ProjectCommand("check", "c", ProjectCommandSource.Agent, false)]);
    }

    [Fact]
    public async Task Replacing_one_threads_copy_keeps_anothers()
    {
        SqliteThreadStore store = await OpenWithProjectAsync();
        ProjectCommand[] other = [new("test", "t", ProjectCommandSource.Detected, true)];
        await WriteAsync(
            store, new InsertThread(_fixture.Thread("t1")), new InsertThread(_fixture.Thread("t2")), new InsertThreadProjectCommands("t1", []), new InsertThreadProjectCommands("t2", other));

        await WriteAsync(store, new ReplaceThreadProjectCommands("t1", [new("check", "c", ProjectCommandSource.Agent, true)]));

        (await store.ReadThreadProjectCommandsAsync("t2", Token)).ShouldBe(other);
    }

    [Fact]
    public async Task A_thread_with_no_copy_of_its_commands_reads_as_none()
    {
        SqliteThreadStore store = await OpenWithProjectAsync();
        await WriteAsync(store, new InsertThread(_fixture.Thread("t1")));

        (await store.ReadThreadProjectCommandsAsync("t1", Token)).ShouldBeNull();
    }

    [Fact]
    public async Task A_thread_that_took_no_commands_reads_as_an_empty_copy()
    {
        SqliteThreadStore store = await OpenWithProjectAsync();

        await WriteAsync(store, new InsertThread(_fixture.Thread("t1")), new InsertThreadProjectCommands("t1", []));

        (await store.ReadThreadProjectCommandsAsync("t1", Token)).ShouldBe([]);
    }

    [Theory]
    [InlineData("check", "make\nrm -rf ~")]
    [InlineData("", "make")]
    public async Task A_copied_row_that_breaks_the_line_rules_is_left_out(string name, string line)
    {
        SqliteThreadStore store = await OpenWithProjectAsync();
        await WriteAsync(store, new InsertThread(_fixture.Thread("t1")), new InsertThreadProjectCommands("t1", [new("test", "make test", ProjectCommandSource.Detected, true)]));
        using (SqliteConnection connection = new("Data Source=" + _fixture.DatabaseFile + ";Pooling=False"))
        {
            connection.Open();
            using SqliteCommand insert = connection.CreateCommand();
            insert.CommandText = "INSERT INTO thread_project_command (thread_id, name, command, source, accepted, position) VALUES ('t1', $name, $line, 'detected', 1, 1)";
            insert.Parameters.AddWithValue("$name", name);
            insert.Parameters.AddWithValue("$line", line);
            insert.ExecuteNonQuery();
        }

        (await store.ReadThreadProjectCommandsAsync("t1", Token))!.Select(command => command.Name).ShouldBe(["test"]);
    }

    [Fact]
    public async Task Deleting_the_thread_deletes_its_copy_of_the_commands()
    {
        SqliteThreadStore store = await OpenWithProjectAsync();
        await WriteAsync(store, new InsertThread(_fixture.Thread("t1")), new InsertThreadProjectCommands("t1", [new("test", "t", ProjectCommandSource.Detected, true)]));

        await WriteAsync(store, new DeleteThread("t1"));

        _fixture.Count("thread_project_command").ShouldBe(0);
        _fixture.Count("thread_project_commands").ShouldBe(0);
    }

    private async Task<SqliteThreadStore> OpenWithProjectAsync()
    {
        SqliteThreadStore store = await _fixture.OpenAsync();
        await WriteAsync(store, new InsertProject(Project("p1")));
        return store;
    }

    private static async Task WriteAsync(SqliteThreadStore store, params WriteOp[] ops) => await store.WriteAsync(new WriteCommand(ops, Flush: true), Token);

    private static ProjectRecord Project(string id) => new(id, "/home/someone/" + id, id, 1, (ulong)id.GetHashCode(StringComparison.Ordinal) & 0xffff, 0, At);

    private static ProjectCommandLine Line(string name, string line) => new(name, line);

    private static StoredProjectCommand Detected(string name, string line) => new(name, line, ProjectCommandSource.Detected);
}
