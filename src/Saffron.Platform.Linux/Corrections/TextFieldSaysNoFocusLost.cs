using Microsoft.Maui.Controls;
using Microsoft.Maui.Platforms.Linux.Gtk4.Handlers;

namespace Saffron.Platform.Linux.Corrections;

/// <summary>
/// The backend never sets <c>IsFocused</c>, so <c>Focused</c> and <c>Unfocused</c> are raised for no view (issue #86's drive: a key typed into a field
/// stayed in plain sight after Tab). This tells the head when the keyboard leaves an <c>Entry</c> or an <c>Editor</c>; the UI has it for the fields that ask.
/// Delete when the backend raises <c>Unfocused</c>.
/// </summary>
public static class TextFieldSaysNoFocusLost
{
    // A key of its own: the mapper runs it when the handler is given its view, and never for a property.
    private const string MappingKey = "SaffronTextFieldLeft";

    private static readonly OncePerInstance<Gtk.Widget> Attached = new();

    /// <param name="onLeft">Given the field the keyboard left.</param>
    public static void Register(Action<BindableObject> onLeft)
    {
        EntryHandler.Mapper.AppendToMapping(MappingKey, (handler, _) => Attach(handler.PlatformView, () => ((Microsoft.Maui.IElementHandler)handler).VirtualView as BindableObject, onLeft));
        EditorHandler.Mapper.AppendToMapping(MappingKey, (handler, _) => Attach(handler.PlatformView, () => ((Microsoft.Maui.IElementHandler)handler).VirtualView as BindableObject, onLeft));
    }

    private static void Attach(Gtk.Widget? native, Func<BindableObject?> field, Action<BindableObject> onLeft)
    {
        if (native is null || !Attached.TryClaim(native))
        {
            return;
        }

        Gtk.EventControllerFocus controller = Gtk.EventControllerFocus.New();
        controller.OnLeave += (_, _) =>
        {
            if (field() is { } left)
            {
                onLeft(left);
            }
        };
        native.AddController(controller);
    }
}
