using Microsoft.Maui;
using Microsoft.Maui.Platforms.Linux.Gtk4.Handlers;
using Saffron.Platform.Linux.Corrections;

namespace Saffron.Platform.Linux.Windowing;

/// <summary>
/// The app's own window frame on Linux: the frames have no title bar (the top bar starts at y = 0).
/// A hidden widget set as the GTK title bar makes GTK decorate the window itself, so the desktop draws no
/// title bar, while GTK keeps the shadow, the resize borders and snapping
/// (spikes/s1-s2-gtk4/RESULT.md, "Window decorations": the "empty" route).
/// Backend gap 20: the backend shows the window before raising its public created event, and the title bar
/// must be set before the window is shown; a mapper addition is the one hook that runs early enough.
/// </summary>
public static class Gtk4WindowFrame
{
    public static void Register() =>
        WindowHandler.Mapper.AppendToMapping(nameof(IWindow.Title), (handler, _) => Apply(handler.PlatformView));

    /// <summary>Idempotent: the mapper runs every time the title changes.</summary>
    public static void Apply(Gtk.Window window)
    {
        if (window.HasCssClass(Gtk4Stylesheet.WindowClass))
        {
            return;
        }

        Gtk.Box hiddenTitleBar = Gtk.Box.New(Gtk.Orientation.Horizontal, 0);
        hiddenTitleBar.SetVisible(false);
        window.SetTitlebar(hiddenTitleBar);

        // The stylesheet makes the window's own background transparent and rounds its border box; clipping
        // the content to that box is what keeps the app's square surface inside the rounded corners.
        window.AddCssClass(Gtk4Stylesheet.WindowClass);
        window.SetOverflow(Gtk.Overflow.Hidden);
    }
}
