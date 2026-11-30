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
    private static readonly MigrationScript AddsATable = new(2, "0002_adds_a_table", "CREATE TABLE added (id INTEGER PRIMARY KEY) STRICT;");
    private static readonly MigrationScript Fails = new(2, "0002_fails", "CREATE TABLE added (id INTEGER PRIMARY KEY) STRICT; INSERT INTO no_such_table VALUES (1);");

    private readonly StoreFixture _fixture = new();

    public ValueTask DisposeAsync() => _fixture.DisposeAsync();

    [Fact]
    public async Task The_first_start_creates_the_database_from_the_scripts_and_takes_no_copy()
    {
        StoreOpenOutcome outcome = await _fixture.Create().OpenAsync(TestContext.Current.CancellationToken);

        outcome.ShouldBe(StoreOpenOutcome.Ready);
        Tables().ShouldBe(["draft", "event", "message_in_flight", "schema_version", "setting", "thread"]);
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
        await CreateVersionOneWithAThreadAsync();

        StoreOpenOutcome outcome = await _fixture.Create([.. MigrationScripts.Embedded, AddsATable]).OpenAsync(TestContext.Current.CancellationToken);

        outcome.ShouldBe(StoreOpenOutcome.Ready);
        Tables().ShouldContain("added");
        _fixture.Count("schema_version").ShouldBe(2);
        _fixture.Count("thread").ShouldBe(1);
        Tables(_fixture.Options().PreMigrationCopy).ShouldNotContain("added");
    }

    [Fact]
    public async Task The_copy_is_deleted_at_the_first_start_after_the_one_that_migrated()
    {
        await CreateVersionOneWithAThreadAsync();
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
        await CreateVersionOneWithAThreadAsync();

        StoreOpenOutcome outcome = await _fixture.Create([.. MigrationScripts.Embedded, Fails]).OpenAsync(TestContext.Current.CancellationToken);

        outcome.ShouldBe(StoreOpenOutcome.MigrationFailedAndRestored);
        Tables().ShouldNotContain("added");
        _fixture.Count("schema_version").ShouldBe(1);
        _fixture.Count("thread").ShouldBe(1);
    }

    [Fact]
    public async Task A_store_that_did_not_open_accepts_no_write()
    {
        await CreateVersionOneWithAThreadAsync();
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
    public async Task The_database_files_can_be_opened_only_by_their_owner()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        SqliteThreadStore store = await _fixture.OpenAsync();
        await store.WriteAsync(new WriteCommand([new InsertThread(_fixture.Thread("t1"))], Flush: true), TestContext.Current.CancellationToken);

        string[] files = [.. Directory.EnumerateFiles(_fixture.Directory).Order(StringComparer.Ordinal)];
        files.Select(Path.GetFileName).ShouldBe(["saffron.db", "saffron.db-shm", "saffron.db-wal"]);
        foreach (string file in files)
        {
            File.GetUnixFileMode(file).ShouldBe(PrivateFiles.FileMode, file);
        }
    }

    private async Task CreateVersionOneWithAThreadAsync()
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
