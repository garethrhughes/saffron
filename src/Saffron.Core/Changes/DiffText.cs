using System.Text;
using Saffron.Core.Text;

namespace Saffron.Core.Changes;

/// <summary>
/// Makes a diff's text and a file's path safe to draw (feature 0005, section 8.2, D-17): the diff is where the user judges
/// what an agent wrote, so nothing in it may hide, reorder or move text. A tab becomes spaces to the next multiple of
/// eight; every character that draws as nothing or moves other text is drawn as U+FFFD, by the rule the permission
/// card shares (<see cref="HiddenCharacters"/>, review R2: by Unicode category, not by a list of ranges); a line over the
/// bound is cut at its end with an ellipsis, and a path over it in its middle, so the file's name stays (infosec F-7).
/// </summary>
internal static class DiffText
{
    public const int TabWidth = 8;
    public const char Replacement = '\uFFFD';
    public const char Ellipsis = '\u2026';

    private const char CarriageReturn = '\r';
    private const char Tab = '\t';

    /// <summary>A line of a diff. <c>EndedWithCarriageReturn</c>: a carriage return at its end was dropped.</summary>
    public static (string Text, bool EndedWithCarriageReturn) Line(string text, int mostCharacters)
    {
        ArgumentNullException.ThrowIfNull(text);
        bool endedWithCarriageReturn = text.Length > 0 && text[^1] == CarriageReturn;
        return (Safe(endedWithCarriageReturn ? text.AsSpan(0, text.Length - 1) : text, mostCharacters, expandTabs: true), endedWithCarriageReturn);
    }

    /// <summary>
    /// A path for display, from the bytes git printed: decoded as UTF-8 and made safe as a line is, but nothing is
    /// dropped, a tab is one hidden character (a path has no columns), and a path over the bound keeps its start and
    /// its end around one ellipsis: the end is the file's name.
    /// </summary>
    public static string Path(ReadOnlySpan<byte> path, int mostCharacters)
    {
        string safe = Safe(Encoding.UTF8.GetString(path), int.MaxValue, expandTabs: false);
        if (safe.Length <= mostCharacters)
        {
            return safe;
        }

        int head = mostCharacters / 2;
        int tail = safe.Length - (mostCharacters - head);

        // Never half of a surrogate pair on either side of the cut.
        if (head > 0 && char.IsHighSurrogate(safe[head - 1]))
        {
            head--;
        }

        if (tail < safe.Length && char.IsLowSurrogate(safe[tail]))
        {
            tail++;
        }

        return string.Concat(safe.AsSpan(0, head), "\u2026", safe.AsSpan(tail));
    }

    private static string Safe(ReadOnlySpan<char> text, int mostCharacters, bool expandTabs)
    {
        StringBuilder drawn = new(Math.Min(text.Length, mostCharacters) + 1);
        int column = 0;
        bool hasBase = false;

        // A lone surrogate is enumerated as U+FFFD, which is what it is drawn as.
        foreach (Rune rune in text.EnumerateRunes())
        {
            if (expandTabs && rune.Value == Tab)
            {
                int spaces = TabWidth - (column % TabWidth);
                if (drawn.Length + spaces > mostCharacters)
                {
                    return drawn.Append(' ', mostCharacters - drawn.Length).Append(Ellipsis).ToString();
                }

                drawn.Append(' ', spaces);
                column += spaces;
                hasBase = false;
                continue;
            }

            if (drawn.Length + rune.Utf16SequenceLength > mostCharacters)
            {
                return drawn.Append(Ellipsis).ToString();
            }

            bool hidden = HiddenCharacters.IsHidden(rune, hasBase);
            drawn.Append(hidden ? new Rune(Replacement).ToString() : rune.ToString());
            hasBase = !hidden && !Rune.IsWhiteSpace(rune);
            column++;
        }

        return drawn.ToString();
    }
}
