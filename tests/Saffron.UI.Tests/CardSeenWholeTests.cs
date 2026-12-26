using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;
using Saffron.Contracts.Threads;
using Saffron.UI.Controls;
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
    [Fact]
    public void Nothing_allows_in_the_frames_before_the_line_is_there()
    {
        Opened("exact");
        for (int frame = 0; frame < 8; frame++)
        {
            _harness.Time.Advance(CardPointerGuard.Length);
            Press("Allow once").ShouldBeFalse();
            Frame();
        }
    }

    [Fact]
    public void A_card_that_fits_says_nothing_and_answers_as_ever()
    {
        _height = High;
        Opened("exact");
        Frame();
        _harness.Time.Advance(CardPointerGuard.Length);
        Line().ShouldBeNull();
        Press("Allow once").ShouldBeTrue();
    }

    /// <summary>The wait begins when the last part was seen, not when the card came.</summary>
    [Fact]
    public void The_buttons_wait_begins_once_all_was_seen()
    {
        Opened("exact");
        Settle();
        SeeAll(settle: false);

        Press("Allow once").ShouldBeFalse();
        _harness.Time.Advance(CardPointerGuard.Length - TimeSpan.FromMilliseconds(1));
        Press("Allow once").ShouldBeFalse();
        Settle();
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
        Line().ShouldBeNull();

        _harness.Ui.Run(() => { page.IsVisible = true; Arrange(); return true; });
        Press("Allow once").ShouldBeFalse();
        Settle();
        Press("Allow once").ShouldBeTrue();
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

        _harness.Ui.Run(() =>
        {
            _thread.Rows.Invalidate(1);
            Label above = ((IVisualTreeElement)_list.RealisedViewAt(1)!).GetVisualTreeDescendants().OfType<Label>().First(label => label.Text?.StartsWith("Note", StringComparison.Ordinal) == true);
            above.Text = "Note\nNote\nNote\nNote\nNote\nNote";
            _thread.Rows.Invalidate(1);
            return true;
        });
        Lay();

        Accepts(button).ShouldBeFalse();
        Frame();
        Accepts(button).ShouldBeFalse();
        Settle();
        Accepts(button).ShouldBeTrue();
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

    private (ThreadViewModel, VirtualList) NewView() =>
        (new ThreadViewModel(_harness.Services, Id, memory: _memory), new VirtualList { RowTemplate = new LaidOutRows(), Post = _posted.Add, TopInset = 20 });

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
        "short" => new ApprovalChanged(Exact(50) with { Input = "npm install" }),
        "wrapped" => new ApprovalChanged(Exact(50) with { Input = new string('x', 5_000) }),
        "network" => new ApprovalChanged(Exact(50) with { Offer = ApprovalOfferKind.Network }),
        "project" => new ApprovalChanged(Exact(50) with { Offer = ApprovalOfferKind.ForThread }),
        "allowance" => new ApprovalChanged(Exact(50) with { Offer = ApprovalOfferKind.None, Allowance = ThreadAllowance.Reading }),
        "call" => new ApprovalChanged(Exact(50) with { Offer = ApprovalOfferKind.None, Connection = new ConnectionAsk("notes", "add_note", OffersThread: true, OffersAccept: true) { Description = "Adds a note." } }),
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

    private void Opened(string card)
    {
        ThreadHeader header = new(Id, "Long thread", new ThreadLocation(ThreadLocationKind.Scratchpad, "Scratchpad"), ThreadState.NeedsYou, ThreadStateReason.Approval, CanPause: true);
        ThreadItem[] items = [.. Enumerable.Range(1, 3).Select(seq => new UserMessageItem(seq, "Note " + seq))];
        _harness.Ui.Run(() =>
        {
            LaidOut.Attach(_list);
            _thread.Apply(new ThreadDeltaBatch([new ThreadReset(new ThreadSnapshot(header, items, 1, HasOlder: false, new ComposerState(SendBlock.ThreadBusy, []))), Card(card)]));
            VirtualList list = _list;
            list.Source = _thread.Rows;
            ((IScrollViewController)list).ScrollToRequested += (_, args) =>
                ((IScrollViewController)list).SetScrolledPosition(0, Math.Clamp(args.ScrollY, 0, Math.Max(0, list.Content!.Height - list.Height)));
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
            frames.ShouldBeLessThan(30, "frames are asked for without end");
        }
    }

    private void ScrollTo(double y) => _harness.Ui.Run(() =>
    {
        ((IScrollViewController)_list).SetScrolledPosition(0, Math.Clamp(y, 0, _list.Extent - _list.Height));
        return true;
    });

    private double CardTopNow() => _list.Extent - _list.LastRow!.Value.Height;

    private double CardTop() => _harness.Ui.Run(CardTopNow);

    private void SeeAll(bool settle = true)
    {
        See(0);
        if (settle)
        {
            _harness.Time.Advance(CardPointerGuard.Length);
        }
    }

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
