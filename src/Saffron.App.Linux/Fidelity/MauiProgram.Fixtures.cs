using Microsoft.Extensions.DependencyInjection;
using Saffron.Contracts.Fakes;
using Saffron.Contracts.Hosting;
using Saffron.Contracts.Providers;
using Saffron.Contracts.Threads;
using Saffron.Contracts.Workspace;
using Saffron.Platform.Startup;

namespace Saffron.App.Linux;

/// <summary>
/// Compiled only with SAFFRON_FIDELITY_HOOKS: <c>--fidelity-fixture &lt;name&gt;</c> runs the head on the
/// in-memory fakes with that fixture's content, with no engine, no store and no keychain.
/// </summary>
public static partial class MauiProgram
{
    static partial void CheckFixture(string name, ref bool known) => known = Fixtures.Create(name) is not null;

    static partial void AddFixture(IServiceCollection services, LaunchOptions options, ref bool added)
    {
        if (options.FidelityFixture is not { } name || Fixtures.Create(name) is not { } world)
        {
            return;
        }

        services.AddSingleton(world);
        services.AddSingleton<IEngineHost>(world.Host);
        services.AddSingleton<IThreadService>(world.Threads);
        services.AddSingleton<IWorkspaceService>(world.Workspace);
        services.AddSingleton<IProviderSettings>(world.Providers);
        added = true;
    }
}
