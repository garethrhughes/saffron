using Saffron.Contracts.Windowing;

namespace Saffron.Platform.Linux.Windowing;

/// <summary>
/// The Linux window buttons: the app draws them (GTK style, top-bar delta section 3) and they act on the
/// GTK window. Until <see cref="Attach"/> is called there is no window and the methods do nothing.
/// </summary>
public sealed class Gtk4WindowChrome : IWindowChrome
{
    private const string IsActiveProperty = "is-active";

    private Gtk.Window? _window;
    private volatile bool _focused;

    public bool DrawsWindowControls => true;

    /// <summary>
    /// True while the window has focus: kept from GTK's <c>is-active</c> on the main thread, so any thread may read it
    /// (the notifier, DQ-40). False before <see cref="Attach"/>.
    /// </summary>
    public bool HasFocus() => _focused;

    public void Attach(Gtk.Window window)
    {
        _window = window;
        _focused = window.IsActive;
        window.OnNotify += (_, args) =>
        {
            if (args.Pspec.GetName() == IsActiveProperty)
            {
                _focused = window.IsActive;
            }
        };
    }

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
