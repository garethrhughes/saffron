using Microsoft.Extensions.DependencyInjection;
using Saffron.Contracts.Threads;
using Saffron.UI.Shell;
using Saffron.UI.Threads;
using Saffron.UI.Workspace;

namespace Saffron.App.Linux;

/// <summary>
/// Feature 0049, AC-4, for scripts/fidelity/check-notifications.sh: with <see cref="NotifyVariable"/> set and the terminal-engine fixture, a
/// thread with a made-up task is started and left for the new-thread page, so its end is told to the desktop of the run's own bus. What
/// the window shows is written to <c>shown</c> in the run's folder as it changes: a thread by its id, anything else as <c>other</c>.
/// Compiled only with SAFFRON_FIDELITY_HOOKS.
/// </summary>
public sealed partial class Gtk4Shell
{
    private const string NotifyVariable = "SAFFRON_FIDELITY_NOTIFY";
    private const string NotifyShownFile = "shown";
    private const int CollectionsBefore = 4;

    private void NotifyWhenAsked(ShellViewModel shell, Saffron.Platform.Startup.LaunchOptions options)
    {
        if (options is not { FidelityFixture: MauiProgram.TerminalEngineFixture, FidelityOutputDirectory: { } folder }
            || Environment.GetEnvironmentVariable(NotifyVariable) is not { Length: > 0 } task || shell.Workspace is not { } workspace)
        {
            return;
        }

        workspace.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(WorkspaceViewModel.Current) && workspace.Current is { } current)
            {
                File.AppendAllText(Path.Combine(folder, NotifyShownFile), (current is ThreadViewModel thread ? thread.Id.Value : "other") + "\n");
            }
        };
        CollectThen(CollectionsBefore, () => _ = StartAndLeaveAsync(workspace, task));
    }

    private async Task StartAndLeaveAsync(WorkspaceViewModel workspace, string task)
    {
        _ = await _services.GetRequiredService<IThreadService>().StartAsync(new ScratchpadSource(), task, CancellationToken.None);
        NextTurn(() => _ = workspace.NewScratchpadThreadAsync());
    }

    // What nothing holds any more is let go now, as it is sooner or later in a run of hours: a native object may go on a turn of the main loop after its finalizer.
    private static void CollectThen(int times, Action then)
    {
        if (times == 0)
        {
            then();
            return;
        }

        GC.Collect();
        GC.WaitForPendingFinalizers();
        NextTurn(() => CollectThen(times - 1, then));
    }
}
