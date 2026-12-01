using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Saffron.Contracts.Fakes;
using Saffron.Contracts.Hosting;
using Saffron.Contracts.Providers;
using Saffron.Contracts.Threads;
using Saffron.Contracts.Workspace;
using Saffron.Core.Diagnostics;
using Saffron.Core.Hosting;
using Saffron.Core.Providers;
using Saffron.Core.Secrets;
using Saffron.Engine.Testing;
using Saffron.Platform.Logging;
using Saffron.Platform.Startup;
using Saffron.Storage.Sqlite;
using Saffron.UI.Settings;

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
    /// What Open folder answers on the fakes, in place of the OS chooser (feature 0004, scripts/fidelity/check-slice2c.sh).
    /// The fakes never look at it: the project is named after its last part.
    /// </summary>
    public const string FixturePickedFolder = "/fixture/projects/orchard";

    static partial void CheckFixture(string name, ref bool known) =>
        known = name is EngineFixture or EngineRuntimeMissingFixture || Fixtures.Create(name) is not null;

    static partial void AddFixture(IServiceCollection services, LaunchOptions options, IAppPaths paths, ref bool added)
    {
        if (options.FidelityFixture is not { } name)
        {
            return;
        }

        if (name is EngineFixture or EngineRuntimeMissingFixture)
        {
            AddScriptedEngine(services, paths, runtimeMissing: name == EngineRuntimeMissingFixture);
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
        services.AddSingleton<IFolderPicker>(new FakeFolderPicker { Answer = FixturePickedFolder });
        services.AddSingleton<IGitLineSource>(new FixtureGitLine());
        added = true;
    }

    // As Composition/EngineServices.cs composes it, but for the adapter and the keychain.
    private static void AddScriptedEngine(IServiceCollection services, IAppPaths paths, bool runtimeMissing)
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
            EngineOptions engine = new(paths, SaffronFileLogging.LogDirectory(new LoggingOptions(), paths));
            return new SaffronEngine(engine, store, provider.GetRequiredService<IProvider>(), provider.GetRequiredService<ISecretStore>(), TimeProvider.System, loggers);
        });
        services.AddSingleton(provider);
        services.AddSingleton<IEngineHost>(provider => provider.GetRequiredService<SaffronEngine>());
        services.AddSingleton(provider => provider.GetRequiredService<SaffronEngine>().Threads);
        services.AddSingleton(provider => provider.GetRequiredService<SaffronEngine>().Workspace);
        services.AddSingleton(provider => provider.GetRequiredService<SaffronEngine>().Providers);
    }
}

/// <summary>The Git line on the fakes (X2c-C1): found and ready, at the version the 2c checks ran against.</summary>
internal sealed class FixtureGitLine : IGitLineSource
{
    public Task<GitLineStatus> CheckAsync(CancellationToken cancellationToken) =>
        Task.FromResult(new GitLineStatus(GitLineState.Ready, "2.53.0"));
}
