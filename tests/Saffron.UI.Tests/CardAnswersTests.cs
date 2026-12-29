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
/// When a card's buttons answer: however much of the card has been on screen (feature 0049, AC-11), and never as it has only just come under the pointer or got the
/// keyboard (AC-12; feature 0044, L-4); and what the card says of how long its text is (AC-13). The thread's own rows in a real list; frames and scrolls are the test's. In the keyboard-focus collection: it sets how the platform moves focus.
/// </summary>
[Collection(nameof(KeyboardStopTests))]
public sealed class CardAnswersTests : IDisposable
{
    private const double Low = 200;
    private const double High = 3_000;
    private static readonly ThreadId Id = new("seen-whole");
    private readonly Harness _harness = new();
    private readonly List<Action> _posted = [];
    private readonly List<View> _focused = [];
    private readonly ThreadMemory _memory = new();
    private readonly ThreadViewModel _thread;
    private readonly VirtualList _list;
    private double _height = Low;
    private double _width = 600;
    private bool _follows = true;
    private double _short;

    static CardAnswersTests() => PopoverHeightTests.Prepare();

    public CardAnswersTests()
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
    public static TheoryData<string, string, bool> Allowing
    {
        get
        {
            TheoryData<string, string, bool> all = [];
            foreach ((string card, string button) in new[]
            {
                ("exact", "Allow once"), ("exact", "Always allow this exact command"), ("network", "Allow with network"), ("network", "Run without network"), ("project", "Allow for this thread"),
                ("allowance", "Allow for this thread"), ("answered", "Allow once"), ("call", "Allow once"), ("call", "Allow from now on"), ("call", "Allow this tool in this thread"),
                ("described", "Allow from now on"), ("taking", "Allow from now on"), ("commands", "Accept"),
            })
            {
                all.Add(card, button, false);
                all.Add(card, button, true);
            }

            return all;
        }
    }

    /// <summary>Feature 0049, AC-11 (R-102): the card is higher than the thread's view, and only its end was ever on screen.</summary>
    [Theory]
    [MemberData(nameof(Allowing))]
    public void What_allows_answers_however_much_of_the_card_has_been_on_screen(string card, string button, bool byKey)
    {
        Opened(card);
        Settle();
        CardTop().ShouldBeLessThan(_harness.Ui.Run(() => _list.ScrollY), "its beginning was never in view");

        _harness.Ui.Run(() => Button(button).IsEnabled).ShouldBeTrue();
        Texts().ShouldAllBe(text => !text.Contains("out of view", StringComparison.Ordinal));
        Shows("Show it").ShouldBeFalse();
        (_harness.Ui.Run(() => SemanticProperties.GetHint(Button(button))) ?? string.Empty).ShouldNotContain("out of view");
        Takes(button, byKey).ShouldBeTrue();
    }

    [Theory]
    [InlineData("exact", "Deny")]
    [InlineData("network", "Deny")]
    [InlineData("call", "Deny")]
    [InlineData("commands", "Not now")]
    public void What_refuses_answers_too(string card, string button)
    {
        Opened(card);
        Settle();

        Press(button).ShouldBeTrue();
    }

    /// <summary>Feature 0049, AC-12: what can put a card's button under a pointer, or give a key another meaning, on each kind of card.</summary>
    public static TheoryData<string, string, string, bool> Moves
    {
        get
        {
            TheoryData<string, string, string, bool> all = [];
            foreach (string move in new[] { "it appears", "the next request takes its place", "a row above it grows", "what covers it closes", "a menu over it closes", "it is scrolled into view", "the keyboard is given to it" })
            {
                foreach ((string card, string button) in new[] { ("short", "Allow once"), ("short", "Deny"), ("network", "Allow with network"), ("call", "Allow from now on"), ("commands", "Accept") })
                {
                    all.Add(move, card, button, false);
                    all.Add(move, card, button, true);
                }
            }

            return all;
        }
    }

    /// <summary>AC-12: none answers within 400 ms of the first paint after a move, by the pointer or by a key; then it does.</summary>
    [Theory]
    [MemberData(nameof(Moves))]
    public void No_button_answers_within_400_ms_of_the_paint_after(string move, string card, string button, bool byKey)
    {
        bool scrolls = move == "it is scrolled into view";
        _height = scrolls ? Low : High;
        Opened(card);
        if (move != "it appears")
        {
            Settle();
            Accepts(button).ShouldBeTrue();
        }

        switch (move)
        {
            case "the next request takes its place":
                Apply(Card(card) switch
                {
                    ApprovalChanged { Card: { } asked } => new ApprovalChanged(asked with { RequestSeq = 51 }),
                    GateCardChanged { Card: { } asked } => new GateCardChanged(asked with { RequestSeq = 51 }),
                    _ => throw new InvalidOperationException(),
                });
                break;
            case "a row above it grows":
                Grow(1, 6);
                break;
            case "what covers it closes":
                Under(() => _list.IsCovered = true, () => { });
                _harness.Ui.Run(() => _list.IsCovered = false);
                break;
            case "a menu over it closes":
                Under(() => _list.HasMenu = true, () => { });
                _harness.Ui.Run(() => _list.HasMenu = false);
                break;
            case "the keyboard is given to it":
                _harness.Ui.Post(() => Button(button).SetKeyboardFocus(true, byUser: false));
                break;
            case "it is scrolled into view":
                ScrollTo(0);
                Settle();
                ScrollTo(double.MaxValue);
                break;
        }

        Lay();
        Takes(button, byKey).ShouldBeFalse("before it is painted");
        Frame();
        long painted = _harness.Time.GetTimestamp();
        while (_harness.Time.GetElapsedTime(painted) + (2 * TestKeyboard.FrameLength) < CardPointerGuard.Length)
        {
            Takes(button, byKey).ShouldBeFalse();
            Frame();
            _harness.Time.Advance(TestKeyboard.FrameLength);
        }

        Settle();
        Takes(button, byKey).ShouldBeTrue();
    }

    /// <summary>AC-12: while text is being selected, or the menu of it is open, however long that lasts.</summary>
    [Theory]
    [InlineData("selecting", "short", "Allow once")]
    [InlineData("selecting", "short", "Deny")]
    [InlineData("selecting", "commands", "Accept")]
    [InlineData("menu", "short", "Allow once")]
    [InlineData("menu", "short", "Deny")]
    [InlineData("menu", "commands", "Accept")]
    public void No_button_answers_while_text_is_selected_or_its_menu_is_open(string held, string card, string button)
    {
        _height = High;
        Opened(card);
        Settle();
        _harness.Ui.Run(() => held == "menu" ? _list.HasMenu = true : _list.IsSelecting = true);
        Settle();

        Presses(button).ShouldAllBe(answered => !answered);

        _harness.Ui.Run(() => held == "menu" ? _list.HasMenu = false : _list.IsSelecting = false);
        Settle();
        Press(button).ShouldBeTrue();
    }

    /// <summary>A page left for Settings hides the thread: when it is shown again the card's wait begins again.</summary>
    [Fact]
    public void A_card_in_a_list_that_was_hidden_waits_again()
    {
        _height = High;
        Opened("exact");
        Grid page = _harness.Ui.Run(() => new Grid { Children = { _list } });
        Settle();
        Accepts("Allow once").ShouldBeTrue();
        _harness.Ui.Run(() => { page.IsVisible = false; return true; });
        Settle();

        _harness.Ui.Run(() => { page.IsVisible = true; Arrange(); return true; });
        Press("Allow once").ShouldBeFalse();
        Settle();
        Press("Allow once").ShouldBeTrue();
    }

    // ---- How long it is (feature 0049, AC-13) ----

    private const string Sixty = "The command is 770 characters on 60 lines. Read all of it before you allow it.";

    /// <summary>AC-13: said wherever the text may not all be on screen at once, from the first layout, and only there.</summary>
    [Theory]
    [InlineData("exact", Low, Sixty)]
    [InlineData("exact", High, null)]
    [InlineData("network", Low, Sixty)]
    [InlineData("network", High, null)]
    [InlineData("short", 900, null)]
    [InlineData("short", 60, "The command is 11 characters on 1 line. Read all of it before you allow it.")]
    [InlineData("wrapped", Low, "The command is 5,000 characters on 1 line. Read all of it before you allow it.")]
    [InlineData("codes", 60, "The command is 13 characters on 1 line. Read all of it before you allow it.")]
    [InlineData("plain call", 900, null)]
    [InlineData("plain call", 60, "The input is 2 characters on 1 line. Read all of it before you allow it.")]
    [InlineData("wrapped call", High, "The input is 5,000 characters on 1 line. Read all of it before you allow it.")]
    [InlineData("call of 36 lines", High, "The input is 251 characters on 36 lines. Read all of it before you allow it.")]
    [InlineData("commands", Low, "The list is 20 commands, 422 characters on 20 lines. Read all of it before you accept it.")]
    [InlineData("commands", High, null)]
    [InlineData("sign-off", 60, null)]
    [InlineData("rounds", 60, null)]
    public void How_long_the_text_is_is_said_where_it_may_not_all_be_on_screen(string card, double height, string? says)
    {
        _height = height;
        Opened(card);
        Line().ShouldBe(says, "as it is first laid out");

        Settle();
        Line().ShouldBe(says);
        if (says is not null)
        {
            _harness.Ui.Run(() =>
            {
                WrapRow buttons = Descendants().OfType<WrapRow>().Single(row => row.Children.OfType<ContentButton>().Any());
                List<IView> parts = [.. ((Layout)buttons.Parent).Children];
                LengthLines line = (LengthLines)parts[parts.IndexOf(buttons) - 1];
                line.IsVisible.ShouldBeTrue("directly over the buttons, and read before them");
                return true;
            });
        }
    }

    /// <summary>The line's own height never makes a card too high: where all of the card fits without it, there is none.</summary>
    [Fact]
    public void A_card_that_just_fits_has_no_line()
    {
        _height = High;
        Opened("exact");
        Settle();
        double card = _harness.Ui.Run(() => _list.LastRow!.Value.Height);

        foreach ((double height, bool says) in new[] { (card, false), (card - 1, true), (card, false) })
        {
            _height = height;
            _harness.Ui.Run(() => { Arrange(); return true; });
            Settle();
            (Line() is not null).ShouldBe(says, $"{height} of {card}");
        }
    }

    /// <summary>What a server wrote is said by itself, always where it is accepted, and beside the input where that is long too.</summary>
    [Fact]
    public void A_servers_text_and_an_input_have_a_line_each()
    {
        _height = High;
        Opened("two boxes");

        Texts().Where(text => text.Contains(" characters on ", StringComparison.Ordinal)).ShouldBe(
        [
            "The input is 770 characters on 60 lines. Read all of it before you allow it.",
            "The server's text is 779 characters on 60 lines. Read all of it before you accept it.",
        ]);
    }

    /// <summary>The window, the drawer or the panel takes room from the thread, or gives it back.</summary>
    [Theory]
    [InlineData("exact")]
    [InlineData("commands")]
    public void The_length_comes_and_goes_with_the_room_there_is_and_the_row_is_as_high_as_its_card(string card)
    {
        _height = High;
        Opened(card);
        Settle();
        Line().ShouldBeNull();
        IsAsHighAsItsRow();

        Resize(Low);
        Line().ShouldNotBeNull();
        IsAsHighAsItsRow();

        Resize(High);
        Line().ShouldBeNull();
        IsAsHighAsItsRow();

        void Resize(double height)
        {
            _height = height;
            _harness.Ui.Run(() => { Arrange(); return true; });
            Settle();
        }

        void IsAsHighAsItsRow()
        {
            (double row, double view) = _harness.Ui.Run(() => (_list.LastRow!.Value.Height, ((IView)_list.LastRow!.Value.View).Measure(_width, double.PositiveInfinity).Height));
            row.ShouldBe(view, 1);
        }
    }

    /// <summary>
    /// Feature 0047, D-S19 and D-S21, as feature 0049 leaves them: the network card with all it can have, at the narrowest thread of a 960 by 640 window. Each run button stores its own
    /// answer, by a click and by a key: Run without network never the one that gives the network.
    /// </summary>
    [Theory]
    [InlineData("Run without network", false, ApprovalAnswer.AllowOnce)]
    [InlineData("Run without network", true, ApprovalAnswer.AllowOnce)]
    [InlineData("Allow with network", false, ApprovalAnswer.AllowWithNetwork)]
    [InlineData("Allow with network", true, ApprovalAnswer.AllowWithNetwork)]
    public async Task Each_run_button_of_the_network_card_stores_its_own_answer(string button, bool byKey, ApprovalAnswer answer)
    {
        (_width, _height) = (560, 300);
        Opened("every point");
        ScrollTo(double.MaxValue);
        Settle();

        Takes(button, byKey).ShouldBeTrue();
        await _harness.Ui.Until(() => _harness.World.Threads.Answers.Count == 1);
        _harness.World.Threads.Answers.Single().Answer.ShouldBe(answer);
    }

    /// <summary>A name is part of what is accepted: a long one goes on over the next line.</summary>
    [Fact]
    public void A_project_commands_name_is_never_cut()
    {
        Opened("commands");

        _harness.Ui.Run(() => ((IVisualTreeElement)_list.LastRow!.Value.View).GetVisualTreeDescendants().OfType<Label>().First(label => label.Text == "test-1").LineBreakMode)
            .ShouldBe(LineBreakMode.CharacterWrap);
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

    // A button of the card has the keyboard, and the user has scrolled up to where nothing of the card shows.
    private void ScrolledAway(string card, string button)
    {
        Opened(card, notes: 30);
        Settle();
        Focus(button);
        ScrollTo(0);
        Settle();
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
    public void A_layout_that_moves_nothing_holds_nothing_up()
    {
        _height = 900;
        Opened("short");
        Settle();

        Lay();
        Lay();

        Accepts("Deny").ShouldBeTrue();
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
        "codes" => new ApprovalChanged(Exact(50) with { Input = "rm a\\u{202E}b" }),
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

    private ReadBox[] Boxes() => _harness.Ui.Run(() => Descendants().OfType<ReadBox>().Where(box => box.IsVisible).ToArray());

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

    private ContentButton Button(string name) => Descendants().OfType<ContentButton>().Single(button => button.IsVisible && SemanticProperties.GetDescription(button) == name);

    private IEnumerable<IVisualTreeElement> Descendants() => ((IVisualTreeElement)_list.RealisedViewAt(_list.Source!.Count - 1)!).GetVisualTreeDescendants();

    private bool Shows(string name) => _harness.Ui.Run(() => Descendants().OfType<ContentButton>().Any(button => button.IsVisible && SemanticProperties.GetDescription(button) == name));

    /// <summary>How long the card says that the command, the input or the list is; null when it doesn't.</summary>
    private string? Line() => Texts().SingleOrDefault(text => text.StartsWith("The command is ", StringComparison.Ordinal) || text.StartsWith("The input is ", StringComparison.Ordinal)
        || text.StartsWith("The list is ", StringComparison.Ordinal));

    private string[] Texts() => _harness.Ui.Run(() => Descendants().OfType<Label>().Where(IsShown).Select(label => label.Text).OfType<string>().ToArray());

    private bool Takes(string button, bool byKey) => byKey ? PressByKey(button, began: true) : Press(button);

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
