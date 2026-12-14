using Microsoft.Maui.Accessibility;

namespace Saffron.UI.Infrastructure;

/// <summary>
/// Where a sentence for the screen reader goes (feature 0003, section 6.3). By default MAUI's semantic screen reader,
/// which the Windows and Mac Catalyst heads have; a head whose backend does not wire it sets its own at startup, before
/// any page is built (the Linux head: Saffron.Platform.Linux, Corrections/ScreenReaderAnnouncementsAreNotWired.cs).
/// </summary>
public static class ScreenReader
{
    public static Action<string> Announce { get; set; } = AnnounceThroughMaui;

    // Where no head is loaded (a test's process) MAUI has only its reference assembly: there is no screen reader to tell.
    private static void AnnounceThroughMaui(string text)
    {
        try
        {
            SemanticScreenReader.Default.Announce(text);
        }
        catch (NotImplementedException)
        {
        }
    }
}
