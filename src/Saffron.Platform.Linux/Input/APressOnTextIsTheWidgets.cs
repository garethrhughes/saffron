namespace Saffron.Platform.Linux.Input;

/// <summary>What a press is to the one who listens for texts.</summary>
public enum PressTaken
{
    No,

    /// <summary>What was pressed has it too, until a move of the pointer takes it.</summary>
    Later,

    Now,
}

/// <summary>
/// A press goes to the widget under it: a label selects its own text, a button is pressed. MAUI has no gesture that is told first and can take the press from what is under
/// it, as a selection over a thread's rows must (feature 0048, AC-2 and AC-6). A GTK drag gesture in the capture phase does: once it claims the press, no button, link or label
/// in the widget is told that it ended. Stays until MAUI has such a gesture.
/// </summary>
public static class APressOnTextIsTheWidgets
{
    // GTK's own distance for a double click, in pixels.
    private const double SamePlace = 5;

    /// <summary>Where the pointer is from the widget's corner and the window's top, whether Shift is held, and which press in a row it is.</summary>
    public delegate PressTaken Press(double x, double y, double windowY, bool shift, int count);

    /// <summary>The pointer moved with the button held. True takes the press from what is under it.</summary>
    public delegate bool Move(double x, double y, double windowY, bool shift);

    /// <summary>Call once per widget, on the UI thread.</summary>
    /// <param name="broken">The press is over and its release was never seen: another program took the pointer, or the window lost it.</param>
    public static void Attach(Gtk.Widget widget, Press pressed, Move moved, Action released, Action broken)
    {
        ArgumentNullException.ThrowIfNull(widget);
        ArgumentNullException.ThrowIfNull(pressed);
        ArgumentNullException.ThrowIfNull(moved);
        ArgumentNullException.ThrowIfNull(released);
        ArgumentNullException.ThrowIfNull(broken);
        bool held = false;
        bool taken = false;
        PressesInARow presses = new();
        Gtk.Window? watched = null;
        Gtk.GestureDrag drag = Gtk.GestureDrag.New();
        drag.SetButton(Gdk.Constants.BUTTON_PRIMARY);
        drag.SetPropagationPhase(Gtk.PropagationPhase.Capture);
        drag.OnDragBegin += (gesture, args) =>
        {
            WatchWindow();
            Gdk.ModifierType state = gesture.GetCurrentEventState();
            int count = presses.Next(gesture.GetCurrentEventTime(), args.StartX, InWindow(widget, args.StartX, args.StartY), (uint)widget.GetSettings().GtkDoubleClickTime);
            (held, taken) = (false, false);
            if (IsOnScrollBar(widget, args.StartX, args.StartY))
            {
                return;
            }

            PressTaken press = pressed(args.StartX, args.StartY, InWindow(widget, args.StartX, args.StartY), state.HasFlag(Gdk.ModifierType.ShiftMask), count);
            held = press != PressTaken.No;
            if (press == PressTaken.Now)
            {
                Take();
            }
        };
        drag.OnDragUpdate += (gesture, args) =>
        {
            if (!held || !gesture.GetStartPoint(out double startX, out double startY))
            {
                return;
            }

            // The button is up, and nobody was told.
            Gdk.ModifierType state = gesture.GetCurrentEventState();
            if (!state.HasFlag(Gdk.ModifierType.Button1Mask))
            {
                Break();
                return;
            }

            (double x, double y) = (startX + args.OffsetX, startY + args.OffsetY);
            if (moved(x, y, InWindow(widget, x, y), state.HasFlag(Gdk.ModifierType.ShiftMask)) && !taken)
            {
                Take();
            }
        };
        drag.OnDragEnd += (_, _) =>
        {
            if (held)
            {
                held = false;
                released();
            }
        };

        // Told before the end of the drag, which comes for this too.
        drag.OnCancel += (_, _) => Break();
        widget.AddController(drag);

        void Take()
        {
            taken = true;
            _ = drag.SetState(Gtk.EventSequenceState.Claimed);
        }

        void Break()
        {
            if (held)
            {
                held = false;
                broken();
            }
        }

        void WatchWindow()
        {
            if (watched is null && widget.GetRoot() is Gtk.Window window)
            {
                watched = window;
                window.OnNotify += (_, args) =>
                {
                    if (args.Pspec.GetName() == Gtk.Window.IsActivePropertyDefinition.UnmanagedName && !window.GetIsActive())
                    {
                        Break();
                    }
                };
            }
        }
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

    /// <summary>Counts presses made soon after each other at one place in the window, as a gesture that isn't a click's isn't told.</summary>
    internal sealed class PressesInARow
    {
        private uint _at;
        private (double X, double Y) _place;
        private int _count;

        public int Next(uint now, double x, double y, uint within)
        {
            bool goesOn = _count > 0 && now - _at <= within && Math.Abs(x - _place.X) <= SamePlace && Math.Abs(y - _place.Y) <= SamePlace;
            (_at, _place, _count) = (now, (x, y), goesOn ? _count + 1 : 1);
            return _count;
        }
    }
}
