using Microsoft.Maui.Controls;
using Saffron.Contracts.Threads;
using Saffron.Contracts.Windowing;
using Saffron.UI.Controls;

namespace Saffron.UI.Selecting;

/// <summary>A label that draws a part of a row's text.</summary>
/// <param name="Length">How many letters the part has: a label with nothing to say may hold a space, for its height.</param>
/// <param name="Before">How many letters the label has in front that are not the part's: a diff's "+ ".</param>
internal readonly record struct PartLabel(int Part, SelectableLabel Label, int Length, int Before = 0)
{
    public static PartLabel Of(int part, SelectableLabel label) =>
        new(part, label, label.FormattedText is { } styled ? styled.Spans.Sum(span => span.Text?.Length ?? 0) : label.Text?.Length ?? 0);
}

/// <summary>A row's view whose text is in the thread's selection (feature 0048): its labels draw what they are told is selected.</summary>
internal interface IDrawsSelection
{
    /// <summary>The labels with text that there are now, in the order they are read: of a long table or output only those near the view.</summary>
    IEnumerable<PartLabel> Texts { get; }

    /// <summary>The boxes in it that scroll by themselves. A drag that begins in one stays in it.</summary>
    IEnumerable<ISelectionBox> Boxes => [];

    /// <summary>The button that all of the row is: a press on it may become a selection, as on any text.</summary>
    ContentButton? RowButton => null;
}

/// <summary>A box in a row that scrolls by itself: an opened output, a wide table, what a call was given.</summary>
internal interface ISelectionBox
{
    /// <summary>What its content shows through.</summary>
    View Pane { get; }

    /// <summary>There is more than it shows.</summary>
    bool Scrolls { get; }

    IEnumerable<PartLabel> Texts { get; }

    /// <summary>The first and the last of the row's parts that are in it, also those without a label.</summary>
    (int First, int Last) Parts { get; }

    /// <summary>Scrolls by so much, as far as there is to go; false when it is at its end.</summary>
    bool ScrollBy(double x, double y);

    /// <summary>A selection moves in it: what follows its own end waits.</summary>
    void SetSelecting(bool isSelecting)
    {
    }
}

internal static class SelectionViews
{
    /// <summary>Has each label draw what of it is selected.</summary>
    public static void Draw(this IDrawsSelection view, RowSelection? selection) => Draw(view.Texts, selection);

    public static void Draw(IEnumerable<PartLabel> texts, RowSelection? selection)
    {
        foreach (PartLabel text in texts)
        {
            text.Label.SelectedPart = selection?.In(text.Part, text.Length) is { } letters ? letters with { Start = letters.Start + text.Before } : null;
        }
    }
}
