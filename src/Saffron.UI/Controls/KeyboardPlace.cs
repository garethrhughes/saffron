using Microsoft.Maui;
using Microsoft.Maui.Controls;

namespace Saffron.UI.Controls;

/// <summary>
/// The view the keyboard is on, and what it showed then (feature 0041, AC-14). A list uses its views again: by the time the focus is to come back, the same view can
/// be another row's, or hidden, and the focus would go to another link or take the list to its other end.
/// </summary>
internal sealed class KeyboardPlace
{
    private readonly VisualElement _root;
    private readonly VisualElement _view;
    private readonly object? _row;
    private readonly object? _shows;

    private KeyboardPlace(VisualElement root, VisualElement view)
    {
        (_root, _view, _row, _shows) = (root, view, view.BindingContext, KeyboardFocus.GetShows(view));
    }

    /// <summary>The innermost view with the keyboard, of the whole page <paramref name="view"/> is on; null when no view of it says so.</summary>
    public static KeyboardPlace? Around(VisualElement view)
    {
        VisualElement root = view;
        while (root.Parent is VisualElement parent)
        {
            root = parent;
        }

        VisualElement? found = null;
        for (VisualElement? next = Holder([root]); next is not null; next = Holder(((IVisualTreeElement)found).GetVisualChildren()))
        {
            found = next;
        }

        return found is null ? null : new KeyboardPlace(root, found);

        static VisualElement? Holder(IEnumerable<object> views) => views.OfType<VisualElement>().FirstOrDefault(KeyboardFocus.IsIn);
    }

    /// <summary>Whether the view is still shown, for the same row and with the same thing in it.</summary>
    public bool IsStill
    {
        get
        {
            if (!Equals(_view.BindingContext, _row) || !Equals(KeyboardFocus.GetShows(_view), _shows))
            {
                return false;
            }

            VisualElement at = _view;
            while (at.IsVisible && at.Parent is VisualElement parent)
            {
                at = parent;
            }

            return at.IsVisible && ReferenceEquals(at, _root);
        }
    }
}
