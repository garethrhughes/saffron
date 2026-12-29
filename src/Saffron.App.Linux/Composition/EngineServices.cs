using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Saffron.Contracts.Hosting;
using Saffron.Contracts.Providers;
using Saffron.Contracts.Threads;
using Saffron.Contracts.Workspace;
using Saffron.Core.Bridge;
using Saffron.Core.Diagnostics;
using Saffron.Core.Hosting;
using Saffron.Core.Notifications;
using Saffron.Core.Providers;
using Saffron.Core.PullRequests;
using Saffron.Core.Secrets;
using Saffron.Hosts.GitHub;
using Saffron.Platform.Linux.Files;
using Saffron.Platform.Linux.Links;
using Saffron.Platform.Linux.Secrets;
using Saffron.Platform.Logging;
using Saffron.Providers.ClaudeCode;
using Saffron.Providers.ClaudeCode.Processes;
using Saffron.Storage.Sqlite;

namespace Saffron.App.Linux.Composition;

/// <summary>
/// Registers the engine behind the Saffron.Contracts services for the Linux head: the thread model, the
/// store, the provider adapter and the secret store (feature brief 0001, section 7). The engine workstream
/// owns this file; the rest of the head only calls it.
///
/// The head resolves <see cref="IEngineHost"/>, calls <c>StartAsync</c> off the UI thread before the first
/// frame, uses <see cref="IThreadService"/>, <see cref="IWorkspaceService"/> and <see cref="IProviderSettings"/>
/// only after it returned Ready, and calls <c>StopAsync</c> on closing.
/// </summary>
public static class EngineServices
{
    public static IServiceCollection AddSaffronEngine(this IServiceCollection services, IAppPaths paths)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(paths);

        // The one place the engine's part of the process environment is read, once, at start-up: the variables
        // the CLI child is allowed to be given, by name, and the two that say where the session bus is.
        IReadOnlyDictionary<string, string> passThrough = SpawnContract.CapturePassThrough(Environment.GetEnvironmentVariable);
        SessionBusEnvironment sessionBus = new(
            Environment.GetEnvironmentVariable(SessionBusEnvironment.AddressVariable),
            Environment.GetEnvironmentVariable(SessionBusEnvironment.RuntimeDirectoryVariable));

        // Saffron's own git (feature 0004, section 3.2): PATH to find it, HOME and XDG_CONFIG_HOME for the user's global config; and
        // for the push alone (feature 0035, AC-6), what the user's SSH agent and credential helper need to reach their session.
        Dictionary<string, string> gitPassThrough = new(StringComparer.Ordinal);
        foreach (string name in Saffron.Git.GitEnvironment.CapturedNames)
        {
            if (Environment.GetEnvironmentVariable(name) is { Length: > 0 } value)
            {
                gitPassThrough[name] = value;
            }
        }

        // A connection's server (feature 0039, AC-12): PATH, the home folder, the user's name, language and time zone, and nothing else.
        IReadOnlyDictionary<string, string> connectionEnvironment = Saffron.Core.Connections.ConnectionEnvironment.Capture(Environment.GetEnvironmentVariable);

        // The user's own shells (feature 0045, AC-3): the block of variables this process was started with, whole, and none of it kept by name.
        Saffron.Platform.Linux.Shells.ShellEnvironment? shellEnvironment = Saffron.Platform.Linux.Shells.ShellEnvironment.ReadOwn();

        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile, Environment.SpecialFolderOption.DoNotVerify);

        services.AddSingleton<ISecretStore>(_ => new LibsecretSecretStore(sessionBus));
        services.AddSingleton<Saffron.Contracts.Windowing.IDesktopSession>(provider => new Saffron.Platform.Linux.Windowing.PlasmaSession(
            sessionBus, provider.GetRequiredService<ILoggerFactory>().CreateLogger<Saffron.Platform.Linux.Windowing.PlasmaSession>()));
        services.AddSingleton<IFileIdentityReader, StatxFileIdentityReader>();
        services.AddSaffronBridge(paths);

        // Feature 0036: the hosts Saffron opens pull requests on (GitHub.com, its one typed HTTP client), and the browser launcher the
        // link goes through, attached to the window by the shell.
        services.AddGitHubPullRequestHost();
        services.AddSingleton<Gtk4LinkOpener>();

        // Feature 0043, AC-10: only the engine's sign-in has it.
        services.AddSingleton<Gtk4SignInPageOpener>();
        services.AddSingleton(provider =>
        {
            ILoggerFactory loggers = provider.GetRequiredService<ILoggerFactory>();

            // One hub, one inspector: the adapter opens its preflight run and checks the CLI's image through the same ones
            // Core opens each turn's run and sweeps with (feature 0003, sections 2.4, 3.5 and 7.4).
            IBridgeHub hub = provider.GetRequiredService<IBridgeHub>();
            IProcessInspector processes = provider.GetRequiredService<IProcessInspector>();

            // One git for the engine's projects and the adapter's isolation canary (feature 0004, sections 3 and 7.1).
            Saffron.Git.GitTool git = new(
                new Saffron.Git.GitOptions { PassThroughEnvironment = gitPassThrough }, provider.GetRequiredService<IFileIdentityReader>(),
                loggers.CreateLogger<Saffron.Git.GitTool>());
            IProcessLauncher launcher = new SystemProcessLauncher();
#if SAFFRON_FIDELITY_HOOKS
            // The live fixture only (Fidelity/LiveFixture.cs, scripts/fidelity/check-live.sh): turns use the CLI's existing
            // login folder in place of a token, and new threads one named model. A build without the hooks has neither.
            LiveOverrides? live = provider.GetService<LiveOverrides>();
            if (live is not null)
            {
                launcher = new ExistingLoginLauncher(launcher, live.LoginFolder);
            }

            // The terminal-engine fixture (Fidelity/ScriptedTurns.cs, scripts/fidelity/check-terminal-engine.sh) and a rehearsal of the live one: a scripted
            // provider in place of the adapter, which then can start nothing.
            ScriptedTurns? scripted = provider.GetService<ScriptedTurns>();
            if (scripted is not null)
            {
                launcher = new NoCliLauncher();
            }
#endif
            Saffron.Core.Shells.IShellHost shells = new Saffron.Platform.Linux.Shells.LinuxShellHost(shellEnvironment, TimeProvider.System);
#if SAFFRON_FIDELITY_HOOKS
            // The same fixture's shell and home, never those of the account that runs it (Fidelity/FixtureShellHost.cs).
            if (provider.GetService<FixtureShell>() is { } fixtureShell)
            {
                shells = new FixtureShellHost(shells, fixtureShell);
            }
#endif
            ClaudeCodeProvider adapter = new(
                new ClaudeCodeOptions
                {
                    PassThroughEnvironment = passThrough,
                    ProbeStateDirectory = Path.Combine(paths.ProviderRoot, "probe"),
                    PreflightDirectory = Path.Combine(paths.ProviderRoot, "preflight"),
                    Bridge = provider.GetRequiredService<BridgeOptions>(),
                    BridgeHub = hub,
                    Processes = processes,
                    DataDirectory = paths.DataDirectory,

                    // The canary's instructions signal (feature 0004, section 7.3, Z-2).
                    FileAccessWatch = new InotifyOpenWatch(),

                    // The canary's repository and worktree with Saffron's git (section 7.1, X2c-B7).
                    MakeCanaryRepository = Saffron.Git.CanaryRepository.Maker(git),
                },
                launcher, provider.GetRequiredService<IFileIdentityReader>(), TimeProvider.System, loggers.CreateLogger<ClaudeCodeProvider>());
            IProvider engineProvider = adapter;
#if SAFFRON_FIDELITY_HOOKS
            if (scripted is not null)
            {
                engineProvider = new BridgeScriptProvider(adapter, scripted, provider.GetRequiredService<BridgeOptions>(), processes, loggers.CreateLogger<BridgeScriptProvider>());
            }

            // Last, so a rehearsal goes through the live fixture's wrapper as a live run does.
            if (live?.ModelAlias is { } model)
            {
                engineProvider = new DefaultModelProvider(engineProvider, model);
            }
#endif
            SqliteThreadStore store = new(new SqliteStoreOptions { DatabaseFile = paths.DatabaseFile }, TimeProvider.System, loggers.CreateLogger<SqliteThreadStore>());
            string entryAssembly = Path.Combine(AppContext.BaseDirectory, typeof(EngineServices).Assembly.GetName().Name + ".dll");
            string runtimeDirectory = System.Runtime.InteropServices.RuntimeEnvironment.GetRuntimeDirectory();
            EngineOptions options = new(paths, SaffronFileLogging.LogDirectory(new LoggingOptions(), paths))
            {
                // The Providers card shows paths with the home folder as ~ (feature 0002, section 2.6); Core reads no environment.
                HomeDirectory = home,

                // Saffron's own read-only agents and workflows, beside the app (feature 0016, section 9).
                SaffronRoot = EngineOptions.InstalledSaffronRoot,
                Yaml = new Saffron.Yaml.YamlDotNetReader(),
                BridgeHub = hub,
                Processes = processes,
                Notifier = provider.GetRequiredService<IUserNotifier>(),
                Files = provider.GetRequiredService<IFileIdentityReader>(),
                Git = git,
                // The CLI's login under HOME and, when the app was started with another HOME, under the password file's home
                // folder too (ADR 0059 review, infosec F-7): never bound into a command, never a project.
                RuntimeFolders = SpawnContract.LoginDirectories(home, Saffron.Sandbox.LinuxCommandSandbox.AccountHome),

                // Every agent command runs in Saffron's own sandbox: bwrap and libseccomp (feature 0006; ADR 0038). A network
                // run is started through this binary's scoped mode, which keeps it from abstract sockets (ADR 0068, point 10).
                // A run with registry access starts this binary again, as its forwarder, inside the sandbox (feature 0025, AC-6).
                CommandSandbox = new Saffron.Sandbox.LinuxCommandSandbox(
                    loggers.CreateLogger<Saffron.Sandbox.LinuxCommandSandbox>(),
                    Saffron.Sandbox.ScopeWrapper.ForThisProcess(Environment.ProcessPath, entryAssembly, Environment.GetEnvironmentVariable, runtimeDirectory),
                    Saffron.Sandbox.RegistryForwarder.ForThisProcess(Environment.ProcessPath, entryAssembly, runtimeDirectory, Saffron.Sandbox.RegistryForwarder.AppFilesOf(entryAssembly))),

                // Feature 0025, AC-2: each command run's registry proxy socket is made in the hub's own private folder.
                RegistrySocketFolder = (hub as Saffron.Core.Bridge.BridgeHub)?.Endpoint.Directory,

                // R-056 (ADR 0046): AppArmor's user-namespace restriction, and the profile beside the app, for the one-time notice.
                AppArmorRestrictsUserNamespaces = Saffron.Platform.Linux.Sandbox.AppArmorUserNamespaces.Restricted,
                AppArmorProfileFile = Saffron.Platform.Linux.Sandbox.AppArmorUserNamespaces.ShippedProfile(AppContext.BaseDirectory),

                // Feature 0036 (AC-4, AC-14): pull requests on GitHub.com, and their link opened through GTK's URI launcher.
                PullRequestHosts = [.. provider.GetServices<IPullRequestHost>()],
                LinkOpener = provider.GetRequiredService<Gtk4LinkOpener>(),

                // Feature 0039: the servers behind the user's connections, as the user and outside the command sandbox (R-092).
                // Feature 0043: signing in to one through the user's browser, and the one port that waits for its answer (R-094, R-097).
                SignInWeb = new Saffron.Mcp.SignInWeb(TimeProvider.System, loggers.CreateLogger<Saffron.Mcp.SignInWeb>()),
                SignInPages = provider.GetRequiredService<Gtk4SignInPageOpener>(),
                ConnectionServers = host => new Saffron.Mcp.McpConnectionServers(host, connectionEnvironment),

                // Feature 0045: the user's own shells, as the user and outside the command sandbox, and the terminal each one has.
                ShellHost = shells,
                ShellTerminals = new Saffron.Terminal.ShellTerminals(TimeProvider.System),
            };
            return new SaffronEngine(options, store, engineProvider, provider.GetRequiredService<ISecretStore>(), TimeProvider.System, loggers);
        });
        services.AddSingleton<IEngineHost>(provider => provider.GetRequiredService<SaffronEngine>());
        services.AddSingleton(provider => provider.GetRequiredService<SaffronEngine>().Threads);
        services.AddSingleton(provider => provider.GetRequiredService<SaffronEngine>().Workspace);
        services.AddSingleton(provider => provider.GetRequiredService<SaffronEngine>().Providers);
        services.AddSingleton(provider => provider.GetRequiredService<SaffronEngine>().Changes);
        services.AddSingleton(provider => provider.GetRequiredService<SaffronEngine>().Stages);
        services.AddSingleton(provider => provider.GetRequiredService<SaffronEngine>().Files);
        services.AddSingleton(provider => provider.GetRequiredService<SaffronEngine>().Toolchains);
        services.AddSingleton(provider => provider.GetRequiredService<SaffronEngine>().Registries);
        services.AddSingleton(provider => provider.GetRequiredService<SaffronEngine>().Commits);
        services.AddSingleton(provider => provider.GetRequiredService<SaffronEngine>().ReviewRules);
        services.AddSingleton(provider => provider.GetRequiredService<SaffronEngine>().CommitDrafts);
        services.AddSingleton(provider => provider.GetRequiredService<SaffronEngine>().PullRequests);
        services.AddSingleton(provider => provider.GetRequiredService<SaffronEngine>().RunSettings);
        services.AddSingleton(provider => provider.GetRequiredService<SaffronEngine>().Presence);
        services.AddSingleton(provider => provider.GetRequiredService<SaffronEngine>().ProjectSettings);
        services.AddSingleton(provider => provider.GetRequiredService<SaffronEngine>().WindowSizes);
        services.AddSingleton(provider => provider.GetRequiredService<SaffronEngine>().Connections);
        services.AddSingleton(provider => provider.GetRequiredService<SaffronEngine>().ProjectConnections);
        services.AddSingleton(provider => provider.GetRequiredService<SaffronEngine>().ConnectionImport);
        services.AddSingleton(provider => provider.GetRequiredService<SaffronEngine>().ConnectionSignIn);
        services.AddSingleton(provider => provider.GetRequiredService<SaffronEngine>().Shells);
        services.AddSingleton(provider => provider.GetRequiredService<SaffronEngine>().ShellScreens);
        return services;
    }
}
