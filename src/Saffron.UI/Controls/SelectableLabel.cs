using Microsoft.Maui.Controls;

namespace Saffron.UI.Controls;

/// <summary>
/// A label whose text the user can select and copy (messages, diffs, JSON). MAUI's <see cref="Label"/> has
/// no selection, so each head registers a handler for this type that turns it on natively.
/// </summary>
public sealed class SelectableLabel : Label
{
}
