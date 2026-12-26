namespace Saffron.Platform.Linux.Input;

/// <summary>
/// MAUI's pointer and pan gestures say neither whether Shift is held nor where a held pointer is in a view that moves under it (feature 0044: the terminal's
/// lines, and the splitter that moves with the drawer). GTK's drag gesture does. It claims nothing, so what is in the widget works as before, and a
/// press on a scroll bar is the bar's. Stays until MAUI has such a gesture.
/// </summary>
public static class PointerDragsAreNotTold
{
    private const uint PrimaryButton = 1;

    // GTK's own distance for a double click, in pixels.
    private const double DoublePressDistance = 5;
    private const string RowResizeCursor = "row-resize";

    /// <summary>Told of the pointer from the widget's corner, from the window's top, and whether Shift is held.</summary>
    public delegate void Spot(double x, double y, double windowY, bool shift);

    /// <summary>Call once per widget, on the UI thread.</summary>
    public static void Attach(Gtk.Widget widget, Spot began, Spot moved, Action ended, Action? doublePressed, bool resizesRows)
    {
        ArgumentNullException.ThrowIfNull(widget);
        ArgumentNullException.ThrowIfNull(began);
        ArgumentNullException.ThrowIfNull(moved);
        ArgumentNullException.ThrowIfNull(ended);
        if (resizesRows)
        {
            widget.SetCursorFromName(RowResizeCursor);
        }

        bool held = false;
        uint? lastPress = null;
        double lastAt = 0;
        Gtk.GestureDrag drag = Gtk.GestureDrag.New();
        drag.SetButton(PrimaryButton);
        drag.OnDragBegin += (gesture, args) =>
        {
            // The second press of a double one holds nothing: a move of the pointer after it must not undo what it did.
            uint now = gesture.GetCurrentEventTime();
            double at = InWindow(widget, args.StartX, args.StartY);
            if (doublePressed is not null && lastPress is { } before && now - before <= (uint)(widget.GetSettings().GtkDoubleClickTime) && Math.Abs(at - lastAt) <= DoublePressDistance)
            {
                lastPress = null;
                doublePressed();
                return;
            }

            (lastPress, lastAt) = (now, at);
            held = !IsOnScrollBar(widget, args.StartX, args.StartY);
            if (held)
            {
                Tell(began, gesture, args.StartX, args.StartY);
            }
        };
        drag.OnDragUpdate += (gesture, args) =>
        {
            if (held && gesture.GetStartPoint(out double startX, out double startY))
            {
                Tell(moved, gesture, startX + args.OffsetX, startY + args.OffsetY);
            }
        };
        drag.OnDragEnd += (_, _) => End();
        drag.OnCancel += (_, _) => End();
        widget.AddController(drag);

        void End()
        {
            if (held)
            {
                held = false;
                ended();
            }
        }

        void Tell(Spot told, Gtk.Gesture gesture, double x, double y) =>
            told(x, y, InWindow(widget, x, y), gesture.GetCurrentEventState().HasFlag(Gdk.ModifierType.ShiftMask));
    }

    private static double InWindow(Gtk.Widget widget, double x, double y) =>
        widget.GetRoot() is Gtk.Widget root && widget.TranslateCoordinates(root, x, y, out _, out double inWindow) ? inWindow : y;

    private static bool IsOnScrollBar(Gtk.Widget widget, double x, double y)
    {
        for (Gtk.Widget? hit = widget.Pick(x, y, Gtk.PickFlags.Default); hit is not null && !ReferenceEquals(hit, widget); hit = hit.GetParent())
        {
            if (hit is Gtk.Scrollbar)
            {
                return true;
            }
        }

        return false;
    }
}
