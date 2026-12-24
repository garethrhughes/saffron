using System.Collections.Generic;
using System.Linq;
using Saffron.Platform.Linux.Corrections;
using Shouldly;
using Xunit;

namespace Saffron.Platform.Linux.Tests;

/// <summary>Where the containers of a text field are put, so that GTK repaints all of it (gap 31). Outermost first; needs no display.</summary>
public sealed class TextFieldPlaceTests
{
    [Fact]
    public void Every_container_of_a_field_ends_on_a_whole_pixel()
    {
        IReadOnlyList<double> places = TextFieldRepaintsTooLittle.WholePixels([64, 327.75, 23.35, 78.9, 21.5]);

        places.ShouldAllBe(place => place == double.Truncate(place));
    }

    [Theory]
    [InlineData(new[] { 0.4, 0.4, 0.4, 0.4, 0.4 })]
    [InlineData(new[] { 0.6, 0.6, 0.6, 0.6, 0.6 })]
    [InlineData(new[] { 100.25, -1, 18.75, 7.3 })]
    public void The_rounding_does_not_add_up_however_deep_the_field_is(double[] tops)
    {
        IReadOnlyList<double> places = TextFieldRepaintsTooLittle.WholePixels(tops);

        for (int depth = 1; depth <= tops.Length; depth++)
        {
            (places.Take(depth).Sum() - tops.Take(depth).Sum()).ShouldBeInRange(-1, 0.001, "never down, over what stands under it");
        }
    }

    [Fact]
    public void What_is_on_whole_pixels_stays_where_it_is()
    {
        double[] tops = [64, -1, 0, 212];

        TextFieldRepaintsTooLittle.WholePixels(tops).ShouldBe(tops);
    }

    [Fact]
    public void A_whole_pixel_that_was_added_up_from_parts_is_one() =>
        TextFieldRepaintsTooLittle.WholePixels([0.1, 0.2, 0.7 - 1e-12]).Sum().ShouldBe(1);
}
