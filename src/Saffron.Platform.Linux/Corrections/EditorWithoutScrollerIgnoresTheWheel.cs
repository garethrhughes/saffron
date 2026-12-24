using Microsoft.Maui.Platforms.Linux.Gtk4.Handlers;

namespace Saffron.Platform.Linux.Corrections;

/// <summary>What a scroll event's deltas count: wheel notches, or a touchpad's surface pixels.</summary>
public enum EditorScrollUnit
{
    Wheel,
    Surface,
}

/// <summary>A text view's vertical extent: its adjustment's lower and upper bounds and its page.</summary>
public readonly record struct EditorScrollRange(double Lower, double Upper, double PageSize);

/// <summary>
/// The owner's test of 2026-12-07: <c>EditorHandler</c> gives MAUI a bare text view, so an <c>Editor</c> with no
/// <c>ScrollView</c> around it (the Markdown view of an agent file, whose box is fixed) sits in a layout panel. The text
/// view still scrolls itself (its own adjustment, which the keyboard and the caret move), but only a scrolled window turns
/// the wheel into scrolling, so the wheel and the touchpad did nothing. This adds a scroll controller to such a text view
/// that moves its adjustment as GTK's scrolled window would (<c>gtkscrolledwindow.c</c>, <c>scrolled_window_scroll</c>),
/// to whole pixels. The line gutter follows the adjustment (<see cref="EditorHasNoLineGutter"/>). An editor inside a
/// scrolled window (the composer) is left to it. Stays until the backend wraps an <c>Editor</c>'s text view in a
/// scrolled window.
/// </summary>
public static class EditorWithoutScrollerIgnoresTheWheel
{
    // A key of its own: the mapper runs it when the handler is given its view, and never for a property.
    private const string MappingKey = "SaffronEditorWheel";

    private static readonly OncePerInstance<Gtk.Widget> Attached = new();

    public static void Register() =>
        EditorHandler.Mapper.AppendToMapping(MappingKey, (handler, _) => Attach(handler.PlatformView));

    internal static void Attach(Gtk.Widget? native)
    {
        if (native is not Gtk.TextView view || !Attached.TryClaim(view))
        {
            return;
        }

        Gtk.EventControllerScroll controller = Gtk.EventControllerScroll.New(Gtk.EventControllerScrollFlags.Vertical);

        // The part of a pixel not yet scrolled, per text view, so a touchpad's small deltas add up (review 0001, 3e m5).
        double carried = 0;

        // The view is the controller's own: held here, it would never be let go.
        controller.OnScroll += (from, args) => from.GetWidget() is Gtk.TextView scrolled && Scroll(scrolled, from, args.Dy, ref carried);
        view.AddController(controller);
    }

    private static bool Scroll(Gtk.TextView view, Gtk.EventControllerScroll controller, double delta, ref double carried)
    {
        if (HasScroller(view) || view.GetVadjustment() is not { } adjustment)
        {
            return false;
        }

        EditorScrollUnit unit = controller.GetUnit() == Gdk.ScrollUnit.Surface ? EditorScrollUnit.Surface : EditorScrollUnit.Wheel;
        EditorScrollStep step = EditorWheel.Next(
            adjustment.GetValue(), delta, unit, new EditorScrollRange(adjustment.GetLower(), adjustment.GetUpper(), adjustment.GetPageSize()), carried);
        carried = step.Carried;
        adjustment.SetValue(step.Value);
        return true;
    }

    // Asked at each scroll: the text view is put in its place after the handler is given it.
    private static bool HasScroller(Gtk.Widget view)
    {
        for (Gtk.Widget? parent = view.GetParent(); parent is not null; parent = parent.GetParent())
        {
            if (parent is Gtk.ScrolledWindow)
            {
                return true;
            }
        }

        return false;
    }
}

/// <summary>Where a scroll event leaves the text view, and the part of a pixel it did not yet move, for the next event.</summary>
public readonly record struct EditorScrollStep(double Value, double Carried);

/// <summary>GTK's scrolled window's arithmetic for a scroll event, kept to whole pixels.</summary>
public static class EditorWheel
{
    // gtkscrolledwindow.c: a notch scrolls the page size to the power 2/3; surface pixels are multiplied by 2.5.
    private const double NotchExponent = 2.0 / 3.0;
    private const double SurfaceFactor = 2.5;

    public static double NextValue(double value, double delta, EditorScrollUnit unit, EditorScrollRange range) =>
        Next(value, delta, unit, range, carried: 0).Value;

    /// <summary>
    /// The next whole-pixel value, with what rounding left over carried to the next event (review 0001, 3e m5): a
    /// touchpad's deltas under half a pixel would otherwise each round to nothing. Nothing is carried past either end.
    /// </summary>
    public static EditorScrollStep Next(double value, double delta, EditorScrollUnit unit, EditorScrollRange range, double carried)
    {
        double step = unit == EditorScrollUnit.Wheel ? Math.Pow(range.PageSize, NotchExponent) : SurfaceFactor;
        double last = Math.Max(range.Lower, range.Upper - range.PageSize);

        // A whole pixel: a fractional scroll offset puts the text at a fractional y, which GTK 4.22 repaints too little.
        double wanted = value + carried + (delta * step);
        double next = Math.Round(wanted, MidpointRounding.AwayFromZero);
        double clamped = Math.Clamp(next, range.Lower, last);
        bool atAnEnd = wanted < range.Lower || wanted > last;
        return new EditorScrollStep(clamped, atAnEnd ? 0 : wanted - clamped);
    }
}
