using System.Reflection;
using Microsoft.Maui.Controls.Shapes;
using Microsoft.Maui.Graphics;
using Saffron.UI.Controls;
using Shouldly;
using Xunit;

namespace Saffron.UI.Tests;

public sealed class SvgPathDataTests
{
    private const double Tolerance = 1e-6;

    [Fact]
    public void Scales_every_coordinate_from_the_view_box_to_the_icon_size()
    {
        PathFigure figure = SvgPathData.Parse("M5 12h14", 18.0 / 24).Figures.ShouldHaveSingleItem();

        figure.StartPoint.ShouldBe(new Point(3.75, 9));
        figure.Segments.ShouldHaveSingleItem().ShouldBeOfType<LineSegment>().Point.ShouldBe(new Point(14.25, 9));
    }

    [Fact]
    public void Each_path_element_of_an_icon_is_its_own_figure()
    {
        SvgPathData.Parse("M5 12h14|M12 5v14", 1).Figures.Count.ShouldBe(2);
    }

    [Fact]
    public void A_closed_rectangle_is_three_lines_and_a_close()
    {
        PathFigure figure = SvgPathData.Parse("M3 4h18v16H3z", 1).Figures.ShouldHaveSingleItem();

        figure.IsClosed.ShouldBeTrue();
        figure.Segments.Cast<LineSegment>().Select(segment => segment.Point)
            .ShouldBe([new Point(21, 4), new Point(21, 20), new Point(3, 20)]);
    }

    [Fact]
    public void Relative_pairs_after_a_move_are_implicit_lines_from_the_current_point()
    {
        PathFigure figure = SvgPathData.Parse("m7 13 2 2-2 2", 1).Figures.ShouldHaveSingleItem();

        figure.StartPoint.ShouldBe(new Point(7, 13));
        figure.Segments.Cast<LineSegment>().Select(segment => segment.Point).ShouldBe([new Point(9, 15), new Point(7, 17)]);
    }

    [Fact]
    public void An_arc_becomes_beziers_that_end_where_the_arc_ends_and_never_a_straight_chord()
    {
        // The run-history icon: three quarters of a circle of radius 9 round (12, 12), from (12, 21) to (3, 12).
        PathFigure figure = SvgPathData.Parse("M12 21a9 9 0 1 0-9-9", 1).Figures.ShouldHaveSingleItem();

        figure.Segments.Count.ShouldBe(3);
        figure.Segments.ShouldAllBe(segment => segment is BezierSegment);
        BezierSegment last = (BezierSegment)figure.Segments[^1];
        last.Point3.X.ShouldBe(3, Tolerance);
        last.Point3.Y.ShouldBe(12, Tolerance);
    }

    [Fact]
    public void Every_bezier_of_an_arc_joins_on_the_circle_it_approximates()
    {
        PathFigure figure = SvgPathData.Parse("M12 21a9 9 0 1 0-9-9", 1).Figures.ShouldHaveSingleItem();

        foreach (BezierSegment segment in figure.Segments.Cast<BezierSegment>())
        {
            segment.Point3.Distance(new Point(12, 12)).ShouldBe(9, Tolerance);
        }

        // The far side of the circle is reached: a chord from (12, 21) to (3, 12) never would.
        ((BezierSegment)figure.Segments[0]).Point3.X.ShouldBe(21, Tolerance);
    }

    [Fact]
    public void An_absolute_cubic_keeps_its_control_points()
    {
        BezierSegment curve = SvgPathData.Parse("M0 0C1 2 3 4 5 6", 2).Figures.ShouldHaveSingleItem()
            .Segments.ShouldHaveSingleItem().ShouldBeOfType<BezierSegment>();

        curve.Point1.ShouldBe(new Point(2, 4));
        curve.Point2.ShouldBe(new Point(6, 8));
        curve.Point3.ShouldBe(new Point(10, 12));
    }

    [Theory]
    [InlineData("L5 5")]
    [InlineData("M5 5 Q1 1 2 2")]
    [InlineData("M5")]
    [InlineData("M1 2 z 3 4")]
    public void Rejects_data_it_cannot_draw_instead_of_drawing_something_else(string data)
    {
        Should.Throw<FormatException>(() => SvgPathData.Parse(data, 1));
    }

    [Fact]
    public void Every_icon_the_shell_uses_parses()
    {
        FieldInfo[] icons = typeof(IconPaths).GetFields(BindingFlags.Public | BindingFlags.Static);

        icons.Length.ShouldBe(22);
        foreach (FieldInfo icon in icons)
        {
            SvgPathData.Parse((string)icon.GetRawConstantValue()!, 1).Figures.Count.ShouldBeGreaterThan(0, icon.Name);
        }
    }

    [Fact]
    public void The_app_mark_is_section_8s_petal_and_threads()
    {
        IconPaths.CrocusPetal.ShouldBe("M32 8 C43 22 43 40 32 56 C21 40 21 22 32 8 Z");
        IconPaths.CrocusThreads.ShouldBe("M32 46 L32 27 M32 46 L26 30 M32 46 L38 30");
        SvgPathData.Parse(IconPaths.CrocusThreads, 1).Figures.Count.ShouldBe(3);
    }

    [Fact]
    public void A_figure_can_be_filled_and_closed_instead_of_stroked()
    {
        PathFigure petal = SvgPathData.Parse(IconPaths.CrocusPetal, new SvgPathPlacement(1, Filled: true)).Figures.ShouldHaveSingleItem();

        petal.IsFilled.ShouldBeTrue();
        petal.IsClosed.ShouldBeTrue();
        SvgPathData.Parse("M5 12h14", new SvgPathPlacement(1)).Figures.ShouldHaveSingleItem().IsFilled.ShouldBeFalse();
    }

    [Fact]
    public void A_path_can_be_turned_clockwise_about_a_pivot_before_it_is_scaled()
    {
        // The crocus's side petal: rotate(30 32 56) takes the tip (32, 8) to (56, 14.43) on the 64 grid, and
        // leaves the base, which is the pivot, where it was. At 19 px the scale is 19 / 64.
        const double Scale = 19.0 / 64;
        PathFigure petal = SvgPathData.Parse(IconPaths.CrocusPetal, new SvgPathPlacement(Scale, 30, 32, 56, Filled: true)).Figures.ShouldHaveSingleItem();

        petal.StartPoint.X.ShouldBe(56 * Scale, Tolerance);
        petal.StartPoint.Y.ShouldBe(14.430780618346945 * Scale, Tolerance);
        BezierSegment last = (BezierSegment)petal.Segments[^1];
        last.Point3.X.ShouldBe(56 * Scale, Tolerance);
        BezierSegment toBase = (BezierSegment)petal.Segments[0];
        toBase.Point3.X.ShouldBe(32 * Scale, Tolerance);
        toBase.Point3.Y.ShouldBe(56 * Scale, Tolerance);
    }

    [Fact]
    public void Turning_the_other_way_mirrors_the_petal()
    {
        PathFigure left = SvgPathData.Parse(IconPaths.CrocusPetal, new SvgPathPlacement(1, -30, 32, 56, Filled: true)).Figures.ShouldHaveSingleItem();

        left.StartPoint.X.ShouldBe(8, Tolerance);
        left.StartPoint.Y.ShouldBe(14.430780618346945, Tolerance);
    }
}
