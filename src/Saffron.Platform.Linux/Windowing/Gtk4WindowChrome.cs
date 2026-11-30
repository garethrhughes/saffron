using Saffron.Contracts.Windowing;

namespace Saffron.Platform.Linux.Windowing;

/// <summary>
/// The Linux window buttons: the app draws them (GTK style, top-bar delta section 3) and they act on the
/// GTK window. Until <see cref="Attach"/> is called there is no window and the methods do nothing.
/// </summary>
public sealed class Gtk4WindowChrome : IWindowChrome
{
    private Gtk.Window? _window;

    public bool DrawsWindowControls => true;

    public void Attach(Gtk.Window window) => _window = window;

    public void Minimise() => _window?.Minimize();

    public void ToggleMaximise()
    {
        if (_window is not { } window)
        {
            return;
        }

        if (window.IsMaximized())
        {
            window.Unmaximize();
        }
        else
        {
            window.Maximize();
        }
    }

    public void Close() => _window?.Close();
}
