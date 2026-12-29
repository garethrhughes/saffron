using Saffron.Core.Permissions;
using Saffron.Core.Projects;
using Saffron.Core.Storage;
using Saffron.Storage.Sqlite.Migrations;
using Shouldly;
using Xunit;

namespace Saffron.Storage.Sqlite.Tests;

/// <summary>Feature 0051, AC-9, AC-10, AC-13 and AC-33 test 10: a project's commands and parts by folder, and what was stored before folders were.</summary>
public sealed class ProjectPartsMigrationTests : IAsyncDisposable
{
    private static readonly DateTimeOffset At = new(2026, 12, 30, 9, 0, 0, TimeSpan.Zero);

    private readonly StoreFixture _fixture = new();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public ValueTask DisposeAsync() => _fixture.DisposeAsync();

    [Fact]
    public void The_script_is_the_twenty_first_and_its_hash_is_in_the_shipped_list()
    {
        MigrationScripts.Embedded[20].Name.ShouldBe("0021_project_parts");
        MigrationScripts.ShippedSha256[21].ShouldBe(MigrationScripts.Embedded[20].Sha256);
    }

    [Fact]
    public async Task Every_row_copy_and_rule_from_before_is_the_top_folders()
    {
        await using (SqliteThreadStore old = _fixture.Create([.. MigrationScripts.Embedded.Take(20)]))
        {
            (await old.OpenAsync(Token)).ShouldBe(StoreOpenOutcome.Ready);
            await WriteAsync(old, new InsertProject(Project("p1")));
        }

        _fixture.InsertOldThread("t1");
        foreach (string row in (string[])["('p1','build','make','detected',0)", "('p1','build','mine','user',2)", "('p1','lint','x lint','agent',1)"])
        {
            _fixture.Execute("INSERT INTO project_command (project_id, name, command, source, position) VALUES " + row);
        }

        _fixture.Execute("INSERT INTO project_commands_state (project_id, fingerprint, detected_at, accepted_file_sha256, accepted_agent_sha256, finder_fingerprint) VALUES ('p1','fp',1,'file','agent','fp')");
        _fixture.Execute("INSERT INTO thread_project_commands (thread_id) VALUES ('t1')");
        _fixture.Execute("INSERT INTO thread_project_command (thread_id, name, command, source, accepted, position) VALUES ('t1','test','npm test','repository',0,1), ('t1','build','make','detected',1,0)");
        _fixture.Execute("INSERT INTO permission_rule (id, thread_id, tool, match_kind, exact_text, created_at, decision_seq) VALUES ('r1','t1','project.commands.test','exact','npm test',1,4)");

        SqliteThreadStore store = _fixture.Create();
        (await store.OpenAsync(Token)).ShouldBe(StoreOpenOutcome.Ready);

        StoredProjectCommands commands = await store.ReadProjectCommandsAsync("p1", Token);
        commands.Commands.ShouldBe(
            [new("build", "make", ProjectCommandSource.Detected), new("lint", "x lint", ProjectCommandSource.Agent), new("build", "mine", ProjectCommandSource.User)]);
        commands.State.ShouldBe(new ProjectCommandsState("fp", DateTimeOffset.FromUnixTimeMilliseconds(1), "file", "agent") { FinderFingerprint = "fp" });
        commands.Parts.ShouldBeEmpty();
        (await store.ReadThreadProjectCommandsAsync("t1", Token)).ShouldBe([new("build", "make", ProjectCommandSource.Detected, true), new("test", "npm test", ProjectCommandSource.Repository, false)]);
        (await store.ReadThreadProjectPartsAsync("t1", Token)).ShouldBe(ThreadProjectParts.None with { Parts = [] }, new PartsComparer());
        (await store.ReadRulesAsync("t1", Token)).ShouldHaveSingleItem().Rule.ShouldBe(CommandRule.Exact("r1", "project.commands.test", "npm test"));
    }

    [Fact]
    public async Task The_same_name_in_two_folders_is_two_commands_and_each_is_the_users_alone()
    {
        SqliteThreadStore store = await OpenAsync();
        await WriteAsync(store, Detected(In("", "test", "npm test"), In("web", "test", "npm test")));
        await WriteAsync(store, new SetUserProjectCommand("p1", "test", "mine") { Folder = "web" });

        (await store.ReadProjectCommandsAsync("p1", Token)).Commands.ShouldBe(
        [
            new("test", "npm test", ProjectCommandSource.Detected), new("test", "npm test", ProjectCommandSource.Detected) { Folder = "web" },
            new("test", "mine", ProjectCommandSource.User) { Folder = "web" },
        ], ignoreOrder: true);

        await WriteAsync(store, new ClearUserProjectCommand("p1", "test"));
        (await store.ReadProjectCommandsAsync("p1", Token)).Commands.Count.ShouldBe(3);
        await WriteAsync(store, new ClearUserProjectCommand("p1", "test") { Folder = "web" });
        (await store.ReadProjectCommandsAsync("p1", Token)).Commands.Count.ShouldBe(2);
    }

    [Fact]
    public async Task Parts_are_read_back_in_their_order_with_how_they_were_looked_for()
    {
        SqliteThreadStore store = await OpenAsync();
        ProjectPartsLook look = new(PartsLookState.Whole, Over: 1, TooDeep: 2, Skipped: 3, NotText: 4) { Members = [new PartMember("packages/a", "")], MoreMembers = 5 };
        ProjectPart[] parts = [new("", "dotnet"), new("web", "node+make"), new("zzz", "go") { PastCap = true }];

        await WriteAsync(store, Detected() with { Parts = parts, Look = look });

        StoredProjectCommands read = await store.ReadProjectCommandsAsync("p1", Token);
        read.Parts.ShouldBe(parts);
        read.State.Look!.Write().ShouldBe(look.Write());
    }

    [Fact]
    public async Task A_part_the_user_left_out_stays_so_when_it_is_found_again_and_when_it_comes_back()
    {
        SqliteThreadStore store = await OpenAsync();
        ProjectPart web = new("web", "node");
        await WriteAsync(store, Detected() with { Parts = [new("", "go"), web] });
        await WriteAsync(store, new SetProjectPartLeftOut("p1", "web", true));

        await WriteAsync(store, Detected() with { Parts = [new("", "go"), web] });
        (await PartsAsync(store)).ShouldBe([new("", "go"), web with { LeftOut = true }]);

        await WriteAsync(store, Detected() with { Parts = [new("", "go")] });
        (await PartsAsync(store)).ShouldBe([new("", "go")]);

        await WriteAsync(store, Detected() with { Parts = [new("", "go"), web] });
        (await PartsAsync(store)).ShouldBe([new("", "go"), web with { LeftOut = true }]);

        await WriteAsync(store, new SetProjectPartLeftOut("p1", "web", false));
        (await PartsAsync(store)).ShouldBe([new("", "go"), web]);
    }

    /// <summary>Infosec L-5.</summary>
    [Fact]
    public async Task A_choice_for_a_part_that_is_gone_can_be_taken_back_and_not_made()
    {
        SqliteThreadStore store = await OpenAsync();
        ProjectPart web = new("web", "node");
        ProjectPart api = new("api", "node");
        await WriteAsync(store, Detected() with { Parts = [web, api] });
        await WriteAsync(store, new SetProjectPartLeftOut("p1", "web", true));
        await WriteAsync(store, Detected() with { Parts = [] });

        await WriteAsync(store, new SetProjectPartLeftOut("p1", "web", false));
        await WriteAsync(store, new SetProjectPartLeftOut("p1", "api", true));

        (await PartsAsync(store)).ShouldBeEmpty();
        await WriteAsync(store, Detected() with { Parts = [web, api] });
        (await PartsAsync(store)).ShouldBe([web, api]);
    }

    [Fact]
    public async Task A_look_alone_changes_no_command_and_no_part()
    {
        SqliteThreadStore store = await OpenAsync();
        await WriteAsync(store, Detected(In("", "test", "go test ./...")) with { Parts = [new("", "go")] });

        await WriteAsync(store, new SetProjectPartsLook("p1", new ProjectPartsLook(PartsLookState.Whole, Skipped: 2)));

        StoredProjectCommands read = await store.ReadProjectCommandsAsync("p1", Token);
        (read.State.Look!.Skipped, read.State.Fingerprint, read.Commands.Count, read.Parts.Count).ShouldBe((2, "fp", 1, 1));
    }

    [Fact]
    public async Task A_threads_copy_holds_its_parts_and_a_copy_taken_again_keeps_them()
    {
        SqliteThreadStore store = await OpenAsync();
        ProjectCommand[] commands = [new("test", "npm test", ProjectCommandSource.Detected, true), new("test", "npm test", ProjectCommandSource.Detected, true) { Folder = "web" }];
        ProjectPart[] parts = [new("", "node"), new("web", "node") { LeftOut = true }];
        await WriteAsync(
            store, new InsertThread(_fixture.Thread("t1")),
            new InsertThreadProjectCommands("t1", commands) { Parts = new ThreadProjectParts(parts, ProjectPartsLook.Whole with { KeptFromBefore = true }) });

        await WriteAsync(store, new ReplaceThreadProjectCommands("t1", commands));

        (await store.ReadThreadProjectCommandsAsync("t1", Token)).ShouldBe(commands, ignoreOrder: true);
        ThreadProjectParts read = await store.ReadThreadProjectPartsAsync("t1", Token);
        read.Parts.ShouldBe(parts);
        read.Look!.KeptFromBefore.ShouldBeTrue();
    }

    [Fact]
    public async Task A_rule_is_read_back_with_its_folder()
    {
        SqliteThreadStore store = await OpenAsync();
        CommandRule rule = CommandRule.Exact("r1", "project.commands.test", "npm test") with { Folder = "web" };
        await WriteAsync(store, new InsertThread(_fixture.Thread("t1")), new AddPermissionRule(new PermissionRuleRecord("t1", rule, At, 3)));

        (await store.ReadRulesAsync("t1", Token)).ShouldHaveSingleItem().Rule.ShouldBe(rule);
    }

    [Fact]
    public async Task Removing_the_thread_and_the_project_removes_every_folders_name()
    {
        SqliteThreadStore store = await OpenAsync();
        ProjectPart web = new("web", "node");
        await WriteAsync(store, Detected(In("web", "test", "npm test")) with { Parts = [web], Look = ProjectPartsLook.Whole with { Members = [new PartMember("web/a", "web")] } });
        await WriteAsync(store, new SetProjectPartLeftOut("p1", "web", true), new SetUserProjectCommand("p1", "lint", "x") { Folder = "web" });
        await WriteAsync(
            store, new InsertThread(_fixture.Thread("t1")), new InsertThreadProjectCommands("t1", [new("test", "npm test", ProjectCommandSource.Detected, true) { Folder = "web" }]) { Parts = new([web], null) },
            new AddPermissionRule(new PermissionRuleRecord("t1", CommandRule.Exact("r1", "project.commands.test", "npm test") with { Folder = "web" }, At, 3)));

        await WriteAsync(store, new DeleteThread("t1"), new DeleteProject("p1"));

        foreach (string table in (string[])["project_command", "project_part", "project_commands_state", "thread_project_command", "thread_project_part", "thread_project_commands", "permission_rule"])
        {
            _fixture.Count(table).ShouldBe(0, table);
        }
    }

    private static ReplaceDetectedProjectCommands Detected(params ProjectCommandLine[] commands) => new("p1", commands, "fp", At);

    private static ProjectCommandLine In(string folder, string name, string line) => new(name, line) { Folder = folder };

    private static async Task<IReadOnlyList<ProjectPart>> PartsAsync(SqliteThreadStore store) => (await store.ReadProjectCommandsAsync("p1", Token)).Parts;

    private async Task<SqliteThreadStore> OpenAsync()
    {
        SqliteThreadStore store = await _fixture.OpenAsync();
        await WriteAsync(store, new InsertProject(Project("p1")));
        return store;
    }

    private static async Task WriteAsync(SqliteThreadStore store, params WriteOp[] ops) => await store.WriteAsync(new WriteCommand(ops, Flush: true), Token);

    private static ProjectRecord Project(string id) => new(id, "/home/someone/" + id, id, 1, 7, 0, At);

    private sealed class PartsComparer : IEqualityComparer<ThreadProjectParts>
    {
        public bool Equals(ThreadProjectParts? x, ThreadProjectParts? y) => x is not null && y is not null && x.Parts.SequenceEqual(y.Parts) && x.Look?.Write() == y.Look?.Write();

        public int GetHashCode(ThreadProjectParts obj) => 0;
    }
}
