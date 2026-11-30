namespace Saffron.Platform.Linux.Corrections;

/// <summary>
/// MAUI's <c>SemanticScreenReader</c> has no implementation on this head: its Linux one is in a package the head does
/// not reference, so <c>Announce</c> would throw. GTK 4.14 and later can announce through any widget of the window
/// (<c>gtk_accessible_announce</c>), which is what this does. The head hands it the window once it is shown. Delete
/// when the backend wires <c>SemanticScreenReader</c> without another package.
/// </summary>
public static class ScreenReaderAnnouncementsAreNotWired
{
    /// <summary>Tells the screen reader <paramref name="text"/> once, politely: it does not interrupt what is being read.</summary>
    public static void Announce(Gtk.Widget window, string text) => window.Announce(text, Gtk.AccessibleAnnouncementPriority.Medium);
}
