using Microsoft.Maui.Controls;
using Saffron.UI.Controls;

namespace Saffron.UI.Threads;

/// <summary>
/// Whether the view has just moved to a button of a card: Tab brings one of a card higher than the thread's place into view as it gives it the keyboard, and what is
/// pressed next was typed before the user saw it (feature 0044, AC-3).
/// </summary>
internal static class ButtonsSeen
{
    /// <param name="row">The card's row view; <paramref name="before"/> and <paramref name="now"/> are what was and is shown of it, from its top.</param>
    public static bool AnyComesIntoView(View row, IEnumerable<ContentButton> buttons, (double Top, double Bottom) before, (double Top, double Bottom) now) =>
        buttons.Any(button =>
        {
            if (!button.IsVisible || button.Height <= 0)
            {
                return false;
            }

            double top = 0;
            for (Element? at = button; at is VisualElement part && !ReferenceEquals(part, row); at = at.Parent)
            {
                top += part.Y;
            }

            // More of it than was seen: a button cut by the view's edge has not been seen whole.
            return Seen(now) > Seen(before);

            double Seen((double Top, double Bottom) view) => Math.Max(0, Math.Min(top + button.Height, view.Bottom) - Math.Max(top, view.Top));
        });
}
