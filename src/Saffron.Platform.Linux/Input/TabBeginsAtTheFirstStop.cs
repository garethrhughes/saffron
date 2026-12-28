namespace Saffron.Platform.Linux.Input;

/// <summary>
/// With the keyboard nowhere, as after a press on a text, GTK begins at the window's first stop: Tab has no place to go on from but what has the keyboard, and a text that isn't a
/// stop can't have it (feature 0047, DQ-468). GTK's own way through the stops begins after what each widget says is its child with the keyboard: these are named here, from the
/// window down to the pressed text. Stays until GTK remembers where a press was, as browsers do.
/// </summary>
public static class TabBeginsAtTheFirstStop
{
    /// <summary>Gives the keyboard to the first stop after <paramref name="from"/>, or before it, and draws its ring. <paramref name="from"/> is passed over, if it is one itself.</summary>
    /// <returns>False when nothing took it: <paramref name="from"/> isn't in the window.</returns>
    public static bool MoveFrom(Gtk.Window window, Gtk.Widget from, bool isBack)
    {
        ArgumentNullException.ThrowIfNull(window);
        ArgumentNullException.ThrowIfNull(from);
        if (!from.IsAncestor(window))
        {
            return false;
        }

        bool could = from.GetCanFocus();
        from.SetCanFocus(false);
        for (Gtk.Widget child = from; child.GetParent() is { } parent; child = parent)
        {
            parent.SetFocusChild(child);
        }

        bool moved = window.ChildFocus(isBack ? Gtk.DirectionType.TabBackward : Gtk.DirectionType.TabForward);
        from.SetCanFocus(could);
        if (moved)
        {
            // Off first: GTK draws it only as the window's own setting changes, and that can be on already.
            window.SetFocusVisible(false);
            window.SetFocusVisible(true);
        }

        return moved;
    }
}
