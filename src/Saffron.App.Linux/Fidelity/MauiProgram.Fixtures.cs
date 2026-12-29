using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Saffron.App.Linux.Composition;
using Saffron.Contracts.Changes;
using Saffron.Contracts.Fakes;
using Saffron.Contracts.Hosting;
using Saffron.Contracts.Providers;
using Saffron.Contracts.Threads;
using Saffron.Contracts.Windowing;
using Saffron.Contracts.Workspace;
using Saffron.Core.Diagnostics;
using Saffron.Core.Hosting;
using Saffron.Core.Providers;
using Saffron.Core.Secrets;
using Saffron.Engine.Testing;
using Saffron.Platform.Logging;
using Saffron.Platform.Startup;
using Saffron.Storage.Sqlite;

namespace Saffron.App.Linux;

/// <summary>
/// Compiled only with SAFFRON_FIDELITY_HOOKS. <c>--fidelity-fixture &lt;name&gt;</c> runs the head on the
/// in-memory fakes with that fixture's content. The names starting "engine" are different: they run the
/// real engine on a real database, with a scripted provider where the adapter is and an in-memory secret
/// store where the keychain is, so the whole app can be driven with no model, no token and no keyring
/// (scripts/fidelity/check-engine.sh). No fixture ever opens the real data folder: every one keeps its data
/// and logs under <see cref="FixtureDataFolder"/> (see <c>DataPaths</c>), and the window says it is a fixture.
/// </summary>
public static partial class MauiProgram
{
    /// <summary>The real engine with the scripted provider.</summary>
    public const string EngineFixture = "engine";

    /// <summary>The same, with the provider's program reported as not installed.</summary>
    public const string EngineRuntimeMissingFixture = "engine-runtime-missing";

    /// <summary>
    /// The scripted engine with the real connections' servers (scripts/fidelity/check-connections.sh): programs it starts are real. The home
    /// folder it reads and writes is one of the run's own, inside its data folder, whatever HOME says.
    /// </summary>
    public const string EngineConnectionsFixture = "engine-connections";

    /// <summary>
    /// The real composition (engine, CLI adapter, bridge, command sandbox, Saffron's git) on a throwaway data folder, with
    /// the CLI's existing login in place of a keychain token, an in-memory secret store and a set answer for Open folder
    /// (scripts/fidelity/check-live.sh). It spends model time.
    /// </summary>
    public const string LiveFixture = "live";

    /// <summary>
    /// The real composition again (engine, store, bridge, command sandbox, Saffron's git) with a scripted provider where the CLI adapter is, an in-memory
    /// secret store and a set answer for Open folder (scripts/fidelity/check-terminal-engine.sh). It starts no CLI and needs no login.
    /// </summary>
    public const string TerminalEngineFixture = "terminal-engine";

    /// <summary>
    /// What Open folder answers on the fakes, in place of the OS chooser (feature 0004, scripts/fidelity/check-slice2c.sh).
    /// The fakes never look at it: the project is named after its last part.
    /// </summary>
    public const string FixturePickedFolder = "/fixture/projects/orchard";

    /// <summary>Under a fixture's data folder: each address its Open in browser was pressed for, one on a line. No fixture ever opens a page.</summary>
    public const string OpenedLinksFile = "opened-links";

    private sealed class WrittenLinks(string file, bool opens) : IReplyLinkOpener
    {
        public async Task<bool> OpenAsync(string address, CancellationToken cancellationToken)
        {
            await File.AppendAllTextAsync(file, address + "\n", cancellationToken).ConfigureAwait(false);
            return opens;
        }
    }

    static partial void CheckFixture(string name, ref bool known) =>
        known = name is EngineFixture or EngineRuntimeMissingFixture or EngineConnectionsFixture or LiveFixture or TerminalEngineFixture || Fixtures.Create(name) is not null;

    static partial void AddFixture(IServiceCollection services, LaunchOptions options, IAppPaths paths, ref bool added)
    {
        if (options.FidelityFixture is not { } name)
        {
            return;
        }

        services.AddSingleton<IReplyLinkOpener>(new WrittenLinks(Path.Combine(paths.DataDirectory, OpenedLinksFile), opens: !Fixtures.OpensNoBrowser(name)));
        if (name is EngineFixture or EngineRuntimeMissingFixture or EngineConnectionsFixture)
        {
            AddScriptedEngine(services, paths, runtimeMissing: name == EngineRuntimeMissingFixture, connections: name == EngineConnectionsFixture);
            added = true;
            return;
        }

        if (name == LiveFixture)
        {
            AddLiveEngine(services, paths);
            added = true;
            return;
        }

        if (name == TerminalEngineFixture)
        {
            AddTerminalEngine(services, paths);
            added = true;
            return;
        }

        if (Fixtures.Create(name) is not { } world)
        {
            return;
        }

        services.AddSingleton(world);
        services.AddSingleton<IEngineHost>(world.Host);
        services.AddSingleton<IThreadService>(world.Threads);
        services.AddSingleton<IWorkspaceService>(world.Workspace);
        services.AddSingleton<IProviderSettings>(world.Providers);
        services.AddSingleton<IChangesService>(world.Changes);
        services.AddSingleton<IThreadStages>(world.Stages);
        services.AddSingleton<IThreadFiles>(world.Files);
        services.AddSingleton<Saffron.Contracts.Sandbox.IToolchainSettings>(world.Toolchains);
        services.AddSingleton<Saffron.Contracts.Sandbox.IRegistrySettings>(world.Registries);
        services.AddSingleton<IRunSettings>(world.RunSettings);
        services.AddSingleton<IProjectSettings>(world.ProjectSettings);
        services.AddSingleton<Saffron.Contracts.Windowing.IWindowSizes>(world.WindowSizes);
        services.AddSingleton<Saffron.Contracts.Connections.IConnectionSettings>(world.Connections);
        services.AddSingleton<Saffron.Contracts.Connections.IProjectConnections>(world.Connections);
        services.AddSingleton<Saffron.Contracts.Connections.IConnectionImport>(world.Import);
        services.AddSingleton<Saffron.Contracts.Connections.IConnectionSignIn>(world.SignIn);
        services.AddSingleton<Saffron.Contracts.Shells.IUserShells>(world.Shells);
        services.AddSingleton<Saffron.Contracts.Windowing.IDesktopSession>(provider => new Saffron.Platform.Linux.Windowing.PlasmaSession(
            new Saffron.Platform.Linux.Secrets.SessionBusEnvironment(Environment.GetEnvironmentVariable(Saffron.Platform.Linux.Secrets.SessionBusEnvironment.AddressVariable), RuntimeDirectory: null),
            provider.GetRequiredService<ILoggerFactory>().CreateLogger<Saffron.Platform.Linux.Windowing.PlasmaSession>()));
        services.AddSingleton(Gtk4Shell.ScreensOf(world, name, options.FidelityOutputDirectory));
        services.AddSingleton<Saffron.Contracts.Commits.ICommitService>(world.Commits);
        services.AddSingleton<Saffron.Contracts.Commits.IReviewRules>(world.ReviewRules);
        services.AddSingleton<Saffron.Contracts.Commits.ICommitMessageDrafts>(world.CommitDrafts);
        services.AddSingleton<Saffron.Contracts.Commits.IPullRequestService>(world.PullRequests);
        services.AddSingleton<IFolderPicker>(new FakeFolderPicker { Answer = FixturePickedFolder, FileAnswer = FixturePickedFolder + "/.mcp.json" });
        added = true;
    }

    // The real composition; then the overrides EngineServices reads in a hooks build, an in-memory secret store holding only
    // a placeholder (never a credential: the launcher drops it), and Open folder's answer. The three variables are read
    // here, once, at start-up. With no login folder named, the store stays empty and the window asks for a token: nothing
    // can be spent by accident.
    private static void AddLiveEngine(IServiceCollection services, IAppPaths paths)
    {
        string? login = Environment.GetEnvironmentVariable(LiveOverrides.LoginVariable);
        string? model = Environment.GetEnvironmentVariable(LiveOverrides.ModelVariable);
        string? picked = Environment.GetEnvironmentVariable(LiveOverrides.PickedFolderVariable);
        services.AddSaffronEngine(paths);
        InMemorySecretStore secrets = new();
        if (login is { Length: > 0 } && Path.IsPathFullyQualified(login))
        {
            services.AddSingleton(new LiveOverrides(login, model is { Length: > 0 } ? model : null));
            secrets.Put(Saffron.Providers.ClaudeCode.ClaudeCredentialScheme.Token.Key, LiveOverrides.Placeholder);
        }

        // A rehearsal (check-live.sh, REHEARSE): scripted turns in place of the CLI, which then can't be started, and no model.
        if (Environment.GetEnvironmentVariable(ScriptedTurns.FolderVariable) is { Length: > 0 } turns)
        {
            services.AddSingleton(new ScriptedTurns(
                Path.IsPathFullyQualified(turns) ? turns : throw new InvalidOperationException($"{ScriptedTurns.FolderVariable} must name the run's folder."),
                Environment.GetEnvironmentVariable(ScriptedTurns.ApprovalVariable) is { Length: > 0 } approval ? approval : null));
        }

        services.AddSingleton<ISecretStore>(secrets);
        services.AddSingleton<IFolderPicker>(new FakeFolderPicker { Answer = picked is { Length: > 0 } ? picked : null });
    }

    private static void AddTerminalEngine(IServiceCollection services, IAppPaths paths)
    {
        string folder = Environment.GetEnvironmentVariable(ScriptedTurns.FolderVariable) is { } set && Path.IsPathFullyQualified(set)
            ? set
            : throw new InvalidOperationException($"{ScriptedTurns.FolderVariable} must name the run's folder.");
        services.AddSaffronEngine(paths);
        services.AddSingleton(new ScriptedTurns(folder));
        services.AddSingleton(new FixtureShell(
            Environment.GetEnvironmentVariable(FixtureShell.ProgramVariable) ?? FixtureShell.Default,
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)));
        InMemorySecretStore secrets = new();
        secrets.Put(Saffron.Providers.ClaudeCode.ClaudeCredentialScheme.Token.Key, LiveOverrides.Placeholder);
        services.AddSingleton<ISecretStore>(secrets);
        services.AddSingleton<IFolderPicker>(new FakeFolderPicker { Answer = Environment.GetEnvironmentVariable(LiveOverrides.PickedFolderVariable) });
    }

    // The home folder is the run's own, so no connections file, agent or program of the user's is read or written here.
    private static EngineOptions WithConnections(EngineOptions engine, IAppPaths paths)
    {
        string home = Path.Combine(paths.DataDirectory, "home");
        Directory.CreateDirectory(home);
        IReadOnlyDictionary<string, string> environment = Saffron.Core.Connections.ConnectionEnvironment.Capture(
            name => name == "HOME" ? home : Environment.GetEnvironmentVariable(name));
        return engine with
        {
            HomeDirectory = home,
            SaffronRoot = EngineOptions.InstalledSaffronRoot,
            Files = new Saffron.Platform.Linux.Files.StatxFileIdentityReader(),
            Processes = new Saffron.Platform.Linux.Processes.ProcFsProcessInspector(),
            ConnectionServers = host => new Saffron.Mcp.McpConnectionServers(host, environment),
        };
    }

    // As Composition/EngineServices.cs composes it, but for the adapter and the keychain.
    private static void AddScriptedEngine(IServiceCollection services, IAppPaths paths, bool runtimeMissing, bool connections)
    {
        ScriptedProvider scripted = new() { SpawnsChild = true };
        IProvider provider = runtimeMissing
            ? new ScriptedProvider { Runtime = scripted.Runtime with { State = RuntimeState.Missing, Version = null } }
            : scripted;
        services.AddSingleton<ISecretStore>(new InMemorySecretStore());
        services.AddSingleton(provider =>
        {
            ILoggerFactory loggers = provider.GetRequiredService<ILoggerFactory>();
            SqliteThreadStore store = new(new SqliteStoreOptions { DatabaseFile = paths.DatabaseFile }, TimeProvider.System, loggers.CreateLogger<SqliteThreadStore>());
            EngineOptions engine = new(paths, SaffronFileLogging.LogDirectory(new LoggingOptions(), paths)) { Yaml = new Saffron.Yaml.YamlDotNetReader() };
            if (connections)
            {
                engine = WithConnections(engine, paths);
            }

            return new SaffronEngine(engine, store, provider.GetRequiredService<IProvider>(), provider.GetRequiredService<ISecretStore>(), TimeProvider.System, loggers);
        });
        services.AddSingleton(provider);
        services.AddSingleton<IEngineHost>(provider => provider.GetRequiredService<SaffronEngine>());
        services.AddSingleton(provider => provider.GetRequiredService<SaffronEngine>().Threads);
        services.AddSingleton(provider => provider.GetRequiredService<SaffronEngine>().Workspace);
        services.AddSingleton(provider => provider.GetRequiredService<SaffronEngine>().Providers);
        services.AddSingleton(provider => provider.GetRequiredService<SaffronEngine>().Changes);
        services.AddSingleton(provider => provider.GetRequiredService<SaffronEngine>().Stages);
        services.AddSingleton(provider => provider.GetRequiredService<SaffronEngine>().Files);
        services.AddSingleton(provider => provider.GetRequiredService<SaffronEngine>().Toolchains);
        services.AddSingleton(provider => provider.GetRequiredService<SaffronEngine>().Registries);
        services.AddSingleton(provider => provider.GetRequiredService<SaffronEngine>().Shells);
        services.AddSingleton(provider => provider.GetRequiredService<SaffronEngine>().ShellScreens);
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
        if (connections)
        {
            // Open folder's answer, as for the live fixture: Saffron takes no project from inside its own data folder.
            services.AddSingleton<IFolderPicker>(new FakeFolderPicker
            {
                Answer = Environment.GetEnvironmentVariable(LiveOverrides.PickedFolderVariable),
                FileAnswer = Environment.GetEnvironmentVariable(LiveOverrides.PickedFileVariable),
            });
        }
    }
}
