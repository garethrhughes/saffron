using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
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

    public SqliteThreadStore Create(IReadOnlyList<MigrationScript>? scripts = null, TimeProvider? time = null, ILogger<SqliteThreadStore>? logger = null)
    {
        SqliteThreadStore store = new(Options(scripts), time ?? Time, logger ?? NullLogger<SqliteThreadStore>.Instance);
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

    /// <summary>
    /// A thread as a version before 0016 wrote it, through a connection of the test's own. An <see cref="InsertThread"/> writes
    /// today's columns, which a database of the older scripts does not have (feature 0037).
    /// </summary>
    public void InsertOldThread(string id) => Execute(
        "INSERT INTO thread (id, project_id, title, state, state_reason, provider_id, model_alias, provider_session, created_at, updated_at) "
        + $"VALUES ('{id}', NULL, 'A thread', 'working', NULL, 'provider', 'model', NULL, {Time.GetUtcNow().ToUnixTimeMilliseconds()}, {Time.GetUtcNow().ToUnixTimeMilliseconds()})");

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

    /// <summary>A change made through a connection of the test's own, as a damaged or hand-edited database would be.</summary>
    public void Execute(string sql)
    {
        using SqliteConnection connection = new(new SqliteConnectionStringBuilder { DataSource = DatabaseFile, Pooling = false }.ToString());
        connection.Open();
        using SqliteCommand command = connection.CreateCommand();

        // A test helper: the statement is a literal in a test, run against a database the test made.
        command.CommandText = sql; // nosemgrep: csharp-sqli
        command.ExecuteNonQuery();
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
