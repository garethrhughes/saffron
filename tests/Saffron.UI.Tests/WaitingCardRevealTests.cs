using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;
using Saffron.Contracts.Threads;
using Saffron.UI.Controls;
using Saffron.UI.Tests.Support;
using Saffron.UI.Threads;
using Shouldly;
using Xunit;

namespace Saffron.UI.Tests;

/// <summary>
/// Feature 0044, AC-3: "Waiting for you" by key leads to the card, seen, and never to a button that allows. The thread's own rows in a real list; the platform is the
/// test's: a scroll lands no further than what is laid out, and what is laid out is a frame behind. In the keyboard-focus collection: it sets how the platform moves focus.
/// </summary>
[Collection(nameof(KeyboardStopTests))]
public sealed class WaitingCardRevealTests : IDisposable
{
    private static readonly ThreadId Id = new("reveal");
    private readonly Harness _harness = new();
    private readonly List<Action> _posted = [];
    private readonly List<double> _needs = [];
    private readonly List<Border> _shown = [];
    private readonly ThreadViewModel _thread;
    private readonly VirtualList _list;
    private readonly WaitingCardReveal _reveal;
    private bool _scrolls = true;
    private double _heightWhenShown;

    static WaitingCardRevealTests() => PopoverHeightTests.Prepare();

    public WaitingCardRevealTests()
    {
        _harness.Keyboard.HoldsFrames = true;
        _thread = new ThreadViewModel(_harness.Services, Id);
        _list = new VirtualList { RowTemplate = new LaidOutRows(), Post = _posted.Add, TopInset = 20 };
        _reveal = new WaitingCardReveal(_list);
    }

    public void Dispose()
    {
        VirtualList.IsScrolledByUser = null;
        KeyboardStop.Reset();
        _thread.Dispose();
        _harness.Dispose();
    }

    public static TheoryData<string> Cards => ["approval", "network", "sign-off", "rounds"];

    private static ThreadDelta Card(string card) => card switch
    {
        "approval" => new ApprovalChanged(Approval()),
        "steps" => new ApprovalChanged(Approval() with { Input = string.Join('\n', Enumerable.Range(1, 10).Select(step => "echo step " + step)) }),
        "network" => new ApprovalChanged(Approval() with { Offer = ApprovalOfferKind.Network }),
        "sign-off" => new GateCardChanged(new GateCard(50, "brief_ok", [], [GateAnswers.Accept, GateAnswers.Revise])),
        _ => new RoundsCardChanged(new RoundsCard(50, 3, "reviewer")),
    };

    [Theory]
    [MemberData(nameof(Cards))]
    public void The_card_is_told_of_once_it_is_painted_whole_in_view_in_a_thread_of_any_length(string card)
    {
        Opened(card, messages: 330, height: 60);
        _harness.Ui.Run(() =>
        {
            Bring();
            Arrange(500);
            return true;
        });

        Frame();
        _shown.ShouldBeEmpty();
        for (int frame = 0; frame < 6; frame++)
        {
            Frame();
        }

        Border shown = _shown.ShouldHaveSingleItem();
        KeyboardStop.GetIsRead(shown).ShouldBeTrue();
        shown.ShouldNotBeOfType<ContentButton>();
        _harness.Ui.Run(() => (_list.ShowsLastRowWhole, _list.ScrollY)).ShouldBe((true, _list.Extent - 500));
    }

    /// <summary>Return on what has the keyboard then answers nothing, and what comes after it by Tab is the card's buttons in order.</summary>
    [Theory]
    [InlineData("approval", "Allow once")]
    [InlineData("network", "Allow with network")]
    [InlineData("sign-off", "Approve")]
    [InlineData("rounds", "One more round")]
    public void The_card_takes_the_keyboard_itself_before_its_buttons_and_no_key_answers_it(string card, string first)
    {
        Opened(card, messages: 3, height: 500);
        _harness.Ui.Run(() =>
        {
            Bring();
            return true;
        });
        for (int frame = 0; frame < 6; frame++)
        {
            Frame();
        }

        Border shown = _shown.ShouldHaveSingleItem();
        _harness.Ui.Run(() =>
        {
            KeyboardStop.SetFocused(shown, true);
            KeyboardStop.Offer(new(Contracts.Input.KeyModifiers.None, Contracts.Input.KeyNames.Enter)).ShouldBeFalse();
            KeyboardStop.Offer(new(Contracts.Input.KeyModifiers.None, KeyboardStop.Space)).ShouldBeFalse();
            SemanticProperties.GetDescription(shown).ShouldNotBeNullOrEmpty();
            AutomationProperties.GetIsInAccessibleTree(shown).ShouldBe(true);
            return true;
        });
        string[] buttons = _harness.Ui.Run(() => ((IVisualTreeElement)shown).GetVisualTreeDescendants().OfType<ContentButton>()
            .Where(button => button.IsVisible).Select(button => SemanticProperties.GetDescription(button)).ToArray());
        buttons.ShouldContain(first);
    }

    /// <summary>The card itself answers nothing, so it takes the keyboard also when it can't be shown whole: from its top, where the command is read.</summary>
    [Theory]
    [InlineData(1)]
    [InlineData(30)]
    public void A_card_higher_than_the_threads_place_asks_for_its_height_and_is_then_told_of_from_its_top(int messages)
    {
        Opened("approval", messages, height: 60);
        _harness.Ui.Run(() =>
        {
            Bring();
            return true;
        });

        int frames = 0;
        while (Frame())
        {
            (++frames).ShouldBeLessThanOrEqualTo(WaitingCardReveal.MostFrames);
        }

        _shown.ShouldHaveSingleItem();
        _harness.Ui.Run(() => _list.ScrollY).ShouldBe(_harness.Ui.Run(() => _list.Extent - _list.LastRow!.Value.Height), VirtualListLayout.BottomTolerance);
        _needs.ShouldNotBeEmpty();
        _needs[^1].ShouldBeGreaterThan(60);
        _needs[^1].ShouldBe(_heightWhenShown + _list.BottomInset);
    }

    /// <summary>The drawer gives way a frame or two late: the card that then fits is shown whole, and not from its top first.</summary>
    [Fact]
    public void A_card_that_gets_its_place_late_is_told_of_whole()
    {
        Opened("approval", messages: 30, height: 60);
        _harness.Ui.Run(() =>
        {
            Bring();
            return true;
        });
        Frame();
        Frame();
        _shown.ShouldBeEmpty();
        _harness.Ui.Run(() =>
        {
            Arrange(500);
            return true;
        });
        for (int frame = 0; frame < 6; frame++)
        {
            Frame();
        }

        _shown.ShouldHaveSingleItem();
        _harness.Ui.Run(() => _list.ShowsLastRowWhole).ShouldBeTrue();
    }

    /// <summary>A drawer that gives way a little every frame: a card is only too high for its place once the place has stood still.</summary>
    [Fact]
    public void A_place_that_changes_every_frame_is_not_taken_for_too_low()
    {
        Opened("approval", messages: 1, height: 60);
        _harness.Ui.Run(() =>
        {
            Bring();
            return true;
        });
        for (int frame = 1; frame < 12; frame++)
        {
            _harness.Ui.Run(() =>
            {
                Arrange(60 + frame);
                return true;
            });
            Frame();
        }

        _shown.ShouldBeEmpty();
        while (Frame())
        {
        }

        _shown.ShouldHaveSingleItem();
    }

    /// <summary>What the thread's place was the last time says nothing of what the drawer gives now.</summary>
    [Fact]
    public void Asked_for_again_it_waits_for_the_drawer_again()
    {
        Opened("approval", messages: 30, height: 60);
        for (int time = 1; time <= 2; time++)
        {
            _harness.Ui.Run(() =>
            {
                Bring();
                return true;
            });
            Frame();
            _shown.Count.ShouldBe(time - 1);
            while (Frame())
            {
            }

            _shown.Count.ShouldBe(time);
        }
    }

    /// <summary>The end or the top of the card is asked for again and again only while the user leaves the view alone.</summary>
    [Theory]
    [InlineData(500, false)]
    [InlineData(500, true)]
    [InlineData(60, false)]
    [InlineData(60, true)]
    public void The_users_own_scroll_ends_it(double height, bool byKey)
    {
        Opened("approval", messages: 30, height: 60);
        _harness.Ui.Run(() =>
        {
            Bring();
            Arrange(height);
            return true;
        });
        Frame();
        _harness.Ui.Run(() =>
        {
            if (byKey)
            {
                _list.HandleKey(ListKey.PageUp);
                return true;
            }

            VirtualList.IsScrolledByUser = static () => true;
            ((IScrollViewController)_list).SetScrolledPosition(0, _list.ScrollY - 40);
            VirtualList.IsScrolledByUser = static () => false;
            return true;
        });

        int frames = 0;
        while (Frame())
        {
            // The card itself looks for a few frames more what of it stays in view (CardWatch).
            (++frames).ShouldBeLessThan(40);
        }

        _shown.ShouldBeEmpty();
        _harness.Ui.Run(() => _list.StickToBottom).ShouldBeFalse();
        _harness.Ui.Run(() => _list.ScrollY).ShouldBeLessThan(_harness.Ui.Run(() => _list.Extent - _list.Height));
    }

    /// <summary>The list's own scroll can come in the turn that handles the user's last event: it is still not the user's.</summary>
    [Theory]
    [InlineData(60)]
    [InlineData(500)]
    public void The_lists_own_scroll_does_not_end_it(double height)
    {
        VirtualList.IsScrolledByUser = static () => true;
        Opened("approval", messages: 30, height: 60);
        _harness.Ui.Run(() =>
        {
            ((IScrollViewController)_list).SetScrolledPosition(0, 0);
            Bring();
            Arrange(height);
            return true;
        });
        for (int frame = 0; frame < 8; frame++)
        {
            Frame();
        }

        _shown.ShouldHaveSingleItem();
    }

    /// <summary>Tab brings a button of a card that is too high into view as it gets the keyboard: it has to have been seen before a key on it counts.</summary>
    [Theory]
    [InlineData("approval")]
    [InlineData("rounds")]
    public void A_button_that_comes_into_view_answers_nothing_until_it_was_seen_for_a_while(string card)
    {
        // The rounds card has two lines of buttons here, and both are to be in view whole at its end.
        Opened(card, messages: 30, height: card == "rounds" ? 120 : 90);
        _harness.Ui.Run(() =>
        {
            Bring();
            return true;
        });
        while (Frame())
        {
            _harness.Time.Advance(CardPointerGuard.Length);
        }

        Accepts().ShouldBeTrue();
        _harness.Ui.Run(() =>
        {
            ((IScrollViewController)_list).SetScrolledPosition(0, _list.Extent - _list.Height);
            return true;
        });

        Accepts().ShouldBeFalse();
        _harness.Time.Advance(CardPointerGuard.Length);
        Accepts().ShouldBeFalse("nothing is painted yet");
        Frame();
        _harness.Time.Advance(CardPointerGuard.Length);
        Accepts().ShouldBeTrue();

        // A pixel up and down again: what was in view all the while is not held up.
        _harness.Ui.Run(() =>
        {
            ((IScrollViewController)_list).SetScrolledPosition(0, _list.Extent - _list.Height - 1);
            ((IScrollViewController)_list).SetScrolledPosition(0, _list.Extent - _list.Height);
            return true;
        });
        Accepts().ShouldBeTrue();

        bool Accepts() => _harness.Ui.Run(() => _thread.Rows.Rows[^1] switch
        {
            ApprovalCardRow row => row.AcceptsKeyPress(),
            QuestionCardRow row => row.AcceptsKeyPress(),
            _ => throw new InvalidOperationException(),
        });
    }

    /// <summary>Infosec M-4: on the way to a card's top its end goes by, for a few frames that nobody can read: that is not what the user was shown.</summary>
    [Fact]
    public void What_goes_by_while_the_card_is_brought_into_view_counts_as_not_seen()
    {
        // It came under something: nothing of it was seen before.
        _list.IsCovered = true;
        Opened("steps", messages: 30, height: 200);
        _harness.Ui.Run(() =>
        {
            Bring();
            _list.IsCovered = false;
            return true;
        });
        while (Frame())
        {
        }

        _shown.ShouldHaveSingleItem();
        CardSight sight = _harness.Ui.Run(() => ((ApprovalCardRow)_thread.Rows.Rows[^1]).Sight);
        (sight.IsWhole, sight.IsHeld).ShouldBe((false, true));
    }

    /// <summary>All is laid out, but the platform has not scrolled there: asked for is not shown.</summary>
    [Fact]
    public void A_card_the_platform_has_not_scrolled_to_is_not_told_of()
    {
        Opened("approval", messages: 30, height: 500);
        for (int frame = 0; frame < 6; frame++)
        {
            Frame();
        }

        _harness.Ui.Run(() =>
        {
            _scrolls = false;
            ((IScrollViewController)_list).SetScrolledPosition(0, _list.ScrollY - 300);
            _list.ShowEnd();
            Bring();
            return true;
        });
        for (int frame = 0; frame < 6; frame++)
        {
            Frame();
        }

        _shown.ShouldBeEmpty();
        _harness.Ui.Run(() => _list.IsBringing).ShouldBeTrue();
        _scrolls = true;
        for (int frame = 0; frame < 6; frame++)
        {
            Frame();
        }

        _shown.ShouldHaveSingleItem();
    }

    [Fact]
    public void A_card_that_goes_before_it_is_seen_is_not_told_of()
    {
        Opened("approval", messages: 30, height: 60);
        _harness.Ui.Run(() =>
        {
            Bring();
            Arrange(500);
            _reveal.Cancel();
            return true;
        });
        for (int frame = 0; frame < 6; frame++)
        {
            Frame();
        }

        _shown.ShouldBeEmpty();
    }

    /// <summary>However it ends, what is in view counts again: a card could be allowed never more otherwise.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Once_it_has_given_up_or_was_cancelled_the_card_can_be_seen_again(bool cancelled)
    {
        Opened("approval", messages: 30, height: 500);
        _harness.Ui.Run(() =>
        {
            _scrolls = false;
            ((IScrollViewController)_list).SetScrolledPosition(0, _list.ScrollY - 300);
            Bring();
            return true;
        });
        for (int frame = 0; frame < (cancelled ? 3 : WaitingCardReveal.MostFrames); frame++)
        {
            _harness.Ui.Run(() => _list.IsBringing).ShouldBeTrue();
            Frame();
        }

        if (cancelled)
        {
            _harness.Ui.Run(() => { _reveal.Cancel(); return true; });
        }

        _harness.Ui.Run(() => _list.IsBringing).ShouldBeFalse();
        _shown.ShouldBeEmpty();
        _harness.Ui.Run(() =>
        {
            ((IScrollViewController)_list).SetScrolledPosition(0, _list.Extent - _list.Height);
            return true;
        });
        while (Frame())
        {
        }

        _harness.Ui.Run(() => ((ApprovalCardRow)_thread.Rows.Rows[^1]).Sight.IsWhole).ShouldBeTrue();
    }

    private void Bring() => _reveal.Bring(_harness.Keyboard, _needs.Add, card =>
    {
        _shown.Add(card);
        _heightWhenShown = _list.LastRow!.Value.Height;
    });

    private void Arrange(double height) => ((IView)_list).Arrange(new Rect(0, 0, 600, height));

    // One frame: the scrolls asked for land no further than what is laid out, then the rows are laid out, then the frame is painted. False when nothing waited for it.
    private bool Frame() => _harness.Ui.Run(() =>
    {
        Action[] now = [.. _posted];
        _posted.Clear();
        foreach (Action action in now)
        {
            action();
        }

        ((IView)_list.Content!).Arrange(new Rect(0, 0, 600, _list.Extent));
        bool waited = _harness.Keyboard.WaitsForPaint;
        _harness.Keyboard.Paint();
        return waited;
    });

    private void Opened(string card, int messages, double height)
    {
        ThreadHeader header = new(Id, "Long thread", new ThreadLocation(ThreadLocationKind.Scratchpad, "Scratchpad"), ThreadState.NeedsYou, ThreadStateReason.Approval, CanPause: true);
        ThreadItem[] items = [.. Enumerable.Range(1, messages).Select(seq => new UserMessageItem(seq, string.Join('\n', Enumerable.Repeat("Note " + seq, 1 + (seq % 7)))))];
        _harness.Ui.Run(() =>
        {
            LaidOut.Attach(_list);
            _thread.Apply(new ThreadDeltaBatch([new ThreadReset(new ThreadSnapshot(header, items, 1, HasOlder: false, new ComposerState(SendBlock.ThreadBusy, []))), Card(card)]));
            _list.Source = _thread.Rows;
            ((IScrollViewController)_list).ScrollToRequested += (_, args) =>
            {
                if (_scrolls)
                {
                    ((IScrollViewController)_list).SetScrolledPosition(0, Math.Min(args.ScrollY, Math.Max(0, _list.Content!.Height - _list.Height)));
                }
            };
            Arrange(height);
            return true;
        });
        Frame();
    }

    private static ApprovalCard Approval() =>
        new(50, CallSeq: 49, "Bash", ToolKind.Command, "npm install", null, "Every command asks first in this thread.", ApprovalOfferKind.Exact, OfferLabel: null, 0);
}
