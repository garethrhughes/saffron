using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Saffron.Contracts.Shells;

namespace Saffron.UI.Terminal;

/// <summary>One of the user's shells in the drawer's strip and over its terminal (feature 0045, AC-4, AC-13a): only what Saffron itself knows of it.</summary>
public sealed partial class ShellTabItem : ObservableObject
{
    private readonly TimeZoneInfo _zone;

    public ShellTabItem(ShellTab tab, TimeZoneInfo zone, Action<ShellTabItem> select, Action<ShellTabItem> close)
    {
        Tab = tab;
        _zone = zone;
        SelectCommand = new RelayCommand(() => select(this));
        CloseCommand = new RelayCommand(() => close(this));
    }

    public ShellId Id => Tab.Id;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AccessibleName), nameof(State))]
    public partial ShellTab Tab { get; set; }

    /// <summary>"Shell 1".</summary>
    public string Label => ShellSentences.Tab(Tab.Number);

    public string AccessibleName => Tab.IsRunning ? $"{Label}, {ShellSentences.YourShell}" : $"{Label}, {State}";

    public string CloseName => $"Close {Label}";

    /// <summary>At the bar's right: how it ended, what an agent does in its folder, what was let go of, or where the user types.</summary>
    public string State => Tab switch
    {
        { End: { } end } => ShellSentences.Ended(end, _zone),
        { AgentWorking: true } => ShellSentences.AgentWorking,
        { ScrollbackCut: true } => ShellSentences.ScrollbackCut,
        _ => ShellSentences.TypeHere,
    };

    [ObservableProperty]
    public partial bool IsSelected { get; set; }

    /// <summary>Its programs are being ended: a second press does nothing.</summary>
    internal bool IsClosing { get; set; }

    public IRelayCommand SelectCommand { get; }

    public IRelayCommand CloseCommand { get; }
}
