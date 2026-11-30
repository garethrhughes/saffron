namespace Saffron.Platform.Linux.Windowing;

/// <summary>
/// Makes a widget behave like a title bar: drag to move, double-click to maximise or restore, right-click for
/// the window menu. This is what <c>Gtk.WindowHandle</c> does, done with two controllers so the MAUI widget
/// tree is left as it is. Presses on an interactive child are left to the child.
/// </summary>
public static class Gtk4WindowDragRegion
{
    private const uint AnyButton = 0;
    private const uint PrimaryButton = 1;
    private const uint SecondaryButton = 3;
    private const int DoubleClick = 2;

    // GTK's own drag threshold for a window handle.
    private const double DragThreshold = 8;

    private const string ToggleMaximisedAction = "window.toggle-maximized";

    public static void Attach(Gtk.Widget region, Gtk.Window window, Func<Gtk.Widget, bool> isInteractive)
    {
        bool OnInteractiveChild(double x, double y)
        {
            // Backend gap 21: presses outside the region's own box were seen arriving here, so check the box.
            if (x < 0 || y < 0 || x >= region.GetWidth() || y >= region.GetHeight())
            {
                return true;
            }

            for (Gtk.Widget? hit = region.Pick(x, y, Gtk.PickFlags.Default); hit is not null && hit != region; hit = hit.GetParent())
            {
                if (hit is Gtk.Button || isInteractive(hit))
                {
                    return true;
                }
            }

            return false;
        }

        Gtk.GestureClick click = Gtk.GestureClick.New();
        click.SetButton(AnyButton);
        click.OnPressed += (gesture, args) =>
        {
            if (OnInteractiveChild(args.X, args.Y))
            {
                return;
            }

            uint button = gesture.GetCurrentButton();
            if (button == SecondaryButton && window.GetSurface() is Gdk.Toplevel toplevel && gesture.GetCurrentEvent() is { } pressEvent)
            {
                toplevel.ShowWindowMenu(pressEvent);
                gesture.SetState(Gtk.EventSequenceState.Claimed);
            }
            else if (button == PrimaryButton && args.NPress == DoubleClick)
            {
                region.ActivateAction(ToggleMaximisedAction, null);
                gesture.SetState(Gtk.EventSequenceState.Claimed);
            }
        };
        region.AddController(click);

        Gtk.GestureDrag drag = Gtk.GestureDrag.New();
        drag.SetButton(PrimaryButton);
        bool moving = false;
        bool blocked = false;
        drag.OnDragBegin += (_, args) =>
        {
            moving = false;
            blocked = OnInteractiveChild(args.StartX, args.StartY);
        };
        drag.OnDragUpdate += (gesture, args) =>
        {
            if (moving || blocked || Math.Abs(args.OffsetX) + Math.Abs(args.OffsetY) < DragThreshold)
            {
                return;
            }

            if (window.GetSurface() is not Gdk.Toplevel toplevel || gesture.GetDevice() is not { } device)
            {
                return;
            }

            gesture.GetStartPoint(out double startX, out double startY);
            region.TranslateCoordinates(window, startX, startY, out double windowX, out double windowY);
            window.GetSurfaceTransform(out double surfaceX, out double surfaceY);
            moving = true;
            gesture.SetState(Gtk.EventSequenceState.Claimed);
            toplevel.BeginMove(device, (int)PrimaryButton, windowX + surfaceX, windowY + surfaceY, gesture.GetCurrentEventTime());
        };
        region.AddController(drag);
    }
}
