using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Maui;
using Saffron.Contracts.Connections;
using Saffron.Contracts.Hosting;
using Saffron.Contracts.Input;
using Saffron.Contracts.Threads;
using Saffron.Contracts.Windowing;
using Saffron.UI.Agents;
using Saffron.UI.Changes;
using Saffron.UI.Controls;
using Saffron.UI.Design;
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

    /// <summary>The window's title alone, and its end after a thread's or a page's name (item 7).</summary>
    public const string AppName = Saffron.Contracts.Hosting.AppIdentity.DisplayName;

    /// <summary>Above nine the pill stops counting (item 18).</summary>
    public const int NeedsYouCountShown = 9;

    private const string TitleSeparator = " — ";

    private readonly IWindowChrome _windowChrome;
    private readonly IClipboardWriter? _clipboard;
    private EngineStart? _start;

    /// <param name="clipboard">Where Copy details puts its text; a head without a clipboard passes none and the button is not offered.</param>
    public ShellViewModel(IWindowChrome windowChrome, IKeyboardService keyboard, IClipboardWriter? clipboard = null)
    {
        _windowChrome = windowChrome;
        windowChrome.LeadingInsetChanged += (_, _) => OnPropertyChanged(nameof(TopBarPadding));
        _clipboard = clipboard;
        CommandBarShortcut = keyboard.Describe(CommandBarChord);
        RelayCommand<RailItem> select = new(item => PressRail(item!.Destination));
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

    /// <summary>The top bar's padding, with the system's own window buttons kept clear at the leading edge (macOS).</summary>
    public Thickness TopBarPadding => new(
        Metrics.TopBar.PaddingHorizontal + _windowChrome.LeadingInset, 0, Metrics.TopBar.PaddingHorizontal, 0);

    [ObservableProperty]
    public partial RailDestination SelectedDestination { get; set; } = RailDestination.Workspace;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsSidePanel))]
    public partial bool IsSidePanelVisible { get; set; } = true;

    /// <summary>The side panel: toggled by the user, never on a start-up page, and not while a thread's changes fill the window (feature 0050, AC-6).</summary>
    public bool ShowsSidePanel => IsSidePanelVisible && ShowsDestinations && !(ShowsWorkspace && Workspace is { ChangesPanel.IsWhole: true });

    /// <summary>How many threads are waiting on the user. The status pill is hidden at zero.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasThreadsNeedingYou))]
    [NotifyPropertyChangedFor(nameof(NeedsYouText))]
    public partial int ThreadsNeedingYou { get; set; }

    public bool HasThreadsNeedingYou => ThreadsNeedingYou > 0;

    /// <summary>"1 needs you", as the frame writes it; "2 need you" for any other count; "9+ need you" above nine (item 18).</summary>
    public string NeedsYouText => ThreadsNeedingYou > NeedsYouCountShown
        ? string.Create(CultureInfo.CurrentCulture, $"{NeedsYouCountShown}+ need you")
        : string.Create(CultureInfo.CurrentCulture, $"{ThreadsNeedingYou} {(ThreadsNeedingYou == 1 ? "needs" : "need")} you");

    /// <summary>The pill's tooltip: the thread a click opens (item 19).</summary>
    [ObservableProperty]
    public partial string NeedsYouTooltip { get; private set; } = string.Empty;

    /// <summary>The app's version, set by the head: Copy details carries it.</summary>
    public string AppVersion { get; set; } = string.Empty;

    /// <summary>
    /// The fixture this window is showing in place of the real engine or the real data; empty for the real
    /// app. Set by a development build's head. While it is set the top bar says so, whatever else is on screen.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsFixture))]
    [NotifyPropertyChangedFor(nameof(FixtureBanner))]
    public partial string FixtureName { get; set; } = string.Empty;

    public bool IsFixture => FixtureName.Length > 0;

    /// <summary>A pill after the needs-you pill: warn border and text, no fill, Geist Mono 11 (frame States, fixture banner).</summary>
    public string FixtureBanner => $"FIXTURE {FixtureName}: not your real data";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsStartupError), nameof(ShowsWorkspace), nameof(ShowsSettings), nameof(ShowsAgents), nameof(ShowsNotBuilt), nameof(ShowsDestinations), nameof(ShowsSidePanel))]
    public partial AppStage Stage { get; private set; } = AppStage.Starting;

    /// <summary>The window's title: the open thread's or the page's name, then " — Saffron"; "Saffron" alone otherwise (item 7).</summary>
    [ObservableProperty]
    public partial string WindowTitle { get; private set; } = AppName;

    /// <summary>The Workspace destination, once the engine is ready.</summary>
    [ObservableProperty]
    public partial WorkspaceViewModel? Workspace { get; private set; }

    /// <summary>The Agents and skills destination, once the engine is ready (feature 0010).</summary>
    [ObservableProperty]
    public partial AgentsViewModel? Agents { get; private set; }

    /// <summary>The Settings destination, once the engine is ready.</summary>
    [ObservableProperty]
    public partial SettingsViewModel? Settings { get; private set; }

    /// <summary>The start-up page's title (DQ-24, frame Dialogs).</summary>
    [ObservableProperty]
    public partial string StartupTitle { get; private set; } = string.Empty;

    /// <summary>The start-up page's one sentence.</summary>
    [ObservableProperty]
    public partial string StartupErrorText { get; private set; } = string.Empty;

    /// <summary>The start-up page offers Copy details: its page asks for one and the head has a clipboard.</summary>
    [ObservableProperty]
    public partial bool ShowsCopyDetails { get; private set; }

    /// <summary>Where the log is: Copy details carries it.</summary>
    [ObservableProperty]
    public partial string LogDirectory { get; private set; } = string.Empty;

    public bool IsStartupError => Stage == AppStage.StartupError;

    /// <summary>The rail, the side panel and the command field: not on a start-up page, which has the top bar and no destinations.</summary>
    public bool ShowsDestinations => Stage != AppStage.StartupError;

    public bool ShowsWorkspace => Stage == AppStage.Ready && SelectedDestination == RailDestination.Workspace;

    public bool ShowsSettings => Stage == AppStage.Ready && SelectedDestination == RailDestination.Settings;

    public bool ShowsAgents => Stage == AppStage.Ready && SelectedDestination == RailDestination.AgentsAndSkills;

    /// <summary>A destination that is not built: its rail icon at 40px, its name and "Not in this version yet." (DQ-25, frame Dialogs).</summary>
    public bool ShowsNotBuilt => Stage == AppStage.Ready && IsNotBuilt(SelectedDestination);

    public string NotBuiltTitle => Selected.Label;

    public string NotBuiltIcon => Selected.IconData;

    public string NotBuiltText { get; } = "Not in this version yet.";

    private RailItem Selected => Destinations.Concat(BottomDestinations).First(item => item.Destination == SelectedDestination);

    /// <summary>The engine started: the destinations get their view models. Call on the UI thread.</summary>
    public void ShowReady(WorkspaceViewModel workspace, SettingsViewModel settings)
    {
        Workspace = workspace;
        Settings = settings;
        Agents = workspace.Agents;
        workspace.Agents.OpensWorkspace += (_, _) => SelectedDestination = RailDestination.Workspace;
        workspace.OpensAgents += (_, _) => Go(RailDestination.AgentsAndSkills);
        workspace.AllThreads.OpensGeneral += OpenGeneral;
        workspace.PropertyChanged += (_, args) =>
        {
            switch (args.PropertyName)
            {
                case nameof(WorkspaceViewModel.NeedsYouCount):
                    ThreadsNeedingYou = workspace.NeedsYouCount;
                    break;
                case nameof(WorkspaceViewModel.NextWaitingTitle):
                    NeedsYouTooltip = workspace.NextWaitingTitle;
                    break;
                case nameof(WorkspaceViewModel.OpenThreadTitle):
                    UpdateWindowTitle();
                    break;
            }
        };
        workspace.ChangesPanel.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(ChangesPanelState.IsWhole))
            {
                OnPropertyChanged(nameof(ShowsSidePanel));
            }
        };
        settings.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(SettingsViewModel.SelectedSection))
            {
                UpdateWindowTitle();
            }
        };
        ThreadsNeedingYou = workspace.NeedsYouCount;
        NeedsYouTooltip = workspace.NextWaitingTitle;
        Stage = AppStage.Ready;
        workspace.SetShown(ShowsWorkspace);
        UpdateWindowTitle();
    }

    /// <summary>The engine did not start: its start-up page, and no service is ever called. Call on the UI thread.</summary>
    public void ShowStartupError(EngineStart start)
    {
        _start = start;
        StartupPage page = StartupPage.For(start.Outcome);
        StartupTitle = page.Title;
        StartupErrorText = page.Sentence;
        ShowsCopyDetails = page.CopiesDetails && _clipboard is not null;
        LogDirectory = start.LogDirectory;
        Stage = AppStage.StartupError;
        UpdateWindowTitle();
    }

    /// <summary>The pill: the Workspace, with the thread that has waited longest, or the next one (item 19).</summary>
    [RelayCommand]
    public Task OpenNextWaitingAsync()
    {
        if (Workspace is not { } workspace)
        {
            return Task.CompletedTask;
        }

        if (SelectedDestination == RailDestination.AgentsAndSkills && Agents is { IsDirty: true } agents)
        {
            agents.LeaveThen(() =>
            {
                SelectedDestination = RailDestination.Workspace;
                _ = workspace.OpenNextWaitingAsync();
            });
            return Task.CompletedTask;
        }

        SelectedDestination = RailDestination.Workspace;
        return workspace.OpenNextWaitingAsync();
    }

    /// <summary>
    /// A click on a thread's notification (feature 0037, AC-15): the Workspace, with that thread open. Any program on the
    /// session bus can ask for it, so it only selects a thread that is listed: any other id, or one that comes before the
    /// engine is ready or while a dialog asks something, changes nothing. Unsaved changes are asked about first.
    /// Call on the UI thread.
    /// </summary>
    public Task OpenThreadAsync(ThreadId thread)
    {
        if (Workspace is not { } workspace || !workspace.CanOpen(thread))
        {
            return Task.CompletedTask;
        }

        Task opened = Task.CompletedTask;
        Go(RailDestination.Workspace, () => opened = workspace.OpenFromNotificationAsync(thread));
        return opened;
    }

    /// <summary>The user pressed a key or a pointer button in the window: what an opening from outside held back may go on. On the UI thread.</summary>
    public void UserActed() => Workspace?.UserActed();

    /// <summary>Quit on a start-up page: closing the one window ends the app.</summary>
    [RelayCommand]
    private void Quit() => _windowChrome.Close();

    /// <summary>Copy details: the version, the outcome and the log folder, on the clipboard. Nothing is sent anywhere.</summary>
    [RelayCommand]
    private void CopyDetails()
    {
        if (_clipboard is null || _start is null)
        {
            return;
        }

        _clipboard.SetText($"{AppName} {AppVersion}\nStart-up: {_start.Outcome}\nLog folder: {_start.LogDirectory}");
    }

    /// <summary>Opens Settings on Providers: where a blocked composer and an error row send the user.</summary>
    public void OpenProviders()
    {
        Settings?.Select(SettingsViewModel.ProvidersSection);
        Go(RailDestination.Settings);
    }

    /// <summary>Opens Settings on General: where the footer of All threads says how many threads run at once can be changed (feature 0047, DQ-267).</summary>
    private void OpenGeneral()
    {
        Settings?.Select(SettingsViewModel.GeneralSection);
        Go(RailDestination.Settings);
    }

    /// <summary>
    /// Opens Settings on Connections, at <paramref name="connection"/> or at the file of the project <paramref name="projectId"/>: where the row of one that was left out
    /// sends the user (feature 0047, item 7). It starts and accepts nothing.
    /// </summary>
    public void OpenConnections(ConnectionRef? connection, string? projectId)
    {
        Settings?.Connections?.Seek(connection, projectId);
        Settings?.Select(SettingsViewModel.ConnectionsSection);
        Go(RailDestination.Settings);
    }

    /// <summary>
    /// A destination pressed in the rail. The way back to All threads (feature 0037, ADR 0077 point 11): Workspace pressed while
    /// already in the Workspace. DQ-263, and only here: another way in calls <see cref="WorkspaceViewModel.ShowAllThreadsAsync"/>.
    /// </summary>
    private void PressRail(RailDestination destination)
    {
        if (destination == RailDestination.Workspace && ShowsWorkspace)
        {
            _ = Workspace?.ShowAllThreadsAsync();
            return;
        }

        Go(destination);
    }

    /// <summary>
    /// Moves to <paramref name="destination"/>, then runs <paramref name="then"/>; leaving Agents and skills with a file
    /// that has unsaved changes asks first (feature 0010, AC-5). Call on the UI thread.
    /// </summary>
    private void Go(RailDestination destination, Action? then = null)
    {
        void Move()
        {
            SelectedDestination = destination;
            then?.Invoke();
        }

        if (SelectedDestination == RailDestination.AgentsAndSkills && destination != RailDestination.AgentsAndSkills && Agents is { } agents)
        {
            agents.LeaveThen(Move);
            return;
        }

        Move();
    }

    partial void OnSelectedDestinationChanged(RailDestination oldValue, RailDestination newValue)
    {
        if (oldValue == RailDestination.AgentsAndSkills)
        {
            Agents?.Hide();
        }

        if (oldValue == RailDestination.Settings)
        {
            Settings?.Leave();
        }

        if (newValue == RailDestination.AgentsAndSkills && Agents is { } agents)
        {
            _ = agents.ShowAsync();
        }
    }

    partial void OnSelectedDestinationChanged(RailDestination value)
    {
        MarkSelection();
        OnPropertyChanged(nameof(ShowsWorkspace));
        OnPropertyChanged(nameof(ShowsSidePanel));
        OnPropertyChanged(nameof(ShowsSettings));
        OnPropertyChanged(nameof(ShowsAgents));
        OnPropertyChanged(nameof(ShowsNotBuilt));
        OnPropertyChanged(nameof(NotBuiltTitle));
        OnPropertyChanged(nameof(NotBuiltIcon));
        UpdateWindowTitle();
        Workspace?.SetShown(ShowsWorkspace);
        if (value == RailDestination.Settings)
        {
            _ = Settings?.RefreshShownAsync();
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

        Go(RailDestination.Workspace, () => workspace.NewScratchpadThreadCommand.Execute(null));
    }

    [RelayCommand]
    private void ToggleSidePanel() => IsSidePanelVisible = !IsSidePanelVisible;

    [RelayCommand]
    private void MinimiseWindow() => _windowChrome.Minimise();

    [RelayCommand]
    private void ToggleMaximiseWindow() => _windowChrome.ToggleMaximise();

    [RelayCommand]
    private void CloseWindow() => _windowChrome.Close();

    private static bool IsNotBuilt(RailDestination destination) => destination is RailDestination.Workflows or RailDestination.RunHistory;

    private void UpdateWindowTitle()
    {
        string name = Stage != AppStage.Ready ? string.Empty : SelectedDestination switch
        {
            RailDestination.Workspace => Workspace?.OpenThreadTitle ?? string.Empty,
            RailDestination.Settings => Settings?.SelectedSection ?? string.Empty,
            _ => Selected.Label,
        };
        WindowTitle = name.Length > 0 ? name + TitleSeparator + AppName : AppName;
    }

    private void MarkSelection()
    {
        foreach (RailItem item in Destinations.Concat(BottomDestinations))
        {
            item.IsSelected = item.Destination == SelectedDestination;
        }
    }
}
