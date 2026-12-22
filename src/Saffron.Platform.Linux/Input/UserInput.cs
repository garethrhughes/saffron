namespace Saffron.Platform.Linux.Input;

/// <summary>
/// Says when the user presses a key or a pointer button in the window (infosec over feature 0037's stream C, L-3): what tells a
/// person at the window apart from a program on the session bus that raised it.
/// </summary>
public static class UserInput
{
    /// <summary>Call once, on the UI thread. Both controllers look before any widget does and take nothing.</summary>
    public static void Watch(Gtk.Window window, Action acted)
    {
        ArgumentNullException.ThrowIfNull(window);
        ArgumentNullException.ThrowIfNull(acted);
        Gtk.EventControllerKey keys = Gtk.EventControllerKey.New();
        keys.SetPropagationPhase(Gtk.PropagationPhase.Capture);
        keys.OnKeyPressed += (_, _) =>
        {
            acted();
            return false;
        };
        window.AddController(keys);

        Gtk.GestureClick pointer = Gtk.GestureClick.New();
        pointer.SetButton(0);
        pointer.SetPropagationPhase(Gtk.PropagationPhase.Capture);
        pointer.OnPressed += (_, _) => acted();
        window.AddController(pointer);
    }
}
