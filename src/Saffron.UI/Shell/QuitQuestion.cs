using Saffron.Contracts.Shells;
using Saffron.UI.Controls;
using Saffron.UI.Infrastructure;
using Saffron.UI.Terminal;

namespace Saffron.UI.Shell;

/// <summary>
/// Before the user closes Saffron's window (feature 0045, AC-5): one question for all their shells when something runs in them, then the shells are ended, and what Saffron may not end is
/// said while there is still a window to say it in. A signal or the end of the desktop's session doesn't come through here: those end the shells without asking. UI thread only.
/// </summary>
/// <param name="close">Closes the window, asking <see cref="MayClose"/> again.</param>
public sealed class QuitQuestion(IUserShells shells, DialogPresenter dialogs, IUiDispatcher ui, Action close)
{
    private bool _isDone;
    private bool _isUnderWay;

    /// <summary>The question and what follows it, for tests to await.</summary>
    internal Task Asked { get; private set; } = Task.CompletedTask;

    /// <summary>False: the window stays for now, and is closed once the user has answered.</summary>
    public bool MayClose()
    {
        if (_isDone || !shells.IsSupported)
        {
            return true;
        }

        if (!_isUnderWay)
        {
            _isUnderWay = true;
            Asked = Task.Run(AskAsync);
        }

        return false;
    }

    private async Task AskAsync()
    {
        bool closes = true;
        try
        {
            closes = await EndShellsAsync().ConfigureAwait(false);
        }
#pragma warning disable CA1031 // A question that failed must not keep the user from closing the window: the engine's stop ends the shells all the same.
        catch (Exception)
#pragma warning restore CA1031
        {
        }

        ui.Post(() =>
        {
            _isUnderWay = false;
            _isDone = closes;
            if (closes)
            {
                close();
            }
        });
    }

    private async Task<bool> EndShellsAsync()
    {
        ShellsRunning running = await shells.ReadRunningAsync(thread: null, CancellationToken.None).ConfigureAwait(false);
        if (running.Programs.Any)
        {
            // Another question may be open: the user wants to leave, so it is answered with its Cancel.
            ui.Post(dialogs.Cancel);
            if (await dialogs.ShowFromAnyThreadAsync(ui, ShellDialogs.Quit(running)).ConfigureAwait(false) != ShellDialogs.Yes)
            {
                return false;
            }
        }

        ShellPrograms left = await shells.CloseAllAsync(CancellationToken.None).ConfigureAwait(false);
        if (left.Any)
        {
            TaskCompletionSource told = new(TaskCreationOptions.RunContinuationsAsynchronously);
            ui.Post(async () =>
            {
                await dialogs.TellAsync(ShellDialogs.StillRunning(ShellSentences.StillRunning(left))).ConfigureAwait(false);
                told.TrySetResult();
            });
            await told.Task.ConfigureAwait(false);
        }

        return true;
    }
}
