namespace Saffron.UI.Controls;

/// <summary>
/// A correction for the GTK4 backend that lives here because view models use it (src/Saffron.Platform.Linux/README.md):
/// an <c>Editor</c> whose text is replaced by other non-empty text holds the UI thread in a loop and never draws again;
/// going through empty text it does not. Found by the slice 3 live check (2026-12-07): opening a second agent in Agents
/// and skills hung the app. The Linux head sets <see cref="GoesThroughEmpty"/>; elsewhere text is set once.
/// </summary>
public static class EditorTextReplacement
{
    /// <summary>Set by the Linux head at start-up. Delete with this file when the backend replaces an editor's text in place.</summary>
    public static bool GoesThroughEmpty { get; set; }

    /// <summary>Sets an editor's bound text from <paramref name="current"/> to <paramref name="next"/>, through empty where the backend needs it.</summary>
    public static void Replace(string current, string next, Action<string> set)
    {
        ArgumentNullException.ThrowIfNull(current);
        ArgumentNullException.ThrowIfNull(next);
        ArgumentNullException.ThrowIfNull(set);
        if (GoesThroughEmpty && current.Length > 0 && next.Length > 0 && !string.Equals(current, next, StringComparison.Ordinal))
        {
            set(string.Empty);
        }

        set(next);
    }
}
