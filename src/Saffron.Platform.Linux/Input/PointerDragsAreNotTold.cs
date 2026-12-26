namespace Saffron.Platform.Linux.Input;

/// <summary>
/// MAUI's pointer and pan gestures say neither whether Shift is held nor where a held pointer is in a view that moves under it (feature 0044: the terminal's
/// lines, and the splitter that moves with the drawer). GTK's drag gesture does. It claims nothing, so what is in the widget works as before, and a
/// press on a scroll bar is the bar's. Stays until MAUI has such a gesture.
/// </summary>
public static class PointerDragsAreNotTold
{
    private const uint PrimaryButton = 1;
    private const int DoublePress = 2;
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
        Gtk.GestureDrag drag = Gtk.GestureDrag.New();
        drag.SetButton(PrimaryButton);
        drag.OnDragBegin += (gesture, args) =>
        {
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

        if (doublePressed is not null)
        {
            Gtk.GestureClick click = Gtk.GestureClick.New();
            click.SetButton(PrimaryButton);
            click.OnPressed += (_, args) =>
            {
                if (args.NPress == DoublePress)
                {
                    doublePressed();
                }
            };
            widget.AddController(click);
        }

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
            double windowY = y;
            if (widget.GetRoot() is Gtk.Widget root && widget.TranslateCoordinates(root, x, y, out _, out double inWindow))
            {
                windowY = inWindow;
            }

            told(x, y, windowY, gesture.GetCurrentEventState().HasFlag(Gdk.ModifierType.ShiftMask));
        }
    }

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
