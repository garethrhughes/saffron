using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;
using Saffron.UI.Controls;
using Saffron.UI.Tests.Support;
using Shouldly;
using Xunit;

namespace Saffron.UI.Tests;

/// <summary>
/// Feature 0037, AC-12: a list that is told each row's height keeps it to the fraction, so rows of 48.4 px do not drift a pixel
/// every other row, and holds no more views than fit.
/// </summary>
public sealed class VirtualListKnownHeightsTests
{
    private const double Tall = 48.4;
    private const double Short = 20.5;

    private readonly VirtualRows<string> _rows = new();

    public VirtualListKnownHeightsTests() => ManualDispatch.Install();

    private VirtualList Create(int count)
    {
        _rows.Reset(Enumerable.Range(0, count).Select(number => number == 0 ? "short" : "tall " + number));
        VirtualList list = new() { FollowsTail = false, RowHeight = HeightOf, RowTemplate = new Lines(), Overscan = 0, Source = _rows };
        ((IView)list).Arrange(new Rect(0, 0, 400, 200));
        return list;
    }

    private static double HeightOf(object row) => (string)row == "short" ? Short : Tall;

    [Fact]
    public void The_extent_is_the_rows_own_heights_together_without_a_measure()
    {
        VirtualList list = Create(100);

        list.Extent.ShouldBe(Short + (99 * Tall), 1e-6);
        list.MeasureCount.ShouldBe(0);
    }

    [Fact]
    public void Rows_inserted_later_have_their_own_heights_too()
    {
        VirtualList list = Create(3);

        _rows.InsertRange(1, ["short", "tall x"]);

        list.Extent.ShouldBe((2 * Short) + (3 * Tall), 1e-6);
    }

    [Fact]
    public void A_row_whose_content_changed_takes_the_height_it_has_now()
    {
        double height = Tall;
        VirtualList list = Create(3);
        list.RowHeight = row => (string)row == "short" ? height : Tall;

        height = 60;
        _rows.Invalidate(0);

        list.Extent.ShouldBe(60 + (2 * Tall), 1e-6);
    }

    [Fact]
    public void Five_hundred_rows_make_no_more_views_than_fit()
    {
        VirtualList list = Create(500);

        // 200 px show the short row and four tall ones, the last of them in part.
        list.PooledViews.ShouldBe(5);
    }

    [Fact]
    public void Rows_are_placed_edge_to_edge_on_whole_pixels()
    {
        VirtualList list = Create(10);
        LaidOut.Attach(list);
        ((IView)list.Content!).Arrange(new Rect(0, 0, 400, list.Extent));

        list.RealisedViewAt(1)!.Frame.ShouldBe(new Rect(0, 21, 400, 48));
        list.RealisedViewAt(2)!.Frame.ShouldBe(new Rect(0, 69, 400, 48));
    }

    [Fact]
    public void A_list_read_from_its_top_stays_there_as_rows_come_in_one_at_a_time_or_above_the_first()
    {
        VirtualList list = Create(0);
        List<Action> posted = [];
        List<double> asked = [];
        list.Post = posted.Add;
        ((IScrollViewController)list).ScrollToRequested += (_, args) => asked.Add(args.ScrollY);

        for (int index = 0; index < 20; index++)
        {
            _rows.InsertRange(index, ["tall " + index]);
        }

        _rows.InsertRange(0, ["tall new"]);

        posted.ShouldBeEmpty();
        asked.ShouldBeEmpty();
        list.IsRealised(0).ShouldBeTrue();
    }

    [Fact]
    public void A_removal_and_an_insert_together_leave_a_list_at_its_top_there()
    {
        VirtualList list = Create(20);
        List<Action> posted = [];
        list.Post = posted.Add;

        // A thread that changes group: its line goes, and comes back above the first.
        _rows.RemoveRange(1, 1);
        _rows.InsertRange(0, ["tall new"]);

        posted.ShouldBeEmpty();
        list.IsRealised(0).ShouldBeTrue();
    }

    [Fact]
    public void Rows_that_all_go_from_above_and_others_that_come_take_a_scrolled_list_to_its_very_top()
    {
        VirtualList list = Create(20);
        list.TopInset = 20;
        List<double> asked = [];
        list.Post = static apply => apply();
        ((IScrollViewController)list).ScrollToRequested += (_, args) => asked.Add(args.ScrollY);
        list.SetScrolledPosition(0, 500);
        asked.Clear();

        _rows.RemoveRange(0, 19);
        _rows.InsertRange(0, [.. Enumerable.Range(0, 30).Select(number => "tall new " + number)]);

        asked.ShouldNotBeEmpty();
        asked[^1].ShouldBe(0);
        list.IsRealised(0).ShouldBeTrue();
    }

    [Fact]
    public void A_list_that_follows_its_end_keeps_the_row_in_view_when_one_comes_in_above_it()
    {
        _rows.Reset(Enumerable.Range(0, 20).Select(number => "tall " + number));
        VirtualList list = new() { RowHeight = HeightOf, RowTemplate = new Lines(), Overscan = 0, Source = _rows, Post = static apply => apply() };
        ((IView)list).Arrange(new Rect(0, 0, 400, 200));
        list.SetScrolledPosition(0, 700);
        list.SetScrolledPosition(0, 0);
        list.StickToBottom.ShouldBeFalse();
        List<double> asked = [];
        ((IScrollViewController)list).ScrollToRequested += (_, args) => asked.Add(args.ScrollY);

        // The transcript: a page of older rows arrives above the first while the view is at the top.
        _rows.InsertRange(0, ["tall older"]);

        asked.ShouldBe([Tall], 1e-6);
    }

    private sealed class Lines : IVirtualRowTemplate
    {
        public object KeyOf(object row) => "line";

        public View Create(object key) => new Label();
    }
}
