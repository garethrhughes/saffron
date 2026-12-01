using Microsoft.Data.Sqlite;
using Saffron.Core.Storage;
using Saffron.Storage.Sqlite.Migrations;
using Saffron.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Storage.Sqlite.Tests;

/// <summary>
/// Slice 2c's script (feature 0004, section 2.1). Step 0 keeps it in <c>Migrations/Pending/</c>, outside the scripts
/// the app is built with, so no database applies it before the store code that uses it ships (stream A moves it).
/// </summary>
public sealed class ProjectsMigrationTests : IAsyncDisposable
{
    private const string ScriptName = "0004_projects";

    private readonly StoreFixture _fixture = new();

    public ValueTask DisposeAsync() => _fixture.DisposeAsync();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static MigrationScript Pending { get; } = new(
        4, ScriptName, File.ReadAllText(RepositoryRoot.Combine("src", "Saffron.Storage.Sqlite", "Migrations", "Pending", ScriptName + ".sql")));

    [Fact]
    public void The_script_is_not_built_into_the_app_or_listed_as_shipped_yet()
    {
        MigrationScripts.Embedded.ShouldNotContain(script => script.Version == 4);
        MigrationScripts.ShippedSha256.ContainsKey(4).ShouldBeFalse();
    }

    [Fact]
    public async Task A_slice_2b_database_with_a_thread_is_copied_and_then_gains_the_two_tables()
    {
        await using (SqliteThreadStore old = _fixture.Create())
        {
            (await old.OpenAsync(Token)).ShouldBe(StoreOpenOutcome.Ready);
            await old.WriteAsync(new WriteCommand([new InsertThread(_fixture.Thread("t1"))], Flush: true), Token);
        }

        (await _fixture.Create([.. MigrationScripts.Embedded, Pending]).OpenAsync(Token)).ShouldBe(StoreOpenOutcome.Ready);

        _fixture.Count("sqlite_master", "type = 'table' AND name IN ('project', 'thread_workspace')").ShouldBe(2);
        _fixture.Count("sqlite_master", "type = 'index' AND name = 'thread_by_project'").ShouldBe(1);
        _fixture.Count("schema_version", "version = 4 AND script_sha256 = '" + Pending.Sha256 + "'").ShouldBe(1);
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

    private async Task OpenWithThreadAsync(params string[] threads)
    {
        SqliteThreadStore store = _fixture.Create([.. MigrationScripts.Embedded, Pending]);
        (await store.OpenAsync(Token)).ShouldBe(StoreOpenOutcome.Ready);
        await store.WriteAsync(new WriteCommand([.. (threads.Length == 0 ? ["t1"] : threads).Select(id => new InsertThread(_fixture.Thread(id)))], Flush: true), Token);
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
