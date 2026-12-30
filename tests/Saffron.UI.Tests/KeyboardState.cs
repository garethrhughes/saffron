using Saffron.UI.Controls;

namespace Saffron.UI.Tests;

/// <summary>
/// Where the keyboard is, as the platform said it: one for the process, so a test class that says it clears it when it is disposed of, and is in the collection that runs alone.
/// </summary>
internal static class KeyboardState
{
    /// <summary>The keyboard is nowhere, and no platform says where.</summary>
    public static void Reset()
    {
        ContentButton.KeyboardFocused?.SetKeyboardFocus(false);
        KeyboardStop.Reset();
        KeyboardFocus.LeaveInPlatform = null;
        KeyboardFocus.IsInPlatform = null;
        KeyboardFocus.HolderInPlatform = null;
        DialogHost.CaptureFocus = null;
    }
}
