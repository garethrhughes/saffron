using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging.Abstractions;
using Saffron.Contracts.Threads;
using Saffron.Core.Storage;
using Saffron.Engine.Testing;
using Saffron.Storage.Sqlite.Migrations;
using ThreadState = Saffron.Contracts.Threads.ThreadState;

namespace Saffron.Storage.Sqlite.Tests;

/// <summary>A real SQLite file in a temp folder (ADR 0014), a clock moved by hand, and rows to write.</summary>
public sealed class StoreFixture : IAsyncDisposable
{
    private readonly List<SqliteThreadStore> _stores = [];

    public string Directory { get; } = System.IO.Directory.CreateTempSubdirectory("saffron-store-").FullName;

    public ManualTimeProvider Time { get; } = new();

    public string DatabaseFile => Path.Combine(Directory, "saffron.db");

    public SqliteStoreOptions Options(IReadOnlyList<MigrationScript>? scripts = null) => new() { DatabaseFile = DatabaseFile, Scripts = scripts ?? MigrationScripts.Embedded };

    /// <summary>
    /// The scripts the app is built with, then any still in <c>Migrations/Pending/</c> (feature 0005, step 0): a database
    /// made with these has the tables the newest store code reads. The same list as <see cref="MigrationScripts.Embedded"/>
    /// once nothing is pending.
    /// </summary>
    public static IReadOnlyList<MigrationScript> ScriptsWithPending { get; } =
    [
        .. MigrationScripts.Embedded,
        .. PendingMigrations.Scripts.Where(pending => pending.Version > MigrationScripts.Embedded[^1].Version).Select(pending => new MigrationScript(pending.Version, pending.Name, pending.Sql)),
    ];

    public SqliteThreadStore Create(IReadOnlyList<MigrationScript>? scripts = null, TimeProvider? time = null)
    {
        SqliteThreadStore store = new(Options(scripts), time ?? Time, NullLogger<SqliteThreadStore>.Instance);
        _stores.Add(store);
        return store;
    }

    public async Task<SqliteThreadStore> OpenAsync(TimeProvider? time = null)
    {
        SqliteThreadStore store = Create(time: time);
        StoreOpenOutcome outcome = await store.OpenAsync(CancellationToken.None);
        if (outcome != StoreOpenOutcome.Ready)
        {
            throw new InvalidOperationException($"The store did not open: {outcome}.");
        }

        return store;
    }

    public ThreadRecord Thread(string id, ThreadState state = ThreadState.Working) =>
        new(id, null, "A thread", state, ThreadStateReason.None, "provider", "model", null, Time.GetUtcNow(), Time.GetUtcNow());

    public StoredEvent Event(string threadId, long seq, string kind = "message", string payload = "{}") =>
        new(threadId, seq, "step", kind, Time.GetUtcNow(), payload);

    public InFlightMessage InFlight(string threadId, long seq, string text = "") =>
        new(threadId, seq, "step", "run", Time.GetUtcNow(), Time.GetUtcNow(), text);

    /// <summary>A count read through a connection of the test's own, so it sees only what is committed.</summary>
    public long Count(string table, string? where = null)
    {
        using SqliteConnection connection = new(new SqliteConnectionStringBuilder { DataSource = DatabaseFile, Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString());
        connection.Open();
        using SqliteCommand command = connection.CreateCommand();

        // A test helper: the table and the condition are literals in a test, read against a database the test made.
        command.CommandText = $"SELECT count(*) FROM {table}" + (where is null ? string.Empty : " WHERE " + where); // nosemgrep: csharp-sqli
        return (long)command.ExecuteScalar()!;
    }

    public async ValueTask DisposeAsync()
    {
        foreach (SqliteThreadStore store in _stores)
        {
            await store.DisposeAsync();
        }

        System.IO.Directory.Delete(Directory, recursive: true);
    }
}
