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
        KeyboardStop.Reset();
        _thread.Dispose();
        _harness.Dispose();
    }

    public static TheoryData<string> Cards => ["approval", "network", "sign-off", "rounds"];

    private static ThreadDelta Card(string card) => card switch
    {
        "approval" => new ApprovalChanged(Approval()),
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

    [Fact]
    public void A_card_higher_than_the_threads_place_asks_for_its_height_and_is_never_told_of_in_part()
    {
        Opened("approval", messages: 30, height: 60);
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

        _shown.ShouldBeEmpty();
        _needs.ShouldNotBeEmpty();
        _needs[^1].ShouldBeGreaterThan(60);
        _needs[^1].ShouldBe(_harness.Ui.Run(() => _list.LastRow!.Value.Height + _list.BottomInset));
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

    private void Bring() => _reveal.Bring(_harness.Keyboard, _needs.Add, _shown.Add);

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
