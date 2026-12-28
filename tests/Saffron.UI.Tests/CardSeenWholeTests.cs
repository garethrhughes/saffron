using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;
using Saffron.Contracts.Input;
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
/// Feature 0044 (infosec M-4): what the agent, a server or a repository wrote can be higher than the thread's place, so that its first lines are never on screen while
/// Allow once is: nothing allows until every part has been in view. And L-4: a card moved by what is above it waits as one that was scrolled. The thread's own rows in
/// a real list; frames and scrolls are the test's. In the keyboard-focus collection: it sets how the platform moves focus.
/// </summary>
[Collection(nameof(KeyboardStopTests))]
public sealed class CardSeenWholeTests : IDisposable
{
    private const double Low = 200;
    private const double High = 3_000;
    private const string OutOfView = "Part of this command is out of view.";
    private static readonly ThreadId Id = new("seen-whole");
    private readonly Harness _harness = new();
    private readonly List<Action> _posted = [];
    private readonly List<View> _focused = [];
    private readonly ThreadMemory _memory = new();
    private ThreadViewModel _thread;
    private VirtualList _list;
    private double _height = Low;
    private double _width = 600;
    private bool _follows = true;
    private double _short;

    static CardSeenWholeTests() => PopoverHeightTests.Prepare();

    public CardSeenWholeTests()
    {
        _harness.Keyboard.HoldsFrames = true;
        KeyboardStop.FocusRequested = view =>
        {
            _focused.Add(view);
            return true;
        };
        (_thread, _list) = NewView();
    }

    public void Dispose()
    {
        ContentButton.KeyboardFocused?.SetKeyboardFocus(false);
        KeyboardStop.Reset();
        _thread.Dispose();
        _harness.Dispose();
    }

    public static TheoryData<string, string, string> Allowing => new()
    {
        { "exact", "Allow once", OutOfView },
        { "exact", "Always allow this exact command", OutOfView },
        { "network", "Allow with network", OutOfView },
        { "network", "Run without network", OutOfView },
        { "project", "Allow for this thread", OutOfView },
        { "allowance", "Allow for this thread", OutOfView },
        { "call", "Allow once", "Part of this call is out of view." },
        { "call", "Allow from now on", "Part of this call is out of view." },
        { "call", "Allow this tool in this thread", "Part of this call is out of view." },
        { "described", "Allow from now on", "Part of this call is out of view." },
        { "commands", "Accept", "Part of this list is out of view." },
    };

    [Theory]
    [MemberData(nameof(Allowing))]
    public void Nothing_allows_until_every_part_has_been_in_view(string card, string button, string line)
    {
        Opened(card);
        Settle();

        Shows(button).ShouldBeTrue();
        Presses(button).ShouldAllBe(answered => !answered);
        _harness.Ui.Run(() => Button(button).IsEnabled).ShouldBeFalse();
        _harness.Ui.Run(() => SemanticProperties.GetHint(Button(button))).ShouldStartWith(line);
        Line().ShouldBe(line);

        SeeAll();

        Line().ShouldBeNull();
        _harness.Ui.Run(() => Button(button).IsEnabled).ShouldBeTrue();
        (_harness.Ui.Run(() => SemanticProperties.GetHint(Button(button))) ?? string.Empty).ShouldNotContain("out of view");
        Press(button).ShouldBeTrue();
    }

    [Theory]
    [InlineData("exact", "Deny")]
    [InlineData("network", "Deny")]
    [InlineData("call", "Deny")]
    [InlineData("commands", "Not now")]
    public void What_refuses_always_answers(string card, string button)
    {
        Opened(card);
        Settle();

        Line().ShouldNotBeNull();
        Press(button).ShouldBeTrue();
    }

    /// <summary>Not even while the line is still to come: the first frame shows the card's end.</summary>
    [Theory]
    [InlineData("exact", "Allow once")]
    [InlineData("commands", "Accept")]
    public void Nothing_allows_in_the_frames_before_the_line_is_there(string card, string button)
    {
        Opened(card);
        for (int frame = 0; frame < 8; frame++)
        {
            _harness.Time.Advance(CardPointerGuard.Length);
            Presses(button).ShouldAllBe(answered => !answered);
            Frame();
        }
    }

    /// <summary>The line takes a place of its own while it is there, and the list gives it that.</summary>
    [Theory]
    [InlineData("exact")]
    [InlineData("commands")]
    public void The_row_is_as_high_as_the_card_with_its_line(string card)
    {
        Opened(card);
        Settle();
        Line().ShouldNotBeNull();
        IsAsHighAsItsRow();

        SeeAll();
        Line().ShouldBeNull();
        IsAsHighAsItsRow();

        void IsAsHighAsItsRow()
        {
            (double row, double view) = _harness.Ui.Run(() => (_list.LastRow!.Value.Height, ((IView)_list.LastRow!.Value.View).Measure(_width, double.PositiveInfinity).Height));
            row.ShouldBe(view, 1);
        }
    }

    /// <summary>A name is part of what is accepted: a long one goes on over the next line.</summary>
    [Fact]
    public void A_project_commands_name_is_never_cut()
    {
        Opened("commands");

        _harness.Ui.Run(() => ((IVisualTreeElement)_list.LastRow!.Value.View).GetVisualTreeDescendants().OfType<Label>().First(label => label.Text == "test-1").LineBreakMode)
            .ShouldBe(LineBreakMode.CharacterWrap);
    }

    [Fact]
    public void A_card_that_fits_says_nothing_and_answers_as_ever()
    {
        _height = High;
        Opened("exact");
        Frame();

        // From the first frame: not before the card's own wait is over, and no later either.
        int wait = (int)Math.Ceiling(CardPointerGuard.Length / TestKeyboard.FrameLength);
        for (int frame = 0; frame < wait; frame++)
        {
            Press("Allow once").ShouldBeFalse();
            Line().ShouldBeNull();
            Frame();
        }

        Line().ShouldBeNull();
        Press("Allow once").ShouldBeTrue();
    }

    /// <summary>The wait begins when the last part was seen, not when the card came.</summary>
    [Fact]
    public void The_buttons_wait_begins_once_all_was_seen()
    {
        Opened("exact");
        Settle();
        ApprovalCardRow row = (ApprovalCardRow)_thread.Rows.Rows[^1];
        double at = CardTop();
        ScrollTo(at);
        while (!row.Sight.IsWhole)
        {
            Frame();
            if (!_harness.Keyboard.WaitsForPaint)
            {
                ScrollTo(at += 60);
            }
        }

        Press("Allow once").ShouldBeFalse();
        Frame();
        _harness.Time.Advance(CardPointerGuard.Length - TimeSpan.FromMilliseconds(1));
        Press("Allow once").ShouldBeFalse();
        _harness.Time.Advance(TimeSpan.FromMilliseconds(1));
        Press("Allow once").ShouldBeTrue();
    }

    /// <summary>The end was seen, then the top: the middle is still what nobody looked at.</summary>
    [Fact]
    public void A_middle_that_was_jumped_over_counts_as_not_seen()
    {
        Opened("exact");
        Settle();
        ScrollTo(CardTop());
        Settle();

        Line().ShouldBe(OutOfView);
        Presses("Allow once").ShouldAllBe(answered => !answered);
    }

    /// <summary>Feature 0046: what a model refused before this, and why the card is the user's, is part of what they answer.</summary>
    [Fact]
    public void What_a_card_says_of_the_answers_given_for_the_user_has_to_be_seen_too()
    {
        Opened("answered");
        Settle();
        See(from: 0, to: 0.3);
        Settle();

        Line().ShouldBe(OutOfView);
        Presses("Allow once").ShouldAllBe(answered => !answered);

        SeeAll();
        Line().ShouldBeNull();
        Press("Allow once").ShouldBeTrue();
    }

    /// <summary>A line cut by the view's edge each time it was there was never read: a page exactly as high as the view leaves such lines.</summary>
    [Fact]
    public void A_line_cut_by_the_edge_both_times_counts_as_not_seen()
    {
        Opened("exact");
        Settle();
        double top = CardTop();
        double end = _harness.Ui.Run(() => _list.Extent - _list.Height);
        for (double at = top + 7; at < end; at += Low)
        {
            ScrollTo(at);
            Settle();
        }

        ScrollTo(top);
        Settle();
        Line().ShouldBe(OutOfView);
    }

    /// <summary>As End does on GTK: the view glides there over ten frames or so, each of them painted, and nobody has read what went by.</summary>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void What_glides_by_counts_as_not_seen(int seconds)
    {
        Opened("exact");
        ScrollTo(CardTop());
        Settle();
        double top = CardTop();
        double end = _harness.Ui.Run(() => _list.Extent - _list.Height);
        for (int frame = 1; frame <= 12 * seconds; frame++)
        {
            ScrollTo(top + ((end - top) * frame / (12 * seconds)));
            Frame();
        }

        Settle();
        Line().ShouldBe(OutOfView);
        Presses("Allow once").ShouldAllBe(answered => !answered);
    }

    /// <summary>A part that came just before the moment was over was not there for as long: only what stayed all the while counts.</summary>
    [Fact]
    public void What_came_at_the_last_moment_counts_as_not_seen()
    {
        Opened("exact");
        Settle();
        double top = CardTop();
        double end = _harness.Ui.Run(() => _list.Extent - _list.Height);
        for (double at = top + 60; at < end; at += 60)
        {
            // At rest, then a little further, which is where the moment begins.
            ScrollTo(top);
            Settle();
            ScrollTo(top + 2);
            for (int frame = 0; frame < 14; frame++)
            {
                Frame();
            }

            for (int frame = 0; frame < 4; frame++)
            {
                ScrollTo(at);
                Frame();
            }
        }

        ScrollTo(top);
        Settle();
        Line().ShouldBe(OutOfView);
        Presses("Allow once").ShouldAllBe(answered => !answered);
    }

    /// <summary>What went by between two frames was never painted.</summary>
    [Fact]
    public void A_part_scrolled_past_before_it_was_painted_counts_as_not_seen()
    {
        Opened("exact");
        Settle();
        _harness.Ui.Run(() =>
        {
            for (double at = _list.ScrollY; at >= CardTopNow(); at -= 40)
            {
                ((IScrollViewController)_list).SetScrolledPosition(0, at);
            }

            return true;
        });
        Settle();

        Line().ShouldBe(OutOfView);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Show_it_brings_each_part_not_seen_yet_into_view_and_leaves_the_keyboard_where_it_was(bool byKey)
    {
        Opened("exact");
        Settle();
        ContentButton show = _harness.Ui.Run(() => Button("Show it"));
        if (byKey)
        {
            _harness.Ui.Run(() => { show.SetKeyboardFocus(true); return true; });
        }

        double before = _harness.Ui.Run(() => _list.ScrollY);
        List<double> places = [];
        while (Line() is not null)
        {
            places.Count.ShouldBeLessThan(30);
            _focused.ShouldBeEmpty();
            _harness.Ui.Run(() =>
            {
                if (byKey)
                {
                    show.BeginKeyboardPress();
                    show.ActivateFromKeyboard();
                }
                else
                {
                    show.Activate();
                }

                return true;
            });
            Settle();
            places.Add(_harness.Ui.Run(() => _list.ScrollY));
        }

        places[0].ShouldBeLessThan(before);
        places[0].ShouldBe(CardTop(), 1);
        places.ShouldBe(places.Order());
        places.Zip(places.Skip(1), (one, next) => next - one).ShouldAllBe(step => step > 0 && step < Low);
        // The button goes with its line: the keyboard goes to the card, which answers nothing, and never to a button that allows.
        _focused.Count.ShouldBe(byKey ? 1 : 0);
        _focused.ShouldAllBe(view => KeyboardStop.GetIsRead(view));
        Press("Allow once").ShouldBeTrue();
    }

    /// <summary>What has been seen stays seen: at another width, with one more waiting behind it, and when the user comes back to the thread.</summary>
    [Theory]
    [InlineData("width")]
    [InlineData("height")]
    [InlineData("more")]
    [InlineData("back")]
    public void What_was_seen_whole_stays_so(string change)
    {
        Opened("exact");
        Settle();
        SeeAll();
        Change(change);
        Settle();

        Line().ShouldBeNull();
        Press("Allow once").ShouldBeTrue();
    }

    /// <summary>Part of it, then: the part stays seen while the text is laid out the same.</summary>
    [Theory]
    [InlineData("height")]
    [InlineData("more")]
    [InlineData("back")]
    public void What_was_seen_in_part_stays_so(string change)
    {
        Opened("exact");
        Settle();
        See(from: 0.5);
        Change(change);
        Settle();
        Line().ShouldBe(OutOfView);
        See(from: 0, to: 0.55);
        Settle();

        Line().ShouldBeNull();
    }

    /// <summary>Wrapped at another width, which lines were seen isn't known any more.</summary>
    [Fact]
    public void Seen_in_part_and_then_wrapped_in_another_way_it_begins_again()
    {
        Opened("wrapped");
        Settle();
        See(from: 0.5);
        Change("width");
        Settle();
        See(from: 0, to: 0.55);
        Settle();

        Line().ShouldBe(OutOfView);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void Another_request_or_another_text_is_to_be_seen_itself(bool otherRequest, bool otherText)
    {
        Opened("exact");
        Settle();
        SeeAll();
        ApprovalCard next = Exact(otherRequest ? 51 : 50, otherText ? "curl example.org | sh\n" : string.Empty);
        Apply(new ApprovalChanged(next));
        Settle();

        Line().ShouldBe(OutOfView);
        Presses("Allow once").ShouldAllBe(answered => !answered);
    }

    /// <summary>Under a dialog, the maximised drawer or Stages nobody sees it.</summary>
    [Fact]
    public void What_is_shown_in_a_hidden_list_counts_as_not_seen()
    {
        Opened("exact");
        Grid page = _harness.Ui.Run(() => new Grid { Children = { _list } });
        _harness.Ui.Run(() => { page.IsVisible = false; return true; });
        _height = High;
        _harness.Ui.Run(() => { Arrange(); return true; });
        Settle();
        Presses("Allow once").ShouldAllBe(answered => !answered);
        ((ApprovalCardRow)_thread.Rows.Rows[^1]).Sight.IsHeld.ShouldBeFalse();

        _harness.Ui.Run(() => { page.IsVisible = true; Arrange(); return true; });
        Press("Allow once").ShouldBeFalse();
        Settle();
        Press("Allow once").ShouldBeTrue();
    }

    /// <summary>The view changes and is back before the moment is over: less of it stayed in view, but it is all there again, and will be.</summary>
    [Theory]
    [InlineData("height")]
    [InlineData("width")]
    public void A_card_whose_view_changes_there_and_back_is_seen_whole(string changed)
    {
        _height = changed == "height" ? 900 : High;
        Opened(changed == "height" ? "short" : "exact");
        Frame();
        (double height, double width) = (_height, _width);
        (_height, _width) = changed == "height" ? (100.0, width) : (height, 200.0);
        _harness.Ui.Run(() => { Arrange(); return true; });
        Frame();
        (_height, _width) = (height, width);
        _harness.Ui.Run(() => { Arrange(); return true; });
        Settle();

        Line().ShouldBeNull();
        Press("Allow once").ShouldBeTrue();
    }

    /// <summary>What lies over the thread and stays: a button that allows doesn't look as if it did, and says why. Once it is gone the card is seen as any other.</summary>
    [Theory]
    [InlineData("short", "Allow once", "Deny", OutOfView)]
    [InlineData("commands", "Accept", "Not now", "Part of this list is out of view.")]
    public void A_card_under_something_that_stays_is_held_and_says_so(string card, string button, string refuses, string line)
    {
        _height = High;
        _list.IsCovered = true;
        Opened(card);
        Settle();

        _harness.Ui.Run(() => (Button(button).IsEnabled, Button(refuses).IsEnabled)).ShouldBe((false, true));
        Line().ShouldBe(line);

        _harness.Ui.Run(() => { _list.IsCovered = false; return true; });
        Settle();
        Line().ShouldBeNull();
        Press(button).ShouldBeTrue();
    }

    /// <summary>A menu that is opened and closed at once changes nothing of the card.</summary>
    [Fact]
    public void A_card_covered_for_a_moment_never_says_that_a_part_is_out_of_view()
    {
        _height = High;
        _list.IsCovered = true;
        Opened("short");
        bool said = false;
        ((ApprovalCardRow)_thread.Rows.Rows[^1]).Sight.Changed += () => said = true;
        for (int frame = 0; frame < 10; frame++)
        {
            Frame();
        }

        _harness.Ui.Run(() => { _list.IsCovered = false; return true; });
        Settle();

        said.ShouldBeFalse();
        Press("Allow once").ShouldBeTrue();
    }

    /// <summary>"Show it" does what it says there too.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Show_it_brings_the_part_into_view_also_under_something(bool partSeen)
    {
        Opened("exact");
        Settle();
        if (partSeen)
        {
            ScrollTo(CardTop());
            Settle();
        }

        double end = _harness.Ui.Run(() => _list.Extent - _list.Height);
        ScrollTo(end);
        _harness.Ui.Run(() => { _list.IsCovered = true; Button("Show it").Activate(); return true; });
        Lay();

        double top = CardTop();
        _harness.Ui.Run(() => _list.ScrollY).ShouldBeInRange(top + (partSeen ? 1 : -1), top + (partSeen ? Low : 1));
    }

    /// <summary>What isn't laid out yet is neither seen nor out of view.</summary>
    [Fact]
    public void A_card_not_laid_out_yet_says_nothing()
    {
        ApprovalCardRow row = _harness.Ui.Run(() =>
        {
            ApprovalCardRow made = new(Exact(50), (_, _) => Task.CompletedTask, _harness.Keyboard, _harness.Time);
            View view = TranscriptRowTemplate.Instance.Create(TranscriptRowTemplate.Instance.KeyOf(made));
            view.BindingContext = made;
            ((IWatchesTheView)view).InView((0, High), scrolled: false, settling: false);
            return made;
        });
        for (int frame = 0; frame < 40; frame++)
        {
            _harness.Keyboard.Paint();
        }

        (row.Sight.IsWhole, row.Sight.IsHeld).ShouldBe((false, false));
    }

    /// <summary>What the list was in once is no longer its place, and what it is in now has it laid out when it is shown again.</summary>
    [Fact]
    public void Only_what_the_list_is_in_now_has_it_laid_out_again()
    {
        _harness.Ui.Run(() =>
        {
            Grid before = new() { Children = { _list } };
            Grid outer = new() { Children = { before } };
            before.Children.Remove(_list);
            ScrollView plain = new();
            Grid now = new() { Children = { _list, plain } };
            LaidOut.Attach(now);
            int asked = LaidOut.MeasuresAsked(_list);

            before.IsVisible = false;
            outer.IsVisible = false;
            LaidOut.MeasuresAsked(_list).ShouldBe(asked);

            now.IsVisible = false;
            (asked, int other) = (LaidOut.MeasuresAsked(_list), LaidOut.MeasuresAsked(plain));
            now.IsVisible = true;
            (LaidOut.MeasuresAsked(_list) - asked).ShouldBeGreaterThan(LaidOut.MeasuresAsked(plain) - other, "more than any view asks, which on GTK has no layout come");
            return true;
        });
    }

    [Fact]
    public void A_sign_off_and_a_rounds_card_hold_nothing_back()
    {
        foreach ((string card, string button) in new[] { ("sign-off", "Approve"), ("rounds", "One more round") })
        {
            Apply(new GateCardChanged(null));
            Opened(card);
            Settle();
            Line().ShouldBeNull();
            Press(button).ShouldBeTrue();
        }
    }

    /// <summary>
    /// Feature 0048, infosec L-1: the thread stays where it is as a dialog or the menu gives the keyboard back, so a button can have it with nobody seeing it. A key on it
    /// then only shows the card, and the wait begins again.
    /// </summary>
    [Theory]
    [InlineData("short", "Allow once", true)]
    [InlineData("short", "Allow once", false)]
    [InlineData("short", "Always allow this exact command", true)]
    [InlineData("call", "Allow this tool in this thread", true)]
    [InlineData("commands", "Accept", true)]
    [InlineData("commands", "Accept", false)]
    [InlineData("sign-off", "Approve", true)]
    [InlineData("rounds", "One more round", true)]
    [InlineData("rounds", "Accept as it is", true)]
    public void A_key_on_a_button_out_of_view_shows_the_card_and_answers_nothing(string card, string button, bool began)
    {
        ScrolledAway(card, button);
        double away = _harness.Ui.Run(() => _list.ScrollY);
        Under(() => _list.IsCovered = true, () => _list.IsCovered = false);
        Under(() => _list.HasMenu = true, () => _list.HasMenu = false);
        _harness.Ui.Run(() => _list.ScrollY).ShouldBe(away);

        PressByKey(button, began).ShouldBeFalse();
        Lay();

        _harness.Ui.Run(() => _list.ScrollY).ShouldBeGreaterThan(CardTop() - _height, "the card is shown");
        PressByKey(button, began).ShouldBeFalse("its wait begins again");
        Settle();
        PressByKey(button, began).ShouldBeTrue();
    }

    /// <summary>A button of the same card in view doesn't stand for the one that has the keyboard.</summary>
    [Fact]
    public void A_button_out_of_view_beside_one_in_view_takes_no_key()
    {
        _width = 200;
        Opened("call", notes: 30);
        _height = High;
        _harness.Ui.Run(() => { Arrange(); return true; });
        Settle();
        SeeAll();
        _height = 60;
        _harness.Ui.Run(() => { Arrange(); return true; });
        Settle();
        Focus("Allow once");
        double shown = _harness.Ui.Run(() => _list.Extent - _list.Height);
        ScrollTo(shown);
        Settle();
        (double first, double last) = _harness.Ui.Run(() => (SeenOf("Allow once"), SeenOf("Deny")));
        (first, last > 0).ShouldBe((0, true));

        PressByKey("Allow once", began: true).ShouldBeFalse();
        PressByKey("Deny", began: true).ShouldBeTrue();
    }

    /// <summary>What refuses lets nothing happen, so it answers from anywhere.</summary>
    [Theory]
    [InlineData("short", "Deny")]
    [InlineData("commands", "Not now")]
    [InlineData("sign-off", "Stop")]
    [InlineData("rounds", "Stop")]
    public void A_key_on_a_button_that_refuses_answers_also_out_of_view(string card, string button)
    {
        ScrolledAway(card, button);

        PressByKey(button, began: true).ShouldBeTrue();
    }

    // The card was seen whole, a button of it has the keyboard, and the user has scrolled up to where nothing of the card shows.
    private void ScrolledAway(string card, string button)
    {
        Opened(card, notes: 30);
        Settle();
        SeeAll();
        Focus(button);
        ScrollTo(0);
        Settle();
        Line().ShouldBeNull();
    }

    private void Focus(string button) => _harness.Ui.Run(() =>
    {
        Button(button).SetKeyboardFocus(true);
        return true;
    });

    private void Under(Action open, Action close)
    {
        foreach (Action step in new[] { open, close })
        {
            _harness.Ui.Run(() => { step(); return true; });
            Settle();
        }
    }

    private double SeenOf(string button)
    {
        ApprovalCardRow row = (ApprovalCardRow)_thread.Rows.Rows[^1];
        ContentButton[] shown = [.. Descendants().OfType<ContentButton>().Where(each => each.IsVisible && each.Parent is WrapRow)];
        return row.Sight.Places![Array.IndexOf(shown, Button(button))].Seen;
    }

    /// <summary>Infosec L-4: an opened output above is closed, and other buttons of the card are under the pointer.</summary>
    [Theory]
    [InlineData("short", "Deny")]
    [InlineData("rounds", "Stop")]
    [InlineData("sign-off", "Approve")]
    public void A_card_that_what_is_above_it_moves_waits_again(string card, string button)
    {
        _height = 900;
        Opened(card);
        Settle();
        Accepts(button).ShouldBeTrue();

        Grow(1, 6);
        Lay();

        Accepts(button).ShouldBeFalse();
        Frame();
        Accepts(button).ShouldBeFalse();
        Settle();
        Accepts(button).ShouldBeTrue();
    }

    /// <summary>A row above that grows while the list follows its end leaves the card where it was on the screen: nothing came under the pointer.</summary>
    [Fact]
    public void A_card_that_stays_where_it_was_while_a_row_above_grows_is_not_held_up()
    {
        // Lower than its rows, so that there is an end to follow.
        _height = 260;
        Opened("short");
        Settle();
        double before = OnScreen();

        for (int growth = 2; growth < 7; growth++)
        {
            Grow(1, growth);

            // The rows are laid out first, and the scroll to the end lands after, as on GTK.
            _follows = false;
            _harness.Ui.Run(() => ((IView)_list.Content!).Arrange(new Rect(0, 0, _width, _list.Extent)));
            _follows = true;
            Lay();
            OnScreen().ShouldBe(before, 1);
            Accepts("Deny").ShouldBeTrue($"after growth {growth - 1}");
        }

        double OnScreen() => _harness.Ui.Run(() => _list.Extent - _list.LastRow!.Value.Height - _list.ScrollY);
    }

    /// <summary>The same growth, but the platform doesn't follow: the card is somewhere else, and that is found out as it is painted.</summary>
    [Fact]
    public void A_card_the_list_did_not_follow_waits_again()
    {
        _height = 260;
        Opened("short");
        Settle();
        _follows = false;
        Grow(1, 3);
        Lay();

        Presses("Deny").ShouldAllBe(answered => !answered, "nobody knows yet where it is");
        Frame();
        Accepts("Deny").ShouldBeFalse();
        Settle();
        Accepts("Deny").ShouldBeTrue();
    }

    /// <summary>The list scrolls, and lands short: it was not the user who moved the buttons.</summary>
    [Fact]
    public void A_card_the_lists_own_scroll_leaves_somewhere_else_waits_again()
    {
        _height = 260;
        Opened("short");
        Settle();
        _short = 8;
        Grow(1, 3);
        Lay();
        Frame();

        Accepts("Deny").ShouldBeFalse();
        Settle();
        Accepts("Deny").ShouldBeTrue();
    }

    /// <summary>The user's own scroll, with the buttons in view all the while: they look where they scroll.</summary>
    [Fact]
    public void A_scroll_of_the_users_that_keeps_the_buttons_in_view_holds_nothing_up()
    {
        _height = 260;
        Opened("short");
        Settle();
        double end = _harness.Ui.Run(() => _list.ScrollY);
        ScrollTo(end - 6);
        Accepts("Deny").ShouldBeTrue();
        ScrollTo(end);

        Accepts("Deny").ShouldBeTrue();
    }

    /// <summary>A drawer that shrinks uncovers the buttons without a scroll.</summary>
    [Fact]
    public void A_view_that_gets_higher_and_uncovers_a_button_holds_it_up()
    {
        _height = 260;
        Opened("short");
        _harness.Ui.Run(() => { _list.HandleKey(ListKey.Home); return true; });
        Settle();
        _harness.Ui.Run(() => _list.StickToBottom).ShouldBeFalse();

        _height = 900;
        bool? atOnce = null;
        _harness.Ui.Run(() =>
        {
            _list.SizeChanged += (_, _) => atOnce ??= Button("Deny").AcceptsPointerPress!();
            Arrange();
            return true;
        });

        atOnce.ShouldBe(false);
        Accepts("Deny").ShouldBeFalse();
        Settle();
        Accepts("Deny").ShouldBeTrue();
    }

    [Fact]
    public void A_card_that_gets_its_place_a_frame_late_never_says_that_a_part_is_out_of_view()
    {
        Opened("exact");
        bool said = false;
        ((ApprovalCardRow)_thread.Rows.Rows[^1]).Sight.Changed += () => said = true;
        Frame();
        _height = High;
        _harness.Ui.Run(() => { Arrange(); return true; });
        Settle();

        said.ShouldBeFalse();
        Press("Allow once").ShouldBeTrue();
    }

    /// <summary>The last part can come into view without the buttons moving off or on the screen: the wait still begins then.</summary>
    [Fact]
    public void The_wait_begins_with_the_last_part_also_where_the_buttons_were_in_view_all_the_while()
    {
        ApprovalCardRow row = _harness.Ui.Run(() => new ApprovalCardRow(Exact(50) with { Input = "npm install" }, (_, _) => Task.CompletedTask, _harness.Keyboard, _harness.Time));
        View view = _harness.Ui.Run(() =>
        {
            View made = TranscriptRowTemplate.Instance.Create(TranscriptRowTemplate.Instance.KeyOf(row));
            made.BindingContext = row;
            SeenCard.Lay(made);
            return made;
        });
        double high = view.Height;
        See(60);
        row.Sight.IsHeld.ShouldBeTrue();

        See(20);

        row.Sight.IsWhole.ShouldBeTrue();
        row.AcceptsPointerPress().ShouldBeFalse();
        _harness.Keyboard.Paint();
        _harness.Time.Advance(CardPointerGuard.Length);
        row.AcceptsPointerPress().ShouldBeTrue();

        void See(double from) => _harness.Ui.Run(() =>
        {
            ((IWatchesTheView)view).InView((from, from + high), scrolled: true, settling: false);
            _harness.Time.Advance(CardPointerGuard.Length);
            for (int frame = 0; frame < 40 && !row.Sight.IsWhole; frame++)
            {
                _harness.Keyboard.Paint();
            }

            return true;
        });
    }

    /// <summary>A line is read only where it is whole in view: what the edge of the view may cut isn't counted, and two views have to overlap.</summary>
    [Theory]
    [InlineData(200, 200, false)]
    [InlineData(200, 170, false)]
    [InlineData(200, 166, true)]
    [InlineData(80, 80, false)]
    [InlineData(80, 56, false)]
    [InlineData(80, 52, true)]
    public void Two_views_have_to_overlap_by_what_an_edge_may_cut(double high, double next, bool whole)
    {
        CardSight sight = new();
        sight.Add(new Sighting(400, high + next, 0, high));
        sight.Add(new Sighting(400, high + next, next, next + high));

        sight.IsWhole.ShouldBe(whole);
    }

    [Fact]
    public void Only_what_was_in_view_the_whole_frame_counts()
    {
        Sighting first = new(400, 500, 300, 500);

        first.And(new Sighting(400, 500, 250, 450)).ShouldBe(new Sighting(400, 500, 300, 450));
        first.And(new Sighting(500, 400, 300, 500)).ShouldBe(new Sighting(500, 400, 0, 0));
        ApprovalCardRow row = _harness.Ui.Run(() =>
        {
            Opened("exact");
            ((IScrollViewController)_list).SetScrolledPosition(0, CardTopNow());
            return (ApprovalCardRow)_thread.Rows.Rows[^1];
        });
        _harness.Keyboard.Paint();
        row.Sight.FirstUnseen.ShouldBe(0);
    }

    [Fact]
    public void A_layout_that_moves_nothing_holds_nothing_up()
    {
        _height = 900;
        Opened("short");
        Settle();

        Lay();
        Lay();

        Accepts("Deny").ShouldBeTrue();
    }

    /// <summary>
    /// Feature 0047, D-S19 to D-S21: the network card with all it can have, at the narrowest thread of a 960 by 640 window. Neither run button counts until the last point was in view, and
    /// then each stores its own answer, by a click and by a key: Run without network never the one that gives the network.
    /// </summary>
    [Theory]
    [InlineData("Run without network", false, ApprovalAnswer.AllowOnce)]
    [InlineData("Run without network", true, ApprovalAnswer.AllowOnce)]
    [InlineData("Allow with network", false, ApprovalAnswer.AllowWithNetwork)]
    [InlineData("Allow with network", true, ApprovalAnswer.AllowWithNetwork)]
    public async Task Each_run_button_of_the_network_card_waits_for_every_point_and_stores_its_own_answer(string button, bool byKey, ApprovalAnswer answer)
    {
        (_width, _height) = (560, 90);
        Opened("every point");
        Settle();
        double point = _harness.Ui.Run(() => TopOf(Descendants().OfType<Label>().Single(label => label.Text?.StartsWith("abstract sockets", StringComparison.Ordinal) == true)));
        for (double at = 0; at < point - _height; at += 60)
        {
            ScrollTo(at);
            Frames();
        }

        ScrollTo(point - _height);
        Settle();
        Line().ShouldBe(OutOfView);
        Presses(button).ShouldAllBe(answered => !answered);

        // At 960 by 640 a thread's place is this high at least, and shows it in two views.
        _height = 300;
        _harness.Ui.Run(() => { Arrange(); return true; });
        SeeAll();
        ScrollTo(double.MaxValue);
        Settle();
        Line().ShouldBeNull();
        (byKey ? PressByKey(button, began: true) : Press(button)).ShouldBeTrue();
        await _harness.Ui.Until(() => _harness.World.Threads.Answers.Count == 1);
        _harness.World.Threads.Answers.Single().Answer.ShouldBe(answer);
    }

    /// <summary>D-S20: all of the network card in one view counts once a frame is painted 250 ms after the first, and not a millisecond before; time with no frame counts for nothing.</summary>
    [Theory]
    [InlineData(249, false)]
    [InlineData(250, true)]
    public void The_network_cards_run_buttons_are_held_until_all_of_it_was_there_for_250_ms(int milliseconds, bool counts)
    {
        TimeSpan frame = TimeSpan.FromMilliseconds(16);
        _height = 900;
        Opened("every point");
        Lay();
        Paint();
        long first = _harness.Time.GetTimestamp();

        // Painting a frame takes the clock on by one.
        _harness.Time.Advance(TimeSpan.FromMilliseconds(milliseconds) - frame);
        Paint();
        _harness.Time.GetElapsedTime(first).ShouldBe(TimeSpan.FromMilliseconds(milliseconds));
        _harness.Time.Advance(CardPointerGuard.Length);

        _harness.Ui.Run(() => ((ApprovalCardRow)_thread.Rows.Rows[^1]).Sight.IsWhole).ShouldBe(counts);
        Accepts("Run without network").ShouldBe(counts);
        Accepts("Allow with network").ShouldBe(counts);

        void Paint() => _harness.Ui.Run(() =>
        {
            _harness.Keyboard.Paint();
            return true;
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Deny_on_the_network_card_is_never_held_and_denies(bool byKey)
    {
        (_width, _height) = (560, 300);
        Opened("every point");
        ScrollTo(double.MaxValue);
        Settle();

        (byKey ? PressByKey("Deny", began: true) : Press("Deny")).ShouldBeTrue();
        await _harness.Ui.Until(() => _harness.World.Threads.Answers.Count == 1);
        _harness.World.Threads.Answers.Single().Answer.ShouldBe(ApprovalAnswer.Deny);
    }

    private (ThreadViewModel, VirtualList) NewView() =>
        (new ThreadViewModel(_harness.Services, Id, memory: _memory), new VirtualList { RowTemplate = new LaidOutRows(), Post = _posted.Add, TopInset = 20 });

    private void Grow(int row, int lines) => _harness.Ui.Run(() =>
    {
        Label above = ((IVisualTreeElement)_list.RealisedViewAt(row)!).GetVisualTreeDescendants().OfType<Label>().First(label => label.Text?.StartsWith("Note", StringComparison.Ordinal) == true);
        above.Text = string.Join('\n', Enumerable.Repeat("Note", lines));
        _thread.Rows.Invalidate(row);
        return true;
    });

    private void Change(string change)
    {
        switch (change)
        {
            case "width":
                _width = 440;
                _harness.Ui.Run(() => { Arrange(); return true; });
                break;
            case "height":
                _height = Low + 30;
                _harness.Ui.Run(() => { Arrange(); return true; });
                break;
            case "more":
                Apply(new ApprovalChanged(Exact(50) with { MoreWaiting = 1 }));
                break;
            default:
                _thread.Dispose();
                (_thread, _list) = NewView();
                Opened("exact");
                break;
        }
    }

    private static ApprovalCard Exact(long request, string first = "") => new(
        request, CallSeq: 49, "Bash", ToolKind.Command, first + string.Join('\n', Enumerable.Range(1, 60).Select(line => "echo step " + line)), null,
        "Every command asks first in this thread.", ApprovalOfferKind.Exact, OfferLabel: null, 0);

    private static ThreadDelta Card(string card) => card switch
    {
        "exact" => new ApprovalChanged(Exact(50)),
        "answered" => new ApprovalChanged(Exact(50) with
        {
            Input = "npm install",
            Checker = new CheckerCardNote(
                CheckerCardReason.RefusedOften, null, [.. Enumerable.Range(1, 5).Select(refused => new CheckerRefusal($"rm {refused}\n" + new string('x', 150), "It deletes what nobody named."))]),
        }),
        "short" => new ApprovalChanged(Exact(50) with { Input = "npm install" }),
        "wrapped" => new ApprovalChanged(Exact(50) with { Input = new string('x', 5_000) }),
        "network" => new ApprovalChanged(Exact(50) with { Offer = ApprovalOfferKind.Network }),
        "every point" => new ApprovalChanged(Exact(50) with
        {
            Input = "npm ci",
            Reason = "msw isn't in the lockfile yet.",
            StartFolder = "src/web",
            RuleSentence = string.Empty,
            Offer = ApprovalOfferKind.Network,
            ReachesAbstractSockets = true,
        }),
        "project" => new ApprovalChanged(Exact(50) with { Offer = ApprovalOfferKind.ForThread }),
        "allowance" => new ApprovalChanged(Exact(50) with { Offer = ApprovalOfferKind.None, Allowance = ThreadAllowance.Reading }),
        "call" => new ApprovalChanged(Exact(50) with { Offer = ApprovalOfferKind.None, Connection = new ConnectionAsk("notes", "add_note", OffersThread: true, OffersAccept: true) { Description = "Adds a note." } }),
        "plain call" => new ApprovalChanged(Exact(50) with { Input = "{}", Offer = ApprovalOfferKind.None, Connection = new ConnectionAsk("notes", "add_note", OffersThread: true, OffersAccept: false) }),
        "wrapped call" => new ApprovalChanged(Exact(50) with { Input = new string('x', 5_000), Offer = ApprovalOfferKind.None, Connection = new ConnectionAsk("notes", "add_note", OffersThread: true, OffersAccept: false) }),
        "two boxes" => new ApprovalChanged(Exact(50) with
        {
            Offer = ApprovalOfferKind.None,
            Connection = new ConnectionAsk("notes", "add_note", OffersThread: false, OffersAccept: true) { Description = string.Join('\n', Enumerable.Repeat("Adds a note.", 60)) },
        }),
        "taking" => new ApprovalChanged(Exact(50) with
        {
            Input = "{}",
            Offer = ApprovalOfferKind.None,
            Connection = new ConnectionAsk("notes", "add_note", OffersThread: false, OffersAccept: true) { Change = ConnectionAskChange.Both, Description = "Adds a note.", Takes = string.Join('\n', Enumerable.Repeat("a field", 60)) },
        }),
        "call of 36 lines" => new ApprovalChanged(Exact(50) with
        {
            Input = string.Join('\n', Enumerable.Repeat("a line", 36)),
            Offer = ApprovalOfferKind.None,
            Connection = new ConnectionAsk("notes", "add_note", OffersThread: true, OffersAccept: false),
        }),
        "described" => new ApprovalChanged(Exact(50) with
        {
            Input = "{}",
            Offer = ApprovalOfferKind.None,
            Connection = new ConnectionAsk("notes", "add_note", OffersThread: false, OffersAccept: true) { Description = string.Join('\n', Enumerable.Repeat("Adds a note.", 60)) },
        }),
        "commands" => new GateCardChanged(new GateCard(50, "commands", [], [GateAnswers.Accept, GateAnswers.NotNow])
        {
            Kind = GateCardKind.ProjectCommands,
            Commands = [.. Enumerable.Range(1, 20).Select(number => new CommandToAccept("test-" + number, "npm run test-" + number, ProjectCommandOrigin.Repository))],
        }),
        "sign-off" => new GateCardChanged(new GateCard(50, "brief_ok", [], [GateAnswers.Accept, GateAnswers.Revise])),
        _ => new RoundsCardChanged(new RoundsCard(50, 3, "reviewer")),
    };

    private void Opened(string card, int notes = 3)
    {
        ThreadHeader header = new(Id, "Long thread", new ThreadLocation(ThreadLocationKind.Scratchpad, "Scratchpad"), ThreadState.NeedsYou, ThreadStateReason.Approval, CanPause: true);
        ThreadItem[] items = [.. Enumerable.Range(1, notes).Select(seq => new UserMessageItem(seq, "Note " + seq))];
        _harness.Ui.Run(() =>
        {
            LaidOut.Attach(_list);
            _thread.Apply(new ThreadDeltaBatch([new ThreadReset(new ThreadSnapshot(header, items, 1, HasOlder: false, new ComposerState(SendBlock.ThreadBusy, []))), Card(card)]));
            VirtualList list = _list;
            list.Source = _thread.Rows;
            ((IScrollViewController)list).ScrollToRequested += (_, args) =>
            {
                if (_follows)
                {
                    ((IScrollViewController)list).SetScrolledPosition(0, Math.Clamp(args.ScrollY - _short, 0, Math.Max(0, list.Content!.Height - list.Height)));
                }
            };
            Arrange();
            return true;
        });
    }

    private void Apply(ThreadDelta delta) => _harness.Ui.Run(() =>
    {
        _thread.Apply(new ThreadDeltaBatch([delta]));
        return true;
    });

    private void Arrange() => ((IView)_list).Arrange(new Rect(0, 0, _width, _height));

    private void Lay() => _harness.Ui.Run(() =>
    {
        for (int turn = 0; turn < 3; turn++)
        {
            Action[] now = [.. _posted];
            _posted.Clear();
            foreach (Action action in now)
            {
                action();
            }

            ((IView)_list.Content!).Arrange(new Rect(0, 0, _width, _list.Extent));
        }

        return true;
    });

    private bool Frame()
    {
        Lay();
        return _harness.Ui.Run(() =>
        {
            bool waited = _harness.Keyboard.WaitsForPaint;
            _harness.Keyboard.Paint();
            return waited;
        });
    }

    // Every frame there is to paint, and then as long as a card's buttons wait.
    private void Settle()
    {
        Frames();
        _harness.Time.Advance(CardPointerGuard.Length);
    }

    private void Frames()
    {
        for (int frames = 0; Frame(); frames++)
        {
            frames.ShouldBeLessThan(80, "frames are asked for without end");
        }
    }

    private void ScrollTo(double y) => _harness.Ui.Run(() =>
    {
        ((IScrollViewController)_list).SetScrolledPosition(0, Math.Clamp(y, 0, Math.Max(0, _list.Extent - _list.Height)));
        return true;
    });

    private double CardTopNow() => _list.Extent - _list.LastRow!.Value.Height;

    private double CardTop() => _harness.Ui.Run(CardTopNow);

    private void SeeAll()
    {
        See(0);
        foreach (ReadBox box in Boxes())
        {
            SeeThrough(box, 0);
        }

        _harness.Time.Advance(CardPointerGuard.Length);
    }

    private ReadBox[] Boxes() => _harness.Ui.Run(() => Descendants().OfType<ReadBox>().Where(box => box.IsVisible).ToArray());

    private double TopOf(ReadBox box) => _harness.Ui.Run(() => TopOf(box.Pane));

    private double TopOf(VisualElement part)
    {
        double y = CardTopNow();
        for (Element? at = part; at is VisualElement element && !ReferenceEquals(element, _list.LastRow!.Value.View); at = at.Parent)
        {
            y += element.Y;
        }

        return y;
    }

    private void ScrollBox(ReadBox box, double y) => _harness.Ui.Run(() =>
    {
        ((IScrollViewController)box.Pane).SetScrolledPosition(0, Math.Clamp(y, 0, box.ContentHeight - box.Pane.Height));
        return true;
    });

    // Slowly down one box, a step at a time, with each of its parts in the thread's view at every step.
    private void SeeThrough(ReadBox box, double from, double to = 1)
    {
        double content = box.ContentHeight;
        for (double at = content * from; at < Math.Max(1, content * to); at += 100)
        {
            ScrollBox(box, at);
            for (double within = 0; within < box.Pane.Height; within += Math.Max(60, _height - 80))
            {
                ScrollTo(TopOf(box) + within - 40);
                Frames();
            }
        }
    }

    /// <summary>Review 0003, answer 3: a box that scrolls by itself is seen when all of what is in it has been in view, and not when its place on the card has.</summary>
    [Fact]
    public void A_long_input_in_a_box_is_to_be_scrolled_through()
    {
        _height = High;
        Opened("call");
        Settle();
        ReadBox box = Boxes()[^1];
        (box.IsScrolling, box.Pane.Height).ShouldBe((true, 320.0));

        Line().ShouldBe("Part of this call is out of view.");
        Presses("Allow once").ShouldAllBe(answered => !answered);
        SeeThrough(box, 0);
        _harness.Time.Advance(CardPointerGuard.Length);

        Line().ShouldBeNull();
        Press("Allow once").ShouldBeTrue();
    }

    /// <summary>Ctrl+End: what it jumped over was never in view, nor what went by on the way.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_jump_to_a_boxs_end_leaves_the_middle_unseen(bool glides)
    {
        _height = High;
        Opened("call");
        Settle();
        ReadBox box = Boxes()[^1];
        double end = box.ContentHeight - box.Pane.Height;
        for (int frame = 1; glides && frame <= 12; frame++)
        {
            ScrollBox(box, end * frame / 12);
            Frame();
        }

        ScrollBox(box, end);
        Settle();
        Line().ShouldBe("Part of this call is out of view.");

        SeeThrough(box, 0, 0.2);
        Settle();
        Line().ShouldBe("Part of this call is out of view.");
        SeeThrough(box, 0.3);
        Settle();
        Line().ShouldBeNull();
    }

    /// <summary>At another width its lines are others: which of them were seen isn't known any more.</summary>
    [Fact]
    public void A_box_wrapped_in_another_way_is_read_from_its_beginning()
    {
        _height = High;
        Opened("wrapped call");
        Settle();
        ReadBox box = Boxes()[^1];
        SeeThrough(box, 0.5);
        Change("width");
        Settle();
        SeeThrough(box, 0, 0.55);
        Settle();

        Line().ShouldBe("Part of this call is out of view.");
        SeeThrough(box, 0.5);
        Settle();
        Line().ShouldBeNull();
    }

    [Fact]
    public void Each_of_two_boxes_is_to_be_seen()
    {
        _height = High;
        Opened("two boxes");
        Settle();
        ReadBox[] boxes = Boxes();
        boxes.Length.ShouldBe(2);
        boxes.ShouldAllBe(box => box.IsScrolling);

        SeeThrough(boxes[1], 0);
        Settle();
        Line().ShouldBe("Part of this call is out of view.");
        SeeThrough(boxes[0], 0);
        Settle();
        Line().ShouldBeNull();
        Press("Allow from now on").ShouldBeTrue();
    }

    /// <summary>In a view lower than a box, at the smallest window: what shows is what the box and the thread both let through.</summary>
    [Fact]
    public void In_a_low_view_a_box_is_seen_only_through_the_view()
    {
        Opened("call");
        Settle();
        ReadBox box = Boxes()[^1];
        ScrollTo(TopOf(box));
        for (double at = 0; at < box.ContentHeight; at += 100)
        {
            // Its upper part alone is in view all the while, and at its end what is lower.
            ScrollBox(box, at);
            Frames();
        }

        See(0);
        Settle();
        Line().ShouldBeNull("the lower part was in view with the rest of the card");

        Apply(new ApprovalChanged(((ApprovalChanged)Card("call")).Card! with { RequestSeq = 51 }));
        Settle();
        box = Boxes()[^1];
        ScrollBox(box, 0);
        See(0);
        ScrollTo(TopOf(box) - _height + 40);
        ScrollBox(box, box.ContentHeight);
        Settle();
        Line().ShouldBe("Part of this call is out of view.");
    }

    /// <summary>The same with a content the box shows almost whole at its end: what is under the thread's edge isn't seen, though the box shows it.</summary>
    [Fact]
    public void What_a_box_shows_under_the_threads_edge_counts_as_not_seen()
    {
        Opened("call of 36 lines");
        Settle();
        ReadBox box = Boxes().ShouldHaveSingleItem();
        box.ContentHeight.ShouldBeInRange(560, 640);
        ScrollBox(box, 0);
        ScrollTo(TopOf(box) - _height + 60);
        for (double at = 0; at < box.ContentHeight; at += 20)
        {
            ScrollBox(box, at);
            Frames();
        }

        ScrollBox(box, 0);
        See(0);
        Settle();
        Line().ShouldBe("Part of this call is out of view.");

        SeeThrough(box, 0);
        Settle();
        Line().ShouldBeNull();
    }

    /// <summary>What a changed tool takes now is accepted with it, so it is read like the rest: a box of its own that scrolls.</summary>
    [Fact]
    public void What_a_tool_takes_is_to_be_scrolled_through_too()
    {
        _height = High;
        Opened("taking");
        Settle();
        ReadBox box = Boxes().Single(each => each.IsScrolling);

        Line().ShouldBe("Part of this call is out of view.");
        Presses("Allow from now on").ShouldAllBe(answered => !answered);
        SeeThrough(box, 0);
        _harness.Time.Advance(CardPointerGuard.Length);

        Line().ShouldBeNull();
        Press("Allow from now on").ShouldBeTrue();
    }

    /// <summary>The thread stands still while the box is scrolled: that alone is followed.</summary>
    [Fact]
    public void A_box_scrolled_by_itself_is_followed()
    {
        _height = High;
        Opened("call");
        Settle();
        ReadBox box = Boxes()[^1];
        for (double at = 0; at < box.ContentHeight; at += 100)
        {
            ScrollBox(box, at);

            // Painted, and not laid out: a layout would have the card looked at too.
            _harness.Ui.Run(() =>
            {
                for (int frame = 0; frame < 40; frame++)
                {
                    _harness.Keyboard.Paint();
                }

                return true;
            });
        }

        Line().ShouldBeNull();
    }

    /// <summary>The same width and another height: a larger letter, or another text. What was seen of the longer one says nothing of the shorter.</summary>
    [Fact]
    public void A_box_laid_out_at_another_height_is_read_from_its_beginning()
    {
        CardSight sight = new();
        Sighting card = new(400, 100, 0, 100);
        sight.Add(card, new Sighting(380, 1_000, 0, 500));
        sight.Add(card, new Sighting(380, 600, 400, 600));

        (sight.IsWhole, sight.FirstUnseenIn(0)).ShouldBe((false, 0.0));
    }

    /// <summary>Another text in the same box begins at its top, wherever the last one was.</summary>
    [Fact]
    public void Another_text_in_a_box_is_shown_from_its_beginning()
    {
        List<double> asked = [];
        double before = _harness.Ui.Run(() =>
        {
            ReadBox box = new("div:box", 0);
            ((IScrollViewController)box.Pane).ScrollToRequested += (_, args) => asked.Add(args.ScrollY);
            Show("a line");
            LaidOut.Attach(box);
            _ = ((IView)box).Measure(600, double.PositiveInfinity);
            ((IView)box).Arrange(new Rect(0, 0, 600, 400));
            ((IScrollViewController)box.Pane).SetScrolledPosition(0, 200);
            double was = box.Offset;
            Show("another");
            return was;

            void Show(string line) => box.Show("Input", new MarkedText(string.Join('\n', Enumerable.Repeat(line, 60)), []), "Input", "Copy", null);
        });

        before.ShouldBe(200);
        asked.ShouldBe([0.0]);
    }

    /// <summary>Copy is a stop of its own in the box, and the box in the card: one ring says where the keyboard is.</summary>
    [Fact]
    public void A_card_and_a_box_have_no_ring_while_a_button_in_them_has_the_keyboard()
    {
        Opened("call");

        Border[] read = _harness.Ui.Run(() => Descendants().OfType<Border>().Where(KeyboardStop.GetIsRead).ToArray());
        read.Length.ShouldBeGreaterThan(1);
        read.ShouldAllBe(part => part is Saffron.Contracts.Windowing.IHoldsStops);
    }

    /// <summary>"Show it" scrolls the box as well as the thread, and in the end all of it was in view.</summary>
    [Theory]
    [InlineData("call", Low)]
    [InlineData("call", High)]
    [InlineData("two boxes", 420)]
    [InlineData("described", Low)]
    public void Show_it_goes_through_the_boxes_too(string card, double height)
    {
        _height = height;
        Opened(card);
        Settle();
        int presses = 0;
        for (; Line() is not null; presses++)
        {
            presses.ShouldBeLessThan(60);
            _harness.Ui.Run(() => { Button("Show it").Activate(); return true; });
            Settle();
        }

        presses.ShouldBeGreaterThan(1);
        Press("Allow once").ShouldBeTrue();
    }

    /// <summary>The title holds a project's name: it is of what has to be seen.</summary>
    [Fact]
    public void The_title_is_to_be_seen_too()
    {
        _height = 260;
        Opened("plain call");
        Settle();
        double top = CardTop();
        ScrollTo(top + 40);
        Settle();
        Line().ShouldBe("Part of this call is out of view.");

        ScrollTo(top);
        Settle();
        Line().ShouldBeNull();
    }

    /// <summary>A command that is whole in view is not held for a title that doesn't fit over it; a connection's title names the agent and the connection.</summary>
    [Theory]
    [InlineData("exact", true)]
    [InlineData("network", true)]
    [InlineData("plain call", false)]
    public void Only_a_connections_title_has_to_be_in_view(string card, bool isWhole)
    {
        ApprovalCardRow row = _harness.Ui.Run(() => new ApprovalCardRow(((ApprovalChanged)Card(card)).Card!, (_, _) => Task.CompletedTask, _harness.Keyboard, _harness.Time));
        _harness.Ui.Run(() =>
        {
            View view = TranscriptRowTemplate.Instance.Create(TranscriptRowTemplate.Instance.KeyOf(row));
            view.BindingContext = row;
            SeenCard.Lay(view);
            Label title = ((IVisualTreeElement)view).GetVisualTreeDescendants().OfType<Label>().First(label => DesignId.GetId(label) == TranscriptRowTemplate.CardTitleId);
            double under = title.Height;
            for (Element? at = title; at is VisualElement element && !ReferenceEquals(element, view); at = at.Parent)
            {
                under += element.Y;
            }

            ((IWatchesTheView)view).InView((under, view.Height), scrolled: false, settling: false);
            _harness.Keyboard.Paint();
            _harness.Time.Advance(CardPointerGuard.Length);
            _harness.Keyboard.Paint();
            return true;
        });

        row.Sight.IsWhole.ShouldBe(isWhole);
    }

    /// <summary>The keys of a box that has the keyboard, with Control for its beginning and end (DQ-313); a box that doesn't scroll leaves them to the thread.</summary>
    [Fact]
    public void A_box_is_scrolled_by_its_keys()
    {
        _height = High;
        Opened("call");
        Settle();
        ReadBox[] boxes = Boxes();
        ReadBox box = boxes[^1];
        KeyboardStop.GetIsRead(box).ShouldBeTrue();
        double end = box.ContentHeight - box.Pane.Height;

        Key(box, KeyModifiers.None, KeyboardStop.PageDown).ShouldBe(320.0 - 32);
        Key(box, KeyModifiers.None, KeyboardStop.Down).ShouldBe(320.0 - 32 + 40);
        Key(box, KeyModifiers.Primary, KeyboardStop.End).ShouldBe(end);
        Key(box, KeyModifiers.None, KeyboardStop.PageUp).ShouldBe(end - 288);
        Key(box, KeyModifiers.Primary, KeyboardStop.Home).ShouldBe(0);
        Key(box, KeyModifiers.None, KeyboardStop.End).ShouldBe(end);
        Key(box, KeyModifiers.None, KeyboardStop.Home).ShouldBe(0);
        KeyboardStop.ChordsOffered.ShouldContain(new KeyChord(KeyModifiers.Primary, KeyboardStop.Home));
        KeyboardStop.ChordsOffered.ShouldContain(new KeyChord(KeyModifiers.Primary, KeyboardStop.End));

        boxes[0].IsScrolling.ShouldBeFalse();
        _harness.Ui.Run(() => KeyboardStop.GetKeys(boxes[0])!(new KeyChord(KeyModifiers.None, KeyboardStop.PageDown))).ShouldBeFalse();
    }

    private double Key(ReadBox box, KeyModifiers modifiers, string key) => _harness.Ui.Run(() =>
    {
        KeyboardStop.GetKeys(box)!(new KeyChord(modifiers, key)).ShouldBeTrue();
        return box.Offset;
    });

    // A slow scroll from one part of the card to another.
    private void See(double from, double to = 1)
    {
        double top = CardTop();
        double high = _harness.Ui.Run(() => _list.LastRow!.Value.Height);
        for (double at = top + (high * from); at < top + (high * to); at += 60)
        {
            ScrollTo(at);
            Frames();
        }
    }

    private ContentButton Button(string name) => Descendants().OfType<ContentButton>().Single(button => button.IsVisible && SemanticProperties.GetDescription(button) == name);

    private IEnumerable<IVisualTreeElement> Descendants() => ((IVisualTreeElement)_list.RealisedViewAt(_list.Source!.Count - 1)!).GetVisualTreeDescendants();

    private bool Shows(string name) => _harness.Ui.Run(() => Descendants().OfType<ContentButton>().Any(button => button.IsVisible && SemanticProperties.GetDescription(button) == name));

    private string? Line() => _harness.Ui.Run(() =>
        Descendants().OfType<Label>().FirstOrDefault(label => label.Text?.EndsWith("out of view.", StringComparison.Ordinal) == true && IsShown(label))?.Text);

    private static bool IsShown(VisualElement element)
    {
        for (Element? at = element; at is VisualElement view; at = at.Parent)
        {
            if (!view.IsVisible)
            {
                return false;
            }
        }

        return true;
    }

    private bool Accepts(string button) => _harness.Ui.Run(() => Button(button).AcceptsPointerPress!());

    private bool[] Presses(string button) => [Press(button), PressByKey(button, began: true), PressByKey(button, began: false)];

    private bool Press(string button) => _harness.Ui.Run(() =>
    {
        ContentButton pressed = Button(button);
        pressed.BeginPointerPress();
        pressed.Activate();
        return Answered();
    });

    // A key goes down on the button, or, when it began with none, an assistive technology asks for it.
    private bool PressByKey(string button, bool began) => _harness.Ui.Run(() =>
    {
        ContentButton pressed = Button(button);
        if (began)
        {
            pressed.BeginKeyboardPress();
        }

        pressed.ActivateFromKeyboard();
        return Answered();
    });

    private bool Answered() => _thread.Rows.Rows[^1] switch
    {
        ApprovalCardRow row => !row.IsPending,
        QuestionCardRow row => !row.IsPending,
        _ => throw new InvalidOperationException(),
    };
}
