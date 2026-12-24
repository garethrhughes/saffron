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
    /// The rule for the prose of a reply (feature 0041, AC-3a): controls, bidirectional controls, the characters that draw as
    /// nothing or only end a line, and those that can carry text no one sees (tags, the variation selectors' supplement) are drawn
    /// as U+FFFD, and so is a lone surrogate. Line feeds and tabs stay, and so do the joiners and selectors that emoji and some
    /// scripts need, and a soft hyphen, which says where a word may break. Where two texts must never look the same, use <see cref="Replace"/>.
    /// </summary>
    public static string ReplaceInProse(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        StringBuilder? drawn = null;
        for (int index = 0; index < text.Length; index++)
        {
            char c = text[index];
            bool pair = char.IsHighSurrogate(c) && index + 1 < text.Length && char.IsLowSurrogate(text[index + 1]);
            bool hidden = pair ? CarriesHiddenText(char.ConvertToUtf32(c, text[index + 1])) : IsHiddenInProse(c);
            if (hidden)
            {
                drawn ??= new StringBuilder(text, 0, index, text.Length);
                drawn.Append(Replacement);
            }
            else
            {
                drawn?.Append(c);
                if (pair)
                {
                    drawn?.Append(text[index + 1]);
                }
            }

            index += pair ? 1 : 0;
        }

        return drawn?.ToString() ?? text;
    }

    private static bool CarriesHiddenText(int value) => value is (>= 0xE0000 and <= 0xE007F) or (>= 0xE0100 and <= 0xE01EF);

    private static bool IsHiddenInProse(char c) => char.IsSurrogate(c) || (char.IsControl(c) && c is not ('\n' or '\t'))
        || c is (char)0x061C or (char)0x200B or (char)0x200E or (char)0x200F or (>= (char)0x2028 and <= (char)0x202E) or (>= (char)0x2060 and <= (char)0x2064)
            or (>= (char)0x2066 and <= (char)0x206F) or (char)0xFEFF or (>= (char)0xFFF9 and <= (char)0xFFFB);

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
