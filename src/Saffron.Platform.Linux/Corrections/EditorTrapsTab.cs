using Microsoft.Maui.Platforms.Linux.Gtk4.Handlers;

namespace Saffron.Platform.Linux.Corrections;

/// <summary>
/// Backend gap 25: a <c>GtkTextView</c> accepts Tab as a character by default and the backend leaves it so:
/// every Tab press in an <c>Editor</c> typed a tab and keyboard focus never left the composer (spike S6,
/// RESULT.md "3. Editor"). With this, Tab and Shift+Tab move focus. Delete when the backend does it, or when
/// an editor that should take tabs needs the choice.
/// </summary>
public static class EditorTrapsTab
{
    // A key of its own: the mapper runs it when the handler is given its view, and never for a property.
    private const string MappingKey = "SaffronEditorAcceptsTab";

    public static void Register() =>
        EditorHandler.Mapper.AppendToMapping(MappingKey, (handler, _) => handler.PlatformView?.SetAcceptsTab(false));
}
