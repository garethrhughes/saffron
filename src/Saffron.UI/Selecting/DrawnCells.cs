using System.Text;

namespace Saffron.UI.Selecting;

/// <summary>
/// Cuts a line in Geist Mono to the characters it has room for (feature 0048, AC-4): a call without a view gives the same string as one that is drawn, and a letter of the
/// string is a letter on the screen.
/// </summary>
internal static class DrawnCells
{
    public const string Cut = LineCut.Mark;

    // How wide a character is when another font draws it, in Geist Mono's own: more than it is, never less, or the label would cut again.
    private const double Wide = 2.25;
    private const double OfAnotherFont = 1.5;

    /// <summary>The text, or its beginning and "…".</summary>
    public static string CutEnd(string text, double cells) => CutTo(text, cells, LineKeeps.Start);

    /// <summary>The text, or "…" and its end: a file's name says more than its first folder.</summary>
    public static string CutStart(string text, double cells) => CutTo(text, cells, LineKeeps.End);

    /// <summary>The text, or its beginning, "…" and its end.</summary>
    public static string CutMiddle(string text, double cells) => CutTo(text, cells, LineKeeps.Both);

    /// <summary>How many cells it takes.</summary>
    public static double Of(string text)
    {
        double cells = 0;
        foreach (string letter in Letters(text))
        {
            cells += CellsOf(letter);
        }

        return cells;
    }

    // Plain letters that fit, as nearly all do, aren't looked at one by one.
    private static string CutTo(string text, double cells, LineKeeps keeps) =>
        text.Length <= cells && Ascii.IsValid(text) ? text : LineCut.To(text, cells, CellsOf, keeps);

    private static IEnumerable<string> Letters(string text)
    {
        System.Globalization.TextElementEnumerator letters = System.Globalization.StringInfo.GetTextElementEnumerator(text);
        while (letters.MoveNext())
        {
            yield return letters.GetTextElement();
        }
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
