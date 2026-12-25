using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Saffron.Contracts.Common;
using Saffron.Contracts.Connections;
using Saffron.Contracts.Hosting;
using Saffron.Contracts.Threads;
using Saffron.Contracts.Workspace;
using Saffron.Core.Connections;
using Saffron.Core.Diagnostics;
using Saffron.Core.Hosting;
using Saffron.Core.Providers;
using Saffron.Engine.Testing;
using Saffron.Platform.Linux.Files;
using Saffron.Platform.Logging;
using Saffron.Storage.Sqlite;
using Saffron.Yaml;
using Shouldly;
using Xunit;

namespace Saffron.Mcp.Tests;

/// <summary>
/// The whole engine with the real sign-in, servers, database and log files, and the user's own connection <c>notes</c> to a web server that wants a sign-in
/// (feature 0043, AC-26). The browser is the test: it goes to the service's page and comes back to the port as one does. The keychain is in memory.
/// </summary>
internal sealed class SignInEngine : ISignInPageOpener, IAsyncDisposable
{
    public static readonly ConnectionRef Notes = ConnectionRef.User("notes");

    private readonly string _root = Directory.CreateTempSubdirectory("saffron-sign-in-engine-").FullName;
    private readonly ILoggerFactory _loggers;
    private readonly TestAppPaths _paths;
    private int _given;

    public SignInEngine()
    {
        _paths = new TestAppPaths(Path.Combine(_root, "data"));
        _loggers = LoggerFactory.Create(builder => builder.AddSaffronFileLogging(new LoggingOptions { MinimumLevel = LogLevel.Trace }, _paths).AddProvider(Log).SetMinimumLevel(LogLevel.Trace));
        Provider = new FakeProvider { TempRoot = Path.Combine(_root, "tmp") };
        Keychain.Put(Provider.CredentialKind.Key, "made-up-token");
        Func<WebAsked, Task> wants = Script.Answers["POST " + SignInScript.Server + "/mcp"];
        Script.Answers["POST " + SignInScript.Server + "/mcp"] = asked => Good.Contains(asked.Header("Authorization")) ? OnAllowed(asked) : wants(asked);
        Script.Answers["DELETE " + SignInScript.Server + "/mcp"] = asked => asked.AnswerAsync(200);
        Script.Answers["POST " + SignInScript.Service + "/token"] = asked => GiveAsync(asked);
    }

    public SignInScript Script { get; } = new();

    public LogLines Log { get; } = new();

    public FakeProvider Provider { get; }

    public InMemorySecretStore Keychain { get; } = new();

    /// <summary>What the keychain has but for the provider's token, which a thread needs.</summary>
    public int EntriesKept => Keychain.Count - 1;

    /// <summary>What Saffron gives anything as it closes is among what waits for the test.</summary>
    public ShiftableTimeProvider Time { get; } = new() { Shortest = ConnectionLimits.Quit };

    public SaffronEngine Engine { get; private set; } = null!;

    public McpConnectionServers Servers { get; private set; } = null!;

    /// <summary>The <c>Authorization</c> headers the server takes: that of the last access given, unless a test says otherwise.</summary>
    public ConcurrentBag<string?> Good { get; private set; } = [];

    /// <summary>Whether the server takes the accesses that are given from here on.</summary>
    public bool Takes { get; set; } = true;

    /// <summary>For how many seconds the service gives an access.</summary>
    public int Lasts { get; set; } = 3600;

    /// <summary>What a request with a good access is answered.</summary>
    public Func<WebAsked, Task> OnAllowed { get; set; } = asked => asked.Asks switch
    {
        "server/discover" => asked.AnswerAsync(404),
        "initialize" => asked.ResultAsync("""{"protocolVersion":"2025-06-18","capabilities":{"tools":{}},"serverInfo":{"name":"s","version":"1"}}"""),
        RequestLedger.ListMethod => asked.ResultAsync(WebScript.Tools),
        RequestLedger.CallMethod => asked.ResultAsync(WebScript.Done),
        _ => asked.AnswerAsync(202),
    };

    /// <summary>Done before the service gives anything.</summary>
    public Func<WebAsked, Task> BeforeGiven { get; set; } = _ => Task.CompletedTask;

    /// <summary>Each address the browser was opened with.</summary>
    public ConcurrentQueue<string> Opened { get; } = new();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public string DataFolder => _paths.DataDirectory;

    /// <summary>All the accesses of before are over.</summary>
    public void Expire() => Good = [];

    /// <summary>How often the server was contacted, and the service asked for tokens.</summary>
    public int Contacts => Script.Lines.Count(line => line == "POST " + SignInScript.Server + "/mcp");

    public int Asks(string kind) => Script.Asked.Count(asked => asked.Target == "/token" && asked.Form.Contains(("grant_type", kind)));

    private async Task GiveAsync(WebAsked asked)
    {
        await BeforeGiven(asked);
        int number = Interlocked.Increment(ref _given);
        if (Takes)
        {
            Good.Add($"Bearer access-canary-{number}");
        }

        await asked.JsonAsync($$"""{"access_token":"access-canary-{{number}}","token_type":"Bearer","expires_in":{{Lasts}},"refresh_token":"refresh-canary-{{number}}","id_token":"identity-canary"}""");
    }

    public async Task WriteAsync(string? address = null)
    {
        string file = Path.Combine(_root, AppIdentity.GlobalFolderName, ConnectionsFile.FileName);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        await File.WriteAllTextAsync(file + ".new", $"connections:\n  notes:\n    url: {address ?? Script.At(SignInScript.Server, "/mcp")}\n    agents: [assistant]\n    tools:\n      send: allow\n", Token);
        File.Move(file + ".new", file, overwrite: true);
    }

    public async Task StartAsync()
    {
        await WriteAsync();
        EngineOptions options = new(_paths, SaffronFileLogging.LogDirectory(new LoggingOptions(), _paths))
        {
            HomeDirectory = _root,
            Yaml = new YamlDotNetReader(),
            Files = new StatxFileIdentityReader(),
            SignInWeb = new SignInWeb(Time, _loggers.CreateLogger<SignInWeb>(), Script.Plumbing),
            SignInPages = this,
            ConnectionServers = host => Servers = new McpConnectionServers(host, new Dictionary<string, string>(), Script.Plumbing),
        };
        SqliteThreadStore store = new(new SqliteStoreOptions { DatabaseFile = _paths.DatabaseFile }, Time, _loggers.CreateLogger<SqliteThreadStore>());
        Engine = new SaffronEngine(options, store, Provider, Keychain, Time, _loggers);
        (await Engine.StartAsync(Token)).Outcome.ShouldBe(EngineStartOutcome.Ready);
    }

    /// <summary>What a turn is offered.</summary>
    public async Task<ConnectionOffer> OfferAsync() => (await Servers.OfferAsync([Notes], Token).WaitAsync(Patience.Limit, Token)).ShouldHaveSingleItem();

    public async Task<ConnectionCallResult> CallAsync(ConnectionOffer offer, CancellationToken? stop = null, Action? lastWord = null)
    {
        ConnectionTool tool = offer.Tools.ShouldHaveSingleItem(offer.Problem);
        return await Servers.CallAsync(Notes, tool.Tool, tool.Version, JsonElement.Parse("{}"), _ =>
        {
            lastWord?.Invoke();
            return Task.FromResult<string?>(null);
        }, _ => { }, stop ?? Token).WaitAsync(Patience.Limit, Token);
    }

    /// <summary>A thread whose agent calls <c>send</c>, to its end.</summary>
    /// <param name="before">Done once the turn has its tools, before the call.</param>
    public async Task<CommandReply> ThreadCallsAsync(Action before)
    {
        List<CommandReply> replies = [];
        Provider.Enqueue(new FakeTurn().Session().Host((_, _) =>
        {
            before();
            return Task.CompletedTask;
        }).CallConnection("c1", "notes__send", "{}", replies).Emit(new TurnCompleted()));
        ThreadId thread = (await Engine.Threads.StartAsync(new ScratchpadSource(), "Hello", Token)).ShouldBeOfType<ThreadStarted>().Id;
        await using ThreadView view = new(Engine.Threads, thread);
        await view.WaitForStateAsync(Contracts.Threads.ThreadState.Done);
        return replies.ShouldHaveSingleItem();
    }

    public async Task<ConnectionSignInRow> WhenAsync(Func<ConnectionSignInRow, bool> so) => (await RowAsync(row => row.SignIn is { } signIn && so(signIn))).SignIn!;

    /// <summary>The server that is started by itself once the user has signed in has said what it has, so nothing is on its way to it.</summary>
    public Task WhenRunningAsync() => RowAsync(row => row is { State: ConnectionRunState.Running, ToolsListed: true });

    private async Task<ConnectionRow> RowAsync(Func<ConnectionRow, bool> so)
    {
        await foreach (ConnectionsState state in Engine.Connections.ObserveAsync(Token))
        {
            ConnectionRow row = state.Groups[0].Connections.Single();
            if (so(row))
            {
                return row;
            }
        }

        throw new InvalidOperationException("The state ended.");
    }

    public async Task<ConnectionSignInQuestion> QuestionAsync()
    {
        (await Engine.ConnectionSignIn.StartAsync(Notes, Token)).ShouldBe(ConnectionChange.Done);
        ConnectionSignInRow row = await WhenAsync(row => row.Attempt is null or { Step: ConnectionSignInStep.Asking });
        return row.Attempt.ShouldNotBeNull(row.ProblemCode).Question.ShouldNotBeNull();
    }

    /// <summary>The server asks, the user signs in, and their browser comes back.</summary>
    public async Task<ConnectionSignInRow> SignInAsync()
    {
        ConnectionSignInQuestion question = await QuestionAsync();
        (await Engine.ConnectionSignIn.OpenBrowserAsync(Notes, question.Id, Token)).ShouldBe(ConnectionChange.Done);
        return await WhenAsync(row => row.Attempt is null);
    }

    public TaskCompletionSource BrowserOpened { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>False: the user leaves the page as it is.</summary>
    public bool ComesBack { get; set; } = true;

    public async Task<bool> OpenAsync(SecretText address, CancellationToken cancellationToken)
    {
        Opened.Enqueue(address.Reveal());
        BrowserOpened.TrySetResult();
        if (!ComesBack)
        {
            return true;
        }

        Dictionary<string, string> asked = QueryOf(address.Reveal());
        Uri back = new(asked["redirect_uri"]);
        using Socket browser = new(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        await browser.ConnectAsync(IPAddress.Loopback, back.Port, cancellationToken);
        await browser.SendAsync(Encoding.ASCII.GetBytes($"GET {back.AbsolutePath}?code=code-canary&state={asked["state"]} HTTP/1.1\r\nHost: 127.0.0.1:{back.Port}\r\n\r\n"), cancellationToken);
        byte[] page = new byte[4096];
        return await browser.ReceiveAsync(page, cancellationToken) > 0;
    }

    public static Dictionary<string, string> QueryOf(string address) =>
        new Uri(address).Query[1..].Split('&').Select(part => part.Split('=', 2)).ToDictionary(pair => pair[0], pair => WebUtility.UrlDecode(pair[1]));

    /// <summary>All that is on the disk once Saffron has ended.</summary>
    public async Task<string> LeftOnDiskAsync()
    {
        await Engine.DisposeAsync();
        _loggers.Dispose();
        return string.Concat(Directory.EnumerateFiles(_root, "*", SearchOption.AllDirectories).Select(file => File.ReadAllText(file, Encoding.Latin1)));
    }

    public async ValueTask DisposeAsync()
    {
        if (Engine is not null)
        {
            await Engine.DisposeAsync();
        }

        _loggers.Dispose();
        await Script.DisposeAsync();
        Directory.Delete(_root, recursive: true);
    }
}
