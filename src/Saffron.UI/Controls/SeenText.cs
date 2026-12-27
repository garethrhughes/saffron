using System.Buffers;
using System.Globalization;
using System.Text;
using Saffron.Contracts.Threads;

namespace Saffron.UI.Controls;

/// <summary>
/// A text that is read to be judged, before it runs or leaves the machine: what draws as nothing, turns the text round or is piled up on one letter is drawn as its code, so that
/// all of it can be seen.
/// </summary>
public static class SeenText
{
    // Real letters have no more; a fifth would be drawn over the others.
    private const int MostMarks = 4;

    public static string Of(string text) => Of(text, [], joinsLineEnds: false).Text;

    /// <summary>The same with each line end as a line feed, and the places of all the codes in it: those that were there, moved along with it, and those put in here.</summary>
    /// <param name="codes">In order. A place that holds no code is left out: it would colour what isn't one.</param>
    public static (string Text, IReadOnlyList<TextMark> Codes) Of(string text, IReadOnlyList<TextMark> codes) => Of(text, codes, joinsLineEnds: true);

    private static (string Text, IReadOnlyList<TextMark> Codes) Of(string text, IReadOnlyList<TextMark> codes, bool joinsLineEnds)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(codes);
        StringBuilder seen = new(text.Length + 16);
        List<TextMark> places = [];
        TextMark[] known = [.. codes.Where(code => IsCode(text, code))];
        int at = 0, marks = 0, next = 0;
        foreach (Rune rune in text.EnumerateRunes())
        {
            while (next < known.Length && known[next].Start + known[next].Length <= at)
            {
                next++;
            }

            bool isCode = next < known.Length && known[next].Start <= at;
            int from = seen.Length;
            marks = IsMark(rune) ? marks + 1 : 0;
            if (joinsLineEnds && IsLineEnd(rune))
            {
                // Two characters that are one line end are one line feed.
                if (rune.Value != '\n' || at == 0 || text[at - 1] != '\r')
                {
                    seen.Append('\n');
                }
            }
            else if (marks > MostMarks || IsUnseen(rune, marks))
            {
                isCode = true;
                seen.Append(CultureInfo.InvariantCulture, $"\\u{{{rune.Value:X4}}}");
            }
            else
            {
                seen.Append(rune);
            }

            if (isCode)
            {
                Add(from, seen.Length - from);
            }

            at += rune.Utf16SequenceLength;
        }

        return (seen.ToString(), places);

        void Add(int start, int length)
        {
            if (places.Count > 0 && places[^1] is var last && last.Start + last.Length == start)
            {
                places[^1] = last with { Length = last.Length + length };
            }
            else
            {
                places.Add(new TextMark(start, length));
            }
        }
    }

    // As string.ReplaceLineEndings has them.
    private static bool IsLineEnd(Rune rune) => rune.Value is '\n' or '\r' or '\f' or 0x85 or 0x2028 or 0x2029;

    private static bool IsCode(string text, TextMark code)
    {
        if (code.Start < 0 || code.Length < 5 || code.Start > text.Length - code.Length)
        {
            return false;
        }

        ReadOnlySpan<char> held = text.AsSpan(code.Start, code.Length);
        return held.StartsWith("\\u{", StringComparison.Ordinal) && held[^1] == '}' && !held[3..^1].ContainsAnyExcept(HexDigits);
    }

    private static readonly SearchValues<char> HexDigits = SearchValues.Create("0123456789ABCDEF");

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
