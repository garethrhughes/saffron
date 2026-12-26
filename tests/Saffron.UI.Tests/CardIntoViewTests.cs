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
/// Feature 0027: a card that waits for the user (an approval, a sign-off, a rounds question) is brought wholly into view
/// when it appears in the open thread, even when the user had scrolled up; once per card, and ordinary rows still follow
/// only a list that is at the bottom. The thread's rows drive a real <see cref="VirtualList"/>, as the transcript does.
/// In the keyboard-focus collection: the focus tests set the buttons' shared focus, so nothing else may run beside them.
/// </summary>
[Collection(nameof(KeyboardStopTests))]
public sealed class CardIntoViewTests : IDisposable
{
    private const double RowHeight = 20;
    private const double ListHeight = 100;
    private const int Messages = 30;
    private static readonly ThreadId Id = new("card-into-view");

    private readonly Harness _harness = new();
    private readonly List<Action> _posted = [];
    private readonly List<double> _asked = [];
    private readonly ThreadViewModel _thread;
    private readonly VirtualList _list;

    public CardIntoViewTests()
    {
        _thread = new ThreadViewModel(_harness.Services, Id);
        _list = new VirtualList { FixedRowHeight = RowHeight, RowTemplate = new Lines(), Post = _posted.Add };
    }

    public void Dispose()
    {
        ContentButton.KeyboardFocused?.SetKeyboardFocus(false);
        KeyboardStop.Reset();
        _thread.Dispose();
        _harness.Dispose();
    }

    [Fact]
    public void An_approval_arriving_while_the_user_has_scrolled_up_is_brought_into_view()
    {
        Opened();
        ScrolledToTop();

        Apply(new ApprovalChanged(Approval(requestSeq: 50)));

        _asked.ShouldBe([Bottom]);
    }

    [Fact]
    public void A_sign_off_card_arriving_while_the_user_has_scrolled_up_is_brought_into_view()
    {
        Opened();
        ScrolledToTop();

        Apply(new GateCardChanged(new GateCard(50, "brief_ok", [], [GateAnswers.Accept])));

        _asked.ShouldBe([Bottom]);
    }

    [Fact]
    public void A_rounds_card_arriving_while_the_user_has_scrolled_up_is_brought_into_view()
    {
        Opened();
        ScrolledToTop();

        Apply(new RoundsCardChanged(new RoundsCard(50, 3, "reviewer")));

        _asked.ShouldBe([Bottom]);
    }

    [Fact]
    public void A_card_in_view_leaves_the_list_following_its_end()
    {
        Opened();
        ScrolledToTop();

        Apply(new ApprovalChanged(Approval(requestSeq: 50)));

        _list.StickToBottom.ShouldBeTrue();
    }

    [Fact]
    public void An_ordinary_row_arriving_while_the_user_has_scrolled_up_does_not_move_the_view()
    {
        Opened();
        ScrolledToTop();

        Apply(new ItemsAppended([new UserMessageItem(Messages + 1, "One more.")]));

        _asked.ShouldBeEmpty();
    }

    [Fact]
    public void The_same_request_shown_again_does_not_pull_back_a_user_who_scrolled_up_to_read()
    {
        Opened();
        Apply(new ApprovalChanged(Approval(requestSeq: 50)));
        ScrolledToTop();

        Apply(new ApprovalChanged(Approval(requestSeq: 50, moreWaiting: 1)));

        _asked.ShouldBeEmpty();
    }

    [Fact]
    public void The_next_request_after_an_answer_is_brought_into_view_again()
    {
        Opened();
        Apply(new ApprovalChanged(Approval(requestSeq: 50)));
        ScrolledToTop();

        Apply(new ApprovalChanged(Approval(requestSeq: 52)));

        _asked.ShouldBe([Bottom]);
    }

    [Fact]
    public void A_thread_opened_while_it_waits_shows_its_card()
    {
        Opened(approval: Approval(requestSeq: 50));

        _asked.ShouldBe([Bottom]);
    }

    [Fact]
    public void An_approval_and_a_question_with_the_same_number_are_each_brought_into_view()
    {
        // Round 2, reviewer item 7: the memo is kept per kind of card.
        Opened();
        Apply(new ApprovalChanged(Approval(requestSeq: 50)));
        Apply(new ApprovalChanged(null));
        ScrolledToTop();

        Apply(new GateCardChanged(new GateCard(50, "brief_ok", [], [GateAnswers.Accept])));

        _asked.ShouldBe([Bottom]);
    }

    [Fact]
    public void A_card_arriving_while_keyboard_focus_is_outside_the_transcript_is_brought_into_view()
    {
        Opened();
        ScrolledToTop();
        ContentButton outside = new();
        outside.SetKeyboardFocus(true);

        Apply(new ApprovalChanged(Approval(requestSeq: 50)));

        (_asked.SequenceEqual([Bottom]), ReferenceEquals(ContentButton.KeyboardFocused, outside)).ShouldBe((true, true));
    }

    [Fact]
    public void A_list_given_other_rows_is_not_moved_by_a_card_in_the_rows_it_showed_before()
    {
        // Round 2, reviewer U9: a thread in the background cannot scroll the open one.
        Opened();
        ScrolledToTop();
        VirtualRows<string> other = new();
        _harness.Ui.Run(() =>
        {
            other.Reset(Enumerable.Range(0, Messages).Select(number => "line " + number));
            _list.Source = other;
            Run();
            ((IScrollViewController)_list).SetScrolledPosition(0, Bottom);
            ((IScrollViewController)_list).SetScrolledPosition(0, 0);
            Run();
            _asked.Clear();
            return true;
        });

        Apply(new ApprovalChanged(Approval(requestSeq: 50)));

        _asked.ShouldBeEmpty();
    }

    [Fact]
    public void A_card_arriving_while_keyboard_focus_is_on_a_row_above_is_brought_into_view()
    {
        // Round 4: the reveal is never held back; the focused row is kept instead.
        Opened();
        ScrolledToTop();
        FocusFirstRow();

        Apply(new ApprovalChanged(Approval(requestSeq: 50)));

        _asked.ShouldBe([Bottom]);
    }

    [Fact]
    public void A_row_with_keyboard_focus_is_kept_while_a_card_scrolls_it_out_of_view()
    {
        // Round 4: a row the list let go would lose GTK's focus; the focused one is pinned, still shown and bound.
        Opened();
        ScrolledToTop();
        ContentButton focused = FocusFirstRow();
        object row = focused.BindingContext!;

        Apply(new ApprovalChanged(Approval(requestSeq: 50)));

        (focused.IsVisible, focused.BindingContext, ContentButton.KeyboardFocused).ShouldBe((true, row, focused));
    }

    [Fact]
    public void A_row_with_focus_from_a_click_is_kept_too()
    {
        Opened();
        ScrolledToTop();
        ContentButton focused = FocusFirstRow(shown: false);
        object row = focused.BindingContext!;

        Apply(new ApprovalChanged(Approval(requestSeq: 50)));

        (focused.IsVisible, focused.BindingContext).ShouldBe((true, row));
    }

    [Fact]
    public void A_row_holding_a_focused_keyboard_stop_is_kept()
    {
        Opened();
        ScrolledToTop();
        View stop = _harness.Ui.Run(() =>
        {
            View first = FirstRow();
            KeyboardStop.SetKeys(first, _ => false);
            KeyboardStop.SetFocused(first, true);
            return first;
        });
        object row = stop.BindingContext!;

        Apply(new ApprovalChanged(Approval(requestSeq: 50)));

        (stop.IsVisible, stop.BindingContext).ShouldBe((true, row));
    }

    [Fact]
    public void A_kept_row_moves_with_its_row_when_rows_come_in_above()
    {
        // A kept row out of the view's range is still placed where its row is, so it never lies over the rows shown.
        Opened();
        VirtualRows<string> lines = new();
        ContentButton focused = _harness.Ui.Run(() =>
        {
            lines.Reset(Enumerable.Range(0, Messages).Select(number => "line " + number));
            _list.Source = lines;
            Run();
            ((IScrollViewController)_list).SetScrolledPosition(0, Bottom);
            ((IScrollViewController)_list).SetScrolledPosition(0, 0);
            Run();
            ContentButton first = ((Layout)_list.Content).Children.OfType<ContentButton>()
                .Single(view => view.IsVisible && Equals(view.BindingContext, "line 0"));
            first.SetKeyboardFocus(true);
            ((IScrollViewController)_list).SetScrolledPosition(0, Bottom);
            Run();
            return first;
        });

        _harness.Ui.Run(() =>
        {
            lines.InsertRange(0, ["older 1", "older 2"]);
            Run();
            ((IView)_list.Content).Measure(400, double.PositiveInfinity);
            ((IView)_list.Content).Arrange(new Rect(0, 0, 400, _list.Extent));
            return true;
        });

        (focused.BindingContext, focused.Frame.Y).ShouldBe(("line 0", 2 * RowHeight));
    }

    [Fact]
    public void A_row_the_focus_has_left_is_let_go_when_the_list_next_changes()
    {
        Opened();
        ScrolledToTop();
        ContentButton focused = FocusFirstRow();
        Apply(new ApprovalChanged(Approval(requestSeq: 50)));
        _harness.Ui.Run(() =>
        {
            focused.SetKeyboardFocus(false);
            return true;
        });

        Apply(new ItemsAppended([new UserMessageItem(Messages + 1, "One more.")]));

        focused.IsVisible.ShouldBeFalse();
    }

    [Fact]
    public void A_focused_card_that_is_answered_leaves_no_view_behind()
    {
        // Round 5, reviewer probe 1: a click focuses the card's button, and the answer removes the card.
        Opened();
        Apply(new ApprovalChanged(Approval(requestSeq: 50)));
        FocusCard();

        Apply(new ApprovalChanged(null));

        ShownViewsOf<ApprovalCardRow>().ShouldBe(0);
    }

    [Fact]
    public void A_focused_card_rebuilt_for_more_waiting_is_drawn_once()
    {
        // Round 5, reviewer probe 2.
        Opened();
        Apply(new ApprovalChanged(Approval(requestSeq: 50)));
        FocusCard();

        Apply(new ApprovalChanged(Approval(requestSeq: 50, moreWaiting: 1)));

        ShownViewsOf<ApprovalCardRow>().ShouldBe(1);
    }

    [Fact]
    public void A_kept_row_that_is_removed_is_let_go()
    {
        Opened();
        (VirtualRows<string> lines, ContentButton focused) = KeptLine(0);

        _harness.Ui.Run(() =>
        {
            lines.RemoveRange(0, 1);
            Run();
            return true;
        });

        (focused.IsVisible, focused.BindingContext).ShouldBe((false, null));
    }

    [Fact]
    public void A_removal_ending_just_before_the_kept_row_moves_it()
    {
        // Round 5, reviewer Minor: the edge of the removed span; the kept row is not in it.
        Opened();
        (VirtualRows<string> lines, ContentButton focused) = KeptLine(5);

        _harness.Ui.Run(() =>
        {
            lines.RemoveRange(0, 5);
            Run();
            ((IView)_list.Content).Measure(400, double.PositiveInfinity);
            ((IView)_list.Content).Arrange(new Rect(0, 0, 400, _list.Extent));
            return true;
        });

        (focused.IsVisible, focused.BindingContext, focused.Frame.Y).ShouldBe((true, "line 5", 0d));
    }

    [Fact]
    public void A_kept_row_moves_with_its_row_when_rows_above_are_removed()
    {
        Opened();
        (VirtualRows<string> lines, ContentButton focused) = KeptLine(5);

        _harness.Ui.Run(() =>
        {
            lines.RemoveRange(0, 2);
            Run();
            ((IView)_list.Content).Measure(400, double.PositiveInfinity);
            ((IView)_list.Content).Arrange(new Rect(0, 0, 400, _list.Extent));
            return true;
        });

        (focused.BindingContext, focused.Frame.Y).ShouldBe(("line 5", 3 * RowHeight));
    }

    [Fact]
    public void Moving_focus_from_row_to_row_does_not_scroll()
    {
        // The reviewer's round 3 probes: focus events no longer scroll anything. In GTK's order: out, then in, then shown.
        Opened();
        Apply(new ApprovalChanged(Approval(requestSeq: 50)));
        ScrolledToTop();
        ContentButton first = FocusFirstRow();
        _harness.Ui.Run(() =>
        {
            ContentButton second = ((Layout)_list.Content).Children.OfType<ContentButton>()
                .Where(view => view.IsVisible && view.BindingContext is not null).Skip(1).First();
            first.SetKeyboardFocus(false);
            first.KeyboardFocusVisible = false;
            second.SetKeyboardFocus(true);
            second.KeyboardFocusVisible = true;
            Run();
            return true;
        });

        _asked.ShouldBeEmpty();
    }

    [Fact]
    public void A_card_brought_into_view_again_by_a_reset_takes_no_press_at_once()
    {
        // Round 4 (infosec R3-1): a reset brings the same waiting card into view again, moving it under the pointer. A reset
        // builds a new row, so its guard starts afresh; CardPointerGuard.Restart is tested on its own.
        Opened();
        Apply(new ApprovalChanged(Approval(requestSeq: 50)));
        View card = _harness.Ui.Run(() => Bound(_thread.Rows.Rows.OfType<ApprovalCardRow>().Single()));
        _harness.Time.Advance(CardPointerGuard.Length);
        _harness.TakesPress(_harness.Ui.Run(() => _thread.Rows.Rows.OfType<ApprovalCardRow>().Single()).AcceptsPointerPress).ShouldBe((true, false));
        ScrolledToTop();

        Reset(Approval(requestSeq: 50));
        ApprovalCardRow shown = _harness.Ui.Run(() =>
        {
            ApprovalCardRow row = _thread.Rows.Rows.OfType<ApprovalCardRow>().Single();
            card.BindingContext = row;
            ((IVisualTreeElement)card).GetVisualTreeDescendants().OfType<ContentButton>()
                .Single(button => SemanticProperties.GetDescription(button) == "Allow once").Activate();
            return row;
        });

        shown.IsPending.ShouldBeTrue();
    }

    [Fact]
    public void A_sign_off_card_rebuilt_for_the_same_request_keeps_its_pointer_guard()
    {
        // Round 4, reviewer item 3: the question side of KeepGuardOf.
        Opened();
        Apply(new GateCardChanged(new GateCard(50, "brief_ok", [], [GateAnswers.Accept])));
        View card = _harness.Ui.Run(() => Bound(_thread.Rows.Rows.OfType<GateCardRow>().Single()));
        _harness.Time.Advance(CardPointerGuard.Length);
        _harness.TakesPress(_harness.Ui.Run(() => _thread.Rows.Rows.OfType<GateCardRow>().Single()).AcceptsPointerPress).ShouldBe((true, false));

        Apply(new GateCardChanged(new GateCard(50, "brief_ok", [], [GateAnswers.Accept])));
        GateCardRow rebuilt = _harness.Ui.Run(() =>
        {
            GateCardRow row = _thread.Rows.Rows.OfType<GateCardRow>().Single();
            card.BindingContext = row;
            ((IVisualTreeElement)card).GetVisualTreeDescendants().OfType<ContentButton>()
                .Single(button => SemanticProperties.GetDescription(button) == "Approve").Activate();
            return row;
        });

        rebuilt.IsPending.ShouldBeFalse();
    }

    [Fact]
    public void After_a_reset_a_request_revealed_before_it_is_brought_into_view_again()
    {
        // Round 3, reviewer item 4: a reset forgets which requests were revealed. A reset alone goes to the list's end (its
        // layout starts again), so the request comes back after the reset, when only the memo decides.
        Opened();
        Apply(new ApprovalChanged(Approval(requestSeq: 50)));
        Reset(approval: null);
        ScrolledToTop();

        Apply(new ApprovalChanged(Approval(requestSeq: 50)));

        _asked.ShouldBe([Bottom]);
    }

    [Fact]
    public void After_a_reset_a_question_revealed_before_it_is_brought_into_view_again()
    {
        Opened();
        Apply(new GateCardChanged(new GateCard(50, "brief_ok", [], [GateAnswers.Accept])));
        Apply(new GateCardChanged(null));
        Reset(approval: null);
        ScrolledToTop();

        Apply(new GateCardChanged(new GateCard(50, "brief_ok", [], [GateAnswers.Accept])));

        _asked.ShouldBe([Bottom]);
    }

    [Fact]
    public void A_more_waiting_update_for_the_same_request_does_not_restart_the_pointer_guard()
    {
        // Round 3, reviewer Minor and infosec I-1: the card did not move, so a press is not held back again.
        Opened();
        Apply(new ApprovalChanged(Approval(requestSeq: 50)));
        View card = _harness.Ui.Run(() => SeenCard.Show(Bound(_thread.Rows.Rows.OfType<ApprovalCardRow>().Single())));
        _harness.Time.Advance(CardPointerGuard.Length);

        Apply(new ApprovalChanged(Approval(requestSeq: 50, moreWaiting: 1)));
        ApprovalCardRow updated = _harness.Ui.Run(() =>
        {
            ApprovalCardRow row = _thread.Rows.Rows.OfType<ApprovalCardRow>().Single();
            card.BindingContext = row;
            ((IVisualTreeElement)card).GetVisualTreeDescendants().OfType<ContentButton>()
                .Single(button => SemanticProperties.GetDescription(button) == "Allow once").Activate();
            return row;
        });

        updated.IsPending.ShouldBeFalse();
    }

    private void FocusCard() => _harness.Ui.Run(() =>
    {
        ((Layout)_list.Content).Children.OfType<ContentButton>().Single(view => view.IsVisible && view.BindingContext is ApprovalCardRow)
            .SetKeyboardFocus(true);
        return true;
    });

    private int ShownViewsOf<TRow>() => _harness.Ui.Run(() =>
        ((Layout)_list.Content).Children.OfType<View>().Count(view => view.IsVisible && view.BindingContext is TRow));

    // The list shows plain lines; line <paramref name="number"/> has focus and the view is scrolled to the end, away from it.
    private (VirtualRows<string> Lines, ContentButton Focused) KeptLine(int number) => _harness.Ui.Run(() =>
    {
        VirtualRows<string> lines = new();
        lines.Reset(Enumerable.Range(0, Messages).Select(line => "line " + line));
        _list.Source = lines;
        Run();
        ((IScrollViewController)_list).SetScrolledPosition(0, Bottom);
        ((IScrollViewController)_list).SetScrolledPosition(0, 0);
        Run();
        ContentButton focused = ((Layout)_list.Content).Children.OfType<ContentButton>()
            .Single(view => view.IsVisible && Equals(view.BindingContext, "line " + number));
        focused.SetKeyboardFocus(true);
        ((IScrollViewController)_list).SetScrolledPosition(0, Bottom);
        Run();
        return (lines, focused);
    });

    private static View Bound(TranscriptRow row)
    {
        View view = TranscriptRowTemplate.Instance.Create(TranscriptRowTemplate.Instance.KeyOf(row));
        view.BindingContext = row;
        return view;
    }

    private View FirstRow() => _list.RealisedViewAt(0)!;

    // Keyboard focus as GTK reports it: focused, and shown (focus-visible) when it came from the keyboard.
    private ContentButton FocusFirstRow(bool shown = true) => _harness.Ui.Run(() =>
    {
        ContentButton button = (ContentButton)FirstRow();
        button.SetKeyboardFocus(true);
        button.KeyboardFocusVisible = shown;
        return button;
    });

    private double Bottom => _list.Extent - ListHeight;

    private static ApprovalCard Approval(long requestSeq, int moreWaiting = 0) =>
        new(requestSeq, CallSeq: requestSeq - 1, "Bash", ToolKind.Command, "npm install --save-dev msw", null,
            "Every command asks first in this thread.", ApprovalOfferKind.Exact, OfferLabel: null, moreWaiting);

    // The thread opened with more rows than the list shows, the list laid out and its first scroll landed.
    private void Opened(ApprovalCard? approval = null)
    {
        ThreadHeader header = new(Id, "Long thread", new ThreadLocation(ThreadLocationKind.Scratchpad, "Scratchpad"), ThreadState.Working, ThreadStateReason.None, CanPause: true);
        ComposerState composer = new(SendBlock.ThreadBusy, []);
        ThreadItem[] items = [.. Enumerable.Range(1, Messages).Select(seq => new UserMessageItem(seq, "Message " + seq))];
        _harness.World.Threads.AddThread(header, items, composer);
        _harness.Ui.Run(() =>
        {
            // A stand-in handler: with none, MAUI parks each scroll request for a platform that never comes.
            LaidOut.Attach(_list);
            _list.Source = _thread.Rows;
            ((IScrollViewController)_list).ScrollToRequested += (_, args) =>
            {
                // As the platform does: the view lands where it was asked to (the extent here is never short).
                _asked.Add(args.ScrollY);
                ((IScrollViewController)_list).SetScrolledPosition(0, args.ScrollY);
            };
            ((IView)_list).Arrange(new Rect(0, 0, 400, ListHeight));
            return true;
        });
        Apply(new ThreadReset(new ThreadSnapshot(header, items, 1, HasOlder: false, composer, Approval: approval)));
    }

    private void Reset(ApprovalCard? approval)
    {
        ThreadHeader header = new(Id, "Long thread", new ThreadLocation(ThreadLocationKind.Scratchpad, "Scratchpad"), ThreadState.NeedsYou, ThreadStateReason.Approval, CanPause: true);
        ComposerState composer = new(SendBlock.ThreadBusy, []);
        ThreadItem[] items = [.. Enumerable.Range(1, Messages).Select(seq => new UserMessageItem(seq, "Message " + seq))];
        Apply(new ThreadReset(new ThreadSnapshot(header, items, 1, HasOlder: false, composer, Approval: approval)));
    }

    // The user scrolls from the bottom to the top, as a wheel would; what the list asked for before is forgotten.
    private void ScrolledToTop()
    {
        _harness.Ui.Run(() =>
        {
            ((IScrollViewController)_list).SetScrolledPosition(0, Bottom);
            ((IScrollViewController)_list).SetScrolledPosition(0, 0);
            Run();
            _list.StickToBottom.ShouldBeFalse();
            _asked.Clear();
            return true;
        });
    }

    private void Apply(params ThreadDelta[] deltas) => _harness.Ui.Run(() =>
    {
        _thread.Apply(new ThreadDeltaBatch(deltas));
        Run();
        return true;
    });

    // The scrolls the list posted, run as the dispatcher would after the layout pass.
    private void Run()
    {
        while (_posted.Count > 0)
        {
            Action[] now = [.. _posted];
            _posted.Clear();
            foreach (Action action in now)
            {
                action();
            }
        }
    }

    private sealed class Lines : IVirtualRowTemplate
    {
        public object KeyOf(object row) => "row";

        public View Create(object key) => new ContentButton { Content = new Label() };
    }
}
