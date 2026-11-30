using Microsoft.Maui;
using Microsoft.Maui.Platforms.Linux.Gtk4.Handlers;

namespace Saffron.Platform.Linux.Corrections;

/// <summary>
/// Backend gap 18: <c>EditorHandler</c> sets the text view's <c>valign</c> to start (it is how it maps
/// <c>VerticalTextAlignment</c>), and GTK then gives the view its natural height whatever height MAUI
/// arranges, so <c>HeightRequest</c> does nothing (spikes S1 and S6). This sets <c>valign</c> to fill, and
/// again each time the stock mapping has run. Delete when the backend stops aligning the widget to align
/// its text.
/// </summary>
public static class EditorIgnoresArrangedHeight
{
    // A key of its own: the mapper runs it when the handler is given its view, and never for a property.
    private const string MappingKey = "SaffronEditorValign";

    public static void Register()
    {
        EditorHandler.Mapper.AppendToMapping(MappingKey, (handler, _) => handler.PlatformView?.SetValign(Gtk.Align.Fill));
        EditorHandler.Mapper.AppendToMapping(nameof(ITextAlignment.VerticalTextAlignment), (handler, _) => handler.PlatformView?.SetValign(Gtk.Align.Fill));
    }
}
