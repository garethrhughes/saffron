using System.Globalization;
using System.Text;

namespace Saffron.Core.Text;

/// <summary>
/// The one rule for a character that draws as nothing, or changes how its neighbours draw (feature 0003, section 6.2;
/// feature 0005, section 8.2; corrections-log rows 18 and 19). Decided by Unicode category, walking code points, never
/// by a list of named dangers: the permission card and the diff are where the user judges what an agent wrote, and two
/// different texts must never look the same there. The card draws such a character as an escape and the diff as U+FFFD;
/// which is theirs to say, what is hidden is said here once.
/// </summary>
internal static class HiddenCharacters
{
    /// <summary>U+FFFD, what <see cref="Replace"/> draws a hidden character as.</summary>
    public const char Replacement = (char)0xFFFD;

    private const int TextVariation = 0xFE0E;
    private const int EmojiVariation = 0xFE0F;

    /// <summary>
    /// <paramref name="text"/> with each hidden character drawn as U+FFFD, walking code points (a character outside the
    /// basic plane is one, and a lone surrogate is U+FFFD already). A variation selector straight after an emoji is kept:
    /// it only picks how the emoji draws. For a name or a value an agent or an imported folder chose (infosec L-4 and L-5
    /// of the 2026-12-07 answers); the diff keeps its own walk (<c>DiffText</c>), which also expands tabs and cuts.
    /// </summary>
    /// <param name="keepLineBreaksAndTabs">A line feed and a tab are the caller's to draw: a returned text keeps its lines.</param>
    public static string Replace(string text, bool keepLineBreaksAndTabs = false)
    {
        ArgumentNullException.ThrowIfNull(text);
        StringBuilder drawn = new(text.Length);
        bool hasBase = false;
        bool afterEmoji = false;
        foreach (Rune rune in text.EnumerateRunes())
        {
            bool kept = keepLineBreaksAndTabs && rune.Value is '\n' or '\t';
            bool hidden = !kept && IsHidden(rune, hasBase) && !(afterEmoji && rune.Value is TextVariation or EmojiVariation);
            drawn.Append(hidden ? Replacement.ToString() : rune.ToString());
            hasBase = !hidden && !Rune.IsWhiteSpace(rune);
            afterEmoji = !hidden && Rune.GetUnicodeCategory(rune) == UnicodeCategory.OtherSymbol;
        }

        return drawn.ToString();
    }

    /// <summary>
    /// Whether <paramref name="rune"/> would draw as nothing or move other text. Every control (a tab and a line end
    /// too: the caller that draws them says so itself), every format character, the line and paragraph separators,
    /// private-use and unassigned code points, the code points Unicode calls default-ignorable whose category is a
    /// letter or a mark (<see cref="IsIgnorableByItself"/>), and a combining mark with nothing before it to sit on.
    /// A lone surrogate never reaches here as a rune: the caller's decoding meets it first.
    /// </summary>
    /// <param name="hasBase">The character before it is one a combining mark can sit on: not white space, and not itself hidden.</param>
    public static bool IsHidden(Rune rune, bool hasBase)
    {
        switch (Rune.GetUnicodeCategory(rune))
        {
            case UnicodeCategory.Control:
            case UnicodeCategory.Format:
            case UnicodeCategory.LineSeparator:
            case UnicodeCategory.ParagraphSeparator:
            case UnicodeCategory.Surrogate:
            case UnicodeCategory.PrivateUse:
            case UnicodeCategory.OtherNotAssigned:
                return true;
            case UnicodeCategory.NonSpacingMark:
            case UnicodeCategory.EnclosingMark:
                return !hasBase || IsIgnorableByItself(rune.Value);
            default:
                return IsIgnorableByItself(rune.Value);
        }
    }

    /// <summary>
    /// Drawn as nothing though the category is a letter, a mark or a symbol: the combining grapheme joiner, the Hangul
    /// fillers, the Khmer inherent vowels, the Mongolian free variation selectors and vowel separator, the variation
    /// selectors and their supplement, the whole tag block, the braille blank and the object replacement character.
    /// </summary>
    private static bool IsIgnorableByItself(int value) => value
        is 0x034F or 0x115F or 0x1160 or 0x17B4 or 0x17B5 or 0x3164 or 0xFFA0 or 0x2800 or 0xFFFC
        or (>= 0x180B and <= 0x180F)
        or (>= 0xFE00 and <= 0xFE0F)
        or (>= 0xE0000 and <= 0xE0FFF);
}
