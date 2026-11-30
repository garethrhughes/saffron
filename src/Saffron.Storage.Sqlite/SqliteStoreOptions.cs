using Saffron.Storage.Sqlite.Migrations;

namespace Saffron.Storage.Sqlite;

/// <summary>Where the database is and which scripts make it. The numbers are the plan's (feature brief 0001, section 3.3).</summary>
public sealed record SqliteStoreOptions
{
    public const string PreMigrationSuffix = ".pre-migration";

    public required string DatabaseFile { get; init; }

    public IReadOnlyList<MigrationScript> Scripts { get; init; } = MigrationScripts.Embedded;

    /// <summary>A batch commits at most this long after its oldest command arrived.</summary>
    public TimeSpan BatchWindow { get; init; } = TimeSpan.FromMilliseconds(50);

    /// <summary>Commands waiting for the writer; a producer waits when it is full.</summary>
    public int QueueCapacity { get; init; } = 4096;

    public string PreMigrationCopy => DatabaseFile + PreMigrationSuffix;
}
