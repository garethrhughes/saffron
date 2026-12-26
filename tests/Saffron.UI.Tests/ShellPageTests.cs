using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;
using Saffron.Contracts.Fakes;
using Saffron.Contracts.Input;
using Saffron.Contracts.Shells;
using Saffron.Contracts.Threads;
using Saffron.UI.Controls;
using Saffron.UI.Design;
using Saffron.UI.Terminal;
using Saffron.UI.Tests.Support;
using Saffron.UI.Threads;
using Shouldly;
using Xunit;

namespace Saffron.UI.Tests;

/// <summary>
/// Feature 0045, AC-10a and AC-20: where the keys are, on the thread's page with its dialogs. The platform is stood in for: a widget has the keys or none has, and a shell gets them only when it
/// is asked to take them, as <c>TerminalHandler</c> has it. What GTK itself does is the drives' to show.
/// </summary>
[Collection(nameof(KeyboardStopTests))]
public sealed class ShellPageTests : IDisposable
{
    private static readonly ThreadId Id = new("shell-page");
    private static readonly KeyChord Enter = new(KeyModifiers.None, KeyNames.Enter);
    private static readonly KeyChord Escape = new(KeyModifiers.None, KeyNames.Escape);

    static ShellPageTests() => PopoverHeightTests.Prepare();

    private readonly Harness _harness = new();
    private readonly ThreadViewModel _thread;
    private readonly ThreadView _view;
    private readonly TerminalDrawer _drawer;

    // Held: a view knows its parent only as long as something else keeps it.
    private readonly ContentPage _page;

    /// <summary>What has the keys: a shell's view, a stop, a button or the message.</summary>
    private object? _keys;

    private double _width = 1136;

    private const string Message = "the message";

    public ShellPageTests()
    {
        ManualDispatch.Begin();
        KeyboardStop.FocusRequested = view =>
        {
            Give(view);
            return true;
        };
        DialogHost.CaptureFocus = () =>
        {
            object? had = _keys;
            return () =>
            {
                // A terminal takes no focus but its own way.
                if (had is null or ShellTerminal)
                {
                    return false;
                }

                Give(had);
                return true;
            };
        };
        (_thread, _view, _page) = _harness.Ui.Run(() =>
        {
            ThreadViewModel thread = new(_harness.Services, Id);
            thread.Apply(new ThreadDeltaBatch([new ThreadReset(new ThreadSnapshot(
                new ThreadHeader(Id, "Notes", new ThreadLocation(ThreadLocationKind.Scratchpad, "Scratchpad"), ThreadState.Done, ThreadStateReason.None, CanPause: false),
                [new ToolCallItem(1, "run", ToolKind.Command, "npm test", ToolCallStatus.Succeeded, null) { Run = new CommandRun("npm test", CommandState.Exited, 0, CommandActor.Agent, "developer"), CanRunAgain = true }],
                1, HasOlder: false, new ComposerState(SendBlock.None, [])))]));
            thread.Terminal.Open();
            ThreadView view = new() { BindingContext = thread };
            DialogHost host = new() { Presenter = _harness.Dialogs, FocusElsewhere = () => { Give(Message); return true; } };
            return (thread, view, new ContentPage { Content = new Grid { Children = { view, host } } });
        });
        _drawer = (TerminalDrawer)_view.FindByName("Drawer");
        Ui(_thread.Terminal.Shells.Activate);
    }

    // What the clipboard holds; null when its program doesn't answer.
    private string? _copied;

    public void Dispose()
    {
        KeyboardStop.Reset();
        DialogHost.CaptureFocus = null;
        Ui(() =>
        {
            foreach (ShellTerminal terminal in Terminals())
            {
                terminal.Release();
                terminal.Attach(null);
            }

            _thread.Dispose();
        });
        _harness.Dispose();
        ShellTerminal.Typing.ShouldBeNull();
    }

    private FakeUserShells Shells => _harness.World.Shells;

    private ShellsViewModel Tabs => _thread.Terminal.Shells;

    private void Ui(Action act) => _harness.Ui.Run(() => { act(); return 0; });

    private IReadOnlyList<ShellTerminal> Terminals() => [.. ((IVisualTreeElement)_page).GetVisualTreeDescendants().OfType<ShellTerminal>()];

    private ShellPane Pane(string name) => (ShellPane)_drawer.FindByName(name);

    // Puts the keys somewhere, as a platform does: what had them is told first.
    private void Give(object to)
    {
        object? had = _keys;
        _keys = to;
        if (had is ShellTerminal shell)
        {
            shell.SetKeys(false);
        }
        else if (had is View stop)
        {
            KeyboardStop.SetFocused(stop, false);
        }

        if (to is ShellTerminal now)
        {
            now.SetKeys(true);
        }
        else if (to is View view)
        {
            KeyboardStop.SetFocused(view, true);
        }
    }

    /// <summary>The next turns of the UI thread: a platform is made for each view that has none, and what was dispatched runs.</summary>
    private void Turn() => Ui(() =>
    {
        LaidOut.Attach(_view);
        foreach (ShellTerminal terminal in Terminals().Where(terminal => terminal.Session is null))
        {
            terminal.Attach(new Surface(() => Give(terminal), () => _copied, () => terminal.Shell is null));
        }

        ManualDispatch.Pump();
        ((IView)_view).Measure(_width, 850);
        ((IView)_view).Arrange(new Rect(0, 0, _width, 850));
        ManualDispatch.Pump();
    });

    // Turns of the UI thread as work comes for it.
    private async Task TurnsUntil(Func<bool> condition)
    {
        Turn();
        while (!condition())
        {
            await ManualDispatch.Queued();
            Turn();
        }
    }

    private async Task<ShellTabItem> OpenAsync()
    {
        int before = _harness.Ui.Run(() => Tabs.Tabs.Count);
        Ui(Tabs.Open);
        await _harness.Ui.Run(() => Tabs.Asked);
        await _harness.Ui.Until(() => Tabs.Tabs.Count > before && Tabs.Left is not null);
        Turn();
        return _harness.Ui.Run(() => Tabs.Tabs[^1]);
    }

    private ShellId? Typing => (_keys as ShellTerminal)?.Shell;

    [Fact]
    public async Task A_shell_the_user_opens_has_the_keys_and_its_bar_says_whose_it_is_and_where()
    {
        ShellTabItem tab = await OpenAsync();

        Typing.ShouldBe(tab.Id);
        (Pane("LeftPane").IsVisible, Pane("RightPane").IsVisible, ((View)_drawer.FindByName("CommandPane")).IsVisible).ShouldBe((true, false, false));
        string[] bar = [.. ((IVisualTreeElement)Pane("LeftPane").Bar).GetVisualTreeDescendants().OfType<Label>().Select(label => label.Text)];
        bar.ShouldBe(["YOUR SHELL", "~/project", ShellSentences.TypeHere]);
    }

    /// <summary>AC-10a: a tab that ends its life while the user types in it shows the next one, and what they type on goes nowhere.</summary>
    [Fact]
    public async Task A_tab_that_goes_gives_the_next_shell_no_keys()
    {
        await OpenAsync();
        ShellTabItem second = await OpenAsync();
        Typing.ShouldBe(second.Id);

        await Shells.CloseAsync(second.Id, endPrograms: true, CancellationToken.None);
        await _harness.Ui.Until(() => Tabs.Tabs.Count == 1);
        Turn();

        _keys.ShouldBe(Pane("LeftPane").Bar);
        Terminals().ShouldHaveSingleItem().Shell.ShouldBe(Tabs.Tabs[0].Id);
        ShellTerminal.Typing.ShouldBeNull();
    }

    /// <summary>Each view of a shell is let go of as soon as it isn't in view: a tab changed, Split undone, the drawer closed, another thread, the page gone.</summary>
    [Theory]
    [InlineData("another tab", 1)]
    [InlineData("split undone", 1)]
    [InlineData("the drawer closed", 0)]
    [InlineData("another thread", 0)]
    public async Task A_view_that_is_not_in_view_is_let_go_of(string how, int left)
    {
        await OpenAsync();
        ShellTabItem second = await OpenAsync();
        Ui(Tabs.Split);
        Ui(() =>
        {
            Tabs.Activate(DrawerPane.Right);
            Tabs.Look(Tabs.Tabs.Single(tab => tab != second));
        });
        if (how == "another tab")
        {
            Ui(Tabs.Split);
        }

        Turn();
        ShellTerminal[] before = [.. Terminals()];
        before.Length.ShouldBe(how == "another tab" ? 1 : 2);

        Ui(() =>
        {
            switch (how)
            {
                case "another tab":
                    Tabs.Look(Tabs.Tabs.Single(tab => tab != Tabs.Left));
                    break;
                case "split undone":
                    Tabs.Split();
                    break;
                case "the drawer closed":
                    _thread.Terminal.Close();
                    break;
                default:
                    _view.BindingContext = null;
                    break;
            }
        });

        ShellTerminal[] after = [.. Terminals()];
        after.Length.ShouldBe(left);
        before.Except(after).ShouldAllBe(gone => gone.Shell == null && gone.Session == null);
        Turn();
    }

    /// <summary>A question the user asked for: the very next key is its own, and No is what a Return gives.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task The_paste_question_has_the_keys_before_anything_else_can_be_typed(bool yes)
    {
        ShellTabItem tab = await OpenAsync();
        int pasted = 0;

        Ui(() =>
        {
            Tabs.AskPaste(tab.Id, new ShellPasteAsks("p1", "ls\n"), droppedTyping: false, () => pasted++);

            // Not on a later turn: no key can come between.
            Typing.ShouldBeNull();
            ShellTerminal.Typing.ShouldBeNull();
        });
        Turn();

        // Return, held since it was typed in the shell, answers nothing.
        _harness.Keyboard.IsRepeat = true;
        Ui(() => _harness.Keyboard.Press(Enter).ShouldBeTrue());
        Ui(() => _harness.Keyboard.Press(new KeyChord(KeyModifiers.None, KeyboardStop.Space)).ShouldBeTrue());
        _harness.Dialogs.Current.ShouldNotBeNull();
        _harness.Keyboard.IsRepeat = false;
        Ui(() =>
        {
            if (yes)
            {
                _harness.Dialogs.Choose(ShellDialogs.Yes);
            }
            else
            {
                _harness.Keyboard.Press(Enter);
            }
        });
        await _harness.Ui.Run(() => Tabs.Asked);
        Turn();

        pasted.ShouldBe(yes ? 1 : 0);

        // The dialog going gives the shell nothing; that is the paste's own to do.
        _keys.ShouldBe(Pane("LeftPane").Bar);
    }

    /// <summary>The view's own paste, asked about with a key typed after it: the yes goes to the shell of the question, and to no other.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_yes_to_a_paste_goes_to_the_shell_that_was_asked_about_or_to_none(bool isStillShown)
    {
        ManualDispatch.Begin();
        ShellTabItem other = await OpenAsync();
        ShellTabItem tab = await OpenAsync();
        ShellTerminal terminal = Terminals().Single(terminal => terminal.Shell == tab.Id);
        Shells.NextPasteAsks = true;
        _copied = "ls\n";
        Ui(() =>
        {
            terminal.Paste();
            terminal.Pressed(ShellKey.Of(ShellKeyName.Enter));
        });
        await TurnsUntil(() => _harness.Dialogs.Current is not null);
        _harness.Dialogs.Current!.Title.ShouldBe(ShellSentences.PasteTitle(tab.Label));
        _harness.Dialogs.Current.Body.Single().Text.ShouldContain(ShellSentences.TypingDropped);

        if (!isStillShown)
        {
            Ui(() => Tabs.Look(other));
            Turn();
        }

        object? keysWere = _keys;
        Ui(() => _harness.Dialogs.Choose(ShellDialogs.Yes));
        await _harness.Ui.Run(() => Tabs.Asked);
        Turn();

        Shells.Acts.OfType<FakeUserShells.TextPasted>().Where(act => act.Confirmed).Select(act => act.Shell).ShouldBe(isStillShown ? [tab.Id] : []);
        if (!isStillShown)
        {
            _keys.ShouldBe(keysWere);
        }
    }

    [Fact]
    public async Task A_paste_the_clipboard_gave_nothing_for_says_so()
    {
        ManualDispatch.Begin();
        ShellTabItem tab = await OpenAsync();

        Ui(() => Terminals().Single(terminal => terminal.Shell == tab.Id).Paste());
        await TurnsUntil(() => Tabs.HasNotice);

        Tabs.Notice.ShouldBe(ShellSentences.ClipboardSilent);
    }

    /// <summary>It may well run on: it isn't said to have ended, its close still asks, and Run again puts nothing where nobody sees it.</summary>
    [Fact]
    public async Task A_shell_that_cannot_be_shown_any_more_says_so_and_is_still_closed_with_the_question()
    {
        ManualDispatch.Begin();
        await OpenAsync();
        ShellTabItem tab = await OpenAsync();
        Shells.FailFrames(tab.Id);
        Ui(() => Terminals().Single(terminal => terminal.Shell == tab.Id).Drawn());
        await TurnsUntil(() => tab.IsLost);

        (tab.State, tab.Tab.IsRunning).ShouldBe((ShellSentences.Lost, true));
        SemanticProperties.GetDescription(Pane("LeftPane").Bar).ShouldEndWith(ShellSentences.Lost);
        Ui(() => Tabs.RunAgain(1));
        await _harness.Ui.Run(() => Tabs.Asked);
        Shells.RunAgains.Single().Shown.ShouldBeNull();

        // Shown again, it is watched anew.
        Shells.ShowFramesAgain(tab.Id);
        Ui(() => Tabs.Look(Tabs.Tabs.Single(other => other != tab)));
        Turn();
        Ui(() => Tabs.Look(tab));
        Turn();
        (tab.IsLost, tab.State).ShouldBe((false, ShellSentences.TypeHere));

        Shells.SetPrograms(tab.Id, "make");
        Ui(() => Tabs.Close(tab));
        await _harness.Ui.Until(() => _harness.Dialogs.Current is not null);
        _harness.Dialogs.Current!.Title.ShouldBe(ShellSentences.CloseTitle(tab.Label));
        Ui(() => _harness.Dialogs.Choose(0));
        await _harness.Ui.Run(() => Tabs.Asked);
    }

    /// <summary>AC-10a: a dialog Saffron opens by itself waits, and what is typed goes on to the shell.</summary>
    [Fact]
    public async Task A_dialog_nobody_asked_for_leaves_the_keys_in_the_shell_until_the_user_comes_for_it()
    {
        ShellTabItem tab = await OpenAsync();
        Ui(() => _ = _harness.Dialogs.ShowAsync(ShellDialogs.StillRunning("sudo is running still.")));
        Turn();
        Typing.ShouldBe(tab.Id);

        // Ctrl+` in the shell goes to it.
        Ui(_thread.Terminal.LeaveShell);
        Turn();

        Typing.ShouldBeNull();
        _harness.Dialogs.Current.ShouldNotBeNull();
        Ui(() => _harness.Keyboard.Press(Escape));
        Turn();
        _keys.ShouldBe(Pane("LeftPane").Bar);
    }

    /// <summary>It is closed with the pointer, which took the keys: they don't come back into the shell by that.</summary>
    [Fact]
    public async Task Closing_a_dialog_by_its_button_gives_the_shell_nothing()
    {
        await OpenAsync();
        Ui(() => _ = _harness.Dialogs.ShowAsync(ShellDialogs.StillRunning("sudo is running still.")));
        Turn();

        Ui(() =>
        {
            Give("the dialog's button");
            _harness.Dialogs.Choose(0);
        });
        Turn();

        _keys.ShouldBe(Pane("LeftPane").Bar);
    }

    /// <summary>An approval, a finished command, a changed tab: shown, and the keys stay.</summary>
    [Fact]
    public async Task What_comes_by_itself_moves_no_keys()
    {
        ShellTabItem tab = await OpenAsync();
        ApprovalCard card = new(90, 89, "run", ToolKind.Command, "npm install", "It adds a dependency.", "Every command asks first in this thread.", ApprovalOfferKind.Exact, null, 0);
        CommandRun run = new("make", CommandState.Running, null, CommandActor.Agent, "developer");

        Ui(() => _thread.Apply(new ThreadDeltaBatch(
        [
            new HeaderChanged(new ThreadHeader(Id, "Notes", new ThreadLocation(ThreadLocationKind.Scratchpad, "Scratchpad"), ThreadState.NeedsYou, ThreadStateReason.None, CanPause: true)),
            new ApprovalChanged(card),
            new ItemsAppended([new ToolCallItem(5, "run", ToolKind.Command, "make", ToolCallStatus.Running, null) { Run = run }]),
            new ItemReplaced(new ToolCallItem(5, "run", ToolKind.Command, "make", ToolCallStatus.Succeeded, null) { Run = run with { State = CommandState.Exited, ExitCode = 0 } }),
        ])));
        Shells.Change(tab.Id, now => now with { AgentWorking = true });
        await _harness.Ui.Until(() => tab.Tab.AgentWorking);
        await Shells.OpenAsync(new ShellOpenRequest(Id, new ShellSize(80, 24)), CancellationToken.None);
        await _harness.Ui.Until(() => Tabs.Tabs.Count == 2);
        Turn();

        Typing.ShouldBe(tab.Id);
        Tabs.Left.ShouldBe(tab);
    }

    /// <summary>AC-20: the line is over the place that has the keys, and there is none without Split.</summary>
    [Fact]
    public async Task The_accent_is_over_the_place_with_the_keys()
    {
        await OpenAsync();
        List<string> over = [Accent()];
        Ui(Tabs.Split);
        Turn();
        over.Add(Accent());
        Ui(() => KeyboardStop.Focus((View)_drawer.FindByName("TextStop")));
        Turn();
        over.Add(Accent());
        Ui(() => Give(Message));
        Turn();
        over.Add(Accent());

        over.ShouldBe(["none", "shell", "commands", "none"]);
        Tabs.Active.ShouldBe(DrawerPane.Right);

        string Accent() => (Line(Pane("LeftPane")), ((View)_drawer.FindByName("CommandAccent")).IsVisible) switch
        {
            (true, false) => "shell",
            (false, true) => "commands",
            (false, false) => "none",
            _ => "both",
        };

        static bool Line(ShellPane pane) => ((IVisualTreeElement)pane).GetVisualTreeDescendants().OfType<BoxView>().Single(line => DesignId.GetId(line) == "div:split-accent").IsVisible;
    }

    [Fact]
    public async Task Side_by_side_each_has_half_and_alone_the_whole()
    {
        await OpenAsync();
        List<(double X, double Width)> places = [Place("LeftPane")];
        Ui(Tabs.Split);
        Turn();
        places.Add(Place("LeftPane"));
        places.Add(Place("CommandPane"));

        places.ShouldBe([(0, 1136), (0, 567.5), (568.5, 567.5)]);

        (double, double) Place(string name) => ((View)_drawer.FindByName(name)).Frame is var frame ? (frame.X, frame.Width) : default;
    }

    /// <summary>The panel over the thread leaves no room for two.</summary>
    [Fact]
    public async Task Split_goes_while_the_panel_lies_over_the_thread()
    {
        _width = 656;
        _harness.World.Threads.AddThread(
            new ThreadHeader(Id, "Notes", new ThreadLocation(ThreadLocationKind.Scratchpad, "Scratchpad"), ThreadState.Done, ThreadStateReason.None, CanPause: false),
            [new ToolCallItem(1, "run", ToolKind.Command, "npm test", ToolCallStatus.Succeeded, null) { Run = new CommandRun("npm test", CommandState.Exited, 0, CommandActor.Agent, "developer") }],
            new ComposerState(SendBlock.None, []));
        Ui(_thread.Activate);
        await OpenAsync();
        List<bool> offered = [Tabs.OffersSplit];
        Ui(_thread.ToggleChangesCommand.Execute, null);
        Turn();
        offered.Add(Tabs.OffersSplit);
        Ui(_thread.ToggleChangesCommand.Execute, null);
        Turn();
        offered.Add(Tabs.OffersSplit);

        offered.ShouldBe([true, false, true]);
    }

    private void Ui(Action<object?> act, object? with) => Ui(() => act(with));

    /// <summary>AC-10: closing the drawer from inside a shell gives the message the keys.</summary>
    [Fact]
    public async Task Closing_the_drawer_from_a_shell_goes_to_the_message_not_to_another_shell()
    {
        await OpenAsync();

        Ui(_thread.ToggleTerminal);
        Turn();

        Typing.ShouldBeNull();
        Terminals().ShouldBeEmpty();
        ShellTerminal.Typing.ShouldBeNull();
    }

    private sealed class Surface(Action takes, Func<string?> copied, Func<bool> isLetGo) : IShellSurface
    {
        public void Show(ShellPicture picture)
        {
        }

        public void Clear()
        {
        }

        public void WatchFailed(string type)
        {
        }

        // Release() takes the platform's side away; here there is none that would.
        public void NotReleased() => isLetGo().ShouldBeTrue("A shell's view was left without Release().");

        public void Speak(ShellSpoken spoken)
        {
        }

        public bool TakeFocus()
        {
            takes();
            return true;
        }

        public Task<string?> ReadAsync(ShellClipboard clipboard, CancellationToken cancellationToken) => copied() is { } text ? Task.FromResult<string?>(text) : Task.FromException<string?>(new TimeoutException());

        public void Write(ShellClipboard clipboard, string text)
        {
        }
    }
}
