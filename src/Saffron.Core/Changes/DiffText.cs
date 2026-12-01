using System.Text;

namespace Saffron.Core.Changes;

/// <summary>
/// Makes a diff's text and a file's path safe to draw (feature 0005, section 8.2, D-17): the diff is where the user judges
/// what an agent wrote, so nothing in it may hide, reorder or move text. A tab becomes spaces to the next multiple of
/// eight; every other control character, every direction mark and every zero-width character is drawn as U+FFFD; a line
/// over the bound is cut with an ellipsis.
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
        return (Safe(endedWithCarriageReturn ? text.AsSpan(0, text.Length - 1) : text, mostCharacters), endedWithCarriageReturn);
    }

    /// <summary>A path for display, from the bytes git printed: decoded as UTF-8, then as a line is, but nothing is dropped.</summary>
    public static string Path(ReadOnlySpan<byte> path, int mostCharacters) => Safe(Encoding.UTF8.GetString(path), mostCharacters);

    private static string Safe(ReadOnlySpan<char> text, int mostCharacters)
    {
        StringBuilder drawn = new(Math.Min(text.Length, mostCharacters) + 1);
        int column = 0;

        // A lone surrogate is enumerated as U+FFFD, which is what it is drawn as.
        foreach (Rune rune in text.EnumerateRunes())
        {
            if (rune.Value == Tab)
            {
                int spaces = TabWidth - (column % TabWidth);
                if (drawn.Length + spaces > mostCharacters)
                {
                    return drawn.Append(' ', mostCharacters - drawn.Length).Append(Ellipsis).ToString();
                }

                drawn.Append(' ', spaces);
                column += spaces;
                continue;
            }

            if (drawn.Length + rune.Utf16SequenceLength > mostCharacters)
            {
                return drawn.Append(Ellipsis).ToString();
            }

            drawn.Append(IsUnsafe(rune) ? new Rune(Replacement).ToString() : rune.ToString());
            column++;
        }

        return drawn.ToString();
    }

    /// <summary>C0 and C1 controls and DEL; the embedding, override and isolate marks; the zero-width characters and marks; the byte-order mark.</summary>
    private static bool IsUnsafe(Rune rune) => rune.Value switch
    {
        < 0x20 or (>= 0x7F and <= 0x9F) => true,
        >= 0x202A and <= 0x202E => true,
        >= 0x2066 and <= 0x2069 => true,
        >= 0x200B and <= 0x200F => true,
        0xFEFF => true,
        _ => false,
    };
}
