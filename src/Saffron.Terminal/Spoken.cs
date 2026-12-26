using System.Text;
using Saffron.Contracts.Shells;
using XTerm.Buffer;

namespace Saffron.Terminal;

/// <summary>Where a screen reader's last words ended.</summary>
internal sealed record SpokenPlace(long Layout, bool IsAlternate, long Line, int Column);

/// <summary>What a screen reader is given (feature 0045, AC-12): the screen, the caret, and what was printed between where the cursor was and where it is.</summary>
internal static class Spoken
{
    public static (ShellSpoken Spoken, SpokenPlace Place) Read(ShellScreen screen, SpokenPlace? last)
    {
        (string text, int caret) = screen.ReadScreen();
        (long line, int column) = screen.Cursor;
        SpokenPlace place = new(screen.Layout, screen.IsAlternate, line, column);
        (string printed, bool isCut) = last is not null && last.Layout == place.Layout && !place.IsAlternate ? Between(screen, last, place) : (string.Empty, false);
        return (new ShellSpoken(text, caret, printed, isCut), place);
    }

    private static (string Printed, bool IsCut) Between(ShellScreen screen, SpokenPlace from, SpokenPlace to)
    {
        // The cursor went back: a line was drawn again, which the screen's own text says.
        if ((to.Line, to.Column).CompareTo((from.Line, from.Column)) <= 0)
        {
            return (string.Empty, false);
        }

        // From the end back, no further than what is said.
        List<string> lines = [];
        int length = 0;
        long line = to.Line;
        for (; line >= from.Line && line >= screen.FirstLine && length <= ShellSpoken.MostPrinted; line--)
        {
            StringBuilder part = new();
            if (screen.LineAt(line) is BufferLine cells)
            {
                Rows.Append(part, cells, line == from.Line ? from.Column : 0, line == to.Line ? to.Column : screen.Size.Columns);
            }

            string text = part.ToString();
            text = line == to.Line ? text : screen.IsWrapped(line) ? text : text.TrimEnd(' ') + "\n";
            lines.Add(text);
            length += text.Length;
        }

        lines.Reverse();
        string printed = string.Concat(lines);
        bool isCut = line >= from.Line;
        if (printed.Length > ShellSpoken.MostPrinted)
        {
            int start = printed.Length - ShellSpoken.MostPrinted;
            start += char.IsLowSurrogate(printed[start]) ? 1 : 0;
            printed = printed[start..];
            isCut = true;
        }

        return (printed, isCut);
    }
}
