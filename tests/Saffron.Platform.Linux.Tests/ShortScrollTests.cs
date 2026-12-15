using Saffron.Platform.Linux.Corrections;
using Shouldly;
using Xunit;

namespace Saffron.Platform.Linux.Tests;

/// <summary>
/// Feature 0027: a scroll asked for before GTK's adjustment has the content's new extent is clamped short, and the backend
/// never asks again; the correction finishes it at the next change of extent, once, unless the user moved up meanwhile.
/// Each clearing rule has a test that only that rule decides (round 2, reviewer items 3 and 4).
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
    public void A_scroll_that_landed_asks_for_nothing_when_the_extent_grows()
    {
        ShortScroll scroll = new();
        scroll.Asked(wanted: 1000, landed: 1000);

        scroll.ExtentChanged(value: 1000, upper: 3000, pageSize: Page).ShouldBeNull();
    }

    [Fact]
    public void Only_the_first_change_of_extent_after_the_request_is_used()
    {
        // The first change took the view as far as it reached; a much later growth must not jump the view (infosec L-2).
        ShortScroll scroll = new();
        scroll.Asked(wanted: 2212, landed: 1943);
        scroll.ExtentChanged(value: 1943, upper: 2730, pageSize: Page);
        scroll.Moved(2043);

        scroll.ExtentChanged(value: 2043, upper: 3500, pageSize: Page).ShouldBeNull();
    }

    [Fact]
    public void A_change_of_extent_that_does_not_grow_far_enough_to_move_still_ends_the_request()
    {
        ShortScroll scroll = new();
        scroll.Asked(wanted: 2212, landed: 1943);
        scroll.ExtentChanged(value: 1943, upper: 2630, pageSize: Page);

        scroll.ExtentChanged(value: 1943, upper: 2900, pageSize: Page).ShouldBeNull();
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
    public void A_slow_move_up_in_steps_under_half_a_pixel_is_seen()
    {
        // The reviewer's probe: kinetic scrolling moves in sub-pixel steps.
        ShortScroll scroll = new();
        scroll.Asked(wanted: 2212, landed: 1943);
        double value = 1943;
        for (int step = 0; step < 200; step++)
        {
            value -= 0.4;
            scroll.Moved(value);
        }

        scroll.ExtentChanged(value, upper: 2900, pageSize: Page).ShouldBeNull();
    }

    [Fact]
    public void A_move_up_after_a_move_down_is_measured_from_the_highest_point()
    {
        ShortScroll scroll = new();
        scroll.Asked(wanted: 2212, landed: 1943);
        scroll.Moved(1950);
        scroll.Moved(1949.7);

        scroll.Moved(1949.4);

        scroll.ExtentChanged(value: 1949.4, upper: 2900, pageSize: Page).ShouldBeNull();
    }

    [Fact]
    public void A_move_down_keeps_the_request()
    {
        ShortScroll scroll = new();
        scroll.Asked(wanted: 2212, landed: 1943);

        scroll.Moved(1950);

        scroll.ExtentChanged(value: 1950, upper: 2900, pageSize: Page).ShouldBe(2212);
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
