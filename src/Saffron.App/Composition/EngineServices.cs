using Microsoft.Extensions.DependencyInjection;
using Saffron.Core.Diagnostics;

namespace Saffron.App.Composition;

/// <summary>
/// Registers the engine behind the Saffron.Contracts services for the Windows and Mac Catalyst head: the
/// thread model, the store, the provider adapter and the secret store (feature brief 0001, section 7). The
/// engine workstream owns this file; the rest of the head only calls it.
/// NOT BUILT OR RUN YET, like the rest of this head: written on Linux, where it cannot be built.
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
