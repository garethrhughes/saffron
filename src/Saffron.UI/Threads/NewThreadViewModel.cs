using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Saffron.Contracts.Input;
using Saffron.Contracts.Providers;
using Saffron.Contracts.Threads;
using Saffron.Contracts.Workspace;
using Saffron.UI.Controls;
using Saffron.UI.Design;
using Saffron.UI.Infrastructure;
using Saffron.UI.Settings;
using Saffron.UI.Workspace;

namespace Saffron.UI.Threads;

/// <summary>Which of the row's chips has its list open (feature 0004, section 9.2).</summary>
public enum ChipMenu { None, Project, Location, Base, Agent }

/// <summary>
/// The New thread screen (docs/design/WsNew.dc.html). No thread exists while it is open: the record is
/// created by the first send. The half-written task is saved as a draft, debounced, and flushed when the
/// form is left. For a project, the row under the composer chooses where the thread runs (feature 0004,
/// section 9.2): the project, New worktree or My checkout, and the base. Each chip with a choice opens a popover over
/// the thread (DQ-48, DQ-61); a line under the chips says why there is one place, that a worktree is being made, or
/// why it could not be (DQ-53, DQ-54).
/// </summary>
public sealed partial class NewThreadViewModel : ObservableObject, IDisposable
{
    /// <summary>How long typing must pause before the draft is saved.</summary>
    public static readonly TimeSpan DraftDebounce = TimeSpan.FromMilliseconds(400);

    private static readonly KeyChord Escape = new(KeyModifiers.None, KeyNames.Escape);

    private readonly ThreadServices _services;
    private readonly IWorkspaceService _workspace;
    private readonly DraftSaves _saves;

    // The user chose to remove the project: its message goes with it, so nothing more of it is saved (infosec's L-3 on feature 0047, round I).
    private volatile bool _isRemoving;
    private readonly Lock _draftGate = new();
    private IReadOnlyList<ProjectRow> _projects = [];
    private WorkspaceOptions? _options;
    private IDisposable? _menuEscape;
    private bool _started;
    private Subscription? _subscription;
    private ITimer? _draftTimer;
    private string? _pendingDraft;

    // False until the stored draft has been put with what was typed, on the UI thread. Until then nothing is saved: the store may hold a
    // draft the user has not seen.
    private bool _draftSettled;

    // A message sent before that: the form waits for how the start ends, and its text is told from a stored draft that equals it.
    private bool _startingUnsettled;
    private string? _sentUnsettled;
    private string? _arrivedWhileStarting;
    private bool _disposed;
    private bool _applyingDraft;
    private CancellationTokenSource? _startCancel;
    private ITimer? _slowTimer;
    private IReadOnlyList<AgentChoice> _agents = [];

    /// <param name="saves">The window's draft saves, which outlive this form; null: this form's own.</param>
    public NewThreadViewModel(ThreadServices services, IWorkspaceService workspace, ThreadSource source, DraftSaves? saves = null)
    {
        _services = services;
        _workspace = workspace;
        Source = source;
        _saves = saves ?? new DraftSaves();
        Composer = new ComposerViewModel(ComposerForm.NewThread, services.Providers, StartAsync, services.OpenProviders)
        {
            IsKeyRepeat = () => services.Keyboard.IsRepeat,
            Answers = new CheckerSwitchViewModel((choice, _) => ChooseAnswersAsync(choice), services.Dialogs.ShowAsync),
            MayOpenPermissionList = () => CanChangePlacement,
            RegisterEscape = escape => services.Keyboard.Register(Escape, escape),
        };
        Composer.PropertyChanged += OnComposerChanged;
        RemoveProjectCommand = new AsyncRelayCommand(RemoveProjectAsync, () => CanRemoveProject);
        Composer.RemoveProjectCommand = RemoveProjectCommand;
        ToggleAgentMenuCommand = new AsyncRelayCommand(ToggleAgentMenuAsync, () => CanChangePlacement);
        Composer.ChipShaper = ShapeChip;
        OpenFolderKeyCap = services.Keyboard.Describe(WorkspaceViewModel.OpenFolderChord);
    }

    /// <summary>What "Open folder…" at the end of the project list runs: the side panel's Open folder (DQ-8).</summary>
    public System.Windows.Input.ICommand? OpenFolder { get; set; }

    private string OpenFolderKeyCap { get; }

    /// <summary>What "Import agents from a folder…" at the foot of the agent list runs, given the form's source (feature 0009, DQ-87).</summary>
    public Func<ThreadSource, Task>? ImportAgents { get; set; }

    /// <summary>Raised on the UI thread when a chip's list closes; true when Escape closed it, so focus goes back to the chip.</summary>
    public event Action<ChipMenu, bool>? MenuClosed;

    public ThreadSource Source { get; }

    public string Title { get; } = "New thread";

    public string EmptyStateText { get; } = "Send a message to start the thread.";

    public ComposerViewModel Composer { get; }

    /// <summary>The latest save of the draft: complete when nothing is on its way to the store.</summary>
    public Task DraftSave { get; private set; } = Task.CompletedTask;

    /// <summary>"Scratchpad", or a project's name: the header's pill and the project chip under the composer.</summary>
    [ObservableProperty]
    public partial string LocationLabel { get; private set; } = string.Empty;

    /// <summary>"Runs now. One other thread is working."</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(UnderRowText))]
    public partial string RunsLine { get; private set; } = RunSentences.RunsLine(0);

    /// <summary>True from Start thread until the worktree is made, refused or cancelled (DQ-54).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StatusLine), nameof(HasStatusLine), nameof(ShowsStatusLine), nameof(ShowsCancel))]
    [NotifyCanExecuteChangedFor(nameof(CancelStartCommand))]
    public partial bool IsMakingWorktree { get; private set; }

    /// <summary>Five seconds into making a worktree (DQ-54).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StatusLine))]
    public partial bool IsSlow { get; private set; }

    /// <summary>Why the last worktree could not be made, said in <c>danger</c> under the chips (DQ-54); null otherwise.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StatusLine), nameof(HasStatusLine), nameof(ShowsStatusLine), nameof(StatusIsDanger), nameof(Refusal), nameof(HasRefusal))]
    public partial ThreadRefused? Failure { get; private set; }

    /// <summary>The same, when it is one the user has to act on in their git settings: in its parts, under the chips (DQ-279, DQ-285); null otherwise.</summary>
    public RefusalText? Refusal => AgentProblem is null && Failure is { } failure ? WorktreeRefusals.ForStart(failure.Reason, failure.Setting) : null;

    /// <summary>
    /// The one line under the chips (DQ-53, DQ-54): why a worktree could not be made, "Making a worktree…" while one is
    /// made, or why the agent works in the project folder. Empty when there is nothing to say.
    /// </summary>
    public string StatusLine => AgentProblem is { } problem ? problem
        : Failure is { } failure ? Refusal?.Line ?? RunSentences.ForBlock(failure.Reason, _services.Providers.Words) ?? string.Empty
        : IsMakingWorktree ? (IsSlow ? $"{PlaceSentences.MakingWorktree} {PlaceSentences.LargeCheckouts}" : PlaceSentences.MakingWorktree)
        : _options?.Unavailable is { } reason && !SaidInComposersPlace(reason) ? PlaceSentences.ForUnavailable(reason, Composer.ProjectPath)
        : string.Empty;

    public bool HasRefusal => Refusal is not null;

    public bool HasStatusLine => StatusLine.Length > 0;

    /// <summary>The one line, when it is not a refusal in parts.</summary>
    public bool ShowsStatusLine => HasStatusLine && Refusal is null;

    /// <summary>A missing project's reason is DQ-51's sentence, which the composer's place already says (delta 2026-12-07, DQ-53).</summary>
    private bool SaidInComposersPlace(WorktreeUnavailable reason) => reason == WorktreeUnavailable.ProjectMissing && Composer.IsProjectMissing;

    public bool StatusIsDanger => Failure is not null || AgentProblem is not null;

    /// <summary>
    /// The line is a refused start, or a chosen agent or workflow gone: it leads with the 12 px cross in <c>danger</c> and
    /// is 12.5 px (WorkflowRows, "A start that is refused"; DQ-151, DQ-152). A worktree's failure keeps DQ-54's look.
    /// </summary>
    public bool StatusIsRefusal => AgentProblem is not null;

    /// <summary>
    /// The agent chosen on the agent chip (feature 0007, section 5); null is the built-in assistant. Kept only for the
    /// source it was chosen in: another project has other agents.
    /// </summary>
    [ObservableProperty]
    public partial AgentChoice? ChosenAgent { get; private set; }

    /// <summary>Why the chosen agent could not be loaded when the thread was to start, in <c>danger</c> under the chips (AC-7).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StatusLine), nameof(HasStatusLine), nameof(ShowsStatusLine), nameof(StatusIsDanger), nameof(StatusIsRefusal), nameof(Refusal), nameof(HasRefusal))]
    public partial string? AgentProblem { get; private set; }

    /// <summary>Opens or closes the agent chip's list, read afresh from the files each time it opens.</summary>
    public IAsyncRelayCommand ToggleAgentMenuCommand { get; }

    /// <summary>The ghost Cancel at the line's end while a worktree is made (DQ-54).</summary>
    public bool ShowsCancel => IsMakingWorktree;

    public string CancelText { get; } = PlaceSentences.Cancel;

    /// <summary>
    /// Where the new thread runs, as chosen on the location chip. Only a kind the engine offers can be chosen: a
    /// folder that is not a repository offers My checkout only (AC-7).
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(LocationChipLabel), nameof(ShowsBase))]
    public partial WorkspaceKind Location { get; private set; } = WorkspaceKind.Scratchpad;

    /// <summary>The base a New worktree thread's branch is made from, as listed.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(BaseChipLabel))]
    public partial string? BaseBranch { get; private set; }

    /// <summary>True for a project: "in a" and the location chip are drawn. The Scratchpad hides both.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsBase), nameof(ShowsInA), nameof(ShowsLocationChip), nameof(ShowsStaticLocation))]
    public partial bool ShowsLocation { get; private set; }

    /// <summary>More than one place is offered: the location chip has a chevron and a list (DQ-53).</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ToggleLocationMenuCommand))]
    [NotifyPropertyChangedFor(nameof(LocationIsStatic), nameof(LocationChipLabel), nameof(ShowsInA), nameof(ShowsLocationChip), nameof(ShowsStaticLocation))]
    public partial bool LocationHasMenu { get; private set; }

    /// <summary>One place only: the location chip is static, reads "In this folder", and is not a button (DQ-53).</summary>
    public bool LocationIsStatic => !LocationHasMenu;

    /// <summary>"in a" is drawn before a location chip that offers a choice only.</summary>
    public bool ShowsInA => ShowsLocation && LocationHasMenu;

    /// <summary>The location chip as a button with a chevron (two places offered).</summary>
    public bool ShowsLocationChip => ShowsLocation && LocationHasMenu;

    /// <summary>The location chip as static text with the folder icon (one place offered).</summary>
    public bool ShowsStaticLocation => ShowsLocation && !LocationHasMenu;

    public string LocationChipLabel => LocationIsStatic ? PlaceSentences.InThisFolder : PlaceSentences.LocationLabel(Location);

    /// <summary>"from" and the base chip are drawn for New worktree only.</summary>
    public bool ShowsBase => ShowsLocation && Location == WorkspaceKind.Worktree;

    public string BaseChipLabel => BaseBranch ?? string.Empty;

    /// <summary>The sentence at the row's right: the runs line. What else the form says is <see cref="StatusLine"/>, under the chips.</summary>
    public string UnderRowText => RunsLine;

    /// <summary>True while the start is on its way. The chips cannot be changed then, nor once the thread exists.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanChangePlacement))]
    [NotifyCanExecuteChangedFor(nameof(ToggleProjectMenuCommand), nameof(ToggleLocationMenuCommand), nameof(ToggleBaseMenuCommand))]
    public partial bool IsStarting { get; private set; }

    public bool CanChangePlacement => !IsStarting && !_started;

    /// <summary>Which chip's list is open.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsMenuOpen))]
    public partial ChipMenu OpenMenu { get; private set; }

    public bool IsMenuOpen => OpenMenu != ChipMenu.None;

    /// <summary>The open chip's popover: its rows and filter (DQ-48).</summary>
    public PopoverList Menu { get; } = new();

    /// <summary>The header's Remove from list: offered for a project with no threads (O-8, DQ-52).</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RemoveProjectCommand))]
    public partial bool CanRemoveProject { get; private set; }

    public string RemoveFromListText { get; } = PlaceSentences.RemoveFromList;

    public IAsyncRelayCommand RemoveProjectCommand { get; }

    public string InAText { get; } = PlaceSentences.InA;

    public string FromText { get; } = PlaceSentences.From;

    /// <summary>The placement the chips show; null for the Scratchpad, which has its own folder.</summary>
    public Placement? ChosenPlacement => _options is null ? null : Location == WorkspaceKind.Worktree ? new Placement(Location, BaseBranch, _baseIsRemote) : new Placement(Location, null);

    private bool _baseIsRemote;

    public void Activate() =>
        _subscription ??= Subscription.Start(ObserveAfterSavesAsync, _services.Ui, Apply);

    public void Apply(NewThreadState state)
    {
        LocationLabel = state.Location.Label;
        Composer.ProjectPath = state.Location.DisplayPath ?? string.Empty;
        RunsLine = RunSentences.RunsLine(state.OtherWorkingThreads, state.WouldQueue);
        ApplyOptions(state.Workspace);
        _answersOffered = state.Composer.Checker;
        Composer.Apply(state.Composer with { Checker = AnswersWithChoice() });
        OnPropertyChanged(nameof(StatusLine));
        OnPropertyChanged(nameof(HasStatusLine));
        OnPropertyChanged(nameof(ShowsStatusLine));
        if (_startingUnsettled)
        {
            _arrivedWhileStarting = state.DraftText;
        }
        else if (!_draftSettled)
        {
            SettleDraft(state.DraftText);
        }
    }

    /// <summary>
    /// Puts the stored draft in the form, once. Typing can begin before it arrives, and neither text is lost: the stored one, an empty line,
    /// then what was typed, which is saved as it then is. After this the form is what the user is typing.
    /// </summary>
    private void SettleDraft(string stored)
    {
        _draftSettled = true;
        string typed = Composer.Text;
        string text = WithStored(stored == _sentUnsettled ? string.Empty : stored, typed);
        _applyingDraft = true;
        Composer.Text = text;
        _applyingDraft = false;
        if (typed.Length > 0 && text != stored)
        {
            SaveDraftSoon(text);
        }
    }

    private static string WithStored(string stored, string typed) =>
        stored.Length == 0 || stored == typed ? typed : typed.Length == 0 ? stored : $"{stored}\n\n{typed}";

    /// <summary>The form's states, once what an earlier form for this source was still saving has been saved, or has failed.</summary>
    private async IAsyncEnumerable<NewThreadState> ObserveAfterSavesAsync([EnumeratorCancellation] CancellationToken cancellationToken)
    {
        await _saves.Last(Source).WaitAsync(cancellationToken).ConfigureAwait(false);
        await foreach (NewThreadState state in _workspace.ObserveNewThreadAsync(Source, cancellationToken).ConfigureAwait(false))
        {
            yield return state;
        }
    }

    /// <summary>The stored draft as it is now, which the first state carries.</summary>
    private async Task<string> ReadStoredDraftAsync(CancellationToken cancellationToken)
    {
        await foreach (NewThreadState state in _workspace.ObserveNewThreadAsync(Source, cancellationToken).ConfigureAwait(false))
        {
            return state.DraftText;
        }

        return string.Empty;
    }

    /// <summary>The form is left before the stored draft was seen: it is read, and what was typed is kept after it. Run as a save, so after those before it.</summary>
    private async Task KeepWithStoredAsync(string typed)
    {
        string stored = await ReadStoredDraftAsync(CancellationToken.None).ConfigureAwait(false);
        string text = WithStored(stored, typed);
        if (text != stored)
        {
            await _workspace.SaveDraftAsync(Source, text, CancellationToken.None).ConfigureAwait(false);
        }
    }

    /// <summary>The projects the project chip's list offers after the Scratchpad, and whether this one can be removed.</summary>
    public void SetProjects(IReadOnlyList<ProjectRow> projects)
    {
        _projects = projects;
        CanRemoveProject = Source is ProjectSource source
            && projects.FirstOrDefault(project => project.Id == source.ProjectId) is { CanRemove: true };
        Composer.OffersRemoveProject = CanRemoveProject;
    }

    /// <summary>Only a kind the engine offers can be chosen, and only before the thread starts.</summary>
    public void ChooseLocation(WorkspaceKind kind)
    {
        Close(byKeyboard: false);
        if (CanChangePlacement && _options is { } options && options.Kinds.Contains(kind))
        {
            Location = kind;
            Failure = null;
        }
    }

    /// <summary>Only a listed base can be chosen, and only before the thread starts. A name listed twice means the local one.</summary>
    public void ChooseBase(string name) =>
        ChooseBase(_options?.Bases.FirstOrDefault(branch => branch.Name == name) ?? new BaseBranch(name, IsRemote: false));

    /// <summary>Review C: the base with whether it is the remote-tracking branch, so git is given its full ref.</summary>
    public void ChooseBase(BaseBranch chosen)
    {
        ArgumentNullException.ThrowIfNull(chosen);
        Close(byKeyboard: false);
        if (CanChangePlacement && _options is { } options && options.Bases.Contains(chosen))
        {
            BaseBranch = chosen.Name;
            _baseIsRemote = chosen.IsRemote;
            Failure = null;
        }
    }

    /// <summary>Closes the open list: a click outside it does this.</summary>
    [RelayCommand]
    public void CloseMenu() => Close(byKeyboard: false);

    public void Dispose()
    {
        _menuEscape?.Dispose();
        _slowTimer?.Dispose();
        CancelStarting();
        Composer.PropertyChanged -= OnComposerChanged;
        _subscription?.Dispose();
        _disposed = true;
        if (_draftSettled)
        {
            FlushDraft();
        }
        else if (!_startingUnsettled)
        {
            KeepTyped();
        }

        Composer.Detach();
    }

    [RelayCommand(CanExecute = nameof(CanChangePlacement))]
    private void ToggleProjectMenu() => Toggle(ChipMenu.Project);

    [RelayCommand(CanExecute = nameof(CanOpenLocationMenu))]
    private void ToggleLocationMenu() => Toggle(ChipMenu.Location);

    [RelayCommand(CanExecute = nameof(CanChangePlacement))]
    private void ToggleBaseMenu() => Toggle(ChipMenu.Base);

    private bool CanOpenLocationMenu() => CanChangePlacement && LocationHasMenu;

    // Feature 0046, AC-1: the switch as the engine offers it for a new thread, always off, and the user's yes, which is this form's until the thread starts with it.
    private CheckerSwitch? _answersOffered;
    private CheckerChoice? _answersChoice;

    private Task<CheckerSwitchResult> ChooseAnswersAsync(CheckerChoice? choice)
    {
        if (!CanChangePlacement || _answersOffered is null)
        {
            return Task.FromResult(CheckerSwitchResult.NotOffered);
        }

        _answersChoice = choice;
        Composer.ApplyAnswers(AnswersWithChoice());
        return Task.FromResult(choice is null || _answersChoice is not null ? CheckerSwitchResult.Done : CheckerSwitchResult.ModelChanged);
    }

    /// <summary>The switch with the user's yes. A yes to a model that isn't the one set now, or whose standing isn't what they were told, is let go: it is off again.</summary>
    private CheckerSwitch? AnswersWithChoice()
    {
        if (_answersChoice is not { } choice)
        {
            return _answersOffered;
        }

        if (_answersOffered?.Now is { } now && now.Name == choice.Model && now.Standing == (choice.Warned ? CheckerStanding.Untested : CheckerStanding.Passed))
        {
            return _answersOffered with { IsOn = true, IsUntested = choice.Warned };
        }

        _answersChoice = null;
        return _answersOffered;
    }

    private void Toggle(ChipMenu menu)
    {
        if (OpenMenu == menu)
        {
            Close(byKeyboard: false);
            return;
        }

        if (!CanChangePlacement)
        {
            return;
        }

        Menu.Show(TitleOf(menu), ItemsFor(menu), alwaysFilter: menu == ChipMenu.Base, width: menu == ChipMenu.Agent ? Metrics.Popover.AgentListWidth : null);
        OpenMenu = menu;
        _menuEscape ??= _services.Keyboard.Register(Escape, () =>
        {
            if (!IsMenuOpen)
            {
                return false;
            }

            Close(byKeyboard: true);
            return true;
        });
    }

    private void Close(bool byKeyboard)
    {
        ChipMenu closed = OpenMenu;
        _menuEscape?.Dispose();
        _menuEscape = null;
        if (closed == ChipMenu.None)
        {
            return;
        }

        OpenMenu = ChipMenu.None;
        Menu.Clear();
        MenuClosed?.Invoke(closed, byKeyboard);
    }

    private static string TitleOf(ChipMenu menu) => menu switch
    {
        ChipMenu.Agent => AgentSentences.List,
        ChipMenu.Project => PlaceSentences.ProjectsList,
        ChipMenu.Location => PlaceSentences.LocationList,
        _ => PlaceSentences.BaseList,
    };

    private IEnumerable<PopoverItem> ItemsFor(ChipMenu menu) => menu switch
    {
        ChipMenu.Project => ProjectItems(),
        ChipMenu.Location => LocationItems(),
        ChipMenu.Base => BaseItems(),
        ChipMenu.Agent => AgentItems(),
        _ => [],
    };

    /// <summary>Projects.dc.html, "The project list": the projects, the Scratchpad, then Open folder… (DQ-8).</summary>
    private IEnumerable<PopoverItem> ProjectItems()
    {
        yield return PopoverItem.Section(PlaceSentences.ProjectsList);
        foreach (ProjectRow project in _projects)
        {
            ProjectSource source = new(project.Id);
            yield return PopoverItem.Option(project.Name, new RelayCommand(() => ChooseSource(source)), isCurrent: Equals(Source, source), icon: IconPaths.Project);
        }

        yield return PopoverItem.Separator();
        yield return PopoverItem.Option(
            PlaceSentences.Scratchpad, new RelayCommand(() => ChooseSource(new ScratchpadSource())), isCurrent: Source is ScratchpadSource,
            detail: PlaceSentences.ScratchpadDetail, icon: IconPaths.ScratchpadThread);
        yield return PopoverItem.Separator();
        yield return PopoverItem.Option(
            PlaceSentences.OpenFolderChoice, new RelayCommand(OpenFolderFromList), icon: IconPaths.OpenFolder, keyCap: OpenFolderKeyCap, isPinned: true);
    }

    /// <summary>Projects.dc.html, "Where it runs": each place with its second line; My checkout's is a warning (DQ-57).</summary>
    private IEnumerable<PopoverItem> LocationItems() => (_options?.Kinds ?? []).Select(kind => PopoverItem.Option(
        PlaceSentences.LocationLabel(kind), new RelayCommand(() => ChooseLocation(kind)), isCurrent: kind == Location,
        detail: kind == WorkspaceKind.Checkout ? PlaceSentences.CheckoutWarning(_services.Providers.Words) : PlaceSentences.NewWorktreeDetail,
        detailIsWarning: kind == WorkspaceKind.Checkout));

    /// <summary>Projects.dc.html, "The base branch": local branches, then remote-tracking ones, each with its age.</summary>
    private IEnumerable<PopoverItem> BaseItems()
    {
        IReadOnlyList<BaseBranch> bases = _options?.Bases ?? [];
        DateTimeOffset now = _services.Time.GetUtcNow();
        foreach ((bool remote, string section) in new[] { (false, PlaceSentences.LocalSection), (true, PlaceSentences.RemoteSection) })
        {
            BaseBranch[] group = [.. bases.Where(branch => branch.IsRemote == remote)];
            if (group.Length == 0)
            {
                continue;
            }

            yield return PopoverItem.Section(section);
            foreach (BaseBranch branch in group)
            {
                yield return PopoverItem.Option(
                    branch.Name, new RelayCommand(() => ChooseBase(branch)), isCurrent: branch.Name == BaseBranch && branch.IsRemote == _baseIsRemote,
                    isLiteral: true, trailing: PlaceSentences.Age(branch.CommittedAt, now, _services.Time.LocalTimeZone));
            }
        }
    }

    private void OpenFolderFromList()
    {
        Close(byKeyboard: false);
        if (OpenFolder?.CanExecute(null) == true)
        {
            OpenFolder.Execute(null);
        }
    }

    /// <summary>Cancels a start that is making its worktree (DQ-54). The service makes nothing; the text and chips come back.</summary>
    [RelayCommand(CanExecute = nameof(IsMakingWorktree))]
    private void CancelStart() => CancelStarting();

    /// <summary>Cancels a start still making its worktree; one that has just ended (its source disposed) has nothing to cancel.</summary>
    private void CancelStarting()
    {
        try
        {
            Volatile.Read(ref _startCancel)?.Cancel();
        }
        catch (ObjectDisposedException)
        {
        }
    }

    /// <summary>Another project, or the Scratchpad: the engine selects its new-thread form, which replaces this one.</summary>
    /// <summary>
    /// The agent chip's list: the built-in first, then this project's, then every project's (feature 0007, section 5), then
    /// Saffron's own (feature 0016, section 9); then, under a divider, the workflows under their own heading, project before
    /// home, Saffron's last under its own (feature 0013, section 5; DQ-124, WorkflowRows; DQ-165, DQ-185).
    /// </summary>
    private IEnumerable<PopoverItem> AgentItems()
    {
        AgentOrigin? section = null;
        foreach (AgentChoice agent in _agents.Where(choice => choice.Kind == AgentChoiceKind.Agent))
        {
            if (agent.Origin != section && AgentSentences.SectionOf(agent.Origin) is string heading)
            {
                section = agent.Origin;
                yield return PopoverItem.Section(heading);
            }

            yield return AgentItem(agent);
        }

        AgentChoice[] workflows = [.. _agents.Where(choice => choice.Kind == AgentChoiceKind.Workflow)];
        if (workflows.Length > 0)
        {
            yield return PopoverItem.Separator();
            yield return PopoverItem.Section(WorkflowSentences.Workflows);
            bool shipped = false;
            foreach (AgentChoice workflow in workflows)
            {
                if (workflow.Origin == AgentOrigin.Saffron && !shipped)
                {
                    // Feature 0016, section 9: Saffron's own workflows, after the places', under their own heading (DQ-185).
                    shipped = true;
                    yield return PopoverItem.Section(AgentSentences.Saffron);
                }

                yield return WorkflowItem(workflow);
            }
        }

        if (ImportAgents is not null)
        {
            yield return PopoverItem.Separator();
            yield return PopoverItem.Option(ImportSentences.Choice, new RelayCommand(ImportFromList), icon: IconPaths.OpenFolder, isPinned: true);
        }
    }

    /// <summary>One row: its title, and its description or, when it cannot be chosen, the one line saying why.</summary>
    private PopoverItem AgentItem(AgentChoice agent)
    {
        bool current = ChosenAgent is { } chosen ? chosen == agent : agent.Origin == AgentOrigin.BuiltIn;
        return PopoverItem.Option(
            agent.Title, new RelayCommand(() => ChooseAgent(agent)), isCurrent: current,
            detail: agent.Unavailable ?? agent.Description ?? string.Empty, detailIsWarning: !agent.CanChoose, isEnabled: agent.CanChoose);
    }

    /// <summary>A workflow's row (DQ-124): its steps' agents and "N steps", or, when it can't run, why.</summary>
    private PopoverItem WorkflowItem(AgentChoice workflow)
    {
        IReadOnlyList<string> agents = workflow.StepAgents ?? [];
        return PopoverItem.Workflow(
            workflow.Title, new RelayCommand(() => ChooseAgent(workflow)), isCurrent: ChosenAgent == workflow,
            detail: workflow.Note ?? WorkflowSentences.StepAgents(agents), steps: workflow.CanChoose ? WorkflowSentences.Steps(agents.Count) : workflow.StepCount is int steps ? WorkflowSentences.Steps(steps) : string.Empty, unavailable: workflow.Unavailable);
    }

    private void ImportFromList()
    {
        Close(byKeyboard: false);
        if (ImportAgents is { } import)
        {
            _ = import(Source);
        }
    }

    /// <summary>After an import: the agent list again, read afresh, so the new agents show (feature 0009, section 7).</summary>
    public void ShowAgentsAgain()
    {
        if (OpenMenu != ChipMenu.Agent && ToggleAgentMenuCommand.CanExecute(null))
        {
            ToggleAgentMenuCommand.Execute(null);
        }
    }

    private async Task ToggleAgentMenuAsync()
    {
        if (OpenMenu == ChipMenu.Agent)
        {
            Close(byKeyboard: false);
            return;
        }

        ThreadSource source = Source;
        IReadOnlyList<AgentChoice> agents = await Task.Run(() => _services.Threads.ListAgentsAsync(source, CancellationToken.None)).ConfigureAwait(false);
        _services.Ui.Post(() =>
        {
            if (Equals(source, Source) && OpenMenu != ChipMenu.Agent)
            {
                TakeList(agents);
                Toggle(ChipMenu.Agent);
            }
        });
    }

    /// <summary>
    /// Chooses the agent of that name and root from the place's list, as choosing it there would (feature 0010, AC-6): an
    /// agent of the same name from the other root is not taken (review of the 0001 fixes, item 9; as 3a m-2).
    /// </summary>
    public async Task ChooseAgentNamedAsync(string name, AgentOrigin origin)
    {
        ThreadSource source = Source;
        IReadOnlyList<AgentChoice> agents = await Task.Run(() => _services.Threads.ListAgentsAsync(source, CancellationToken.None)).ConfigureAwait(false);
        _services.Ui.Post(() =>
        {
            if (!Equals(source, Source))
            {
                return;
            }

            TakeList(agents);
            if (agents.FirstOrDefault(agent => agent.Kind == AgentChoiceKind.Agent && agent.Name == name && agent.Origin == origin && origin != AgentOrigin.BuiltIn) is { } chosen)
            {
                ChooseAgent(chosen);
            }
        });
    }

    /// <summary>
    /// Takes a list just read, and matches the chosen agent or workflow in it again by kind, key and folder (review of 1e03c80,
    /// item 2): the fresh row is kept; one that is gone or can no longer be chosen is let go, and the line under the chips says why.
    /// </summary>
    private void TakeList(IReadOnlyList<AgentChoice> agents)
    {
        _agents = agents;
        if (ChosenAgent is not { } chosen)
        {
            return;
        }

        AgentChoice? fresh = agents.FirstOrDefault(agent => agent.Kind == chosen.Kind && agent.Key == chosen.Key && agent.Origin == chosen.Origin);
        ChosenAgent = fresh is { CanChoose: true } ? fresh : null;
        AgentProblem = fresh switch
        {
            null => WorkflowSentences.Gone(chosen.Title),
            { Unavailable: { } reason } => RefusedSentence(chosen.Kind, reason),
            _ => AgentProblem,
        };
        Composer.RefreshChips();
    }

    /// <summary>The line under the chips for a start that was refused, or a choice that can no longer run: it names a workflow as one.</summary>
    private static string RefusedSentence(AgentChoiceKind kind, string reason) =>
        kind == AgentChoiceKind.Workflow ? WorkflowSentences.Refused(reason) : AgentSentences.Refused(reason);

    /// <summary>Only an agent the list offers and can run is chosen, and only before the thread starts. The built-in is no choice.</summary>
    public void ChooseAgent(AgentChoice agent)
    {
        ArgumentNullException.ThrowIfNull(agent);
        Close(byKeyboard: false);
        if (CanChangePlacement && agent.CanChoose)
        {
            ChosenAgent = agent.Origin == AgentOrigin.BuiltIn ? null : agent;
            AgentProblem = null;
            Composer.RefreshChips();
        }
    }

    /// <summary>
    /// The agent chip names the chosen agent or workflow and opens its list, a workflow with its icon; the model chip shows
    /// the agent's model when it has one, and for a workflow, whose steps each run their own agent's model, "per step": in
    /// Geist Mono and text-secondary with its border, not a button, and its tooltip (feature 0013, section 5; DQ-124, WorkflowRows).
    /// </summary>
    private ComposerChipView ShapeChip(ComposerChipView chip) => chip.Id switch
    {
        ComposerChipIds.Agent when chip.HasMenu => chip with
        {
            Label = ChosenAgent?.Title ?? chip.Label,
            Command = ToggleAgentMenuCommand,
            Icon = ChosenAgent?.Kind == AgentChoiceKind.Workflow ? IconPaths.Workflow : null,
        },
        ComposerChipIds.Model when ChosenAgent?.Kind == AgentChoiceKind.Workflow =>
            chip with { Label = WorkflowSentences.PerStep, IsLiteral = true, HasMenu = false, Command = null, IsFramed = true, Tooltip = WorkflowSentences.PerStepTooltip, AccessibleHint = WorkflowSentences.PerStepTooltip },
        ComposerChipIds.Model when ChosenAgent?.Model is string model => chip with { Label = model },
        _ => chip,
    };

    private void ChooseSource(ThreadSource source)
    {
        Close(byKeyboard: false);
        if (CanChangePlacement && !Equals(source, Source))
        {
            _ = Task.Run(() => _workspace.SelectAsync(new NewThreadSelected(source), CancellationToken.None));
        }
    }

    private async Task RemoveProjectAsync()
    {
        if (Source is not ProjectSource source)
        {
            return;
        }

        if (!await RemovingProjects.AskAsync(_workspace, _services.Dialogs, _services.Ui, _projects.FirstOrDefault(project => project.Id == source.ProjectId), Composer.Text.Length > 0).ConfigureAwait(false))
        {
            return;
        }

        RemoveProjectResult? result = null;
        lock (_draftGate)
        {
            // Inside the gate: a save is either one that is waited for below, or is not made.
            _isRemoving = true;
        }

        try
        {
            result = await Task.Run(async () =>
            {
                await _saves.Last(source).ConfigureAwait(false);
                return await _workspace.RemoveProjectAsync(source.ProjectId, CancellationToken.None).ConfigureAwait(false);
            }).ConfigureAwait(false);
        }
        finally
        {
            if (result is null or RemoveProjectResult.HasThreads)
            {
                _services.Ui.Post(SaveWhatIsTyped);
            }
        }

        if (result is RemoveProjectResult.Removed or RemoveProjectResult.RemovedValuesLeft)
        {
            await Task.Run(() => _workspace.SelectAsync(new NewThreadSelected(new ScratchpadSource()), CancellationToken.None)).ConfigureAwait(false);
        }

        if (result == RemoveProjectResult.RemovedValuesLeft)
        {
            // In the window, as this form goes with the project (feature 0040, AC-23).
            _services.Ui.Post(() => _ = _services.Dialogs.ShowAsync(ConnectionSentences.ValuesLeftDialog()));
        }
    }

    /// <summary>The project is still there: what was typed is saved as it would have been.</summary>
    private void SaveWhatIsTyped()
    {
        // Here and not before: a form let go meanwhile saves once, below or as it goes.
        _isRemoving = false;
        if (_disposed)
        {
            if (_draftSettled)
            {
                FlushDraft();
            }
            else
            {
                KeepTyped();
            }
        }
        else if (_draftSettled)
        {
            SaveDraftSoon(Composer.Text);
        }
    }

    /// <summary>The choices the engine offers now. The user's own are kept while they are still offered.</summary>
    private void ApplyOptions(WorkspaceOptions? options)
    {
        _options = options;
        ShowsLocation = options is not null;
        LocationHasMenu = options is { Kinds.Count: > 1 };
        if (options is null)
        {
            Location = WorkspaceKind.Scratchpad;
            BaseBranch = null;
        }
        else
        {
            if (!options.Kinds.Contains(Location))
            {
                Location = options.Default;
            }

            if (BaseBranch is null || !options.Bases.Any(branch => branch.Name == BaseBranch && branch.IsRemote == _baseIsRemote))
            {
                BaseBranch = options.DefaultBase;
                _baseIsRemote = options.Bases.FirstOrDefault(branch => branch.Name == options.DefaultBase)?.IsRemote ?? false;
            }
        }

        OnPropertyChanged(nameof(StatusLine));
        OnPropertyChanged(nameof(HasStatusLine));
        OnPropertyChanged(nameof(ShowsStatusLine));
    }

    private void OnComposerChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(ComposerViewModel.IsSubmitting))
        {
            IsStarting = Composer.IsSubmitting;
            if (IsStarting)
            {
                Close(byKeyboard: false);
            }

            return;
        }

        if (args.PropertyName != nameof(ComposerViewModel.Text) || _applyingDraft)
        {
            return;
        }

        if (_draftSettled)
        {
            SaveDraftSoon(Composer.Text);
        }
    }

    /// <summary>What was typed in a form that is let go before the stored draft was seen.</summary>
    private void KeepTyped()
    {
        if (!_isRemoving && Composer.Text is { Length: > 0 } typed)
        {
            Save(() => KeepWithStoredAsync(typed));
        }
    }

    private void Save(Func<Task> save) => DraftSave = _saves.Run(Source, save);

    private void SaveDraftSoon(string text)
    {
        lock (_draftGate)
        {
            _pendingDraft = text;
            _draftTimer?.Dispose();
            _draftTimer = _services.Time.CreateTimer(_ => FlushDraft(), null, DraftDebounce, Timeout.InfiniteTimeSpan);
        }
    }

    /// <summary>
    /// Saves the pending draft now, if there is one. Runs on a timer thread, as the form is left or as a message is sent. Inside the gate: a draft that is
    /// no longer pending is always one <see cref="_saves"/> knows of, for whoever waits for it.
    /// </summary>
    private void FlushDraft()
    {
        lock (_draftGate)
        {
            if (_isRemoving)
            {
                return;
            }

            string? draft = _pendingDraft;
            _pendingDraft = null;
            _draftTimer?.Dispose();
            _draftTimer = null;
            if (draft is not null)
            {
                Save(() => _workspace.SaveDraftAsync(Source, draft, CancellationToken.None));
            }
        }
    }

    private void DropPendingDraft()
    {
        lock (_draftGate)
        {
            _pendingDraft = null;
            _draftTimer?.Dispose();
            _draftTimer = null;
        }
    }

    private void MarkStarted()
    {
        _started = true;
        OnPropertyChanged(nameof(CanChangePlacement));
        ToggleProjectMenuCommand.NotifyCanExecuteChanged();
        ToggleLocationMenuCommand.NotifyCanExecuteChanged();
        ToggleBaseMenuCommand.NotifyCanExecuteChanged();
    }

    private async Task StartAsync(string text)
    {
        Placement? placement = ChosenPlacement;
        Failure = null;
        using CancellationTokenSource cancel = new();
        if (placement?.Kind == WorkspaceKind.Worktree)
        {
            BeginMakingWorktree(cancel);
        }

        // Review 0001, 3a m-2: the agent is started from the folder it was chosen in, not whichever has the name first.
        AgentChoice? agent = ChosenAgent;
        CheckerChoice? answers = _answersChoice;
        AgentProblem = null;

        // The engine clears the stored draft as it starts the thread, shows the thread, which lets this form go, and only then answers. So what is still to be
        // saved goes to the store before the start: left pending, it would be saved after that, and the message would be a draft again (feature 0044's check).
        FlushDraft();

        // A stored draft the user has not seen yet is read first, and kept.
        bool unsettled = _startingUnsettled = !_draftSettled;
        string unseen = string.Empty;
        Task<StartThreadResult> call = Task.Run(async () =>
        {
            await _saves.Last(Source).WaitAsync(cancel.Token).ConfigureAwait(false);
            if (unsettled)
            {
                unseen = await ReadStoredDraftAsync(cancel.Token).ConfigureAwait(false);
            }

            return await StartThreadAsync().ConfigureAwait(false);
        });
        Task<StartThreadResult> StartThreadAsync() => answers is not null
            ? _services.Threads.StartAsync(Source, text, placement, agent?.Key, agent?.Origin, answers, placement is null ? CancellationToken.None : cancel.Token)
            : agent is not null
            ? _services.Threads.StartAsync(Source, text, placement, agent.Key, agent.Origin, placement is null ? CancellationToken.None : cancel.Token)
            : placement is null
            ? _services.Threads.StartAsync(Source, text, CancellationToken.None)
            : _services.Threads.StartAsync(Source, text, placement, cancel.Token);
        StartThreadResult? result = null;
        try
        {
            // Cancel gives the form back at once; the service finishes on its own and makes nothing (DQ-54).
            result = await call.WaitAsync(cancel.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested)
        {
            result = new ThreadStartCancelled();
        }
        finally
        {
            // The source is disposed when this method returns, and the engine may select the new thread (disposing
            // this form) before the posted end runs: the field lets go of it first (found by the slice 3 live check).
            Interlocked.CompareExchange(ref _startCancel, null, cancel);
            _services.Ui.Post(() => EndMakingWorktree(cancel));
            if (unsettled)
            {
                // Also when the start threw: the form would otherwise wait for its end for good, and save nothing any more.
                EndUnsettledStart(text, unseen, result is ThreadStarted);
            }
        }

        if (result is ThreadStarted)
        {
            // The thread now holds the text. The engine has cleared the stored draft and selected the thread
            // itself; a second request from here could arrive late and undo what the user did meanwhile.
            DropPendingDraft();
            _services.Ui.Post(() =>
            {
                MarkStarted();
                if (!unsettled)
                {
                    EmptyForm();
                }
            });
        }
        else if (result is ThreadRefused { Reason: SendBlock.WorktreeFailed or SendBlock.WorktreeHooks or SendBlock.WorktreeFilters or SendBlock.WorktreeSettings or SendBlock.WorktreeProgramLeftOut or SendBlock.BaseBranchGone } placeRefused && placement?.Kind == WorkspaceKind.Worktree)
        {
            // DQ-54: the text comes back editable, with the reason in danger under the chips; it can be sent again.
            _services.Ui.Post(() => Failure = placeRefused);
        }
        else if (result is AgentRefused agentRefused)
        {
            // AC-7: nothing was created; the draft is kept and the line under the chips says what is wrong with the file.
            _services.Ui.Post(() => AgentProblem = RefusedSentence(agent?.Kind ?? AgentChoiceKind.Agent, agentRefused.Reason));
        }
        else if (result is ThreadRefused refused)
        {
            // Nothing was created; the draft is kept and the composer says why.
            _services.Ui.Post(() => Composer.Block = refused.Reason);
        }
    }

    /// <summary>
    /// A message sent before the stored draft was seen has ended. Started: the form is emptied first, so that nothing that follows can leave
    /// the message there to be sent twice; then that draft, <paramref name="unseen"/>, is saved again, unless it is what was sent, and shown.
    /// Refused, cancelled or failed: the form settles with it as it does when it arrives. The save does not wait for the UI thread: the window
    /// may be closing.
    /// </summary>
    private void EndUnsettledStart(string sent, string unseen, bool started)
    {
        if (started)
        {
            _services.Ui.Post(() =>
            {
                _sentUnsettled = sent;
                EmptyForm();
            });
            if (unseen.Length > 0 && unseen != sent)
            {
                Save(() => _workspace.SaveDraftAsync(Source, unseen, CancellationToken.None));
            }
        }

        _services.Ui.Post(() =>
        {
            _startingUnsettled = false;
            if (_disposed)
            {
                KeepTyped();
            }
            else if ((unseen.Length > 0 ? unseen : _arrivedWhileStarting) is { } stored)
            {
                SettleDraft(stored);
            }
        });
    }

    private void EmptyForm()
    {
        _applyingDraft = true;
        Composer.Text = string.Empty;
        _applyingDraft = false;
    }

    private void BeginMakingWorktree(CancellationTokenSource cancel)
    {
        _startCancel = cancel;
        IsSlow = false;
        IsMakingWorktree = true;
        Composer.ShowProgress(PlaceSentences.MakingWorktreeName);
        _slowTimer?.Dispose();
        _slowTimer = _services.Time.CreateTimer(
            _ => _services.Ui.Post(() => IsSlow = IsMakingWorktree), null, Metrics.NewThreadStates.SlowWorktreeAfter, Timeout.InfiniteTimeSpan);
    }

    private void EndMakingWorktree(CancellationTokenSource ended)
    {
        if (_startCancel is { } current && !ReferenceEquals(current, ended))
        {
            // A later start owns the progress and its Cancel now: this end is not its.
            return;
        }

        _slowTimer?.Dispose();
        _slowTimer = null;
        _startCancel = null;
        IsMakingWorktree = false;
        IsSlow = false;
        Composer.ShowProgress(null);
    }
}
