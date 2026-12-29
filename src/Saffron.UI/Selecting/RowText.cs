using Saffron.Contracts.Windowing;

namespace Saffron.UI.Selecting;

/// <summary>How a row's text stands beside its neighbours' in plain text: items of a list and calls follow each other, anything else is after an empty line.</summary>
internal enum RowShape
{
    Block,
    Item,
    Call,

    /// <summary>A line of a file or a diff, or a name in a list of files.</summary>
    Line,
}

/// <summary>A place in a row's content: one of its parts, and the letter in it, in UTF-16 units.</summary>
internal readonly record struct TextPlace(int Part, int Letter) : IComparable<TextPlace>
{
    /// <summary>Before all of a row, and after it.</summary>
    public static TextPlace Start { get; } = new(int.MinValue, 0);

    public static TextPlace End { get; } = new(int.MaxValue, 0);

    public int CompareTo(TextPlace other) => Part == other.Part ? Letter.CompareTo(other.Letter) : Part.CompareTo(other.Part);
}

/// <summary>
/// One text of a row: a paragraph, a table's cell, a call's name, a line of output (feature 0048). Its string is the one its label draws, so that what is copied is what
/// was read (AC-4).
/// </summary>
/// <param name="Id">Its place among the row's parts; it stays the same while the row changes, also for a line of a live output whose first lines are dropped.</param>
/// <param name="Before">What plain text has between it and the part before it.</param>
/// <param name="Indent">What plain text has before each of its lines when it is taken with the parts before it.</param>
internal sealed record RowPart(int Id, string Text, string Before = "", string Indent = "")
{
    /// <summary>In Geist Mono: a path, an option or an address is one word.</summary>
    public bool IsLiteral { get; init; }

    /// <summary>The letters of a text that are in Geist Mono among others that aren't: code in a sentence.</summary>
    public IReadOnlyList<TextPart> Literals { get; init; } = [];

    /// <summary>A triple press takes a line of it, not all of it: code, the user's own message.</summary>
    public bool HasLines { get; init; }

    /// <summary>A triple press takes it with its neighbours on the same line: a call's line, a caption and what stands beside it.</summary>
    public bool IsOfLine { get; init; }

    /// <summary>What is written as it is, a command, an input, a file's name: in Markdown it is in a block that nothing in it can end (AC-26).</summary>
    public bool IsCode { get; init; }

    /// <summary>It comes and goes, which changes nothing else of the row: a line of output, a sentence over a card's buttons.</summary>
    public bool ComesAndGoes { get; init; }

    /// <summary>
    /// It says what of the row isn't in a copy, in Saffron's words, which change with that: a diff's header, as its file is read or folded (feature 0050, AC-13f). A selection
    /// that goes over all of it stays, and has the words of the moment. Never what the row itself says: a line of output that changed is no longer what was selected (AC-5).
    /// </summary>
    public bool SaysWhatIsLeftOut { get; init; }

    /// <summary>What looks like a code in it, <c>\u{202E}</c>, is Saffron's, in place of a character that can't be seen (AC-14).</summary>
    public bool MayHoldCodes { get; init; }

    /// <summary>Codes of Saffron's are in it, and are drawn as marks of their own: a diff's tag for a hidden character (AC-24).</summary>
    public bool HoldsCodes { get; init; }

    /// <summary>What a copy has in its place: the "•" of a list is "- ", which other programs read as a list's (DQ-496). Null: its text, which is as good as always.</summary>
    public string? CopiedAs { get; init; }

    /// <summary>Never the text itself: a log or an exception must not hold it (AC-8a).</summary>
    public override string ToString() => nameof(RowPart);
}

/// <summary>
/// What a row draws that can be selected, as it was at one moment. Made on the UI thread from what doesn't change; its parts are worked out when they are first asked for,
/// on any thread.
/// </summary>
internal sealed class RowText(RowShape shape, Func<IReadOnlyList<RowPart>> parts)
{
    private IReadOnlyList<RowPart>? _parts;

    public RowShape Shape { get; } = shape;

    /// <summary>What stands before the text when the selection comes from above: a list item's mark.</summary>
    public string Mark { get; init; } = string.Empty;

    /// <summary>How far in the row is, when it isn't the only one: an item in another's list.</summary>
    public string Indent { get; init; } = string.Empty;

    /// <summary>The marks of the quotes it is in, one for each level, before each of its lines: they are in <see cref="Indent"/>, and stay when all of the row is taken by itself (DQ-460).</summary>
    public string Quote { get; init; } = string.Empty;

    /// <summary>It goes on where the row before stops, in the same line: that was too long for one row.</summary>
    public bool GoesOn { get; init; }

    /// <summary>What it begins is another thing than the lines before it: a file's diff, after a list of files.</summary>
    public bool BeginsAnew { get; init; }

    /// <summary>In the order they are read; never empty.</summary>
    public IReadOnlyList<RowPart> Parts => _parts ??= parts();

    public RowPart? Find(int id)
    {
        int index = IndexOf(id);
        return index >= 0 ? Parts[index] : null;
    }

    /// <summary>The index of the part with this id; the complement of where it would be when there is none.</summary>
    public int IndexOf(int id)
    {
        (int low, int high) = (0, Parts.Count - 1);
        while (low <= high)
        {
            int middle = (low + high) / 2;
            if (Parts[middle].Id == id)
            {
                return middle;
            }

            (low, high) = Parts[middle].Id < id ? (middle + 1, high) : (low, middle - 1);
        }

        return ~low;
    }

    public override string ToString() => nameof(RowText);
}

/// <summary>Which of a row's letters are selected.</summary>
internal readonly record struct RowSelection(TextPlace From, TextPlace To)
{
    /// <summary>The selection begins above the row: its mark is in it.</summary>
    public bool ComesFromAbove => From == TextPlace.Start;

    /// <summary>It goes on below the row.</summary>
    public bool GoesOn => To == TextPlace.End;

    /// <summary>The letters of a part that are selected; null for none.</summary>
    public TextPart? In(int part, int length)
    {
        int first = From.Part < part ? 0 : From.Part == part ? Math.Min(From.Letter, length) : length;
        int end = To.Part > part ? length : To.Part == part ? Math.Min(To.Letter, length) : 0;
        return end > first ? new TextPart(first, end - first) : null;
    }

    /// <summary>Every letter of a row's is in it.</summary>
    public bool IsAllOf(RowText row)
    {
        RowSelection own = this;
        return row.Parts.All(part => part.Text.Length == 0 || (own.In(part.Id, part.Text.Length) is { Start: 0 } letters && letters.Length == part.Text.Length));
    }

    /// <summary>The selection passes all of the part: one with no text, an empty cell or line, is in it too.</summary>
    public bool Passes(int part) => From.Part < part && To.Part > part;
}
