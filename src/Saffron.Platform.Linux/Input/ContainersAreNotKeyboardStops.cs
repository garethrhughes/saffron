using System.Globalization;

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

    /// <summary>Just above the corrections' stylesheet, whose reset would otherwise take the ring away.</summary>
    private const uint Priority = Corrections.Gtk4Stylesheet.Priority + 1;

    /// <summary>Makes <paramref name="widget"/> one keyboard stop. Call once per widget, on the UI thread.</summary>
    /// <param name="focusChanged">Told true when keyboard focus enters the widget, false when it leaves.</param>
    /// <param name="ringOutside">True to draw the ring outside the widget's edge (the scope group, DQ-7).</param>
    /// <param name="focusVisibleChanged">
    /// Told whether the widget's focus is shown (GTK's focus-visible: reached with the keyboard, not a click) each time that
    /// changes (feature 0027, round 3); null for none.
    /// </param>
    public static void Attach(Gtk.Widget widget, Action<bool> focusChanged, bool ringOutside = false, Action<bool>? focusVisibleChanged = null)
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
        if (focusVisibleChanged is not null)
        {
            bool shown = false;
            widget.OnStateFlagsChanged += (sender, _) =>
            {
                Gtk.StateFlags flags = sender.GetStateFlags();
                bool now = flags.HasFlag(Gtk.StateFlags.Focused) && flags.HasFlag(Gtk.StateFlags.FocusVisible);
                if (now != shown)
                {
                    shown = now;
                    focusVisibleChanged(now);
                }
            };
        }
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
        + $".{CssClass}.{RingOutsideClass}:focus-visible {{ outline-offset: {ringGap}px; }}\n");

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
