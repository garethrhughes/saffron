using System.Globalization;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Platforms.Linux.Gtk4.Handlers;
using Saffron.Contracts.Windowing;

namespace Saffron.Platform.Linux.Input;

/// <summary>
/// A MAUI layout, border or scroll view on this backend is a GTK widget that takes no keyboard focus, and every
/// button inside it is a Tab stop of its own: a file list of thirty rows is thirty stops, and a diff cannot be reached
/// from the keyboard at all (feature 0005, section 10.4). This makes one such widget a single stop: the widget itself
/// is focusable, nothing inside it can take focus (a click still activates a button), a focus ring is drawn inside
/// its edge while it has keyboard focus, and the head is told when focus enters and leaves it. The keys themselves
/// arrive through <see cref="Gtk4KeyboardService"/>, which sees every key before the focused widget does.
/// Delete when MAUI has a focusable container and a key API the backend maps.
/// </summary>
public static class ContainersAreNotKeyboardStops
{
    /// <summary>The stylesheet class a stop carries.</summary>
    public const string CssClass = "sf-key-stop";

    /// <summary>The class of a stop whose ring is drawn outside its edge, as a button's is.</summary>
    public const string RingOutsideClass = "sf-ring-outside";

    /// <summary>Saffron.UI's <c>ControlClasses.RingInside</c>: a part read by itself that reaches the window's edge.</summary>
    public const string RingInsideClass = "ring-inside";

    /// <summary>The class of a stop with others in it (<see cref="IHoldsStops"/>): its ring is its own, and not there while one of them has the focus.</summary>
    public const string HoldsStopsClass = "sf-holds-stops";

    // A key of its own: the mapper runs it when the handler is given its view, and never for a property.
    private const string ReadKey = "SaffronReadPart";

    private const string PassedKey = "SaffronPassedScroller";

    private static readonly Corrections.OncePerInstance<Gtk.Widget> Told = new();

    /// <summary>Just above the corrections' stylesheet, whose reset would otherwise take the ring away.</summary>
    private const uint Priority = Corrections.Gtk4Stylesheet.Priority + 1;

    /// <summary>Makes <paramref name="widget"/> one keyboard stop. Call once per widget, on the UI thread.</summary>
    /// <param name="focusChanged">Told true when keyboard focus enters the widget, false when it leaves.</param>
    /// <param name="ringOutside">True to draw the ring outside the widget's edge (the scope group, DQ-7).</param>
    public static void Attach(Gtk.Widget widget, Action<bool> focusChanged, bool ringOutside = false)
    {
        ArgumentNullException.ThrowIfNull(widget);
        ArgumentNullException.ThrowIfNull(focusChanged);
        widget.SetFocusable(true);
        widget.SetCanFocus(true);
        for (Gtk.Widget? child = widget.GetFirstChild(); child is not null; child = child.GetNextSibling())
        {
            child.SetCanFocus(false);
        }

        widget.AddCssClass(CssClass);
        if (ringOutside)
        {
            widget.AddCssClass(RingOutsideClass);
        }

        Gtk.EventControllerFocus focus = Gtk.EventControllerFocus.New();
        focus.OnEnter += (_, _) => focusChanged(true);
        focus.OnLeave += (_, _) => focusChanged(false);
        widget.AddController(focus);
    }

    /// <summary>
    /// Makes a border the UI marks as read by itself a stop before the buttons in it, which stay stops (issue #86): GTK gives a focusable widget the
    /// keyboard first and what is in it after that. Its ring is outside its edge, unless it is in the class <see cref="RingInsideClass"/>.
    /// </summary>
    /// <param name="isRead">Whether the view is such a part; asked as its handler is given its view.</param>
    /// <param name="focusChanged">Told when the focus comes to the border itself or goes from it, for one that uses keys (a reply's table); what is in it doesn't count.</param>
    public static void Register(Func<BindableObject, bool> isRead, Action<BindableObject, bool>? focusChanged = null)
    {
        // A scroller is a stop of its own in GTK. One in the class no-stop scrolls something that is one already (a reply's table).
        ScrollViewHandler.Mapper.AppendToMapping(PassedKey, (handler, view) =>
        {
            if (view is ScrollView { StyleClass: { } classes } && classes.Contains(Corrections.SelectableLabelHandler.NoStopClass))
            {
                Func<BindableObject?> scroller = Corrections.FieldOfHandler.Of(handler);
                Corrections.SelectableLabelHandler.PassBy(handler.PlatformView, () => scroller() is IHoldsStops { HoldsStops: true });

                // GTK draws a bar over what it scrolls only while the pointer is near, and nothing else says that a table goes on. This one is under
                // the table, in room of its own, whenever the table is wider than its place.
                handler.PlatformView?.SetOverlayScrolling(false);
                handler.PlatformView?.AddCssClass(Corrections.Gtk4Stylesheet.LastingBarClass);
                if (view is ScrollView { Orientation: ScrollOrientation.Vertical })
                {
                    // Beside a box of text at most so high (feature 0047): the text is as wide as the box, so nothing of it is ever to the side.
                    handler.PlatformView?.SetPolicy(Gtk.PolicyType.Never, Gtk.PolicyType.Automatic);
                    return;
                }

                handler.PlatformView?.SetPolicy(Gtk.PolicyType.Automatic, Gtk.PolicyType.Never);
                LeaveTheWheel(handler.PlatformView?.GetHscrollbar());
            }
        });
        ScrollViewHandler.Mapper.AppendToMapping(nameof(IHoldsStops.HoldsStops), (handler, view) =>
        {
            // GTK's scroller takes the keyboard itself only when nothing in it does: with a link in the table it is a way in, and no stop.
            if (view is IHoldsStops holder)
            {
                handler.PlatformView?.SetCanFocus(holder.HoldsStops);
            }
        });
        BorderHandler.Mapper.AppendToMapping(ReadKey, (handler, view) =>
        {
            if (view is BindableObject part && isRead(part) && handler.PlatformView is Gtk.Widget widget)
            {
                widget.SetFocusable(true);
                widget.AddCssClass(CssClass);
                if (view is not Border { StyleClass: { } classes } || !classes.Contains(RingInsideClass))
                {
                    widget.AddCssClass(RingOutsideClass);
                }

                if (view is IHoldsStops)
                {
                    widget.AddCssClass(HoldsStopsClass);
                }

                if (focusChanged is not null && Told.TryClaim(widget))
                {
                    TellFocus(widget, Corrections.FieldOfHandler.Of(handler), focusChanged);
                }
            }
        });
    }

    /// <summary>
    /// GTK's bar takes a wheel that turns up or down for its own way, sideways, and keeps it at its end: the thread stood still under the pointer (review of
    /// feature 0041, M-1). Without that controller the wheel goes on to the scroller round the bar, which takes what is sideways (a tilt, Shift) and leaves
    /// the rest to the thread, as it does over the table itself. A drag is another controller's.
    /// </summary>
    internal static void LeaveTheWheel(Gtk.Widget? bar)
    {
        for (Gtk.Widget? part = bar?.GetFirstChild(); part is not null; part = part.GetNextSibling())
        {
            Gio.ListModel controllers = part.ObserveControllers();
            for (uint index = 0; index < controllers.GetNItems(); index++)
            {
                if (controllers.GetObject(index) is Gtk.EventControllerScroll wheel)
                {
                    wheel.SetPropagationPhase(Gtk.PropagationPhase.None);
                }
            }
        }
    }

    private static void TellFocus(Gtk.Widget widget, Func<BindableObject?> view, Action<BindableObject, bool> focusChanged)
    {
        bool had = false;
        widget.OnStateFlagsChanged += (sender, _) =>
        {
            bool has = sender.GetStateFlags().HasFlag(Gtk.StateFlags.Focused);
            if (has != had && view() is { } there)
            {
                focusChanged(there, has);
            }

            had = has;
        };
    }

    /// <summary>
    /// The one rule a stop needs: the focus ring, drawn inside the widget's edge so a list that reaches the window's
    /// edge still shows it. The colour (a CSS colour) and width are the head's (DELTA-2026-12-01-design-answers.md,
    /// item 1: inset, as for a control that touches the window's edge). A stop that asks for it draws the ring
    /// <paramref name="ringGap"/> outside its edge instead, as a button does (DQ-7, 2026-12-07).
    /// </summary>
    public static string BuildCss(string ringColour, double ringWidth, double ringGap) => string.Create(
        CultureInfo.InvariantCulture,
        $".{CssClass} {{ outline: none; }}\n.{CssClass}:focus-visible {{ outline: {ringWidth}px solid {ringColour}; outline-offset: -{ringWidth}px; }}\n"
        + $".{CssClass}.{RingOutsideClass}:focus-visible {{ outline-offset: {ringGap}px; }}\n"
        + $".{CssClass}.{HoldsStopsClass}:focus-visible:not(:focus) {{ outline: none; }}\n");

    /// <summary>Loads <paramref name="css"/> for the default display. Call once, on the UI thread.</summary>
    public static void LoadCss(string css, Action<string> onParsingError)
    {
        ArgumentNullException.ThrowIfNull(onParsingError);
        Gtk.CssProvider provider = Gtk.CssProvider.New();
        provider.OnParsingError += (_, args) => onParsingError(args.Error.Message ?? string.Empty);
        provider.LoadFromString(css);
        Gtk.StyleContext.AddProviderForDisplay(Gdk.Display.GetDefault()!, provider, Priority);
    }
}
