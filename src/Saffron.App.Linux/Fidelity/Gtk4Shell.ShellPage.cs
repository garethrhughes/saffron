using Saffron.Contracts.Fakes;
using Saffron.Contracts.Shells;
using Saffron.Contracts.Threads;
using Saffron.UI.Controls;
using Saffron.UI.Shell;
using Saffron.UI.Terminal;
using Saffron.UI.Threads;

namespace Saffron.App.Linux;

/// <summary>
/// Feature 0045, stream C: the drawer with the user's shells as the window builds it, for <c>scripts/fidelity/check-geometry.sh</c> and <c>check-shell-page.sh</c>. The engine is the fake; what
/// reaches a shell is made up, and is written in the run's own folder, never in a log.
/// </summary>
public sealed partial class Gtk4Shell
{
    private const string ActsFile = "acts";

    /// <summary>The screens of the fixture's shells: the frame's picture, and for the drive one that writes down what reaches it.</summary>
    internal static IShellScreens ScreensOf(FakeWorld world, string fixture, string? folder) => fixture switch
    {
        Fixtures.ShellPageLive when folder is not null => new PageScreens(world, Path.Combine(folder, ActsFile)),
        Fixtures.ShellPage or Fixtures.ShellPageSplit or Fixtures.ShellPageRunAgain or Fixtures.ShellPageBusy => new ShownScreens(world.Shells, Fixtures.FramesShell),
        _ => world.Shells,
    };

    private static void ShowShellPage(ShellViewModel shell, FakeWorld? world, string? fixture)
    {
        if (world is null || shell.Workspace is not { } workspace)
        {
            return;
        }

        switch (fixture)
        {
            case Fixtures.ShellPage:
                WhenOpenThread(workspace, thread => OpenTerminal(thread, () => OpenAShell(thread.Terminal, () => { })));
                break;
            case Fixtures.ShellPageBusy:
                WhenOpenThread(workspace, thread => OpenTerminal(thread, () => OpenAShell(thread.Terminal, () => world.Shells.SetPrograms(thread.Terminal.Shells.Tabs[0].Id, "vim"))));
                break;
            case Fixtures.ShellPageSplit:
                WhenOpenThread(workspace, thread => OpenTerminal(thread, () => OpenAShell(thread.Terminal, () =>
                {
                    thread.Terminal.Shells.SplitCommand.Execute(null);
                    SelectFramesLines(thread.Terminal);
                    thread.Terminal.SendSelectionCommand.Execute(null);
                    SelectFramesLines(thread.Terminal);
                })));
                break;
            case Fixtures.ShellPageRunAgain:
                WhenOpenThread(workspace, thread => OpenTerminal(thread, () => OpenAShell(thread.Terminal, () =>
                {
                    world.Shells.NextRunAgain = new RunAgainAsksText(
                        "text", Fixtures.ShellRunAgainText, RunAgainReasons.SeveralLines | RunAgainReasons.NotAscii | RunAgainReasons.HistoryExpansion, thread.Terminal.Shells.Tabs[0].Id)
                    { Codes = Fixtures.ShellRunAgainCodes };
                    thread.Terminal.RunAgainCommand.Execute(null);
                })));
                break;
            case Fixtures.ShellPageLive:
                WhenOpenThread(workspace, thread =>
                {
                    PageScreens screens = (PageScreens)thread.Terminal.Shells.Screens!;
                    screens.Told += sentence => NextTurn(() => _ = workspace.Dialogs.TellAsync(ShellDialogs.StillRunning(sentence)));

                    // As the pull request's: it starts in its field, and nobody asked for it at that moment.
                    screens.TokenAsked += answered => NextTurn(async () => answered(await workspace.Dialogs.AskAsync(new DialogRequest(
                        "Add a token", [], [], [new DialogButton("Cancel", DialogButtonKind.Ghost), new DialogButton("Save token", DialogButtonKind.Filled)],
                        FocusedButton: 0, CancelButton: 0, Field: new DialogField("Token", IsPassword: true, SubmitButton: 1)))));
                });

                break;
            default:
                break;
        }
    }

    private static void OpenAShell(TerminalViewModel terminal, Action then)
    {
        bool done = false;
        terminal.Shells.Arranged += () =>
        {
            if (!done && terminal.Shells.Left is not null)
            {
                done = true;
                NextTurn(then);
            }
        };
        terminal.Shells.OpenCommand.Execute(null);
    }

    /// <summary>For the page's drive: each thing that reaches a shell, by its number, and what is typed after a slash, up to Return, happens in the fake engine.</summary>
    private sealed class PageScreens(FakeWorld world, string file) : ShownScreens(world.Shells, Fixtures.FramesShell)
    {
        private readonly Lock _gate = new();
        private string _typed = string.Empty;

        // What happens as the shell loses the keyboard: the window has gone to the back.
        private Action? _atBlur;

        /// <summary>Saffron is to open a dialog by itself.</summary>
        public event Action<string>? Told;

        /// <summary>A dialog with a field is to open by itself; and what it was answered.</summary>
        public event Action<Action<DialogAnswer>>? TokenAsked;

        public override void Resize(ShellId shell, ShellSize size)
        {
            Write(shell, $"size {size.Columns}x{size.Rows}");
            base.Resize(shell, size);
            Shells.SetSelectionText(shell, "src/core/session.ts\nsrc/providers/provider.ts");
        }

        public override void SetFocus(ShellId shell, bool focused)
        {
            Write(shell, focused ? "focus" : "blur");
            if (!focused && _atBlur is { } act)
            {
                _atBlur = null;
                act();
            }
        }

        public override void SendText(ShellId shell, string text) => Write(shell, $"text {text}");

        public override void SendKey(ShellId shell, ShellKey key)
        {
            Write(shell, key.Name == ShellKeyName.Character ? $"key {key.Text}" : $"key {key.Name}");
            if (key.Scrolls)
            {
                base.SendKey(shell, key);
            }
            else if (key.Name == ShellKeyName.Character)
            {
                _typed += key.Text;
            }
            else if (key.Name == ShellKeyName.Enter)
            {
                string typed = _typed;
                _typed = string.Empty;
                Do(shell, typed);
            }
        }

        public override async Task<ShellPasteResult> PasteAsync(ShellId shell, string text, CancellationToken cancellationToken)
        {
            ShellPasteResult result = await base.PasteAsync(shell, text, cancellationToken).ConfigureAwait(false);
            Write(shell, result is ShellPasted ? "pasted" : "paste-asks");
            return result;
        }

        public override async Task<ShellPasteResult> ConfirmPasteAsync(ShellId shell, string question, CancellationToken cancellationToken)
        {
            ShellPasteResult result = await base.ConfirmPasteAsync(shell, question, cancellationToken).ConfigureAwait(false);
            Write(shell, "confirmed");
            return result;
        }

        private void Do(ShellId shell, string typed)
        {
            switch (typed)
            {
                case "/paste":
                    Shells.NextPasteAsks = true;
                    break;
                case "/again":
                    Shells.NextRunAgain = new RunAgainAsksText("text", Fixtures.ShellRunAgainText, RunAgainReasons.SeveralLines, shell) { Codes = Fixtures.ShellRunAgainCodes };
                    break;
                case "/folder":
                    Shells.NextOpen = new ShellFolderAsks(new ShellFolderQuestion("folder", ShellFolderFinding.Repository, "~/orchard", OffersHome: true));
                    break;
                case "/vim":
                    Shells.SetPrograms(shell, "vim");
                    break;
                case "/sudo":
                    Shells.NextStillRunning = new ShellPrograms(["sudo"], 0);
                    break;
                case "/blind":
                    Shells.LookTakes = new TaskCompletionSource().Task;
                    break;
                case "/long":
                    Shells.Show(shell, frame => frame with { EndLine = frame.TopLine + 200, TopLine = frame.TopLine + 200 - frame.Size.Rows });
                    break;
                case "/exit":
                    Shells.End(shell);
                    break;
                case "/gone":
                    _ = Shells.CloseAsync(shell, endPrograms: true, CancellationToken.None);
                    break;
                case "/card":
                    world.Threads.Publish(Fixtures.MainThread, new ApprovalChanged(Fixtures.ShellsCard));
                    break;
                case "/uncard":
                    world.Threads.Publish(Fixtures.MainThread, new ApprovalChanged(Card: null));
                    break;
                case "/token":
                    AskToken(shell);
                    break;
                case "/away":
                    _atBlur = () => AskToken(shell);
                    break;
                case "/awaygone":
                    _atBlur = () =>
                    {
                        AskToken(shell);
                        NextTurn(() => _ = Shells.CloseAsync(shell, endPrograms: true, CancellationToken.None));
                    };
                    break;
                case "/tell":
                    Told?.Invoke("sudo is still running.");
                    break;
                default:
                    return;
            }

            Write(shell, "did " + typed);
        }

        private void AskToken(ShellId shell) => TokenAsked?.Invoke(answer => Write(shell, FormattableString.Invariant($"answered {answer.Button}")));

        private void Write(ShellId shell, string act)
        {
            lock (_gate)
            {
                File.AppendAllText(file, FormattableString.Invariant($"{shell.Value} {act}\n"));
            }
        }
    }
}
