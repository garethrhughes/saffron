using System.Globalization;
using System.Text;

namespace Saffron.UI.Selecting;

/// <summary>
/// Cuts a line in Geist Mono to the characters it has room for, with "…" in place of the rest (feature 0048, AC-4). A label would cut it as well, but only a label knows
/// where: this is done by reckoning alone, so that a call without a view gives the same string as one that is drawn, and a letter of the string is a letter on the screen.
/// </summary>
internal static class DrawnCells
{
    public const string Cut = "…";

    // How wide a character is when another font draws it, in Geist Mono's own: more than it is, never less, or the label would cut again.
    private const double Wide = 2.25;
    private const double OfAnotherFont = 1.5;

    /// <summary>The text, or its beginning and "…".</summary>
    public static string CutEnd(string text, double cells) => CutTo(text, cells, keepsEnd: false);

    /// <summary>The text, or "…" and its end: a file's name says more than its first folder.</summary>
    public static string CutStart(string text, double cells) => CutTo(text, cells, keepsEnd: true);

    private static string CutTo(string text, double cells, bool keepsEnd)
    {
        // Not known yet; or plain letters, as nearly all are.
        if (cells <= 0 || (text.Length <= cells && Ascii.IsValid(text)))
        {
            return text;
        }

        int[] starts = StringInfo.ParseCombiningCharacters(text);
        double sum = 0;
        int kept = 0;
        int fits = 0;
        for (int index = 0; index < starts.Length; index++)
        {
            int at = keepsEnd ? starts.Length - 1 - index : index;
            int end = at + 1 < starts.Length ? starts[at + 1] : text.Length;
            sum += CellsOf(text.AsSpan(starts[at], end - starts[at]));
            if (sum > cells)
            {
                return keepsEnd ? Cut + (fits == 0 ? string.Empty : text[starts[^fits]..]) : text[..(fits < starts.Length ? starts[fits] : text.Length)] + Cut;
            }

            kept++;
            fits = sum <= cells - 1 ? kept : fits;
        }

        return text;
    }

    private static double CellsOf(ReadOnlySpan<char> letter)
    {
        _ = Rune.DecodeFromUtf16(letter, out Rune rune, out _);
        return rune.Value switch
        {
            // What Geist Mono has: Latin with its marks, and general signs.
            < 0x250 or (>= 0x2000 and < 0x2600) => letter.Length > 1 && letter.Contains('\uFE0F') ? Wide : 1,
            (>= 0x1100 and < 0x1200) or (>= 0x2600 and < 0x27C0) or (>= 0x2E80 and < 0xA4D0) or (>= 0xAC00 and < 0xD7B0) or (>= 0xF900 and < 0xFB00) or (>= 0xFE30 and < 0xFE70) or (>= 0xFF00 and < 0xFFE7) or >= 0x1F000 => Wide,
            _ => OfAnotherFont,
        };
    }
}
