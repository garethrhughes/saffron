using Microsoft.Maui.Controls;
using Saffron.Contracts.Windowing;

namespace Saffron.UI.Controls;

/// <summary>
/// A label whose text the user can select and copy, as part of the selection of the place it is in: a thread, a panel, a dialog (feature 0048). It never selects by itself:
/// GTK would put what it does in the primary selection, whatever it is (AC-25). What isn't put in a place's rows can't be selected at all. Each head registers a handler for this
/// type, which draws what is selected and says where its letters are.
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

    /// <summary>Always: the label draws what it is told is selected. On Linux, SelectionEndsWithItsLabel.</summary>
    public bool IsPartOfSelection => true;

    /// <summary>The letters that are selected.</summary>
    public TextPart? SelectedPart
    {
        get => (TextPart?)GetValue(SelectedPartProperty);
        set => SetValue(SelectedPartProperty, value);
    }

    /// <summary>The labels of the line it is in. Set before <see cref="SelectedPart"/>.</summary>
    public IReadOnlyList<IPartOfSelection> InItsLine { get; set; } = [];
}
