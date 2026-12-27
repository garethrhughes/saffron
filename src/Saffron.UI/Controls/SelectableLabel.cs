using Microsoft.Maui.Controls;
using Saffron.Contracts.Windowing;

namespace Saffron.UI.Controls;

/// <summary>
/// A label whose text the user can select and copy (messages, diffs, JSON). MAUI's <see cref="Label"/> has
/// no selection, so each head registers a handler for this type that turns it on natively.
/// </summary>
public sealed class SelectableLabel : Label, IPressableText, IPartOfSelection
{
    public static readonly BindableProperty PressablePartsProperty =
        BindableProperty.Create(nameof(PressableParts), typeof(IPressableParts), typeof(SelectableLabel), null);

    /// <summary>The parts of the text that can be pressed (a reply's links); the rest is selected as ever, and so are they. On Linux, LabelPartsCannotBePressed.</summary>
    public IPressableParts? PressableParts
    {
        get => (IPressableParts?)GetValue(PressablePartsProperty);
        set => SetValue(PressablePartsProperty, value);
    }

    public static readonly BindableProperty SelectedPartProperty =
        BindableProperty.Create(nameof(SelectedPart), typeof(TextPart?), typeof(SelectableLabel), null);

    /// <summary>
    /// The text is part of a selection that is kept by what the label is in, a thread (feature 0048): the label doesn't select by itself, and draws what it is told is
    /// selected. Set as the label is made. On Linux, SelectionEndsWithItsLabel.
    /// </summary>
    public bool IsPartOfSelection { get; init; }

    public TextPart? SelectedPart
    {
        get => (TextPart?)GetValue(SelectedPartProperty);
        set => SetValue(SelectedPartProperty, value);
    }
}
