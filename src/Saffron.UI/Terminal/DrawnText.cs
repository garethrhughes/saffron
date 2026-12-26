using System.Text;
using Saffron.Contracts.Threads;

namespace Saffron.UI.Terminal;

/// <summary>
/// A printed line as it is drawn, and how wide that is, in columns of the code font. A tab is drawn as spaces to its stop, so that its width is known; what is
/// copied and sent is the line itself. A width is never less than what is drawn: the end of a line that is wider than was counted would be out of
/// reach with nothing to say so (infosec over feature 0044, M-1).
/// </summary>
public static class DrawnText
{
    private const int TabStop = 8;

    // The widest signs of fonts that stand in for the code font, measured in columns and rounded up.
    private const int Emoji = 2;
    private const int Symbol = 3;
    private const int Unknown = 4;
    private const int Cuneiform = 8;
    private const int LongDash = 6;
    private const int Ligature = 13;

    /// <summary>How many columns <paramref name="text"/> takes at most: exact for what the code font has, and too many for the rest.</summary>
    public static int Columns(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        int columns = 0;
        foreach (char character in text)
        {
            columns += character == '\t' ? TabStop - (columns % TabStop) : Width(character);
        }

        return columns;
    }

    /// <summary>The line with each tab as spaces to its stop, and its colours where its text went.</summary>
    public static StyledLine Of(StyledLine line)
    {
        if (!line.Text.Contains('\t', StringComparison.Ordinal))
        {
            return line;
        }

        StringBuilder drawn = new();
        int[] places = new int[line.Text.Length + 1];
        int columns = 0;
        for (int index = 0; index < line.Text.Length; index++)
        {
            char character = line.Text[index];
            places[index] = drawn.Length;
            int width = character == '\t' ? TabStop - (columns % TabStop) : Width(character);
            columns += width;
            _ = character == '\t' ? drawn.Append(' ', width) : drawn.Append(character);
        }

        places[^1] = drawn.Length;
        return new StyledLine(drawn.ToString(), [.. line.Runs.Select(run => run with { Start = places[run.Start], Length = places[run.Start + run.Length] - places[run.Start] })]);
    }

    private static int Width(char character) => character switch
    {
        // Geist Mono lacks these two of the next arm's.
        '\u0149' or '\u2015' => 2,

        // In Geist Mono: Latin, Cyrillic, punctuation, arrows, and what boxes and bars are drawn with.
        < '\u0180' or (>= '\u0400' and <= '\u045F') or (>= '\u1EA0' and <= '\u1EF9') or (>= '\u2010' and <= '\u2027') or '\u20AC'
            or (>= '\u2190' and <= '\u2199') or (>= '\u2500' and <= '\u259F') => 1,

        // Chinese, Japanese and Korean.
        (>= '\u1100' and <= '\u115F') or (>= '\u2E80' and <= '\u2FFF') or (>= '\u3040' and <= '\uA4CF') or (>= '\uAC00' and <= '\uD7A3') or (>= '\uF900' and <= '\uFAFF')
            or (>= '\uFE30' and <= '\uFE6F') or (>= '\uFF00' and <= '\uFF60') or (>= '\uFFE0' and <= '\uFFE6') => 2,

        // The first half of a character outside the first plane has its width, less one for the second: an emoji, cuneiform, any other.
        >= '\uD83C' and <= '\uD83E' => Emoji,
        '\uD808' or '\uD809' => Cuneiform,
        >= '\uD800' and <= '\uDBFF' => Unknown,
        >= '\uDC00' and <= '\uDFFF' => 1,

        >= '\uFDF0' and <= '\uFDFF' => Ligature,
        (>= '\u2000' and <= '\u2BFF') or (>= '\u3000' and <= '\u303F') => Symbol,
        '\u2E3A' or '\u2E3B' => LongDash,
        _ => Unknown,
    };
}
