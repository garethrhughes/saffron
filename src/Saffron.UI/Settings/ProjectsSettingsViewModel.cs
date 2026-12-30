using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Saffron.Contracts.Commits;
using Saffron.Contracts.Threads;
using Saffron.Contracts.Workspace;
using Saffron.UI.Commits;
using Saffron.UI.Controls;
using Saffron.UI.Infrastructure;
using Saffron.UI.Threads;
using Saffron.UI.Workspace;

namespace Saffron.UI.Settings;

/// <summary>What Settings, Projects works with.</summary>
/// <param name="Agents">The agents of a project, for its review rule's list of them.</param>
public sealed record ProjectsServices(
    IProjectSettings Settings, IReviewRules Rules, IProjectList Projects, Func<string, CancellationToken, Task<IReadOnlyList<AgentChoice>>> Agents, DialogPresenter Dialogs, IUiDispatcher Ui)
{
    /// <summary>What asks the engine, off the UI thread. A test gives one that runs what it is given in order.</summary>
    public TaskScheduler Work { get; init; } = TaskScheduler.Default;
}

/// <summary>
/// Settings, Projects (SettingsProjectCommands; feature 0047, round D): the Workspace's projects, where the new threads of each run, and, for the one that is open, its
/// review rule and its commands. It accepts nothing and starts nothing (D-S2). The engine is asked off the UI thread and its answers are applied on it.
/// </summary>
public sealed partial class ProjectsSettingsViewModel : ObservableObject
{
    private readonly ProjectsServices _services;
    private bool _isShown;

    public ProjectsSettingsViewModel(ProjectsServices services)
    {
        ArgumentNullException.ThrowIfNull(services);
        _services = services;
        _services.Projects.ProjectsChanged += OnProjectsChanged;
    }

    public ObservableCollection<ProjectSettingsItem> Projects { get; } = [];

    [ObservableProperty]
    public partial bool IsEmpty { get; private set; } = true;

    public IAsyncRelayCommand OpenFolderCommand => _services.Projects.OpenFolderCommand;

    /// <summary>The one project that is open; null for none.</summary>
    [ObservableProperty]
    public partial OpenedProject? Opened { get; private set; }

    /// <summary>The two places of a project's new threads, over the page beside its button.</summary>
    public PopoverList PlaceMenu { get; } = new();

    [ObservableProperty]
    public partial bool IsPlaceMenuOpen { get; private set; }

    /// <summary>The page is on screen: its projects as they stand, read again.</summary>
    public Task RefreshAsync()
    {
        _isShown = true;
        Sync();
        return Task.WhenAll([.. Projects.Select(project => project.ReadAsync()), Opened?.ReadRuleAsync() ?? Task.CompletedTask]);
    }

    /// <summary>The page is gone: nothing that was typed on it is kept.</summary>
    public void Leave()
    {
        _isShown = false;
        ClosePlaceMenu();
        Show(null);
    }

    [RelayCommand]
    private void ClosePlaceMenu() => IsPlaceMenuOpen = false;

    internal void OpenPlaceMenu(ProjectSettingsItem project)
    {
        if (IsPlaceMenuOpen)
        {
            ClosePlaceMenu();
            return;
        }

        PlaceMenu.Show(ProjectSentences.NewThreadsIn, new[] { WorkspaceKind.Worktree, WorkspaceKind.Checkout }.Select(kind => PopoverItem.Option(
            PlaceSentences.LocationLabel(kind),
            new AsyncRelayCommand(() =>
            {
                ClosePlaceMenu();
                return project.PlaceAsync(kind);
            }),
            isCurrent: kind == project.NewThreadsIn)));
        IsPlaceMenuOpen = true;
    }

    internal Task ToggleAsync(ProjectSettingsItem project)
    {
        ClosePlaceMenu();
        Show(project.IsOpen ? null : project);
        return Opened is { } opened ? Task.WhenAll(project.ReadAsync(), opened.ReadRuleAsync()) : Task.CompletedTask;
    }

    private void Show(ProjectSettingsItem? project)
    {
        foreach (ProjectSettingsItem item in Projects)
        {
            item.Close();
        }

        Opened = project?.Open();
    }

    private void OnProjectsChanged()
    {
        if (!_isShown)
        {
            return;
        }

        foreach (ProjectSettingsItem added in Sync())
        {
            _ = added.ReadAsync();
        }
    }

    /// <summary>The rows as the Workspace lists the projects. A row that stays keeps what is open and typed in it. Returns the ones that are new.</summary>
    private List<ProjectSettingsItem> Sync()
    {
        IReadOnlyList<ProjectRow> listed = _services.Projects.Projects;
        List<ProjectSettingsItem> added = [];
        foreach (ProjectSettingsItem gone in Projects.Where(item => listed.All(row => row.Id != item.Id)).ToArray())
        {
            Projects.Remove(gone);
            if (Opened?.Project == gone)
            {
                Opened = null;
            }
        }

        for (int index = 0; index < listed.Count; index++)
        {
            ProjectSettingsItem? item = Projects.FirstOrDefault(shown => shown.Id == listed[index].Id);
            if (item is null)
            {
                item = new ProjectSettingsItem(this, _services, listed[index].Id);
                Projects.Insert(index, item);
                added.Add(item);
            }
            else if (Projects.IndexOf(item) != index)
            {
                Projects.Move(Projects.IndexOf(item), index);
            }

            item.Take(listed[index], hasRule: index > 0);
        }

        IsEmpty = Projects.Count == 0;
        return added;
    }
}

/// <summary>One project's row.</summary>
public sealed partial class ProjectSettingsItem : ObservableObject
{
    private readonly ProjectsSettingsViewModel _page;
    private readonly ProjectsServices _services;

    // Done once the last request asked for has shown its answer.
    private Task _shown = Task.CompletedTask;

    internal ProjectSettingsItem(ProjectsSettingsViewModel page, ProjectsServices services, string id)
    {
        _page = page;
        _services = services;
        Id = id;
    }

    public string Id { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ToggleName), nameof(PlaceName), nameof(RemoveName))]
    public partial string Name { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial string Path { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial string ThreadsText { get; private set; } = string.Empty;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ChoosePlaceCommand))]
    public partial bool IsMissing { get; private set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RemoveCommand))]
    public partial bool CanRemove { get; private set; }

    /// <summary>A rule stands over every row but the first.</summary>
    [ObservableProperty]
    public partial bool HasRule { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PlaceText), nameof(PlaceName))]
    public partial WorkspaceKind NewThreadsIn { get; private set; } = WorkspaceKind.Worktree;

    /// <summary>Why the last change of this project was not made, or its settings not read; empty for nothing.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasProblem))]
    public partial string Problem { get; private set; } = string.Empty;

    public bool HasProblem => Problem.Length > 0;

    /// <summary>What is drawn under the row while it is open: one item, or none.</summary>
    public ObservableCollection<OpenedProject> Parts { get; } = [];

    public bool IsOpen => Parts.Count > 0;

    public bool IsClosed => !IsOpen;

    public string ToggleName => $"{(IsOpen ? "Close" : "Open")} {Name}";

    public string PlaceText => PlaceSentences.LocationLabel(NewThreadsIn);

    public string PlaceName => $"New threads in {Name}: {PlaceText}";

    /// <summary>False for a folder that is no git repository: its new threads run in the checkout, which is said as text (DQ-502).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasOnePlace))]
    [NotifyCanExecuteChangedFor(nameof(ChoosePlaceCommand))]
    public partial bool HasPlaces { get; private set; } = true;

    public bool HasOnePlace => !HasPlaces;

    public string RemoveName => $"Remove {Name} from Saffron";

    [RelayCommand]
    private Task ToggleAsync() => _page.ToggleAsync(this);

    private bool CanChoosePlace => !IsMissing && HasPlaces;

    [RelayCommand(CanExecute = nameof(CanChoosePlace))]
    private void ChoosePlace() => _page.OpenPlaceMenu(this);

    [RelayCommand(CanExecute = nameof(CanRemove))]
    private async Task RemoveAsync()
    {
        try
        {
            await _services.Projects.RemoveProjectAsync(Id).ConfigureAwait(false);
        }
        catch (Exception failure) when (failure is not OperationCanceledException)
        {
            _services.Ui.Post(() => Problem = ProjectSentences.CouldNotRemove);
        }
    }

    internal void Take(ProjectRow row, bool hasRule)
    {
        Name = row.Name;
        Path = row.DisplayPath;
        ThreadsText = ProjectSentences.Threads(row.Threads.Count);
        IsMissing = row.Availability == ProjectAvailability.Missing;
        CanRemove = row.CanRemove;
        HasRule = hasRule;
    }

    internal OpenedProject Open()
    {
        OpenedProject opened = new(this, _services);
        Parts.Add(opened);
        OnOpenChanged();
        return opened;
    }

    internal void Close()
    {
        if (IsOpen)
        {
            Parts.Clear();
            OnOpenChanged();
        }
    }

    private void OnOpenChanged()
    {
        OnPropertyChanged(nameof(IsOpen));
        OnPropertyChanged(nameof(IsClosed));
        OnPropertyChanged(nameof(ToggleName));
    }

    internal Task ReadAsync() => AskAsync(settings => settings.ReadAsync(Id, CancellationToken.None), ProjectSentences.CouldNotRead);

    internal async Task PlaceAsync(WorkspaceKind kind)
    {
        if (await AskAsync(settings => settings.SetNewThreadsInAsync(Id, kind, CancellationToken.None), ProjectSentences.CouldNotSave).ConfigureAwait(false) is { Problem: null })
        {
            _services.Ui.Post(() => _services.Projects.NewThreadsStartIn(Id, kind));
        }
    }

    /// <summary>
    /// Asks the engine and shows its answer. One project's requests run one after another, in the order they were made, so no answer is older than what is shown. One that
    /// fails says so and leaves what is shown (D-S9); so does a refusal, with the engine's reason. Null when it failed.
    /// </summary>
    /// <param name="refused">Told of the engine's refusal, on the UI thread, in place of this row.</param>
    /// <param name="done">Called on the UI thread, before the answer is shown, once the change is made.</param>
    internal async Task<ProjectSettings?> AskAsync(
        Func<IProjectSettings, Task<ProjectSettings?>> ask, string failed, Action<string>? refused = null, Action? done = null)
    {
        refused ??= problem => Problem = problem;
        TaskCompletionSource shown = new(TaskCreationOptions.RunContinuationsAsynchronously);
        await Interlocked.Exchange(ref _shown, shown.Task).ConfigureAwait(false);
        try
        {
            return await AskNowAsync(ask, failed, refused, done).ConfigureAwait(false);
        }
        finally
        {
            shown.SetResult();
        }
    }

    private async Task<ProjectSettings?> AskNowAsync(Func<IProjectSettings, Task<ProjectSettings?>> ask, string failed, Action<string> refused, Action? done)
    {
        ProjectSettings? answer;
        try
        {
            answer = await Task.Factory.StartNew(() => ask(_services.Settings), CancellationToken.None, TaskCreationOptions.DenyChildAttach, _services.Work).Unwrap().ConfigureAwait(false);
        }
        catch (Exception failure) when (failure is not OperationCanceledException)
        {
            // The engine's own failure (a store that could not be written or read): nothing of it is shown but the sentence.
            _services.Ui.Post(() => refused(failed));
            return null;
        }

        _services.Ui.Post(() =>
        {
            if (answer is null)
            {
                return;
            }

            Problem = string.Empty;
            if (answer.Problem is string problem)
            {
                refused(problem);
            }
            else
            {
                done?.Invoke();
            }

            NewThreadsIn = answer.NewThreadsIn;
            HasPlaces = answer.IsRepository;
            Parts.FirstOrDefault()?.Take(answer);
        });
        return answer;
    }
}

/// <summary>What the open project shows: its review rule and its commands.</summary>
public sealed partial class OpenedProject : ObservableObject
{
    private readonly ProjectsServices _services;

    internal OpenedProject(ProjectSettingsItem project, ProjectsServices services)
    {
        Project = project;
        _services = services;
        Folders = [new ProjectFolderItem(project, string.Empty)];
    }

    public ProjectSettingsItem Project { get; }

    public string RuleName => $"Change the review rule of {Project.Name}";

    /// <summary>The rule's reviewers; the project's own agents are marked "project" (D-S10).</summary>
    [ObservableProperty]
    public partial string RuleSummary { get; private set; } = string.Empty;

    /// <summary>Why the stored rule can't be read; empty for nothing.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasRuleProblem))]
    public partial string RuleProblem { get; private set; } = string.Empty;

    public bool HasRuleProblem => RuleProblem.Length > 0;

    /// <summary>The rule in rows, while it is changed; the same editor as the Commit panel's.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEditingRule), nameof(ShowsRule))]
    public partial ReviewRuleEditor? RuleEditor { get; private set; }

    public bool IsEditingRule => RuleEditor is not null;

    public bool ShowsRule => RuleEditor is null;

    /// <summary>The project's folders with their commands (feature 0051, AC-24): the top folder first, always there.</summary>
    public ObservableCollection<ProjectFolderItem> Folders { get; }

    /// <summary>The top folder's commands.</summary>
    public ObservableCollection<ProjectCommandItem> Commands => Folders[0].Commands;

    /// <summary>What Saffron didn't take when it looked for the project's folders, a sentence each; empty for nothing.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasFolderNotes))]
    public partial string FolderNotes { get; private set; } = string.Empty;

    public bool HasFolderNotes => FolderNotes.Length > 0;

    /// <summary>Why the project's commands file can't be used (D-S8); empty for nothing.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasFileProblem))]
    public partial string FileProblem { get; private set; } = string.Empty;

    public bool HasFileProblem => FileProblem.Length > 0;

    [ObservableProperty]
    public partial bool HasAcceptance { get; private set; }

    [RelayCommand]
    private Task<ProjectSettings?> DetectAgainAsync() => Project.AskAsync(settings => settings.DetectAgainAsync(Project.Id, CancellationToken.None), ProjectSentences.CouldNotSave);

    [RelayCommand]
    private Task<ProjectSettings?> WithdrawAsync() => Project.AskAsync(settings => settings.WithdrawAcceptanceAsync(Project.Id, CancellationToken.None), ProjectSentences.CouldNotSave);

    internal async Task ReadRuleAsync()
    {
        if (await AskRuleAsync().ConfigureAwait(false) is { } view)
        {
            _services.Ui.Post(() => ShowRule(view));
        }
    }

    // The stored rule; null when it could not be read, which the row then says.
    private async Task<ReviewRuleView?> AskRuleAsync()
    {
        try
        {
            return await Task.Run(() => _services.Rules.ReadAsync(Project.Id, CancellationToken.None)).ConfigureAwait(false);
        }
        catch (Exception failure) when (failure is not OperationCanceledException)
        {
            _services.Ui.Post(() => RuleProblem = ProjectSentences.CouldNotRead);
            return null;
        }
    }

    private void ShowRule(ReviewRuleView view)
    {
        RuleSummary = CommitSentences.RuleSummary(view);
        RuleProblem = view.Problem ?? string.Empty;
    }

    [RelayCommand]
    private async Task ChangeRuleAsync()
    {
        if (await AskRuleAsync().ConfigureAwait(false) is not { } view)
        {
            return;
        }

        _services.Ui.Post(() =>
        {
            ShowRule(view);
            if (!IsEditingRule)
            {
                RuleEditor = new ReviewRuleEditor(_services.Rules, _services.Ui, view.Reviewers, stop => _services.Agents(Project.Id, stop), SaveRuleAsync, () => RuleEditor = null);
            }
        });
    }

    private async Task SaveRuleAsync(IReadOnlyList<ReviewRequirement> reviewers)
    {
        ReviewRuleView? view;
        try
        {
            view = await Task.Run(() => _services.Rules.SetAsync(Project.Id, reviewers, CancellationToken.None)).ConfigureAwait(false);
        }
        catch (Exception failure) when (failure is not OperationCanceledException)
        {
            view = null;
        }

        _services.Ui.Post(() =>
        {
            if ((view is null ? ProjectSentences.CouldNotSave : view.Problem) is string problem)
            {
                RuleEditor?.Refuse(problem);
                return;
            }

            RuleEditor = null;
            ShowRule(view!);
        });
    }

    internal void Take(ProjectSettings settings)
    {
        FileProblem = settings.FileProblem ?? string.Empty;
        HasAcceptance = settings.HasAcceptance;
        FolderNotes = string.Join(' ', ProjectSentences.FolderNotes(settings));
        ProjectPartRow top = settings.Parts.FirstOrDefault(part => part.Folder.Length == 0) ?? new ProjectPartRow(string.Empty, string.Empty, string.Empty, IsLeftOut: false);
        ProjectPartRow[] folders = [top, .. settings.Parts.Where(part => part.Folder.Length > 0)];
        foreach (ProjectFolderItem gone in Folders.Where(item => folders.All(part => part.Folder != item.Folder)).ToArray())
        {
            Folders.Remove(gone);
        }

        for (int index = 0; index < folders.Length; index++)
        {
            ProjectFolderItem? item = Folders.FirstOrDefault(shown => shown.Folder == folders[index].Folder);
            if (item is null)
            {
                item = new ProjectFolderItem(Project, folders[index].Folder);
                Folders.Insert(index, item);
            }
            else if (Folders.IndexOf(item) != index)
            {
                Folders.Move(Folders.IndexOf(item), index);
            }

            item.Take(folders[index], settings, isHeaded: folders.Length > 1);
        }
    }
}

/// <summary>A folder of the project with project files of its own (feature 0051, AC-24; DQ-552): its heading, and its commands under it.</summary>
public sealed partial class ProjectFolderItem : ObservableObject
{
    // Each shown even when nothing sets it, in this order; any other name of the project comes after them.
    private static readonly string[] Always = ["build", "test", "lint", "install", ProjectSentences.CheckName];

    private readonly ProjectSettingsItem _project;

    internal ProjectFolderItem(ProjectSettingsItem project, string folder)
    {
        _project = project;
        Folder = folder;
    }

    /// <summary>Which folder it is, for the engine: never drawn. Empty for the top folder.</summary>
    internal string Folder { get; }

    public bool IsTop => Folder.Length == 0;

    public bool IsBelow => !IsTop;

    /// <summary>With one folder there is no heading.</summary>
    [ObservableProperty]
    public partial bool IsHeaded { get; private set; }

    /// <summary>The folder as it is drawn, with a code for each character that can't be seen.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HeadingName), nameof(SwitchName))]
    public partial string Shown { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial string Kind { get; private set; } = string.Empty;

    /// <summary>The top folder of a project that has project files only below it can't be left out: nothing of it is checked.</summary>
    [ObservableProperty]
    public partial bool HasSwitch { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsLeftOut), nameof(SwitchName))]
    public partial bool IsInCheck { get; private set; } = true;

    public bool IsLeftOut => !IsInCheck;

    public string HeadingName => IsTop ? ProjectSentences.TopFolder : Shown;

    public string SwitchName => _leavesDetectedOut ? ProjectSentences.LeaveDetectedOutName(IsLeftOut) : ProjectSentences.LeaveOutName(IsTop ? "the top folder" : Shown, IsLeftOut);

    /// <summary>Beside the switch while it is off.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SwitchName))]
    public partial string LeftOutText { get; private set; } = ProjectSentences.LeftOut;

    /// <summary>The top folder's, while a check of the project's own runs whatever the switch says.</summary>
    private bool _leavesDetectedOut;

    public ObservableCollection<ProjectCommandItem> Commands { get; } = [];

    [RelayCommand]
    private Task<ProjectSettings?> ToggleAsync()
    {
        bool leaveOut = IsInCheck;
        return _project.AskAsync(settings => settings.SetPartLeftOutAsync(_project.Id, Folder, leaveOut, CancellationToken.None), ProjectSentences.CouldNotSave);
    }

    internal void Take(ProjectPartRow part, ProjectSettings settings, bool isHeaded)
    {
        IsHeaded = isHeaded;
        Shown = part.Shown;
        Kind = part.Kind;
        HasSwitch = isHeaded && settings.Parts.Any(row => row.Folder == Folder);
        _leavesDetectedOut = IsTop && ProjectSentences.OwnCheckRuns(settings);
        LeftOutText = _leavesDetectedOut ? ProjectSentences.DetectedLeftOut : ProjectSentences.LeftOut;
        IsInCheck = !part.IsLeftOut;
        ProjectCommandRow[] commands = [.. settings.Commands.Where(command => command.Folder == Folder)];
        string[] names = [.. Always, .. commands.Select(command => command.Name).Where(name => !Always.Contains(name, StringComparer.Ordinal))];
        foreach (ProjectCommandItem gone in Commands.Where(item => !names.Contains(item.Name, StringComparer.Ordinal)).ToArray())
        {
            Commands.Remove(gone);
        }

        bool hasOwn = commands.Any(command => command.Origin == ProjectCommandOrigin.User && command.Name != ProjectSentences.CheckName);
        for (int index = 0; index < names.Length; index++)
        {
            ProjectCommandItem? item = Commands.FirstOrDefault(shown => shown.Name == names[index]);
            if (item is null)
            {
                item = new ProjectCommandItem(_project, this, names[index]);
                Commands.Insert(index, item);
            }
            else if (Commands.IndexOf(item) != index)
            {
                Commands.Move(Commands.IndexOf(item), index);
            }

            ProjectCommandRow? command = commands.FirstOrDefault(row => row.Name == item.Name);
            bool isCheck = item.Name == ProjectSentences.CheckName;
            item.Take(command, isCheck && hasOwn && command?.Origin == ProjectCommandOrigin.Detected, isCheck && IsTop && isHeaded ? ProjectSentences.OwnCheck(settings.Parts.Count) : string.Empty);
        }
    }
}

/// <summary>One of the project's commands: the line the next thread would use and where it is from, and the user's own while it is typed.</summary>
public sealed partial class ProjectCommandItem : ObservableObject
{
    private readonly ProjectSettingsItem _project;
    private readonly ProjectFolderItem _folder;

    internal ProjectCommandItem(ProjectSettingsItem project, ProjectFolderItem folder, string name)
    {
        _project = project;
        _folder = folder;
        Name = name;
    }

    // Two folders can have a command of one name, so a control's name says which it is for.
    private string Command => _folder.IsTop ? $"{Name} command" : $"{Name} command for {_folder.Shown}";

    public string Name { get; }

    /// <summary>The line, hidden characters replaced; empty when nothing sets it.</summary>
    [ObservableProperty]
    public partial string Line { get; private set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasLine), nameof(IsOwn), nameof(SourceText), nameof(EditText), nameof(EditName), nameof(ShowsClear), nameof(IsOwnCheck))]
    public partial ProjectCommandOrigin? Origin { get; private set; }

    /// <summary>A file's or an agent's command waits for the user's answer at a thread's start: said in the warning's ink.</summary>
    [ObservableProperty]
    public partial bool WaitsForAcceptance { get; private set; }

    /// <summary>This is the joined check of Saffron's own detection, and the user has a command of another name, which isn't in it.</summary>
    [ObservableProperty]
    public partial bool ShowsCheckNote { get; private set; }

    /// <summary>For the top folder's check of a project with other folders (feature 0051, AC-11): what a check of the user's own there means; otherwise empty.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasOwnCheckNote), nameof(IsOwnCheck))]
    public partial string OwnCheckNote { get; private set; } = string.Empty;

    public bool HasOwnCheckNote => OwnCheckNote.Length > 0;

    /// <summary>The line is the user's or the repository's file's, so it is the only check that runs.</summary>
    public bool IsOwnCheck => HasOwnCheckNote && Origin is (ProjectCommandOrigin.User or ProjectCommandOrigin.Repository);

    public bool HasLine => Origin is not null;

    public bool IsOwn => Origin == ProjectCommandOrigin.User;

    public string SourceText => Origin is { } origin ? ProjectSentences.Source(origin) : ProjectSentences.NotSet;

    public string EditText => Origin switch
    {
        null => ProjectSentences.Set,
        ProjectCommandOrigin.User => ProjectSentences.Change,
        _ => ProjectSentences.UseMyOwn,
    };

    public string EditName => Origin switch
    {
        null => $"Set your own {Command}",
        ProjectCommandOrigin.User => $"Change your own {Command}",
        _ => $"Use my own {Command}",
    };

    public string ClearName => $"Clear your own {Command}";

    public string SaveName => $"Save your own {Command}";

    public string CancelName => $"Cancel your own {Command}";

    public string FieldName => $"Your own {Command}";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsLine), nameof(ShowsClear))]
    public partial bool IsEditing { get; private set; }

    public bool ShowsLine => !IsEditing;

    /// <summary>The field was opened empty over a line that isn't the user's (DQ-500).</summary>
    [ObservableProperty]
    public partial bool SaysWhyEmpty { get; private set; }

    public bool ShowsClear => IsOwn && !IsEditing;

    [ObservableProperty]
    public partial string Text { get; set; } = string.Empty;

    /// <summary>Why the typed line was not saved; empty for nothing.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasProblem))]
    public partial string Problem { get; private set; } = string.Empty;

    public bool HasProblem => Problem.Length > 0;

    internal void Take(ProjectCommandRow? command, bool checkNote, string ownCheckNote)
    {
        Line = command?.Line ?? string.Empty;
        Origin = command?.Origin;
        WaitsForAcceptance = command is { IsAccepted: false };
        ShowsCheckNote = checkNote;
        OwnCheckNote = ownCheckNote;
    }

    /// <summary>
    /// The field starts with the user's own line, or the one Saffron detected. A file's or an agent's is not put in it: saving would make it the user's own, listed to
    /// agents, without the question a thread's start asks about it (D-S2).
    /// </summary>
    [RelayCommand]
    private void Edit()
    {
        SaysWhyEmpty = Origin is ProjectCommandOrigin.Repository or ProjectCommandOrigin.Agent;
        Text = SaysWhyEmpty ? string.Empty : Line;
        Problem = string.Empty;
        IsEditing = true;
    }

    [RelayCommand]
    private void Cancel()
    {
        IsEditing = false;
        Text = string.Empty;
        Problem = string.Empty;
    }

    [RelayCommand]
    private Task<ProjectSettings?> SaveAsync()
    {
        string line = Text;
        return _project.AskAsync(
            settings => settings.SetCommandAsync(_project.Id, _folder.Folder, Name, line, CancellationToken.None), ProjectSentences.CouldNotSave, problem => Problem = problem, Cancel);
    }

    [RelayCommand]
    private Task<ProjectSettings?> ClearAsync() => _project.AskAsync(settings => settings.ClearCommandAsync(_project.Id, _folder.Folder, Name, CancellationToken.None), ProjectSentences.CouldNotSave);
}
