using System.Globalization;

namespace Saffron.UI.Selecting;

/// <summary>What stays of a line that is cut.</summary>
internal enum LineKeeps
{
    Start,
    End,

    /// <summary>Its beginning and its end, as much of each: a branch, a path.</summary>
    Both,
}

/// <summary>
/// Cuts a line to its room with "…" in place of the rest, between whole letters, by reckoning alone (feature 0048, AC-18): a label would cut as well, but only a label knows
/// where, and what is copied is what is drawn.
/// </summary>
internal static class LineCut
{
    public const string Mark = "…";

    /// <summary>How wide one letter is: one that looks like one, with its accents.</summary>
    public delegate double WidthOf(ReadOnlySpan<char> letter);

    /// <param name="room">In what <paramref name="widthOf"/> counts; none is known yet when it isn't more than nothing, and then all of the text stays.</param>
    public static string To(string text, double room, WidthOf widthOf, LineKeeps keeps)
    {
        if (room <= 0)
        {
            return text;
        }

        int[] starts = StringInfo.ParseCombiningCharacters(text);
        double[] widths = new double[starts.Length];
        double all = 0;
        for (int index = 0; index < starts.Length; index++)
        {
            all += widths[index] = widthOf(text.AsSpan(starts[index], (index + 1 < starts.Length ? starts[index + 1] : text.Length) - starts[index]));
        }

        if (all <= room)
        {
            return text;
        }

        double left = room - widthOf(Mark);
        (int first, int last) = (0, starts.Length);
        double before = keeps == LineKeeps.End ? 0 : keeps == LineKeeps.Both ? left / 2 : left;
        for (; first < starts.Length && widths[first] <= before; first++)
        {
            (before, left) = (before - widths[first], left - widths[first]);
        }

        for (; keeps != LineKeeps.Start && last > first && widths[last - 1] <= left; last--)
        {
            left -= widths[last - 1];
        }

        return text[..(first < starts.Length ? starts[first] : text.Length)] + Mark + (last < starts.Length ? text[starts[last]..] : string.Empty);
    }
}
