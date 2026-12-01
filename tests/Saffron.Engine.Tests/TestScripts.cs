using Saffron.Engine.Testing;
using Saffron.Storage.Sqlite.Migrations;

namespace Saffron.Engine.Tests;

/// <summary>
/// The scripts the engine tests make their database with: the ones the app is built with, then any still in the store's
/// <c>Migrations/Pending/</c> (feature 0005, section 15, step 0), so the engine can be built against a table before its
/// script ships. The same list as <see cref="MigrationScripts.Embedded"/> once nothing is pending.
/// </summary>
internal static class TestScripts
{
    public static IReadOnlyList<MigrationScript> All { get; } =
    [
        .. MigrationScripts.Embedded,
        .. PendingMigrations.Scripts.Where(pending => pending.Version > MigrationScripts.Embedded[^1].Version).Select(pending => new MigrationScript(pending.Version, pending.Name, pending.Sql)),
    ];
}
