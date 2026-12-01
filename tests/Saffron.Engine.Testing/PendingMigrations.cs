using System.Globalization;
using System.Reflection;
using System.Text;

namespace Saffron.Engine.Testing;

/// <summary>A numbered script the app is not built with yet: <c>NNNN_name.sql</c> under the store's <c>Migrations/Pending/</c>.</summary>
public sealed record PendingMigration(int Version, string Name, string Sql);

/// <summary>
/// The scripts in <c>src/Saffron.Storage.Sqlite/Migrations/Pending/</c>, built into this assembly so the test fixtures can
/// make a database that already has their tables (feature 0005, section 15, step 0): the engine and the store code are
/// written against a table before the script ships. Empty once every script has moved up and shipped; nothing here or
/// in a fixture needs changing when one does.
/// </summary>
public static class PendingMigrations
{
    private const string Prefix = "pending/";
    private const string Extension = ".sql";
    private const int VersionDigits = 4;

    public static IReadOnlyList<PendingMigration> Scripts { get; } = Load();

    private static List<PendingMigration> Load()
    {
        Assembly assembly = typeof(PendingMigrations).Assembly;
        List<PendingMigration> scripts = [];
        foreach (string resource in assembly.GetManifestResourceNames())
        {
            if (!resource.StartsWith(Prefix, StringComparison.Ordinal) || !resource.EndsWith(Extension, StringComparison.Ordinal))
            {
                continue;
            }

            string name = resource[Prefix.Length..^Extension.Length];
            using Stream stream = assembly.GetManifestResourceStream(resource)!;
            using StreamReader reader = new(stream, Encoding.UTF8);
            scripts.Add(new PendingMigration(int.Parse(name.AsSpan(0, VersionDigits), NumberStyles.None, CultureInfo.InvariantCulture), name, reader.ReadToEnd()));
        }

        scripts.Sort((left, right) => left.Version.CompareTo(right.Version));
        return scripts;
    }
}
