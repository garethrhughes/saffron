using Microsoft.Data.Sqlite;
using Saffron.Core.Git;
using Saffron.Core.Storage;
using Saffron.Engine.Testing;
using Saffron.Storage.Sqlite.Migrations;
using Shouldly;
using Xunit;

namespace Saffron.Storage.Sqlite.Tests;

/// <summary>
/// Slice 2d's script and the store's snapshot rows (feature 0005, section 7.1). Step 0 keeps the script in
/// <c>Migrations/Pending/</c>, outside the scripts the app is built with, so no user's database applies it before it is
/// final; the test fixtures apply it, so the engine can be built against the table. Stream A moves it up, adds its hash
/// and rewrites the first test here.
/// </summary>
public sealed class SnapshotsMigrationTests : IAsyncDisposable
{
    private const string ScriptName = "0005_git_snapshots";
    private const string Columns = "(thread_id, n, kind, commit_id, tree_id, event_seq, created_at)";

    private readonly StoreFixture _fixture = new();

    public ValueTask DisposeAsync() => _fixture.DisposeAsync();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static MigrationScript Pending => StoreFixture.ScriptsWithPending[^1];

    [Fact]
    public void The_script_is_pending_not_built_into_the_app_and_not_listed_as_shipped()
    {
        PendingMigrations.Scripts.Select(script => script.Name).ShouldBe([ScriptName]);
        Pending.Version.ShouldBe(5);
        MigrationScripts.Embedded.ShouldNotContain(script => script.Version == 5);
        MigrationScripts.ShippedSha256.ContainsKey(5).ShouldBeFalse();
    }

    [Fact]
    public async Task A_slice_2c_database_with_a_thread_is_copied_and_then_gains_the_table()
    {
        await using (SqliteThreadStore old = _fixture.Create())
        {
            (await old.OpenAsync(Token)).ShouldBe(StoreOpenOutcome.Ready);
            await old.WriteAsync(new WriteCommand([new InsertThread(_fixture.Thread("t1"))], Flush: true), Token);
        }

        _fixture.Count("sqlite_master", "type = 'table' AND name = 'git_snapshot'").ShouldBe(0);
        SqliteThreadStore store = _fixture.Create(StoreFixture.ScriptsWithPending);
        (await store.OpenAsync(Token)).ShouldBe(StoreOpenOutcome.Ready);

        _fixture.Count("sqlite_master", "type = 'table' AND name = 'git_snapshot'").ShouldBe(1);
        _fixture.Count("schema_version", "version = 5 AND script_sha256 = '" + Pending.Sha256 + "'").ShouldBe(1);
        _fixture.Count("thread").ShouldBe(1);
        File.Exists(_fixture.Options().PreMigrationCopy).ShouldBeTrue();
        (await store.ReadSnapshotsAsync("t1", Token)).ShouldBeEmpty();
    }

    [Fact]
    public async Task Snapshots_are_read_in_order_with_every_column_and_go_with_their_thread()
    {
        SqliteThreadStore store = await OpenWithThreadsAsync("t1", "t2");
        SnapshotRecord baseline = Snapshot("t1", 0, SnapshotKinds.Baseline);
        SnapshotRecord marker = Snapshot("t1", 1, SnapshotKinds.BeforeTurn) with { HeadCommit = new string('c', 40), StepExecutionId = "step-2" };
        SnapshotRecord after = Snapshot("t1", 2, SnapshotKinds.AfterTurn) with { Gap = true, Skips = new SnapshotSkips(TooLarge: 2, Nested: 1, Other: 3) };
        SnapshotRecord other = Snapshot("t2", 0, SnapshotKinds.LateBaseline);

        await store.WriteAsync(new WriteCommand([new InsertSnapshot(after), new InsertSnapshot(other), new InsertSnapshot(baseline), new InsertSnapshot(marker)], Flush: true), Token);

        (await store.ReadSnapshotsAsync("t1", Token)).ShouldBe([baseline, marker, after]);
        (await store.ReadSnapshotsAsync("t2", Token)).ShouldBe([other]);

        await store.WriteAsync(new WriteCommand([new DeleteThread("t1")], Flush: true), Token);

        (await store.ReadSnapshotsAsync("t1", Token)).ShouldBeEmpty();
        _fixture.Count("git_snapshot").ShouldBe(1);
    }

    [Fact]
    public async Task A_snapshot_row_and_its_event_are_written_together_or_not_at_all()
    {
        SqliteThreadStore store = await OpenWithThreadsAsync("t1");
        await store.WriteAsync(new WriteCommand([new InsertSnapshot(Snapshot("t1", 0, SnapshotKinds.Baseline))], Flush: true), Token);

        // The same number again: the row is refused, so the event queued with it is not written either.
        await Should.ThrowAsync<StoreWriteException>(async () => await store.WriteAsync(
            new WriteCommand([new AppendEvent(_fixture.Event("t1", 9, "snapshot")), new InsertSnapshot(Snapshot("t1", 0, SnapshotKinds.AfterTurn))], Flush: true), Token));

        _fixture.Count("event", "seq = 9").ShouldBe(0);
        (await store.ReadSnapshotsAsync("t1", Token)).ShouldHaveSingleItem().Kind.ShouldBe(SnapshotKinds.Baseline);
    }

    [Fact]
    public async Task A_row_needs_a_known_kind_a_number_from_zero_and_a_gap_of_zero_or_one()
    {
        await OpenWithThreadsAsync("t1");

        Should.Throw<SqliteException>(() => Execute($"INSERT INTO git_snapshot {Columns} VALUES ('t1', 0, 'restore', 'c', 't', 1, 1)"));
        Should.Throw<SqliteException>(() => Execute($"INSERT INTO git_snapshot {Columns} VALUES ('t1', -1, 'baseline', 'c', 't', 1, 1)"));
        Should.Throw<SqliteException>(() => Execute("INSERT INTO git_snapshot (thread_id, n, kind, commit_id, tree_id, event_seq, created_at, gap) VALUES ('t1', 0, 'baseline', 'c', 't', 1, 1, 2)"));
        Should.Throw<SqliteException>(() => Execute("INSERT INTO git_snapshot (thread_id, n, kind, tree_id, event_seq, created_at) VALUES ('t1', 0, 'baseline', 't', 1, 1)"));
        foreach (string kind in (string[])[SnapshotKinds.Baseline, SnapshotKinds.LateBaseline, SnapshotKinds.BeforeTurn, SnapshotKinds.AfterTurn])
        {
            Execute($"INSERT INTO git_snapshot {Columns} VALUES ('t1', (SELECT count(*) FROM git_snapshot), '{kind}', 'c', 't', 1, 1)");
        }

        _fixture.Count("git_snapshot").ShouldBe(4);
        _fixture.Count("git_snapshot", "gap = 0 AND skipped_large = 0 AND skipped_nested = 0 AND skipped_other = 0 AND head_commit IS NULL AND step_execution_id IS NULL").ShouldBe(4);
    }

    [Fact]
    public async Task A_row_needs_its_thread_and_a_number_is_used_once_in_a_thread()
    {
        await OpenWithThreadsAsync("t1", "t2");
        Execute($"INSERT INTO git_snapshot {Columns} VALUES ('t1', 0, 'baseline', 'c', 't', 1, 1)");
        Execute($"INSERT INTO git_snapshot {Columns} VALUES ('t2', 0, 'baseline', 'c', 't', 1, 1)");

        Should.Throw<SqliteException>(() => Execute($"INSERT INTO git_snapshot {Columns} VALUES ('t1', 0, 'after_turn', 'd', 'u', 2, 2)"));
        Should.Throw<SqliteException>(() => Execute($"INSERT INTO git_snapshot {Columns} VALUES ('nobody', 0, 'baseline', 'c', 't', 1, 1)"));

        _fixture.Count("git_snapshot").ShouldBe(2);
    }

    private SnapshotRecord Snapshot(string thread, int number, string kind) => new(
        thread, number, kind, new string('a', 39) + number, new string('b', 64), HeadCommit: null, StepExecutionId: null, EventSeq: 10 + number, Gap: false,
        SnapshotSkips.None, DateTimeOffset.FromUnixTimeMilliseconds(_fixture.Time.GetUtcNow().ToUnixTimeMilliseconds() + number));

    private async Task<SqliteThreadStore> OpenWithThreadsAsync(params string[] threads)
    {
        SqliteThreadStore store = _fixture.Create(StoreFixture.ScriptsWithPending);
        (await store.OpenAsync(Token)).ShouldBe(StoreOpenOutcome.Ready);
        await store.WriteAsync(new WriteCommand([.. threads.Select(id => new InsertThread(_fixture.Thread(id)))], Flush: true), Token);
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
