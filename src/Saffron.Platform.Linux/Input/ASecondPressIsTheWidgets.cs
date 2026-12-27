namespace Saffron.Platform.Linux.Input;

/// <summary>
/// A press of the second button goes to the widget under it: GTK's own small menu of a label opens, and a button's gesture sees it. MAUI's tap gesture for that button is told
/// after what is under it, and can't take the press (feature 0048, AC-6c: a thread's menu over labels, links and buttons). A GTK click gesture in the capture phase is told
/// first; once it claims the press, nothing in the widget has it. Stays until MAUI has such a gesture.
/// </summary>
public static class ASecondPressIsTheWidgets
{
    /// <summary>Call once per widget, on the UI thread.</summary>
    /// <param name="pressed">Told where the pointer is, from the widget's corner and the window's top. True takes the press from what is under it.</param>
    public static void Attach(Gtk.Widget widget, Func<double, double, double, bool> pressed)
    {
        ArgumentNullException.ThrowIfNull(widget);
        ArgumentNullException.ThrowIfNull(pressed);
        Gtk.GestureClick click = Gtk.GestureClick.New();
        click.SetButton(Gdk.Constants.BUTTON_SECONDARY);
        click.SetPropagationPhase(Gtk.PropagationPhase.Capture);
        click.OnPressed += (gesture, args) => gesture.SetState(
            pressed(args.X, args.Y, APressOnTextIsTheWidgets.InWindow(widget, args.X, args.Y)) ? Gtk.EventSequenceState.Claimed : Gtk.EventSequenceState.Denied);
        widget.AddController(click);
    }
}
