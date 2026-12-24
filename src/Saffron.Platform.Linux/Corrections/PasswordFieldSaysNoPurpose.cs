using Microsoft.Maui;
using Microsoft.Maui.Platforms.Linux.Gtk4.Handlers;

namespace Saffron.Platform.Linux.Corrections;

/// <summary>
/// The backend hides what a masked <c>Entry</c> holds and sets the field's input purpose from its keyboard alone, so an input method, an
/// on-screen keyboard among them, is told that a password is plain text and may learn it (found by feature 0040's review). This says what the
/// field is, again after the backend has set the keyboard's. Delete when the backend does it for <c>IsPassword</c>.
/// </summary>
public static class PasswordFieldSaysNoPurpose
{
    public static void Register()
    {
        EntryHandler.Mapper.AppendToMapping(nameof(IEntry.IsPassword), (handler, entry) => Apply(handler.PlatformView, entry));
        EntryHandler.Mapper.AppendToMapping(nameof(ITextInput.Keyboard), (handler, entry) => Apply(handler.PlatformView, entry));
    }

    /// <summary>The purpose to set; null leaves the keyboard's.</summary>
    public static Gtk.InputPurpose? PurposeFor(bool isPassword) => isPassword ? Gtk.InputPurpose.Password : null;

    private static void Apply(Gtk.Entry? native, IEntry entry)
    {
        if (native is not null && PurposeFor(entry.IsPassword) is { } purpose)
        {
            native.SetInputPurpose(purpose);
        }
    }
}
