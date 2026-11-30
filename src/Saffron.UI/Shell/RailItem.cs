using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Saffron.UI.Shell;

/// <summary>The places the rail leads to (docs/design/Main.dc.html, nav "Destinations").</summary>
public enum RailDestination
{
    Workspace,
    Workflows,
    AgentsAndSkills,
    RunHistory,
    Settings,
}

/// <summary>One button on the rail.</summary>
public sealed partial class RailItem(RailDestination destination, string label, string iconData, IRelayCommand<RailItem> select) : ObservableObject
{
    public RailDestination Destination { get; } = destination;

    /// <summary>The accessible name, as the frame's aria-label.</summary>
    public string Label { get; } = label;

    public string IconData { get; } = iconData;

    /// <summary>The id of this button's box in docs/design/reference/Main.geometry.json.</summary>
    public string DesignId { get; } = "button:" + label;

    public IRelayCommand<RailItem> SelectCommand { get; } = select;

    [ObservableProperty]
    public partial bool IsSelected { get; set; }
}
