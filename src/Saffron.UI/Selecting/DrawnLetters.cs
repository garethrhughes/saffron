using System.Text;

namespace Saffron.UI.Selecting;

/// <summary>
/// How wide a text in Geist is at most, and the cut that fits a room (feature 0048, AC-18): by the font's own widths, with some to spare for what the font puts between two
/// letters. Never less than is drawn, or the label would cut again and draw what isn't copied: scripts/fidelity/check-text-selection.sh asks each label whether it did.
/// </summary>
internal static class DrawnLetters
{
    private const double UnitsPerEm = 1000;

    // What the desktop may add: letters moved apart, and widths rounded.
    private const double ToSpare = 1.03;

    // A letter Geist has and the table doesn't, a general sign, one that another font draws, and one of the wide ones.
    private const double OtherLatin = 1.1;
    private const double OfAnotherFont = 1.4;

    /// <summary>The room it needs in a line, at most.</summary>
    /// <param name="isBold">In Geist 600; else in 400.</param>
    public static double WidthOf(string text, double fontSize, bool isBold = false)
    {
        double ems = 0;
        System.Globalization.TextElementEnumerator letters = System.Globalization.StringInfo.GetTextElementEnumerator(text);
        while (letters.MoveNext())
        {
            ems += EmsOf(letters.GetTextElement(), isBold ? SemiBold : Regular);
        }

        return text.Length == 0 ? 0 : Math.Ceiling(ems * fontSize * ToSpare);
    }

    /// <summary>The text, or its beginning and "…".</summary>
    public static string CutEnd(string text, double room, double fontSize, bool isBold = false) =>
        room <= 0 ? text : LineCut.To(text, Math.Max(0.01, Math.Floor(room) / (fontSize * ToSpare)), isBold ? static letter => EmsOf(letter, SemiBold) : static letter => EmsOf(letter, Regular), LineKeeps.Start);

    private static double EmsOf(ReadOnlySpan<char> letter, ReadOnlySpan<short> widths)
    {
        _ = Rune.DecodeFromUtf16(letter, out Rune rune, out _);
        return rune.Value is >= ' ' and <= '~' ? widths[rune.Value - ' '] / UnitsPerEm : rune.Value < 0x2600 && letter.Length == 1 ? OtherLatin : OfAnotherFont;
    }

    // From the font files in assets/fonts: the advances of " " to "~".
    private static ReadOnlySpan<short> Regular =>
    [
        250, 213, 346, 478, 629, 802, 620, 178, 274, 274, 430, 558, 201, 419, 201, 480, 663, 384, 619, 613, 615, 626, 593, 524,
        604, 593, 297, 297, 544, 540, 544, 559, 906, 668, 680, 703, 694, 603, 590, 700, 713, 270, 597, 640, 580, 877, 743, 739,
        650, 733, 672, 640, 552, 689, 667, 945, 606, 576, 544, 347, 455, 347, 426, 557, 248, 551, 595, 546, 595, 561, 395, 594,
        581, 244, 260, 590, 267, 877, 581, 573, 595, 595, 379, 520, 392, 575, 536, 819, 585, 537, 537, 389, 264, 389, 523,
    ];

    private static ReadOnlySpan<short> SemiBold =>
    [
        236, 243, 376, 552, 656, 818, 677, 195, 306, 306, 424, 566, 225, 418, 225, 508, 683, 427, 642, 637, 643, 656, 615, 538,
        644, 618, 306, 306, 548, 548, 548, 581, 944, 709, 695, 724, 708, 615, 600, 726, 719, 290, 617, 672, 586, 902, 748, 763,
        664, 757, 689, 668, 584, 699, 709, 991, 660, 613, 577, 375, 485, 375, 450, 560, 268, 580, 621, 580, 621, 591, 429, 620,
        601, 269, 308, 628, 297, 892, 601, 603, 621, 621, 409, 553, 427, 597, 584, 839, 628, 570, 567, 401, 284, 401, 523,
    ];
}
