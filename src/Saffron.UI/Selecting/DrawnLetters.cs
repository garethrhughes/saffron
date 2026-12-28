using System.Globalization;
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

    // In ems: a letter Geist has and the table doesn't, one that another font draws, a picture, and those that are wider than most.
    private const double OtherLatin = 1.1;
    private const double OfAnotherFont = 1.4;
    private const double Picture = 1.5;
    private const double Wide = 2.6;
    private const double VeryWide = 3;
    private const double Cuneiform = 6;
    private const double Phrase = 12;

    /// <summary>The room it needs in a line, at most.</summary>
    /// <param name="isBold">In Geist 600; else in 400.</param>
    public static double WidthOf(string text, double fontSize, bool isBold = false)
    {
        double ems = 0;
        TextElementEnumerator letters = StringInfo.GetTextElementEnumerator(text);
        while (letters.MoveNext())
        {
            ems += EmsOf(letters.GetTextElement(), isBold ? SemiBold : Regular);
        }

        return text.Length == 0 ? 0 : Math.Ceiling(ems * fontSize * ToSpare);
    }

    /// <summary>The text, or its beginning and "…".</summary>
    public static string CutEnd(string text, double room, double fontSize, bool isBold = false) =>
        room <= 0 ? text : LineCut.To(text, Math.Max(0.01, Math.Floor(room) / (fontSize * ToSpare)), isBold ? static letter => EmsOf(letter, SemiBold) : static letter => EmsOf(letter, Regular), LineKeeps.Start);

    // A font may have one picture for a whole sequence, or draw each of its parts: which isn't known here. An accent stands on its letter.
    private static double EmsOf(ReadOnlySpan<char> letter, ReadOnlySpan<short> widths)
    {
        double ems = 0;
        foreach (Rune rune in letter.EnumerateRunes())
        {
            ems += ems > 0 && Rune.GetUnicodeCategory(rune) is UnicodeCategory.NonSpacingMark or UnicodeCategory.EnclosingMark or UnicodeCategory.Format ? 0
                : rune.Value is >= ' ' and <= '~' ? widths[rune.Value - ' '] / UnitsPerEm
                : EmsOf(rune.Value);
        }

        return ems;
    }

    // The most that was seen with the fonts of a desktop, and some more: Geist has none of these but the first.
    private static double EmsOf(int letter) => letter switch
    {
        < 0x01C4 or (>= 0x01F4 and < 0x0460) or (>= 0x1E00 and < 0x1F00) or (>= 0x2010 and <= 0x2027) or (>= 0x20A0 and <= 0x20CF) or (>= 0x2190 and <= 0x21FF) => OtherLatin,
        < 0x0900 or (>= 0x1F00 and < 0x2000) => OfAnotherFont,

        // The scripts of India and South-East Asia, and the ligatures of Arabic.
        < 0x1E00 or 0x2E3A or 0x2E3B or (>= 0xFB50 and <= 0xFDFC) or (>= 0xFE70 and <= 0xFEFF) => VeryWide,
        0xFDFD => Phrase,
        < 0x2600 or (>= 0x302A and <= 0x302F) or (>= 0xA000 and < 0xAC00) or (>= 0xD800 and < 0xFE70) => Wide,
        < 0x10000 => OfAnotherFont,
        >= 0x12000 and < 0x12550 => Cuneiform,
        < 0x1F000 => VeryWide,
        < 0x20000 => Picture,
        _ => OfAnotherFont,
    };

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
