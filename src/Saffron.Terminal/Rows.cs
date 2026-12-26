using System.Collections.Immutable;
using System.Globalization;
using System.Text;
using Saffron.Contracts.Shells;
using Saffron.Core.Text;
using XTerm.Buffer;
using XTerm.Common;

namespace Saffron.Terminal;

/// <summary>The engine's cells as what the view draws (<see cref="ShellRow"/>), and as text (feature 0045, AC-9, AC-18a): a concealed cell is a blank in both.</summary>
internal static class Rows
{
    private const int FirstExactColour = 16;
    private const int FirstBright = 8;
    private const int FirstGrey = 232;
    private const int CubeSide = 6;

    /// <summary>What a program's reversed screen turns round: the theme's two sides.</summary>
    private static readonly ShellStyle Reversed = new(ShellColour.Background, ShellColour.Foreground);

    public static ShellRow Draw(BufferLine line, int columns, bool isWrapped, bool isReversed)
    {
        ImmutableArray<ShellRun>.Builder runs = ImmutableArray.CreateBuilder<ShellRun>();
        StringBuilder text = new();
        int start = 0;
        ShellStyle style = ShellStyle.Plain;
        ShellStyle blank = isReversed ? Reversed : ShellStyle.Plain;

        void Flush()
        {
            // Blanks on the screen's own background, with nothing drawn on them, need no run; those between two words do no harm in one.
            string whole = style == ShellStyle.Plain ? text.ToString().TrimEnd(' ') : text.ToString();
            if (whole.Length > 0)
            {
                runs.Add(new ShellRun(start, whole.Length, whole, style));
            }

            text.Clear();
        }

        for (int column = 0; column < columns;)
        {
            BufferCell cell = line[column];
            string content = Shown(cell);
            ShellStyle look = content == " " && !HasLook(cell.Attributes) ? blank : Look(cell.Attributes, isReversed);
            int width = Math.Clamp(cell.Width, 1, columns - column);
            if (content == " " || (content.Length == 1 && content[0] is > ' ' and <= '~' && width == 1))
            {
                if (text.Length > 0 && look != style)
                {
                    Flush();
                }

                if (text.Length == 0)
                {
                    if (content[0] == ' ' && look == ShellStyle.Plain)
                    {
                        column += width;
                        continue;
                    }

                    start = column;
                    style = look;
                }

                text.Append(content[0], width);
            }
            else
            {
                Flush();
                runs.Add(new ShellRun(column, width, content, look));
            }

            column += width;
        }

        Flush();
        return runs.Count == 0 && !isWrapped ? ShellRow.Blank : new ShellRow(runs.ToImmutable(), isWrapped);
    }

    /// <summary>The cells from <paramref name="from"/> to before <paramref name="to"/>, as they are drawn. A wide character is once in it, when its first cell is.</summary>
    public static void Append(StringBuilder text, BufferLine line, int from, int to)
    {
        for (int column = from; column < to; column++)
        {
            BufferCell cell = line[column];
            if (cell.Width > 0 || column == 0 || line[column - 1].Width < 2)
            {
                string shown = Shown(cell);
                text.Append(shown);
                if (shown == " " && cell.Width == 2 && column + 1 < to)
                {
                    text.Append(' ');
                }
            }
        }
    }

    /// <summary>What is drawn for a cell: never empty. A concealed one is a blank, and what draws as nothing or moves other text is left out.</summary>
    private static string Shown(BufferCell cell)
    {
        if (cell.CodePoint is 0 or ' ' && cell.ClusterId == 0 || cell.Attributes.IsInvisible())
        {
            return " ";
        }

        if (cell.ClusterId == 0 && cell.CodePoint is > ' ' and <= '~')
        {
            return cell.Content;
        }

        string content = cell.Content;
        StringBuilder? kept = null;
        int index = 0;
        foreach (Rune rune in content.EnumerateRunes())
        {
            // The joiners that emoji and some scripts need stay, but never at a cell's start, where there is nothing to join.
            bool isShown = !IsLeftOut(rune) || (index > 0 && rune.Value is 0x200C or 0x200D);
            if (isShown)
            {
                kept?.Append(rune);
            }
            else
            {
                kept ??= new StringBuilder(content, 0, index, content.Length);
            }

            index += rune.Utf16SequenceLength;
        }

        string shown = kept?.ToString() ?? content;
        return shown.Length == 0 ? " " : shown;
    }

    /// <summary>Controls, format and bidirectional characters, and the separators. A private-use character is drawn: prompts are made of them.</summary>
    private static bool IsLeftOut(Rune rune) => Rune.GetUnicodeCategory(rune)
        is UnicodeCategory.Control or UnicodeCategory.Format or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator or UnicodeCategory.Surrogate;

    /// <summary>
    /// What is copied: as drawn, less what draws as nothing (<see cref="HiddenCharacters"/>), but for the joiners and selectors that belong to the character before them, and characters of a font's own.
    /// </summary>
    public static string ForClipboard(string text)
    {
        StringBuilder kept = new(text.Length);
        bool hasBase = false;
        foreach (Rune rune in text.EnumerateRunes())
        {
            bool isKept = rune.Value == '\n'
                || !HiddenCharacters.IsHidden(rune, hasBase)
                || Rune.GetUnicodeCategory(rune) == UnicodeCategory.PrivateUse
                || (hasBase && rune.Value is 0x200C or 0x200D or 0xFE0E or 0xFE0F);
            if (isKept)
            {
                kept.Append(rune);
            }

            hasBase = isKept && !Rune.IsWhiteSpace(rune);
        }

        return kept.ToString();
    }

    private static bool HasLook(AttributeData look) =>
        look.IsInverse() || (!look.IsInvisible() && (look.IsUnderline() || look.IsStrikethrough() || look.IsOverline())) || look.GetBgColorKind() != ColorMode.Default;

    private static ShellStyle Look(AttributeData look, bool isReversed)
    {
        ShellColour foreground = Colour(look.GetFgColorKind(), look.GetFgColor(), ShellColour.Foreground);
        ShellColour background = Colour(look.GetBgColorKind(), look.GetBgColor(), ShellColour.Background);
        if (look.IsBold() && look.GetFgColorKind() == ColorMode.Palette16 && foreground.Value < FirstBright)
        {
            foreground = ShellColour.Sixteen(foreground.Value + FirstBright);
        }

        if (look.IsInverse() != isReversed)
        {
            (foreground, background) = (background, foreground);
        }

        if (look.IsInvisible())
        {
            return new ShellStyle(foreground, background);
        }

        ShellMarks marks = (look.IsBold() ? ShellMarks.Bold : 0) | (look.IsDim() ? ShellMarks.Dim : 0) | (look.IsItalic() ? ShellMarks.Italic : 0)
            | (look.IsStrikethrough() ? ShellMarks.Strikethrough : 0) | (look.IsOverline() ? ShellMarks.Overline : 0) | (look.IsBlink() ? ShellMarks.Blink : 0);
        ShellUnderline underline = look.GetUnderlineStyle() switch
        {
            UnderlineStyle.None => ShellUnderline.None,
            UnderlineStyle.Double => ShellUnderline.Doubled,
            UnderlineStyle.Curly => ShellUnderline.Curly,
            UnderlineStyle.Dotted => ShellUnderline.Dotted,
            UnderlineStyle.Dashed => ShellUnderline.Dashed,
            _ => ShellUnderline.Straight,
        };
        ShellColour? underlineColour = underline != ShellUnderline.None && look.TryGetUnderlineColor(out int colour, out int mode)
            ? mode == (int)ColorMode.RGB ? ShellColour.Exact(colour & 0xFFFFFF) : Indexed(colour)
            : null;
        return new ShellStyle(foreground, background, marks, underline, underlineColour);
    }

    private static ShellColour Colour(ColorMode kind, int value, ShellColour own) => kind switch
    {
        ColorMode.Default => own,
        ColorMode.RGB => ShellColour.Exact(value & 0xFFFFFF),
        _ => Indexed(value),
    };

    /// <summary>One of the 256: the first 16 are the theme's; then a cube of 6 by 6 by 6, and 24 greys, as every terminal has them.</summary>
    private static ShellColour Indexed(int index)
    {
        if (index < FirstExactColour)
        {
            return ShellColour.Sixteen(Math.Max(index, 0));
        }

        if (index >= FirstGrey)
        {
            int grey = 8 + (10 * (Math.Min(index, 255) - FirstGrey));
            return ShellColour.Exact((grey << 16) | (grey << 8) | grey);
        }

        int cube = index - FirstExactColour;
        return ShellColour.Exact((Level(cube / (CubeSide * CubeSide)) << 16) | (Level(cube / CubeSide % CubeSide) << 8) | Level(cube % CubeSide));

        static int Level(int step) => step == 0 ? 0 : 55 + (40 * step);
    }
}
