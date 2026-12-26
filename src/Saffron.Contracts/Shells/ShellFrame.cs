using System.Collections.Immutable;

namespace Saffron.Contracts.Shells;

/// <summary>
/// A shell's screen at one moment, whole and never changed afterwards (feature 0045, AC-7): safe to draw from any thread with no lock. It has the rows in view and no more; the scrollback stays
/// in the engine. A line is named by its number, which stays the same as lines are added and let go, for as long as <see cref="Layout"/> is the same.
/// </summary>
/// <param name="Layout">Goes up when lines are numbered anew: a resize, a full-screen program's screen shown or left, the terminal reset. Not when the scrollback alone is cleared: the lines that stay keep their numbers.</param>
/// <param name="FirstLine">The oldest line kept.</param>
/// <param name="TopLine">The line in the first row.</param>
/// <param name="EndLine">One past the newest line. With <see cref="FirstLine"/> and <see cref="TopLine"/> it is all a scroll bar needs.</param>
/// <param name="Rows">Exactly <c>Size.Rows</c> of them.</param>
/// <param name="Cursor">Null when it is hidden or out of view.</param>
/// <param name="Selection">Null when there is none. The engine lets it go when the text it covers changes or goes (its lines scrolling away is no change).</param>
public sealed record ShellFrame(
    ShellSize Size, long Layout, long FirstLine, long TopLine, long EndLine, ImmutableArray<ShellRow> Rows, ShellCursor? Cursor, ShellSelection? Selection)
{
    /// <summary>A full-screen program's own screen, which has no scrollback.</summary>
    public bool IsAlternate { get; init; }

    public ShellMouseReports Mouse { get; init; }

    /// <summary>The view is at the end and follows new output.</summary>
    public bool IsAtEnd => TopLine + Size.Rows >= EndLine;

    /// <summary>
    /// Whether <paramref name="row"/> has to be drawn again after <paramref name="drawn"/>, the frame drawn last, however many were missed between: its cells or its selected part differ.
    /// The cursor is the view's to compare, and a change of theme draws every row.
    /// </summary>
    public bool IsRowChanged(ShellFrame? drawn, int row) =>
        drawn is null || drawn.Size != Size || !ReferenceEquals(drawn.Rows[row], Rows[row]) || drawn.SelectedCells(row) != SelectedCells(row);

    /// <summary>The cells of <paramref name="row"/> that are selected, <c>From</c> to before <c>To</c>; null when none are.</summary>
    public (int From, int To)? SelectedCells(int row)
    {
        long line = TopLine + row;
        if (Selection is not { } selected || line < selected.Start.Line || line > selected.End.Line)
        {
            return null;
        }

        int from = line == selected.Start.Line ? Math.Clamp(selected.Start.Column, 0, Size.Columns) : 0;
        int to = line == selected.End.Line ? Math.Clamp(selected.End.Column, 0, Size.Columns) : Size.Columns;
        return from < to ? (from, to) : null;
    }

    /// <summary>The place at an edge between two cells of a row in view, for a selection.</summary>
    public ShellPoint PointAt(int column, int row) => new(Layout, TopLine + row, column);

    /// <summary>Its size alone: a log or an exception must never hold what is on the screen.</summary>
    public override string ToString() => $"ShellFrame {Size.Columns}x{Size.Rows}";
}

/// <summary>
/// One row, never changed once made: a row that is the same object as before looks the same, so what a view made to draw it can be kept with it. Rows that move as the screen scrolls stay the same objects.
/// </summary>
/// <param name="Runs">From left to right, never overlapping. Cells under no run are blank, on the screen's own background.</param>
/// <param name="IsWrapped">The line goes on in the next row: the terminal broke it, not the program.</param>
public sealed class ShellRow(ImmutableArray<ShellRun> runs, bool isWrapped = false)
{
    public static ShellRow Blank { get; } = new([]);

    public ImmutableArray<ShellRun> Runs { get; } = runs;

    public bool IsWrapped { get; } = isWrapped;
}

/// <summary>
/// Cells beside each other with one look. Its text is either printable ASCII, one character a cell, or one character that isn't (with its marks, or an emoji of several), alone in its run in 1 or 2 cells: a font may
/// have another width for it than the grid, and text written from right to left must not move its neighbours.
/// Nothing hidden is in it: concealed cells are spaces here, and control, format and bidirectional characters are left out.
/// </summary>
/// <param name="Column">Its first cell, from 0.</param>
/// <param name="Cells">How many cells it covers.</param>
public readonly record struct ShellRun(int Column, int Cells, string Text, ShellStyle Style)
{
    /// <summary>Its type alone: a log or an exception must never hold the text.</summary>
    public override string ToString() => nameof(ShellRun);
}

[Flags]
public enum ShellMarks
{
    None = 0,
    Bold = 1,
    Dim = 2,
    Italic = 4,
    Strikethrough = 8,
    Overline = 16,
    Blink = 32,
}

public enum ShellUnderline { None, Straight, Doubled, Curly, Dotted, Dashed }

/// <summary>A run's look, ready to draw: colours swapped by the program (inverse) and bold's bright colours are already worked out.</summary>
/// <param name="UnderlineColour">Null: as <paramref name="Foreground"/>.</param>
public readonly record struct ShellStyle(
    ShellColour Foreground, ShellColour Background, ShellMarks Marks = ShellMarks.None, ShellUnderline Underline = ShellUnderline.None, ShellColour? UnderlineColour = null)
{
    public static ShellStyle Plain { get; } = new(ShellColour.Foreground, ShellColour.Background);
}

public enum ShellColourKind
{
    /// <summary>The theme's text colour in a terminal, on whichever side it is used.</summary>
    Foreground,

    /// <summary>The theme's terminal background, on whichever side it is used.</summary>
    Background,

    /// <summary>One of the 16, <see cref="ShellColour.Value"/> 0 to 15: a colour role of the theme's (AC-9).</summary>
    Sixteen,

    /// <summary>The program's own, <see cref="ShellColour.Value"/> as <c>0xRRGGBB</c>: true colour, or one of the 256 past the first 16.</summary>
    Exact,
}

public readonly record struct ShellColour(ShellColourKind Kind, int Value)
{
    public static ShellColour Foreground { get; } = new(ShellColourKind.Foreground, 0);

    public static ShellColour Background { get; } = new(ShellColourKind.Background, 0);

    public static ShellColour Sixteen(int index) => new(ShellColourKind.Sixteen, index);

    public static ShellColour Exact(int rgb) => new(ShellColourKind.Exact, rgb);
}

public enum ShellCursorShape { Block, Underline, Bar }

/// <param name="Row">Of the frame, from 0.</param>
/// <param name="Cells">2 on a wide character, else 1.</param>
/// <param name="Blinks">The program asked for it. Whether it does is also the system's setting for blinking.</param>
public readonly record struct ShellCursor(int Column, int Row, int Cells, ShellCursorShape Shape, bool Blinks);

/// <summary>What the running program wants of the mouse. With any but <see cref="None"/>, a press goes to it unless Shift is held.</summary>
public enum ShellMouseReports
{
    None,

    /// <summary>Presses and releases.</summary>
    Presses,

    /// <summary>And moves while a button is held.</summary>
    Drags,

    /// <summary>And every move.</summary>
    Moves,
}

/// <summary>An edge between two cells: <paramref name="Column"/> 0 is before the first, and the row's width is after the last.</summary>
/// <param name="Layout">The <see cref="ShellFrame.Layout"/> the line's number belongs to; a point of one that is over is ignored.</param>
public readonly record struct ShellPoint(long Layout, long Line, int Column);

/// <summary>What a selection grows by: one press, two, three.</summary>
public enum ShellSelectionUnit { Character, Word, Line }

/// <param name="Id">Another for each selection with other text, so that what is copied or attached is what was drawn (<see cref="IShellScreens.ReadSelectionAsync"/>).</param>
/// <param name="Start">Before or at <paramref name="End"/>, whichever way it was drawn.</param>
/// <param name="End">After the last cell.</param>
public sealed record ShellSelection(long Id, ShellPoint Start, ShellPoint End);
