using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Saffron.UI.Controls;

namespace Saffron.UI.Selecting;

/// <summary>
/// One row of a place whose text can be selected (feature 0048): of a thread, a diff, a file, what a dialog says. It says what it draws, and is told which of its letters are
/// selected; its view follows it.
/// </summary>
public abstract class TextRow : ObservableObject
{
    private static readonly PropertyChangedEventArgs SelectedChanged = new(nameof(Selected));

    /// <summary>The row takes no room: it is of a reply that has no words.</summary>
    internal bool DrawsNothing { get; set; }

    /// <summary>There is text in it that a selection goes through; one without is passed over.</summary>
    internal virtual bool HasText => false;

    /// <summary>That text never changes.</summary>
    internal virtual bool IsTextFixed => true;

    /// <summary>A copy that goes over it doesn't have all that it stands for: a file whose lines are folded, or not read yet. Its text says so, and so does the notice.</summary>
    internal virtual bool LeavesOut => false;

    /// <summary>What a copy that goes over it has in its place, on a line of its own; null for nothing. For one with no text to select: the gap between two parts of a diff (DQ-491).</summary>
    internal virtual string? PassedAs => null;

    /// <summary>What it draws in a place so wide, as it is now; null when there is no text in it.</summary>
    internal virtual RowText? TextAt(double width) => null;

    /// <summary>
    /// It stands where <paramref name="before"/> did and is about the same: the same block of a reply, the same request's card, the same file in a list that was read again. A
    /// selection goes over to it when what is selected is still the same, and never to another request's (AC-16).
    /// </summary>
    internal virtual bool Follows(TextRow before) => false;

    /// <summary>Which of its letters are in its place's selection. Set by <see cref="ThreadSelection"/> alone; a view draws it.</summary>
    internal RowSelection? Selected
    {
        get;
        set
        {
            // By hand: all of a file is a hundred thousand of these at once, and most have nobody listening.
            if (field != value)
            {
                field = value;
                OnPropertyChanged(SelectedChanged);
            }
        }
    }

    /// <summary>The last selection that it was in, for <see cref="ThreadSelection"/> alone: which rows are in it no more, without looking each one up.</summary>
    internal int SelectedAt { get; set; }
}

/// <summary>What a page or a panel says around its lists, as one row: its view fills it, and draws from it.</summary>
internal sealed class WordsRow : TextRow
{
    private Func<double, RowText?>? _text;

    internal override bool HasText => TextAt(0) is { Parts.Count: > 0 };

    internal override bool IsTextFixed => false;

    internal override RowText? TextAt(double width) => _text?.Invoke(width) is { Parts.Count: > 0 } text ? text : null;

    /// <summary>It says something else now, or nothing.</summary>
    /// <param name="text">What is drawn in a place so wide.</param>
    public void Say(Func<double, RowText?>? text)
    {
        _text = text;
        OnPropertyChanged(nameof(TextAt));
    }

    public void Say(IReadOnlyList<RowPart> parts)
    {
        RowText text = new(RowShape.Block, () => parts);
        Say(_ => text);
    }

    /// <summary>A list of it alone.</summary>
    public static IVirtualListSource Only(WordsRow row)
    {
        VirtualRows<WordsRow> rows = new();
        rows.Add(row);
        return rows;
    }

    public override string ToString() => nameof(WordsRow);
}

/// <summary>A line of a file, a diff or a text to read: it is followed by the next with nothing between, and what is copied is a line of its own.</summary>
internal static class LineTexts
{
    /// <summary>What a line's one part is called; a line in several has the ones after it too.</summary>
    public const int Line = 0;

    /// <param name="goesOn">It is the rest of the line before, which was too long for one row: no line ends between them.</param>
    /// <param name="mayHoldCodes">What looks like a code in it is one of Saffron's.</param>
    public static RowText Of(string text, bool goesOn = false, bool mayHoldCodes = false) =>
        new(RowShape.Line, () => [new RowPart(Line, text) { IsLiteral = true, IsCode = true, IsOfLine = true, MayHoldCodes = mayHoldCodes }]) { GoesOn = goesOn };
}
