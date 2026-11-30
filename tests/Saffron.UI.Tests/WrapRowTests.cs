using Microsoft.Maui.Graphics;
using Saffron.UI.Controls;
using Shouldly;
using Xunit;

namespace Saffron.UI.Tests;

/// <summary>The approval card's button row: flex-wrap with a gap, centred on each line, and a filler last (WsApproval line 101).</summary>
public sealed class WrapRowTests
{
    private static readonly Size[] Buttons = [new(92.5, 33), new(270.5, 33), new(57, 33), new(140, 18)];

    [Fact]
    public void Children_sit_side_by_side_a_gap_apart_and_the_filler_takes_the_rest_of_the_line()
    {
        WrapPlacement placement = WrapRowArithmetic.Place(Buttons, 653, 8, 120);

        placement.Boxes.Select(box => box.X).ShouldBe([0, 100.5, 379, 444]);
        placement.Boxes[^1].Width.ShouldBe(653 - 444);
        placement.Size.Height.ShouldBe(33);
    }

    [Fact]
    public void A_shorter_child_is_centred_on_its_line()
    {
        WrapPlacement placement = WrapRowArithmetic.Place(Buttons, 653, 8, 120);

        placement.Boxes[^1].Y.ShouldBe(7.5);
    }

    [Fact]
    public void A_child_that_does_not_fit_starts_a_new_line_a_gap_below()
    {
        WrapPlacement placement = WrapRowArithmetic.Place(Buttons, 300, 8, 120);

        placement.Boxes[1].ShouldBe(new Rect(0, 41, 270.5, 33));
        placement.Boxes[2].ShouldBe(new Rect(0, 82, 57, 33));
        placement.Boxes[3].X.ShouldBe(65);
        placement.Size.Height.ShouldBe(115);
    }

    [Fact]
    public void The_filler_never_gets_less_than_its_minimum_and_wraps_rather_than_shrink()
    {
        WrapPlacement placement = WrapRowArithmetic.Place([new Size(500, 33), new Size(60, 18)], 600, 8, 120);

        placement.Boxes[1].ShouldBe(new Rect(0, 41, 600, 18));
    }

    [Fact]
    public void Without_a_filler_the_last_child_keeps_its_own_width()
    {
        WrapPlacement placement = WrapRowArithmetic.Place([new Size(50, 20), new Size(60, 20)], 600, 8, null);

        placement.Boxes[1].ShouldBe(new Rect(58, 0, 60, 20));
        placement.Size.ShouldBe(new Size(118, 20));
    }
}
