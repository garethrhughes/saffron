using Microsoft.Extensions.DependencyInjection;
using Saffron.Core.Diagnostics;

namespace Saffron.App.Linux.Composition;

/// <summary>
/// Registers the engine behind the Saffron.Contracts services for the Linux head: the thread model, the
/// store, the provider adapter and the secret store (feature brief 0001, section 7). The engine workstream
/// owns this file; the rest of the head only calls it.
/// </summary>
public static class EngineServices
{
    /// <summary>Empty until the engine exists (step 0 of slice 1): it registers nothing.</summary>
    public static IServiceCollection AddSaffronEngine(this IServiceCollection services, IAppPaths paths)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(paths);
        return services;
    }
}
