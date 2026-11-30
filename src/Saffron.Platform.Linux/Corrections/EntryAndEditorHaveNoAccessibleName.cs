using Microsoft.Maui.Controls;
using Microsoft.Maui.Platforms.Linux.Gtk4.Handlers;

namespace Saffron.Platform.Linux.Corrections;

/// <summary>
/// Backend gap 26: the backend maps <c>SemanticProperties.Description</c> to GTK's accessible description,
/// and a text input has no text of its own to be named by, so <c>Entry</c> and <c>Editor</c> reach a screen
/// reader with an empty name (spike S6, the AT-SPI tree: role <c>text</c>, name empty; the placeholder is not
/// used). This sets GTK's accessible label from the description, again whenever it changes. Delete when the
/// backend names a control from its description.
/// </summary>
public static class EntryAndEditorHaveNoAccessibleName
{
    public static void Register()
    {
        string description = SemanticProperties.DescriptionProperty.PropertyName;
        EntryHandler.Mapper.AppendToMapping(description, (handler, entry) => Apply(handler.PlatformView, entry));
        EditorHandler.Mapper.AppendToMapping(description, (handler, editor) => Apply(handler.PlatformView, editor));
    }

    /// <summary>The name to give the widget, or null when the control has no description to name it by.</summary>
    public static string? NameFor(string? description) => string.IsNullOrEmpty(description) ? null : description;

    private static void Apply(Gtk.Widget? native, object view)
    {
        if (native is not null && view is BindableObject bindable && NameFor(SemanticProperties.GetDescription(bindable)) is { } name)
        {
            Gtk4Accessibility.SetLabel(native, name);
        }
    }
}
