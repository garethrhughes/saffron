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

    /// <summary>
    /// Called on the main thread each time the window gains focus after <see cref="Attach"/>, once <see cref="HasFocus"/> says so. It
    /// must return at once.
    /// </summary>
    public Action? FocusGained { get; set; }

    /// <summary>Asked each time the user or the desktop closes the window: false keeps it open for now (feature 0045, AC-5). On the main thread.</summary>
    public Func<bool>? MayClose { get; set; }

    public void Attach(Gtk.Window window)
    {
        _window = window;
        window.OnCloseRequest += (_, _) => MayClose?.Invoke() == false;
        _focused = window.IsActive;
        window.OnNotify += (_, args) =>
        {
            if (args.Pspec.GetName() == IsActiveProperty)
            {
                OnActive(window.IsActive);
            }
        };
    }

    /// <summary>GTK says whether the window is active; it may say the same twice.</summary>
    internal void OnActive(bool active)
    {
        bool gained = active && !_focused;
        _focused = active;
        if (gained)
        {
            FocusGained?.Invoke();
        }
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
