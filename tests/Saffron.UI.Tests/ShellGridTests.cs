using Microsoft.Maui.Graphics;
using Saffron.Contracts.Fakes;
using Saffron.Contracts.Shells;
using Saffron.UI.Design;
using Saffron.UI.Design.Generated;
using Saffron.UI.Terminal;
using Shouldly;
using Xunit;

namespace Saffron.UI.Tests;

/// <summary>Feature 0045, AC-9, AC-11 and AC-20: where a shell's cells are, its scroll bar, and the colours it is drawn in.</summary>
public sealed class ShellGridTests
{
    private static readonly ShellSize Size = new(80, 24);

    // The frame's shell: 567.5 by 296.5 with 16 by 10 round the text, of 7.2 by 20.4.
    [Theory]
    [InlineData(567.5, 296.5, 74, 13)]
    [InlineData(32 + (7.2 * 80), 20 + (20.4 * 24), 80, 24)]
    [InlineData(32 + (7.2 * 80) - 0.1, 20 + (20.4 * 24) - 0.1, 79, 23)]
    [InlineData(1, 1, 2, 1)]
    [InlineData(100_000, 100_000, 1000, 500)]
    public void A_view_has_room_for_as_many_whole_cells_as_fit(double width, double height, int columns, int rows) =>
        ShellGrid.SizeIn(width, height).ShouldBe(new ShellSize(columns, rows));

    /// <summary>TerminalDrawer, "At its lowest": two whole lines fit where the usual space round the text leaves one, and a point is in the row drawn there.</summary>
    [Theory]
    [InlineData(60.8, 2, 10)]
    [InlineData(60, 2, 4)]
    [InlineData(45, 2, 4)]
    [InlineData(44, 1, 4)]
    public void In_the_lowest_drawer_less_space_is_over_the_text(double height, int rows, double top)
    {
        ShellSize size = ShellGrid.SizeIn(600, height);

        (size.Rows, ShellGrid.TopIn(height)).ShouldBe((rows, top));
        ShellGrid.CellAt(20, top + 21, size, height).Row.ShouldBe(rows - 1);
        ShellGrid.RowsPast(top - 1, size, height).ShouldBe(-1);
    }

    [Fact]
    public void Every_row_begins_on_a_whole_pixel_where_the_one_before_it_ends_and_never_drifts()
    {
        for (int row = 0; row < 500; row++)
        {
            double top = ShellGrid.RowTop(row);
            top.ShouldBe(Math.Truncate(top));
            Math.Abs(top - (row * 20.4)).ShouldBeLessThanOrEqualTo(0.5);
            (ShellGrid.RowTop(row + 1) - top).ShouldBeInRange(20, 21);
        }
    }

    [Fact]
    public void Each_pixel_down_the_text_is_in_the_row_drawn_there()
    {
        for (int y = 0; y < ShellGrid.RowTop(Size.Rows); y++)
        {
            (_, int row) = ShellGrid.CellAt(20, 10 + y, Size, 520);
            ((double)y).ShouldBeInRange(ShellGrid.RowTop(row), ShellGrid.RowTop(row + 1) - 1);
        }
    }

    [Theory]
    [InlineData(16, 0, 0)]
    [InlineData(16 + 3.5, 0, 0)]
    [InlineData(16 + 3.7, 0, 1)]
    [InlineData(16 + 7.3, 1, 1)]
    [InlineData(0, 0, 0)]
    [InlineData(5000, 79, 80)]
    public void A_point_is_in_a_cell_and_nearest_to_an_edge(double x, int column, int edge)
    {
        ShellGrid.CellAt(x, 12, Size, 520).Column.ShouldBe(column);
        ShellGrid.EdgeAt(x, Size).ShouldBe(edge);
    }

    [Theory]
    [InlineData(9, -1)]
    [InlineData(-35, -3)]
    [InlineData(10, 0)]
    [InlineData(10 + 489, 0)]
    [InlineData(10 + 490, 1)]
    [InlineData(10 + 511, 2)]
    public void A_point_over_or_under_the_text_is_so_many_rows_past_it(double y, int rows) => ShellGrid.RowsPast(y, Size, 520).ShouldBe(rows);

    private static ShellFrame Scrolled(long first, long top, long end) => FakeUserShells.FrameOf(new ShellSize(80, 10)) with { FirstLine = first, TopLine = top, EndLine = end };

    [Fact]
    public void There_is_no_thumb_with_nothing_to_scroll() => ShellScrollBar.Thumb(Scrolled(5, 5, 15), 600, 200).ShouldBeNull();

    [Theory]
    [InlineData(5, 0)]
    [InlineData(35, 150)]
    [InlineData(20, 75)]
    public void The_thumb_is_where_the_view_is_in_what_there_is(long top, double at)
    {
        ShellFrame frame = Scrolled(5, top, 45);

        Rect thumb = ShellScrollBar.Thumb(frame, 600, 200)!.Value;

        thumb.ShouldBe(new Rect(600 - 3 - 6, at, 6, 50));
        ShellScrollBar.IsOn(thumb.Left, 600).ShouldBeTrue();
        ShellScrollBar.IsOn(16 + ShellGrid.ColumnWidth, 600).ShouldBeFalse();
        ShellScrollBar.LineAt(frame, at, thumb.Height, 200).ShouldBe(top);
    }

    [Fact]
    public void The_thumb_of_ten_thousand_lines_can_be_taken_hold_of() => ShellScrollBar.Thumb(Scrolled(0, 9_990, 10_000), 600, 200)!.Value.Height.ShouldBe(24);

    public static TheoryData<string> Palettes => [.. SaffronPalette.All.Select(palette => palette.Name)];

    private static Func<string, Color?> Theme(string name)
    {
        Microsoft.Maui.Controls.ResourceDictionary theme = Themes.DictionaryFor(Themes.Find(name)!);
        return role => theme.TryGetValue(role, out object value) ? (Color)value : null;
    }

    [Theory]
    [MemberData(nameof(Palettes))]
    public void Each_of_the_16_can_be_read_on_the_terminals_ground(string theme)
    {
        ShellLook look = ShellLook.From(Theme(theme))!;

        look.Inks.Count.ShouldBe(16);
        look.Inks.Append(look.Foreground).Min(ink => Contrast(ink, look.Background)).ShouldBeGreaterThanOrEqualTo(4.5);
        Contrast(look.SelectedText, look.Selection).ShouldBeGreaterThanOrEqualTo(4.5);
    }

    [Theory]
    [MemberData(nameof(Palettes))]
    public void The_six_hues_are_those_of_a_commands_lines_and_bright_black_is_quieter_than_plain_text(string theme)
    {
        ShellLook look = ShellLook.From(Theme(theme))!;

        ShellInk.InkOf(1).ShouldBe(OutputColours.RoleOf(Contracts.Threads.OutputColor.Red));
        ShellInk.InkOf(14).ShouldBe(OutputColours.RoleOf(Contracts.Threads.OutputColor.BrightCyan));
        look.Inks[8].ShouldNotBe(look.Foreground);
        look.Grounds[0].ShouldBe(look.Background);
        look.Grounds[7].ShouldNotBe(look.Background);
    }

    [Fact]
    public void Nothing_is_drawn_while_a_colour_is_missing() => ShellLook.From(role => role == ShellInk.Cursor ? null : Theme("dark")(role)).ShouldBeNull();

    private static double Contrast(int ink, int ground)
    {
        double a = Luminance(ink), b = Luminance(ground);
        return (Math.Max(a, b) + 0.05) / (Math.Min(a, b) + 0.05);
    }

    private static double Luminance(int rgb) => (0.2126 * Linear(rgb >> 16)) + (0.7152 * Linear(rgb >> 8)) + (0.0722 * Linear(rgb));

    private static double Linear(int channel) => (channel & 255) / 255.0 is var part && part <= 0.04045 ? part / 12.92 : Math.Pow((part + 0.055) / 1.055, 2.4);
}
