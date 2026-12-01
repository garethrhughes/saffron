using Saffron.Contracts.Windowing;

namespace Saffron.Platform.Linux.Windowing;

/// <summary>The display's clipboard through GDK: Copy details on a start-up page (DQ-24). Called on GTK's main thread.</summary>
public sealed class Gtk4Clipboard : IClipboardWriter
{
    public void SetText(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        Gdk.Display.GetDefault()?.GetClipboard().SetText(text);
    }
}
