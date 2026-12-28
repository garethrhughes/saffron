namespace Saffron.Platform.Linux.Input;

/// <summary>
/// MAUI can't say whether the user sees where the keyboard is, nor ask for it. GTK draws the ring only after a key with which it moved the keyboard itself: not where Saffron moved it,
/// and no more after a press.
/// </summary>
public static class KeyboardRing
{
    public static bool IsShown(Gtk.Window window) => window.GetFocus()?.GetStateFlags().HasFlag(Gtk.StateFlags.FocusVisible) == true;

    public static void Show(Gtk.Window window)
    {
        // Off first: GTK draws it as the window's own setting changes, which can be on already, and not on what has got the keyboard since.
        window.SetFocusVisible(false);
        window.SetFocusVisible(true);
    }
}
