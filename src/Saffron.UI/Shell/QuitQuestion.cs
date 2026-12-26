using Saffron.Contracts.Shells;
using Saffron.Contracts.Windowing;
using Saffron.UI.Controls;
using Saffron.UI.Infrastructure;
using Saffron.UI.Terminal;

namespace Saffron.UI.Shell;

/// <summary>
/// Before the user closes Saffron's window (feature 0045, AC-5): one question for all their shells when something runs in them, then the shells are ended, and what Saffron may not end is
/// said while there is still a window to say it in. A signal or the end of the desktop's session ends the shells without asking: the desktop may close the window for the latter, and says so when it
/// is asked. When the look doesn't answer the user decides; once they have, whatever doesn't answer, the window closes in the end. UI thread only.
/// </summary>
/// <param name="session">Null where the desktop doesn't close windows for a logout.</param>
/// <param name="close">Closes the window, asking <see cref="MayClose"/> again.</param>
public sealed class QuitQuestion(IUserShells shells, IDesktopSession? session, DialogPresenter dialogs, IUiDispatcher ui, TimeProvider time, Action close)
{
    /// <summary>How long the look at what runs may take. After that the question is whether to quit without knowing.</summary>
    internal static readonly TimeSpan LookPatience = TimeSpan.FromSeconds(3);

    /// <summary>How long the shells have to end while there is a window. The engine's stop goes on from there, with a limit of its own.</summary>
    internal static readonly TimeSpan EndPatience = TimeSpan.FromSeconds(10);

    /// <summary>An end that takes longer than this is said.</summary>
    internal static readonly TimeSpan SaysAfter = TimeSpan.FromMilliseconds(400);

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
        else
        {
            // The question is open, and the user can log out all the same.
            _ = Task.Run(async () =>
            {
                if (await IsSessionEndingAsync().ConfigureAwait(false))
                {
                    ui.Post(CloseNow);
                }
            });
        }

        return false;
    }

    private async Task<bool> IsSessionEndingAsync()
    {
        try
        {
            return session is not null && await session.IsEndingAsync().ConfigureAwait(false);
        }
#pragma warning disable CA1031 // Whether it ends isn't known: then it is the user's close.
        catch (Exception)
#pragma warning restore CA1031
        {
            return false;
        }
    }

    private void CloseNow()
    {
        if (!_isDone)
        {
            _isDone = true;
            close();
        }
    }

    private async Task AskAsync()
    {
        bool closes = true;
        try
        {
            closes = await IsSessionEndingAsync().ConfigureAwait(false) || await EndShellsAsync().ConfigureAwait(false);
        }
#pragma warning disable CA1031 // A question that failed, or an end that didn't come back, must not keep the user from closing the window: the engine's stop ends the shells all the same.
        catch (Exception)
#pragma warning restore CA1031
        {
        }

        ui.Post(() =>
        {
            _isUnderWay = false;
            if (closes)
            {
                CloseNow();
            }
        });
    }

    private async Task<bool> EndShellsAsync()
    {
        if (await QuestionAsync().ConfigureAwait(false) is { } question)
        {
            // Another question may be open: the user wants to leave, so it is answered with its Cancel.
            ui.Post(dialogs.Cancel);
            if (await dialogs.ShowFromAnyThreadAsync(ui, question).ConfigureAwait(false) != ShellDialogs.Yes)
            {
                return false;
            }
        }

        ShellPrograms left = await EndAllAsync().ConfigureAwait(false);
        if (left.Any)
        {
            TaskCompletionSource told = new(TaskCreationOptions.RunContinuationsAsynchronously);
            ui.Post(async () =>
            {
                await dialogs.TellAsync(ShellDialogs.StillRunning(ShellSentences.StillRunning(left), ShellSentences.LeftTitle(left))).ConfigureAwait(false);
                told.TrySetResult();
            });
            await told.Task.ConfigureAwait(false);
        }

        return true;
    }

    /// <summary>Null: nothing runs in the shells.</summary>
    private async Task<DialogRequest?> QuestionAsync()
    {
        try
        {
            ShellsRunning running = await shells.ReadRunningAsync(thread: null, CancellationToken.None).WaitAsync(LookPatience, time).ConfigureAwait(false);
            return running.Programs.Any ? ShellDialogs.Quit(ShellSentences.QuitText(running)) : null;
        }
#pragma warning disable CA1031 // Whatever went wrong, or takes too long on a busy machine, the user's work isn't ended unasked for it.
        catch (Exception)
#pragma warning restore CA1031
        {
            return ShellDialogs.Quit(ShellSentences.QuitUnknownText);
        }
    }

    private async Task<ShellPrograms> EndAllAsync()
    {
        Task<ShellPrograms> ending = shells.CloseAllAsync(CancellationToken.None);
        try
        {
            return await ending.WaitAsync(SaysAfter, time).ConfigureAwait(false);
        }
        catch (TimeoutException) when (!ending.IsFaulted)
        {
            // It is said, and waited for.
        }

        DialogRequest says = ShellDialogs.Ending();
        _ = dialogs.ShowFromAnyThreadAsync(ui, says);
        try
        {
            return await ending.WaitAsync(EndPatience, time).ConfigureAwait(false);
        }
        finally
        {
            ui.Post(() =>
            {
                if (ReferenceEquals(dialogs.Current, says))
                {
                    dialogs.Cancel();
                }
            });
        }
    }
}
