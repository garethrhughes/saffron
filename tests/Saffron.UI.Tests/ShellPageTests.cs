using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;
using Saffron.Contracts.Fakes;
using Saffron.Contracts.Input;
using Saffron.Contracts.Shells;
using Saffron.Contracts.Threads;
using Saffron.UI.Controls;
using Saffron.UI.Design;
using Saffron.UI.Infrastructure;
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
    private readonly ThreadMemory _memory = new();
    private readonly ThreadViewModel _thread;
    private readonly ThreadView _view;
    private readonly TerminalDrawer _drawer;

    // Held: a view knows its parent only as long as something else keeps it.
    private readonly ContentPage _page;

    /// <summary>What has the keys: a shell's view, a stop, a button or the message.</summary>
    private object? _keys;

    // What asked the platform for the keyboard.
    private readonly List<VisualElement> _askedForKeys = [];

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
        KeyboardFocus.HolderInPlatform = () => _keys;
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
            ThreadViewModel thread = new(_harness.Services, Id, memory: _memory);
            thread.Apply(Loaded);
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
        KeyboardFocus.HolderInPlatform = null;
        KeyboardFocus.IsInPlatform = null;
        KeyboardFocus.KeepOutInPlatform = null;
        KeyboardFocus.LeaveInPlatform = null;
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

    // The thread as its page gets it: one command ran.
    private static ThreadDeltaBatch Loaded => new ThreadDeltaBatch([new ThreadReset(new ThreadSnapshot(
            new ThreadHeader(Id, "Notes", new ThreadLocation(ThreadLocationKind.Scratchpad, "Scratchpad"), ThreadState.Done, ThreadStateReason.None, CanPause: false),
            [new ToolCallItem(1, "run", ToolKind.Command, "npm test", ToolCallStatus.Succeeded, null) { Run = new CommandRun("npm test", CommandState.Exited, 0, CommandActor.Agent, "developer"), CanRunAgain = true }],
            1, HasOlder: false, new ComposerState(SendBlock.None, [])))]);

    private FakeUserShells Shells => _harness.World.Shells;

    private ShellsViewModel Tabs => _thread.Terminal.Shells;

    private void Ui(Action act) => _harness.Ui.Run(() => { act(); return 0; });

    private IReadOnlyList<ShellTerminal> Terminals() => [.. ((IVisualTreeElement)_page).GetVisualTreeDescendants().OfType<ShellTerminal>()];

    private ShellPane Pane(string name) => (ShellPane)_drawer.FindByName(name);

    // Puts the keys somewhere, as a platform does: what had them is told first.
    private void Give(object? to)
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

        KeyboardFocus.HasMoved();
    }

    /// <summary>The next turns of the UI thread: a platform is made for each view that has none, and what was dispatched runs.</summary>
    private void Turn() => Ui(() =>
    {
        LaidOut.Attach(_view, _askedForKeys.Add);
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
        bar.ShouldBe(["YOUR SHELL", "~/project · you type here"]);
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

    // ---- What comes later than the press (infosec over stream C, P-1) ----

    /// <summary>A shell can be ten seconds in coming. Whatever the user went to meanwhile keeps the keys: their next Return is for that.</summary>
    [Theory]
    [InlineData("run again", "a card's button", false)]
    [InlineData("run again", "a card's button", true)]
    [InlineData("run again", "a dialog", false)]
    [InlineData("run again", "a dialog", true)]
    [InlineData("run again", "nothing", false)]
    [InlineData("run again", "nothing", true)]
    [InlineData("run again", "the event log's filter", false)]
    [InlineData("run again", "the event log's filter", true)]
    [InlineData("run again", "the commit message", false)]
    [InlineData("run again", "the commit message", true)]
    [InlineData("plus", "a card's button", false)]
    [InlineData("plus", "a card's button", true)]
    [InlineData("plus", "a dialog", false)]
    [InlineData("plus", "a dialog", true)]
    [InlineData("take over", "a card's button", false)]
    [InlineData("take over", "a dialog", true)]
    [InlineData("take over", "the commit message", false)]
    public async Task A_shell_that_comes_late_is_shown_and_takes_the_keys_from_nothing(string press, string went, bool atTheLastMoment)
    {
        if (press == "run again")
        {
            await OpenAsync();
        }

        object? place = went switch
        {
            "nothing" => null,
            "the event log's filter" => ((VisualElement)_view.FindByName("EventsPanel")).FindByName("Filter"),
            "the commit message" => ((VisualElement)_view.FindByName("CommitPanel")).FindByName("MessageEditor"),
            _ => went,
        };
        Ui(() => Give("the button pressed"));
        TaskCompletionSource comes = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Shells.StartTakes = comes.Task;
        Ui(() =>
        {
            switch (press)
            {
                case "run again":
                    Tabs.RunAgain(1);
                    break;
                case "plus":
                    Tabs.Open();
                    break;
                default:
                    _thread.Terminal.TakeOver();
                    break;
            }
        });
        if (!atTheLastMoment)
        {
            Go();
        }

        comes.SetResult();
        await _harness.Ui.Run(() => Tabs.Asked);
        await _harness.Ui.Until(() => Tabs.Left is not null);
        if (atTheLastMoment)
        {
            Go();
        }

        Turn();
        Turn();

        Terminals().ShouldHaveSingleItem();
        ShellTerminal.Typing.ShouldBeNull();
        if (went != "a dialog")
        {
            _keys.ShouldBe(place);
        }

        // Nor when the dialog goes.
        Ui(() => _harness.Dialogs.Cancel());
        Turn();
        ShellTerminal.Typing.ShouldBeNull();

        void Go() => Ui(() =>
        {
            if (went == "a dialog")
            {
                _ = _harness.Dialogs.ShowAsync(ShellDialogs.StillRunning("sudo") with { IsAskedFor = true });
            }
            else
            {
                Give(place);
            }
        });
    }

    /// <summary>A dialog nobody asked for leaves the shell its keys, until its text is selected: Ctrl+C is then for that, not an interrupt for the shell (feature 0048, AC-20).</summary>
    [Fact]
    public async Task Selecting_text_of_a_dialog_that_came_by_itself_takes_the_keys_from_the_shell()
    {
        ShellTerminal terminal = await PlacedAsync();
        DialogHost host = _harness.Ui.Run(() => ((IVisualTreeElement)_page).GetVisualTreeDescendants().OfType<DialogHost>().Single());
        Ui(() => _ = _harness.Dialogs.ShowAsync(ShellDialogs.StillRunning("sudo") with { IsAskedFor = false }));
        Turn();
        ShellTerminal.Typing.ShouldBe(terminal);
        Selecting.ShownPlace dialog = new(_harness, host, () => host.TextSurface, 900, 600);
        dialog.Settle();

        Point start = dialog.PointOf("sudo");
        List<bool> keptOut = [];
        KeyboardFocus.KeepOutInPlatform = (_, isOut) => keptOut.Add(isOut);
        dialog.Drag(start, start with { X = start.X + 30 });

        ShellTerminal.Typing.ShouldBeNull();
        keptOut.ShouldBe([true], "the page behind can't have them from now on");
        _harness.Ui.Run(() => host.Selection!.Exists).ShouldBeTrue();
        (await dialog.CopyAsync()).ShouldNotBeEmpty();
    }

    /// <summary>Infosec M-1: the shell keeps its keys from a dialog nobody asked for. When it loses them the dialog has them, and never the page behind it.</summary>
    [Fact]
    public async Task Keys_that_the_shell_loses_under_a_dialog_go_to_the_dialog()
    {
        ShellTerminal terminal = await PlacedAsync();
        List<bool> keptOut = [];
        KeyboardFocus.IsInPlatform = view => ReferenceEquals(_keys, view);
        KeyboardFocus.KeepOutInPlatform = (_, isOut) => keptOut.Add(isOut);
        DialogHost host = _harness.Ui.Run(() => ((IVisualTreeElement)_page).GetVisualTreeDescendants().OfType<DialogHost>().Single());
        Ui(() => _ = _harness.Dialogs.ShowAsync(ShellDialogs.StillRunning("sudo") with { IsAskedFor = false }));
        Turn();
        (ShellTerminal.Typing, keptOut.Count).ShouldBe((terminal, 0));

        // The window went to the back: the keyboard is still there when it comes again.
        Ui(() => terminal.SetKeys(false));
        Turn();
        keptOut.ShouldBeEmpty();
        Ui(() => terminal.SetKeys(true));

        VisualElement? asked = null;
        foreach (View button in host.Buttons)
        {
            button.FocusRequested(() => asked = button);
        }

        Ui(() => Give(Message));
        Turn();

        keptOut.ShouldBe([true]);
        asked.ShouldBe(host.Buttons[_harness.Dialogs.Current!.CancelButton]);
        Ui(() => _harness.Dialogs.Cancel());
        keptOut.ShouldBe([true, false]);
    }

    /// <summary>
    /// Infosec L-3: what the user goes on typing as the shell ends was for the shell. A dialog's field would take it, and Enter would save it as the token; the button that says no does
    /// nothing with it, and Enter is not taken for a yes for a moment.
    /// </summary>
    [Fact]
    public async Task What_is_typed_on_as_a_shell_ends_under_a_dialog_is_not_the_fields()
    {
        ShellTerminal terminal = await PlacedAsync();
        KeyboardFocus.IsInPlatform = view => ReferenceEquals(_keys, view);
        DialogHost host = _harness.Ui.Run(() => ((IVisualTreeElement)_page).GetVisualTreeDescendants().OfType<DialogHost>().Single());
        DialogRequest request = new(
            "Add a token", [], [], [new DialogButton("Cancel", DialogButtonKind.Ghost), new DialogButton("Save", DialogButtonKind.Filled)], 0, 0, Field: new DialogField("Token", IsPassword: true, SubmitButton: 1));
        Task<DialogAnswer> asked = null!;
        Ui(() => asked = _harness.Dialogs.AskAsync(request));
        Turn();
        _harness.Time.Advance(CardPointerGuard.Length);
        VisualElement? given = null;
        host.Buttons[0].FocusRequested(() => given = host.Buttons[0]);
        host.Field!.FocusRequested(() => given = host.Field);

        // The platform draws the view no more, and it had the keys.
        _keys = null;
        Ui(() => terminal.Attach(null));
        Turn();

        (given, _harness.Dialogs.FieldFocused, _harness.Dialogs.FocusIndex).ShouldBe((host.Buttons[0], false, 0));
        _harness.Ui.Run(() => _harness.Dialogs.Press(1)).ShouldBeFalse();
        asked.IsCompleted.ShouldBeFalse();
        Ui(() => _harness.Dialogs.Cancel());
    }

    /// <summary>A press in the field, on the checkbox or on a finding comes for the dialog: the keyboard stays there, and is not handed to the no as when the shell ends.</summary>
    [Theory]
    [InlineData("field")]
    [InlineData("checkbox")]
    [InlineData("finding")]
    public async Task A_press_on_a_stop_of_a_dialog_takes_the_keys_from_the_shell(string on)
    {
        _ = await PlacedAsync();
        List<bool> keptOut = [];
        KeyboardFocus.IsInPlatform = view => ReferenceEquals(_keys, view);
        KeyboardFocus.KeepOutInPlatform = (_, isOut) => keptOut.Add(isOut);
        DialogHost host = _harness.Ui.Run(() => ((IVisualTreeElement)_page).GetVisualTreeDescendants().OfType<DialogHost>().Single());
        DialogRequest request = new(
            "Add a token", [], [], [new DialogButton("Cancel", DialogButtonKind.Ghost), new DialogButton("Save", DialogButtonKind.Filled)], 0, 0,
            Check: new DialogCheck("Remember it", "On this computer.", IsChecked: false),
            Findings: [new DialogFinding(DialogFindingMark.Warn, 1, "one", ["a"])],
            Field: new DialogField("Token", IsPassword: true, SubmitButton: 1));
        Task<DialogAnswer> asked = null!;
        Ui(() => asked = _harness.Dialogs.AskAsync(request));
        Turn();
        _harness.Time.Advance(CardPointerGuard.Length);
        List<VisualElement> given = [];
        LaidOut.Attach(host, given.Add);
        Selecting.ShownPlace dialog = new(_harness, host, () => host.TextSurface, 900, 600);
        dialog.Settle();
        ContentButton[] others = [.. ((IVisualTreeElement)host).GetVisualTreeDescendants().OfType<ContentButton>().Where(button => button.IsVisible)];
        VisualElement stop = on switch { "field" => host.Field!, "checkbox" => others[^1], _ => others[0] };
        given.Clear();

        dialog.Press(dialog.MiddleOf(stop));
        ShellTerminal.Typing.ShouldBeNull("before what was pressed gets the keyboard");
        Ui(() => Give(stop));
        Turn();

        given.ShouldNotContain(host.Buttons[0]);
        keptOut.Count.ShouldBe(1);
        Ui(() => _harness.Keyboard.Press(new KeyChord(KeyModifiers.None, KeyNames.Enter)));
        (asked.IsCompleted, _harness.Dialogs.IsChecked, _harness.Dialogs.OpenFindings.Count).ShouldBe(on switch
        {
            "field" => (true, false, 0),
            "checkbox" => (false, true, 0),
            _ => (false, false, 1),
        });
        Ui(() => _harness.Dialogs.Cancel());
    }

    /// <summary>
    /// The shell that had the keys is gone, and its bar with it. What the user types on was for the shell: closing the dialog gives it to nothing (infosec L-5), as in the message the
    /// second Enter would send it to the provider, and not to whatever the platform finds, which the next key would press. Only one who pressed in the dialog gets the message.
    /// </summary>
    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(false, true)]
    public async Task After_a_dialog_the_keys_of_a_shell_that_is_gone_go_to_its_bar_or_nowhere(bool hasBar, bool isPressed)
    {
        ShellTerminal terminal = await PlacedAsync();
        KeyboardFocus.LeaveInPlatform = () => Give(null);
        DialogHost host = _harness.Ui.Run(() => ((IVisualTreeElement)_page).GetVisualTreeDescendants().OfType<DialogHost>().Single());
        Ui(() => _ = _harness.Dialogs.ShowAsync(ShellDialogs.StillRunning("sudo") with { IsAskedFor = false }));
        Turn();
        _keys = null;
        Ui(() => terminal.SetKeys(false));

        // The platform says yes to a hidden bar too, and then gives the keys to something else.
        Ui(() => Pane("LeftPane").IsVisible = hasBar);
        Turn();
        Ui(() => Give(host.Buttons[0]));
        if (isPressed)
        {
            Selecting.ShownPlace dialog = new(_harness, host, () => host.TextSurface, 900, 600);
            dialog.Settle();
            dialog.Press(new Point(2, 2));
        }

        Ui(() => _harness.Dialogs.Cancel());

        _keys.ShouldBe(hasBar ? Pane("LeftPane").Bar : isPressed ? Message : null);
    }

    /// <summary>
    /// Infosec L-7: GTK gives the keyboard to the window's first stop once it has drawn, when what had it was hidden, also if it was taken away after that. So it goes while the dialog is
    /// still there.
    /// </summary>
    [Fact]
    public async Task The_keyboard_is_left_before_the_dialog_that_has_it_is_hidden()
    {
        ShellTerminal terminal = await PlacedAsync();
        DialogHost host = _harness.Ui.Run(() => ((IVisualTreeElement)_page).GetVisualTreeDescendants().OfType<DialogHost>().Single());
        List<(bool IsVisible, int Buttons)> left = [];
        KeyboardFocus.LeaveInPlatform = () => left.Add((host.IsVisible, host.Buttons.Count));
        Ui(() => _ = _harness.Dialogs.ShowAsync(ShellDialogs.StillRunning("sudo") with { IsAskedFor = false }));
        Turn();
        _keys = null;
        Ui(() => terminal.SetKeys(false));
        Ui(() => Pane("LeftPane").IsVisible = false);
        Turn();

        Ui(() => _harness.Dialogs.Cancel());

        left.ShouldBe([(true, 1)]);
        host.IsVisible.ShouldBeFalse();
    }

    /// <summary>Nobody presses the padding of a dialog but to come to it: a token pasted next is not for the shell, which would run it at the next Return.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_press_anywhere_on_a_dialog_takes_the_keys_from_the_shell(bool isSecond)
    {
        _ = await PlacedAsync();
        DialogHost host = _harness.Ui.Run(() => ((IVisualTreeElement)_page).GetVisualTreeDescendants().OfType<DialogHost>().Single());
        Ui(() => _ = _harness.Dialogs.ShowAsync(ShellDialogs.StillRunning("sudo") with { IsAskedFor = false }));
        Turn();
        List<VisualElement> given = [];
        LaidOut.Attach(host, given.Add);
        Selecting.ShownPlace dialog = new(_harness, host, () => host.TextSurface, 900, 600);
        dialog.Settle();
        given.Clear();

        _ = isSecond ? dialog.PressSecond(new Point(2, 2)) : dialog.Press(new Point(2, 2)) == TextPress.Selects;

        ShellTerminal.Typing.ShouldBeNull();
        given.ShouldBe([host.Buttons[_harness.Dialogs.FocusIndex]]);
        Ui(() => _harness.Dialogs.Cancel());
    }

    /// <summary>
    /// Infosec L-6: with the window at the back no shell has the keys, but it gets them again as the window comes forward. A dialog that nobody asked for leaves it those too: the user
    /// comes back and types on in the shell, and not in the dialog's field, where Enter would save it.
    /// </summary>
    [Fact]
    public async Task A_dialog_that_opens_while_the_window_is_at_the_back_leaves_the_shell_its_keys()
    {
        ShellTerminal terminal = await PlacedAsync();
        KeyboardFocus.IsInPlatform = view => ReferenceEquals(_keys, view);
        List<bool> keptOut = [];
        KeyboardFocus.KeepOutInPlatform = (_, isOut) => keptOut.Add(isOut);
        DialogHost host = _harness.Ui.Run(() => ((IVisualTreeElement)_page).GetVisualTreeDescendants().OfType<DialogHost>().Single());
        Ui(() => terminal.SetKeys(false));

        Ui(() => _ = _harness.Dialogs.AskAsync(Token));
        bool isGiven = false;
        host.Field!.FocusRequested(() => isGiven = true);
        Turn();
        Ui(() => terminal.SetKeys(true));
        Turn();

        (_keys, isGiven, keptOut.Count).ShouldBe((terminal, false, 0));
        Ui(() => _harness.Dialogs.Cancel());
        _keys.ShouldBe(terminal);
    }

    /// <summary>The same, and the shell ends before the window comes forward: the dialog has the keyboard, on its no, and the page behind it none.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_shell_that_ends_while_the_window_is_at_the_back_leaves_the_keyboard_to_the_dialog(bool wasOpen)
    {
        ShellTerminal terminal = await PlacedAsync();
        KeyboardFocus.IsInPlatform = view => ReferenceEquals(_keys, view);
        List<bool> keptOut = [];
        KeyboardFocus.KeepOutInPlatform = (_, isOut) => keptOut.Add(isOut);
        DialogHost host = _harness.Ui.Run(() => ((IVisualTreeElement)_page).GetVisualTreeDescendants().OfType<DialogHost>().Single());
        if (!wasOpen)
        {
            Ui(() => terminal.SetKeys(false));
        }

        Ui(() => _ = _harness.Dialogs.AskAsync(Token));
        Turn();
        Ui(() => terminal.SetKeys(false));
        Turn();
        VisualElement? given = null;
        host.Buttons[0].FocusRequested(() => given = host.Buttons[0]);
        host.Field!.FocusRequested(() => given = host.Field);

        _keys = null;
        Ui(() => terminal.Attach(null));
        Turn();

        (given, _harness.Dialogs.FieldFocused).ShouldBe((host.Buttons[0], false));
        keptOut.ShouldBe([true]);
        Ui(() => _harness.Dialogs.Cancel());
    }

    /// <summary>The dialog got the keyboard once, as the shell lost it. Where the user has taken it since is no matter of the shell's any more, also when it ends then.</summary>
    [Fact]
    public async Task A_shell_that_ends_after_it_lost_the_keys_moves_the_keyboard_no_more()
    {
        ShellTerminal terminal = await PlacedAsync();
        KeyboardFocus.IsInPlatform = view => ReferenceEquals(_keys, view);
        Ui(() => _ = _harness.Dialogs.AskAsync(Token));
        Turn();
        Ui(() => Give(Message));
        Turn();
        _harness.Dialogs.FieldFocused.ShouldBeFalse();
        Ui(_harness.Dialogs.FieldFocusMoved);

        Ui(() => terminal.Attach(null));
        Turn();

        _harness.Dialogs.FieldFocused.ShouldBeTrue();
        Ui(() => _harness.Dialogs.Cancel());
    }

    /// <summary>A question that was asked for takes the keys at once, also from a shell that has them again only as the window comes forward: closing it gives them to the shell's bar.</summary>
    [Fact]
    public async Task A_question_asked_for_at_the_back_takes_the_keys_from_the_shell_too()
    {
        ShellTerminal terminal = await PlacedAsync();
        KeyboardFocus.IsInPlatform = view => ReferenceEquals(_keys, view);
        Ui(() => terminal.SetKeys(false));

        Ui(() => _ = _harness.Dialogs.ShowAsync(ShellDialogs.StillRunning("sudo") with { IsAskedFor = true }));
        Turn();

        _keys.ShouldBe(Pane("LeftPane").Bar);
        Ui(() => _harness.Dialogs.Cancel());
        _keys.ShouldBe(Pane("LeftPane").Bar);
    }

    private static readonly DialogRequest Token = new(
        "Add a token", [], [], [new DialogButton("Cancel", DialogButtonKind.Ghost), new DialogButton("Save", DialogButtonKind.Filled)], 0, 0, Field: new DialogField("Token", IsPassword: true, SubmitButton: 1));

    /// <summary>The question had the keys: when it closes, they are where it put them back, and the shell gets them from there.</summary>
    [Fact]
    public async Task After_a_question_the_shell_gets_the_keys_from_where_its_closing_put_them()
    {
        ShellTabItem tab = await OpenAsync();
        Shells.NextRunAgain = new RunAgainAsksText("text-1", "a\nb", RunAgainReasons.SeveralLines, tab.Id);
        Ui(() => Give("the button pressed"));
        Ui(() => Tabs.RunAgain(1));
        await _harness.Ui.Until(() => _harness.Dialogs.Current is not null);
        Turn();
        Ui(() => _harness.Dialogs.Choose(ShellDialogs.Yes));
        await _harness.Ui.Run(() => Tabs.Asked);
        Turn();

        Typing.ShouldBe(tab.Id);
    }

    /// <summary>Pressed from the shell itself, whose bar has the keys once the question closes; and a dialog that comes and goes before the shell is no reason to give it any.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task What_the_question_left_is_where_the_keys_must_still_be(bool dialogIsOpen)
    {
        ShellTabItem tab = await OpenAsync();
        Shells.NextRunAgain = new RunAgainAsksText("text-1", "a\nb", RunAgainReasons.SeveralLines, tab.Id);
        Ui(() => Tabs.RunAgain(1));
        await _harness.Ui.Until(() => _harness.Dialogs.Current is not null);
        Turn();
        _keys.ShouldBe(Pane("LeftPane").Bar);
        TaskCompletionSource comes = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Shells.StartTakes = comes.Task;
        Ui(() => _harness.Dialogs.Choose(ShellDialogs.Yes));
        if (dialogIsOpen)
        {
            Ui(() => _ = _harness.Dialogs.ShowAsync(ShellDialogs.StillRunning("sudo")));
        }

        List<bool> asked = [];
        Ui(() => Tabs.KeysAsked += () => asked.Add(true));
        comes.SetResult();
        await _harness.Ui.Run(() => Tabs.Asked);
        Turn();

        asked.Count.ShouldBe(dialogIsOpen ? 0 : 1);
        Typing.ShouldBe(dialogIsOpen ? null : tab.Id);
    }

    /// <summary>The same for the yes to a paste: it goes in, and the keys stay where the user went.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_yes_to_a_paste_takes_the_keys_from_nothing_either(bool went)
    {
        ManualDispatch.Begin();
        ShellTabItem tab = await OpenAsync();
        Shells.NextPasteAsks = true;
        _copied = "ls\n";
        Ui(() => Terminals().Single().Paste());
        await TurnsUntil(() => _harness.Dialogs.Current is not null);
        using (_harness.Ui.Hold())
        {
            Task queued = _harness.Ui.QueuedAsync();
            _harness.Dialogs.Choose(ShellDialogs.Yes);
            await queued;
            if (went)
            {
                Give("a card's button");
            }
        }

        await _harness.Ui.Run(() => Tabs.Asked);
        Turn();

        Shells.Acts.OfType<FakeUserShells.TextPasted>().Count(act => act.Confirmed).ShouldBe(1);
        Typing.ShouldBe(went ? null : tab.Id);
    }

    public static TheoryData<ShellKeyName, string, ShellModifiers> Returns { get; } = new()
    {
        { ShellKeyName.Enter, "", ShellModifiers.None },
        { ShellKeyName.KeypadEnter, "", ShellModifiers.None },
        { ShellKeyName.Character, "j", ShellModifiers.Control },
        { ShellKeyName.Character, "M", ShellModifiers.Control },
    };

    /// <summary>A double press: the second Return is a new one, and it isn't for the command that has just come. It is dropped, and one made after the user could read it runs it.</summary>
    [Theory]
    [MemberData(nameof(Returns))]
    public async Task A_return_runs_the_command_only_once_it_could_be_read(ShellKeyName name, string text, ShellModifiers modifiers)
    {
        ManualDispatch.Begin();
        ShellKey again = new(name, text, modifiers);
        ShellTerminal terminal = await PlacedAsync(isPainted: false);
        Press(again);

        // Not painted yet, however long that takes.
        _harness.Time.Advance(TimeSpan.FromSeconds(3));
        Press(again);
        Ui(_harness.Keyboard.Paint);
        Press(again);
        _harness.Time.Advance(TimeSpan.FromMilliseconds(399));
        Press(again);

        // It reached the window late: made before.
        _harness.Time.Advance(TimeSpan.FromMilliseconds(100));
        _harness.Keyboard.PressAge = TimeSpan.FromMilliseconds(100);
        Press(again);
        _harness.Keyboard.PressAge = TimeSpan.Zero;

        // And one of these, held on.
        _harness.Keyboard.IsRepeat = true;
        Press(again);
        _harness.Keyboard.IsRepeat = false;
        Sent().ShouldBeEmpty();

        Press(ShellKey.Of("x"));
        Press(again);
        Press(again);
        Sent().ShouldBe([ShellKey.Of("x"), again, again]);

        void Press(ShellKey key) => Ui(() => terminal.Pressed(key));
        ShellKey[] Sent() => [.. Shells.Acts.OfType<FakeUserShells.KeySent>().Select(act => act.Key)];
    }

    /// <summary>A Return an input method makes is held back too; and in a view that has shown nothing yet nobody has read a thing.</summary>
    [Fact]
    public async Task No_return_counts_in_a_view_that_has_shown_nothing()
    {
        ManualDispatch.Begin();
        ShellTabItem tab = await OpenAsync();
        ShellTerminal terminal = Terminals().Single();
        await TurnsUntil(() => terminal.Session?.Frame is not null);
        Ui(() => Give("the button pressed"));
        Ui(() => Tabs.RunAgain(1));
        await _harness.Ui.Run(() => Tabs.Asked);
        Turn();
        Typing.ShouldBe(tab.Id);
        _harness.Time.Advance(TimeSpan.FromSeconds(1));

        Ui(() => terminal.Pressed(ShellKey.Of(ShellKeyName.Enter)));
        Ui(terminal.Drawn);
        Ui(() => terminal.Typed("\r"));
        Shells.Acts.Where(act => act is FakeUserShells.KeySent or FakeUserShells.TextSent).ShouldBeEmpty();

        _harness.Time.Advance(CardPointerGuard.Length);
        Ui(() => terminal.Typed("\r"));
        Shells.Acts.OfType<FakeUserShells.TextSent>().ShouldHaveSingleItem();
    }

    /// <summary>The first picture after it can be the one that shows the command: the wait begins again with it.</summary>
    [Fact]
    public async Task The_wait_begins_when_the_command_is_seen()
    {
        ManualDispatch.Begin();
        ShellTerminal terminal = await PlacedAsync();
        _harness.Time.Advance(TimeSpan.FromSeconds(1));
        Shells.Show(terminal.Shell!.Value, "$ npm test");
        await TurnsUntil(() => terminal.Session!.Frame!.Rows[0].Runs.Length > 0);
        Ui(terminal.Drawn);

        Ui(() => terminal.Pressed(ShellKey.Of(ShellKeyName.Enter)));
        Shells.Acts.OfType<FakeUserShells.KeySent>().ShouldBeEmpty();

        _harness.Time.Advance(CardPointerGuard.Length);
        Ui(() => terminal.Pressed(ShellKey.Of(ShellKeyName.Enter)));
        Shells.Acts.OfType<FakeUserShells.KeySent>().ShouldHaveSingleItem();
    }

    /// <summary>
    /// The user goes on typing on the command that has come, fast: the echo of their own keys puts nothing off, and the one Return they make runs it. Without a key of theirs between,
    /// it is a double press, whatever is printed meanwhile.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task The_echo_of_the_users_own_keys_puts_no_return_off(bool types)
    {
        ManualDispatch.Begin();
        ShellTerminal terminal = await PlacedAsync();
        await PaintAsync(terminal, "$ npm test");
        for (int typed = 1; typed <= 8; typed++)
        {
            _harness.Time.Advance(TimeSpan.FromMilliseconds(100));
            if (types)
            {
                Ui(() => terminal.Pressed(ShellKey.Of("x")));
            }

            await PaintAsync(terminal, "$ npm test" + new string('x', typed));
        }

        _harness.Time.Advance(TimeSpan.FromMilliseconds(100));
        Ui(() => terminal.Pressed(ShellKey.Of(ShellKeyName.Enter)));
        ReturnsSent().ShouldBe(types ? 1 : 0);
    }

    /// <summary>A key made before the command was painted says nothing about it: the picture that shows it begins the wait all the same.</summary>
    [Fact]
    public async Task A_key_made_before_the_command_is_seen_leaves_the_wait()
    {
        ManualDispatch.Begin();
        ShellTerminal terminal = await PlacedAsync();
        Ui(() => terminal.Pressed(ShellKey.Of("x")));
        _harness.Time.Advance(TimeSpan.FromMilliseconds(300));
        await PaintAsync(terminal, "$ npm testx");
        _harness.Time.Advance(TimeSpan.FromMilliseconds(300));

        Ui(() => terminal.Pressed(ShellKey.Of(ShellKeyName.Enter)));
        ReturnsSent().ShouldBe(0);
    }

    /// <summary>A program in the background prints on and on: from two seconds on that puts nothing off.</summary>
    [Fact]
    public async Task What_prints_without_end_holds_no_return_back_for_long()
    {
        ManualDispatch.Begin();
        ShellTerminal terminal = await PlacedAsync();
        foreach (int printed in Enumerable.Range(0, 7))
        {
            await PaintAsync(terminal, $"$ npm test {printed}");
            _harness.Time.Advance(TimeSpan.FromMilliseconds(300));
        }

        // The last that counted was at 1.8 s.
        await PaintAsync(terminal, "$ npm test 7");
        Ui(() => terminal.Pressed(ShellKey.Of(ShellKeyName.Enter)));
        ReturnsSent().ShouldBe(0);
        _harness.Time.Advance(TimeSpan.FromMilliseconds(100));
        Ui(() => terminal.Pressed(ShellKey.Of(ShellKeyName.Enter)));
        ReturnsSent().ShouldBe(1);
    }

    /// <summary>It was read already, with no new picture since it was put there: the first echo of an edit is no new command.</summary>
    [Fact]
    public async Task What_an_edit_of_a_read_command_prints_puts_nothing_off()
    {
        ManualDispatch.Begin();
        ShellTerminal terminal = await PlacedAsync();
        _harness.Time.Advance(CardPointerGuard.Length);
        Ui(() => terminal.Pressed(ShellKey.Of("x")));
        await PaintAsync(terminal, "$ npm testx");

        Ui(() => terminal.Pressed(ShellKey.Of(ShellKeyName.Enter)));
        ReturnsSent().ShouldBe(1);
    }

    /// <summary>What a yes put on the prompt is a command like any other: the Return after it, made at once, runs nothing.</summary>
    [Fact]
    public async Task A_return_at_once_after_a_yes_to_a_paste_runs_nothing()
    {
        ManualDispatch.Begin();
        ShellTabItem tab = await OpenAsync();
        ShellTerminal terminal = Terminals().Single();
        await TurnsUntil(() => terminal.Session?.Frame is not null);
        Ui(terminal.Drawn);
        _harness.Time.Advance(TimeSpan.FromSeconds(1));
        Shells.NextPasteAsks = true;
        _copied = "ls\n";
        Ui(terminal.Paste);
        await TurnsUntil(() => _harness.Dialogs.Current is not null);
        Ui(() => _harness.Dialogs.Choose(ShellDialogs.Yes));
        await _harness.Ui.Run(() => Tabs.Asked);
        Turn();
        Typing.ShouldBe(tab.Id);

        Ui(() => terminal.Pressed(ShellKey.Of(ShellKeyName.Enter)));
        ReturnsSent().ShouldBe(0);
        _harness.Time.Advance(CardPointerGuard.Length);
        Ui(() => terminal.Pressed(ShellKey.Of(ShellKeyName.Enter)));
        ReturnsSent().ShouldBe(1);
    }

    /// <summary>The user was elsewhere as the command came, and goes to the shell later: a Return made at once is not for a command they have only just got to.</summary>
    [Fact]
    public async Task A_return_at_once_after_the_keys_came_later_runs_nothing()
    {
        ManualDispatch.Begin();
        ShellTerminal terminal = await ElsewhereAsync();
        await PaintAsync(terminal, "$ npm test");
        _harness.Time.Advance(TimeSpan.FromSeconds(5));

        Ui(() => Tabs.Tabs[0].SelectCommand.Execute(null));
        Turn();
        Typing.ShouldBe(Tabs.Tabs[0].Id);
        Ui(() => terminal.Pressed(ShellKey.Of(ShellKeyName.Enter)));
        ReturnsSent().ShouldBe(0);
        _harness.Time.Advance(CardPointerGuard.Length);
        Ui(() => terminal.Pressed(ShellKey.Of(ShellKeyName.Enter)));
        ReturnsSent().ShouldBe(1);
    }

    /// <summary>Another shell was looked at meanwhile, so this one comes back in a new view: until that has shown something, and for the wait after it, nobody has read the command.</summary>
    [Fact]
    public async Task No_return_counts_in_a_new_view_of_the_shell_until_it_was_seen_there()
    {
        ManualDispatch.Begin();
        ShellTabItem other = await OpenAsync();
        ShellTerminal before = await PlacedAsync();
        ShellTabItem tab = Tabs.Tabs[^1];
        await PaintAsync(before, "$ npm test");
        Ui(() => Tabs.Look(other));
        Turn();
        Ui(() => tab.SelectCommand.Execute(null));
        Turn();
        ShellTerminal terminal = Terminals().Single(terminal => terminal.Shell == tab.Id);
        terminal.ShouldNotBe(before);
        await TurnsUntil(() => terminal.Session?.Frame is not null);
        Typing.ShouldBe(tab.Id);

        _harness.Time.Advance(TimeSpan.FromSeconds(5));
        Ui(() => terminal.Pressed(ShellKey.Of(ShellKeyName.Enter)));
        Ui(terminal.Drawn);
        Ui(() => terminal.Pressed(ShellKey.Of(ShellKeyName.Enter)));
        ReturnsSent().ShouldBe(0);
        _harness.Time.Advance(CardPointerGuard.Length);
        Ui(() => terminal.Pressed(ShellKey.Of(ShellKeyName.Enter)));
        ReturnsSent().ShouldBe(1);
    }

    private int ReturnsSent() => Shells.Acts.OfType<FakeUserShells.KeySent>().Count(act => act.Key.Name == ShellKeyName.Enter);

    // The shell prints this and it is on the screen.
    private async Task PaintAsync(ShellTerminal terminal, string line)
    {
        ShellFrame? before = terminal.Session!.Frame;
        Shells.Show(terminal.Shell!.Value, line);
        await TurnsUntil(() => !ReferenceEquals(terminal.Session.Frame, before));
        Ui(terminal.Drawn);
    }

    // "Run again" was pressed and the user went on to something else before its command came.
    private async Task<ShellTerminal> ElsewhereAsync()
    {
        await OpenAsync();
        ShellTerminal terminal = Terminals().Single();
        await TurnsUntil(() => terminal.Session?.Frame is not null);
        Ui(terminal.Drawn);
        Ui(() => Give("the button pressed"));
        TaskCompletionSource comes = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Shells.StartTakes = comes.Task;
        Ui(() => Tabs.RunAgain(1));
        Ui(() => Give("a card's button"));
        comes.SetResult();
        await _harness.Ui.Run(() => Tabs.Asked);
        Turn();
        Typing.ShouldBeNull();
        return terminal;
    }

    // As a head that knows what has the keys says it.
    private void TellWhereTheKeysAre()
    {
        KeyboardFocus.IsInPlatform = view =>
        {
            Element? at = _keys as Element;
            while (at is not null && !ReferenceEquals(at, view))
            {
                at = at.Parent;
            }

            return at is not null;
        };
    }

    /// <summary>With the shell in view and "Run again" pressed: its command is on the prompt and the user has the keys there.</summary>
    private async Task<ShellTerminal> PlacedAsync(bool isPainted = true)
    {
        TellWhereTheKeysAre();
        ShellTabItem tab = await OpenAsync();
        ShellTerminal terminal = Terminals().Single(terminal => terminal.Shell == tab.Id);
        await TurnsUntil(() => terminal.Session?.Frame is not null);
        Ui(terminal.Drawn);
        Ui(() => Give("the button pressed"));
        _harness.Keyboard.HoldsFrames = !isPainted;
        Ui(() => Tabs.RunAgain(1));
        await _harness.Ui.Run(() => Tabs.Asked);
        Turn();
        Typing.ShouldBe(tab.Id);
        return terminal;
    }

    /// <summary>AC-8, through the page: nothing in the window holds what a closed tab showed.</summary>
    [Fact]
    public async Task A_closed_tabs_text_is_let_go()
    {
        ManualDispatch.Begin();
        ShellTabItem tab = await OpenAsync();
        ShellTerminal terminal = Terminals().Single();
        Shells.Show(tab.Id, "s3cret");
        await TurnsUntil(() => terminal.Session?.Frame is not null);

        Ui(() => Tabs.Close(tab));
        await _harness.Ui.Run(() => Tabs.Asked);
        await _harness.Ui.Until(() => Tabs.Tabs.Count == 0);
        Turn();

        (terminal.Session, terminal.HasSelection, terminal.Parent).ShouldBe((null, false, null));
        Terminals().ShouldBeEmpty();
        (Pane("LeftPane").Terminal, Pane("LeftPane").Tab).ShouldBe((null, null));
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
            Tabs.AskPaste(tab.Id, new ShellPasteAsks("p1", "ls\n"), droppedTyping: false, _ => pasted++);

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

        Ui(() => _harness.Dialogs.Choose(ShellDialogs.Yes));
        await _harness.Ui.Run(() => Tabs.Asked);
        Turn();

        Shells.Acts.OfType<FakeUserShells.TextPasted>().Where(act => act.Confirmed).Select(act => act.Shell).ShouldBe(isStillShown ? [tab.Id] : []);
        // The other shell has not got the keys for it either.
        (_keys is ShellTerminal).ShouldBe(isStillShown);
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
        await TurnsUntil(() => Terminals().Single(terminal => terminal.Shell == tab.Id).Session?.Frame is not null);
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
        Ui(() => Tabs.Look(Tabs.Tabs[0]));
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

    /// <summary>AC-10a, AC-13, H-S13: a press beside a shell's menu puts the keys on its bar. The shell gets them from a choice in it.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_menu_that_closes_without_a_choice_gives_the_shell_no_keys(bool chooses)
    {
        ShellTerminal terminal = await PlacedAsync();
        ShellTabItem tab = Tabs.Tabs[0];
        Typing.ShouldBe(tab.Id);
        Ui(terminal.MenuPressed);
        Turn();
        Tabs.IsMenuOpen.ShouldBeTrue();
        Ui(() => Give(MenuRow));

        if (chooses)
        {
            Ui(() => Tabs.Menu.Single(item => item.Text == ShellSentences.SelectAll).Command.Execute(null));
        }
        else
        {
            Ui(() => Tabs.CloseMenuCommand.Execute(null));
        }

        Turn();
        Tabs.IsMenuOpen.ShouldBeFalse();
        Typing.ShouldBe(chooses ? tab.Id : null);
        if (!chooses)
        {
            _keys.ShouldBe(Pane("LeftPane").Bar);
        }
    }

    // ---- Escape in the menu (0047, round H; DQ-458, infosec H-S11 to H-S15) ----

    private static void OpenMenu(ShellTerminal terminal, bool byMouse)
    {
        if (byMouse)
        {
            terminal.PressedAt(20, 20, ShellMouseButton.Right, 1, ShellModifiers.None);
        }
        else
        {
            terminal.MenuPressed();
        }
    }

    /// <summary>H-S11, H-S12: the user typed in the shell, so Escape gives them its prompt back; the Escape itself, and all of it that is held on, reaches no shell.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Escape_in_the_menu_gives_the_keys_back_to_the_shell_that_had_them(bool byMouse)
    {
        ShellTerminal terminal = await PlacedAsync();
        Ui(() => OpenMenu(terminal, byMouse));
        Turn();
        Tabs.IsMenuOpen.ShouldBeTrue();
        Ui(() => Give(MenuRow));

        Ui(() => _harness.Keyboard.Press(Escape).ShouldBeTrue());
        Turn();

        (Tabs.IsMenuOpen, Typing).ShouldBe((false, terminal.Shell));
        _harness.Keyboard.IsRepeat = true;
        Ui(() => _harness.Keyboard.Press(Escape).ShouldBeTrue());
        Turn();
        Typing.ShouldBe(terminal.Shell);
        Shells.Acts.OfType<FakeUserShells.KeySent>().ShouldBeEmpty();

        _harness.Keyboard.IsRepeat = false;
        Ui(() => _harness.Keyboard.Press(Escape).ShouldBeFalse("a new press is the shell's"));
    }

    /// <summary>H-S11: a right press in a shell the user wasn't typing in doesn't make it theirs to type in once the menu is gone.</summary>
    [Theory]
    [InlineData("the message")]
    [InlineData("the bar")]
    [InlineData("nothing")]
    public async Task Escape_gives_the_keys_back_to_what_had_them_when_the_shell_had_not(string had)
    {
        ShellTerminal terminal = await PlacedAsync();
        View bar = Pane("LeftPane").Bar;
        object? place = had switch { "the message" => Message, "the bar" => bar, _ => null };
        Ui(() => Give(place));

        Ui(() => OpenMenu(terminal, byMouse: true));
        Turn();
        Typing.ShouldBeNull("the press for the menu isn't one to type");
        Ui(() => Give(MenuRow));
        Ui(() => _harness.Keyboard.Press(Escape).ShouldBeTrue());
        Turn();

        _keys.ShouldBe(place ?? bar);
    }

    /// <summary>H-S12: what the shell was isn't there to type in any more, so its keys wait on the bar.</summary>
    [Theory]
    [InlineData("it ended")]
    [InlineData("it can't be shown")]
    [InlineData("a dialog is open")]
    public async Task Escape_gives_no_keys_to_a_shell_that_is_no_longer_to_type_in(string what)
    {
        ShellTerminal terminal = await PlacedAsync();
        ShellTabItem tab = Tabs.Tabs[0];
        Ui(() => OpenMenu(terminal, byMouse: false));
        Turn();
        Ui(() => Give(MenuRow));
        switch (what)
        {
            case "it ended":
                Shells.End(tab.Id, ShellEndKind.Exited, 0);
                await _harness.Ui.Until(() => !tab.Tab.IsRunning);
                break;
            case "it can't be shown":
                Shells.FailFrames(tab.Id);
                Ui(terminal.Drawn);
                await TurnsUntil(() => tab.IsLost);
                break;
            default:
                Ui(() => _ = _harness.Dialogs.ShowAsync(new DialogRequest("Delete?", [], [], [new("Cancel", DialogButtonKind.Ghost), new("Delete", DialogButtonKind.Danger)], 0, 0)));
                break;
        }

        Tabs.IsMenuOpen.ShouldBeTrue();
        // The dialog has Escape first; the menu's own is asked for here as if it hadn't.
        Ui(() =>
        {
            if (what == "a dialog is open")
            {
                Tabs.EscapeMenu();
            }
            else
            {
                _harness.Keyboard.Press(Escape).ShouldBeTrue();
            }
        });
        Turn();

        (Tabs.IsMenuOpen, Typing).ShouldBe((false, null));
    }

    /// <summary>H-S11, H-S12, in Split: the keys go back to the shell that had them, not to the one that was pressed.</summary>
    [Fact]
    public async Task Escape_gives_the_keys_back_to_the_shell_that_had_them_in_split()
    {
        TellWhereTheKeysAre();
        ManualDispatch.Begin();
        await OpenAsync();
        ShellTabItem second = await OpenAsync();
        Ui(() =>
        {
            Tabs.Split();
            Tabs.Activate(DrawerPane.Right);
            Tabs.Look(Tabs.Tabs.Single(tab => tab != second));
        });
        await TurnsUntil(() => Terminals().Count == 2 && Terminals().All(one => one.Session?.Frame is not null));
        ShellTerminal typed = Terminals().Single(one => one.Shell == second.Id);
        ShellTerminal pressed = Terminals().Single(one => one != typed);
        Ui(() => Give(typed));

        Ui(() => OpenMenu(pressed, byMouse: true));
        Turn();
        Ui(() => Give(MenuRow));
        Ui(() => _harness.Keyboard.Press(Escape).ShouldBeTrue());
        Turn();

        Typing.ShouldBe(second.Id);
    }

    /// <summary>The user went on in the message, or pressed what has no keys, with the menu still there: Escape closes it and takes them from nobody, above all not into a shell.</summary>
    [Theory]
    [InlineData("the message", true)]
    [InlineData("the message", false)]
    [InlineData("nothing", true)]
    [InlineData("nothing", false)]
    public async Task Escape_leaves_the_keys_where_the_user_took_them_from_the_menu(string now, bool byMouse)
    {
        ShellTerminal terminal = await PlacedAsync();
        Ui(() => Give(terminal));
        Ui(() => OpenMenu(terminal, byMouse));
        Turn();
        Ui(() => Give(MenuRow));
        Ui(() => Give(now == "nothing" ? null : now));

        Ui(() => _harness.Keyboard.Press(Escape).ShouldBeTrue());
        Turn();

        (Tabs.IsMenuOpen, Typing).ShouldBe((false, null));
        _keys.ShouldBe(now == "nothing" ? Pane("LeftPane").Bar : now);
    }

    /// <summary>A place that no cover of the thread's lies over, as the side panel's search: the menu goes as the keys leave it, and they stay there.</summary>
    [Fact]
    public async Task The_menu_closes_as_the_keys_leave_it()
    {
        ShellTerminal terminal = await PlacedAsync();
        Ui(() => OpenMenu(terminal, byMouse: true));
        Turn();
        Ui(() => Give(MenuRow));
        Turn();
        Tabs.IsMenuOpen.ShouldBeTrue();

        Ui(() => Give(Message));
        Turn();

        (Tabs.IsMenuOpen, _keys).ShouldBe((false, Message));
    }

    /// <summary>A press beside it, on the thread, a panel, the message or the drawer, closes the menu and is nothing else: the keys wait on the bar (H-S13).</summary>
    [Theory]
    [InlineData("ShellMenuCover", false)]
    [InlineData("ShellMenuCover", true)]
    [InlineData("ShellMenuCoverBeside", false)]
    [InlineData("ShellMenuCoverBeside", true)]
    [InlineData("MenuCover", false)]
    [InlineData("MenuCover", true)]
    public async Task A_press_anywhere_beside_the_menu_closes_it(string name, bool isSecond)
    {
        ShellTerminal terminal = await PlacedAsync();
        Grid cover = (Grid)(name == "MenuCover" ? _drawer.FindByName(name) : _view.FindByName(name));
        cover.IsVisible.ShouldBeFalse();
        Ui(() => OpenMenu(terminal, byMouse: true));
        Turn();
        Ui(() => Give(MenuRow));
        cover.IsVisible.ShouldBeTrue();

        Ui(() =>
        {
            if (isSecond)
            {
                SecondPress.GetPressed(cover)!(new PointerSpot(1, 1, 1, Shift: false)).ShouldBeTrue();
            }
            else
            {
                ((TapGestureRecognizer)cover.GestureRecognizers.Single()).Command!.Execute(null);
            }
        });
        Turn();

        (Tabs.IsMenuOpen, cover.IsVisible, _keys).ShouldBe((false, false, Pane("LeftPane").Bar));
    }

    /// <summary>Its drawer goes, or another thread comes into it: the menu goes with it, and no shell gets the keys (infosec L-7).</summary>
    [Theory]
    [InlineData("the drawer closes")]
    [InlineData("Stages comes in its place")]
    [InlineData("another thread comes")]
    public async Task The_menu_goes_with_its_drawer_and_with_its_thread(string what)
    {
        ShellTerminal terminal = await PlacedAsync();
        Ui(() => OpenMenu(terminal, byMouse: true));
        Turn();
        Ui(() => Give(MenuRow));

        Ui(() =>
        {
            switch (what)
            {
                case "the drawer closes":
                    _thread.Terminal.Close();
                    break;
                case "Stages comes in its place":
                    _thread.ApplyStages(Fixtures.StripView);
                    _thread.OpenStages(null);
                    break;
                default:
                    _drawer.BindingContext = null;
                    break;
            }
        });

        (Tabs.IsMenuOpen, Typing).ShouldBe((false, null));
        _keys.ShouldNotBeOfType<ContentButton>();
        Turn();
        Typing.ShouldBeNull();
    }

    /// <summary>A panel over the thread lies over the drawer's end too; without one the cover there leaves the drawer to its own.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task The_cover_beside_the_drawer_is_where_the_panel_is(bool isOpen)
    {
        await PlacedAsync();
        _width = 900;
        if (isOpen)
        {
            Ui(() => _thread.ToggleEventsCommand.Execute(null));
        }

        Turn();
        Turn();

        View cover = (View)_view.FindByName("ShellMenuCoverBeside");
        View panel = (View)_view.FindByName("EventsPanel");
        panel.IsVisible.ShouldBe(isOpen);
        (Grid.GetColumn(cover), Grid.GetColumnSpan(cover)).ShouldBe(isOpen ? (0, 2) : (1, 1));
        if (isOpen)
        {
            (cover.WidthRequest, cover.HorizontalOptions).ShouldBe((panel.WidthRequest, panel.HorizontalOptions));
        }
    }

    private ContentButton MenuRow => In<ContentButton>((PopupMenuView)_drawer.FindByName("Menu")).First(row => row.IsEnabled);

    /// <summary>H-S15: an Escape held since before the menu came is no press on it: it neither closes it nor moves the keys.</summary>
    [Fact]
    public async Task An_escape_held_since_before_the_menu_does_nothing()
    {
        ShellTerminal terminal = await PlacedAsync();
        Ui(() => OpenMenu(terminal, byMouse: false));
        Turn();
        Ui(() => Give(MenuRow));

        _harness.Keyboard.IsRepeat = true;
        Ui(() => _harness.Keyboard.Press(Escape).ShouldBeTrue());

        (Tabs.IsMenuOpen, _keys).ShouldBe((true, MenuRow));
    }

    /// <summary>AC-10a: a dialog Saffron opened by itself doesn't ask the platform for the keyboard while the user types in a shell; it does once they come for it.</summary>
    [Fact]
    public async Task A_dialog_nobody_asked_for_asks_for_no_focus()
    {
        await OpenAsync();
        List<VisualElement> asked = [];
        Ui(() => _ = _harness.Dialogs.ShowAsync(ShellDialogs.StillRunning("sudo is running still.")));
        Ui(() => LaidOut.Attach((View)_page.Content, asked.Add));
        Turn();
        asked.ShouldBeEmpty();

        Ui(_thread.Terminal.LeaveShell);
        Turn();
        asked.ShouldHaveSingleItem();
    }

    /// <summary>The bar's words are those of the shell in view, whatever becomes of the one that was there before.</summary>
    [Fact]
    public async Task The_bar_follows_the_shell_in_view_alone()
    {
        ShellTabItem first = await OpenAsync();
        ShellTabItem second = await OpenAsync();
        string before = Words();
        before.ShouldContain(second.Label);

        Shells.Change(first.Id, now => now with { AgentWorking = true });
        await _harness.Ui.Until(() => first.Tab.AgentWorking);

        Words().ShouldBe(before);

        string Words() => _harness.Ui.Run(() => SemanticProperties.GetDescription(Pane("LeftPane").Bar)!);
    }

    /// <summary>"Send selection to thread" came under the pointer as the shell's lines were let go: the press that follows isn't for it.</summary>
    [Fact]
    public async Task Send_takes_no_press_as_it_comes()
    {
        ManualDispatch.Begin();
        ShellTabItem tab = await OpenAsync();
        ShellTerminal terminal = Terminals().Single();
        await TurnsUntil(() => terminal.Session?.Frame is not null);
        Shells.Show(tab.Id, "one two");
        Ui(terminal.Drawn);
        await TurnsUntil(() => terminal.Session?.Frame is { } frame && frame.Rows[0].Runs.Length > 0);
        CardPointerGuard guard = _thread.Terminal.SendGuard;
        _harness.Time.Advance(TimeSpan.FromSeconds(1));
        guard.AcceptsPointerPress().ShouldBeTrue();

        Ui(terminal.Drawn);
        Ui(terminal.SelectAll);
        await TurnsUntil(() => terminal.HasSelection);

        ((View)_drawer.FindByName("FootSelectionRow")).IsVisible.ShouldBeTrue();
        guard.AcceptsPointerPress().ShouldBeFalse();
        _harness.Time.Advance(CardPointerGuard.Length);
        guard.AcceptsPointerPress().ShouldBeTrue();
    }

    /// <summary>Feature 0044: "Jump to end" goes as it is pressed; the keys it had go to the text it moved, and it takes none it hadn't.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Jump_to_end_leaves_the_keys_on_the_text(bool hadKeys)
    {
        ContentButton jump = _drawer.JumpButton;
        KeyboardFocus.IsInPlatform = view => ReferenceEquals(view, _keys);
        Ui(() => Give(hadKeys ? jump : Message));

        Ui(jump.Activate);
        Turn();

        _keys.ShouldBe(hadKeys ? _drawer.FindByName("TextStop") : Message);
    }

    // ---- Scrolling back (0047, round C; DQ-399, infosec IS-2 to IS-5, IS-13) ----

    // The shell printed more than fits, and the user sees it from this line.
    private async Task<ShellTerminal> ScrolledAsync(ShellTerminal terminal, long top = 10)
    {
        Shells.Show(terminal.Shell!.Value, frame => frame with { EndLine = 100 + frame.Size.Rows, TopLine = top });
        await PictureAsync(terminal, frame => frame.TopLine == top);
        return terminal;
    }

    // Draws until the view shows a frame that is as asked.
    private async Task PictureAsync(ShellTerminal terminal, Func<ShellFrame, bool> isMet)
    {
        await TurnsUntil(() =>
        {
            Ui(terminal.Drawn);
            return terminal.Session!.Frame is { } frame && isMet(frame);
        });
        Ui(terminal.Drawn);
        Turn();
    }

    private ContentButton Jump => (ContentButton)ById(Pane("LeftPane"), "button:Jump to the end");

    /// <summary>GTK draws a view over those that were there before it, whatever its place among them: a shell that comes stands in a place of its own under the button.</summary>
    [Fact]
    public async Task A_shell_that_comes_is_put_under_the_button_and_not_among_what_lies_over_it()
    {
        IVisualTreeElement grid = (IVisualTreeElement)((ContentView)Pane("LeftPane")).Content!;
        IVisualTreeElement[] before = [.. grid.GetVisualChildren()];

        ShellTerminal terminal = await ShownAsync();

        grid.GetVisualChildren().ShouldBe(before);
        before[0].GetVisualChildren().ShouldBe([terminal]);
        before[^1].ShouldBe(Jump);
    }

    private async Task<ShellTerminal> ShownAsync()
    {
        ShellTabItem tab = await OpenAsync();
        ShellTerminal terminal = Terminals().Single(terminal => terminal.Shell == tab.Id);
        await TurnsUntil(() => terminal.Session?.Frame is not null);
        Ui(terminal.Drawn);
        await TurnsUntil(() => ReferenceEquals(_keys, terminal));
        return terminal;
    }

    [Fact]
    public async Task Jump_to_the_end_shows_while_scrolled_back_on_the_ordinary_screen_alone()
    {
        ShellTerminal terminal = await ShownAsync();
        List<bool> shows = [Jump.IsVisible];
        await ScrolledAsync(terminal);
        shows.Add(Jump.IsVisible);
        In<Label>(Jump).Single().Text.ShouldBe("Jump to the end");
        Shells.Show(terminal.Shell!.Value, frame => frame with { IsAlternate = true });
        await PictureAsync(terminal, frame => frame.IsAlternate);
        shows.Add(Jump.IsVisible);
        Shells.Show(terminal.Shell!.Value, frame => frame with { IsAlternate = false });
        await PictureAsync(terminal, frame => !frame.IsAlternate);
        shows.Add(Jump.IsVisible);
        Ui(() => terminal.Pressed(ShellKey.Of(ShellKeyName.End, ShellModifiers.Shift)));
        await PictureAsync(terminal, frame => frame.IsAtEnd);
        shows.Add(Jump.IsVisible);

        shows.ShouldBe([false, true, false, true, false]);
        Shells.Acts.OfType<FakeUserShells.KeySent>().ShouldBeEmpty();
    }

    /// <summary>IS-5: the keys stay in the shell only if they were there; the program hears nothing of the press, nor of the rest of a double one.</summary>
    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(false, true)]
    public async Task A_press_on_jump_gives_no_shell_the_keys_it_had_not(bool hadKeys, bool byKey)
    {
        ShellTerminal terminal = await ShownAsync();
        await ScrolledAsync(terminal);
        KeyboardFocus.IsInPlatform = view => ReferenceEquals(view, _keys);
        Shells.Show(terminal.Shell!.Value, frame => frame with { Mouse = ShellMouseReports.Drags });
        await PictureAsync(terminal, frame => frame.Mouse == ShellMouseReports.Drags);
        if (!hadKeys)
        {
            Ui(() => Give(byKey ? Jump : Message));
        }

        ContentButton jump = Jump;
        (Typing is not null).ShouldBe(hadKeys);
        Ui(() =>
        {
            if (byKey)
            {
                jump.BeginKeyboardPress();
                jump.ActivateFromKeyboard();
            }
            else
            {
                // As GTK has it: the button takes the keys as it is pressed.
                jump.BeginPointerPress();
                Give(jump);
                jump.Activate();
            }
        });

        jump.IsVisible.ShouldBeFalse();
        Shells.Acts[^1].ShouldBeOfType<FakeUserShells.Scrolled>();
        _keys.ShouldBe(hadKeys ? terminal : Pane("LeftPane").Bar);

        // The second press of a double one falls on the text, and is for nothing.
        Ui(() => { terminal.PressedAt(300, 40, ShellMouseButton.Left, 1, ShellModifiers.None); terminal.LetGoAt(300, 40, ShellMouseButton.Left, ShellModifiers.None); });
        Ui(() => terminal.PressedAt(300, 40, ShellMouseButton.Middle, 1, ShellModifiers.None));
        Shells.Acts.OfType<FakeUserShells.MouseSent>().ShouldBeEmpty();
        _keys.ShouldBe(hadKeys ? terminal : Pane("LeftPane").Bar);
        _harness.Time.Advance(CardPointerGuard.Length);
        Ui(() => terminal.PressedAt(300, 40, ShellMouseButton.Left, 1, ShellModifiers.None));
        Shells.Acts.OfType<FakeUserShells.MouseSent>().ShouldHaveSingleItem();
    }

    /// <summary>It goes by itself, as a program takes the whole screen: what the platform would give its keys to is the shell.</summary>
    [Fact]
    public async Task Jump_going_by_itself_leaves_its_keys_on_the_bar()
    {
        KeyboardFocus.IsInPlatform = view => ReferenceEquals(view, _keys);
        ShellTerminal terminal = await ScrolledAsync(await ShownAsync());
        Ui(() => Give(Jump));

        Shells.Show(terminal.Shell!.Value, frame => frame with { IsAlternate = true });
        await PictureAsync(terminal, frame => frame.IsAlternate);

        (Jump.IsVisible, _keys).ShouldBe((false, Pane("LeftPane").Bar));
    }

    /// <summary>IS-3: Ctrl+Shift+M opens the menu and is no Return, however long the command has been there: a Return made at once when the keys come back is still held back.</summary>
    [Fact]
    public async Task The_menus_key_leaves_the_early_return_held_back()
    {
        ShellTerminal terminal = await PlacedAsync();
        _harness.Time.Advance(CardPointerGuard.Length);

        Ui(() => terminal.Pressed(ShellKey.Of("M", ShellModifiers.Control | ShellModifiers.Shift)));
        Tabs.IsMenuOpen.ShouldBeTrue();
        Ui(() => _harness.Keyboard.Press(Escape).ShouldBeTrue());
        Ui(() => terminal.SetKeys(false));
        Ui(() => terminal.SetKeys(true));
        ReturnCountsOnlyAfterTheWait(terminal);
    }

    /// <summary>IS-2: a key that scrolls says nothing of whether the user read the command: the first picture after it can still be the one that shows it.</summary>
    [Fact]
    public async Task A_scrolling_key_leaves_the_early_return_held_back()
    {
        ManualDispatch.Begin();
        ShellTerminal terminal = await PlacedAsync();
        _harness.Time.Advance(CardPointerGuard.Length);

        Ui(() => terminal.Pressed(ShellKey.Of(ShellKeyName.PageUp, ShellModifiers.Shift)));
        await PaintAsync(terminal, "$ npm test");
        ReturnCountsOnlyAfterTheWait(terminal);
    }

    /// <summary>IS-13, the code review's first: however the user comes back to the prompt, they see the command only then, and a Return made at once isn't for it.</summary>
    [Theory]
    [InlineData("Shift+End")]
    [InlineData("Shift+Page Down")]
    [InlineData("the wheel")]
    [InlineData("Jump to the end")]
    public async Task Back_at_the_prompt_the_wait_begins_again(string way)
    {
        ManualDispatch.Begin();
        ShellTerminal terminal = await PlacedAsync();
        await ScrolledAsync(terminal, top: 90);
        _harness.Time.Advance(TimeSpan.FromSeconds(5));

        Ui(() =>
        {
            switch (way)
            {
                case "Shift+End":
                    terminal.Pressed(ShellKey.Of(ShellKeyName.End, ShellModifiers.Shift));
                    break;
                case "Shift+Page Down":
                    terminal.Pressed(ShellKey.Of(ShellKeyName.PageDown, ShellModifiers.Shift));
                    break;
                case "the wheel":
                    terminal.Wheeled(30, 5, 5, ShellModifiers.None);
                    Shells.ScrollToEnd(terminal.Shell!.Value);
                    break;
                default:
                    terminal.ScrollToEnd();
                    break;
            }
        });
        await PictureAsync(terminal, frame => frame.IsAtEnd);
        ReturnCountsOnlyAfterTheWait(terminal);
    }

    /// <summary>Infosec, L-3: the picture with the prompt has come, but isn't on the screen yet. A Return then is for what the user saw before it.</summary>
    [Fact]
    public async Task A_return_before_the_prompt_is_painted_again_does_not_count()
    {
        ManualDispatch.Begin();
        ShellTerminal terminal = await PlacedAsync();
        await ScrolledAsync(terminal, top: 90);
        _harness.Time.Advance(TimeSpan.FromSeconds(5));
        Ui(terminal.ScrollToEnd);
        await TurnsUntil(() => terminal.Session!.Frame is { IsAtEnd: true });

        Ui(() => terminal.Pressed(ShellKey.Of(ShellKeyName.Enter)));

        ReturnsSent().ShouldBe(0);
        Ui(terminal.Drawn);
        ReturnCountsOnlyAfterTheWait(terminal);
    }

    private void ReturnCountsOnlyAfterTheWait(ShellTerminal terminal)
    {
        Ui(() => terminal.Pressed(ShellKey.Of(ShellKeyName.Enter)));
        Shells.Acts.OfType<FakeUserShells.KeySent>().ShouldBeEmpty();
        _harness.Time.Advance(CardPointerGuard.Length);
        Ui(() => terminal.Pressed(ShellKey.Of(ShellKeyName.Enter)));
        ReturnsSent().ShouldBe(1);
    }

    /// <summary>In a shell that can't be shown every entry is dimmed, so none can have the keys: they wait on the bar, not in the shell under the open menu.</summary>
    [Fact]
    public async Task With_every_entry_dimmed_the_keys_wait_on_the_bar()
    {
        ShellTabItem tab = await OpenAsync();
        ShellTerminal terminal = Terminals().Single();
        await TurnsUntil(() => terminal.Session?.Frame is not null);
        Shells.FailFrames(tab.Id);
        Ui(terminal.Drawn);
        await TurnsUntil(() => tab.IsLost);
        Ui(() => Give(terminal));

        Ui(() => terminal.Pressed(ShellKey.Of("M", ShellModifiers.Control | ShellModifiers.Shift)));
        Turn();

        (Tabs.IsMenuOpen, Typing).ShouldBe((true, null));
        _keys.ShouldBe(Pane("LeftPane").Bar);
    }

    /// <summary>
    /// The menu is placed by the height it is laid out at: measured before that, a low drawer had it 67 px away from the press. It isn't seen until then, and the keys wait on
    /// the bar, as nothing typed meanwhile is for the shell.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task The_menu_is_placed_once_it_is_laid_out(bool isClosedFirst)
    {
        ShellTerminal terminal = await PlacedAsync();
        PopupMenuView menu = (PopupMenuView)_drawer.FindByName("Menu");
        Ui(() => Give(terminal));
        _harness.Keyboard.HoldsFrames = true;

        Ui(() => terminal.Pressed(ShellKey.Of("M", ShellModifiers.Control | ShellModifiers.Shift)));
        Turn();
        (Tabs.IsMenuOpen, menu.Opacity, _keys).ShouldBe((true, 0d, Pane("LeftPane").Bar));

        if (isClosedFirst)
        {
            Ui(() => _harness.Keyboard.Press(Escape).ShouldBeTrue());
        }

        Turn();
        Ui(_harness.Keyboard.Paint);
        (Tabs.IsMenuOpen, menu.Opacity).ShouldBe((!isClosedFirst, isClosedFirst ? 0d : 1d));
        if (isClosedFirst)
        {
            // Escape gave them back; the menu that is no longer there takes them from nobody.
            _keys.ShouldBe(terminal);
            return;
        }

        menu.Height.ShouldBeGreaterThan(0);
        (menu.Margin.Top + menu.Height).ShouldBeLessThanOrEqualTo(_drawer.Height - Metrics.Terminal.MenuMargin);
    }

    /// <summary>Infosec L-4 of feature 0048: a dialog that opens in the frame before the menu is placed keeps the keyboard; the menu under it asks for none.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_menu_placed_under_a_dialog_does_not_take_the_keyboard(bool hasDialog)
    {
        ShellTerminal terminal = await PlacedAsync();
        PopupMenuView menu = (PopupMenuView)_drawer.FindByName("Menu");
        Ui(() => Give(terminal));
        _harness.Keyboard.HoldsFrames = true;
        Ui(() => terminal.Pressed(ShellKey.Of("M", ShellModifiers.Control | ShellModifiers.Shift)));
        Turn();
        _askedForKeys.Clear();

        if (hasDialog)
        {
            Ui(() => _ = _harness.Dialogs.ShowAsync(new DialogRequest("Delete?", [], [], [new("Cancel", DialogButtonKind.Ghost), new("Delete", DialogButtonKind.Danger)], 0, 0)));
        }

        Ui(_harness.Keyboard.Paint);

        ContentButton[] asked = [.. _askedForKeys.OfType<ContentButton>().Intersect(In<ContentButton>(menu))];
        asked.Length.ShouldBe(hasDialog ? 0 : 1);
    }

    /// <summary>IS-13: with the prompt out of view a Return brings it back and runs nothing; the next one runs what is seen there.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_return_with_the_prompt_out_of_view_only_goes_there(bool isTyped)
    {
        ShellTerminal terminal = await PlacedAsync();
        await ScrolledAsync(terminal);
        _harness.Time.Advance(TimeSpan.FromSeconds(5));

        Ui(Return);
        Sent().ShouldBe(0);
        Shells.Acts[^1].ShouldBeOfType<FakeUserShells.Scrolled>();
        await PictureAsync(terminal, frame => frame.IsAtEnd);

        _harness.Time.Advance(CardPointerGuard.Length);
        Ui(Return);
        Sent().ShouldBe(1);

        void Return()
        {
            if (isTyped)
            {
                terminal.Typed("\r");
            }
            else
            {
                terminal.Pressed(ShellKey.Of(ShellKeyName.Enter));
            }
        }

        int Sent() => ReturnsSent() + Shells.Acts.OfType<FakeUserShells.TextSent>().Count();
    }

    /// <summary>DQ-400, IS-6 and IS-12: Send in the menu attaches as the foot's button does and gives the message the keys; what is held down since goes nowhere.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Send_from_the_menu_attaches_and_a_held_return_reaches_nothing(bool hasChanged)
    {
        ShellTerminal terminal = await ShownAsync();
        Shells.Show(terminal.Shell!.Value, "one two");
        await PictureAsync(terminal, frame => frame.Rows[0].Runs.Length > 0);
        Ui(terminal.SelectAll);
        await PictureAsync(terminal, frame => frame.Selection is not null);
        Ui(() => terminal.Pressed(ShellKey.Of("M", ShellModifiers.Control | ShellModifiers.Shift)));
        Turn();
        PopupMenuView menu = (PopupMenuView)_drawer.FindByName("Menu");
        ContentButton[] rows = [.. In<ContentButton>(menu)];
        rows.Select(row => row.IsEnabled).ShouldBe([true, true, true, true]);

        // Without a text, the selection is no longer the one that was drawn.
        if (!hasChanged)
        {
            Shells.SetSelectionText(terminal.Shell!.Value, "one two");
        }

        // A key held since before the menu came chooses nothing.
        _harness.Keyboard.IsRepeat = true;
        Ui(() => Key(rows[0]));
        Tabs.IsMenuOpen.ShouldBeTrue();
        _harness.Keyboard.IsRepeat = false;

        Ui(() => Give(rows[3]));
        Ui(() => Key(rows[3]));
        _keys.ShouldBe(Pane("LeftPane").Bar);
        await _harness.Ui.Run(() => _thread.Terminal.Read);
        await _harness.Ui.Until(() => Tabs.HasNotice || _thread.Composer.HasAttachments || _thread.Composer.HasAttachmentProblem);
        (Tabs.Notice, _thread.Composer.HasAttachments, _thread.Composer.HasShellNote).ShouldBe((hasChanged ? ShellSentences.SelectionGone : "", !hasChanged, !hasChanged));
        Turn();

        Tabs.IsMenuOpen.ShouldBeFalse();
        Typing.ShouldBeNull();
        Shells.Acts.OfType<FakeUserShells.KeySent>().ShouldBeEmpty();

        // Held on in the message it sends nothing.
        _harness.Keyboard.IsRepeat = true;
        Ui(() => _thread.Composer.HandleKey(Enter).ShouldBeTrue());
        _thread.Composer.HasAttachments.ShouldBe(!hasChanged);
        _harness.World.Threads.Sends.ShouldBeEmpty();

        static void Key(ContentButton row)
        {
            row.BeginKeyboardPress();
            row.ActivateFromKeyboard();
        }
    }

    // ---- The heading and the notices (0047, round C; DQ-404, DQ-410, infosec IS-10) ----

    private string Where(string pane = "LeftPane") => In<Label>(Pane(pane).Bar).Last().Text;

    private static ShellNoticeView[] Said(View place) => [.. In<ShellNoticeView>(place).Where(notice => notice.IsVisible)];

    private static (string Text, string Mark, int Buttons) Look(ShellNoticeView notice) =>
        (In<Label>(notice).First().Text, Icon.GetData(In<Microsoft.Maui.Controls.Shapes.Path>(notice).First()) == IconPaths.Warn ? "warn" : "info", In<ContentButton>(notice).Count(button => button.IsVisible));

    /// <summary>AC-13a: where there is little room "you type here" goes first, then the rest; the folder is always there.</summary>
    [Fact]
    public async Task The_heading_says_less_in_a_narrow_place_and_always_the_folder()
    {
        ShellTabItem tab = await OpenAsync();
        Shells.Change(tab.Id, held => held with { AgentWorking = true });
        await _harness.Ui.Until(() => tab.Tab.AgentWorking);
        Turn();
        List<string> said = [Where()];
        foreach (double width in (double[])[480, 200])
        {
            _width = width;
            Turn();
            said.Add(Where());
        }

        _width = 1136;
        Turn();
        said.Add(Where());

        const string all = "An agent is working in this folder · ~/project · you type here";
        said.ShouldBe([all, "An agent is working in this folder · ~/project", "~/project", all]);
        SemanticProperties.GetDescription(Pane("LeftPane").Bar).ShouldContain(ShellSentences.AgentWorking);
    }

    [Fact]
    public async Task A_shell_that_cannot_be_shown_has_a_row_with_a_warning_and_no_close()
    {
        ManualDispatch.Begin();
        ShellTabItem tab = await OpenAsync();
        await TurnsUntil(() => Terminals().Single().Session?.Frame is not null);
        Said(_drawer).ShouldBeEmpty();
        Shells.FailFrames(tab.Id);
        Ui(() => Terminals().Single().Drawn());
        await TurnsUntil(() => tab.IsLost);

        Look(Said(Pane("LeftPane")).ShouldHaveSingleItem()).ShouldBe((ShellSentences.Lost, "warn", 0));
        Where().ShouldBe("~/project");
    }

    /// <summary>In Split it stands over the shell it is about, whichever place is active.</summary>
    [Fact]
    public async Task A_notice_stands_over_its_own_shell_and_its_close_gives_no_shell_the_keys()
    {
        KeyboardFocus.IsInPlatform = view => _keys is VisualElement held && (ReferenceEquals(view, held) || ((IVisualTreeElement)view).GetVisualTreeDescendants().Contains(held));
        ShellTabItem left = await OpenAsync();
        Ui(Tabs.Split);
        Turn();
        Ui(() => KeyboardStop.Focus((View)_drawer.FindByName("TextStop")));
        Turn();
        Ui(() => Tabs.PasteRefused(left.Id, ShellPasteRefusal.TooLong, droppedTyping: false));
        Turn();

        Said((View)_drawer.FindByName("CommandPane")).ShouldBeEmpty();
        ShellNoticeView notice = Said(Pane("LeftPane")).ShouldHaveSingleItem();
        Look(notice).ShouldBe((ShellSentences.Refused(ShellPasteRefusal.TooLong), "info", 1));
        ContentButton close = (ContentButton)ById(notice, "button:Close this notice");
        (close.Width, close.Height, SemanticProperties.GetDescription(close)).ShouldBe((16, 16, "Close this notice"));

        Ui(() => { Give(close); close.Activate(); });
        Turn();
        (Said(_drawer).Length, Typing).ShouldBe((0, null));
        _keys.ShouldBe(Pane("LeftPane").Bar);
    }

    /// <summary>DQ-452: that the oldest lines went is said once for each shell, in a notice; the heading has the folder and the state alone, and once dismissed it is so for good.</summary>
    [Fact]
    public async Task That_a_shells_oldest_lines_went_is_said_once_until_it_is_dismissed()
    {
        List<string> announced = [];
        Action<string> before = ScreenReader.Announce;
        ScreenReader.Announce = announced.Add;
        try
        {
            ShellTabItem tab = await OpenAsync();
            string where = Where();
            Shells.Change(tab.Id, held => held with { ScrollbackCut = true });
            await _harness.Ui.Until(() => tab.SaysCut);
            Turn();

            Look(Said(Pane("LeftPane")).ShouldHaveSingleItem()).ShouldBe((ShellSentences.ScrollbackCut, "info", 1));
            Where().ShouldBe(where);
            Ui(_thread.Terminal.Close);
            Ui(_thread.Terminal.Open);
            Turn();
            Said(Pane("LeftPane")).Length.ShouldBe(1);
            announced.Count(said => said == ShellSentences.ScrollbackCut).ShouldBe(1);
            (await SaidOnReturnAsync()).ShouldBe((1, 1), "the thread's page is made anew, and a screen reader has heard it");

            Ui(() => ((ContentButton)ById(Said(Pane("LeftPane"))[0], "button:Close this notice")).Activate());
            Turn();
            Said(_drawer).ShouldBeEmpty();
            Shells.Change(tab.Id, held => held with { AgentWorking = true });
            await _harness.Ui.Until(() => tab.Tab.AgentWorking);
            Ui(_thread.Terminal.Close);
            Ui(_thread.Terminal.Open);
            Turn();
            Said(_drawer).ShouldBeEmpty();
            (await SaidOnReturnAsync()).ShouldBe((0, 1));

            ShellTabItem second = await OpenAsync();
            Shells.Change(second.Id, held => held with { ScrollbackCut = true });
            await _harness.Ui.Until(() => second.SaysCut);
            Turn();
            Said(Pane("LeftPane")).Length.ShouldBe(1);
        }
        finally
        {
            ScreenReader.Announce = before;
        }

        // What another page for the thread shows of it, and how often it has been read out by then.
        async Task<(int Shown, int Announced)> SaidOnReturnAsync()
        {
            (ThreadViewModel thread, TerminalDrawer drawer) = _harness.Ui.Run(() =>
            {
                ThreadViewModel thread = new(_harness.Services, Id, memory: _memory);
                thread.Apply(Loaded);
                thread.Terminal.Open();
                thread.Terminal.Shells.Activate();
                return (thread, new TerminalDrawer { BindingContext = thread.Terminal });
            });
            await _harness.Ui.Until(() => thread.Terminal.Shells.Tabs.Count > 0);
            Ui(ManualDispatch.Pump);
            ShellPane pane = (ShellPane)drawer.FindByName("LeftPane");
            pane.Tab.ShouldNotBeNull();
            int shown = Said(pane).Length;
            Ui(() =>
            {
                drawer.BindingContext = null;
                thread.Dispose();
            });
            return (shown, announced.Count(said => said == ShellSentences.ScrollbackCut));
        }
    }

    [Fact]
    public async Task A_notice_with_no_shell_stands_over_the_commands()
    {
        Shells.NextOpen = new ShellRefused(ShellRefusal.StartFailed);
        Ui(Tabs.Open);
        await _harness.Ui.Run(() => Tabs.Asked);
        await _harness.Ui.Until(() => Tabs.HasNotice);
        Turn();

        Look(Said((View)_drawer.FindByName("CommandPane")).ShouldHaveSingleItem()).ShouldBe((ShellSentences.Refused(ShellRefusal.StartFailed), "warn", 1));
        Said(_drawer).Length.ShouldBe(1);
    }

    // ---- The bar (0047, round C) ----

    private static IEnumerable<T> In<T>(View view) => ((IVisualTreeElement)view).GetVisualTreeDescendants().OfType<T>();

    private static View ById(View view, string id) => In<View>(view).Single(part => DesignId.GetId(part) == id);

    /// <summary>DQ-402: 36 high, and every control 24, whatever is in it.</summary>
    [Fact]
    public async Task The_bar_and_all_in_it_have_one_height()
    {
        View bar = (View)_drawer.FindByName("Bar");
        List<double> heights = [];
        Note();
        await OpenAsync();
        Note();
        Ui(() => _thread.Terminal.IsWaiting = true);
        Ui(_thread.Terminal.ToggleMaximise);
        Turn();
        ((View)_drawer.FindByName("WaitingButton")).IsVisible.ShouldBeTrue();
        Note();

        heights.ShouldBe([36, 36, 36]);

        void Note()
        {
            Turn();
            heights.Add(bar.Height);
            ContentButton[] shown = [.. In<ContentButton>(bar).Where(button => button.Width > 0 && button.IsVisible && DesignId.GetId(button) is not ("button:Close Shell 1" or "button:Close npm test"))];
            shown.Length.ShouldBeGreaterThan(3);
            shown.ShouldAllBe(button => button.Height == 24, string.Join(", ", shown.Select(button => $"{DesignId.GetId(button)} {button.Height}")));
        }
    }

    /// <summary>DQ-402: the × has a box of 16, 8 after the name and 6 from the tab's right, there without the pointer.</summary>
    [Fact]
    public async Task A_shells_cross_has_a_box_of_its_own_after_the_name()
    {
        await OpenAsync();
        View bar = (View)_drawer.FindByName("Bar");
        ContentButton tab = (ContentButton)ById(bar, "button:Shell 1"), close = (ContentButton)ById(bar, "button:Close Shell 1");
        Label name = In<Label>(tab).Single();

        (close.Width, close.Height, close.Opacity, close.IsVisible).ShouldBe((16, 16, 1, true));
        (tab.Width - close.Frame.Right).ShouldBe(6);
        (close.Frame.Left - (10 + name.Width)).ShouldBe(8, 0.001);
    }

    /// <summary>DQ-403: the accent round it while it is on, as Terminal in the header has.</summary>
    [Fact]
    public async Task Split_has_the_accent_border_while_it_is_on()
    {
        Ui(() => Themes.Apply(_drawer.Resources, Saffron.UI.Design.Generated.SaffronPalette.Dark));
        ContentButton split = (ContentButton)_drawer.FindByName("SplitButton");
        Border face = (Border)split.Content!;
        List<(bool, object?)> looks = [Look()];
        await OpenAsync();
        looks.Add(Look());
        Ui(Tabs.Split);
        looks.Add(Look());
        Ui(Tabs.Split);
        looks.Add(Look());

        object? rest = Role("Color.BorderColor"), accent = Role("Color.Accent");
        looks.ShouldBe([(false, rest), (true, rest), (true, accent), (true, rest)]);

        (bool, object?) Look() => (split.IsEnabled, (face.Stroke as SolidColorBrush)?.Color);
        object? Role(string name) => _drawer.Resources.TryGetValue(name, out object? colour) ? colour : null;
    }

    /// <summary>DQ-393: the top bar's needs-you mark in a pill, in the words' own ink.</summary>
    [Fact]
    public void Waiting_for_you_is_a_pill_with_the_needs_you_mark()
    {
        ContentButton waiting = (ContentButton)_drawer.FindByName("WaitingButton");

        In<StatusMark>(waiting).ShouldHaveSingleItem().Kind.ShouldBe(StatusMarkKind.NeedsYou);
        waiting.Variant.ShouldBe(ButtonVariant.RaisedPill);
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
