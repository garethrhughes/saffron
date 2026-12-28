using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Saffron.Contracts.Shells;

namespace Saffron.UI.Terminal;

/// <summary>One of the user's shells in the drawer's strip and over its terminal (feature 0045, AC-4, AC-13a): only what Saffron itself knows of it.</summary>
public sealed partial class ShellTabItem : ObservableObject
{
    private readonly TimeZoneInfo _zone;

    public ShellTabItem(ShellTab tab, TimeZoneInfo zone, Action<ShellTabItem> select, Action<ShellTabItem> close, PlacedReturn placed)
    {
        Tab = tab;
        _zone = zone;
        Placed = placed;
        SelectCommand = new RelayCommand(() => select(this));
        CloseCommand = new RelayCommand(() => close(this));
    }

    public ShellId Id => Tab.Id;

    /// <summary>Holds back a Return that comes before the user could read what Saffron put on the prompt.</summary>
    public PlacedReturn Placed { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AccessibleName), nameof(State), nameof(SaysCut))]
    public partial ShellTab Tab { get; set; }

    /// <summary>"Shell 1".</summary>
    public string Label => ShellSentences.Tab(Tab.Number);

    public string AccessibleName => Tab.IsRunning && !IsLost ? $"{Label}, {ShellSentences.YourShell}" : $"{Label}, {State}";

    public string CloseName => $"Close {Label}";

    /// <summary>At the heading's right, the longest first: a place shows the first it has room for. The folder is in each of them (AC-13a).</summary>
    public IReadOnlyList<string> Headings => this switch
    {
        { Tab.End: not null } => [$"{Tab.Folder} · {State}", Tab.Folder],
        { IsLost: true } => [Tab.Folder],
        { Tab.AgentWorking: true } => [$"{State} · {Tab.Folder} · {ShellSentences.TypeHere}", $"{State} · {Tab.Folder}", Tab.Folder],
        _ => [$"{Tab.Folder} · {ShellSentences.TypeHere}", Tab.Folder],
    };

    /// <summary>For a screen reader: how it ended, what an agent does in its folder, or where the user types.</summary>
    public string State => Tab switch
    {
        { End: { } end } => ShellSentences.Ended(end, _zone),
        _ when IsLost => ShellSentences.Lost,
        { AgentWorking: true } => ShellSentences.AgentWorking,
        _ => ShellSentences.TypeHere,
    };

    /// <summary>What it shows can't be followed any more. It may run on, so it hasn't ended: closing it asks about its programs as ever.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AccessibleName), nameof(State))]
    public partial bool IsLost { get; internal set; }

    /// <summary>A notice over its text says that its oldest lines were let go, from when the first went until it is dismissed (DQ-452).</summary>
    public bool SaysCut => Tab.ScrollbackCut && !Cut.IsDismissed;

    /// <summary>How far that has come: the thread keeps it, as this goes with the thread's page.</summary>
    internal ShellCut Cut { get; init; } = new();

    /// <summary>The × of that notice.</summary>
    internal void DismissCut()
    {
        Cut.IsDismissed = true;
        OnPropertyChanged(nameof(SaysCut));
    }

    [ObservableProperty]
    public partial bool IsSelected { get; set; }

    /// <summary>Its programs are being ended: a second press does nothing.</summary>
    internal bool IsClosing { get; set; }

    public IRelayCommand SelectCommand { get; }

    public IRelayCommand CloseCommand { get; }
}
