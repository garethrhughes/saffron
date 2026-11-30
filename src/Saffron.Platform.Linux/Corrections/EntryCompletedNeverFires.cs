using Microsoft.Maui;
using Microsoft.Maui.Platforms.Linux.Gtk4.Handlers;

namespace Saffron.Platform.Linux.Corrections;

/// <summary>
/// Backend gaps 19 and 24: <c>EntryHandler</c> never connects <c>GtkEntry::activate</c>, so Enter in a field
/// raises no <c>Completed</c> (spike S6, RESULT.md "2. Entry": nothing stock, <c>completed entry:field</c>
/// after connecting it). This connects the signal once per native entry. The signal is not disconnected: that
/// needs the handler's <c>DisconnectHandler</c>, which only a subclass can reach, so the callback reads the
/// handler's view when it fires and does nothing once the handler has let go of it. Delete when the backend
/// raises <c>Completed</c> itself (it would then fire twice).
/// </summary>
public static class EntryCompletedNeverFires
{
    // A key of its own: the mapper runs it when the handler is given its view, and never for a property.
    private const string MappingKey = "SaffronEntryActivate";

    private static readonly OncePerInstance<Gtk.Widget> Connected = new();

    public static void Register() =>
        EntryHandler.Mapper.AppendToMapping(MappingKey, (handler, _) =>
        {
            if (handler.PlatformView is not { } native || !Connected.TryClaim(native))
            {
                return;
            }

            native.OnActivate += (_, _) => (((IElementHandler)handler).VirtualView as IEntry)?.Completed();
        });
}
