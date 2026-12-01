using CommunityToolkit.Mvvm.ComponentModel;

namespace Saffron.UI.Changes;

/// <summary>
/// Whether the Changes panel is open: one flag for the window, in memory, closed at start (feature 0005, O-12, D-22).
/// The Workspace holds it and hands it to each thread it shows, so the next thread opens with the panel as it was left.
/// Changed on the UI thread only.
/// </summary>
public sealed partial class ChangesPanelState : ObservableObject
{
    [ObservableProperty]
    public partial bool IsOpen { get; set; }
}
