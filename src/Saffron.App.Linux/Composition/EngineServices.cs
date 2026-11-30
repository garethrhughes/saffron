using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Saffron.Contracts.Hosting;
using Saffron.Contracts.Providers;
using Saffron.Contracts.Threads;
using Saffron.Contracts.Workspace;
using Saffron.Core.Diagnostics;
using Saffron.Core.Hosting;
using Saffron.Core.Secrets;
using Saffron.Platform.Linux.Files;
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

        services.AddSingleton<ISecretStore>(_ => new LibsecretSecretStore(sessionBus));
        services.AddSingleton<IFileIdentityReader, StatxFileIdentityReader>();
        services.AddSaffronBridge(paths);
        services.AddSingleton(provider =>
        {
            ILoggerFactory loggers = provider.GetRequiredService<ILoggerFactory>();
            ClaudeCodeProvider adapter = new(
                new ClaudeCodeOptions
                {
                    PassThroughEnvironment = passThrough,
                    ProbeStateDirectory = Path.Combine(paths.ProviderRoot, "probe"),
                    PreflightDirectory = Path.Combine(paths.ProviderRoot, "preflight"),
                },
                new SystemProcessLauncher(), provider.GetRequiredService<IFileIdentityReader>(), TimeProvider.System, loggers.CreateLogger<ClaudeCodeProvider>());
            SqliteThreadStore store = new(new SqliteStoreOptions { DatabaseFile = paths.DatabaseFile }, TimeProvider.System, loggers.CreateLogger<SqliteThreadStore>());
            EngineOptions options = new(paths, SaffronFileLogging.LogDirectory(new LoggingOptions(), paths))
            {
                // The Providers card shows paths with the home folder as ~ (feature 0002, section 2.6); Core reads no environment.
                HomeDirectory = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile, Environment.SpecialFolderOption.DoNotVerify),
            };
            return new SaffronEngine(options, store, adapter, provider.GetRequiredService<ISecretStore>(), TimeProvider.System, loggers);
        });
        services.AddSingleton<IEngineHost>(provider => provider.GetRequiredService<SaffronEngine>());
        services.AddSingleton(provider => provider.GetRequiredService<SaffronEngine>().Threads);
        services.AddSingleton(provider => provider.GetRequiredService<SaffronEngine>().Workspace);
        services.AddSingleton(provider => provider.GetRequiredService<SaffronEngine>().Providers);
        return services;
    }
}
