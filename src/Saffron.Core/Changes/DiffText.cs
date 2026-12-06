using System.Globalization;
using System.Text;
using Saffron.Contracts.Changes;
using Saffron.Core.Text;

namespace Saffron.Core.Changes;

/// <summary>
/// Makes a diff's text and a file's path safe to draw (feature 0005, section 8.2, D-17): the diff is where the user judges
/// what an agent wrote, so nothing in it may hide, reorder or move text. A tab becomes spaces to the next multiple of
/// four (DQ-74); every character that draws as nothing or moves other text is drawn as U+FFFD, by the rule the permission
/// card shares (<see cref="HiddenCharacters"/>, review R2: by Unicode category, not by a list of ranges), and a line
/// says which code point each one was, so the panel can show it (DQ-74). A variation selector straight after an emoji
/// is left as it is: it only picks how the emoji draws. A line over the bound is cut at its end with an ellipsis, and a
/// path over it in its middle, so the file's name stays (infosec F-7).
/// </summary>
internal static class DiffText
{
    public const int TabWidth = 4;
    public const char Replacement = '\uFFFD';
    public const char Ellipsis = '\u2026';

    private const char CarriageReturn = '\r';
    private const char Tab = '\t';

    /// <summary>
    /// A line of a diff. <c>EndedWithCarriageReturn</c>: a carriage return at its end was dropped. <c>Hidden</c>: each
    /// U+FFFD that stands for a hidden character, with the character, in order.
    /// </summary>
    public static (string Text, bool EndedWithCarriageReturn, IReadOnlyList<HiddenCharacter> Hidden) Line(string text, int mostCharacters)
    {
        ArgumentNullException.ThrowIfNull(text);
        bool endedWithCarriageReturn = text.Length > 0 && text[^1] == CarriageReturn;
        List<HiddenCharacter> hidden = [];
        string drawn = Safe(endedWithCarriageReturn ? text.AsSpan(0, text.Length - 1) : text, mostCharacters, expandTabs: true, hidden);
        return (drawn, endedWithCarriageReturn, hidden);
    }

    /// <summary>
    /// A path for display, from the bytes git printed: decoded as UTF-8 and made safe as a line is, but nothing is
    /// dropped, a tab is one hidden character (a path has no columns), and a path over the bound keeps its start and
    /// its end around one ellipsis: the end is the file's name.
    /// </summary>
    public static string Path(ReadOnlySpan<byte> path, int mostCharacters)
    {
        string safe = Safe(Encoding.UTF8.GetString(path), int.MaxValue, expandTabs: false, hidden: null);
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

    private static string Safe(ReadOnlySpan<char> text, int mostCharacters, bool expandTabs, List<HiddenCharacter>? hidden)
    {
        StringBuilder drawn = new(Math.Min(text.Length, mostCharacters) + 1);
        int column = 0;
        bool hasBase = false;
        bool afterEmoji = false;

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
                afterEmoji = false;
                continue;
            }

            if (drawn.Length + rune.Utf16SequenceLength > mostCharacters)
            {
                return drawn.Append(Ellipsis).ToString();
            }

            bool isHidden = HiddenCharacters.IsHidden(rune, hasBase) && !(afterEmoji && IsEmojiVariation(rune.Value));
            if (isHidden)
            {
                hidden?.Add(new HiddenCharacter(drawn.Length, rune.Value));
            }

            drawn.Append(isHidden ? new Rune(Replacement).ToString() : rune.ToString());
            hasBase = !isHidden && !Rune.IsWhiteSpace(rune);
            afterEmoji = !isHidden && Rune.GetUnicodeCategory(rune) == UnicodeCategory.OtherSymbol;
            column++;
        }

        return drawn.ToString();
    }

    /// <summary>VS15 and VS16: text or emoji presentation, which is all they change.</summary>
    private static bool IsEmojiVariation(int value) => value is 0xFE0E or 0xFE0F;
}
