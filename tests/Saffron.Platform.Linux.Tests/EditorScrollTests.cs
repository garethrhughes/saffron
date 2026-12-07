using Saffron.Platform.Linux.Corrections;
using Shouldly;
using Xunit;

namespace Saffron.Platform.Linux.Tests;

/// <summary>
/// The owner's test of 2026-12-07: the wheel did not scroll the Markdown view's editor, whose text view has no scrolled
/// window around it. The wheel and the touchpad move it as GTK's scrolled window would: a notch is the page size to the
/// power 2/3, a touchpad's pixels times 2.5; never past either end, and to a whole pixel.
/// </summary>
public sealed class EditorScrollTests
{
    private static readonly EditorScrollRange Range = new(Lower: 0, Upper: 2000, PageSize: 679);

    [Fact]
    public void A_wheel_notch_down_moves_the_page_size_to_the_power_two_thirds()
    {
        EditorWheel.NextValue(100, 1, EditorScrollUnit.Wheel, Range).ShouldBe(100 + Math.Round(Math.Pow(679, 2.0 / 3.0)));
    }

    [Fact]
    public void A_wheel_notch_up_moves_back_the_same_amount()
    {
        EditorWheel.NextValue(300, -1, EditorScrollUnit.Wheel, Range).ShouldBe(300 - Math.Round(Math.Pow(679, 2.0 / 3.0)));
    }

    [Fact]
    public void A_touchpad_moves_its_pixels_times_two_and_a_half()
    {
        EditorWheel.NextValue(100, 4, EditorScrollUnit.Surface, Range).ShouldBe(110);
    }

    [Fact]
    public void It_never_scrolls_above_the_top()
    {
        EditorWheel.NextValue(10, -5, EditorScrollUnit.Wheel, Range).ShouldBe(0);
    }

    [Fact]
    public void It_never_scrolls_past_the_last_page()
    {
        EditorWheel.NextValue(1300, 5, EditorScrollUnit.Wheel, Range).ShouldBe(2000 - 679);
    }

    [Fact]
    public void It_lands_on_a_whole_pixel()
    {
        EditorWheel.NextValue(100, 0.3, EditorScrollUnit.Surface, Range).ShouldBe(101);
    }

    /// <summary>Review 0001, 3e m5: a touchpad's small deltas, each under half a pixel, add up instead of being lost.</summary>
    [Fact]
    public void Small_touchpad_moves_add_up_to_whole_pixels()
    {
        EditorScrollStep step = new(100, 0);
        for (int move = 0; move < 4; move++)
        {
            step = EditorWheel.Next(step.Value, 0.1, EditorScrollUnit.Surface, Range, step.Carried);
        }

        step.Value.ShouldBe(101);
    }

    [Fact]
    public void What_is_carried_is_dropped_at_either_end()
    {
        EditorWheel.Next(0.0, -0.1, EditorScrollUnit.Surface, Range, carried: 0).ShouldBe(new EditorScrollStep(0, 0));
    }

    [Fact]
    public void Text_that_fits_does_not_move()
    {
        EditorWheel.NextValue(0, 3, EditorScrollUnit.Wheel, new EditorScrollRange(0, 400, 679)).ShouldBe(0);
    }
}
