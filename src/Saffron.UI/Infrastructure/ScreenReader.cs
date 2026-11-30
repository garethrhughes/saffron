using Microsoft.Maui.Accessibility;

namespace Saffron.UI.Infrastructure;

/// <summary>
/// Where a sentence for the screen reader goes (feature 0003, section 6.3). By default MAUI's semantic screen reader,
/// which the Windows and Mac Catalyst heads have; a head whose backend does not wire it sets its own at startup, before
/// any page is built (the Linux head: Saffron.Platform.Linux, Corrections/ScreenReaderAnnouncementsAreNotWired.cs).
/// </summary>
public static class ScreenReader
{
    public static Action<string> Announce { get; set; } = static text => SemanticScreenReader.Default.Announce(text);
}
