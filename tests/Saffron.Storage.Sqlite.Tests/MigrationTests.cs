using Microsoft.Data.Sqlite;
using Saffron.Core.Diagnostics;
using Saffron.Core.Storage;
using Saffron.Storage.Sqlite.Migrations;
using Shouldly;
using Xunit;

namespace Saffron.Storage.Sqlite.Tests;

/// <summary>Feature brief 0001, section 3.4 and AC-21.</summary>
public sealed class MigrationTests : IAsyncDisposable
{
    /// <summary>The version after the last shipped script, so these tests hold as scripts are added.</summary>
    private static readonly int Next = MigrationScripts.Embedded.Count + 1;

    private static readonly MigrationScript AddsATable = new(Next, $"{Next:D4}_adds_a_table", "CREATE TABLE added (id INTEGER PRIMARY KEY) STRICT;");
    private static readonly MigrationScript Fails = new(Next, $"{Next:D4}_fails", "CREATE TABLE added (id INTEGER PRIMARY KEY) STRICT; INSERT INTO no_such_table VALUES (1);");

    private readonly StoreFixture _fixture = new();

    public ValueTask DisposeAsync() => _fixture.DisposeAsync();

    [Fact]
    public async Task The_first_start_creates_the_database_from_the_scripts_and_takes_no_copy()
    {
        StoreOpenOutcome outcome = await _fixture.Create().OpenAsync(TestContext.Current.CancellationToken);

        outcome.ShouldBe(StoreOpenOutcome.Ready);
        Tables().ShouldBe(["connection_agent", "connection_definition", "definition_content", "definition_import", "draft", "event", "git_snapshot", "live_process", "message_in_flight", "permission_rule", "project", "project_command", "project_commands_state", "project_connection_folder", "project_connection_switch", "project_connections_file", "project_part", "schema_version", "setting", "thread", "thread_allowance", "thread_checker", "thread_connection_allowance", "thread_connection_call", "thread_definition", "thread_definition_file", "thread_project_command", "thread_project_commands", "thread_project_part", "thread_pull_request", "thread_step_session", "thread_workflow", "thread_workspace"]);
        _fixture.Count("schema_version", "version = 1 AND script_sha256 = '" + MigrationScripts.Embedded[0].Sha256 + "'").ShouldBe(1);
        File.Exists(_fixture.Options().PreMigrationCopy).ShouldBeFalse();
    }

    [Fact]
    public void Every_shipped_script_still_has_the_hash_it_shipped_with()
    {
        MigrationScripts.Embedded.ToDictionary(script => script.Version, script => script.Sha256)
            .ShouldBe(MigrationScripts.ShippedSha256.ToDictionary(), ignoreOrder: true);
    }

    [Fact]
    public void The_scripts_are_numbered_from_one_without_a_gap()
    {
        MigrationScripts.Embedded.Select(script => script.Version).ShouldBe(Enumerable.Range(1, MigrationScripts.Embedded.Count));
        MigrationScripts.Embedded[0].Name.ShouldBe("0001_initial");
    }

    [Fact]
    public async Task A_database_that_is_behind_is_copied_and_then_upgraded()
    {
        await CreateCurrentWithAThreadAsync();

        StoreOpenOutcome outcome = await _fixture.Create([.. MigrationScripts.Embedded, AddsATable]).OpenAsync(TestContext.Current.CancellationToken);

        outcome.ShouldBe(StoreOpenOutcome.Ready);
        Tables().ShouldContain("added");
        _fixture.Count("schema_version").ShouldBe(Next);
        _fixture.Count("thread").ShouldBe(1);
        Tables(_fixture.Options().PreMigrationCopy).ShouldNotContain("added");
    }

    [Fact]
    public async Task The_copy_is_deleted_at_the_first_start_after_the_one_that_migrated()
    {
        await CreateCurrentWithAThreadAsync();
        IReadOnlyList<MigrationScript> scripts = [.. MigrationScripts.Embedded, AddsATable];
        await using (SqliteThreadStore migrating = new(_fixture.Options(scripts), _fixture.Time, Microsoft.Extensions.Logging.Abstractions.NullLogger<SqliteThreadStore>.Instance))
        {
            await migrating.OpenAsync(TestContext.Current.CancellationToken);
            File.Exists(_fixture.Options().PreMigrationCopy).ShouldBeTrue();
        }

        await _fixture.Create(scripts).OpenAsync(TestContext.Current.CancellationToken);

        File.Exists(_fixture.Options().PreMigrationCopy).ShouldBeFalse();
    }

    [Fact]
    public async Task A_failing_script_puts_the_copy_back_and_says_so()
    {
        await CreateCurrentWithAThreadAsync();

        StoreOpenOutcome outcome = await _fixture.Create([.. MigrationScripts.Embedded, Fails]).OpenAsync(TestContext.Current.CancellationToken);

        outcome.ShouldBe(StoreOpenOutcome.MigrationFailedAndRestored);
        Tables().ShouldNotContain("added");
        _fixture.Count("schema_version").ShouldBe(MigrationScripts.Embedded.Count);
        _fixture.Count("thread").ShouldBe(1);
    }

    [Fact]
    public async Task A_store_that_did_not_open_accepts_no_write()
    {
        await CreateCurrentWithAThreadAsync();
        SqliteThreadStore store = _fixture.Create([.. MigrationScripts.Embedded, Fails]);
        await store.OpenAsync(TestContext.Current.CancellationToken);

        await Should.ThrowAsync<InvalidOperationException>(async () => await store.FlushAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task A_database_from_a_newer_app_is_refused_and_not_touched()
    {
        await using (SqliteThreadStore newer = new(_fixture.Options([.. MigrationScripts.Embedded, AddsATable]), _fixture.Time, Microsoft.Extensions.Logging.Abstractions.NullLogger<SqliteThreadStore>.Instance))
        {
            await newer.OpenAsync(TestContext.Current.CancellationToken);
        }

        byte[] before = File.ReadAllBytes(_fixture.DatabaseFile);

        StoreOpenOutcome outcome = await _fixture.Create().OpenAsync(TestContext.Current.CancellationToken);

        outcome.ShouldBe(StoreOpenOutcome.DatabaseNewerThanApp);
        File.ReadAllBytes(_fixture.DatabaseFile).ShouldBe(before);
        File.Exists(_fixture.Options().PreMigrationCopy).ShouldBeFalse();
    }

    [Fact]
    public async Task A_folder_that_cannot_hold_a_database_is_reported_as_unavailable()
    {
        SqliteThreadStore store = new(
            new SqliteStoreOptions { DatabaseFile = Path.Combine(_fixture.Directory, "missing-folder", "saffron.db") },
            _fixture.Time,
            Microsoft.Extensions.Logging.Abstractions.NullLogger<SqliteThreadStore>.Instance);

        (await store.OpenAsync(TestContext.Current.CancellationToken)).ShouldBe(StoreOpenOutcome.Unavailable);
    }

    [Fact]

    [System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
    public async Task The_database_files_can_be_opened_only_by_their_owner()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "File modes are checked on Unix only.");

        SqliteThreadStore store = await _fixture.OpenAsync();
        await store.WriteAsync(new WriteCommand([new InsertThread(_fixture.Thread("t1"))], Flush: true), TestContext.Current.CancellationToken);

        string[] files = [.. Directory.EnumerateFiles(_fixture.Directory).Order(StringComparer.Ordinal)];
        files.Select(Path.GetFileName).ShouldBe(["saffron.db", "saffron.db-shm", "saffron.db-wal"]);
        foreach (string file in files)
        {
            File.GetUnixFileMode(file).ShouldBe(PrivateFiles.FileMode, file);
        }
    }

    /// <summary>AC-21: the first real upgrade, a slice 1 database with a thread and its events in it.</summary>
    [Fact]
    public async Task Tool_events_upgrade_a_slice_1_database_with_threads_in_it_and_take_the_copy_first()
    {
        await CreateSliceOneWithAThreadAsync();

        StoreOpenOutcome outcome = await _fixture.Create().OpenAsync(TestContext.Current.CancellationToken);

        outcome.ShouldBe(StoreOpenOutcome.Ready);
        Columns("event").ShouldContain("blob_ref");
        Columns("event").ShouldContain("ref_seq");
        Indexes().ShouldContain("event_by_ref");
        _fixture.Count("schema_version", "version = 2 AND script_sha256 = '" + MigrationScripts.ShippedSha256[2] + "'").ShouldBe(1);
        _fixture.Count("thread").ShouldBe(1);
        _fixture.Count("event", "seq = 1 AND payload_json = '{\"role\":\"user\",\"text\":\"kept\"}' AND blob_ref IS NULL AND ref_seq IS NULL").ShouldBe(1);
        File.Exists(_fixture.Options().PreMigrationCopy).ShouldBeTrue();
        Columns("event", _fixture.Options().PreMigrationCopy).ShouldNotContain("blob_ref");
    }

    /// <summary>AC-21: a failure in the same upgrade puts the slice 1 database back as it was.</summary>
    [Fact]
    public async Task A_failure_in_the_upgrade_from_slice_1_puts_the_slice_1_database_back()
    {
        await CreateSliceOneWithAThreadAsync();

        StoreOpenOutcome outcome = await _fixture.Create([.. MigrationScripts.Embedded, Fails]).OpenAsync(TestContext.Current.CancellationToken);

        outcome.ShouldBe(StoreOpenOutcome.MigrationFailedAndRestored);
        Columns("event").ShouldNotContain("blob_ref");
        _fixture.Count("schema_version").ShouldBe(1);
        _fixture.Count("event").ShouldBe(1);
    }

    [Fact]
    public void The_tool_events_script_is_the_second_and_its_hash_is_in_the_shipped_list()
    {
        MigrationScripts.Embedded[1].Name.ShouldBe("0002_tool_events");
        MigrationScripts.ShippedSha256[2].ShouldBe(MigrationScripts.Embedded[1].Sha256);
    }

    private async Task CreateSliceOneWithAThreadAsync()
    {
        await using SqliteThreadStore store = new(_fixture.Options([MigrationScripts.Embedded[0]]), _fixture.Time, Microsoft.Extensions.Logging.Abstractions.NullLogger<SqliteThreadStore>.Instance);
        await store.OpenAsync(TestContext.Current.CancellationToken);
        _fixture.InsertOldThread("t1");
        Execute("INSERT INTO event (thread_id, seq, step_execution_id, kind, ts, payload_json) VALUES ('t1', 1, NULL, 'message', 0, '{\"role\":\"user\",\"text\":\"kept\"}')");
    }

    private void Execute(string sql)
    {
        using SqliteConnection connection = new(new SqliteConnectionStringBuilder { DataSource = _fixture.DatabaseFile, Pooling = false }.ToString());
        connection.Open();
        using SqliteCommand command = connection.CreateCommand();

        // A test helper: the statement is a literal in this file.
        command.CommandText = sql; // nosemgrep: csharp-sqli
        command.ExecuteNonQuery();
    }

    private string[] Columns(string table, string? file = null) => Names("SELECT name FROM pragma_table_info('" + table + "') ORDER BY name", file);

    private string[] Indexes() => Names("SELECT name FROM sqlite_master WHERE type = 'index' ORDER BY name", file: null);

    private string[] Names(string sql, string? file)
    {
        using SqliteConnection connection = new(new SqliteConnectionStringBuilder { DataSource = file ?? _fixture.DatabaseFile, Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString());
        connection.Open();
        using SqliteCommand command = connection.CreateCommand();

        // A test helper: the statement is a literal in this file.
        command.CommandText = sql; // nosemgrep: csharp-sqli
        using SqliteDataReader reader = command.ExecuteReader();
        List<string> names = [];
        while (reader.Read())
        {
            names.Add(reader.GetString(0));
        }

        return [.. names];
    }

    private async Task CreateCurrentWithAThreadAsync()
    {
        await using SqliteThreadStore store = new(_fixture.Options(), _fixture.Time, Microsoft.Extensions.Logging.Abstractions.NullLogger<SqliteThreadStore>.Instance);
        await store.OpenAsync(TestContext.Current.CancellationToken);
        await store.WriteAsync(new WriteCommand([new InsertThread(_fixture.Thread("t1"))], Flush: true), TestContext.Current.CancellationToken);
    }

    private string[] Tables(string? file = null)
    {
        using SqliteConnection connection = new(new SqliteConnectionStringBuilder { DataSource = file ?? _fixture.DatabaseFile, Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString());
        connection.Open();
        using SqliteCommand command = connection.CreateCommand();
        command.CommandText = "SELECT name FROM sqlite_master WHERE type = 'table' ORDER BY name";
        using SqliteDataReader reader = command.ExecuteReader();
        List<string> names = [];
        while (reader.Read())
        {
            names.Add(reader.GetString(0));
        }

        return [.. names];
    }
}
