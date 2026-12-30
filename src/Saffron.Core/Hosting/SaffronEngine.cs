using Microsoft.Extensions.Logging;
using Saffron.Contracts.Changes;
using Saffron.Contracts.Hosting;
using Saffron.Contracts.Providers;
using Saffron.Contracts.Threads;
using Saffron.Contracts.Workspace;
using Saffron.Core.Bridge;
using Saffron.Core.Diagnostics;
using Saffron.Core.Notifications;
using Saffron.Core.Providers;
using Saffron.Core.Secrets;
using Saffron.Core.Storage;
using Saffron.Core.Threads;
using Saffron.Core.Workspace;

namespace Saffron.Core.Hosting;

/// <param name="LogDirectory">Handed back on start, so a start-up error page can say where the log is.</param>
public sealed record EngineOptions(IAppPaths Paths, string LogDirectory)
{
    /// <summary>Takes the lock that keeps a second engine off the same data folder; null when it is held. Replaced only by tests, which need to let go of it the way a killed process does.</summary>
    public Func<IAppPaths, IDisposable?> AcquireLock { get; init; } = static paths => DataFolderLock.TryAcquire(paths.DataDirectory);

    /// <summary>The user's home folder, shown as <c>~</c> in the paths on the Providers card (feature 0002, section 2.6). Given by the head: Core reads no environment. Null shows paths whole.</summary>
    public string? HomeDirectory { get; init; }

    /// <summary>
    /// Saffron's own read-only definitions root (feature 0016, section 9; ADR 0058, point 9): the shipped agents and workflows,
    /// listed after home. The heads give <see cref="InstalledSaffronRoot"/>; null (tests, unless they set one) lists none.
    /// </summary>
    public string? SaffronRoot { get; init; }

    /// <summary>Where the build puts the shipped definitions: <c>defaults/</c> beside the app, copied from Saffron.Core.</summary>
    public static string InstalledSaffronRoot => Path.Combine(AppContext.BaseDirectory, "defaults");

    /// <summary>
    /// Where every agent command runs (feature 0006; ADR 0038): the platform's sandbox, registered by the head. Null where
    /// there is none (macOS and Windows while commands are paused there): every command is then refused by a fixed rule.
    /// </summary>
    public Commands.ICommandSandbox? CommandSandbox { get; init; }

    /// <summary>
    /// Whether AppArmor restricts unprivileged user namespaces on this computer (Ubuntu 24.04's
    /// <c>kernel.apparmor_restrict_unprivileged_userns</c>), asked when the sandbox reports namespaces off: only then does
    /// Saffron's AppArmor profile fix it, and the user is told so once (R-056). Given by the head; none: never.
    /// </summary>
    public Func<bool>? AppArmorRestrictsUserNamespaces { get; init; }

    /// <summary>Saffron's AppArmor profile for bwrap as this build ships it, for the notice's commands (R-056); null when none.</summary>
    public string? AppArmorProfileFile { get; init; }

    /// <summary>
    /// The in-app hub the runtime's bridge reaches (feature 0003, section 2.4). Given by the head. None: every run it would
    /// open is refused, so a turn with tools fails closed.
    /// </summary>
    public IBridgeHub? BridgeHub { get; init; }

    /// <summary>Facts about processes and the kills the process tree needs (section 2.5). None: nothing can be inspected or swept.</summary>
    public IProcessInspector? Processes { get; init; }

    /// <summary>The system notification for a thread that waits for the user (section 6.5). None: nothing is sent.</summary>
    public IUserNotifier? Notifier { get; init; }

    /// <summary>Saffron's own git (feature 0004, section 3). None: every project is My checkout only.</summary>
    public Git.IGitTool? Git { get; init; }

    /// <summary>
    /// Folders a project may not be or be inside (feature 0004, section 2.2, TooBroad): the runtime's own login folder. Given by
    /// the head from the adapter, so no vendor name is written in Core.
    /// </summary>
    public IReadOnlyList<string> RuntimeFolders { get; init; } = [];

    /// <summary>File identities for projects (feature 0004, section 2.2). None: no folder can be opened as a project.</summary>
    public IFileIdentityReader? Files { get; init; }

    /// <summary>The bounds for snapshots and the diff (feature 0005, sections 6.1 and 8.3). Checked when the engine is made.</summary>
    public Changes.ChangesOptions Changes { get; init; } = new();

    /// <summary>Reads agent and skill files' front matter (feature 0007, section 2). The heads give <c>Saffron.Yaml</c>'s reader.</summary>
    public Definitions.IYamlReader? Yaml { get; init; }

    /// <summary>What cuts a reply into blocks (feature 0041, AC-4). The heads keep the default; a test of what happens when it throws gives its own.</summary>
    internal Func<Text.IBlockSplitter> NewSplitter { get; init; } = static () => new Text.BlockSplitter();

    /// <summary>Where the engine says it has begun to wait, for tests (feature 0014). The heads give none.</summary>
    public EngineSignals Signals { get; init; } = new();

    /// <summary>
    /// How long a workflow's <c>run</c> step may run before it is killed and ends as timed out (feature 0016, section 6; ADR 0058):
    /// the longest time any command may have, 10 minutes, since a build or a test run outlasts an agent command's 2. The heads
    /// keep the default; a test of the timeout sets it short.
    /// </summary>
    public TimeSpan RunStepTimeout { get; init; } = Commands.CommandRunner.LongestTimeout;

    /// <summary>How long a check may look for a repository's projects in the thread's folder, to say what it doesn't cover (feature 0051, AC-20). The heads keep the default.</summary>
    public TimeSpan CheckLookTimeout { get; init; } = Projects.ProjectService.StartLimit;

    /// <summary>
    /// Feature 0025, AC-2: the private folder each command run's registry proxy socket is made in, the hub's own (0700, never shown
    /// to a command). Given by the head; null: no command can reach a registry.
    /// </summary>
    public string? RegistrySocketFolder { get; init; }

    /// <summary>How the registry proxy resolves names and connects (feature 0025, AC-4). The system's, unless a test gives another.</summary>
    public Commands.Registry.IRegistryNetwork RegistryNetwork { get; init; } = new Commands.Registry.SystemRegistryNetwork();

    /// <summary>
    /// Feature 0031, round 3 (B6): which programs the system's own folders hold, for the thread allowances. The host's
    /// (<see cref="Permissions.SystemPrograms"/> over the user's toolchain folders) unless a test gives a fixed set.
    /// </summary>
    public Permissions.SystemPrograms? Programs { get; init; }

    /// <summary>
    /// Finds a project's commands from its marker files (feature 0034, ADR 0074 points 1 to 4). Null, as the heads leave it, gives
    /// Saffron's own detector over <see cref="Files"/>; a test gives a fake.
    /// </summary>
    public Projects.IProjectCommandDetector? CommandDetector { get; init; }

    /// <summary>Starts the user's own shells (feature 0045): the Linux head's. Null, as the other heads leave it, gives none.</summary>
    public Saffron.Core.Shells.IShellHost? ShellHost { get; init; }

    /// <summary>Makes a shell's terminal (feature 0045): the Linux head's, from <c>Saffron.Terminal</c>. Null: no shells.</summary>
    public Saffron.Core.Shells.IShellTerminals? ShellTerminals { get; init; }

    /// <summary>The hosts Saffron opens pull requests on (feature 0036, AC-1): the head composes GitHub.com's. None: no PR switch is offered.</summary>
    public IReadOnlyList<PullRequests.IPullRequestHost> PullRequestHosts { get; init; } = [];

    /// <summary>Opens a pull request's link in the user's browser (feature 0036, AC-14); null: links are not opened.</summary>
    public PullRequests.ILinkOpener? LinkOpener { get; init; }

    /// <summary>What a sign-in to a web server asks of the network, and the port its answer comes to (feature 0043); null: nobody signs in.</summary>
    public Connections.ISignInWeb? SignInWeb { get; init; }

    /// <summary>Opens the page of a sign-in in the user's browser (feature 0043, AC-10); null: none is opened.</summary>
    public Connections.ISignInPageOpener? SignInPages { get; init; }

    /// <summary>
    /// Makes the servers behind the user's connections (feature 0039; ADR 0083). Given by the Linux head; null, as the other heads leave
    /// it, refuses every connection. The engine ends them when it stops.
    /// </summary>
    public Func<Connections.ConnectionHost, Connections.IConnectionServers>? ConnectionServers { get; init; }
}

/// <summary>No identity can be read: every folder is refused as a project.</summary>
internal sealed class NoFileIdentityReader : IFileIdentityReader
{
    public bool IsSupported => false;

    public uint CurrentUserId => uint.MaxValue;

    public FileIdentity? Read(string path) => null;

    public FileLookup Lookup(string path) => new(null, IsAbsent: false);

    public bool IsPrivateGroup(uint groupId) => false;

    public FileOpening OpenRegularFile(string root, string relative) => FileOpening.Refused(FileOpenRefusal.NotRegular);

    public FileOpening OpenWithoutLinks(string root, string relative) => FileOpening.Refused(FileOpenRefusal.NotRegular);
}

/// <summary>The hub when the head gives none: every run is refused, so nothing is decided and a turn with tools fails closed.</summary>
internal sealed class RefusingBridgeHub : IBridgeHub
{
    public BridgeRun Open(Providers.RunId run, IBridgeHandler handler, IReadOnlyList<Providers.OfferedTool>? tools = null) => throw new InvalidOperationException("No bridge hub is available on this platform.");
}

/// <summary>No process can be inspected: every check that needs one refuses, and the sweep kills nothing.</summary>
internal sealed class NoProcessInspector : IProcessInspector
{
    public bool IsSupported => false;

    public string? BootId => null;

    public ProcessFacts? Read(int pid) => null;

    public Stream? OpenImage(int pid) => null;

    public IReadOnlyList<string>? MappedFiles(int pid) => null;

    public IReadOnlyList<string>? EnvironmentNames(int pid) => null;

    public IReadOnlyList<int> InSession(int sessionId, uint userId) => [];

    public IReadOnlyList<ProcessFacts> Descendants(int pid) => [];

    public void KillGroup(int groupId)
    {
    }

    public void Kill(int pid)
    {
    }
}

/// <summary>Sends nothing: the in-app card and diamond remain.</summary>
internal sealed class SilentNotifier : IUserNotifier
{
    public void Send(ThreadId thread, string notificationId, NotificationKind kind, string? title)
    {
    }

    public bool Remind(ThreadId thread, string notificationId, string? title) => true;

    public void Close()
    {
    }

    public void Withdraw(ThreadId thread, string notificationId)
    {
    }
}

/// <summary>
/// The engine behind the four Saffron.Contracts services (feature brief 0001, section 2.1), built from a store,
/// one provider and a secret store. A head makes one, registers its four members, and calls
/// <see cref="StartAsync"/> before the first frame. Nothing here knows a window, a vendor or a keychain API.
/// </summary>
public sealed partial class SaffronEngine : IEngineHost, IAsyncDisposable
{
    private readonly EngineOptions _options;
    private readonly IThreadStore _store;
    private readonly EngineLifecycle _lifecycle = new();
    private readonly ProviderSettingsService _settings;
    private readonly CheckerModels _checkerModels;
    private readonly ThreadEngine _threads;
    private readonly WorkspaceService _workspace;
    private readonly Projects.ProjectService _projects;
    private readonly Git.IGitTool _git;
    private readonly Changes.ChangesService _changes;
    private readonly MachineNotices _notices;
    private readonly Commands.ToolchainSettingsService _toolchains;
    private readonly Commands.Registry.RegistrySettingsService _registries;
    private readonly RunSettingsService _runSettings;
    private readonly Projects.ProjectSettingsService _projectSettings;
    private readonly Saffron.Core.Shells.UserShells _shells;
    private readonly WindowSizesService _windowSizes;

    /// <summary>Where runs get their proxy sockets; null without a socket folder (feature 0025).</summary>
    private readonly Commands.Registry.RegistryRoutes? _registryRoutes;
    private readonly Commits.ReviewRuleService _reviewRules;
    private readonly Connections.IConnectionServers _connections;
    private readonly Connections.ConnectionsStore _connectionsFile;
    private readonly Connections.ProjectConnections _projectConnections;
    private readonly Connections.SignIns _signIns;
    private readonly Connections.ConnectionValues _connectionValues;
    private readonly Connections.ConnectionsPage _connectionsPage;
    private readonly ILogger<SaffronEngine> _logger;
    private Task _catchUp = Task.CompletedTask;
    private IDisposable? _lock;
    private int _started;
    private int _stopped;

    public SaffronEngine(EngineOptions options, IThreadStore store, IProvider provider, ISecretStore secrets, TimeProvider time, ILoggerFactory loggers)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(provider);
        ArgumentNullException.ThrowIfNull(secrets);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(loggers);
        _options = options;
        _store = store;
        _logger = loggers.CreateLogger<SaffronEngine>();
        ISecretStore logged = new LoggingSecretStore(secrets, loggers.CreateLogger<LoggingSecretStore>());
        ThreadCatalog catalog = new();
        _git = options.Git ?? new Git.UnavailableGitTool();
        _settings = new ProviderSettingsService(provider, logged, store, _lifecycle, time, options.HomeDirectory, _git, loggers.CreateLogger<ProviderSettingsService>())
        {
            Signals = options.Signals,
        };
        _settings.Checker = _checkerModels = new CheckerModels(provider, store, _settings, time);
        BlobStore blobs = new(options.Paths, loggers.CreateLogger<BlobStore>());
        IFileIdentityReader files = options.Files ?? new NoFileIdentityReader();
        Projects.IProjectCommandDetector detector = options.CommandDetector ?? new Projects.ProjectCommandDetector(files, _git);
        _projects = new Projects.ProjectService(
            store, options.Paths, files, _git, catalog, options.HomeDirectory, options.RuntimeFolders, time, detector,
            loggers.CreateLogger<Projects.ProjectService>())
        {
            Signals = options.Signals,
        };
        options.Changes.Validate();
        _notices = new MachineNotices(store, time, options.AppArmorRestrictsUserNamespaces, options.AppArmorProfileFile, loggers.CreateLogger<MachineNotices>());
        Changes.SnapshotRecorder recorder = new(_git, time, options.Changes, options.Paths.SnapshotRoot, loggers.CreateLogger<Changes.SnapshotRecorder>());
        // Infosec F-2: the folders commands can write, never bound read-only into every command: each project, the worktrees, the Scratchpad.
        Projects.ProjectService projects = _projects;
        _toolchains = new Commands.ToolchainSettingsService(
            store, options.CommandSandbox, options.HomeDirectory, options.Paths.DataDirectory, options.RuntimeFolders,
            () => [.. projects.All().Select(project => project.Path), options.Paths.WorktreeRoot, options.Paths.ScratchRoot], time);
        _registries = new Commands.Registry.RegistrySettingsService(store, time);
        _runSettings = new RunSettingsService(store, time);
        _windowSizes = new WindowSizesService(store, time);
        Definitions.IYamlReader yaml = options.Yaml ?? new NoYamlReader();
        _reviewRules = new Commits.ReviewRuleService(store, projectId => projects.Find(projectId)?.Path, yaml, projects.RegularFileOpener, time);
        Connections.AgentFolders agentFolders = new(() => [.. projects.All().Select(project => project.Path), options.Paths.WorktreeRoot, options.Paths.ScratchRoot]);
        projects.ProjectListed += agentFolders.TellChanged;
        Connections.ConnectionsStore connections = _connectionsFile = new(yaml, options.HomeDirectory, agentFolders, projects.RegularFileOpener);
        _projectConnections = new(yaml, store, projects, options.HomeDirectory, time);
        Connections.ConnectionFiles connectionFiles = new(connections, _projectConnections, time);
        _connectionValues = new Connections.ConnectionValues(logged, store, time);
        Connections.ISignInWeb signInWeb = options.SignInWeb ?? new Connections.UnavailableSignInWeb();
        _signIns = new Connections.SignIns(
            logged, store, signInWeb, (connection, token) => Saffron.Core.Connections.SignIns.CurrentAsync(connectionFiles, connection, token), time, loggers.CreateLogger<Connections.SignIns>());
        Connections.ConnectionHost host = new(
            connectionFiles, _connectionValues, agentFolders, projects.RegularFileOpener, new Connections.ConnectionProcessMarks(store, time),
            options.Processes ?? new NoProcessInspector(), options.Paths, time, loggers)
        {
            Tokens = _signIns,
        };
        _connections = options.ConnectionServers?.Invoke(host) ?? new Connections.UnavailableConnectionServers();
        Commands.CommandRunner commands = new(options.CommandSandbox, loggers.CreateLogger<Commands.CommandRunner>(), options.Signals)
        {
            Registries = _registryRoutes = options.RegistrySocketFolder is string socketFolder ? new Commands.Registry.RegistryRoutes(socketFolder, options.RegistryNetwork, time) : null,
        };
        Saffron.Core.Shells.IShellHost shellHost = options.ShellHost ?? new Saffron.Core.Shells.NoShellHost();
        _shells = new Saffron.Core.Shells.UserShells(new Saffron.Core.Shells.ShellParts(shellHost, options.ShellTerminals, files, commands.Folders.IsWorkingAround, time));
        commands.Folders.WorkingChanged = _shells.LookAtFolders;
        _threads = new ThreadEngine(
            options.Paths, store, blobs, provider, logged, _settings, catalog, _lifecycle, time, options.BridgeHub ?? new RefusingBridgeHub(),
            options.Processes ?? new NoProcessInspector(), options.Notifier ?? new SilentNotifier(), _projects, _git, recorder, options.Changes,
            commands,
            options.HomeDirectory, _notices,
            yaml, loggers.CreateLogger<ThreadEngine>())
        {
            Shells = _shells,
            ShellHost = shellHost,
            ReviewRules = _reviewRules,
            HooksAnswers = new Commits.HooksAnswers(store, time),
            PushSwitches = new Commits.PushSwitches(store, time),
            PullRequestSwitches = new Commits.PushSwitches(store, time, Saffron.Core.Commits.PushSwitches.PullRequestPrefix),
            DraftSwitches = new Commits.PushSwitches(store, time, Saffron.Core.Commits.PushSwitches.DraftPrefix),
            PullRequestHosts = options.PullRequestHosts,
            LinkOpener = options.LinkOpener,
            Signals = options.Signals,
            NewSplitter = options.NewSplitter,
            Slots = new RunSlots(() => _runSettings.RunningCap),
            SavedRunSettings = _runSettings,
            CheckerModels = _checkerModels,
            Files = files,
            RunStepTimeout = options.RunStepTimeout,
            CheckLookTimeout = options.CheckLookTimeout,
            CommandDetector = detector,
            Toolchains = _toolchains,
            Registries = _registries,
            SaffronRoot = options.SaffronRoot,
            Programs = options.Programs,
            ConnectionDefinitions = connectionFiles,
            ConnectionServers = _connections,
        };
        _shells.Threads = _threads;
        _connectionsPage = new Connections.ConnectionsPage(new Connections.ConnectionsPageParts
        {
            Definitions = connections,
            Files = connectionFiles,
            ProjectFiles = _projectConnections,
            Projects = projects,
            Git = _git,
            Servers = _connections,
            Values = _connectionValues,
            SignIns = _signIns,
            SignInWeb = signInWeb,
            SignInPages = options.SignInPages ?? new Connections.NoSignInPages(),
            Time = time,
            SignInLogger = loggers.CreateLogger<Connections.SignInAttempts>(),
            Agents = agentFolders,
            Tools = _threads.SeenTools,
            Forget = _threads.ForgetConnectionsAsync,
            Yaml = yaml,
            OpenRegular = projects.RegularFileOpener,
            HomeDirectory = options.HomeDirectory,
            Lifecycle = _lifecycle,
            Logger = loggers.CreateLogger<Connections.ConnectionSettingsService>(),
        });
        _changes = new Changes.ChangesService(catalog, _git, options.Paths, time, options.Changes, loggers.CreateLogger<Changes.ChangesService>());
        _projectSettings = new Projects.ProjectSettingsService(
            store, _projects, _threads.ReadCommandsFileAsync, _git, new Saffron.Core.Commits.PushSwitches(store, time, Saffron.Core.Commits.PushSwitches.MyCheckoutPrefix), time);
        _workspace = new WorkspaceService(store, catalog, _settings, _threads, _projects, _connectionsPage.Answers.RemoveProjectAsync, new Projects.ProjectBelongingsReader(store, _reviewRules, _connectionValues, _signIns), _git, _notices, _lifecycle, time, loggers.CreateLogger<WorkspaceService>());
    }

    public IThreadService Threads => _threads;

    /// <summary>
    /// Feature 0037, AC-4: for the head to call each time the window gains focus. While the queue is held by the provider (a locked
    /// keychain, no token), looks once more, without a prompt, for what the user may have put right outside Saffron; the queue goes on by
    /// itself if it finds it. Returns at once, doing nothing, when nothing is held, when a look is already on its way, and before the
    /// engine is ready or after it has stopped. Never throws, so it need not be awaited.
    /// </summary>
    public Task LookAgainForQueueAsync() => _threads.LookAgainForQueueAsync();

    /// <summary>A thread's copy of its project's commands (feature 0034, AC-4), or null for a thread not in the catalog.</summary>
    internal Projects.ProjectCommandSet? ThreadProjectCommands(Contracts.Threads.ThreadId thread) => _threads.ProjectCommandsOf(thread);

    /// <summary>Whether the engine holds a read of the project's commands (feature 0034); for the tests.</summary>
    internal bool HoldsProjectCommands(string projectId) => _projects.HoldsCommands(projectId);

    /// <summary>A workflow thread's strip and Stages (feature 0018, section 1).</summary>
    public IThreadStages Stages => _threads;

    /// <summary>That the user pressed something in the window, for a thread's reminder (feature 0049, AC-6).</summary>
    public IUserPresence Presence => _threads;

    /// <summary>A path a step returned, opened read-only in the window (feature 0018, section 4).</summary>
    public IThreadFiles Files => _threads;

    public IWorkspaceService Workspace => _workspace;

    public IProviderSettings Providers => _settings;

    /// <summary>The toolchain folders agent commands may read, from the user's own settings (ADR 0059).</summary>
    public Contracts.Sandbox.IToolchainSettings Toolchains => _toolchains;

    /// <summary>The package registries agent commands may reach, and the switch, from the user's own settings (feature 0025).</summary>
    public Contracts.Sandbox.IRegistrySettings Registries => _registries;

    /// <summary>How many threads work at once, and the notifications switch (feature 0037, AC-8).</summary>
    public IRunSettings RunSettings => _runSettings;

    /// <summary>A project's commands and where its new threads run, for Settings, Projects (feature 0047, round D).</summary>
    public IProjectSettings ProjectSettings => _projectSettings;

    /// <summary>The sizes the user gave the window's parts (feature 0044, AC-2).</summary>
    public Contracts.Windowing.IWindowSizes WindowSizes => _windowSizes;

    /// <summary>Feature 0040: the Connections page's side.</summary>
    public Contracts.Connections.IConnectionSettings Connections => _connectionsPage.Settings;

    /// <summary>Feature 0043: signing in to a web server through the browser.</summary>
    public Contracts.Connections.IConnectionSignIn ConnectionSignIn => _connectionsPage.SignIn;

    /// <summary>Feature 0040: the user's answer to a project's connections file.</summary>
    public Contracts.Connections.IProjectConnections ProjectConnections => _connectionsPage.Answers;

    /// <summary>Feature 0042, AC-24 to AC-32: Import a config.</summary>
    public Contracts.Connections.IConnectionImport ConnectionImport => _connectionsPage.Import;

    /// <summary>The user's own shells: their tabs, and starting and ending them (feature 0045).</summary>
    public Contracts.Shells.IUserShells Shells => _shells;

    /// <summary>What the shells ask of the threads; for the tests.</summary>
    internal Saffron.Core.Shells.IShellThreads ShellThreads => _threads;

    /// <summary>Feature 0046: the engine's part of the checker. Nothing in the app reaches either yet; its pages are build step 3.</summary>
    internal ThreadEngine CheckerThreads => _threads;

    /// <inheritdoc cref="CheckerThreads"/>
    internal CheckerModels CheckerModels => _checkerModels;

    /// <summary>What a shell shows, and what the user gives it (feature 0045).</summary>
    public Contracts.Shells.IShellScreens ShellScreens => _shells;

    /// <summary>What a thread changed, from its snapshots (feature 0005, section 8).</summary>
    public IChangesService Changes => _changes;

    /// <summary>A thread's commit: its files, the review rule's check for them, and the commit (feature 0020).</summary>
    public Contracts.Commits.ICommitService Commits => _threads;

    /// <summary>Each project's review rule, in the user's own settings (feature 0020, AC-1).</summary>
    public Contracts.Commits.IReviewRules ReviewRules => _reviewRules;

    /// <summary>The commit message drafted from a thread's diff (feature 0020, AC-4).</summary>
    public Contracts.Commits.ICommitMessageDrafts CommitDrafts => _threads;

    /// <summary>A thread's pull request: its text, the opening, its checks, the merge watch and the host token (feature 0036).</summary>
    public Contracts.Commits.IPullRequestService PullRequests => _threads;

    public async Task<EngineStart> StartAsync(CancellationToken cancellationToken)
    {
        if (Interlocked.Exchange(ref _started, 1) != 0)
        {
            throw new InvalidOperationException("The engine is started once.");
        }

        EngineStartOutcome outcome = await Task.Run(() => OpenAsync(cancellationToken), cancellationToken).ConfigureAwait(false);
        Started(_logger, outcome);
        return new EngineStart(outcome, _options.LogDirectory);
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        if (Interlocked.Exchange(ref _stopped, 1) != 0)
        {
            return;
        }

        if (_lifecycle.IsReady)
        {
            // Stopped first, so no call starts a turn after the running ones have been paused.
            _lifecycle.MarkStopped();

            // Feature 0045, AC-5: the user's shells have a grace of their own to end in, which goes by while the rest ends. The page has asked before this.
            Task shells = _shells.StopAsync();

            try
            {
                // Feature 0037, AC-6: no queued thread begins from here on, and a turn the queue has just begun is there to be paused.
                await _threads.EndQueueAsync().WaitAsync(cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                // Feature 0037, AC-14: nothing of the app's is left on the desktop, whose history could outlive a deleted thread. After
                // the queue's loop, which may be sending one; whatever a turn sends later, the closed notifier does not show.
                _threads.CloseNotifications();
            }

            await _threads.PauseAllAsync().WaitAsync(cancellationToken).ConfigureAwait(false);

            // Feature 0039, AC-13: no turn is left to call one, and the store still takes the rows that say each process is gone.
            // The servers' time doesn't begin only when a sign-in's has gone by: from their end on it can start none.
            Task signInEnds = _connectionsPage.EndSignInAsync();
            await _connections.DisposeAsync().AsTask().WaitAsync(cancellationToken).ConfigureAwait(false);
            await signInEnds.WaitAsync(cancellationToken).ConfigureAwait(false);
            await _signIns.EndAsync().WaitAsync(cancellationToken).ConfigureAwait(false);

            // Feature 0036: the checks waits and the merge watch end before the store closes; a wait with time left resumes next start.
            await _threads.EndPullRequestWorkAsync().WaitAsync(cancellationToken).ConfigureAwait(false);

            // Feature 0005, section 6.1: a snapshot that is running is given a moment, then killed; the next start catches up.
            await _threads.EndSnapshotsAsync().WaitAsync(cancellationToken).ConfigureAwait(false);
            await _catchUp.WaitAsync(cancellationToken).ConfigureAwait(false);

            // Feature 0034, AC-1: a detection a project's adding began writes before the store closes.
            await _projects.EndDetectionsAsync().WaitAsync(cancellationToken).ConfigureAwait(false);
            await shells.WaitAsync(cancellationToken).ConfigureAwait(false);
            _threads.CompleteObservers();
            _workspace.Complete();
            _settings.Complete();
            await _store.FlushAsync(cancellationToken).ConfigureAwait(false);
        }
        else
        {
            await _shells.StopAsync().ConfigureAwait(false);
            await _connections.DisposeAsync().ConfigureAwait(false);
        }

        await _store.DisposeAsync().ConfigureAwait(false);
        _lock?.Dispose();
        Stopped(_logger);
    }

    public async ValueTask DisposeAsync() => await StopAsync(CancellationToken.None).ConfigureAwait(false);

    private async Task<EngineStartOutcome> OpenAsync(CancellationToken cancellationToken)
    {
        try
        {
            PrivateFiles.CreateDirectory(_options.Paths.DataDirectory);
            PrivateFiles.CreateDirectory(_options.Paths.ScratchRoot);
            PrivateFiles.CreateDirectory(_options.Paths.ProviderRoot);
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            DataFolderUnavailable(_logger, failure.GetType().Name);
            return EngineStartOutcome.StorageUnavailable;
        }

        // Before the database is opened at all: a second engine on the same folder must not migrate it,
        // recover its threads or sweep its folders.
        _lock = _options.AcquireLock(_options.Paths);
        if (_lock is null)
        {
            return EngineStartOutcome.AlreadyRunning;
        }

        StoreOpenOutcome opened = await _store.OpenAsync(cancellationToken).ConfigureAwait(false);
        EngineStartOutcome? refused = opened switch
        {
            StoreOpenOutcome.MigrationFailedAndRestored => EngineStartOutcome.MigrationFailedAndRestored,
            StoreOpenOutcome.DatabaseNewerThanApp => EngineStartOutcome.DatabaseNewerThanApp,
            StoreOpenOutcome.Unavailable => EngineStartOutcome.StorageUnavailable,
            _ => null,
        };
        if (refused is EngineStartOutcome outcome)
        {
            _lock.Dispose();
            _lock = null;
            return outcome;
        }

        _store.WriteFailed = _threads.OnStoreWriteFailed;

        // Feature 0004: git found and pinned at every start (section 3.1), before a preflight the settings may run, whose
        // isolation canary makes its worktree with this git (section 7.1).
        await _settings.ResolveGitAsync(cancellationToken).ConfigureAwait(false);
        await _notices.LoadAsync(cancellationToken).ConfigureAwait(false);
        await _toolchains.LoadAsync(cancellationToken).ConfigureAwait(false);
        await _registries.LoadAsync(cancellationToken).ConfigureAwait(false);
        await _runSettings.LoadAsync(cancellationToken).ConfigureAwait(false);
        await LoadConnectionsAsync(cancellationToken).ConfigureAwait(false);
        _registryRoutes?.SweepStale();
        await _settings.InitializeAsync(cancellationToken).ConfigureAwait(false);
        await _checkerModels.LoadAsync(cancellationToken).ConfigureAwait(false);

        await _projects.LoadAsync(cancellationToken).ConfigureAwait(false);
        await _projectConnections.LoadAsync(await _connectionsFile.ReadAsync(cancellationToken).ConfigureAwait(false), cancellationToken).ConfigureAwait(false);
        await _workspace.ForgetSelectionAsync(cancellationToken).ConfigureAwait(false);

        // Feature 0003, section 7.4: what a runtime left running when the app last died goes before anything else.
        await _threads.SweepProcessesAsync(cancellationToken).ConfigureAwait(false);
        SweepConnectionFolders();

        // Feature 0040, AC-11: what a crash left of a change to the connections file. After the projects are loaded, whose agents can write there.
        _connectionsFile.ClearLeft();
        await _threads.LoadAsync(cancellationToken).ConfigureAwait(false);
        await _threads.SweepAsync(cancellationToken).ConfigureAwait(false);
        _lifecycle.MarkReady();

        // Feature 0037, AC-6 and AC-18: those still queued when the app was last closed were paused as they were loaded, and wait for the
        // user. From here on the queue begins the ones of this run as slots allow.
        _threads.StartQueue();

        // Feature 0005, section 6.1: the snapshots the last run left untaken, one thread at a time, waited for by nobody
        // but those threads' next turns.
        _catchUp = Task.Run(_threads.CatchUpSnapshotsAsync, CancellationToken.None);

        // Feature 0036, AC-10 and AC-11: checks waits with time left resume, quietly, and the merge watch begins with a round at once.
        _threads.StartPullRequestWork();
        return EngineStartOutcome.Ready;
    }

    /// <summary>Feature 0040: which values are kept.</summary>
    private async Task LoadConnectionsAsync(CancellationToken cancellationToken)
    {
        int unreadable = await _connectionValues.LoadAsync(cancellationToken).ConfigureAwait(false) + await _signIns.LoadAsync(cancellationToken).ConfigureAwait(false);
        if (unreadable > 0)
        {
            ConnectionValuesUnreadable(_logger, unreadable);
        }
    }

    /// <summary>
    /// Feature 0039, AC-12: what a connection's server left in its folder when the app last died. After the sweep of processes, so
    /// none is still in it. A folder that cannot be deleted stops nothing: its connection's next start empties it, or is refused.
    /// </summary>
    private void SweepConnectionFolders()
    {
        try
        {
            PrivateFiles.DeleteDirectoryOfAnother(_options.Paths.ConnectionRoot);
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            ConnectionFoldersLeft(_logger, failure.GetType().Name);
        }
    }

    [LoggerMessage(EventId = 1308, Level = LogLevel.Warning, Message = "{Count} records of a connection's value or sign-in can't be read: the keychain may hold values Saffron doesn't list")]
    private static partial void ConnectionValuesUnreadable(ILogger logger, int count);

    [LoggerMessage(EventId = 1307, Level = LogLevel.Warning, Message = "What connections left behind could not be deleted: {Failure}")]
    private static partial void ConnectionFoldersLeft(ILogger logger, string failure);

    [LoggerMessage(EventId = 1010, Level = LogLevel.Information, Message = "Engine start: {Outcome}")]
    private static partial void Started(ILogger logger, EngineStartOutcome outcome);

    [LoggerMessage(EventId = 1011, Level = LogLevel.Information, Message = "Engine stopped")]
    private static partial void Stopped(ILogger logger);

    [LoggerMessage(EventId = 1012, Level = LogLevel.Error, Message = "The data folder could not be made: {Failure}")]
    private static partial void DataFolderUnavailable(ILogger logger, string failure);
}
