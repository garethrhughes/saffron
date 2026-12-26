using Saffron.Contracts.Shells;

namespace Saffron.Platform.Linux.Terminal;

/// <summary>The colours a shell is drawn in, each <c>0xRRGGBB</c>, from the UI's roles; the head hands them over, as this project never sees them.</summary>
/// <param name="Inks">The 16 as inks.</param>
/// <param name="Grounds">The 16 as grounds.</param>
public sealed record TerminalLook(IReadOnlyList<int> Inks, IReadOnlyList<int> Grounds, int Foreground, int Background, int Cursor, int Selection, int SelectedText, int ScrollThumb)
{
    // Large enough to make out a letter; a program's own two colours are left as it asked.
    private const double LeastContrast = 3;
    private const double DimInk = 0.6;

    /// <summary>The ground of a style, or null where the terminal's own shows.</summary>
    public int? GroundOf(ShellStyle style) => style.Background.Kind switch
    {
        ShellColourKind.Background => null,
        ShellColourKind.Foreground => Foreground,
        ShellColourKind.Sixteen => Grounds[style.Background.Value],
        _ => style.Background.Value,
    };

    /// <summary>
    /// The ink of a style. A role's colour is chosen for the terminal's ground: on another, where it could not be read, it is the plain ink or the terminal's ground, whichever stands out more.
    /// </summary>
    public int InkOf(ShellStyle style, bool isSelected = false)
    {
        int ground = isSelected ? Selection : GroundOf(style) ?? Background;
        int ink = Of(style.Foreground, Background);
        if (style.Foreground.Kind != ShellColourKind.Exact && ground != Background && Contrast(ink, ground) < LeastContrast)
        {
            ink = isSelected ? SelectedText : Contrast(Foreground, ground) >= Contrast(Background, ground) ? Foreground : Background;
        }

        return style.Marks.HasFlag(ShellMarks.Dim) ? Blend(ink, ground, DimInk) : ink;
    }

    /// <summary>The colour of a style's underline, on the ink's side when the program named none.</summary>
    public int UnderlineOf(ShellStyle style, int ink) => style.UnderlineColour is { } colour ? Of(colour, Background) : ink;

    private int Of(ShellColour colour, int background) => colour.Kind switch
    {
        ShellColourKind.Foreground => Foreground,
        ShellColourKind.Background => background,
        ShellColourKind.Sixteen => Inks[colour.Value],
        _ => colour.Value,
    };

    internal static int Blend(int over, int under, double part)
    {
        return (Channel(16) << 16) | (Channel(8) << 8) | Channel(0);

        int Channel(int shift) => (int)Math.Round((((over >> shift) & 255) * part) + (((under >> shift) & 255) * (1 - part)));
    }

    internal static double Contrast(int one, int other)
    {
        double a = Luminance(one), b = Luminance(other);
        return (Math.Max(a, b) + 0.05) / (Math.Min(a, b) + 0.05);
    }

    // WCAG 2's relative luminance.
    private static double Luminance(int rgb) => (0.2126 * Linear(rgb >> 16)) + (0.7152 * Linear(rgb >> 8)) + (0.0722 * Linear(rgb));

    private static double Linear(int channel)
    {
        double part = (channel & 255) / 255.0;
        return part <= 0.04045 ? part / 12.92 : Math.Pow((part + 0.055) / 1.055, 2.4);
    }
}

/// <summary>The sizes a shell is drawn in, from the UI's own.</summary>
/// <param name="Left">Where the first cell begins, from the view's edge.</param>
/// <param name="RowTop">The top of a row from the first row's; a whole pixel.</param>
/// <param name="CursorWidth">Of one cell's; one of two is a cell wider.</param>
/// <param name="CursorLine">The thickness of a cursor that is a line.</param>
/// <param name="CursorRing">The thickness of one that hasn't the keys.</param>
/// <param name="Line">The thickness of an underline.</param>
public sealed record TerminalMetrics(
    string FontFamily, double FontSize, double Left, double Top, double ColumnWidth, double LineHeight, Func<int, double> RowTop,
    double CursorWidth, double CursorHeight, double CursorLine, double CursorRing, double Line, double ThumbRadius)
{
    // Geist Mono's, per em (its hhea table): the frame's text is a box of this height in the middle of its row.
    private const double Ascent = 1.005;
    private const double Descent = 0.295;

    /// <summary>From the top of a row to the text's baseline, on a whole pixel.</summary>
    public double Baseline => Math.Round(((LineHeight - ((Ascent + Descent) * FontSize)) / 2) + (Ascent * FontSize));

    /// <summary>From the top of a row to the cursor's, whose foot is the text's box's (the frame's <c>vertical-align: text-bottom</c>).</summary>
    public double CursorTop => Math.Round(((LineHeight + ((Ascent + Descent) * FontSize)) / 2) - CursorHeight);

    /// <summary>A cell's left edge from the first cell's, on a whole pixel, so that colours beside each other meet.</summary>
    public double Edge(int column) => Math.Round(column * ColumnWidth);
}
