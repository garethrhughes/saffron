using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Platforms.Linux.Gtk4.Handlers;

namespace Saffron.Platform.Linux.Corrections;

/// <summary>The decision of <see cref="ScrollIsClampedBeforeTheExtentArrives"/>, with no widget in it.</summary>
public sealed class ShortScroll
{
    // GTK positions are whole pixels: a move up this small, from the highest point, may be rounding.
    private const double Tolerance = 0.5;

    private double? _owed;
    private double _highest;

    /// <summary>A scroll to <paramref name="wanted"/> was asked for and the adjustment ended at <paramref name="landed"/>.</summary>
    public void Asked(double wanted, double landed)
    {
        _owed = wanted;
        _highest = landed;
    }

    /// <summary>
    /// The adjustment's value changed. Any move up from the highest value since the request, slow or kinetic steps under a
    /// pixel included, is the user (or a shrinking extent): what was owed is dropped (round 2, reviewer item 3).
    /// </summary>
    public void Moved(double value)
    {
        if (value < _highest - Tolerance)
        {
            _owed = null;
        }

        _highest = Math.Max(_highest, value);
    }

    /// <summary>
    /// The adjustment's extent changed: the value to scroll to now, or null when nothing is owed or it cannot go further.
    /// Only the first change after a request is used, whether it reaches the request or not, so a much later resize cannot
    /// jump the view (round 2, infosec L-2).
    /// </summary>
    public double? ExtentChanged(double value, double upper, double pageSize)
    {
        if (_owed is not { } owed)
        {
            return null;
        }

        _owed = null;
        double reach = Math.Min(owed, Math.Max(0, upper - pageSize));
        return reach > value + Tolerance ? reach : null;
    }
}

/// <summary>
/// Feature 0027 (the owner's report, 2026-12-15: "I have to manually scroll the window to see the prompt"). The backend's
/// <c>ScrollViewHandler</c> sets a programmatic scroll on the scrolled window's adjustment at once, but MAUI has laid the
/// content out at its new height before GTK has allocated it, so the adjustment's upper is still the old one and GTK clamps
/// the scroll short; nothing asks again. The transcript then stopped one change short of its end, with the card that waits
/// for the user under the fold. This remembers a scroll that was clamped short and finishes it at the adjustment's next
/// change of extent, unless the user moved up first.
/// <para>
/// Only for a scroll view the head marks (infosec L-2): the transcript, a list that follows its end. Every other scroll
/// view is left to the backend, but for one that scrolls only sideways (feature 0050): the workflow strip and the terminal's
/// tabs bring their current item into view as they are first laid out, and stayed at their start. Delete when the backend applies a scroll after the content's allocation.
/// </para>
/// </summary>
public static class ScrollIsClampedBeforeTheExtentArrives
{
    private static readonly OncePerInstance<Gtk.Adjustment> Watched = new();
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Gtk.Adjustment, ShortScroll> Scrolls = [];

    /// <param name="marked">True for a scroll view the head opts in: the transcript.</param>
    public static void Register(Func<BindableObject, bool> marked) =>
        ScrollViewHandler.CommandMapper.AppendToMapping(nameof(IScrollView.RequestScrollTo), (handler, view, request) =>
        {
            // Runs after the backend's own mapping: the adjustment already holds where the scroll landed.
            if (request is not ScrollToRequest asked || handler.PlatformView is not Gtk.ScrolledWindow scroller)
            {
                return;
            }

            if (Corrects(view, marked) && scroller.GetVadjustment() is { } down)
            {
                Of(down).Asked(asked.VerticalOffset, down.GetValue());
            }

            if (GoesSideways(view) && scroller.GetHadjustment() is { } across)
            {
                Of(across).Asked(asked.HorizontalOffset, across.GetValue());
            }
        });

    /// <summary>True for a scroll view that scrolls only sideways.</summary>
    public static bool GoesSideways(object? view) => view is IScrollView { Orientation: ScrollOrientation.Horizontal };

    /// <summary>True only for a scroll view the head marked; every other one is left alone.</summary>
    public static bool Corrects(object? view, Func<BindableObject, bool> marked) => view is BindableObject bindable && marked(bindable);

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
