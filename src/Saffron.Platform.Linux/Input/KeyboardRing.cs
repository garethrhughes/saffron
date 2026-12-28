namespace Saffron.Platform.Linux.Input;

/// <summary>
/// MAUI can't say whether the user sees where the keyboard is, nor ask for it. GTK draws the ring only after a key with which it moved the keyboard itself: not where Saffron moved it,
/// no more after a press, and no more 3 s after the last key.
/// </summary>
public sealed class KeyboardRing
{
    private readonly Gtk.Window _window;
    private bool _isKept;

    public KeyboardRing(Gtk.Window window)
    {
        _window = window;
        window.OnNotify += (_, args) =>
        {
            if (_isKept && args.Pspec.GetName() == "focus-visible" && !window.GetFocusVisible())
            {
                window.SetFocusVisible(true);
            }
        };
    }

    public bool IsShown => _window.GetFocus()?.GetStateFlags().HasFlag(Gtk.StateFlags.FocusVisible) == true;

    public void Keep(bool isKept)
    {
        _isKept = isKept;
        if (isKept)
        {
            // Off first: GTK draws it only as the window's own setting changes, and that can be on already.
            _window.SetFocusVisible(false);
            _window.SetFocusVisible(true);
        }
    }
}
