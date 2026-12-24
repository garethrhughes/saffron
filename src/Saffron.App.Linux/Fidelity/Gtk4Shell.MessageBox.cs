using System.ComponentModel;
using Saffron.Contracts.Fakes;
using Saffron.UI.Shell;
using Saffron.UI.Threads;

namespace Saffron.App.Linux;

/// <summary>
/// The message box's fixtures (issues #83 and #84): the drive types <see cref="Fixtures.SetTextTwice"/> into the box, and the box's text is
/// then set from code to one text and, on a turn of its own, to another, as nothing the user presses does.
/// </summary>
public sealed partial class Gtk4Shell
{
    private static void WatchMessageBox(ShellViewModel shell, string? fixture)
    {
        if (shell.Workspace is not { } workspace)
        {
            return;
        }

        if (fixture == Fixtures.MessageBox)
        {
            WhenOpenThread(workspace, thread => SetTextWhenAsked(thread.Composer));
        }
        else if (fixture == Fixtures.MessageBoxNewThread)
        {
            WhenNewThread(workspace, form => SetTextWhenAsked(form.Composer));
        }
    }

    private static void SetTextWhenAsked(ComposerViewModel composer)
    {
        void OnChanged(object? sender, PropertyChangedEventArgs args)
        {
            if (args.PropertyName != nameof(ComposerViewModel.Text) || composer.Text != Fixtures.SetTextTwice)
            {
                return;
            }

            composer.PropertyChanged -= OnChanged;
            NextTurn(() =>
            {
                composer.Text = Fixtures.FirstSetText;
                NextTurn(() => composer.Text = Fixtures.SecondSetText);
            });
        }

        composer.PropertyChanged += OnChanged;
    }

    // The window's dispatcher runs what the UI thread gives it at once; this is once the key's own handling is over.
    private static void NextTurn(Action action) =>
        GLib.Functions.IdleAdd(GLib.Constants.PRIORITY_DEFAULT_IDLE, () =>
        {
            action();
            return false;
        });
}
