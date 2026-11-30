using Saffron.Contracts.Hosting;
using Saffron.UI.Infrastructure;
using Saffron.UI.Settings;
using Saffron.UI.Threads;
using Saffron.UI.Workspace;

namespace Saffron.UI.Shell;

/// <summary>The view models that exist only once the engine is ready.</summary>
public sealed record SessionViewModels(ProviderDirectory Providers, WorkspaceViewModel Workspace, SettingsViewModel Settings);

/// <summary>
/// The app's start and stop. The engine is started off the UI thread; no service is called, and no view
/// model that would call one is built, until it has answered Ready. Any other answer shows the start-up
/// error page and nothing else happens.
/// </summary>
public sealed class AppSession(IEngineHost host, IUiDispatcher ui, ShellViewModel shell, Func<SessionViewModels> create)
{
    private SessionViewModels? _session;

    /// <summary>Completes once the engine has answered and the answer was posted to the UI thread.</summary>
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        EngineStart start = await Task.Run(() => host.StartAsync(cancellationToken), cancellationToken).ConfigureAwait(false);
        ui.Post(() =>
        {
            if (start.Outcome != EngineStartOutcome.Ready)
            {
                shell.ShowStartupError(start);
                return;
            }

            _session = create();
            shell.ShowReady(_session.Workspace, _session.Settings);
            _session.Providers.Activate();
            _session.Workspace.Activate();
        });
    }

    /// <summary>Lets go of every subscription, then stops the engine: it pauses working threads and flushes the store.</summary>
    public Task StopAsync(CancellationToken cancellationToken)
    {
        _session?.Workspace.Dispose();
        _session?.Providers.Dispose();
        return Task.Run(() => host.StopAsync(cancellationToken), CancellationToken.None);
    }
}
