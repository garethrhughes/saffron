using Microsoft.Maui.Controls;
using Saffron.Contracts.Windowing;

namespace Saffron.UI.Controls;

/// <summary>
/// A label whose text the user can select and copy (messages, diffs, JSON). MAUI's <see cref="Label"/> has
/// no selection, so each head registers a handler for this type that turns it on natively.
/// </summary>
public sealed class SelectableLabel : Label, IPressableText
{
    public static readonly BindableProperty PressablePartsProperty =
        BindableProperty.Create(nameof(PressableParts), typeof(IPressableParts), typeof(SelectableLabel), null);

    /// <summary>The parts of the text that can be pressed (a reply's links); the rest is selected as ever, and so are they. On Linux, LabelPartsCannotBePressed.</summary>
    public IPressableParts? PressableParts
    {
        get => (IPressableParts?)GetValue(PressablePartsProperty);
        set => SetValue(PressablePartsProperty, value);
    }
}
