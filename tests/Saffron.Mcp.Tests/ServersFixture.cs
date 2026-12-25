using System.Collections.Concurrent;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Saffron.Contracts.Common;
using Saffron.Contracts.Connections;
using Saffron.Contracts.Hosting;
using Saffron.Core.Connections;
using Saffron.Core.Diagnostics;
using Saffron.Core.Providers;
using Saffron.Core.Secrets;
using Saffron.Engine.Testing;
using Saffron.Platform.Linux.Files;
using Saffron.Platform.Linux.Processes;
using Saffron.Platform.Logging;
using Saffron.Testing;
using Saffron.Yaml;
using Shouldly;
using Xunit;

namespace Saffron.Mcp.Tests;

/// <summary>
/// The real servers over a home folder and a data folder of the test's own, with the test server in <c>Servers/server.py</c> behind the
/// connection <c>notes</c>. The server's processes carry the folder's name on their command line, so what a failing test left is ended.
/// </summary>
internal sealed class ServersFixture : IAsyncDisposable
{
    public const string Id = "notes";

    private const string Python = "/usr/bin/python3";

    private readonly string _root = Directory.CreateTempSubdirectory("saffron-mcp-").FullName;
    private readonly ConcurrentDictionary<(string Id, string Tool), string> _versions = new();
    private readonly ILoggerFactory _loggers;
    private McpConnectionServers? _servers;
    private TaskCompletionSource? _whenOpened;

    public ServersFixture()
    {
        Home = Path.Combine(_root, "home");
        Signals = Path.Combine(_root, "signals");
        Directory.CreateDirectory(Path.Combine(Home, AppIdentity.GlobalFolderName));
        Directory.CreateDirectory(Signals);
        Paths = new TestAppPaths(Path.Combine(_root, "data"));
        _loggers = LoggerFactory.Create(builder => builder.AddSaffronFileLogging(new LoggingOptions { MinimumLevel = LogLevel.Debug }, Paths).AddProvider(Log).SetMinimumLevel(LogLevel.Trace));
    }

    public string Home { get; }

    /// <summary>Where the pipes between the test and the server are.</summary>
    public string Signals { get; }

    public TestAppPaths Paths { get; }

    public FakeMarks Marks { get; } = new();

    /// <summary>The values as the connections' store has them, with nothing said of a keychain.</summary>
    public FakeValues Values { get; } = new();

    public LogLines Log { get; } = new();

    public TimeProvider Time { get; set; } = TimeProvider.System;

    public IProcessInspector Processes { get; set; } = new ProcFsProcessInspector();

    public Dictionary<string, string> Environment { get; } = new() { ["PATH"] = "/usr/bin:/bin", ["HOME"] = "/home/someone" };

    /// <summary>What web servers are reached with. As the app has it, but for the user's own proxy.</summary>
    public WebPlumbing Plumbing { get; set; } = WebPlumbing.OfSystem with { ProxyFor = _ => null };

    /// <summary>In place of <see cref="Environment"/>, when set.</summary>
    public IReadOnlyDictionary<string, string>? EnvironmentAsRead { get; set; }

    /// <summary>The projects, worktree root and Scratchpad root of the moment.</summary>
    public List<string> AgentFolderPaths { get; } = [];

    public AgentFolders Agents => field ??= new AgentFolders(() => [.. AgentFolderPaths]);

    /// <summary>The projects' connections, as their files and the user's answers have them.</summary>
    public FakeProjects Projects { get; } = new();

    public McpConnectionServers Servers => _servers ??= new McpConnectionServers(
        new ConnectionHost(new ConnectionFiles(new ConnectionsStore(new YamlDotNetReader(), Home, Agents, Open), Projects), Values, Agents, new StatxFileIdentityReader().OpenRegularFile, Marks, Processes, Paths, Time, _loggers), EnvironmentAsRead ?? Environment, Plumbing);

    public string File => Path.Combine(Home, AppIdentity.GlobalFolderName, ConnectionsFile.FileName);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>
    /// Completes once Saffron has opened the connections file for a read after this call. From then on that read is of the file as it was,
    /// as <see cref="WriteAsync"/> puts another in its place.
    /// </summary>
    public Task OpenedAsync()
    {
        TaskCompletionSource opened = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Interlocked.Exchange(ref _whenOpened, opened);
        return opened.Task.WaitAsync(Patience.Limit, Token);
    }

    private FileOpening Open(string root, string relative)
    {
        FileOpening opening = new StatxFileIdentityReader().OpenRegularFile(root, relative);
        Interlocked.Exchange(ref _whenOpened, null)?.TrySetResult();
        return opening;
    }

    /// <summary>One connection over the test server, given <paramref name="words"/>.</summary>
    public string Connection(string id, params string[] words) => Entry(id, Python, ["-I", Path.Combine(AppContext.BaseDirectory, "Servers", "server.py"), Signals, .. words]);

    public static string Entry(string id, string command, params string[] arguments) =>
        $"  {id}:\n    command: {JsonSerializer.Serialize(command)}\n    args: [{string.Join(", ", arguments.Select(argument => JsonSerializer.Serialize(argument)))}]\n";

    /// <summary>A connection that is a web server.</summary>
    public static string Web(string id, string address, params string[] headers) => $"  {id}:\n    url: {JsonSerializer.Serialize(address)}\n    headers: [{string.Join(", ", headers)}]\n";

    /// <summary>Writes the file in one step, as an editor that saves safely does.</summary>
    public async Task WriteAsync(params string[] entries)
    {
        string next = Path.Combine(_root, "next.yml");
        await System.IO.File.WriteAllTextAsync(next, "connections:\n" + string.Concat(entries), Token);
        System.IO.File.Move(next, File, overwrite: true);
    }

    /// <summary>The connection <see cref="Id"/> with a server given <paramref name="words"/>, and its first offer.</summary>
    public async Task<ConnectionOffer> StartAsync(params string[] words)
    {
        await WriteAsync(Connection(Id, words));
        return await OfferAsync();
    }

    public async Task<ConnectionOffer> OfferAsync(string id = Id)
    {
        ConnectionOffer offer = (await Servers.OfferAsync([ConnectionRef.User(id)], Token).WaitAsync(Patience.Limit, Token)).ShouldHaveSingleItem();
        foreach (ConnectionTool tool in offer.Tools)
        {
            _versions[(id, tool.Tool)] = tool.Version;
        }

        return offer;
    }

    /// <summary>The version the tool was last offered under; for one that never was, a text that is no version.</summary>
    public string VersionOf(string tool, string id = Id) => _versions.GetValueOrDefault((id, tool), "never offered");

    public Task<ConnectionCallResult> CallAsync(string tool, string input = "{}", CancellationToken? cancellation = null, string id = Id, string? version = null, Func<CancellationToken, Task<string?>>? refusal = null, Action<ConnectionCallResult>? outcome = null)
    {
        using JsonDocument document = JsonDocument.Parse(input);
        return Servers.CallAsync(ConnectionRef.User(id), tool, version ?? VersionOf(tool, id), document.RootElement.Clone(), refusal ?? (_ => Task.FromResult<string?>(null)), outcome ?? (_ => { }), cancellation ?? Token).WaitAsync(Patience.Limit, Token);
    }

    public async Task<string> AnswerAsync(string tool, string input = "{}", string id = Id) =>
        (await CallAsync(tool, input, id: id)).ShouldBeOfType<ConnectionAnswer>().Text;

    public async Task<JsonElement> FactsAsync(string id = Id)
    {
        using JsonDocument facts = JsonDocument.Parse(await AnswerAsync("facts", id: id));
        return facts.RootElement.Clone();
    }

    /// <summary>Completes once <paramref name="connection"/>'s server stands as <paramref name="so"/> says, and gives that. Asked at each change, so never on time.</summary>
    public async Task<ConnectionServerStatus> StandsAsync(Func<ConnectionServerStatus, bool> so, string id = Id)
    {
        SemaphoreSlim changed = new(0);
        void Tell() => changed.Release();
        Servers.Changed += Tell;
        try
        {
            while (true)
            {
                if (Servers.Statuses.FirstOrDefault(status => status.Definition.Id == id) is ConnectionServerStatus now && so(now))
                {
                    return now;
                }

                (await changed.WaitAsync(Patience.Limit, Token)).ShouldBeTrue("the server never stood so");
            }
        }
        finally
        {
            Servers.Changed -= Tell;
        }
    }

    /// <summary>The running server's process, to wait for the end of.</summary>
    public async Task<ProcessExitHandle> WatchServerAsync(string id = Id) =>
        ProcessExit.Watch((await FactsAsync(id)).GetProperty("pid").GetInt32()).ShouldNotBeNull();

    /// <summary>Makes a pipe the server signals through or waits on; before the server starts, or before the call that uses it.</summary>
    public string Pipe(string name)
    {
        string path = Path.Combine(Signals, name);
        NamedPipe.Make(path);
        return path;
    }

    /// <summary>What is in Saffron's own log files, closed first so that all of it is there.</summary>
    public string LogFiles()
    {
        _loggers.Dispose();
        return string.Concat(Directory.EnumerateFiles(SaffronFileLogging.LogDirectory(new LoggingOptions(), Paths)).Select(System.IO.File.ReadAllText));
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            if (_servers is not null)
            {
                await _servers.DisposeAsync().AsTask().WaitAsync(Patience.Limit, CancellationToken.None);
            }
        }
        finally
        {
            ProcessExit.KillTagged(Signals);
            _loggers.Dispose();
            Directory.Delete(_root, recursive: true);
        }
    }
}

/// <summary>Values by name, for every connection alike.</summary>
internal sealed class FakeValues : IConnectionValues
{
    public ConcurrentDictionary<string, string> There { get; } = new();

    /// <summary>What each start said of a prompt.</summary>
    public ConcurrentQueue<SecretPrompt> Prompts { get; } = new();

    /// <summary>Done for each start once its values are read, before it goes on.</summary>
    public Func<Task>? AfterRead { get; set; }

    public async Task<ConnectionValuesRead> ReadAsync(ConnectionDefinition connection, SecretPrompt prompt, CancellationToken cancellationToken)
    {
        Prompts.Enqueue(prompt);
        Dictionary<string, SecretText> values = [];
        foreach (string name in connection.ValueNames)
        {
            if (There.TryGetValue(name, out string? value))
            {
                values[name] = new SecretText(value);
            }
        }

        if (AfterRead is Func<Task> after)
        {
            await after().ConfigureAwait(false);
        }

        return values.Count == connection.ValueNames.Count ? new ConnectionValuesRead(values, null) : new ConnectionValuesRead(new Dictionary<string, SecretText>(), ConnectionCodes.NeedsValues);
    }
}

/// <summary>The record for the start-up sweep, kept in memory; it can refuse.</summary>
internal sealed class FakeMarks : IConnectionProcessMarks
{
    private readonly ConcurrentDictionary<RunId, ProcessMark> _there = new();
    private TaskCompletionSource? _whenNone;

    public ConcurrentQueue<ProcessMark> Noted { get; } = new();

    public IReadOnlyCollection<ProcessMark> There => [.. _there.Values];

    public Exception? Refusal { get; set; }

    /// <summary>Done as a server's record is about to go, which is the last of its end.</summary>
    public Func<Task>? BeforeForgotten { get; set; }

    public ValueTask NoteAsync(ProcessMark mark, CancellationToken cancellationToken)
    {
        Noted.Enqueue(mark);
        if (Refusal is not null)
        {
            return ValueTask.FromException(Refusal);
        }

        _there[mark.Run] = mark;
        return ValueTask.CompletedTask;
    }

    public async ValueTask ForgetAsync(RunId run)
    {
        if (BeforeForgotten is Func<Task> before)
        {
            await before().ConfigureAwait(false);
        }

        _there.TryRemove(run, out _);
        if (_there.IsEmpty)
        {
            Interlocked.Exchange(ref _whenNone, null)?.TrySetResult();
        }
    }

    /// <summary>
    /// Completes once no server is on record. Saffron sees a server's end after the kernel does, so only from here on is an offer sure to
    /// start another and not to be told that this one ended.
    /// </summary>
    public Task NoneAsync()
    {
        TaskCompletionSource none = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Interlocked.Exchange(ref _whenNone, none);
        if (_there.IsEmpty)
        {
            none.TrySetResult();
        }

        return none.Task.WaitAsync(Patience.Limit, TestContext.Current.CancellationToken);
    }
}

/// <summary>Every line logged under any category, with its exception, as a sink that keeps everything would.</summary>
internal sealed class LogLines : ILoggerProvider, ILogger
{
    private readonly ConcurrentQueue<string> _lines = new();

    public string All => string.Join('\n', _lines);

    public ILogger CreateLogger(string categoryName) => this;

    public IDisposable? BeginScope<TState>(TState state)
        where TState : notnull => null;

    public bool IsEnabled(LogLevel logLevel) => true;

    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
        _lines.Enqueue($"{eventId.Id} {formatter(state, exception)} {exception}");

    public void Dispose()
    {
    }
}
