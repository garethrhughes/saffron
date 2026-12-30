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
    private readonly Lock _commitGate = new();
    private readonly List<(Func<bool> Met, TaskCompletionSource Done)> _commitWaiters = [];
    private DataFolderLock? _lock;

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

    /// <summary>How long an engine is given to stop when a test ends. A clean stop takes milliseconds.</summary>
    private static readonly TimeSpan StopLimit = TimeSpan.FromSeconds(15);

    static EngineFixture() => Patience.TestName ??= static () => Xunit.TestContext.Current.Test?.TestDisplayName;

    public TestAppPaths Paths { get; }

    public FakeProvider Provider { get; }

    public InMemorySecretStore Secrets { get; } = new();

    /// <summary>The hub in memory (feature 0003, section 8.3). Kept across restarts, as the app's one hub is not.</summary>
    public FakeBridgeHub Hub { get; } = new();

    /// <summary>The processes the engine sees; kept across restarts, as the machine's are.</summary>
    public FakeProcessInspector Processes { get; set; } = new();

    public RecordingNotifier Notifier { get; } = new();

    /// <summary>Git in memory (feature 0004, section 8.3); kept across restarts, as the user's repositories are.</summary>
    public FakeGitTool Git { get; } = new() { MakesFolders = true };

    public FakeFileIdentityReader Files { get; } = new();

    /// <summary>GitHub.com in memory (feature 0036); kept across restarts, as the host's pull requests are.</summary>
    public FakePullRequestHost PullRequestHost { get; } = new();

    /// <summary>The platform's link launcher in memory (feature 0036, AC-14).</summary>
    public FakeLinkOpener LinkOpener { get; } = new();

    /// <summary>What finds a project's commands (feature 0034); kept across restarts, as the project's files are.</summary>
    public FakeProjectCommandDetector CommandDetector { get; } = new();

    /// <summary>Where the engine says it has begun to wait (feature 0014); kept across restarts, so a test sets each once.</summary>
    public EngineSignals Signals { get; } = new();

    /// <summary>Saffron's real git in place of <see cref="Git"/>, for the integrated tests (feature 0005, section 14.1). Made with the engine's own log files.</summary>
    public Func<ILoggerFactory, Saffron.Core.Git.IGitTool>? RealGit { get; init; }

    /// <summary>Saffron's own detector, over <see cref="Files"/>, in place of <see cref="CommandDetector"/>.</summary>
    public bool RealCommandDetector { get; init; }

    /// <summary>Real file identities in place of <see cref="Files"/>, for the integrated tests.</summary>
    public IFileIdentityReader? RealFiles { get; init; }

    /// <summary>
    /// Whether the tests run inside Saffron's sandbox (feature 0023, AC-13): an engine on the real git or file identities
    /// is then refused with <see cref="Saffron.Testing.InSandbox.Message"/>. A test of the refusal sets it.
    /// </summary>
    public bool InSandbox { get; init; } = Saffron.Testing.InSandbox.Now;

    /// <summary>
    /// The bounds for snapshots and the diff (feature 0005); a test that needs a short budget sets it before the engine is
    /// made. A deletion's wait for the thread's gate is 3 s here, not the app's 30: in a sound engine the gate is free in
    /// milliseconds, and a break that keeps it held must not cost every deleting test half a minute (review R3).
    /// </summary>
    public Saffron.Core.Changes.ChangesOptions Changes { get; set; } = new() { DeletionGateWait = TimeSpan.FromSeconds(3) };

    /// <summary>How long a workflow's run step may run (feature 0016, section 6); a test of the timeout sets it short before the engine is made.</summary>
    public TimeSpan RunStepTimeout { get; set; } = Saffron.Core.Commands.CommandRunner.LongestTimeout;

    /// <summary>As <see cref="EngineOptions.CheckLookTimeout"/>.</summary>
    public TimeSpan CheckLookTimeout { get; set; } = TimeSpan.FromMinutes(1);

    /// <summary>
    /// Feature 0031, round 3 (B6): the programs the system's own folders hold, a fixed set so that no engine test depends on
    /// what the host has installed. A test that needs another sets it before the engine is made; null: the engine makes its own.
    /// </summary>
    public Saffron.Core.Permissions.SystemPrograms? Programs { get; set; } =
        new(() => [], FakeCommandSandbox.HostPlatform, path => FixedSystemPrograms.Contains(path, StringComparer.Ordinal));

    private static readonly string[] FixedSystemPrograms =
    [
        .. new[]
        {
            "grep", "egrep", "fgrep", "cat", "head", "tail", "wc", "ls", "stat", "pwd", "true", "echo", "file", "find", "sed", "sort", "uniq",
            "cut", "tr", "diff", "which", "timeout",
        }.Select(program => "/usr/bin/" + program),
    ];

    /// <summary>The home folder the engine is given; a test that needs a real one sets it before the engine is made.</summary>
    public string HomeDirectory { get; set; } = FakeProvider.HomeDirectory;

    /// <summary>Saffron's own read-only definitions root (feature 0016, section 9); null, as by default, gives the engine none.</summary>
    public string? SaffronRoot { get; set; }

    /// <summary>The engine is told no home folder at all (feature 0006, review M5).</summary>
    public bool NoHomeDirectory { get; set; }

    /// <summary>Where the engine runs commands (feature 0006): a plain child process, so the engine's part can be tested anywhere.</summary>
    public FakeCommandSandbox CommandSandbox { get; } = new();

    /// <summary>What the head says of AppArmor's user-namespace restriction when the sandbox reports namespaces off (R-056).</summary>
    public bool AppArmorRestricts { get; set; }

    /// <summary>Where runs with registry access get their proxy socket (feature 0025); null, the default, gives no run a proxy.</summary>
    public string? RegistrySocketFolder { get; set; }

    /// <summary>What makes the servers behind connections (feature 0039); null, the default, refuses every connection.</summary>
    public Func<Saffron.Core.Connections.ConnectionHost, Saffron.Core.Connections.IConnectionServers>? ConnectionServers { get; set; }

    /// <summary>Starts the user's shells (feature 0045), without a process; kept across restarts, as the machine is.</summary>
    public FakeShellHost ShellHost { get; } = new();

    public FakeShellTerminals ShellTerminals { get; } = new();

    /// <summary>Where the head says this build's AppArmor profile is (R-056).</summary>
    public const string ProfileFile = "/opt/saffron/apparmor/saffron-bwrap";

    /// <summary>The runtime's own login folder, which no project may be or be inside.</summary>
    public string RuntimeFolder => Path.Combine(HomeDirectory, ".runtime");

    public SaffronEngine Engine { get; private set; } = null!;

    public SqliteThreadStore Store { get; private set; } = null!;

    /// <summary>Lets a test stand between the engine and the store, to see what the engine queues.</summary>
    public Func<Saffron.Core.Storage.IThreadStore, Saffron.Core.Storage.IThreadStore>? WrapStore { get; set; }

    /// <summary>Lets a test stand between the engine and the YAML reader, to give it text no check foresaw.</summary>
    public Func<Saffron.Core.Definitions.IYamlReader, Saffron.Core.Definitions.IYamlReader>? WrapYaml { get; init; }

    /// <summary>What cuts a reply into blocks (feature 0041, AC-4), for a test of what happens when it throws.</summary>
    internal Func<Saffron.Core.Text.IBlockSplitter> NewSplitter { get; set; } = static () => new Saffron.Core.Text.BlockSplitter();

    public string LogDirectory => SaffronFileLogging.LogDirectory(new LoggingOptions(), Paths);

    /// <summary>Builds an engine on the fixture's folder without starting it.</summary>
    public SaffronEngine Create()
    {
        Saffron.Testing.InSandbox.Refuse(InSandbox && (RealGit is not null || RealFiles is not null));
        ILoggerFactory loggers = LoggerFactory.Create(builder => builder.AddSaffronFileLogging(new LoggingOptions { MinimumLevel = LogLevel.Debug }, Paths));
        Store = new SqliteThreadStore(new SqliteStoreOptions { DatabaseFile = Paths.DatabaseFile, Scripts = TestScripts.All }, Time, loggers.CreateLogger<SqliteThreadStore>())
        {
            BatchCommitted = _ => Committed(),
        };
        EngineOptions options = new(Paths, LogDirectory)
        {
            // The real lock, kept hold of here so that a test can let go of it the way a killed process does.
            AcquireLock = paths => _lock = DataFolderLock.TryAcquire(paths.DataDirectory),
            HomeDirectory = NoHomeDirectory ? null : HomeDirectory,
            SaffronRoot = SaffronRoot,
            Yaml = WrapYaml?.Invoke(new Saffron.Yaml.YamlDotNetReader()) ?? new Saffron.Yaml.YamlDotNetReader(),
            Git = RealGit?.Invoke(loggers) ?? Git,
            Files = RealFiles ?? Files,
            RuntimeFolders = [RuntimeFolder],
            BridgeHub = Hub,
            Processes = Processes,
            Notifier = Notifier,
            Changes = Changes,
            CommandSandbox = CommandSandbox,
            AppArmorRestrictsUserNamespaces = () => AppArmorRestricts,
            AppArmorProfileFile = ProfileFile,
            Signals = Signals,
            NewSplitter = () => NewSplitter(),
            RunStepTimeout = RunStepTimeout,
            CheckLookTimeout = CheckLookTimeout,
            RegistrySocketFolder = RegistrySocketFolder,
            Programs = Programs,
            CommandDetector = RealCommandDetector ? null : CommandDetector,
            PullRequestHosts = [PullRequestHost],
            LinkOpener = LinkOpener,
            ConnectionServers = ConnectionServers,
            ShellHost = ShellHost,
            ShellTerminals = ShellTerminals,
        };
        Engine = new SaffronEngine(options, WrapStore?.Invoke(Store) ?? Store, Provider, Secrets, Time, loggers);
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
        if (!await StopWithinLimitAsync(Engine))
        {
            throw StopRanOut();
        }

        await StartAsync();
    }

    /// <summary>
    /// A new launch without stopping the old engine: what the files look like after the process was killed. The
    /// old engine is not stopped and its store is not closed; only its lock on the data folder is let go of,
    /// which is what the operating system does for a process that has died. The start has a limit (issue #82): the fakes
    /// are kept, so a hold the old engine had not reached yet is taken by the new one, whose start would never end.
    /// </summary>
    public async Task<EngineStart> StartAfterAKillAsync()
    {
        _lock?.Dispose();
        TimeSpan limit = Patience.Limit;
        Task<EngineStart> starting = StartAsync();
        try
        {
            return await starting.WaitAsync(limit);
        }
        catch (TimeoutException) when (!starting.IsCompleted)
        {
            throw Patience.RanOut("the engine to start after a kill; a hold the test meant for the old engine may have been taken by the new one", limit);
        }
    }

    /// <summary>
    /// Feature 0034, AC-7: the user accepted the project's <c>.saffron/commands.yml</c> holding <paramref name="text"/>, as the
    /// card's Accept stores it, so a thread there starts without the card.
    /// </summary>
    public async Task AcceptCommandsFileAsync(string projectId, string text) =>
        await Store.WriteAsync(
            new Saffron.Core.Storage.WriteCommand(
                [new Saffron.Core.Storage.AcceptProjectCommandsFile(projectId, Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(text))))],
                Flush: true),
            CancellationToken.None);

    public async Task<ThreadId> StartThreadAsync(string text = "Hello")
    {
        StartThreadResult result = await Engine.Threads.StartAsync(new ScratchpadSource(), text, CancellationToken.None);
        return result is ThreadStarted started ? started.Id : throw new InvalidOperationException($"The thread was refused: {result}.");
    }

    /// <summary>A view of the thread whose waits return only when what it has seen is committed, so a test can read the database next.</summary>
    public ThreadView Observe(ThreadId thread, int newestItems = 200)
    {
        SqliteThreadStore store = Store;
        return new ThreadView(Engine.Threads, thread, newestItems, async () =>
        {
            try
            {
                await store.FlushAsync(CancellationToken.None);
            }
            catch (Exception closed) when (closed is System.Threading.Channels.ChannelClosedException or InvalidOperationException or Saffron.Core.Storage.StoreWriteException)
            {
                // The engine has stopped: everything it wrote was committed as it closed.
            }
        });
    }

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

        // A test helper: every statement is a literal in a test, read against a database the test made.
        command.CommandText = sql; // nosemgrep: csharp-sqli
        using SqliteDataReader reader = command.ExecuteReader();
        List<string> values = [];
        while (reader.Read())
        {
            values.Add(reader.IsDBNull(0) ? "<null>" : reader.GetValue(0).ToString()!);
        }

        return values;
    }

    /// <summary>
    /// Completes once <paramref name="met"/> holds of what the database holds: looked at now, then again each time the store
    /// commits a batch, never on a timer (feature 0014). For what the engine writes on its own, after the moment a test can
    /// wait on: a snapshot taken after a turn's end, rows a deletion removes. Fails after <see cref="Patience.Limit"/>,
    /// saying <paramref name="what"/> was waited for.
    /// </summary>
    public async Task CommittedAsync(Func<bool> met, string what)
    {
        TaskCompletionSource done = new(TaskCreationOptions.RunContinuationsAsynchronously);
        (Func<bool>, TaskCompletionSource) waiter = (met, done);
        lock (_commitGate)
        {
            _commitWaiters.Add(waiter);
        }

        // Looked at only once the waiter is listed, so a batch committed in between is not missed.
        try
        {
            if (met())
            {
                return;
            }

            TimeSpan limit = Patience.Limit;
            try
            {
                await done.Task.WaitAsync(limit);
            }
            catch (TimeoutException)
            {
                throw Patience.RanOut(what, limit);
            }
        }
        finally
        {
            lock (_commitGate)
            {
                _commitWaiters.Remove(waiter);
            }
        }
    }

    /// <summary>On the store's writer, after each commit: every waiter whose condition now holds is let go.</summary>
    private void Committed()
    {
        List<(Func<bool> Met, TaskCompletionSource Done)> waiters;
        lock (_commitGate)
        {
            waiters = [.. _commitWaiters];
        }

        foreach ((Func<bool> met, TaskCompletionSource done) in waiters)
        {
            try
            {
                if (met())
                {
                    done.TrySetResult();
                }
            }
#pragma warning disable CA1031 // Whatever the condition throws is the test's answer: it reaches the waiting test as itself, not as a timeout, and never the store's writer.
            catch (Exception failure)
#pragma warning restore CA1031
            {
                done.TrySetException(failure);
            }
        }
    }

    /// <summary>Changes the database behind the engine's back, as a test's own statement, while no engine has it open.</summary>
    public void Execute(string sql)
    {
        using SqliteConnection connection = new(new SqliteConnectionStringBuilder { DataSource = Paths.DatabaseFile, Pooling = false }.ToString());
        connection.Open();
        using SqliteCommand command = connection.CreateCommand();

        // A test helper: every statement is a literal in a test.
        command.CommandText = sql; // nosemgrep: csharp-sqli
        command.ExecuteNonQuery();
    }

    /// <summary>
    /// Feature 0034, AC-8: records that <c>command-finder</c> has run for <paramref name="projectId"/> under its marker files as
    /// they are, so a test about a project with no check is not about the step that would look for one. The project's
    /// commands are as detection left them; the next thread to start reads the mark.
    /// </summary>
    public async Task MarkCommandFinderRanAsync(string projectId)
    {
        Saffron.Core.Projects.StoredProjectCommands stored = await Store.ReadProjectCommandsAsync(projectId, CancellationToken.None);
        await Store.WriteAsync(
            new Saffron.Core.Storage.WriteCommand([new Saffron.Core.Storage.RecordCommandFinderRan(projectId, stored.State.Fingerprint ?? string.Empty)], Flush: true),
            CancellationToken.None);
    }

    /// <summary>Stops every engine and closes the log files, so what is on disk is everything that was written.</summary>
    public async Task CloseAsync()
    {
        // Corrections-log pattern 3, review R3 of slice 2d: a test that fails while it holds something the engine waits on
        // (a write, a capture, a tail nothing completes) must end red, never hang in its own clean-up.
        bool stuck = false;
        foreach ((SaffronEngine engine, ILoggerFactory loggers) in _engines)
        {
            stuck |= !await StopWithinLimitAsync(engine);
            loggers.Dispose();
        }

        _engines.Clear();
        if (stuck)
        {
            throw StopRanOut();
        }
    }

    /// <summary>
    /// Stops <paramref name="engine"/>; false when it did not stop within <see cref="StopLimit"/>. The stop runs on the
    /// thread pool, so an engine that never yields as it stops (re-review of 4a, item 2: a stop that went round a loop
    /// for ever on its caller's thread) is caught by the same limit as one that waits.
    /// </summary>
    private static async Task<bool> StopWithinLimitAsync(SaffronEngine engine)
    {
        using CancellationTokenSource limit = new(StopLimit);
        try
        {
            await Task.Run(() => engine.StopAsync(limit.Token), CancellationToken.None).WaitAsync(limit.Token);
            return true;
        }
        catch (OperationCanceledException)
        {
            return false;
        }
    }

    private static TimeoutException StopRanOut() =>
        new($"An engine did not stop within {StopLimit.TotalSeconds:0} s: a test left something held, or the engine waits on something nothing ends.");

    /// <summary>Every file under <paramref name="folder"/> whose bytes contain <paramref name="needle"/> as UTF-8.</summary>
    public static List<string> FilesContaining(string folder, string needle)
    {
        byte[] bytes = System.Text.Encoding.UTF8.GetBytes(needle);
        return [.. Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).Where(file => File.ReadAllBytes(file).AsSpan().IndexOf(bytes) >= 0).Select(file => Path.GetRelativePath(folder, file))];
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            await CloseAsync();
        }
        finally
        {
            Directory.Delete(Root, recursive: true);
        }
    }
}
