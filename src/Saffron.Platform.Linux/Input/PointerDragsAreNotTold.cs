namespace Saffron.Platform.Linux.Input;

/// <summary>
/// MAUI's pointer and pan gestures say neither whether Shift is held nor where a held pointer is in a view that moves under it (feature 0044: the terminal's
/// lines, and the splitters that move with the drawer and the panel). GTK's drag gesture does. It claims nothing, so what is in the widget works as before, and a
/// press on a scroll bar is the bar's. Stays until MAUI has such a gesture.
/// </summary>
public static class PointerDragsAreNotTold
{
    private const uint PrimaryButton = 1;

    // GTK's own distance for a double click, in pixels.
    private const double DoublePressDistance = 5;

    /// <summary>The cursors of what is dragged to resize rows, and columns.</summary>
    public const string RowResizeCursor = "row-resize";
    public const string ColumnResizeCursor = "col-resize";

    /// <summary>Told of the pointer from the widget's corner, from the window's, and whether Shift is held.</summary>
    public delegate void Spot(double x, double y, double windowX, double windowY, bool shift);

    /// <summary>Call once per widget, on the UI thread.</summary>
    public static void Attach(Gtk.Widget widget, Spot began, Spot moved, Action ended, Action? doublePressed, string? cursor)
    {
        ArgumentNullException.ThrowIfNull(widget);
        ArgumentNullException.ThrowIfNull(began);
        ArgumentNullException.ThrowIfNull(moved);
        ArgumentNullException.ThrowIfNull(ended);
        if (cursor is not null)
        {
            widget.SetCursorFromName(cursor);
        }

        bool held = false;
        uint? lastPress = null;
        (double X, double Y) lastAt = default;
        Gtk.GestureDrag drag = Gtk.GestureDrag.New();
        drag.SetButton(PrimaryButton);
        drag.OnDragBegin += (gesture, args) =>
        {
            // The second press of a double one holds nothing: a move of the pointer after it must not undo what it did.
            uint now = gesture.GetCurrentEventTime();
            (double X, double Y) at = InWindow(widget, args.StartX, args.StartY);
            if (doublePressed is not null && lastPress is { } before && now - before <= (uint)(widget.GetSettings().GtkDoubleClickTime) && Math.Abs(at.X - lastAt.X) <= DoublePressDistance && Math.Abs(at.Y - lastAt.Y) <= DoublePressDistance)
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

        void Tell(Spot told, Gtk.Gesture gesture, double x, double y)
        {
            (double windowX, double windowY) = InWindow(widget, x, y);
            told(x, y, windowX, windowY, gesture.GetCurrentEventState().HasFlag(Gdk.ModifierType.ShiftMask));
        }
    }

    private static (double X, double Y) InWindow(Gtk.Widget widget, double x, double y) =>
        widget.GetRoot() is Gtk.Widget root && widget.TranslateCoordinates(root, x, y, out double inWindowX, out double inWindowY) ? (inWindowX, inWindowY) : (x, y);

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
