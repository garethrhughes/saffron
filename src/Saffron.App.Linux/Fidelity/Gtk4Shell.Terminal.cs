using System.ComponentModel;
using Saffron.Contracts.Fakes;
using Saffron.UI.Shell;
using Saffron.UI.Terminal;
using Saffron.UI.Threads;

namespace Saffron.App.Linux;

/// <summary>
/// Feature 0044: the terminal's fixtures as a user leaves them (the drawer open, the frame's three lines selected and attached), and the live one, whose
/// command begins and ends when <c>scripts/fidelity/drive_terminal.py</c> types its word.
/// </summary>
public sealed partial class Gtk4Shell
{
    // As often as the engine sends a command's output at most.
    private const uint TerminalOutputMilliseconds = 100;
    private const int TerminalLinesAtOnce = 6;

    private static void ShowTerminal(ShellViewModel shell, FakeWorld? world, string? fixture)
    {
        if (world is null || shell.Workspace is not { } workspace)
        {
            return;
        }

        switch (fixture)
        {
            case Fixtures.Terminal:
                WhenOpenThread(workspace, thread => OpenTerminal(thread, () =>
                {
                    SelectFramesLines(thread.Terminal);
                    thread.Terminal.SendSelectionCommand.Execute(null);
                    SelectFramesLines(thread.Terminal);
                }));
                break;
            case Fixtures.TerminalWaiting:
                WhenOpenThread(workspace, thread => OpenTerminal(thread, () => thread.Terminal.ToggleMaximiseCommand.Execute(null)));
                break;
            case Fixtures.TerminalWaitingLong:
            case Fixtures.TerminalWaitingTall:
            case Fixtures.TerminalWaitingUnseen:
                // Its command is too far up to be loaded: there is no tab, and no output to wait for.
                WhenOpenThread(workspace, thread =>
                {
                    thread.Terminal.Open();
                    thread.Terminal.ToggleMaximiseCommand.Execute(null);
                });
                break;
            case Fixtures.Fades:
                WhenOpenThread(workspace, thread =>
                {
                    // The tabs come once the thread's rows are read.
                    void OpenMiddle(object? sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs args)
                    {
                        if (thread.Terminal.Tabs.Count == Fixtures.ManyCommands)
                        {
                            thread.Terminal.Tabs.CollectionChanged -= OpenMiddle;
                            NextTurn(() => thread.Terminal.Tabs[Fixtures.ManyCommands / 2].SelectCommand.Execute(null));
                        }
                    }

                    thread.Terminal.Tabs.CollectionChanged += OpenMiddle;
                    thread.Terminal.Open();
                });
                break;
            case Fixtures.TerminalEmpty:
                WhenOpenThread(workspace, thread => thread.Terminal.Open());
                break;
            case Fixtures.TerminalLive:
                WhenOpenThread(workspace, thread => PlayWhenAsked(thread.Composer, world));
                break;
            default:
                break;
        }
    }

    private static void SelectFramesLines(TerminalViewModel terminal)
    {
        terminal.Press(Fixtures.TerminalFirstSelected, extends: false);
        terminal.DragTo(Fixtures.TerminalLastSelected);
    }

    // The drawer open, and what is done in it once the shown command's kept output was read.
    private static void OpenTerminal(ThreadViewModel thread, Action action)
    {
        TerminalViewModel terminal = thread.Terminal;
        terminal.Open();
        bool done = false;
        void Look()
        {
            if (done || terminal.Selected is not { Output.HasLines: true } tab)
            {
                return;
            }

            done = true;
            tab.Output.Rows.WasReset -= OnReset;
            tab.Output.Rows.Inserted -= OnInserted;
            terminal.PropertyChanged -= OnChanged;
            action();
        }

        // Its rows change before it has counted them.
        void OnReset() => NextTurn(Look);
        void OnInserted(int index, int count) => NextTurn(Look);
        void Watch(TerminalTab tab)
        {
            tab.Output.Rows.WasReset += OnReset;
            tab.Output.Rows.Inserted += OnInserted;
        }

        void OnChanged(object? sender, PropertyChangedEventArgs args)
        {
            if (args.PropertyName == nameof(TerminalViewModel.Selected) && terminal.Selected is { } shown)
            {
                Watch(shown);
                Look();
            }
        }

        terminal.PropertyChanged += OnChanged;
        if (terminal.Selected is { } first)
        {
            Watch(first);
        }

        Look();
    }

    private static void PlayWhenAsked(ComposerViewModel composer, FakeWorld world) =>
        composer.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName != nameof(ComposerViewModel.Text))
            {
                return;
            }

            if (composer.Text == Fixtures.TerminalStartWord)
            {
                NextTurn(() =>
                {
                    composer.Text = string.Empty;
                    world.Threads.Publish(Fixtures.MainThread, [.. Fixtures.TerminalCommandStarts]);
                    int lines = 0;
                    GLib.Functions.TimeoutAdd(GLib.Constants.PRIORITY_DEFAULT, TerminalOutputMilliseconds, () =>
                    {
                        lines += TerminalLinesAtOnce;
                        world.Threads.Publish(Fixtures.MainThread, Fixtures.TerminalOutput(lines));
                        return lines < Fixtures.TerminalLiveLines;
                    });
                });
            }
            else if (composer.Text == Fixtures.TerminalEndWord)
            {
                NextTurn(() =>
                {
                    composer.Text = string.Empty;
                    world.Threads.Publish(Fixtures.MainThread, [.. Fixtures.TerminalCommandEnds(world)]);
                });
            }
        };
}
