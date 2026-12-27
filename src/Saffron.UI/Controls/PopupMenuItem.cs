using System.Windows.Input;

namespace Saffron.UI.Controls;

/// <summary>
/// One row of a small menu drawn inside the window (frame Dialogs, the thread's ⋯ menu): its words, an icon, the key
/// that does the same from elsewhere, whether it destroys something (drawn in danger), and whether a line above it
/// starts a new group (frame ThreadHeader: Delete thread… under what the header had no room for).
/// </summary>
public sealed record PopupMenuItem(string Text, ICommand Command, string? IconData = null, string? KeyCap = null, bool IsDanger = false, bool StartsGroup = false)
{
    /// <summary>
    /// Why it can't be chosen now; null when it can. It is drawn dimmed with this under its words, keeps its place among the keys, and has this in its name: a disabled button
    /// couldn't be reached to hear it (feature 0048, AC-8c).
    /// </summary>
    public string? DimmedBecause { get; init; }

    public bool HasIcon => IconData is not null;

    public bool HasKeyCap => KeyCap is not null;
}
