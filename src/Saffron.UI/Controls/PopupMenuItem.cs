using System.Windows.Input;

namespace Saffron.UI.Controls;

/// <summary>
/// One row of a small menu drawn inside the window (frame Dialogs, the thread's ⋯ menu): its words, an icon, the key
/// that does the same from elsewhere, whether it destroys something (drawn in danger), and whether a line above it
/// starts a new group (frame ThreadHeader: Delete thread… under what the header had no room for).
/// </summary>
public sealed record PopupMenuItem(string Text, ICommand Command, string? IconData = null, string? KeyCap = null, bool IsDanger = false, bool StartsGroup = false)
{
    public bool HasIcon => IconData is not null;

    public bool HasKeyCap => KeyCap is not null;
}
