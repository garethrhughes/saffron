using Microsoft.Maui.Graphics;
using Saffron.UI.Design;
using Saffron.UI.Threads;
using Shouldly;
using Xunit;

namespace Saffron.UI.Tests;

/// <summary>Feature 0041, AC-10: the arithmetic of a reply's table.</summary>
public sealed class ReplyTableLayoutTests
{
    private const double Line = 16;
    private const double Padding = 2 * Metrics.ReplyTable.CellPaddingHorizontal;
    private const double OneLineRow = Line + (2 * Metrics.ReplyTable.CellPaddingVertical) + Metrics.ReplyTable.Line;

    public static TheoryData<double[], double, double[]> Shares => new()
    {
        { [100, 200], 400, [100, 200] },
        { [100, 300], 400, [100, 300] },
        { [100, 900], 400, [100, 300] },
        { [900, 100, 900], 700, [300, 100, 300] },
        { [900, 900], 401, [200, 200] },
        { [60, 900, 900, 900], 300, [60, Metrics.ReplyTable.SmallestColumn, Metrics.ReplyTable.SmallestColumn, Metrics.ReplyTable.SmallestColumn] },
        { [60, 60, 60], 100, [60, 60, 60] },
    };

    [Theory]
    [MemberData(nameof(Shares))]
    public void Columns_have_what_they_want_or_an_even_share_and_none_is_too_narrow(double[] wanted, double room, double[] widths) =>
        ReplyTableLayout.Share(wanted, room).ShouldBe(widths);

    [Fact]
    public void Only_a_column_narrower_than_its_text_or_uneven_is_measured_cell_by_cell()
    {
        Texts texts = new(rows: 3, new Size(50, 3 * Line), new Size(1000, 3 * Line), new Size(40, (3 * Line) + 5));
        texts.Heights[(1, 1)] = 3 * Line;
        texts.Heights[(2, 2)] = Line + 5;

        ReplyTableLayout layout = new(3, 3, texts);
        layout.Fit(400, texts);

        texts.Measured.ShouldAllBe(cell => cell.Column != 0);
        texts.Measured.Count.ShouldBe(6);
        layout.Widths.ShouldBe([50 + Padding, 400 - (50 + Padding) - (40 + Padding), 40 + Padding]);
        Enumerable.Range(0, 3).Select(layout.HeightOf).ShouldBe([OneLineRow, OneLineRow + (2 * Line), OneLineRow + 5]);
        layout.Height.ShouldBe((3 * OneLineRow) + (2 * Line) + 5);
        layout.IsWide.ShouldBeFalse();

        layout.Fit(400, texts);
        texts.Measured.Count.ShouldBe(6, "nothing is measured again at the same width");
    }

    [Fact]
    public void A_table_whose_columns_dont_fit_is_wide()
    {
        Texts texts = new(rows: 2, [.. Enumerable.Repeat(new Size(500, 2 * Line), 4)]);
        ReplyTableLayout layout = new(4, 2, texts);

        layout.Fit(300, texts);

        layout.IsWide.ShouldBeTrue();
        layout.Width.ShouldBe(4 * Metrics.ReplyTable.SmallestColumn);
    }

    [Theory]
    [InlineData(0, 1, 0, 0)]
    [InlineData(0, OneLineRow, 0, 0)]
    [InlineData(OneLineRow, OneLineRow + 1, 1, 1)]
    [InlineData(OneLineRow - 1, (2 * OneLineRow) + 1, 0, 2)]
    [InlineData(-500, 5000, 0, 9)]
    [InlineData(9.5 * OneLineRow, 5000, 9, 9)]
    [InlineData(-500, 0, 0, -1)]
    [InlineData(10 * OneLineRow, 5000, 0, -1)]
    public void The_rows_of_a_part_are_those_any_bit_of_which_is_in_it(double top, double bottom, int first, int last)
    {
        Texts texts = new(rows: 10, new Size(50, 10 * Line));
        ReplyTableLayout layout = new(1, 10, texts);
        layout.Fit(400, texts);

        layout.RowsBetween(top, bottom).ShouldBe((first, last));
    }

    private sealed class Texts(int rows, params Size[] columns) : ICellMeasure
    {
        public Dictionary<(int Row, int Column), double> Heights { get; } = [];

        public List<(int Row, int Column)> Measured { get; } = [];

        double ICellMeasure.Line() => Line;

        public Size Column(int column) => columns[column];

        public double Cell(int row, int column, double width)
        {
            row.ShouldBeLessThan(rows);
            Measured.Add((row, column));
            return Heights.GetValueOrDefault((row, column), Line);
        }
    }
}
