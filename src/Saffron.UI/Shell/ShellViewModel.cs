using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Saffron.Contracts.Hosting;
using Saffron.Contracts.Input;
using Saffron.Contracts.Windowing;
using Saffron.UI.Controls;
using Saffron.UI.Settings;
using Saffron.UI.Threads;
using Saffron.UI.Workspace;

namespace Saffron.UI.Shell;

/// <summary>Where the app is between launch and a working engine.</summary>
public enum AppStage
{
    /// <summary>The engine is opening its store. Only the window's fixed parts are drawn.</summary>
    Starting,

    Ready,

    /// <summary>The engine did not start: the start-up error page, and no service is ever called.</summary>
    StartupError,
}

/// <summary>
/// State of the window: the top bar and the rail, which stage the app is in, and which destination's side
/// panel and page are shown. It owns no application data: the Workspace and Settings view models arrive
/// once the engine is ready.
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

    /// <summary>
    /// The fixture this window is showing in place of the real engine or the real data; empty for the real
    /// app. Set by a development build's head. While it is set the top bar says so, whatever else is on screen.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsFixture))]
    [NotifyPropertyChangedFor(nameof(FixtureBanner))]
    public partial string FixtureName { get; set; } = string.Empty;

    public bool IsFixture => FixtureName.Length > 0;

    /// <summary>PLACEHOLDER: how a window that is not showing real data says so is not designed.</summary>
    public string FixtureBanner => $"FIXTURE {FixtureName}: not your real data";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsStartupError), nameof(ShowsWorkspace), nameof(ShowsSettings), nameof(ShowsNotBuilt))]
    public partial AppStage Stage { get; private set; } = AppStage.Starting;

    /// <summary>The Workspace destination, once the engine is ready.</summary>
    [ObservableProperty]
    public partial WorkspaceViewModel? Workspace { get; private set; }

    /// <summary>The Settings destination, once the engine is ready.</summary>
    [ObservableProperty]
    public partial SettingsViewModel? Settings { get; private set; }

    /// <summary>PLACEHOLDER (design question DQ-24): the start-up error page's sentence.</summary>
    [ObservableProperty]
    public partial string StartupErrorText { get; private set; } = string.Empty;

    /// <summary>Where the log is, so the user can find it.</summary>
    [ObservableProperty]
    public partial string LogDirectory { get; private set; } = string.Empty;

    public string StartupErrorTitle { get; } = "Saffron couldn't start";

    public string LogDirectoryLabel { get; } = "The log is in";

    public bool IsStartupError => Stage == AppStage.StartupError;

    public bool ShowsWorkspace => Stage == AppStage.Ready && SelectedDestination == RailDestination.Workspace;

    public bool ShowsSettings => Stage == AppStage.Ready && SelectedDestination == RailDestination.Settings;

    /// <summary>PLACEHOLDER (design question DQ-25): a destination that is not built shows its name and "Not built yet."</summary>
    public bool ShowsNotBuilt => Stage == AppStage.Ready && SelectedDestination is RailDestination.Workflows or RailDestination.AgentsAndSkills or RailDestination.RunHistory;

    public string NotBuiltTitle => Destinations.Concat(BottomDestinations).First(item => item.Destination == SelectedDestination).Label;

    public string NotBuiltText { get; } = "Not built yet.";

    /// <summary>The engine started: the destinations get their view models. Call on the UI thread.</summary>
    public void ShowReady(WorkspaceViewModel workspace, SettingsViewModel settings)
    {
        Workspace = workspace;
        Settings = settings;
        workspace.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(WorkspaceViewModel.NeedsYouCount))
            {
                ThreadsNeedingYou = workspace.NeedsYouCount;
            }
        };
        ThreadsNeedingYou = workspace.NeedsYouCount;
        Stage = AppStage.Ready;
    }

    /// <summary>The engine did not start. Call on the UI thread.</summary>
    public void ShowStartupError(EngineStart start)
    {
        StartupErrorText = RunSentences.ForStartup(start.Outcome);
        LogDirectory = start.LogDirectory;
        Stage = AppStage.StartupError;
    }

    /// <summary>Opens Settings on Providers: where a blocked composer and an error row send the user.</summary>
    public void OpenProviders()
    {
        Settings?.Select(SettingsViewModel.ProvidersSection);
        SelectedDestination = RailDestination.Settings;
    }

    partial void OnSelectedDestinationChanged(RailDestination value)
    {
        MarkSelection();
        OnPropertyChanged(nameof(ShowsWorkspace));
        OnPropertyChanged(nameof(ShowsSettings));
        OnPropertyChanged(nameof(ShowsNotBuilt));
        OnPropertyChanged(nameof(NotBuiltTitle));
        if (value == RailDestination.Settings && Settings is { IsProviders: true } settings)
        {
            _ = settings.RefreshAsync();
        }
    }

    /// <summary>The rail's "New thread": a new Scratchpad thread in the Workspace. Does nothing until the engine is ready.</summary>
    [RelayCommand]
    private void NewThread()
    {
        if (Workspace is not { } workspace)
        {
            return;
        }

        SelectedDestination = RailDestination.Workspace;
        workspace.NewScratchpadThreadCommand.Execute(null);
    }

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
