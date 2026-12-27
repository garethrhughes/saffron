using Saffron.Contracts.Windowing;

namespace Saffron.Platform.Linux.Windowing;

/// <summary>
/// The display's primary selection through GDK. GTK's own labels and fields write it by themselves, and let go of what they have selected when it is taken from them; so what
/// is there says which part of the window has the selection. Called on GTK's main thread. Nothing here is logged.
/// </summary>
public sealed class Gtk4PrimarySelection : IPrimarySelection
{
    private readonly Gdk.Clipboard? _primary = Gdk.Display.GetDefault()?.GetPrimaryClipboard();
    private bool _isWriting;

    public Gtk4PrimarySelection()
    {
        if (_primary is not null)
        {
            _primary.OnChanged += (_, _) =>
            {
                if (!_isWriting && _primary.IsLocal() && _primary.GetContent() is not null)
                {
                    TakenInWindow?.Invoke();
                }
            };
        }
    }

    public event Action? TakenInWindow;

    public void Take(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        Write(() => _primary?.SetText(text));
    }

    public void Clear()
    {
        if (_primary?.IsLocal() == true && _primary.GetContent() is not null)
        {
            Write(() => _primary.SetContent(null));
        }
    }

    private void Write(Action write)
    {
        _isWriting = true;
        try
        {
            write();
        }
        finally
        {
            _isWriting = false;
        }
    }
}
