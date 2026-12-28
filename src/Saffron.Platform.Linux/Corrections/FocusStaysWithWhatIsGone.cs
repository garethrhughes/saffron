namespace Saffron.Platform.Linux.Corrections;

/// <summary>
/// GTK keeps in each container which of its children has the keyboard, and doesn't take it back when the button that has it leaves the window: the containers above
/// go on naming a part that is empty or hidden, and Tab passes by everything beside it, for good (feature 0047: Split it, once a setting's row above it was
/// answered). As the keyboard goes elsewhere, this clears it in those that were above it and aren't above where it is now.
/// Delete when GTK clears it as a widget is unparented.
/// </summary>
public static class FocusStaysWithWhatIsGone
{
    /// <summary>Starts with <paramref name="window"/>. Call once, on the UI thread.</summary>
    /// <param name="moved">Told each time the keyboard has gone elsewhere, or to nothing.</param>
    public static void Follow(Gtk.Window window, Action? moved = null)
    {
        ArgumentNullException.ThrowIfNull(window);
        List<Gtk.Widget> above = [];
        window.OnNotify += (_, args) =>
        {
            if (args.Pspec.GetName() != Gtk.Window.FocusWidgetPropertyDefinition.UnmanagedName)
            {
                return;
            }

            Gtk.Widget? focused = window.GetFocus();
            foreach (Gtk.Widget was in above)
            {
                if (focused is null || !focused.IsAncestor(was))
                {
                    was.SetFocusChild(null);
                }
            }

            above.Clear();
            for (Gtk.Widget? parent = focused?.GetParent(); parent is not null && parent is not Gtk.Window; parent = parent.GetParent())
            {
                above.Add(parent);
            }

            moved?.Invoke();
        };
    }
}
