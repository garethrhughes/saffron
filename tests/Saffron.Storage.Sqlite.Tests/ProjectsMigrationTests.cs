using Microsoft.Data.Sqlite;
using Saffron.Contracts.Threads;
using Saffron.Core.Storage;
using Saffron.Storage.Sqlite.Migrations;
using Shouldly;
using Xunit;

namespace Saffron.Storage.Sqlite.Tests;

/// <summary>Slice 2c's script and the store's project and workspace rows (feature 0004, section 2.1).</summary>
public sealed class ProjectsMigrationTests : IAsyncDisposable
{
    private const string ScriptName = "0004_projects";

    private readonly StoreFixture _fixture = new();

    public ValueTask DisposeAsync() => _fixture.DisposeAsync();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public void The_script_is_the_fourth_and_its_hash_is_in_the_shipped_list()
    {
        MigrationScripts.Embedded[3].Name.ShouldBe(ScriptName);
        MigrationScripts.ShippedSha256[4].ShouldBe(MigrationScripts.Embedded[3].Sha256);
    }

    [Fact]
    public async Task A_slice_2b_database_with_a_thread_is_copied_and_then_gains_the_two_tables()
    {
        await using (SqliteThreadStore old = _fixture.Create([.. MigrationScripts.Embedded.Take(3)]))
        {
            (await old.OpenAsync(Token)).ShouldBe(StoreOpenOutcome.Ready);
            await old.WriteAsync(new WriteCommand([new InsertThread(_fixture.Thread("t1"))], Flush: true), Token);
        }

        (await _fixture.Create().OpenAsync(Token)).ShouldBe(StoreOpenOutcome.Ready);

        _fixture.Count("sqlite_master", "type = 'table' AND name IN ('project', 'thread_workspace')").ShouldBe(2);
        _fixture.Count("sqlite_master", "type = 'index' AND name = 'thread_by_project'").ShouldBe(1);
        _fixture.Count("schema_version", "version = 4 AND script_sha256 = '" + MigrationScripts.ShippedSha256[4] + "'").ShouldBe(1);
        _fixture.Count("thread").ShouldBe(1);
        File.Exists(_fixture.Options().PreMigrationCopy).ShouldBeTrue();
    }

    [Fact]
    public async Task A_project_path_is_listed_once()
    {
        await OpenWithThreadAsync();
        Execute("INSERT INTO project VALUES ('p1', '/home/someone/project', 'project', 1, 2, 0, 5)");

        Should.Throw<SqliteException>(() => Execute("INSERT INTO project VALUES ('p2', '/home/someone/project', 'project', 3, 4, 1, 6)"));
        _fixture.Count("project").ShouldBe(1);
    }

    [Fact]
    public async Task A_worktree_row_needs_its_branch_base_commit_and_git_folders_and_a_checkout_row_does_not()
    {
        await OpenWithThreadAsync("t1", "t2", "t3");

        Should.Throw<SqliteException>(() => Execute("INSERT INTO thread_workspace VALUES ('t1', 'worktree', '/w', '/r', '/r/.git', '/r/.git', NULL, 'main', 'abc', 1)"));
        Should.Throw<SqliteException>(() => Execute("INSERT INTO thread_workspace VALUES ('t1', 'worktree', '/w', '/r', NULL, '/r/.git', 'saffron/x-000000', 'main', 'abc', 1)"));
        Should.Throw<SqliteException>(() => Execute("INSERT INTO thread_workspace VALUES ('t1', 'scratch', '/w', NULL, NULL, NULL, NULL, NULL, NULL, 1)"));
        Execute("INSERT INTO thread_workspace VALUES ('t1', 'worktree', '/w', '/r', '/r/.git/worktrees/t1', '/r/.git', 'saffron/x-000000', 'main', 'abc', 1)");
        Execute("INSERT INTO thread_workspace VALUES ('t2', 'checkout', '/r', NULL, NULL, NULL, NULL, NULL, NULL, 1)");

        _fixture.Count("thread_workspace").ShouldBe(2);
    }

    [Fact]
    public async Task A_workspace_row_needs_its_thread_and_goes_with_it()
    {
        await OpenWithThreadAsync("t1", "t2");
        Execute("INSERT INTO thread_workspace VALUES ('t1', 'checkout', '/r', NULL, NULL, NULL, NULL, NULL, NULL, 1)");
        Execute("INSERT INTO thread_workspace VALUES ('t2', 'checkout', '/r', NULL, NULL, NULL, NULL, NULL, NULL, 1)");

        Should.Throw<SqliteException>(() => Execute("INSERT INTO thread_workspace VALUES ('nobody', 'checkout', '/r', NULL, NULL, NULL, NULL, NULL, NULL, 1)"));
        Execute("DELETE FROM thread WHERE id = 't1'");

        _fixture.Count("thread_workspace").ShouldBe(1);
        _fixture.Count("thread_workspace", "thread_id = 't2'").ShouldBe(1);
    }

    [Fact]
    public async Task Projects_are_written_and_read_back_in_position_order()
    {
        SqliteThreadStore store = await OpenWithThreadAsync();
        DateTimeOffset at = DateTimeOffset.FromUnixTimeMilliseconds(1_700_000_000_000);
        await store.WriteAsync(
            new WriteCommand(
                [
                    new InsertProject(new ProjectRecord("p2", "/home/someone/b", "b", Device: ulong.MaxValue, Inode: 7, Position: 1, at)),
                    new InsertProject(new ProjectRecord("p1", "/home/someone/a", "a", Device: 3, Inode: 4, Position: 0, at)),
                ],
                Flush: true),
            Token);

        IReadOnlyList<ProjectRecord> projects = await store.ReadProjectsAsync(Token);

        projects.ShouldBe([new ProjectRecord("p1", "/home/someone/a", "a", 3, 4, 0, at), new ProjectRecord("p2", "/home/someone/b", "b", ulong.MaxValue, 7, 1, at)]);
        await store.WriteAsync(new WriteCommand([new DeleteProject("p1")], Flush: true), Token);
        (await store.ReadProjectsAsync(Token)).Select(project => project.Id).ShouldBe(["p2"]);
    }

    [Fact]
    public async Task A_workspace_is_written_with_its_thread_and_read_back()
    {
        SqliteThreadStore store = _fixture.Create();
        (await store.OpenAsync(Token)).ShouldBe(StoreOpenOutcome.Ready);
        DateTimeOffset at = DateTimeOffset.FromUnixTimeMilliseconds(1_700_000_000_000);
        WorkspaceRecord worktree = new("t1", WorkspaceKind.Worktree, "/d/worktrees/p1/t1/sub", "/r", "/r/.git/worktrees/t1", "/r/.git", "saffron/x-000000", "origin/main", "abc", at);
        WorkspaceRecord checkout = new("t2", WorkspaceKind.Checkout, "/r", null, null, null, null, null, null, at);
        await store.WriteAsync(
            new WriteCommand([new InsertThread(_fixture.Thread("t1") with { ProjectId = "p1" }), new InsertWorkspace(worktree), new InsertThread(_fixture.Thread("t2")), new InsertWorkspace(checkout)], Flush: true),
            Token);

        (await store.ReadWorkspaceAsync("t1", Token)).ShouldBe(worktree);
        (await store.ReadWorkspaceAsync("t2", Token)).ShouldBe(checkout);
        (await store.ReadWorkspaceAsync("t3", Token)).ShouldBeNull();
        (await store.ReadThreadsAsync(Token)).Single(thread => thread.Id == "t1").ProjectId.ShouldBe("p1");
    }

    [Fact]
    public async Task A_worktree_workspace_without_its_branch_is_refused_with_its_thread()
    {
        SqliteThreadStore store = _fixture.Create();
        (await store.OpenAsync(Token)).ShouldBe(StoreOpenOutcome.Ready);
        WorkspaceRecord broken = new("t1", WorkspaceKind.Worktree, "/w", "/r", "/r/.git", "/r/.git", Branch: null, "main", "abc", DateTimeOffset.UnixEpoch);

        await Should.ThrowAsync<StoreWriteException>(async () => await store.WriteAsync(new WriteCommand([new InsertThread(_fixture.Thread("t1")), new InsertWorkspace(broken)], Flush: true), Token));

        _fixture.Count("thread").ShouldBe(0);
    }

    private async Task<SqliteThreadStore> OpenWithThreadAsync(params string[] threads)
    {
        SqliteThreadStore store = _fixture.Create();
        (await store.OpenAsync(Token)).ShouldBe(StoreOpenOutcome.Ready);
        await store.WriteAsync(new WriteCommand([.. (threads.Length == 0 ? ["t1"] : threads).Select(id => new InsertThread(_fixture.Thread(id)))], Flush: true), Token);
        return store;
    }

    /// <summary>A statement on a connection of the test's own, with foreign keys on as the store's writer has them.</summary>
    private void Execute(string sql)
    {
        using SqliteConnection connection = new(new SqliteConnectionStringBuilder { DataSource = _fixture.DatabaseFile, Pooling = false }.ToString());
        connection.Open();
        using SqliteCommand command = connection.CreateCommand();

        // A test helper: every statement is a literal in a test.
        command.CommandText = "PRAGMA foreign_keys=ON; " + sql; // nosemgrep: csharp-sqli
        command.ExecuteNonQuery();
    }
}
