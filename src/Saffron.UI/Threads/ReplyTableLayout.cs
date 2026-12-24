using Microsoft.Maui.Graphics;
using Saffron.UI.Design;

namespace Saffron.UI.Threads;

/// <summary>
/// The arithmetic of a table in a reply (feature 0041, AC-10), with no view in it: how wide each column is, how high each row, and
/// which rows lie in a part of the table. The header is row 0. Kept with the table's row, so that it is worked out once for a width.
/// </summary>
internal sealed class ReplyTableLayout
{
    private readonly double _line;

    // By column: what its widest cell wants, and whether a cell of it is higher than one line of words (an emoji of another font).
    private readonly double[] _wanted;
    private readonly bool[] _isUneven;

    /// <summary>Where each row starts; one more than there are rows, so the last is the table's height.</summary>
    private readonly double[] _tops;

    /// <param name="columns">How many columns there are.</param>
    /// <param name="rows">How many rows there are, the header one of them.</param>
    /// <param name="measure">The sizes of the text.</param>
    public ReplyTableLayout(int columns, int rows, ICellMeasure measure)
    {
        _line = measure.Line();
        _wanted = new double[columns];
        _isUneven = new bool[columns];
        for (int column = 0; column < columns; column++)
        {
            Size text = measure.Column(column);
            _wanted[column] = Math.Ceiling(text.Width) + (2 * Metrics.ReplyTable.CellPaddingHorizontal);
            _isUneven[column] = text.Height > (rows * _line) + 1;
        }

        _tops = new double[rows + 1];
        Widths = _wanted;
    }

    /// <summary>The width the table was last laid out in; -1 before that.</summary>
    public double Room { get; private set; } = -1;

    public IReadOnlyList<double> Widths { get; private set; }

    public double Width { get; private set; }

    public double Height => _tops[^1];

    public int Rows => _tops.Length - 1;

    /// <summary>It is wider than its room, so it is scrolled sideways.</summary>
    public bool IsWide => Width > Room;

    public double TopOf(int row) => _tops[row];

    public double HeightOf(int row) => _tops[row + 1] - _tops[row];

    /// <summary>Lays the table out in <paramref name="room"/>. Only a column that is narrower than its text, or uneven, is measured again.</summary>
    public void Fit(double room, ICellMeasure measure)
    {
        if (room == Room)
        {
            return;
        }

        Room = room;
        Widths = Share(_wanted, room);
        Width = Widths.Sum();
        IReadOnlyList<double>[] heights =
        [
            .. Enumerable.Range(0, Widths.Count).Where(column => Widths[column] < _wanted[column] || _isUneven[column])
                .Select(column => measure.Heights(column, Widths[column] - (2 * Metrics.ReplyTable.CellPaddingHorizontal))),
        ];
        for (int row = 0; row < Rows; row++)
        {
            double height = heights.Aggregate(_line, (highest, column) => Math.Max(highest, column[row]));

            _tops[row + 1] = _tops[row] + Math.Ceiling(height) + (2 * Metrics.ReplyTable.CellPaddingVertical) + Metrics.ReplyTable.Line;
        }
    }

    /// <summary>The rows any part of which is between <paramref name="top"/> and <paramref name="bottom"/>; none when <c>Last</c> is below <c>First</c>.</summary>
    public (int First, int Last) RowsBetween(double top, double bottom)
    {
        if (bottom <= 0 || top >= Height || bottom <= top)
        {
            return (0, -1);
        }

        int first = Array.BinarySearch(_tops, Math.Max(0, top));
        first = first < 0 ? ~first - 1 : first;
        int last = Array.BinarySearch(_tops, Math.Min(Height, bottom));
        return (first, (last < 0 ? ~last : last) - 1);
    }

    /// <summary>
    /// The columns' widths in <paramref name="room"/>: a column that wants no more than an even share has what it wants, and the others share the rest evenly.
    /// None is given less than the smallest width unless it wants less, so a table of many columns is wider than its room.
    /// </summary>
    public static double[] Share(IReadOnlyList<double> wanted, double room)
    {
        double left = room;
        int sharing = wanted.Count;
        double share = double.PositiveInfinity;
        foreach (double width in wanted.Order())
        {
            if (width * sharing > left)
            {
                share = Math.Max(Metrics.ReplyTable.SmallestColumn, Math.Floor(left / sharing));
                break;
            }

            left -= width;
            sharing--;
        }

        return [.. wanted.Select(width => Math.Min(width, share))];
    }
}

/// <summary>
/// Measures a table's text. A thousand cells one by one, each on one line and then wrapped, hold the window up for half a second, so a
/// column is measured as one text.
/// </summary>
internal interface ICellMeasure
{
    /// <summary>The height of one line with every kind of text on it.</summary>
    double Line();

    /// <summary>The size of a column's cells, the header's too, each on a line of its own.</summary>
    Size Column(int column);

    /// <summary>The height of each of a column's cells at a width, the header's first.</summary>
    IReadOnlyList<double> Heights(int column, double width);
}
