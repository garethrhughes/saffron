using Microsoft.Maui.Controls;
using Saffron.UI.Controls;
using Shouldly;
using Xunit;

namespace Saffron.UI.Tests;

/// <summary>
/// DQ-70: a list whose rows are wider than it scrolls sideways, all its rows together; one that does not never moves
/// sideways. Where the rows land on screen is checked on Linux by the slice 2d drive script.
/// </summary>
public sealed class VirtualListSidewaysTests
{
    [Fact]
    public void A_list_that_scrolls_sideways_scrolls_both_ways_and_one_that_does_not_only_down()
    {
        VirtualList sideways = new() { ScrollsSideways = true, ContentWidth = 900 };
        VirtualList down = new();

        (sideways.Orientation, down.Orientation).ShouldBe((ScrollOrientation.Both, ScrollOrientation.Vertical));
    }

    [Fact]
    public void A_list_that_does_not_scroll_sideways_refuses_a_sideways_step()
    {
        VirtualList down = new() { ContentWidth = 900 };

        down.ScrollSideways(57.6).ShouldBeFalse();
        down.IsCutAtRight.ShouldBeFalse();
    }
}
