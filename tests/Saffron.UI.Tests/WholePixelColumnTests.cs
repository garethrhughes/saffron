using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;
using Microsoft.Maui.Layouts;
using Saffron.UI.Controls;
using Shouldly;
using Xunit;

namespace Saffron.UI.Tests;

/// <summary>A column whose parts each begin on a whole pixel, whatever their heights (feature 0040; the Linux platform's gap 31).</summary>
public sealed class WholePixelColumnTests
{
    [Fact]
    public void Each_part_begins_on_a_whole_pixel_and_has_the_rest_of_its_last()
    {
        Part[] parts = [.. new[] { 15.6, 20, 0.2, 33.000000001 }.Select(height => new Part(height))];
        parts[2].IsVisible = false;
        WholePixelColumn stack = new() { Spacing = 8, Padding = new Thickness(24, 20) };
        foreach (Part part in parts)
        {
            stack.Add(part);
        }

        ILayoutManager manager = stack.LayoutManager;
        Size size = manager.Measure(200, double.PositiveInfinity);
        manager.ArrangeChildren(new Rect(0, 0, 200, size.Height));

        size.Height.ShouldBe(20 + 16 + 8 + 20 + 8 + 33 + 20);
        new[] { parts[0], parts[1], parts[3] }.Select(part => part.Frame.Y).ShouldBe([20, 44, 72]);
        parts[0].Frame.Height.ShouldBe(16);
        parts[0].Frame.X.ShouldBe(24);
    }

    private sealed class Part(double height) : ContentView
    {
        protected override Size MeasureOverride(double widthConstraint, double heightConstraint) => DesiredSize = new Size(10, height);
    }
}
