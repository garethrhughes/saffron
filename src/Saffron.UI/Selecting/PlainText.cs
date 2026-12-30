using System.Buffers;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Saffron.Contracts.Threads;
using Saffron.Contracts.Windowing;

namespace Saffron.UI.Selecting;

/// <summary>A row of the selection, for <see cref="PlainText"/>.</summary>
/// <param name="FollowsTheLast">Nothing that is drawn is between it and the row before.</param>
internal readonly record struct SelectedRow(RowText Text, RowSelection Selection, bool FollowsTheLast)
{
    /// <summary>The reply's block that the row draws, once it has closed.</summary>
    public ReplyBlock? Block { get; init; }

    /// <summary>What stands for the rows with no text between it and the row before, each on a line of its own: the gap in a diff (DQ-491).</summary>
    public IReadOnlyList<string> Gaps { get; init; } = [];

    /// <summary>A reply's blocks with no text that are between it and the row before: rules.</summary>
    public IReadOnlyList<ReplyBlock> Passed { get; init; } = [];

    public override string ToString() => nameof(SelectedRow);
}

/// <summary>A closed block and the reply it is of.</summary>
internal sealed record ReplyBlock(long Reply, TextBlock Block)
{
    public override string ToString() => nameof(ReplyBlock);
}

/// <summary>What a selection comes to. Its text is never in its name.</summary>
internal sealed record PlainSelection(string Text, int Lines, int Words)
{
    /// <summary>Something in it is a code of Saffron's for a character that can't be seen (AC-14).</summary>
    public bool HoldsCodes { get; init; }

    public static PlainSelection Of(string text) => new(text, text.Length == 0 ? 0 : text.AsSpan().Count('\n') + 1, PlainText.Words(text));

    public override string ToString() => nameof(PlainSelection);
}

/// <summary>
/// The plain form of a selection (feature 0048, "What is copied"): an empty line between blocks, marks before items, a call on one line with two spaces between its parts and
/// its lines in by two, a table's row on one line with tabs. Made from the content, so a row without a view is in it. Runs on any thread.
/// </summary>
internal static partial class PlainText
{
    /// <summary>Above this nothing is copied, and Saffron says so (AC-4d): the clipboard and the program it is pasted in hold it whole.</summary>
    public const int MostCharacters = 10_000_000;

    private const string BetweenRows = "\n";
    private const string BetweenBlocks = "\n\n";

    /// <summary>The text; null when there is more than <paramref name="most"/> characters of it.</summary>
    public static PlainSelection? Of(IReadOnlyList<SelectedRow> rows, int most = MostCharacters)
    {
        StringBuilder text = new();
        RowShape? last = null;
        bool follows = true;
        bool holdsCodes = false;
        foreach (SelectedRow one in rows)
        {
            (RowText row, RowSelection selection, bool followsTheLast) = one;
            follows &= followsTheLast;
            int before = text.Length;
            if (last is not null && one.Gaps.Count > 0)
            {
                text.Append('\n').AppendJoin('\n', one.Gaps).Append('\n');
            }
            else if (last is { } shape)
            {
                text.Append(!follows || shape != row.Shape || shape == RowShape.Block || row.BeginsAnew ? BetweenBlocks : row.GoesOn ? string.Empty : BetweenRows);
            }

            if (!Add(text, row, selection, isAlone: rows.Count == 1, most, ref holdsCodes))
            {
                text.Length = before;
                continue;
            }

            if (text.Length > most)
            {
                return null;
            }

            (last, follows) = (row.Shape, true);
        }

        return PlainSelection.Of(text.ToString()) with { HoldsCodes = holdsCodes };
    }

    /// <summary>As Core writes one in place of a character that is hidden or turns the text around.</summary>
    [GeneratedRegex(@"\\u\{[0-9A-Fa-f]{1,6}\}")]
    private static partial Regex Code { get; }

    /// <summary>How many words: what stands between spaces and line ends.</summary>
    public static int Words(string text)
    {
        int words = 0;
        bool isIn = false;
        foreach (char letter in text)
        {
            bool isBlank = char.IsWhiteSpace(letter);
            words += !isBlank && !isIn ? 1 : 0;
            isIn = !isBlank;
        }

        return words;
    }

    // False when none of the row is in the selection: one that ends before its first letter.
    private static bool Add(StringBuilder text, RowText row, RowSelection selection, bool isAlone, int most, ref bool holdsCodes)
    {
        bool isFirst = true;
        bool isIn = false;
        string rowIndent = !isAlone ? row.Indent : row.Quote.Length > 0 && selection.IsAllOf(row) ? row.Quote : string.Empty;
        int from = selection.From == TextPlace.Start ? 0 : Math.Max(0, IndexFrom(row, selection.From.Part));
        for (int index = from; index < row.Parts.Count && row.Parts[index].Id <= selection.To.Part && text.Length <= most; index++)
        {
            RowPart part = row.Parts[index];
            TextPart? letters = selection.In(part.Id, part.Text.Length);
            if (letters is null && !(part.Text.Length == 0 && selection.Passes(part.Id)))
            {
                continue;
            }

            if (isFirst)
            {
                // Lines of an output by themselves stand at the edge.
                isIn = part.Indent.Length == 0;
                text.Append(rowIndent);
                text.Append(selection.ComesFromAbove && index == 0 ? row.Mark : string.Empty);
            }
            else
            {
                text.Append(part.Before);
            }

            ReadOnlySpan<char> own = part.CopiedAs is { } instead ? instead : part.Text.AsSpan(letters?.Start ?? 0, letters?.Length ?? 0);
            holdsCodes |= (part.HoldsCodes && own.Length > 0) || (part.MayHoldCodes && Code.IsMatch(own));
            string indent = rowIndent + (isIn ? part.Indent : string.Empty);
            if (!isFirst && indent.Length > 0 && part.Before.EndsWith('\n'))
            {
                text.Append(indent);
            }

            AddLines(text, own, indent);
            isFirst = false;
        }

        return !isFirst;
    }

    private static int IndexFrom(RowText row, int id) => row.IndexOf(id) is >= 0 and int index ? index : ~row.IndexOf(id);

    private static void AddLines(StringBuilder text, ReadOnlySpan<char> own, string indent)
    {
        if (indent.Length == 0)
        {
            text.Append(own);
            return;
        }

        for (int end = own.IndexOf('\n'); end >= 0; end = own.IndexOf('\n'))
        {
            text.Append(own[..(end + 1)]).Append(indent);
            own = own[(end + 1)..];
        }

        text.Append(own);
    }
}

/// <summary>The word at a place in a text (feature 0048): what a double press takes.</summary>
internal static class WordAt
{
    // As a terminal's own (Saffron.Terminal, ShellSelections): what ends a path, an option or an address.
    private static readonly SearchValues<char> LiteralEnds = SearchValues.Create("()[]{}<>'\"`,;|&*!?$^");

    private enum Kind
    {
        Blank,
        Word,
        Mark,
    }

    /// <param name="letter">A letter of the text, or its end.</param>
    public static TextPart In(RowPart part, int letter)
    {
        string text = part.Text;
        if (text.Length == 0)
        {
            return default;
        }

        letter = Math.Clamp(letter, 0, text.Length - 1);
        foreach (TextPart code in part.Literals)
        {
            if (letter >= code.Start && letter < code.Start + code.Length)
            {
                TextPart word = Within(text.AsSpan(code.Start, code.Length), letter - code.Start, isLiteral: true);
                return word with { Start = word.Start + code.Start };
            }
        }

        return Within(text, letter, part.IsLiteral);
    }

    private static TextPart Within(ReadOnlySpan<char> text, int letter, bool isLiteral)
    {
        // By what looks like one letter: an accent goes with its letter, whatever it is by itself.
        int[] starts = StringInfo.ParseCombiningCharacters(text.ToString());
        int at = Array.BinarySearch(starts, letter);
        at = at >= 0 ? at : ~at - 1;
        Kind kind = KindOf(text, starts[at], isLiteral);
        (int first, int end) = (at, at + 1);
        if (kind != Kind.Mark)
        {
            while (first > 0 && KindOf(text, starts[first - 1], isLiteral) == kind)
            {
                first--;
            }

            while (end < starts.Length && KindOf(text, starts[end], isLiteral) == kind)
            {
                end++;
            }
        }

        int stop = end < starts.Length ? starts[end] : text.Length;
        return new TextPart(starts[first], stop - starts[first]);
    }

    private static Kind KindOf(ReadOnlySpan<char> text, int at, bool isLiteral)
    {
        if (char.IsWhiteSpace(text[at]))
        {
            return Kind.Blank;
        }

        if (isLiteral)
        {
            return LiteralEnds.Contains(text[at]) ? Kind.Mark : Kind.Word;
        }

        Rune.DecodeFromUtf16(text[at..], out Rune rune, out int length);

        // "don't" and "e.g" are one word: such a mark with a letter on both sides.
        bool isInside = text[at] is '\'' or '\u2019' && at > 0 && at + length < text.Length && char.IsLetter(text[at - 1]) && char.IsLetter(text[at + length]);
        return Rune.IsLetterOrDigit(rune) || rune.Value == '_' || isInside ? Kind.Word : Kind.Mark;
    }
}
