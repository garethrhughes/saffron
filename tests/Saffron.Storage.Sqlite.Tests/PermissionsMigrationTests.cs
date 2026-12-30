using Microsoft.Data.Sqlite;
using Saffron.Core.Permissions;
using Saffron.Core.Storage;
using Saffron.Storage.Sqlite.Migrations;
using Shouldly;
using Xunit;

namespace Saffron.Storage.Sqlite.Tests;

/// <summary>Slice 2b's script and the store's rule and live-process rows (feature 0003, section 5.3).</summary>
public sealed class PermissionsMigrationTests : IAsyncDisposable
{
    private const string ScriptName = "0003_permissions";

    private readonly StoreFixture _fixture = new();

    public ValueTask DisposeAsync() => _fixture.DisposeAsync();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public void The_script_is_the_third_and_its_hash_is_in_the_shipped_list()
    {
        MigrationScripts.Embedded[2].Name.ShouldBe(ScriptName);
        MigrationScripts.ShippedSha256[3].ShouldBe(MigrationScripts.Embedded[2].Sha256);
    }

    [Fact]
    public async Task A_slice_2a_database_with_a_thread_is_copied_and_then_gains_the_two_tables()
    {
        await using (SqliteThreadStore old = new(_fixture.Options([.. MigrationScripts.Embedded.Take(2)]), _fixture.Time, Microsoft.Extensions.Logging.Abstractions.NullLogger<SqliteThreadStore>.Instance))
        {
            (await old.OpenAsync(Token)).ShouldBe(StoreOpenOutcome.Ready);
            _fixture.InsertOldThread("t1");
        }

        (await _fixture.Create().OpenAsync(Token)).ShouldBe(StoreOpenOutcome.Ready);

        _fixture.Count("sqlite_master", "type = 'table' AND name IN ('permission_rule', 'live_process')").ShouldBe(2);
        _fixture.Count("schema_version", "version = 3 AND script_sha256 = '" + MigrationScripts.ShippedSha256[3] + "'").ShouldBe(1);
        _fixture.Count("thread").ShouldBe(1);
        File.Exists(_fixture.Options().PreMigrationCopy).ShouldBeTrue();
    }

    [Fact]
    public async Task A_prefix_rule_holds_words_and_no_text_and_an_exact_rule_the_reverse()
    {
        await OpenWithThreadAsync();
        Execute("INSERT INTO permission_rule (id, thread_id, tool, match_kind, words_json, exact_text, created_at, decision_seq) VALUES ('r1', 't1', 'Bash', 'prefix', '[\"npm\",\"install\"]', NULL, 1, 5)");
        Execute("INSERT INTO permission_rule (id, thread_id, tool, match_kind, words_json, exact_text, created_at, decision_seq) VALUES ('r2', 't1', 'Bash', 'exact', NULL, 'ls; touch x', 1, 6)");

        Should.Throw<SqliteException>(() => Execute("INSERT INTO permission_rule (id, thread_id, tool, match_kind, words_json, exact_text, created_at, decision_seq) VALUES ('r3', 't1', 'Bash', 'prefix', NULL, 'ls', 1, 7)"));
        Should.Throw<SqliteException>(() => Execute("INSERT INTO permission_rule (id, thread_id, tool, match_kind, words_json, exact_text, created_at, decision_seq) VALUES ('r4', 't1', 'Bash', 'exact', '[\"ls\"]', NULL, 1, 8)"));
        Should.Throw<SqliteException>(() => Execute("INSERT INTO permission_rule (id, thread_id, tool, match_kind, words_json, exact_text, created_at, decision_seq) VALUES ('r5', 't1', 'Bash', 'glob', '[\"ls\"]', NULL, 1, 9)"));
        _fixture.Count("permission_rule").ShouldBe(2);
    }

    [Fact]
    public async Task A_threads_rules_are_written_and_read_back_in_the_order_they_were_added()
    {
        SqliteThreadStore store = await OpenWithThreadAsync();
        await store.WriteAsync(
            new WriteCommand(
                [
                    new AddPermissionRule(new PermissionRuleRecord("t1", CommandRule.Prefix("r1", "Bash", ["npm", "install"]), _fixture.Time.GetUtcNow(), DecisionSeq: 7)),
                    new AddPermissionRule(new PermissionRuleRecord("t1", CommandRule.Exact("r2", "Bash", "ls; touch x"), _fixture.Time.GetUtcNow(), DecisionSeq: 9)),
                ],
                Flush: true),
            Token);

        IReadOnlyList<PermissionRuleRecord> rules = await store.ReadRulesAsync("t1", Token);

        rules.Select(rule => rule.Rule.Id).ShouldBe(["r1", "r2"]);
        rules[0].Rule.Words.ShouldBe(["npm", "install"]);
        rules[0].Rule.ExactText.ShouldBeNull();
        rules[0].DecisionSeq.ShouldBe(7);
        rules[1].Rule.Kind.ShouldBe(CommandMatchKind.Exact);
        rules[1].Rule.ExactText.ShouldBe("ls; touch x");
        (await store.ReadRulesAsync("t2", Token)).ShouldBeEmpty();
    }

    [Fact]
    public async Task A_live_process_is_noted_read_and_forgotten()
    {
        SqliteThreadStore store = await OpenWithThreadAsync();
        LiveProcessRecord mark = new("run-1", "t1", 4242, 4242, 9_876_543_210UL, "boot-1", _fixture.Time.GetUtcNow());

        await store.WriteAsync(new WriteCommand([new NoteLiveProcess(mark)], Flush: true), Token);
        (await store.ReadLiveProcessesAsync(Token)).ShouldBe([mark with { RecordedAt = DateTimeOffset.FromUnixTimeMilliseconds(mark.RecordedAt.ToUnixTimeMilliseconds()) }]);

        await store.WriteAsync(new WriteCommand([new ForgetLiveProcess("run-1")], Flush: true), Token);
        (await store.ReadLiveProcessesAsync(Token)).ShouldBeEmpty();
    }

    [Fact]
    public async Task A_deleted_threads_rules_go_with_it_and_its_live_process_mark_stays_for_the_sweep()
    {
        SqliteThreadStore store = await OpenWithThreadAsync();
        await store.WriteAsync(
            new WriteCommand(
                [
                    new AddPermissionRule(new PermissionRuleRecord("t1", CommandRule.Prefix("r1", "Bash", ["ls"]), _fixture.Time.GetUtcNow(), DecisionSeq: 5)),
                    new NoteLiveProcess(new LiveProcessRecord("run-1", "t1", 4242, 4242, 99, "boot-1", _fixture.Time.GetUtcNow())),
                ],
                Flush: true),
            Token);

        await store.WriteAsync(new WriteCommand([new DeleteThread("t1")], Flush: true), Token);

        _fixture.Count("permission_rule").ShouldBe(0);
        _fixture.Count("live_process").ShouldBe(1);
    }

    private async Task<SqliteThreadStore> OpenWithThreadAsync()
    {
        SqliteThreadStore store = await _fixture.OpenAsync();
        await store.WriteAsync(new WriteCommand([new InsertThread(_fixture.Thread("t1"))], Flush: true), Token);
        return store;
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
