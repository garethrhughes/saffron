using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Saffron.Contracts.Input;
using Saffron.Contracts.Windowing;
using Saffron.UI.Controls;

namespace Saffron.UI.Shell;

/// <summary>
/// State of the window's fixed parts: the top bar and the rail. It holds nothing an application service
/// owns; the count of threads waiting on the user and the avatar are set by whoever knows them (nothing does
/// before slice 1, so both start empty and their elements are hidden).
/// </summary>
public sealed partial class ShellViewModel : ObservableObject
{
    public static readonly KeyChord CommandBarChord = new(KeyModifiers.Primary, "K");

    private readonly IWindowChrome _windowChrome;

    public ShellViewModel(IWindowChrome windowChrome, IKeyboardService keyboard)
    {
        _windowChrome = windowChrome;
        CommandBarShortcut = keyboard.Describe(CommandBarChord);
        RelayCommand<RailItem> select = new(item => SelectedDestination = item!.Destination);
        Destinations =
        [
            new RailItem(RailDestination.Workspace, "Workspace", IconPaths.Workspace, select),
            new RailItem(RailDestination.Workflows, "Workflows", IconPaths.Workflows, select),
            new RailItem(RailDestination.AgentsAndSkills, "Agents and skills", IconPaths.AgentsAndSkills, select),
            new RailItem(RailDestination.RunHistory, "Run history", IconPaths.RunHistory, select),
        ];
        BottomDestinations = [new RailItem(RailDestination.Settings, "Settings", IconPaths.Settings, select)];
        MarkSelection();
    }

    /// <summary>The destinations at the top of the rail, in order.</summary>
    public IReadOnlyList<RailItem> Destinations { get; }

    /// <summary>The destinations pinned to the bottom of the rail: Settings.</summary>
    public IReadOnlyList<RailItem> BottomDestinations { get; }

    /// <summary>The command field's shortcut as this platform writes it: "Ctrl K", or "⌘K" on macOS.</summary>
    public string CommandBarShortcut { get; }

    /// <summary>True where the app draws minimise, maximise and close itself.</summary>
    public bool ShowsWindowControls => _windowChrome.DrawsWindowControls;

    [ObservableProperty]
    public partial RailDestination SelectedDestination { get; set; } = RailDestination.Workspace;

    [ObservableProperty]
    public partial bool IsSidePanelVisible { get; set; } = true;

    /// <summary>How many threads are waiting on the user. The status pill is hidden at zero.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasThreadsNeedingYou))]
    [NotifyPropertyChangedFor(nameof(NeedsYouText))]
    public partial int ThreadsNeedingYou { get; set; }

    /// <summary>Initials on the rail's avatar. Empty hides it: Saffron has no account (design question DQ-11).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasAvatar))]
    public partial string AvatarInitials { get; set; } = string.Empty;

    public bool HasThreadsNeedingYou => ThreadsNeedingYou > 0;

    /// <summary>"1 needs you", as the frame writes it; "2 need you" for any other count.</summary>
    public string NeedsYouText => string.Create(CultureInfo.CurrentCulture, $"{ThreadsNeedingYou} {(ThreadsNeedingYou == 1 ? "needs" : "need")} you");

    public bool HasAvatar => AvatarInitials.Length > 0;

    partial void OnSelectedDestinationChanged(RailDestination value) => MarkSelection();

    [RelayCommand]
    private void ToggleSidePanel() => IsSidePanelVisible = !IsSidePanelVisible;

    [RelayCommand]
    private void MinimiseWindow() => _windowChrome.Minimise();

    [RelayCommand]
    private void ToggleMaximiseWindow() => _windowChrome.ToggleMaximise();

    [RelayCommand]
    private void CloseWindow() => _windowChrome.Close();

    private void MarkSelection()
    {
        foreach (RailItem item in Destinations.Concat(BottomDestinations))
        {
            item.IsSelected = item.Destination == SelectedDestination;
        }
    }
}
