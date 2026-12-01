using Saffron.Storage.Sqlite.Migrations;

namespace Saffron.Engine.Tests;

/// <summary>The scripts the engine tests make their database with: the ones the app is built with.</summary>
internal static class TestScripts
{
    public static IReadOnlyList<MigrationScript> All => MigrationScripts.Embedded;
}
