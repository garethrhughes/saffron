using Microsoft.Data.Sqlite;

namespace Saffron.Storage.Sqlite;

/// <summary>Opens connections with the pragmas every connection carries (feature brief 0001, section 3.3).</summary>
internal static class SqliteConnections
{
    /// <summary>How long a connection waits for a lock another one holds.</summary>
    public const string WaitForLocks = "PRAGMA busy_timeout=5000;";

    public const string DoNotWaitForLocks = "PRAGMA busy_timeout=0;";

    // secure_delete is not in the plan's list: without it a deleted thread's text stays readable in the file's
    // free pages, and deleting a thread has to remove it (feature brief 0001, section 3.5 and manual check M4).
    private const string WriterPragmas = "PRAGMA journal_mode=WAL; PRAGMA synchronous=NORMAL; PRAGMA foreign_keys=ON; PRAGMA secure_delete=ON; " + WaitForLocks;

    // A read-only connection cannot set the journal mode; the mode is a property of the file, set by the writer.
    private const string ReaderPragmas = "PRAGMA foreign_keys=ON; " + WaitForLocks;

    public static SqliteConnection OpenWriter(string databaseFile) => Open(databaseFile, SqliteOpenMode.ReadWriteCreate, WriterPragmas);

    public static SqliteConnection OpenReader(string databaseFile) => Open(databaseFile, SqliteOpenMode.ReadOnly, ReaderPragmas);

    private static SqliteConnection Open(string databaseFile, SqliteOpenMode mode, string pragmas)
    {
        // Not pooled: a connection that is closed has let go of the file, which the migration copy relies on.
        SqliteConnection connection = new(new SqliteConnectionStringBuilder { DataSource = databaseFile, Mode = mode, Pooling = false }.ToString());
        try
        {
            connection.Open();
            using SqliteCommand command = connection.CreateCommand();
            // One of the constants above.
            command.CommandText = pragmas; // nosemgrep: csharp-sqli
            command.ExecuteNonQuery();
            return connection;
        }
        catch
        {
            connection.Dispose();
            throw;
        }
    }
}
