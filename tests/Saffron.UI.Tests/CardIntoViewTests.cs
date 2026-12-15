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
/// </summary>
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

        public View Create(object key) => new Label();
    }
}
