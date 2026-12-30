using Microsoft.Data.Sqlite;
using Saffron.Core.Git;
using Saffron.Core.Storage;
using Saffron.Engine.Testing;
using Saffron.Storage.Sqlite.Migrations;
using Shouldly;
using Xunit;

namespace Saffron.Storage.Sqlite.Tests;

/// <summary>
/// Slice 2d's script and the store's snapshot rows (feature 0005, section 7.1). Stream A shipped the script: it is the
/// fifth the app is built with and its hash is in the shipped list.
/// </summary>
public sealed class SnapshotsMigrationTests : IAsyncDisposable
{
    private const string ScriptName = "0005_git_snapshots";
    private const string Columns = "(thread_id, n, kind, commit_id, tree_id, event_seq, created_at)";

    private readonly StoreFixture _fixture = new();

    public ValueTask DisposeAsync() => _fixture.DisposeAsync();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public void The_script_is_the_fifth_and_its_hash_is_in_the_shipped_list()
    {
        MigrationScripts.Embedded[4].Name.ShouldBe(ScriptName);
        MigrationScripts.ShippedSha256[5].ShouldBe(MigrationScripts.Embedded[4].Sha256);
    }

    [Fact]
    public async Task A_slice_2c_database_with_a_thread_is_copied_and_then_gains_the_table()
    {
        await using (SqliteThreadStore old = _fixture.Create([.. MigrationScripts.Embedded.Take(4)]))
        {
            (await old.OpenAsync(Token)).ShouldBe(StoreOpenOutcome.Ready);
            _fixture.InsertOldThread("t1");
        }

        _fixture.Count("sqlite_master", "type = 'table' AND name = 'git_snapshot'").ShouldBe(0);
        SqliteThreadStore store = _fixture.Create();
        (await store.OpenAsync(Token)).ShouldBe(StoreOpenOutcome.Ready);

        _fixture.Count("sqlite_master", "type = 'table' AND name = 'git_snapshot'").ShouldBe(1);
        _fixture.Count("schema_version", "version = 5 AND script_sha256 = '" + MigrationScripts.ShippedSha256[5] + "'").ShouldBe(1);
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
        SnapshotRecord after = Snapshot("t1", 2, SnapshotKinds.AfterTurn) with { Gap = true, Skips = new SnapshotSkips(TooLarge: 2, Nested: 1, Other: 3), HoldsUnseen = false, OwnWork = false };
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

    /// <summary>Feature 0051, infosec of ce897a38, M-1: nobody looked, so it is never read as whole.</summary>
    [Fact]
    public async Task A_snapshot_from_before_it_was_looked_for_may_hold_what_no_snapshot_looks_into()
    {
        MigrationScripts.Embedded[21].Name.ShouldBe("0022_snapshot_unseen");
        MigrationScripts.ShippedSha256[22].ShouldBe(MigrationScripts.Embedded[21].Sha256);
        await using (SqliteThreadStore old = _fixture.Create([.. MigrationScripts.Embedded.Take(21)]))
        {
            (await old.OpenAsync(Token)).ShouldBe(StoreOpenOutcome.Ready);
            _fixture.InsertOldThread("t1");
            Execute($"INSERT INTO git_snapshot {Columns} VALUES ('t1', 0, 'baseline', 'c', 't', 1, 1)");
        }

        SqliteThreadStore store = _fixture.Create();
        (await store.OpenAsync(Token)).ShouldBe(StoreOpenOutcome.Ready);

        SnapshotRecord row = (await store.ReadSnapshotsAsync("t1", Token)).ShouldHaveSingleItem();
        (row.HoldsUnseen, row.IsWhole, row.Skips).ShouldBe((true, false, SnapshotSkips.None));
    }

    /// <summary>Issue #114: nobody noted whether a step ran before it, so it is never read as someone else's change.</summary>
    [Fact]
    public async Task A_snapshot_from_before_it_was_noted_may_hold_the_threads_own_work()
    {
        MigrationScripts.Embedded[22].Name.ShouldBe("0023_snapshot_own_work");
        MigrationScripts.ShippedSha256[23].ShouldBe(MigrationScripts.Embedded[22].Sha256);
        await using (SqliteThreadStore old = _fixture.Create([.. MigrationScripts.Embedded.Take(22)]))
        {
            (await old.OpenAsync(Token)).ShouldBe(StoreOpenOutcome.Ready);
            _fixture.InsertOldThread("t1");
            Execute($"INSERT INTO git_snapshot {Columns} VALUES ('t1', 0, 'before_turn', 'c', 't', 1, 1)");
        }

        SqliteThreadStore store = _fixture.Create();
        (await store.OpenAsync(Token)).ShouldBe(StoreOpenOutcome.Ready);

        (await store.ReadSnapshotsAsync("t1", Token)).ShouldHaveSingleItem().OwnWork.ShouldBeTrue();
        Should.Throw<SqliteException>(() => Execute("UPDATE git_snapshot SET own_work = 2"));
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
        SqliteThreadStore store = _fixture.Create();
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
