using Saffron.UI.Controls;
using Shouldly;
using Xunit;

namespace Saffron.UI.Tests;

public sealed class VirtualListLayoutTests
{
    private const double Estimate = 60;
    private const double Overscan = 300;
    private const double Viewport = 500;

    private static VirtualListLayout Create(int rows)
    {
        VirtualListLayout layout = new(Estimate, Overscan);
        layout.Reset(rows);
        return layout;
    }

    [Fact]
    public void Rows_not_yet_measured_take_the_estimate()
    {
        VirtualListLayout layout = Create(10);

        layout.Total.ShouldBe(600);
        layout.TopOf(3).ShouldBe(180);
        layout.IsDirty(3).ShouldBeTrue();
    }

    [Fact]
    public void A_measured_height_moves_every_row_below_it_and_no_row_above()
    {
        VirtualListLayout layout = Create(10);

        layout.SetHeight(2, 100);

        layout.TopOf(2).ShouldBe(120);
        layout.TopOf(3).ShouldBe(220);
        layout.Total.ShouldBe(640);
        layout.IsDirty(2).ShouldBeFalse();
    }

    [Fact]
    public void Tops_are_the_running_sum_of_heights_for_many_rows()
    {
        VirtualListLayout layout = Create(5000);
        double expected = 0;
        for (int index = 0; index < 5000; index++)
        {
            double height = 20 + (index % 7 * 13);
            layout.SetHeight(index, height);
            expected += height;
        }

        layout.Total.ShouldBe(expected);
        layout.TopOf(4999).ShouldBe(expected - layout.HeightOf(4999));
    }

    [Fact]
    public void The_range_is_the_rows_in_the_viewport_plus_the_overscan_on_both_sides()
    {
        VirtualListLayout layout = Create(100);

        // 1200 to 1700 is in view; with 300 either side, 900 to 2000: rows 15 to 33.
        layout.Range(1200, Viewport).ShouldBe(new RowRange(15, 33));
    }

    [Fact]
    public void The_range_stops_at_the_first_and_last_row()
    {
        VirtualListLayout layout = Create(5);

        layout.Range(0, Viewport).ShouldBe(new RowRange(0, 4));
    }

    /// <summary>Feature 0041: Tab goes only to what has a view, so past a table higher than the view there must be some, on both sides.</summary>
    [Fact]
    public void A_row_higher_than_the_view_has_its_neighbours_near_it()
    {
        VirtualListLayout layout = new(estimate: 60, overscan: 100);
        layout.Reset(9);
        layout.SetHeight(4, 5000);

        layout.Range(2000, Viewport).ShouldBe(new RowRange(2, 6), "those that begin or end within the overscan of its edges");
        layout.Range(240, Viewport).ShouldBe(new RowRange(2, 6));

        layout.SetHeight(5, 5000);
        layout.Range(2000, Viewport).ShouldBe(new RowRange(2, 5), "one that is as high is enough");
        layout.SetHeight(4, Viewport);
        layout.Range(240, Viewport).ShouldBe(new RowRange(2, 5), "a row that fits needs none beyond the overscan");
    }

    [Fact]
    public void An_empty_list_has_an_empty_range()
    {
        VirtualListLayout layout = Create(0);

        layout.Range(0, Viewport).IsEmpty.ShouldBeTrue();
        layout.Total.ShouldBe(0);
    }

    [Fact]
    public void A_row_that_was_measured_keeps_its_height_as_the_estimate_while_it_is_dirty()
    {
        VirtualListLayout layout = Create(3);
        layout.SetHeight(1, 200);

        layout.Invalidate(1);

        layout.IsDirty(1).ShouldBeTrue();
        layout.HeightOf(1).ShouldBe(200);
    }

    [Fact]
    public void Only_rows_that_changed_are_dirty()
    {
        VirtualListLayout layout = Create(4);
        for (int index = 0; index < 4; index++)
        {
            layout.SetHeight(index, 40);
        }

        layout.Invalidate(3);

        Enumerable.Range(0, 4).Where(layout.IsDirty).ShouldBe([3]);
    }

    [Fact]
    public void Appended_rows_are_unmeasured_and_extend_the_total()
    {
        VirtualListLayout layout = Create(2);
        layout.SetHeight(0, 10);
        layout.SetHeight(1, 10);

        layout.Insert(2, 3);

        layout.Count.ShouldBe(5);
        layout.Total.ShouldBe(200);
        layout.IsDirty(4).ShouldBeTrue();
        layout.IsDirty(0).ShouldBeFalse();
    }

    [Fact]
    public void Removing_rows_closes_the_gap()
    {
        VirtualListLayout layout = Create(5);
        layout.SetHeight(1, 100);

        layout.Remove(1, 2);

        layout.Count.ShouldBe(3);
        layout.Total.ShouldBe(180);
    }

    [Fact]
    public void The_anchor_is_the_first_row_in_view_and_how_far_it_is_scrolled_past()
    {
        VirtualListLayout layout = Create(100);

        layout.AnchorAt(130).ShouldBe(new RowAnchor(2, 10));
    }

    [Fact]
    public void Replacing_an_estimate_above_the_viewport_keeps_the_anchored_row_where_it_was()
    {
        VirtualListLayout layout = Create(100);
        RowAnchor anchor = layout.AnchorAt(610);

        layout.SetHeight(3, 200);

        layout.OffsetOf(anchor).ShouldBe(750);
    }

    [Fact]
    public void Prepending_a_page_keeps_the_view_on_the_row_it_was_showing()
    {
        VirtualListLayout layout = Create(10);
        RowAnchor anchor = layout.AnchorAt(25);

        layout.Insert(0, 200);

        layout.OffsetOf(anchor.After(insertedAt: 0, count: 200)).ShouldBe((200 * Estimate) + 25);
    }

    [Fact]
    public void An_insert_below_the_anchor_does_not_move_it()
    {
        RowAnchor anchor = new(4, 12);

        anchor.After(insertedAt: 5, count: 3).ShouldBe(anchor);
    }

    [Fact]
    public void An_anchor_past_the_end_is_clamped_to_the_last_row()
    {
        VirtualListLayout layout = Create(2);

        layout.OffsetOf(new RowAnchor(9, 5)).ShouldBe(65);
    }

    [Fact]
    public void The_list_starts_stuck_to_the_bottom()
    {
        Create(100).StickToBottom.ShouldBeTrue();
    }

    [Fact]
    public void Scrolling_up_clears_the_flag_and_reaching_the_bottom_sets_it_again()
    {
        VirtualListLayout layout = Create(100);

        layout.UserScrolledTo(5000, Viewport);
        layout.StickToBottom.ShouldBeFalse();

        layout.UserScrolledTo(5500, Viewport);
        layout.StickToBottom.ShouldBeTrue();
    }

    [Fact]
    public void A_move_down_that_stops_short_of_the_bottom_does_not_clear_the_flag()
    {
        VirtualListLayout layout = Create(100);

        layout.Moved(from: 5400, to: 5478, Viewport);

        layout.StickToBottom.ShouldBeTrue();
    }

    [Fact]
    public void A_move_up_clears_the_flag_and_arriving_at_the_bottom_sets_it()
    {
        VirtualListLayout layout = Create(100);

        layout.Moved(from: 5500, to: 5300, Viewport);
        layout.StickToBottom.ShouldBeFalse();

        layout.Moved(from: 5300, to: 5400, Viewport);
        layout.StickToBottom.ShouldBeFalse();

        layout.Moved(from: 5400, to: 5500, Viewport);
        layout.StickToBottom.ShouldBeTrue();
    }

    [Fact]
    public void Within_a_pixel_of_the_bottom_counts_as_the_bottom()
    {
        VirtualListLayout layout = Create(100);

        layout.UserScrolledTo(5499.5, Viewport);

        layout.StickToBottom.ShouldBeTrue();
    }

    [Fact]
    public void The_bottom_offset_is_zero_while_everything_fits()
    {
        Create(3).BottomOffset(Viewport).ShouldBe(0);
        Create(100).BottomOffset(Viewport).ShouldBe(5500);
    }

    [Theory]
    [InlineData(ListKey.PageDown, 1000, 1500)]
    [InlineData(ListKey.PageUp, 1000, 500)]
    [InlineData(ListKey.PageUp, 200, 0)]
    [InlineData(ListKey.PageDown, 5400, 5500)]
    [InlineData(ListKey.Home, 1000, 0)]
    [InlineData(ListKey.End, 1000, 5500)]
    public void Paging_keys_move_by_a_viewport_and_stop_at_the_ends(ListKey key, double from, double expected)
    {
        Create(100).OffsetAfter(key, from, Viewport).ShouldBe(expected);
    }

    [Theory]
    [InlineData(ListKey.LineDown, 1000, 1020.4)]
    [InlineData(ListKey.LineUp, 1000, 979.6)]
    [InlineData(ListKey.LineUp, 10, 0)]
    [InlineData(ListKey.LineDown, 5495, 5500)]
    public void The_arrow_keys_move_by_a_line_and_stop_at_the_ends(ListKey key, double from, double expected)
    {
        Create(100).OffsetAfter(key, from, Viewport, line: 20.4).ShouldBe(expected, 1e-9);
    }

    [Fact]
    public void Scrolling_within_a_page_of_the_top_asks_for_older_rows()
    {
        VirtualListLayout.IsNearTop(400, Viewport).ShouldBeTrue();
        VirtualListLayout.IsNearTop(501, Viewport).ShouldBeFalse();
    }

    [Fact]
    public void A_list_that_does_not_follow_its_tail_starts_at_the_top_and_reaching_the_bottom_does_not_make_it_stick()
    {
        VirtualListLayout layout = new(Estimate, Overscan) { FollowsTail = false };
        layout.Reset(100);
        layout.StickToBottom.ShouldBeFalse();

        layout.Moved(0, layout.BottomOffset(Viewport), Viewport);
        layout.StickToBottom.ShouldBeFalse();
        layout.UserScrolledTo(layout.BottomOffset(Viewport), Viewport);
        layout.StickToBottom.ShouldBeFalse();
    }

    [Fact]
    public void A_list_that_follows_its_tail_sticks_when_it_reaches_the_bottom()
    {
        VirtualListLayout layout = Create(100);
        layout.UserScrolledTo(0, Viewport);
        layout.StickToBottom.ShouldBeFalse();

        layout.Moved(0, layout.BottomOffset(Viewport), Viewport);

        layout.StickToBottom.ShouldBeTrue();
    }

    [Theory]
    [InlineData(10, 0, 500, 160)]
    [InlineData(10, 300, 500, 300)]
    [InlineData(2, 300, 500, 120)]
    [InlineData(20, 300, 500, 760)]
    [InlineData(13, 300, 500, 340)]
    public void Bringing_a_row_into_view_moves_no_further_than_it_must(int row, double offset, double viewport, double expected)
    {
        // Rows of 60: row 10 spans 600 to 660. A row already in view moves nothing; one above comes to the top edge; one below to the bottom edge.
        Create(100).OffsetShowing(row, offset, viewport).ShouldBe(expected);
    }

    [Fact]
    public void Fixed_height_rows_are_never_dirty()
    {
        VirtualListLayout layout = new(Estimate, Overscan) { FixedRowHeight = 28 };

        layout.Reset(10);
        layout.Insert(10, 2);

        layout.Total.ShouldBe(336);
        Enumerable.Range(0, 12).Any(layout.IsDirty).ShouldBeFalse();
    }
}
