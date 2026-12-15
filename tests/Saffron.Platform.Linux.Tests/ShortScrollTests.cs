using Saffron.Platform.Linux.Corrections;
using Shouldly;
using Xunit;

namespace Saffron.Platform.Linux.Tests;

/// <summary>
/// Feature 0027: a scroll asked for before GTK's adjustment has the content's new extent is clamped short, and the backend
/// never asks again; the correction finishes it when the extent arrives, unless the user moved up meanwhile.
/// </summary>
public sealed class ShortScrollTests
{
    private const double Page = 687;

    [Fact]
    public void A_scroll_clamped_short_is_finished_when_the_extent_arrives()
    {
        ShortScroll scroll = new();
        scroll.Asked(wanted: 2212, landed: 1943);

        scroll.ExtentChanged(value: 1943, upper: 2900, pageSize: Page).ShouldBe(2212);
    }

    [Fact]
    public void An_extent_that_is_still_short_takes_the_view_as_far_as_it_reaches()
    {
        ShortScroll scroll = new();
        scroll.Asked(wanted: 2212, landed: 1943);

        scroll.ExtentChanged(value: 1943, upper: 2730, pageSize: Page).ShouldBe(2043);
    }

    [Fact]
    public void A_scroll_that_landed_is_not_applied_again()
    {
        ShortScroll scroll = new();
        scroll.Asked(wanted: 1000, landed: 1000);

        scroll.ExtentChanged(value: 1000, upper: 3000, pageSize: Page).ShouldBeNull();
    }

    [Fact]
    public void A_scroll_once_finished_is_not_applied_again()
    {
        ShortScroll scroll = new();
        scroll.Asked(wanted: 2212, landed: 1943);
        scroll.ExtentChanged(value: 1943, upper: 2900, pageSize: Page);
        scroll.Moved(2212);

        scroll.ExtentChanged(value: 2212, upper: 3500, pageSize: Page).ShouldBeNull();
    }

    [Fact]
    public void A_user_who_moves_up_before_the_extent_arrives_is_left_where_they_went()
    {
        ShortScroll scroll = new();
        scroll.Asked(wanted: 2212, landed: 1943);

        scroll.Moved(1500);

        scroll.ExtentChanged(value: 1500, upper: 2900, pageSize: Page).ShouldBeNull();
    }

    [Fact]
    public void A_newer_request_replaces_the_one_still_owed()
    {
        ShortScroll scroll = new();
        scroll.Asked(wanted: 2212, landed: 1943);

        scroll.Asked(wanted: 20, landed: 20);

        scroll.ExtentChanged(value: 20, upper: 2900, pageSize: Page).ShouldBeNull();
    }
}
