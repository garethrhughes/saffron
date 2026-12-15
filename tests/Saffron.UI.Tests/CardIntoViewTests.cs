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
    public void A_card_arriving_while_keyboard_focus_is_on_a_row_above_leaves_the_view_where_it_is()
    {
        // Round 2, reviewer item 6: scrolling the focused row away would drop GTK's focus, so the reveal is skipped.
        Opened();
        ScrolledToTop();
        FocusFirstRow();

        Apply(new ApprovalChanged(Approval(requestSeq: 50)));

        _asked.ShouldBeEmpty();
    }

    [Fact]
    public void A_card_arriving_while_keyboard_focus_is_on_a_row_above_leaves_the_focus_on_that_row()
    {
        Opened();
        ScrolledToTop();
        ContentButton focused = FocusFirstRow();

        Apply(new ApprovalChanged(Approval(requestSeq: 50)));

        ContentButton.KeyboardFocused.ShouldBeSameAs(focused);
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
    public void Focus_left_on_a_row_the_list_has_let_go_does_not_hold_the_card_back()
    {
        Opened();
        ScrolledToTop();
        ContentButton focused = FocusFirstRow();
        focused.IsVisible = false;

        Apply(new ApprovalChanged(Approval(requestSeq: 50)));

        _asked.ShouldBe([Bottom]);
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
    public void A_card_arriving_while_a_row_has_focus_from_a_click_is_brought_into_view()
    {
        // Round 3, reviewer Major: GTK gives a clicked button focus, but not focus-visible; that is no reason to hold back.
        Opened();
        ScrolledToTop();
        FocusFirstRow(shown: false);

        Apply(new ApprovalChanged(Approval(requestSeq: 50)));

        _asked.ShouldBe([Bottom]);
    }

    [Fact]
    public void A_card_held_back_by_keyboard_focus_on_a_row_comes_into_view_once_focus_leaves_the_transcript()
    {
        // Round 3, reviewer Major: a reveal that was skipped is owed, never dropped.
        Opened();
        ScrolledToTop();
        ContentButton focused = FocusFirstRow();
        Apply(new ApprovalChanged(Approval(requestSeq: 50)));

        _harness.Ui.Run(() =>
        {
            // In GTK's order: focus leaves, then it stops being shown (ContentButtonHandler.OnStateFlagsChanged).
            focused.SetKeyboardFocus(false);
            focused.KeyboardFocusVisible = false;
            Run();
            return true;
        });

        _asked.ShouldBe([Bottom]);
    }

    [Fact]
    public void A_card_held_back_by_keyboard_focus_comes_into_view_once_the_focus_is_no_longer_shown()
    {
        Opened();
        ScrolledToTop();
        ContentButton focused = FocusFirstRow();
        Apply(new ApprovalChanged(Approval(requestSeq: 50)));

        _harness.Ui.Run(() =>
        {
            focused.KeyboardFocusVisible = false;
            Run();
            return true;
        });

        _asked.ShouldBe([Bottom]);
    }

    [Fact]
    public void A_card_held_back_comes_into_view_only_once()
    {
        Opened();
        ScrolledToTop();
        ContentButton focused = FocusFirstRow();
        Apply(new ApprovalChanged(Approval(requestSeq: 50)));
        _harness.Ui.Run(() =>
        {
            focused.KeyboardFocusVisible = false;
            Run();
            return true;
        });
        ScrolledToTop();

        _harness.Ui.Run(() =>
        {
            focused.KeyboardFocusVisible = true;
            focused.KeyboardFocusVisible = false;
            Run();
            return true;
        });

        _asked.ShouldBeEmpty();
    }

    [Fact]
    public void A_card_held_back_in_rows_the_list_no_longer_shows_does_not_move_it_when_focus_leaves()
    {
        Opened();
        ScrolledToTop();
        ContentButton focused = FocusFirstRow();
        Apply(new ApprovalChanged(Approval(requestSeq: 50)));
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

        _harness.Ui.Run(() =>
        {
            focused.KeyboardFocusVisible = false;
            Run();
            return true;
        });

        _asked.ShouldBeEmpty();
    }

    [Fact]
    public void A_card_arriving_while_a_keyboard_stop_in_a_row_has_shown_focus_leaves_the_view_where_it_is()
    {
        Opened();
        ScrolledToTop();
        _harness.Ui.Run(() =>
        {
            View stop = FirstRow();
            KeyboardStop.SetKeys(stop, _ => false);
            KeyboardStop.SetFocused(stop, true);
            KeyboardStop.SetFocusVisible(stop, true);
            return true;
        });

        Apply(new ApprovalChanged(Approval(requestSeq: 50)));

        _asked.ShouldBeEmpty();
    }

    [Fact]
    public void A_card_arriving_while_a_keyboard_stop_in_a_row_has_focus_from_a_click_is_brought_into_view()
    {
        Opened();
        ScrolledToTop();
        _harness.Ui.Run(() =>
        {
            View stop = FirstRow();
            KeyboardStop.SetKeys(stop, _ => false);
            KeyboardStop.SetFocused(stop, true);
            return true;
        });

        Apply(new ApprovalChanged(Approval(requestSeq: 50)));

        _asked.ShouldBe([Bottom]);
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
        View card = _harness.Ui.Run(() => Bound(_thread.Rows.Rows.OfType<ApprovalCardRow>().Single()));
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

    private static View Bound(TranscriptRow row)
    {
        View view = TranscriptRowTemplate.Instance.Create(TranscriptRowTemplate.Instance.KeyOf(row));
        view.BindingContext = row;
        return view;
    }

    private View FirstRow() => ((Layout)_list.Content).Children.OfType<ContentButton>().First(view => view.IsVisible && view.BindingContext is not null);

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
