using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Saffron.Contracts.Input;
using Saffron.UI.Controls;
using Saffron.UI.Design;

namespace Saffron.UI.Selecting;

/// <summary>Puts the menu of a text where it was asked for (feature 0048, part 2), in the thread or in a dialog.</summary>
internal static class TextMenuCorner
{
    /// <summary>
    /// Its corner where the press was or the keys are, moved in where it has no room; the keyboard goes into it. How high it is is known once it is laid out: asked before that,
    /// GTK's rows say up to three times as much. So it is laid out unseen for a frame, where it has all the room there is.
    /// </summary>
    /// <param name="within">What <paramref name="view"/> lies over, all of it.</param>
    /// <param name="main">What the menu is over when it doesn't say.</param>
    public static void Show(ThreadTextMenu menu, PopupMenuView view, View within, View main, IKeyboardService keyboard)
    {
        const double least = Metrics.PopupMenu.WindowMargin;
        view.Opacity = 0;
        view.Margin = new Thickness(least, least, 0, 0);
        IReadOnlyList<PopupMenuItem> items = menu.Items;
        keyboard.AfterPaint(() =>
        {
            // Closed since, or opened again.
            if (!menu.IsOpen || !ReferenceEquals(menu.Items, items))
            {
                return;
            }

            (double x, double y) = (menu.At.X, menu.At.Y);
            for (VisualElement? at = menu.Over ?? main; at is not null && !ReferenceEquals(at, within); at = at.Parent as VisualElement)
            {
                (x, y) = (x + at.X, y + at.Y);
            }

            view.Margin = new Thickness(
                Math.Clamp(x, least, Math.Max(least, within.Width - view.Width - least)), Math.Clamp(y, least, Math.Max(least, within.Height - view.Height - least)), 0, 0);
            view.Opacity = 1;
            view.FocusFirst();
        });
    }
}
