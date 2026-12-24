using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Platforms.Linux.Gtk4.Handlers;
using Saffron.Contracts.Input;
using Saffron.Platform.Linux.Input;

namespace Saffron.Platform.Linux.Corrections;

/// <summary>
/// Backend gap 18: an <c>Editor</c> raises no key events and <c>Completed</c> never fires, so nothing in MAUI
/// can tell Enter from Shift+Enter. Spike S6 (RESULT.md "3. Editor") put a capture-phase key controller on
/// the text view itself: it sees the key and its modifiers before the view inserts anything and can swallow
/// it, so Enter can send while Shift+Enter still inserts a line. This attaches that controller once per text
/// view and offers each key the app has a name for to the head, with the editor it was typed in; the head
/// returns true to swallow it. The text is never read here. Stays until MAUI has a key API the backend maps.
/// </summary>
public static class EditorRaisesNoKeyEvents
{
    // A key of its own: the mapper runs it when the handler is given its view, and never for a property.
    private const string MappingKey = "SaffronEditorKeys";

    private static readonly OncePerInstance<Gtk.Widget> Attached = new();

    /// <param name="onKey">Given the editor and the chord pressed in it; true swallows the key.</param>
    public static void Register(Func<BindableObject, KeyChord, bool> onKey) =>
        EditorHandler.Mapper.AppendToMapping(MappingKey, (handler, _) => Attach(handler.PlatformView, handler, onKey));

    internal static void Attach(Gtk.Widget? native, IElementHandler handler, Func<BindableObject, KeyChord, bool> onKey)
    {
        if (native is null || !Attached.TryClaim(native))
        {
            return;
        }

        Func<BindableObject?> field = FieldOfHandler.Of(handler);
        Gtk.EventControllerKey controller = Gtk.EventControllerKey.New();
        controller.SetPropagationPhase(Gtk.PropagationPhase.Capture);
        controller.OnKeyPressed += (_, args) =>
        {
            KeyChord? chord = Gtk4KeyMap.ToChord(
                args.Keyval,
                args.State.HasFlag(Gdk.ModifierType.ControlMask),
                args.State.HasFlag(Gdk.ModifierType.ShiftMask),
                args.State.HasFlag(Gdk.ModifierType.AltMask));
            return chord is not null && field() is { } editor && onKey(editor, chord);
        };
        native.AddController(controller);
    }
}
