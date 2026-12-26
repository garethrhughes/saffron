using System.Globalization;
using System.Text;

namespace Saffron.UI.Controls;

/// <summary>
/// A text that is read to be judged, before it runs or leaves the machine: what draws as nothing, turns the text round or is piled up on one letter is drawn as its code, so that
/// all of it can be seen.
/// </summary>
public static class SeenText
{
    // Real letters have no more; a fifth would be drawn over the others.
    private const int MostMarks = 4;

    public static string Of(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        StringBuilder? seen = null;
        int at = 0, marks = 0;
        foreach (Rune rune in text.EnumerateRunes())
        {
            marks = IsMark(rune) ? marks + 1 : 0;
            if (marks > MostMarks || IsUnseen(rune, marks))
            {
                seen ??= new StringBuilder(text, 0, at, text.Length + 16);
                seen.Append(CultureInfo.InvariantCulture, $"\\u{{{rune.Value:X4}}}");
            }
            else
            {
                seen?.Append(rune);
            }

            at += rune.Utf16SequenceLength;
        }

        return seen?.ToString() ?? text;
    }

    private static bool IsMark(Rune rune) => Rune.GetUnicodeCategory(rune) is UnicodeCategory.NonSpacingMark or UnicodeCategory.EnclosingMark or UnicodeCategory.SpacingCombiningMark;

    private static bool IsUnseen(Rune rune, int marks) => rune.Value switch
    {
        '\n' or '\t' or ' ' => false,

        // Says that the sign before it is an emoji, or is none; anywhere else it is hidden.
        0xFE0E or 0xFE0F => marks != 1,

        // Marks and letters that draw nothing: the joiner of graphemes, the fillers of Hangul, the empty Braille pattern, and what chooses a variant.
        0x034F or 0x2800 or 0x115F or 0x1160 or 0x3164 or 0xFFA0 or 0x17B4 or 0x17B5 or (>= 0x180B and <= 0x180F) or (>= 0xFE00 and <= 0xFE0D) or (>= 0xE0000 and <= 0xE0FFF) => true,
        // Spaces that a shell doesn't split at, and what no font has.
        _ => Rune.GetUnicodeCategory(rune) is UnicodeCategory.SpaceSeparator or UnicodeCategory.OtherNotAssigned or UnicodeCategory.Control or UnicodeCategory.Format or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator or UnicodeCategory.PrivateUse,
    };
}
