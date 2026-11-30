using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using Saffron.Contracts.Hosting;
using Saffron.Contracts.Threads;
using Saffron.Core.Diagnostics;
using Saffron.Core.Hosting;
using Saffron.Engine.Testing;
using Saffron.Platform.Logging;
using Saffron.Storage.Sqlite;

namespace Saffron.Engine.Tests;

/// <summary>
/// The engine as a head composes it, in a temp folder: a real SQLite file, the real log files, the fake
/// provider and a keychain in memory that already holds a seeded token.
/// </summary>
public sealed class EngineFixture : IAsyncDisposable
{
    /// <summary>A value that looks like nothing else in the test, so finding it anywhere is a leak.</summary>
    public const string SeededToken = "seeded-token-7f3a9c41d2e84b6f";

    private readonly List<(SaffronEngine Engine, ILoggerFactory Loggers)> _engines = [];

    public EngineFixture(TimeProvider? time = null)
    {
        Time = time ?? TimeProvider.System;
        Root = Directory.CreateTempSubdirectory("saffron-engine-").FullName;
        Paths = new TestAppPaths(Path.Combine(Root, "data"));
        Provider = new FakeProvider { TempRoot = Path.Combine(Root, "tmp") };
        Secrets.Put(Provider.CredentialKind.Key, SeededToken);
    }

    public string Root { get; }

    public TimeProvider Time { get; }

    public TestAppPaths Paths { get; }

    public FakeProvider Provider { get; }

    public InMemorySecretStore Secrets { get; } = new();

    public SaffronEngine Engine { get; private set; } = null!;

    public SqliteThreadStore Store { get; private set; } = null!;

    /// <summary>Lets a test stand between the engine and the store, to see what the engine queues.</summary>
    public Func<Saffron.Core.Storage.IThreadStore, Saffron.Core.Storage.IThreadStore>? WrapStore { get; init; }

    public string LogDirectory => SaffronFileLogging.LogDirectory(new LoggingOptions(), Paths);

    /// <summary>Builds an engine on the fixture's folder without starting it.</summary>
    public SaffronEngine Create()
    {
        ILoggerFactory loggers = LoggerFactory.Create(builder => builder.AddSaffronFileLogging(new LoggingOptions { MinimumLevel = LogLevel.Debug }, Paths));
        Store = new SqliteThreadStore(new SqliteStoreOptions { DatabaseFile = Paths.DatabaseFile }, Time, loggers.CreateLogger<SqliteThreadStore>());
        Engine = new SaffronEngine(new EngineOptions(Paths, LogDirectory), WrapStore?.Invoke(Store) ?? Store, Provider, Secrets, Time, loggers);
        _engines.Add((Engine, loggers));
        return Engine;
    }

    public async Task<EngineStart> StartAsync()
    {
        EngineStart start = await Create().StartAsync(CancellationToken.None);
        if (start.Outcome != EngineStartOutcome.Ready)
        {
            throw new InvalidOperationException($"The engine did not start: {start.Outcome}.");
        }

        return start;
    }

    /// <summary>A clean quit and a new launch on the same files.</summary>
    public async Task RestartAsync()
    {
        await Engine.StopAsync(CancellationToken.None);
        await StartAsync();
    }

    /// <summary>A new launch without stopping the old engine: what the files look like after the process was killed.</summary>
    public Task<EngineStart> StartAfterAKillAsync() => StartAsync();

    public async Task<ThreadId> StartThreadAsync(string text = "Hello")
    {
        StartThreadResult result = await Engine.Threads.StartAsync(new ScratchpadSource(), text, CancellationToken.None);
        return result is ThreadStarted started ? started.Id : throw new InvalidOperationException($"The thread was refused: {result}.");
    }

    public ThreadView Observe(ThreadId thread, int newestItems = 200) => new(Engine.Threads, thread, newestItems);

    /// <summary>Starts a thread and waits for its turn to end in <paramref name="state"/>.</summary>
    public async Task<ThreadId> RunThreadAsync(string text = "Hello", ThreadState state = ThreadState.Done)
    {
        ThreadId thread = await StartThreadAsync(text);
        await using ThreadView view = Observe(thread);
        await view.WaitForStateAsync(state);
        return thread;
    }

    /// <summary>Rows of a table, read through a connection of the test's own.</summary>
    public List<string> Column(string sql)
    {
        using SqliteConnection connection = new(new SqliteConnectionStringBuilder { DataSource = Paths.DatabaseFile, Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString());
        connection.Open();
        using SqliteCommand command = connection.CreateCommand();
        command.CommandText = sql;
        using SqliteDataReader reader = command.ExecuteReader();
        List<string> values = [];
        while (reader.Read())
        {
            values.Add(reader.IsDBNull(0) ? "<null>" : reader.GetValue(0).ToString()!);
        }

        return values;
    }

    /// <summary>Stops every engine and closes the log files, so what is on disk is everything that was written.</summary>
    public async Task CloseAsync()
    {
        foreach ((SaffronEngine engine, ILoggerFactory loggers) in _engines)
        {
            await engine.StopAsync(CancellationToken.None);
            loggers.Dispose();
        }

        _engines.Clear();
    }

    /// <summary>Every file under <paramref name="folder"/> whose bytes contain <paramref name="needle"/> as UTF-8.</summary>
    public static List<string> FilesContaining(string folder, string needle)
    {
        byte[] bytes = System.Text.Encoding.UTF8.GetBytes(needle);
        return [.. Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).Where(file => File.ReadAllBytes(file).AsSpan().IndexOf(bytes) >= 0).Select(file => Path.GetRelativePath(folder, file))];
    }

    public async ValueTask DisposeAsync()
    {
        await CloseAsync();
        Directory.Delete(Root, recursive: true);
    }
}
