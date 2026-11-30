using Microsoft.Data.Sqlite;
using Shouldly;
using Xunit;

namespace Saffron.Storage.Sqlite.Tests;

/// <summary>
/// What the schema in feature brief 0001, section 3.2 needs from the SQLite the package brings: STRICT tables
/// (SQLite 3.37 or later), WITHOUT ROWID, and a write-ahead log on a real file.
/// </summary>
public sealed class BundledSqliteTests : IDisposable
{
    private const int SqliteConstraintErrorCode = 19;

    private readonly string _directory = Directory.CreateTempSubdirectory("saffron-sqlite-").FullName;

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        Directory.Delete(_directory, recursive: true);
    }

    [Fact]
    public async Task A_strict_table_refuses_a_value_of_the_wrong_type()
    {
        await using SqliteConnection connection = await OpenAsync();
        await using SqliteCommand create = connection.CreateCommand();
        create.CommandText = "CREATE TABLE event (thread_id TEXT NOT NULL, seq INTEGER NOT NULL, PRIMARY KEY (thread_id, seq)) STRICT, WITHOUT ROWID";
        await create.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
        await using SqliteCommand insert = connection.CreateCommand();
        insert.CommandText = "INSERT INTO event (thread_id, seq) VALUES ('t', 'not a number')";

        SqliteException refused = await Should.ThrowAsync<SqliteException>(() => insert.ExecuteNonQueryAsync(TestContext.Current.CancellationToken));

        refused.SqliteErrorCode.ShouldBe(SqliteConstraintErrorCode);
    }

    [Fact]
    public async Task A_database_file_can_be_put_in_write_ahead_log_mode()
    {
        await using SqliteConnection connection = await OpenAsync();
        await using SqliteCommand command = connection.CreateCommand();
        command.CommandText = "PRAGMA journal_mode=WAL";

        object? mode = await command.ExecuteScalarAsync(TestContext.Current.CancellationToken);

        mode.ShouldBe("wal");
    }

    private async Task<SqliteConnection> OpenAsync()
    {
        SqliteConnection connection = new(new SqliteConnectionStringBuilder { DataSource = Path.Combine(_directory, "probe.db") }.ToString());
        await connection.OpenAsync(TestContext.Current.CancellationToken);
        return connection;
    }
}
