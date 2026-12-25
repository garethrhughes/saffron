using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Saffron.Contracts.Common;
using Saffron.Contracts.Connections;
using Saffron.Contracts.Hosting;
using Saffron.Contracts.Workspace;
using Saffron.Core.Connections;
using Saffron.Core.Hosting;
using Saffron.Core.Projects;
using Saffron.Core.Secrets;
using Saffron.Core.Storage;
using Saffron.Engine.Testing;
using Saffron.Storage.Sqlite;
using Saffron.Yaml;
using Shouldly;
using Xunit;

namespace Saffron.Core.Tests.Connections;

/// <summary>The engine's side of signing in, on a database and files of the test's own, with the network, the port and the browser the test's too (feature 0043).</summary>
internal sealed class SignInFixture : IAsyncDisposable
{
    public const string Address = "https://notes.test/mcp";
    public static readonly ConnectionRef Notes = ConnectionRef.User("notes");
    public static readonly SignInChallenge Asks = new("https://notes.test/.well-known/oauth-protected-resource", [], WantsMore: false);

    private readonly string _root = Directory.CreateTempSubdirectory("saffron-sign-in-").FullName;
    private readonly EngineLifecycle _lifecycle = new();
    private SqliteThreadStore _database = null!;
    private ConnectionsStore _users = null!;

    public FakeSignInWeb Web { get; } = new();

    public InMemorySecretStore Keychain { get; } = new();

    public FakeConnectionServers Servers { get; } = new();

    public ManualTimeProvider Time { get; } = new();

    public LinesOf Log { get; } = new();

    public InterceptingStore Store { get; private set; } = null!;

    public SignIns Kept { get; private set; } = null!;

    public SeenConnectionTools Tools { get; private set; } = null!;

    public ConnectionsPage Page { get; private set; } = null!;

    public ProjectConnections ProjectFiles { get; private set; } = null!;

    public ConnectionFiles Files { get; private set; } = null!;

    public ProjectService Projects { get; private set; } = null!;

    /// <summary>An agent can write the user's own connections file.</summary>
    public bool AgentsWrite { get; set; }

    /// <summary>The project's stored id, once <see cref="AddProjectAsync"/> was called.</summary>
    public string Project { get; private set; } = string.Empty;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private string FilePath => Path.Combine(_root, AppIdentity.GlobalFolderName, ConnectionsFile.FileName);

    private string ProjectFile => Path.Combine(_root, "work", "site", AppIdentity.ProjectFolderName, ConnectionsFile.FileName);

    /// <summary>For a page of a test that has nothing to do with it.</summary>
    public static SignIns Unused(ISecretStore keychain, IThreadStore store) =>
        new(keychain, store, new UnavailableSignInWeb(), (_, _) => Task.FromResult<(ConnectionDefinition?, bool)>((null, true)), TimeProvider.System, NullLogger<SignIns>.Instance);

    public static string FileOf(string address = Address, string more = "") => $"connections:\n  notes:\n    url: {address}\n{more}";

    public static async Task<SignInFixture> OpenAsync(string? file = null)
    {
        SignInFixture made = new();
        Directory.CreateDirectory(Path.GetDirectoryName(made.FilePath)!);
        await made.WriteAsync(file ?? FileOf());
        made._database = new SqliteThreadStore(new SqliteStoreOptions { DatabaseFile = Path.Combine(made._root, "saffron.db") }, TimeProvider.System, NullLogger<SqliteThreadStore>.Instance);
        await made._database.OpenAsync(Token);
        made.Store = new InterceptingStore(made._database);
        made._lifecycle.MarkReady();
        await made.BeginAsync();
        return made;
    }

    /// <summary>All of it anew on the same database and keychain, as Saffron's next start.</summary>
    public async Task BeginAsync()
    {
        FakeGitTool git = new();
        (Projects, ProjectFiles) = ProjectsFixture.Make(Store, _root, git);
        await Projects.LoadAsync(Token);
        await ProjectFiles.LoadAsync(await new ConnectionsStore(new YamlDotNetReader(), _root, new AgentFolders(() => [])).ReadAsync(Token), Token);
        AgentFolders agents = new(() => AgentsWrite ? [_root] : []);
        _users = new ConnectionsStore(new YamlDotNetReader(), _root, agents);
        Files = new ConnectionFiles(_users, ProjectFiles, Time);
        Kept = new SignIns(Keychain, Store, Web, (connection, token) => SignIns.CurrentAsync(Files, connection, token), Time, Log.Of<SignIns>());
        (await Kept.LoadAsync(Token)).ShouldBe(0);
        Tools = new SeenConnectionTools(Store, TimeProvider.System);
        Page = new ConnectionsPage(new ConnectionsPageParts
        {
            Definitions = _users,
            Files = Files,
            ProjectFiles = ProjectFiles,
            Projects = Projects,
            Git = git,
            Servers = Servers,
            Values = new ConnectionValues(Keychain, Store, TimeProvider.System),
            SignIns = Kept,
            SignInWeb = Web,
            SignInPages = Web,
            Time = Time,
            SignInLogger = Log.Of<SignInAttempts>(),
            Agents = agents,
            Tools = Tools,
            Forget = async (gone, token) =>
            {
                await Tools.ForgetAsync(gone, token);
                return true;
            },
            Yaml = new YamlDotNetReader(),
            OpenRegular = null,
            HomeDirectory = _root,
            Lifecycle = _lifecycle,
            Logger = Log.Of<ConnectionSettingsService>(),
        });
    }

    public async ValueTask DisposeAsync()
    {
        await Kept.SettledAsync();
        await _database.DisposeAsync();
        Directory.Delete(_root, recursive: true);
    }

    public Task WriteAsync(string file) => PutAsync(FilePath, file);

    /// <summary>At once, so that nobody reads half of it.</summary>
    private static async Task PutAsync(string path, string text)
    {
        await File.WriteAllTextAsync(path + ".new", text, Token);
        File.Move(path + ".new", path, overwrite: true);
    }

    /// <summary>Everything Saffron has on disk, as text.</summary>
    public async Task<string> OnDiskAsync()
    {
        await Store.FlushAsync(Token);
        return string.Join('\n', Directory.EnumerateFiles(_root, "*", SearchOption.AllDirectories).Select(file =>
        {
            using FileStream open = new(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using StreamReader reader = new(open, System.Text.Encoding.Latin1);
            return reader.ReadToEnd();
        }));
    }

    /// <summary>A project whose file has the connection too, accepted.</summary>
    public async Task<ConnectionRef> AddProjectAsync(string? file = null)
    {
        string folder = Path.Combine(_root, "work", "site");
        Directory.CreateDirectory(folder);
        Project = (await Projects.AddAsync(folder, Token)).ShouldBeOfType<ProjectAdded>().ProjectId;
        await WriteProjectAsync(file ?? FileOf());
        await AcceptAsync();
        return new ConnectionRef(Project, "notes");
    }

    public async Task WriteProjectAsync(string file)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(ProjectFile)!);
        await PutAsync(ProjectFile, file);
    }

    public async Task AcceptAsync() => (await Page.Answers.AcceptAsync(Project, (await ProjectFiles.ReadFileAsync(Project, Token)).Digest, Token)).ShouldBe(ConnectionChange.Done);

    public async Task<ConnectionDefinition> DefinitionAsync(ConnectionRef? connection = null) =>
        (await SignIns.CurrentAsync(Files, connection ?? Notes, Token)).Now.ShouldNotBeNull();

    public async Task<string> VersionAsync() => (await _users.ReadAsync(Token)).Version;

    public async Task<ConnectionsState> StateAsync()
    {
        await using IAsyncEnumerator<ConnectionsState> states = Page.Settings.ObserveAsync(Token).GetAsyncEnumerator(Token);
        (await states.MoveNextAsync()).ShouldBeTrue();
        return states.Current;
    }

    public static ConnectionSignInRow RowIn(ConnectionsState state, ConnectionRef? connection = null) =>
        state.Groups.SelectMany(group => group.Connections).Single(row => row.Ref == (connection ?? Notes)).SignIn.ShouldNotBeNull();

    public async Task<ConnectionSignInRow> RowAsync(ConnectionRef? connection = null) => RowIn(await StateAsync(), connection);

    /// <summary>The row once it is <paramref name="so"/>: each change is told, so none is missed.</summary>
    public async Task<ConnectionSignInRow> WhenAsync(Func<ConnectionSignInRow, bool> so, ConnectionRef? connection = null)
    {
        await foreach (ConnectionsState state in Page.Settings.ObserveAsync(Token))
        {
            if (RowIn(state, connection) is ConnectionSignInRow row && so(row))
            {
                return row;
            }
        }

        throw new InvalidOperationException("The state ended.");
    }

    /// <summary>The server asks for a sign-in, as an agent's turn finds out.</summary>
    public async Task AskedAsync(ConnectionRef? connection = null, SignInChallenge? challenge = null) =>
        (await Kept.RefusedAsync(await DefinitionAsync(connection), null, isForbidden: false, challenge ?? Asks, Token)).ShouldBe(ConnectionCodes.WantsSignIn);

    /// <summary>Up to the question.</summary>
    public async Task<ConnectionSignInQuestion> QuestionAsync(ConnectionRef? connection = null)
    {
        (await Page.SignIn.StartAsync(connection ?? Notes, Token)).ShouldBe(ConnectionChange.Done);
        ConnectionSignInRow row = await WhenAsync(row => row.Attempt is null or { Step: ConnectionSignInStep.Asking }, connection);
        return row.Attempt.ShouldNotBeNull(row.ProblemCode).Question.ShouldNotBeNull();
    }

    /// <summary>The user's presses and their browser, to the end.</summary>
    public async Task<ConnectionSignInRow> SignInAsync(ConnectionRef? connection = null)
    {
        ConnectionSignInQuestion question = await QuestionAsync(connection);
        Web.Answer = new TaskCompletionSource<SignInAnswer>(TaskCreationOptions.RunContinuationsAsynchronously);
        Web.Answer.SetResult(new SignInAnswer(new SecretText("code"), null));
        (await Page.SignIn.OpenBrowserAsync(connection ?? Notes, question.Id, Token)).ShouldBe(ConnectionChange.Done);
        return await WhenAsync(row => row.Attempt is null, connection);
    }

    /// <summary>What a request would be sent with now; null for nothing.</summary>
    public async Task<ConnectionToken?> SentAsync(ConnectionRef? connection = null)
    {
        ConnectionTokenRead read = await Kept.ReadAsync(await DefinitionAsync(connection), SecretPrompt.Never, Token);
        return read.Token;
    }

    public string? InKeychain(ConnectionRef? connection = null) => Keychain.Peek(SignIns.KeyOf(connection ?? Notes));

    /// <summary>What was logged, whoever did.</summary>
    internal sealed class LinesOf
    {
        private readonly System.Collections.Concurrent.ConcurrentQueue<string> _all = new();

        public string All => string.Join('\n', _all);

        public ILogger<T> Of<T>() => new Logger<T>(this);

        private sealed class Logger<T>(LinesOf lines) : ILogger<T>
        {
            public IDisposable? BeginScope<TState>(TState state)
                where TState : notnull => null;

            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) => lines._all.Enqueue($"{eventId.Id} {formatter(state, exception)}{exception}");
        }
    }
}
