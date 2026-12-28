namespace Saffron.Platform.Linux.Input;

/// <summary>
/// MAUI has no way to keep the keyboard out of a part of the window but to disable it, which changes how it looks. GTK moves the keyboard with an arrow, Ctrl+Tab or a key of the
/// keypad to whatever it finds, also behind a dialog that is drawn in the window. A widget whose <c>can-focus</c> is off is passed by with all that is in it, and takes no focus
/// that is given to it. GTK leaves the keyboard where it is as it is turned off, so what had it there loses it here.
/// </summary>
public static class KeyboardIsKeptOut
{
    public static void Set(Gtk.Window window, Gtk.Widget? widget, bool isOut)
    {
        if (widget is null)
        {
            return;
        }

        widget.SetCanFocus(!isOut);
        if (isOut && window.GetFocus() is { } focused && (focused.Handle.DangerousGetHandle() == widget.Handle.DangerousGetHandle() || focused.IsAncestor(widget)))
        {
            window.SetFocus(null);
        }
    }
}
