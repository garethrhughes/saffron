using Microsoft.Data.Sqlite;
using Saffron.Core.Storage;
using Saffron.Storage.Sqlite.Migrations;
using Saffron.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Storage.Sqlite.Tests;

/// <summary>
/// Slice 2b's script (feature 0003, section 5.3), written at step 0 and not yet shipped: it is not embedded, so no
/// database gets it until stream B adds it with its store code and its hash. Read here from the repository.
/// </summary>
public sealed class PermissionsMigrationTests : IAsyncDisposable
{
    private const string ScriptName = "0003_permissions";

    private readonly StoreFixture _fixture = new();

    public ValueTask DisposeAsync() => _fixture.DisposeAsync();

    private static MigrationScript Script { get; } =
        new(3, ScriptName, File.ReadAllText(RepositoryRoot.Combine("src", "Saffron.Storage.Sqlite", "Migrations", ScriptName + ".sql")));

    [Fact]
    public void The_script_is_not_shipped_yet()
    {
        MigrationScripts.Embedded.ShouldNotContain(script => script.Name == ScriptName);
        MigrationScripts.ShippedSha256.ShouldNotContainKey(3);
    }

    [Fact]
    public async Task It_applies_after_the_shipped_scripts_and_adds_the_two_tables()
    {
        await OpenWithScriptAsync();

        _fixture.Count("sqlite_master", "type = 'table' AND name IN ('permission_rule', 'live_process')").ShouldBe(2);
    }

    [Fact]
    public async Task A_prefix_rule_holds_words_and_no_text_and_an_exact_rule_the_reverse()
    {
        await OpenWithScriptAsync();
        Execute("INSERT INTO permission_rule VALUES ('r1', 't1', 'Bash', 'prefix', '[\"npm\",\"install\"]', NULL, 1, 5)");
        Execute("INSERT INTO permission_rule VALUES ('r2', 't1', 'Bash', 'exact', NULL, 'ls; touch x', 1, 6)");

        Should.Throw<SqliteException>(() => Execute("INSERT INTO permission_rule VALUES ('r3', 't1', 'Bash', 'prefix', NULL, 'ls', 1, 7)"));
        Should.Throw<SqliteException>(() => Execute("INSERT INTO permission_rule VALUES ('r4', 't1', 'Bash', 'exact', '[\"ls\"]', NULL, 1, 8)"));
        Should.Throw<SqliteException>(() => Execute("INSERT INTO permission_rule VALUES ('r5', 't1', 'Bash', 'glob', '[\"ls\"]', NULL, 1, 9)"));
        _fixture.Count("permission_rule").ShouldBe(2);
    }

    [Fact]
    public async Task A_threads_rules_go_with_it_and_its_live_process_mark_stays_for_the_sweep()
    {
        await OpenWithScriptAsync();
        Execute("INSERT INTO permission_rule VALUES ('r1', 't1', 'Bash', 'prefix', '[\"ls\"]', NULL, 1, 5)");
        Execute("INSERT INTO live_process VALUES ('run-1', 't1', 4242, 4242, 99, 'boot-1', 1)");

        Execute("DELETE FROM thread WHERE id = 't1'");

        _fixture.Count("permission_rule").ShouldBe(0);
        _fixture.Count("live_process").ShouldBe(1);
    }

    private async Task OpenWithScriptAsync()
    {
        SqliteThreadStore store = _fixture.Create([.. MigrationScripts.Embedded, Script]);
        (await store.OpenAsync(TestContext.Current.CancellationToken)).ShouldBe(StoreOpenOutcome.Ready);
        await store.WriteAsync(new WriteCommand([new InsertThread(_fixture.Thread("t1"))], Flush: true), TestContext.Current.CancellationToken);
    }

    private void Execute(string sql)
    {
        using SqliteConnection connection = new(new SqliteConnectionStringBuilder { DataSource = _fixture.DatabaseFile, Pooling = false }.ToString());
        connection.Open();
        using SqliteCommand command = connection.CreateCommand();

        // A test helper: the statements are literals in this file, run against a database the test made.
        command.CommandText = "PRAGMA foreign_keys=ON; " + sql; // nosemgrep: csharp-sqli
        command.ExecuteNonQuery();
    }
}
