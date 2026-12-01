using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Saffron.Core.Bridge;
using Saffron.Core.Diagnostics;
using Saffron.Core.Notifications;
using Saffron.Platform.Linux.Bridge;
using Saffron.Platform.Linux.Notifications;
using Saffron.Platform.Linux.Processes;
using Saffron.Platform.Linux.Windowing;

namespace Saffron.App.Linux.Composition;

/// <summary>
/// The bridge, the hub and the platform facts they need on Linux (feature 0003, sections 2.2, 2.4, 2.5 and 6.5). The
/// hub binds its socket at the first run opened, not at start-up. Requires <see cref="IFileIdentityReader"/>.
/// </summary>
public static class BridgeServices
{
    /// <summary>The variable that names the user's runtime folder; read here, at start-up, never by Core.</summary>
    public const string RuntimeDirectoryVariable = "XDG_RUNTIME_DIR";

    public static IServiceCollection AddSaffronBridge(this IServiceCollection services, IAppPaths paths)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(paths);

        string? runtimeDirectory = Environment.GetEnvironmentVariable(RuntimeDirectoryVariable);
        BridgeOptions bridge = new(Path.Combine(AppContext.BaseDirectory, BridgeImage.FileName), BridgeImage.Sha256);

        services.AddSingleton(bridge);
        services.AddSingleton<IPeerCredentialReader, SoPeerCredReader>();
        services.AddSingleton<IProcessInspector, ProcFsProcessInspector>();
        services.AddSingleton<IUserNotifier>(provider => new GioNotifications(
            provider.GetRequiredService<ILoggerFactory>().CreateLogger<GioNotifications>(), provider.GetRequiredService<Gtk4WindowChrome>().HasFocus));
        services.AddSingleton(provider =>
        {
            IFileIdentityReader files = provider.GetRequiredService<IFileIdentityReader>();
            return new BridgeHub(
                HubEndpoint.Choose(runtimeDirectory, paths.DataDirectory, files), bridge,
                provider.GetRequiredService<IPeerCredentialReader>(), provider.GetRequiredService<IProcessInspector>(), files,
                provider.GetRequiredService<ILoggerFactory>().CreateLogger<BridgeHub>());
        });
        services.AddSingleton<IBridgeHub>(provider => provider.GetRequiredService<BridgeHub>());
        return services;
    }
}
