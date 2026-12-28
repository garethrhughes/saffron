using System.Runtime.CompilerServices;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;
using Saffron.Contracts.Input;
using Saffron.UI.Controls;
using Saffron.UI.Design;
using Saffron.UI.Tests.Support;
using Shouldly;
using Xunit;

namespace Saffron.UI.Tests;

/// <summary>
/// DQ-92 (frame Details): a tooltip is the name and then its keys; it shows after 600 ms of hover and at once on keyboard
/// focus, and goes on leave, Esc or click.
/// </summary>
public sealed class TooltipTests
{
    private static readonly KeyChord Escape = new(KeyModifiers.None, KeyNames.Escape);

    /// <summary>
    /// Each grid a test hangs a view in, held for as long as that view lives: MAUI holds a parent weakly, so a grid held by
    /// nothing else can be collected under load and leave the view with no parent.
    /// </summary>
    private static readonly ConditionalWeakTable<View, Grid> Holders = new();

    private static void InGrid(View child) => Holders.AddOrUpdate(child, new Grid { Children = { child } });

    private static (TooltipPresenter Presenter, ContentButton Anchor, Harness Harness) Built(string text = "Changes", string keys = "Ctrl Shift D")
    {
        Harness harness = new();
        TooltipPresenter presenter = new(harness.Time, harness.Ui, harness.Keyboard);
        ContentButton anchor = new();
        Tooltip.SetText(anchor, text);
        Tooltip.SetKeyShortcuts(anchor, keys);
        InGrid(anchor);
        return (presenter, anchor, harness);
    }

    // Infosec review of the third round, L-2: a show queued by the hover timer runs only if that hover is still current,
    // and only for an anchor that is still in the window and shown.
    [Fact]
    public void A_show_queued_before_the_pointer_left_shows_nothing()
    {
        (TooltipPresenter presenter, ContentButton anchor, Harness harness) = Built();
        using (harness)
        {
            presenter.PointerOver(anchor, true);
            using (harness.Ui.Hold())
            {
                harness.Time.Advance(TimeSpan.FromMilliseconds(TooltipPresenter.HoverDelayMilliseconds));
                presenter.PointerOver(anchor, false);
            }

            presenter.Showing.ShouldBeNull();
        }
    }

    [Fact]
    public void A_show_queued_before_a_click_shows_nothing()
    {
        (TooltipPresenter presenter, ContentButton anchor, Harness harness) = Built();
        using (harness)
        {
            presenter.PointerOver(anchor, true);
            using (harness.Ui.Hold())
            {
                harness.Time.Advance(TimeSpan.FromMilliseconds(TooltipPresenter.HoverDelayMilliseconds));
                presenter.Dismiss();
            }

            presenter.Showing.ShouldBeNull();
        }
    }

    [Fact]
    public void A_hover_over_a_control_hidden_meanwhile_shows_nothing()
    {
        (TooltipPresenter presenter, ContentButton anchor, Harness harness) = Built();
        using (harness)
        {
            presenter.PointerOver(anchor, true);
            ((Grid)anchor.Parent).IsVisible = false;

            harness.Time.Advance(TimeSpan.FromMilliseconds(TooltipPresenter.HoverDelayMilliseconds));

            presenter.Showing.ShouldBeNull();
        }
    }

    [Fact]
    public void A_control_taken_out_of_the_window_takes_its_tooltip_with_it()
    {
        (TooltipPresenter presenter, ContentButton anchor, Harness harness) = Built();
        using (harness)
        {
            presenter.KeyboardFocus(anchor, true);

            ((Grid)anchor.Parent).Children.Remove(anchor);

            presenter.Showing.ShouldBeNull();
        }
    }

    [Fact]
    public void A_control_hidden_while_its_tooltip_shows_takes_the_tooltip_with_it()
    {
        (TooltipPresenter presenter, ContentButton anchor, Harness harness) = Built();
        using (harness)
        {
            presenter.KeyboardFocus(anchor, true);

            anchor.IsVisible = false;

            presenter.Showing.ShouldBeNull();
        }
    }

    // Review 0001, 3e n6: hiding a panel the control is in, while its tooltip shows, takes the tooltip too.
    [Fact]
    public void A_control_whose_panel_is_hidden_while_its_tooltip_shows_takes_the_tooltip_with_it()
    {
        (TooltipPresenter presenter, ContentButton anchor, Harness harness) = Built();
        using (harness)
        {
            Grid panel = (Grid)anchor.Parent;
            InGrid(panel);
            presenter.KeyboardFocus(anchor, true);

            panel.IsVisible = false;

            presenter.Showing.ShouldBeNull();
        }
    }

    // L-3: the drawn tooltip is at most 360 wide; a longer name (a folder's path, a base a repository named) wraps.
    [Fact]
    public void A_name_wider_than_the_tooltip_allows_wraps_at_its_width()
    {
        double inside = Metrics.Tooltip.MaxWidth - (2 * Metrics.Tooltip.PaddingHorizontal) - (2 * Metrics.Tooltip.Border);

        TooltipLayer.NameWidth(natural: 900, keys: 0).ShouldBe(inside);
    }

    [Fact]
    public void The_keys_take_their_room_from_the_name_and_not_the_maximum()
    {
        double inside = Metrics.Tooltip.MaxWidth - (2 * Metrics.Tooltip.PaddingHorizontal) - (2 * Metrics.Tooltip.Border);

        TooltipLayer.NameWidth(natural: 900, keys: 60).ShouldBe(inside - 60 - Metrics.Tooltip.KeysGap);
    }

    [Fact]
    public void A_name_that_fits_keeps_its_own_width()
    {
        TooltipLayer.NameWidth(natural: 80, keys: 60).ShouldBe(-1);
    }

    [Fact]
    public void The_drawn_tooltip_has_no_place_for_a_control_that_is_not_drawn()
    {
        Grid host = [];
        ContentButton anchor = new();
        host.Children.Add(anchor);

        TooltipLayer.AnchorBox(anchor, host).ShouldBeNull();
    }

    [Fact]
    public void Hover_shows_the_tooltip_after_600_ms()
    {
        (TooltipPresenter presenter, ContentButton anchor, Harness harness) = Built();
        using (harness)
        {
            presenter.PointerOver(anchor, true);
            harness.Time.Advance(TimeSpan.FromMilliseconds(TooltipPresenter.HoverDelayMilliseconds));

            presenter.Showing.ShouldBe(new TooltipContent(anchor, "Changes", "Ctrl Shift D"));
        }
    }

    /// <summary>What streams above a button moves it a little under a pointer that rests on it: its tooltip waits again, and comes once it is still (review of round G).</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_button_that_moves_under_the_pointer_has_its_tooltip_after_another_wait(bool isShown)
    {
        (TooltipPresenter presenter, ContentButton anchor, Harness harness) = Built();
        using (harness)
        {
            TimeSpan wait = TimeSpan.FromMilliseconds(TooltipPresenter.HoverDelayMilliseconds);
            TimeSpan bit = TimeSpan.FromMilliseconds(1);
            ((IView)anchor).Arrange(new Rect(0, 0, 40, 20));
            presenter.PointerOver(anchor, true);
            harness.Time.Advance(isShown ? wait : wait - bit);

            ((IView)anchor).Arrange(new Rect(0, 1, 40, 20));
            presenter.Showing.ShouldBeNull();
            harness.Time.Advance(wait - bit);
            presenter.Showing.ShouldBeNull();
            harness.Time.Advance(bit);
            presenter.Showing.ShouldNotBeNull();

            ((IView)anchor).Arrange(new Rect(0, 2, 40, 20));
            presenter.PointerOver(anchor, false);
            harness.Time.Advance(wait);
            presenter.Showing.ShouldBeNull("it left");

            presenter.PointerOver(anchor, true);
            presenter.Dismiss();
            ((IView)anchor).Arrange(new Rect(0, 3, 40, 20));
            harness.Time.Advance(wait);
            presenter.Showing.ShouldBeNull("a click ends the hover");
        }
    }

    /// <summary>The pointer goes from one button straight to the next, and the first says last that it was left (review of round G).</summary>
    [Fact]
    public void A_button_left_late_does_not_end_the_wait_for_the_next()
    {
        (TooltipPresenter presenter, ContentButton first, Harness harness) = Built();
        using (harness)
        {
            ContentButton next = new();
            Tooltip.SetText(next, "Terminal");
            InGrid(next);
            presenter.PointerOver(first, true);
            presenter.PointerOver(next, true);
            presenter.PointerOver(first, false);

            harness.Time.Advance(TimeSpan.FromMilliseconds(TooltipPresenter.HoverDelayMilliseconds));

            presenter.Showing.ShouldNotBeNull().Text.ShouldBe("Terminal");
        }
    }

    [Fact]
    public void Hover_shorter_than_600_ms_shows_nothing()
    {
        (TooltipPresenter presenter, ContentButton anchor, Harness harness) = Built();
        using (harness)
        {
            presenter.PointerOver(anchor, true);
            harness.Time.Advance(TimeSpan.FromMilliseconds(TooltipPresenter.HoverDelayMilliseconds - 1));

            presenter.Showing.ShouldBeNull();
        }
    }

    [Fact]
    public void Leaving_before_600_ms_cancels_the_tooltip()
    {
        (TooltipPresenter presenter, ContentButton anchor, Harness harness) = Built();
        using (harness)
        {
            presenter.PointerOver(anchor, true);
            presenter.PointerOver(anchor, false);
            harness.Time.Advance(TimeSpan.FromSeconds(1));

            presenter.Showing.ShouldBeNull();
        }
    }

    [Fact]
    public void Leaving_hides_a_shown_tooltip()
    {
        (TooltipPresenter presenter, ContentButton anchor, Harness harness) = Built();
        using (harness)
        {
            presenter.PointerOver(anchor, true);
            harness.Time.Advance(TimeSpan.FromSeconds(1));

            presenter.PointerOver(anchor, false);

            presenter.Showing.ShouldBeNull();
        }
    }

    [Fact]
    public void Keyboard_focus_shows_the_tooltip_at_once()
    {
        (TooltipPresenter presenter, ContentButton anchor, Harness harness) = Built();
        using (harness)
        {
            presenter.KeyboardFocus(anchor, true);

            presenter.Showing?.Anchor.ShouldBe(anchor);
        }
    }

    [Fact]
    public void Losing_keyboard_focus_hides_it()
    {
        (TooltipPresenter presenter, ContentButton anchor, Harness harness) = Built();
        using (harness)
        {
            presenter.KeyboardFocus(anchor, true);

            presenter.KeyboardFocus(anchor, false);

            presenter.Showing.ShouldBeNull();
        }
    }

    [Fact]
    public void Esc_hides_the_tooltip_and_is_left_to_the_window()
    {
        (TooltipPresenter presenter, ContentButton anchor, Harness harness) = Built();
        using (harness)
        {
            presenter.KeyboardFocus(anchor, true);

            bool consumed = harness.Keyboard.Press(Escape);

            (presenter.Showing, consumed).ShouldBe((null, false));
        }
    }

    [Fact]
    public void Esc_is_listened_for_only_while_a_tooltip_shows()
    {
        (TooltipPresenter presenter, ContentButton anchor, Harness harness) = Built();
        using (harness)
        {
            presenter.KeyboardFocus(anchor, true);
            presenter.Dismiss();

            harness.Keyboard.Listening(Escape).ShouldBe(0);
        }
    }

    [Fact]
    public void A_tooltip_with_no_key_has_no_second_part()
    {
        (TooltipPresenter presenter, ContentButton anchor, Harness harness) = Built("feat/x · worktree", string.Empty);
        using (harness)
        {
            presenter.KeyboardFocus(anchor, true);

            presenter.Showing!.HasKeys.ShouldBeFalse();
        }
    }

    [Fact]
    public void An_element_with_no_tooltip_text_shows_nothing()
    {
        (TooltipPresenter presenter, _, Harness harness) = Built();
        using (harness)
        {
            presenter.KeyboardFocus(new ContentButton(), true);

            presenter.Showing.ShouldBeNull();
        }
    }

    [Fact]
    public void The_anchors_grid_outlives_a_collection()
    {
        // MAUI holds an element's parent weakly: a grid nothing else holds can be collected under load, leaving the anchor
        // with no parent (Another_control_takes_the_tooltip_over failed so on main, ece1b98). Forced here, not waited for.
        (_, ContentButton anchor, Harness harness) = Built();
        using (harness)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();

            anchor.Parent.ShouldBeOfType<Grid>();
        }
    }

    [Fact]
    public void Another_control_takes_the_tooltip_over()
    {
        (TooltipPresenter presenter, ContentButton first, Harness harness) = Built();
        using (harness)
        {
            ContentButton second = new();
            Tooltip.SetText(second, "More");
            ((Grid)first.Parent).Children.Add(second);
            presenter.KeyboardFocus(first, true);

            presenter.KeyboardFocus(second, true);
            presenter.KeyboardFocus(first, false);

            presenter.Showing?.Anchor.ShouldBe(second);
        }
    }

    [Fact]
    public void Clicking_a_watched_button_hides_its_tooltip()
    {
        (TooltipPresenter presenter, ContentButton anchor, Harness harness) = Built();
        using (harness)
        {
            presenter.Watch(anchor);
            presenter.KeyboardFocus(anchor, true);

            anchor.Activate();

            presenter.Showing.ShouldBeNull();
        }
    }

    [Fact]
    public void A_watched_button_hovered_shows_after_600_ms()
    {
        (TooltipPresenter presenter, ContentButton anchor, Harness harness) = Built();
        using (harness)
        {
            presenter.Watch(anchor);

            anchor.PointerState = ButtonPointerState.Hover;
            harness.Time.Advance(TimeSpan.FromMilliseconds(TooltipPresenter.HoverDelayMilliseconds));

            presenter.Showing?.Anchor.ShouldBe(anchor);
        }
    }

    [Fact]
    public void A_watched_button_with_visible_keyboard_focus_shows_at_once()
    {
        (TooltipPresenter presenter, ContentButton anchor, Harness harness) = Built();
        using (harness)
        {
            presenter.Watch(anchor);

            anchor.KeyboardFocusVisible = true;

            presenter.Showing?.Anchor.ShouldBe(anchor);
        }
    }

    [Fact]
    public void The_tooltip_sits_6_px_under_its_control_centred_on_it()
    {
        Point at = TooltipPlacement.Compute(new Rect(100, 10, 80, 28), new Size(120, 26), new Size(1440, 900));

        at.ShouldBe(new Point(80, 10 + 28 + Metrics.Tooltip.Gap));
    }

    [Fact]
    public void The_tooltip_is_kept_inside_the_window_at_its_right_edge()
    {
        Point at = TooltipPlacement.Compute(new Rect(1400, 10, 30, 28), new Size(120, 26), new Size(1440, 900));

        at.X.ShouldBe(1440 - 120);
    }

    [Fact]
    public void Near_the_window_bottom_the_tooltip_goes_above_its_control()
    {
        Point at = TooltipPlacement.Compute(new Rect(100, 870, 80, 28), new Size(120, 26), new Size(1440, 900));

        at.Y.ShouldBe(870 - Metrics.Tooltip.Gap - 26);
    }
}
