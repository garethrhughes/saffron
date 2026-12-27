using Microsoft.Maui.Graphics;
using Saffron.Contracts.Shells;
using Saffron.UI.Design;

namespace Saffron.UI.Terminal;

/// <summary>
/// Where the cells of a shell are in its view (WsTerminal: Geist Mono 12 at 1.7, 10 by 16 of space round the text). A row begins on a whole pixel, so rows are 20 or 21 high in turn: a row's
/// colour meets the next one's, and GTK repaints a row that moves right (its gap 31 is with parts of a pixel).
/// </summary>
public static class ShellGrid
{
    // What rounding may take from a width that is exactly some cells.
    private const double Slack = 0.001;

    public static double ColumnWidth => CommandOutput.ColumnWidth;

    /// <summary>The top of <paramref name="row"/>, from the first row's.</summary>
    public static double RowTop(int row) => Math.Round(row * Metrics.Terminal.LineHeight, MidpointRounding.AwayFromZero);

    /// <summary>The cells a view of this size has room for, within what a shell can be.</summary>
    public static ShellSize SizeIn(double width, double height)
    {
        double around = IsLow(height) ? Metrics.Terminal.LowTextTop : Metrics.Terminal.TextPadding.VerticalThickness;
        int columns = (int)(((width - Metrics.Terminal.TextPadding.HorizontalThickness) / ColumnWidth) + Slack);
        int rows = (int)(((height - around) / Metrics.Terminal.LineHeight) + Slack);
        return new ShellSize(Math.Clamp(columns, ShellLimits.LeastColumns, ShellLimits.MostColumns), Math.Clamp(rows, 1, ShellLimits.MostRows));
    }

    /// <summary>The space over the first row in a view of this height. In the lowest drawer there is less of it, and none under the text, so that two whole lines fit (TerminalDrawer, "At its lowest").</summary>
    public static double TopIn(double height) => IsLow(height) ? Metrics.Terminal.LowTextTop : Metrics.Terminal.TextPadding.Top;

    private static bool IsLow(double height) => height - Metrics.Terminal.TextPadding.VerticalThickness + Slack < 2 * Metrics.Terminal.LineHeight;

    /// <summary>The cell under a point of the view; the nearest one for a point outside the text.</summary>
    /// <param name="height">The view's.</param>
    public static (int Column, int Row) CellAt(double x, double y, ShellSize size, double height) =>
        (Math.Clamp((int)Math.Floor(Along(x)), 0, size.Columns - 1), Math.Clamp(RowAt(y, height), 0, size.Rows - 1));

    /// <summary>The edge between two cells nearest to a point: a character is taken once the pointer is past its middle.</summary>
    public static int EdgeAt(double x, ShellSize size) => Math.Clamp((int)Math.Round(Along(x), MidpointRounding.AwayFromZero), 0, size.Columns);

    /// <summary>How many rows a point is above the first row (negative) or under the last (positive); 0 beside the text.</summary>
    public static int RowsPast(double y, ShellSize size, double height)
    {
        int row = RowAt(y, height);
        return row < 0 ? row : Math.Max(0, row - size.Rows + 1);
    }

    private static double Along(double x) => (x - Metrics.Terminal.TextPadding.Left) / ColumnWidth;

    private static int RowAt(double y, double height)
    {
        double down = y - TopIn(height);
        int row = (int)Math.Floor(down / Metrics.Terminal.LineHeight);

        // A row's top is rounded, so the pixel at an edge can be the neighbour's.
        return down < RowTop(row) ? row - 1 : down >= RowTop(row + 1) ? row + 1 : row;
    }
}

/// <summary>The scroll bar's thumb: in the space to the right of the text, over no cell, while there are lines above the screen.</summary>
public static class ShellScrollBar
{
    /// <summary>The thumb's place in a view of this size, or null when there is nothing to scroll.</summary>
    public static Rect? Thumb(ShellFrame frame, double width, double height)
    {
        ArgumentNullException.ThrowIfNull(frame);
        long lines = frame.EndLine - frame.FirstLine;
        if (lines <= frame.Size.Rows || height <= Metrics.Terminal.ShellThumbLeast)
        {
            return null;
        }

        double length = Math.Max(Metrics.Terminal.ShellThumbLeast, Math.Round(height * frame.Size.Rows / lines));
        double top = Math.Round((height - length) * Math.Clamp((double)(frame.TopLine - frame.FirstLine) / (lines - frame.Size.Rows), 0, 1));
        return new Rect(width - Metrics.Terminal.ShellThumbMargin - Metrics.Composer.ScrollBarWidth, top, Metrics.Composer.ScrollBarWidth, length);
    }

    /// <summary>A point in the strip the bar is in.</summary>
    public static bool IsOn(double x, double width) => x >= width - Metrics.Terminal.TextPadding.Right;

    /// <summary>The line at the top of the view with the thumb's top at <paramref name="top"/>.</summary>
    public static long LineAt(ShellFrame frame, double top, double thumbLength, double height)
    {
        ArgumentNullException.ThrowIfNull(frame);
        double room = height - thumbLength;
        double part = room <= 0 ? 0 : Math.Clamp(top / room, 0, 1);
        return frame.FirstLine + (long)Math.Round(part * (frame.EndLine - frame.FirstLine - frame.Size.Rows));
    }
}
