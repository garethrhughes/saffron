using Saffron.Core.Storage;
using Saffron.Storage.Sqlite.Migrations;
using Shouldly;
using Xunit;

namespace Saffron.Storage.Sqlite.Tests;

/// <summary>Feature 0012, section 4: an import record names the kind of source, and for a Git address its folder and commit.</summary>
public sealed class ImportSourceMigrationTests : IAsyncDisposable
{
    private readonly StoreFixture _fixture = new();

    public ValueTask DisposeAsync() => _fixture.DisposeAsync();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public void The_script_is_the_eighth_and_its_hash_is_in_the_shipped_list()
    {
        MigrationScripts.Embedded[7].Name.ShouldBe("0008_import_source");
        MigrationScripts.ShippedSha256[8].ShouldBe(MigrationScripts.Embedded[7].Sha256);
    }

    [Fact]
    public async Task A_record_written_before_reads_back_as_a_folder()
    {
        await using (SqliteThreadStore old = _fixture.Create([.. MigrationScripts.Embedded.Take(7)]))
        {
            (await old.OpenAsync(Token)).ShouldBe(StoreOpenOutcome.Ready);
        }

        using (Microsoft.Data.Sqlite.SqliteConnection connection = new(new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder { DataSource = _fixture.DatabaseFile, Pooling = false }.ToString()))
        {
            connection.Open();
            using Microsoft.Data.Sqlite.SqliteCommand command = connection.CreateCommand();
            command.CommandText = "INSERT INTO definition_import (target, kind, source, source_hash, written_hash, rewritten, imported_at) VALUES ('/r/skills/a', 'skill', '/src/a', 'h', 'w', 0, 1)";
            command.ExecuteNonQuery();
        }

        SqliteThreadStore store = _fixture.Create();
        (await store.OpenAsync(Token)).ShouldBe(StoreOpenOutcome.Ready);

        ImportOriginRecord origin = (await store.ReadImportOriginsAsync("/r/", Token)).Single();
        origin.SourceKind.ShouldBe(ImportSourceKind.Folder);
        origin.SourceCommit.ShouldBeNull();
        origin.SourceFolder.ShouldBeNull();
    }

    [Fact]
    public async Task A_Git_source_reads_back_with_its_folder_and_commit()
    {
        SqliteThreadStore store = await _fixture.OpenAsync();
        ImportOriginRecord written = new("/r/skills/a", "skill", "https://github.com/o/r", "h", "w", false, DateTimeOffset.FromUnixTimeMilliseconds(5), ImportSourceKind.Git, "0123456789abcdef0123456789abcdef01234567", "skills/a");

        await store.WriteAsync(new WriteCommand([new SetImportOrigin(written)], Flush: true), Token);

        (await store.ReadImportOriginsAsync("/r/", Token)).Single().ShouldBe(written);
    }
}
