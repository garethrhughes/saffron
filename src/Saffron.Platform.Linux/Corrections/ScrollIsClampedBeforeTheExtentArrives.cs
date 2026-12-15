using Microsoft.Maui;
using Microsoft.Maui.Platforms.Linux.Gtk4.Handlers;

namespace Saffron.Platform.Linux.Corrections;

/// <summary>The decision of <see cref="ScrollIsClampedBeforeTheExtentArrives"/>, with no widget in it.</summary>
public sealed class ShortScroll
{
    // GTK positions are whole pixels: this much short still counts as landed.
    private const double Tolerance = 0.5;

    private double? _owed;
    private double _last;

    /// <summary>A scroll to <paramref name="wanted"/> was asked for and the adjustment ended at <paramref name="landed"/>.</summary>
    public void Asked(double wanted, double landed)
    {
        _owed = landed < wanted - Tolerance ? wanted : null;
        _last = landed;
    }

    /// <summary>The adjustment's value changed. A move up is the user (or a shrinking extent): what was owed is dropped.</summary>
    public void Moved(double value)
    {
        if (_owed is { } owed && (value < _last - Tolerance || value >= owed - Tolerance))
        {
            _owed = null;
        }

        _last = value;
    }

    /// <summary>The adjustment's extent changed: the value to scroll to now, or null when nothing is owed or it cannot go further.</summary>
    public double? ExtentChanged(double value, double upper, double pageSize)
    {
        if (_owed is not { } owed)
        {
            return null;
        }

        double reach = Math.Min(owed, Math.Max(0, upper - pageSize));
        if (reach <= value + Tolerance)
        {
            return null;
        }

        if (reach >= owed - Tolerance)
        {
            _owed = null;
        }

        return reach;
    }
}

/// <summary>
/// Feature 0027 (the owner's report, 2026-12-15: "I have to manually scroll the window to see the prompt"). The backend's
/// <c>ScrollViewHandler</c> sets a programmatic scroll on the scrolled window's adjustment at once, but MAUI has laid the
/// content out at its new height before GTK has allocated it, so the adjustment's upper is still the old one and GTK clamps
/// the scroll short; nothing asks again. The transcript then stopped one change short of its end, with the card that waits
/// for the user under the fold. This remembers a scroll that was clamped short and finishes it when the adjustment's extent
/// changes, unless the user moved up first. Delete when the backend applies a scroll after the content's allocation.
/// </summary>
public static class ScrollIsClampedBeforeTheExtentArrives
{
    private static readonly OncePerInstance<Gtk.Adjustment> Watched = new();
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Gtk.Adjustment, ShortScroll> Scrolls = [];

    public static void Register() =>
        ScrollViewHandler.CommandMapper.AppendToMapping(nameof(IScrollView.RequestScrollTo), (handler, _, request) =>
        {
            // Runs after the backend's own mapping: the adjustment already holds where the scroll landed.
            if (request is not ScrollToRequest asked || handler.PlatformView is not Gtk.ScrolledWindow scroller
                || scroller.GetVadjustment() is not { } adjustment)
            {
                return;
            }

            Of(adjustment).Asked(asked.VerticalOffset, adjustment.GetValue());
        });

    private static ShortScroll Of(Gtk.Adjustment adjustment)
    {
        ShortScroll scroll = Scrolls.GetValue(adjustment, _ => new ShortScroll());
        if (Watched.TryClaim(adjustment))
        {
            adjustment.OnValueChanged += (_, _) => scroll.Moved(adjustment.GetValue());
            adjustment.OnChanged += (_, _) =>
            {
                if (scroll.ExtentChanged(adjustment.GetValue(), adjustment.GetUpper(), adjustment.GetPageSize()) is { } value)
                {
                    adjustment.SetValue(value);
                }
            };
        }

        return scroll;
    }
}
