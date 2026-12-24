using Microsoft.Maui;
using Microsoft.Maui.Controls;

namespace Saffron.UI.Controls;

/// <summary>Where the keyboard is, for a view about to take away what may have it.</summary>
public static class KeyboardFocus
{
    /// <summary>
    /// Whether the keyboard is on a view or in it, as the platform knows it. Set once by a head whose buttons don't say so themselves (GTK4's
    /// don't set <see cref="VisualElement.IsFocused"/>); without it MAUI is asked.
    /// </summary>
    public static Func<VisualElement, bool>? IsInPlatform { get; set; }

    public static bool IsIn(VisualElement view) =>
        IsInPlatform?.Invoke(view) ?? view.IsFocused || ((IVisualTreeElement)view).GetVisualTreeDescendants().OfType<VisualElement>().Any(part => part.IsFocused);
}
