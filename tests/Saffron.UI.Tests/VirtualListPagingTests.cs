using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;
using Saffron.UI.Controls;
using Saffron.UI.Tests.Support;
using Shouldly;
using Xunit;

namespace Saffron.UI.Tests;

/// <summary>
/// Feature 0033: the paging keys scroll a list read from its top that is longer than its view, and do nothing to one
/// whose rows fit. The rows are measured, as the file view's are, at a height other than the estimate; the host stands in
/// for the platform, which moves the view only as far as the extent allows, or not at all when it clamps.
/// </summary>
public sealed class VirtualListPagingTests
{
    private const double Estimate = 21.25;
    private const double LineHeight = 22;
    private const double Top = 12;
    private const double Bottom = 16;
    private const double Width = 400;

    private readonly List<Action> _posted = [];
    private readonly List<double> _asked = [];
    private readonly VirtualRows<string> _rows = new();

    public static TheoryData<ListKey> Keys => [ListKey.PageDown, ListKey.PageUp, ListKey.End, ListKey.Home, ListKey.LineDown, ListKey.LineUp];

    [Theory]
    [MemberData(nameof(Keys))]
    public void A_key_leaves_a_list_whose_rows_fit_at_its_top(ListKey key)
    {
        VirtualList list = Fitting(lines: 10);

        Press(list, key, Platform.Moves);

        list.ScrollY.ShouldBe(0);
    }

    [Theory]
    [MemberData(nameof(Keys))]
    public void A_key_leaves_every_row_of_a_list_whose_rows_fit_realised(ListKey key)
    {
        VirtualList list = Fitting(lines: 10);

        Press(list, key, Platform.Moves);

        list.RealisedCount.ShouldBe(10);
    }

    [Theory]
    [MemberData(nameof(Keys))]
    public void A_key_never_sets_a_list_whose_rows_fit_to_stick_to_its_bottom(ListKey key)
    {
        VirtualList list = Fitting(lines: 10);

        Press(list, key, Platform.Moves);

        list.StickToBottom.ShouldBeFalse();
    }

    [Theory]
    [MemberData(nameof(Keys))]
    public void A_key_the_platform_clamps_leaves_every_row_in_view_realised(ListKey key)
    {
        VirtualList list = Long(lines: 100, height: 300);
        Press(list, ListKey.PageDown, Platform.Moves);
        Press(list, ListKey.PageDown, Platform.Moves);

        Press(list, key, Platform.ReportsWhereItWas);

        InView(list).Where(index => !list.IsRealised(index)).ShouldBeEmpty();
    }

    [Theory]
    [MemberData(nameof(Keys))]
    public void A_key_the_platform_clamps_without_a_word_leaves_every_row_in_view_realised_when_the_list_next_refreshes(ListKey key)
    {
        // GTK raises nothing for a value it clamped to the one it had: the list hears of no move, and a later refresh (a line's
        // content changed) must still realise the rows where the view is.
        VirtualList list = Long(lines: 100, height: 300);
        Press(list, ListKey.PageDown, Platform.Moves);
        Press(list, ListKey.PageDown, Platform.Moves);

        Press(list, key, Platform.StaysSilent);
        _rows.Invalidate(20);
        Settle(list, Platform.StaysSilent);

        InView(list).Where(index => !list.IsRealised(index)).ShouldBeEmpty();
    }

    [Theory]
    [MemberData(nameof(Keys))]
    public void A_key_the_platform_clamps_without_a_word_leaves_every_row_in_view_shown_where_it_was(ListKey key)
    {
        VirtualList list = Long(lines: 100, height: 300);
        Press(list, ListKey.PageDown, Platform.Moves);
        Press(list, ListKey.PageDown, Platform.Moves);

        Press(list, key, Platform.StaysSilent);
        _rows.Invalidate(20);
        Settle(list, Platform.StaysSilent);
        LaidOutAgain(list);

        InView(list).Where(index => list.RealisedViewAt(index) is not { IsVisible: true } view || view.Frame.Y != Top + (index * LineHeight)).ShouldBeEmpty();
    }

    [Theory]
    [MemberData(nameof(Keys))]
    public void A_key_asks_no_scroll_of_a_list_sized_a_fraction_of_a_pixel_short_of_its_rows(ListKey key)
    {
        // The file view's old sizing left the list 0.75 px shorter than its extent: a key then scrolled it by that much.
        VirtualList list = Fitting(lines: 10, slack: -0.75);
        List<double> asked = [];
        ((IScrollViewController)list).ScrollToRequested += (_, args) => asked.Add(args.ScrollY);

        Press(list, key, Platform.Moves);

        asked.ShouldBeEmpty();
    }

    [Fact]
    public void A_list_that_follows_its_tail_keeps_only_its_range_realised_at_its_bottom()
    {
        // Review of 2bad7b9, item 1. 202 rows of 22 px, 300 high, 12 and 16 px insets: the end is at 4172 in the scroll
        // view's space, 4160 in the rows', so with the 300 px overscan rows 175 to 201 are realised, 27 of them; none kept for
        // where the view was, since it is there.
        VirtualList list = Long(lines: 200, height: 300, estimate: LineHeight, followsTail: true);
        Press(list, ListKey.PageUp, Platform.Moves);
        Press(list, ListKey.End, Platform.Moves);

        _rows.AddRange(["one more", "and another"]);
        Settle(list, Platform.Moves);

        list.RealisedCount.ShouldBe(27);
    }

    [Fact]
    public void A_list_that_follows_its_tail_measures_each_row_once_as_rows_are_added()
    {
        // Issue #90: the range at the bottom was reckoned a top inset too far down, so a row the view still needed was let go,
        // and brought back and measured again while the scroll to the next row was outstanding.
        VirtualList list = Long(lines: 200, height: 300, estimate: LineHeight, followsTail: true);
        List<int> measured = [];
        list.RowMeasured += measured.Add;

        for (int line = 0; line < 5; line++)
        {
            _rows.AddRange(["added " + line]);
            Settle(list, Platform.Moves);
        }

        measured.ShouldBe([200, 201, 202, 203, 204]);
    }

    [Fact]
    public void A_list_that_follows_its_tail_still_follows_rows_added_after_End()
    {
        // AC-5: the transcript's list.
        VirtualList list = Long(lines: 100, height: 300, estimate: LineHeight, followsTail: true);
        Press(list, ListKey.PageUp, Platform.Moves);
        Press(list, ListKey.End, Platform.Moves);

        _rows.AddRange(["one more", "and another"]);
        Settle(list, Platform.Moves);

        (list.StickToBottom, list.ScrollY).ShouldBe((true, list.Extent - list.Height));
    }

    [Fact]
    public void End_is_the_end_also_when_the_rows_turn_out_higher_than_was_guessed()
    {
        // Feature 0050: a file's last lines were left under the edge, by what every line there was higher than its guess.
        VirtualList list = Long(lines: 100, height: 300, estimate: 10);

        Press(list, ListKey.End, Platform.Moves);

        list.ScrollY.ShouldBe(list.Extent - list.Height, 1);
        list.RealisedRows.Last().Index.ShouldBe(99);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void A_list_that_does_not_follow_its_tail_stays_where_End_left_it_as_rows_are_added(int presses)
    {
        // Review of feature 0050, Major 1: pressed where the list already was, End asked for no scroll and waited for one; the next rows then took the view to the new end.
        VirtualList list = Long(lines: 100, height: 300, estimate: LineHeight);
        for (int press = 0; press < presses; press++)
        {
            Press(list, ListKey.End, Platform.Moves);
        }

        double at = list.ScrollY;
        _rows.AddRange([.. Enumerable.Range(0, 50).Select(static number => "more " + number)]);
        Settle(list, Platform.Moves);
        LaidOutAgain(list);
        Settle(list, Platform.Moves);

        (at, list.ScrollY).ShouldBe((1928, 1928));
    }

    [Fact]
    public void Page_Down_moves_a_long_list_by_the_height_its_rows_are_seen_through()
    {
        // The row under the bottom edge of the rows' view comes to the top of it: no row is passed over in the insets.
        VirtualList list = Long(lines: 100, height: 300);

        Press(list, ListKey.PageDown, Platform.Moves);

        list.ScrollY.ShouldBe(300 - Top - Bottom);
    }

    [Fact]
    public void Page_Down_shows_the_rows_under_the_view()
    {
        VirtualList list = Long(lines: 100, height: 300);

        Press(list, ListKey.PageDown, Platform.Moves);

        InView(list).Where(index => !list.IsRealised(index)).ShouldBeEmpty();
    }

    [Fact]
    public void Page_Down_then_Page_Up_returns_a_long_list_to_its_top()
    {
        VirtualList list = Long(lines: 100, height: 300);
        Press(list, ListKey.PageDown, Platform.Moves);

        Press(list, ListKey.PageUp, Platform.Moves);

        list.ScrollY.ShouldBe(0);
    }

    [Fact]
    public void Home_returns_a_long_list_to_its_top()
    {
        VirtualList list = Long(lines: 100, height: 300);
        Press(list, ListKey.PageDown, Platform.Moves);
        Press(list, ListKey.PageDown, Platform.Moves);

        Press(list, ListKey.Home, Platform.Moves);

        list.ScrollY.ShouldBe(0);
    }

    [Fact]
    public void End_shows_the_last_row_and_the_space_under_it()
    {
        // Rows already at their measured height: the extent End reads is the one it lands in.
        VirtualList list = Long(lines: 100, height: 300, estimate: LineHeight);

        Press(list, ListKey.End, Platform.Moves);

        list.ScrollY.ShouldBe(list.Extent - list.Height);
    }

    /// <summary>Feature 0044, AC-11: a list told to stop following stays where it is as rows come, and says so once.</summary>
    [Fact]
    public void A_list_told_to_stop_following_stays_where_it_is_as_rows_are_added()
    {
        VirtualList list = Long(lines: 100, height: 300, estimate: LineHeight, followsTail: true);
        int told = 0;
        list.FollowingChanged += () => told++;
        double at = list.ScrollY;

        list.StopFollowing();
        list.StopFollowing();
        _rows.AddRange(["one more", "and another"]);
        Settle(list, Platform.Moves);

        (list.StickToBottom, list.ScrollY, told).ShouldBe((false, at, 1));
    }

    [Fact]
    public void End_follows_again_and_says_so()
    {
        VirtualList list = Long(lines: 100, height: 300, estimate: LineHeight, followsTail: true);
        list.StopFollowing();
        bool? follows = null;
        list.FollowingChanged += () => follows = list.StickToBottom;

        Press(list, ListKey.End, Platform.Moves);

        follows.ShouldBe(true);
    }

    [Theory]
    [InlineData(-40, 0)]
    [InlineData(Top + 1, 0)]
    [InlineData(Top + LineHeight + 1, 1)]
    [InlineData(5000, 9)]
    public void The_row_at_a_place_is_the_nearest_one(double y, int expected) => Fitting(lines: 10).IndexAt(y).ShouldBe(expected);

    [Fact]
    public void A_list_with_no_rows_has_none_at_any_place() => Built(0).IndexAt(20).ShouldBe(-1);

    /// <summary>The rows any part of which is between the scroll offset and the viewport's bottom edge.</summary>
    private IEnumerable<int> InView(VirtualList list)
    {
        double top = list.ScrollY - Top;
        double bottom = top + list.Height;
        return Enumerable.Range(0, _rows.Count).Where(index => ((index + 1) * LineHeight) > top && (index * LineHeight) < bottom);
    }

    private VirtualList Long(int lines, double height, double estimate = Estimate, bool followsTail = false)
    {
        VirtualList list = Built(lines, estimate, followsTail);
        ((IView)list).Arrange(new Rect(0, 0, Width, height));
        Settle(list, Platform.Moves);
        return list;
    }

    private VirtualList Fitting(int lines, double slack = 0)
    {
        VirtualList list = Built(lines);
        ((IView)list).Arrange(new Rect(0, 0, Width, 400));
        ((IView)list).Arrange(new Rect(0, 0, Width, list.Extent + slack));
        Settle(list, Platform.Moves);
        return list;
    }

    private VirtualList Built(int lines, double estimate = Estimate, bool followsTail = false)
    {
        _rows.Reset(Enumerable.Range(0, lines).Select(number => "line " + number));
        VirtualList list = new()
        {
            RowTemplate = new Lines(),
            RowEstimate = estimate,
            TopInset = Top,
            BottomInset = Bottom,
            FollowsTail = followsTail,
            Source = _rows,
            Post = _posted.Add,
        };
        ((IScrollViewController)list).ScrollToRequested += (_, args) => _asked.Add(args.ScrollY);
        return list;
    }

    /// <summary>Gives the list and its canvas stand-in handlers and lays them out, so the rows are placed.</summary>
    private static void LaidOutAgain(VirtualList list)
    {
        LaidOut.Attach(list);
        ((IView)list).Measure(Width, list.Height);
        ((IView)list).Arrange(new Rect(0, 0, Width, list.Height));
    }

    private void Press(VirtualList list, ListKey key, Platform platform)
    {
        list.HandleKey(key).ShouldBeTrue();
        Settle(list, platform);
    }

    /// <summary>Runs what the list posted, and lands each scroll it asked for as the platform would.</summary>
    private void Settle(VirtualList list, Platform platform)
    {
        while (_posted.Count > 0 || _asked.Count > 0)
        {
            Action[] now = [.. _posted];
            _posted.Clear();
            foreach (Action action in now)
            {
                action();
            }

            double[] asked = [.. _asked];
            _asked.Clear();
            foreach (double y in asked.Where(_ => platform != Platform.StaysSilent))
            {
                double landed = platform == Platform.ReportsWhereItWas ? list.ScrollY : Math.Clamp(y, 0, Math.Max(0, list.Extent - list.Height));
                ((IScrollViewController)list).SetScrolledPosition(0, landed);
                ((IScrollViewController)list).SendScrollFinished();
            }

            ManualDispatch.Pump();
        }
    }

    /// <summary>How the stand-in platform answers a scroll: it moves; it clamps and reports where it was; it clamps and says nothing.</summary>
    private enum Platform
    {
        Moves,
        ReportsWhereItWas,
        StaysSilent,
    }

    private sealed class Lines : IVirtualRowTemplate
    {
        public object KeyOf(object row) => "line";

        public View Create(object key) => new Line();
    }

    /// <summary>A row that measures to one line's height, as a label on the platform would.</summary>
    private sealed class Line : ContentView
    {
        protected override Size MeasureOverride(double widthConstraint, double heightConstraint) => new(widthConstraint, LineHeight);
    }
}
