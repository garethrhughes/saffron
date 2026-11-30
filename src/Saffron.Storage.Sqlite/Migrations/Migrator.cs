using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using Saffron.Core.Diagnostics;
using Saffron.Core.Storage;

namespace Saffron.Storage.Sqlite.Migrations;

/// <summary>
/// Brings the database to the newest script before the first read (feature brief 0001, section 3.4). The
/// rollback of a migration is the copy of the database taken before it (ADR 0014).
/// </summary>
internal static partial class Migrator
{
    private static readonly string[] SidecarSuffixes = ["-wal", "-shm"];

    public static StoreOpenOutcome Run(SqliteStoreOptions options, TimeProvider time, ILogger logger)
    {
        int newest = options.Scripts.Count == 0 ? 0 : options.Scripts[^1].Version;
        bool exists = File.Exists(options.DatabaseFile) && new FileInfo(options.DatabaseFile).Length > 0;
        if (!exists)
        {
            return Create(options, time, logger);
        }

        int current = ReadVersion(options.DatabaseFile);
        if (current > newest)
        {
            DatabaseIsNewer(logger, current, newest);
            return StoreOpenOutcome.DatabaseNewerThanApp;
        }

        if (current == newest)
        {
            // The first successful start after the one that migrated: the copy has done its job.
            File.Delete(options.PreMigrationCopy);
            Narrow(options.DatabaseFile);
            return StoreOpenOutcome.Ready;
        }

        return Upgrade(options, current, time, logger);
    }

    private static StoreOpenOutcome Create(SqliteStoreOptions options, TimeProvider time, ILogger logger)
    {
        PrivateFiles.EnsureFile(options.DatabaseFile);
        try
        {
            Apply(options, fromVersion: 0, time, logger);
            Narrow(options.DatabaseFile);
            return StoreOpenOutcome.Ready;
        }
        catch (SqliteException failure)
        {
            MigrationFailed(logger, failure.SqliteErrorCode, failure.SqliteExtendedErrorCode);
            DeleteDatabase(options.DatabaseFile);
            return StoreOpenOutcome.MigrationFailedAndRestored;
        }
    }

    private static StoreOpenOutcome Upgrade(SqliteStoreOptions options, int current, TimeProvider time, ILogger logger)
    {
        using (SqliteConnection connection = SqliteConnections.OpenWriter(options.DatabaseFile))
        {
            using SqliteCommand checkpoint = connection.CreateCommand();
            checkpoint.CommandText = "PRAGMA wal_checkpoint(TRUNCATE);";
            checkpoint.ExecuteNonQuery();
        }

        File.Copy(options.DatabaseFile, options.PreMigrationCopy, overwrite: true);
        PrivateFiles.Narrow(options.PreMigrationCopy);
        try
        {
            Apply(options, current, time, logger);
            Narrow(options.DatabaseFile);
            return StoreOpenOutcome.Ready;
        }
        catch (SqliteException failure)
        {
            MigrationFailed(logger, failure.SqliteErrorCode, failure.SqliteExtendedErrorCode);
            DeleteDatabase(options.DatabaseFile);
            File.Move(options.PreMigrationCopy, options.DatabaseFile);
            return StoreOpenOutcome.MigrationFailedAndRestored;
        }
    }

    /// <summary>Each pending script in its own transaction, with its <c>schema_version</c> row.</summary>
    private static void Apply(SqliteStoreOptions options, int fromVersion, TimeProvider time, ILogger logger)
    {
        using SqliteConnection connection = SqliteConnections.OpenWriter(options.DatabaseFile);
        foreach (MigrationScript script in options.Scripts)
        {
            if (script.Version <= fromVersion)
            {
                continue;
            }

            using SqliteTransaction transaction = connection.BeginTransaction();
            using (SqliteCommand apply = connection.CreateCommand())
            {
                apply.Transaction = transaction;
                apply.CommandText = script.Sql;
                apply.ExecuteNonQuery();
            }

            using (SqliteCommand record = connection.CreateCommand())
            {
                record.Transaction = transaction;
                record.CommandText = "INSERT INTO schema_version (version, applied_at, script_sha256) VALUES ($version, $at, $hash)";
                record.Parameters.AddWithValue("$version", script.Version);
                record.Parameters.AddWithValue("$at", time.GetUtcNow().ToUnixTimeMilliseconds());
                record.Parameters.AddWithValue("$hash", script.Sha256);
                record.ExecuteNonQuery();
            }

            transaction.Commit();
            MigrationApplied(logger, script.Version);
        }
    }

    /// <summary>Read-only, so a database from a newer app is not written to. No table means nothing was applied.</summary>
    private static int ReadVersion(string databaseFile)
    {
        using SqliteConnection connection = SqliteConnections.OpenReader(databaseFile);
        using SqliteCommand exists = connection.CreateCommand();
        exists.CommandText = "SELECT count(*) FROM sqlite_master WHERE type = 'table' AND name = 'schema_version'";
        if ((long)exists.ExecuteScalar()! == 0)
        {
            return 0;
        }

        using SqliteCommand version = connection.CreateCommand();
        version.CommandText = "SELECT coalesce(max(version), 0) FROM schema_version";
        return (int)(long)version.ExecuteScalar()!;
    }

    private static void Narrow(string databaseFile)
    {
        PrivateFiles.Narrow(databaseFile);
        foreach (string suffix in SidecarSuffixes)
        {
            PrivateFiles.Narrow(databaseFile + suffix);
        }
    }

    private static void DeleteDatabase(string databaseFile)
    {
        File.Delete(databaseFile);
        foreach (string suffix in SidecarSuffixes)
        {
            File.Delete(databaseFile + suffix);
        }
    }

    [LoggerMessage(EventId = 3000, Level = LogLevel.Information, Message = "Migration {Version} applied")]
    private static partial void MigrationApplied(ILogger logger, int version);

    [LoggerMessage(EventId = 3001, Level = LogLevel.Error, Message = "A migration failed with SQLite result {ResultCode} ({ExtendedResultCode}); the database from before it was put back")]
    private static partial void MigrationFailed(ILogger logger, int resultCode, int extendedResultCode);

    [LoggerMessage(EventId = 3002, Level = LogLevel.Error, Message = "The database is at version {DatabaseVersion}; this build knows up to {NewestVersion}. Nothing was written")]
    private static partial void DatabaseIsNewer(ILogger logger, int databaseVersion, int newestVersion);
}
