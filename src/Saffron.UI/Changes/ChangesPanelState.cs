using CommunityToolkit.Mvvm.ComponentModel;

namespace Saffron.UI.Changes;

/// <summary>The right-hand panel's two views, switched at its top (DQ-16, frame ThreadSingle).</summary>
public enum ThreadPanelView
{
    Changes,
    Events,
}

/// <summary>
/// Whether the right-hand panel is open and which view it shows: one flag for the window, in memory, closed at start,
/// on Changes (feature 0005, O-12, D-22; DQ-16). The Workspace holds it and hands it to each thread it shows, so the
/// next thread opens with the panel as it was left. Changed on the UI thread only.
/// </summary>
public sealed partial class ChangesPanelState : ObservableObject
{
    [ObservableProperty]
    public partial bool IsOpen { get; set; }

    [ObservableProperty]
    public partial ThreadPanelView View { get; set; }
}
