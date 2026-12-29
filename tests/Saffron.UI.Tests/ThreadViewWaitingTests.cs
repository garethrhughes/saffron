using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;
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
/// Feature 0044, AC-3 in the thread's own view: where the keyboard waits, and that the drawer gives a card the user asked for the height it needs, in the smallest window.
/// </summary>
[Collection(nameof(KeyboardStopTests))]
public sealed class ThreadViewWaitingTests : IDisposable
{
    private static readonly ThreadId Id = new("waiting-view");
    private readonly Harness _harness = new();
    private readonly List<View> _focused = [];
    private double _height = 560;
    private readonly ThreadViewModel _thread;

    static ThreadViewWaitingTests() => PopoverHeightTests.Prepare();

    public ThreadViewWaitingTests()
    {
        ManualDispatch.Begin();
        _harness.Keyboard.HoldsFrames = true;
        KeyboardStop.FocusRequested = view =>
        {
            _focused.Add(view);
            KeyboardStop.SetFocused(view, true);
            return true;
        };
        _thread = new ThreadViewModel(_harness.Services, Id);
    }

    public void Dispose()
    {
        KeyboardStop.Reset();
        _thread.Dispose();
        _harness.Dispose();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_keyboard_waits_in_the_drawer_and_goes_to_the_card_only_when_asked_by_key(bool byKey)
    {
        ThreadView view = Opened();
        ApprovalCardRow card = _harness.Ui.Run(() => _thread.Rows.Rows.OfType<ApprovalCardRow>().Single());

        _harness.Ui.Run(() => { _thread.Terminal.ShowWaiting(byKey); return 0; });
        _focused.OfType<Border>().ShouldBeEmpty();
        _focused.Count.ShouldBe(byKey ? 1 : 0);
        for (int frame = 0; frame < 8; frame++)
        {
            // Long after the drawer moved it: what a press waits from is when the card was seen.
            _harness.Time.Advance(CardPointerGuard.Length);
            int before = _focused.Count;
            Frame(view);
            if (_focused.Count > before)
            {
                card.AcceptsKeyPress().ShouldBeFalse();
            }
        }

        card.AcceptsKeyPress().ShouldBeTrue();
        _focused.OfType<ContentButton>().ShouldBeEmpty();
        _focused.Count(KeyboardStop.GetIsRead).ShouldBe(byKey ? 1 : 0);
    }

    /// <summary>The card is asked for by key, and before it is there the user has gone on to something else: the keyboard stays with them.</summary>
    [Fact]
    public void A_user_who_has_moved_on_keeps_the_keyboard()
    {
        ThreadView view = Opened();
        _harness.Ui.Run(() =>
        {
            _thread.Terminal.ShowWaiting(byKey: true);
            KeyboardStop.SetFocused(_focused.ShouldHaveSingleItem(), false);
            return 0;
        });
        for (int frame = 0; frame < 8; frame++)
        {
            Frame(view);
        }

        _focused.Count.ShouldBe(1);
    }

    /// <summary>As from the bar over the whole window: with no drawer to wait in, the keyboard is nowhere until the card has it, or the user puts it somewhere.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void With_no_drawer_it_waits_nowhere_and_goes_to_the_card_unless_the_user_moved_on(bool hasMoved)
    {
        ThreadView view = Opened();
        object? holder = null;
        KeyboardFocus.HolderInPlatform = () => holder;
        try
        {
            _harness.Ui.Run(() =>
            {
                _thread.Terminal.Close();
                _focused.Clear();
                _thread.Terminal.ShowWaiting(byKey: true);
                return 0;
            });
            holder = hasMoved ? new object() : null;
            for (int frame = 0; frame < 8; frame++)
            {
                Frame(view);
            }
        }
        finally
        {
            KeyboardFocus.HolderInPlatform = null;
        }

        _focused.Count.ShouldBe(hasMoved ? 0 : 1);
    }

    /// <summary>What was pressed goes away with the maximised drawer: had it the keyboard, that waits in the drawer, and not where the platform puts it.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Pressed_with_the_pointer_a_button_that_had_the_keyboard_leaves_it_in_the_drawer(bool had)
    {
        ThreadView view = Opened();
        _harness.Ui.Run(() =>
        {
            ContentButton waiting = ((IVisualTreeElement)view).GetVisualTreeDescendants().OfType<ContentButton>()
                .Single(button => DesignId.GetId(button) == "button:Waiting for you");
            waiting.AcceptsPointerPress = null;
            waiting.SetKeyboardFocus(had);
            waiting.Activate();
            waiting.SetKeyboardFocus(false);
            return 0;
        });
        for (int frame = 0; frame < 8; frame++)
        {
            Frame(view);
        }

        _focused.Count.ShouldBe(had ? 1 : 0);
        _focused.Count(KeyboardStop.GetIsRead).ShouldBe(0);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_drawer_gives_the_card_its_height_until_it_goes_or_the_user_sets_the_drawers_own(bool byUser)
    {
        ThreadView view = Opened();
        _harness.Ui.Run(() => { _thread.Terminal.ShowWaiting(byKey: false); return 0; });
        _harness.Ui.Run(() => { Layout(view); return 0; });
        double first = Drawer(view);
        for (int frame = 0; frame < 8; frame++)
        {
            Frame(view);
        }

        Drawer(view).ShouldBeLessThan(first);
        VirtualList list = _harness.Ui.Run(() => (VirtualList)view.FindByName("Transcript"));
        _harness.Ui.Run(() => list.ShowsLastRowWhole).ShouldBeTrue();

        _harness.Ui.Run(() =>
        {
            if (byUser)
            {
                _thread.Terminal.Size.Move(first);
            }
            else
            {
                _thread.Apply(new ThreadDeltaBatch([new HeaderChanged(Header(ThreadState.Working))]));
            }

            return 0;
        });
        Drawer(view).ShouldBe(first);
    }

    /// <summary>Infosec M-4: what a dialog, the menu or the permission chip's list (L-5) lies over hasn't been seen, and once it can be the buttons wait as for a card that has just come.</summary>
    [Theory]
    [InlineData("dialog")]
    [InlineData("menu")]
    [InlineData("allowances")]
    public void A_card_under_a_dialog_or_a_menu_has_not_been_seen(string cover)
    {
        // High enough for the whole card, its title too, over the drawer.
        _height = 640;
        ThreadView view = Opened();
        ApprovalCardRow card = _harness.Ui.Run(() =>
        {
            if (cover == "dialog")
            {
                _ = _harness.Services.Dialogs.ShowAsync(new DialogRequest("Delete?", [], [], [new("Cancel", DialogButtonKind.Ghost), new("Delete", DialogButtonKind.Danger)], 0, 0));
            }
            else if (cover == "allowances")
            {
                _thread.Composer.ToggleAllowanceListCommand.Execute(null);
                _thread.Composer.IsAllowanceListOpen.ShouldBeTrue();
            }
            else
            {
                _thread.ToggleMoreMenuCommand.Execute(null);
            }

            _thread.Terminal.ShowWaiting(byKey: false);
            return _thread.Rows.Rows.OfType<ApprovalCardRow>().Single();
        });
        See();
        (card.AllowsPointerPress(), card.AllowsKeyPress(), card.Sight.IsHeld).ShouldBe((false, false, true));

        _harness.Ui.Run(() =>
        {
            if (cover == "dialog")
            {
                _harness.Services.Dialogs.Choose(0);
            }
            else if (cover == "allowances")
            {
                _thread.Composer.CloseAllowanceListCommand.Execute(null);
            }
            else
            {
                _thread.CloseMoreMenuCommand.Execute(null);
            }

            return 0;
        });
        card.AcceptsPointerPress().ShouldBeFalse();
        See();
        (card.AllowsPointerPress(), card.AllowsKeyPress()).ShouldBe((true, true));

        void See()
        {
            for (int frame = 0; frame < 10; frame++)
            {
                Frame(view);
                _harness.Time.Advance(CardPointerGuard.Length);
            }
        }
    }

    /// <summary>
    /// Feature 0048, AC-6c: another thread is shown while the menu is open. The keyboard goes from the menu only if it is there: the user may have taken it to the side
    /// panel, where it stays.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_menu_of_a_thread_that_is_left_takes_the_keyboard_from_itself_alone(bool isInMenu)
    {
        ThreadView view = Opened();
        using ThreadViewModel other = new(_harness.Services, new ThreadId("other"));
        View menu = (View)view.FindByName("TextMenu");
        int left = 0;
        bool wasDrawn = false;
        KeyboardFocus.IsInPlatform = at => isInMenu && ReferenceEquals(at, menu);
        KeyboardFocus.LeaveInPlatform = () =>
        {
            left++;
            wasDrawn = menu.IsVisible;
        };
        try
        {
            _harness.Ui.Run(() =>
            {
                _thread.TextMenu.Open([], default);
                view.BindingContext = other;
                return 0;
            });
        }
        finally
        {
            KeyboardFocus.IsInPlatform = null;
            KeyboardFocus.LeaveInPlatform = null;
        }

        // Before it is hidden, as GTK gives the keyboard of what is hidden to the next that takes it.
        (left, wasDrawn, _thread.TextMenu.IsOpen, menu.IsVisible).ShouldBe((isInMenu ? 1 : 0, isInMenu, false, false));
    }

    /// <summary>A key held since before the menu came was pressed for something else (IS-12, as in a shell's menu).</summary>
    [Fact]
    public void A_key_held_since_before_the_menu_chooses_nothing_in_it()
    {
        ThreadView view = Opened();
        PopupMenuView menu = (PopupMenuView)view.FindByName("TextMenu");

        _harness.Keyboard.IsRepeat = true;
        menu.AcceptsKeyPress!().ShouldBeFalse();
        _harness.Keyboard.IsRepeat = false;
        menu.AcceptsKeyPress!().ShouldBeTrue();
    }

    private double Drawer(ThreadView view) => _harness.Ui.Run(() => ((RowDefinition)view.FindByName("TerminalRow")).Height.Value);

    private void Frame(ThreadView view) => _harness.Ui.Run(() =>
    {
        Layout(view);
        ManualDispatch.Pump();
        _harness.Keyboard.Paint();
        return 0;
    });

    private void Layout(ThreadView view)
    {
        LaidOut.Attach(view);
        ((IView)view).Measure(656, _height);
        ((IView)view).Arrange(new Rect(0, 0, 656, _height));
    }

    private static ThreadHeader Header(ThreadState state) =>
        new(Id, "Long thread", new ThreadLocation(ThreadLocationKind.Scratchpad, "Scratchpad"), state, ThreadStateReason.None, CanPause: true);

    private ThreadView Opened()
    {
        ThreadItem[] items = [.. Enumerable.Range(1, 60).Select(seq => new UserMessageItem(seq, "Note " + seq))];
        ApprovalCard card = new(90, 89, "Bash", ToolKind.Command, "npm install", "It adds a dependency.", "Every command asks first in this thread.", ApprovalOfferKind.Exact, null, 0);
        return _harness.Ui.Run(() =>
        {
            _thread.Apply(new ThreadDeltaBatch([new ThreadReset(new ThreadSnapshot(Header(ThreadState.NeedsYou), items, 1, HasOlder: false, new ComposerState(SendBlock.ThreadBusy, []) { Allowances = [ThreadAllowance.Reading] }, Approval: card))]));
            _thread.Terminal.Open();
            _thread.Terminal.ToggleMaximise();
            ThreadView view = new() { BindingContext = _thread };
            VirtualList list = (VirtualList)view.FindByName("Transcript");
            list.RowTemplate = new LaidOutRows();
            ((IScrollViewController)list).ScrollToRequested += (_, args) => ((IScrollViewController)list).SetScrolledPosition(0, args.ScrollY);
            Layout(view);
            return view;
        });
    }
}
