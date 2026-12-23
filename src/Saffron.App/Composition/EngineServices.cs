using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Saffron.Contracts.Hosting;
using Saffron.Contracts.Providers;
using Saffron.Contracts.Threads;
using Saffron.Contracts.Workspace;
using Saffron.Core.Diagnostics;
using Saffron.Core.Hosting;
using Saffron.Core.Secrets;
using Saffron.Platform.Files;
using Saffron.Platform.Logging;
using Saffron.Platform.Secrets;
using Saffron.Providers.ClaudeCode;
using Saffron.Providers.ClaudeCode.Processes;
using Saffron.Storage.Sqlite;

namespace Saffron.App.Composition;

/// <summary>
/// Registers the engine behind the Saffron.Contracts services for the Windows and Mac Catalyst head: the
/// thread model, the store, the provider adapter and the secret store (feature brief 0001, section 7). The
/// engine workstream owns this file; the rest of the head only calls it.
/// NOT BUILT OR RUN YET, like the rest of this head: written on Linux, where it cannot be built.
///
/// The secret store here fails closed (section 5.4): the app starts and says plainly that it cannot keep a
/// token on this operating system yet. The real keychain stores come with the slice that first runs here.
/// </summary>
public static class EngineServices
{
    public static IServiceCollection AddSaffronEngine(this IServiceCollection services, IAppPaths paths)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(paths);

        // The one place the engine's part of the process environment is read, once, at start-up: the variables
        // the CLI child is allowed to be given, by name.
        IReadOnlyDictionary<string, string> passThrough = SpawnContract.CapturePassThrough(Environment.GetEnvironmentVariable);

        services.AddSingleton<ISecretStore, UnavailableSecretStore>();

        // No file identity reader here until slice 9: every pinning check refuses (D-16).
        services.AddSingleton<IFileIdentityReader, UnavailableFileIdentityReader>();
        services.AddSingleton<Saffron.Contracts.Windowing.IFileOpener, UnavailableFileOpener>();
        services.AddSingleton(provider =>
        {
            ILoggerFactory loggers = provider.GetRequiredService<ILoggerFactory>();
            ClaudeCodeProvider adapter = new(
                new ClaudeCodeOptions
                {
                    PassThroughEnvironment = passThrough,
                    ProbeStateDirectory = Path.Combine(paths.ProviderRoot, "probe"),
                    PreflightDirectory = Path.Combine(paths.ProviderRoot, "preflight"),

                    // The no-repository git pin (contract 8) lives in the data folder; without it every turn is refused.
                    DataDirectory = paths.DataDirectory,
                },
                new SystemProcessLauncher(), provider.GetRequiredService<IFileIdentityReader>(), TimeProvider.System, loggers.CreateLogger<ClaudeCodeProvider>());
            SqliteThreadStore store = new(new SqliteStoreOptions { DatabaseFile = paths.DatabaseFile }, TimeProvider.System, loggers.CreateLogger<SqliteThreadStore>());
            EngineOptions options = new(paths, SaffronFileLogging.LogDirectory(new LoggingOptions(), paths))
            {
                // The Providers card shows paths with the home folder as ~ (feature 0002, section 2.6); Core reads no environment.
                HomeDirectory = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile, Environment.SpecialFolderOption.DoNotVerify),
                Yaml = new Saffron.Yaml.YamlDotNetReader(),

                // Saffron's own read-only agents and workflows, beside the app (feature 0016, section 9).
                SaffronRoot = EngineOptions.InstalledSaffronRoot,
            };
            return new SaffronEngine(options, store, adapter, provider.GetRequiredService<ISecretStore>(), TimeProvider.System, loggers);
        });
        services.AddSingleton<IEngineHost>(provider => provider.GetRequiredService<SaffronEngine>());
        services.AddSingleton(provider => provider.GetRequiredService<SaffronEngine>().Threads);
        services.AddSingleton(provider => provider.GetRequiredService<SaffronEngine>().Workspace);
        services.AddSingleton(provider => provider.GetRequiredService<SaffronEngine>().Providers);
        services.AddSingleton(provider => provider.GetRequiredService<SaffronEngine>().Changes);
        services.AddSingleton(provider => provider.GetRequiredService<SaffronEngine>().Stages);
        services.AddSingleton(provider => provider.GetRequiredService<SaffronEngine>().Files);
        services.AddSingleton(provider => provider.GetRequiredService<SaffronEngine>().Commits);
        services.AddSingleton(provider => provider.GetRequiredService<SaffronEngine>().ReviewRules);
        services.AddSingleton(provider => provider.GetRequiredService<SaffronEngine>().CommitDrafts);
        return services;
    }
}
