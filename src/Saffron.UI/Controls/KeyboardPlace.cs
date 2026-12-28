using Microsoft.Maui;
using Microsoft.Maui.Controls;

namespace Saffron.UI.Controls;

/// <summary>The binding context of a row whose list makes all of its rows anew when one of them changes.</summary>
internal interface IKeyboardRow
{
    /// <summary>What the row stands for, equal in the row made anew; null for one the keyboard is never on.</summary>
    object? Place { get; }
}

/// <summary>
/// The view the keyboard is on, and what it showed then (feature 0041, AC-14). A list uses its views again: by the time the focus is to come back, the same view can
/// be another row's, or hidden, and the focus would go to another link or take the list to its other end.
/// </summary>
internal sealed class KeyboardPlace
{
    // Whether two binding contexts are one row: the same one, or what a list has made anew of the same thing.
    private static bool IsSameRow(object? one, object? other) =>
        ReferenceEquals(one, other) || (one is IKeyboardRow row && other is IKeyboardRow now ? row.Place is { } place && place.Equals(now.Place) : Equals(one, other));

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
            if (!IsSameRow(_view.BindingContext, _row) || !Equals(KeyboardFocus.GetShows(_view), _shows))
            {
                return false;
            }

            return IsShown(_view);
        }
    }

    /// <summary>The view that shows the row now, where its list was made anew meanwhile; null when there is none, or the row can't be told.</summary>
    public VisualElement? Again() => _row is not IKeyboardRow ? null
        : ((IVisualTreeElement)_root).GetVisualTreeDescendants().OfType<VisualElement>()
            .FirstOrDefault(view => view.GetType() == _view.GetType() && IsSameRow(view.BindingContext, _row) && Equals(KeyboardFocus.GetShows(view), _shows) && IsShown(view));

    /// <summary>The view that shows it now: the same one, or the one made anew for its row; null when there is none.</summary>
    public VisualElement? Now => IsStill ? _view : Again();

    private bool IsShown(VisualElement view)
    {
        VisualElement at = view;
        while (at.IsVisible && at.Parent is VisualElement parent)
        {
            at = parent;
        }

        return at.IsVisible && ReferenceEquals(at, _root);
    }
}
