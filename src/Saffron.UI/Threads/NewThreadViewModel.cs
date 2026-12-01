using System.Collections.ObjectModel;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Saffron.Contracts.Input;
using Saffron.Contracts.Threads;
using Saffron.Contracts.Workspace;
using Saffron.UI.Infrastructure;

namespace Saffron.UI.Threads;

/// <summary>Which of the row's chips has its list open (feature 0004, section 9.2).</summary>
public enum ChipMenu { None, Project, Location, Base }

/// <summary>One choice in a chip's list (PLACEHOLDER, DQ-48): its words, whether it is the current one, and what choosing does.</summary>
public sealed class ChipMenuItem(string label, bool isLiteral, bool isCurrent, string detail, IRelayCommand choose)
{
    public string Label { get; } = label;

    /// <summary>A branch name: drawn in Geist Mono.</summary>
    public bool IsLiteral { get; } = isLiteral;

    /// <summary>The choice the chip shows now: drawn with a check.</summary>
    public bool IsCurrent { get; } = isCurrent;

    /// <summary>A sentence under the choice: My checkout's warning (DQ-57). Empty for the others.</summary>
    public string Detail { get; } = detail;

    public bool HasDetail => Detail.Length > 0;

    public IRelayCommand ChooseCommand { get; } = choose;

    /// <summary>The choice's accessible name: its words, the current one marked, and the warning when it has one.</summary>
    public string AccessibleName => (IsCurrent ? $"{Label}, current" : Label) + (HasDetail ? $". {Detail}" : string.Empty);
}

/// <summary>
/// The New thread screen (docs/design/WsNew.dc.html). No thread exists while it is open: the record is
/// created by the first send. The half-written task is saved as a draft, debounced, and flushed when the
/// form is left. For a project, the row under the composer chooses where the thread runs (feature 0004,
/// section 9.2): the project, New worktree or My checkout, and the base.
/// </summary>
public sealed partial class NewThreadViewModel : ObservableObject, IDisposable
{
    /// <summary>How long typing must pause before the draft is saved.</summary>
    public static readonly TimeSpan DraftDebounce = TimeSpan.FromMilliseconds(400);

    private static readonly KeyChord Escape = new(KeyModifiers.None, KeyNames.Escape);

    private readonly ThreadServices _services;
    private readonly IWorkspaceService _workspace;
    private readonly Lock _draftGate = new();
    private IReadOnlyList<ProjectRow> _projects = [];
    private WorkspaceOptions? _options;
    private IDisposable? _menuEscape;
    private bool _started;
    private Subscription? _subscription;
    private ITimer? _draftTimer;
    private string? _pendingDraft;
    private bool _draftLoaded;
    private bool _applyingDraft;

    public NewThreadViewModel(ThreadServices services, IWorkspaceService workspace, ThreadSource source)
    {
        _services = services;
        _workspace = workspace;
        Source = source;
        Composer = new ComposerViewModel(ComposerForm.NewThread, services.Providers, StartAsync, services.OpenProviders);
        Composer.PropertyChanged += OnComposerChanged;
        RemoveProjectCommand = new AsyncRelayCommand(RemoveProjectAsync, () => CanRemoveProject);
        Composer.RemoveProjectCommand = RemoveProjectCommand;
    }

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

    /// <summary>
    /// Where the new thread runs, as chosen on the location chip. Only a kind the engine offers can be chosen: a
    /// folder that is not a repository offers My checkout only (AC-7).
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(LocationChipLabel), nameof(ShowsBase), nameof(UnderRowText))]
    public partial WorkspaceKind Location { get; private set; } = WorkspaceKind.Scratchpad;

    /// <summary>The base a New worktree thread's branch is made from, as listed.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(BaseChipLabel))]
    public partial string? BaseBranch { get; private set; }

    /// <summary>True for a project: "in a" and the location chip are drawn. The Scratchpad hides both.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsBase), nameof(UnderRowText))]
    public partial bool ShowsLocation { get; private set; }

    /// <summary>More than one place is offered: the location chip has a chevron and a list (DQ-53).</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ToggleLocationMenuCommand))]
    public partial bool LocationHasMenu { get; private set; }

    public string LocationChipLabel => PlaceSentences.LocationLabel(Location);

    /// <summary>"from" and the base chip are drawn for New worktree only.</summary>
    public bool ShowsBase => ShowsLocation && Location == WorkspaceKind.Worktree;

    public string BaseChipLabel => BaseBranch ?? string.Empty;

    /// <summary>The sentence at the row's right: "Making a worktree…" while one is made (DQ-54), why New worktree is missing (DQ-53), or the runs line.</summary>
    public string UnderRowText => IsStarting && ShowsBase ? PlaceSentences.MakingWorktree
        : _options?.Unavailable is { } reason ? PlaceSentences.ForUnavailable(reason)
        : RunsLine;

    /// <summary>True while the start is on its way. The chips cannot be changed then, nor once the thread exists.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(UnderRowText), nameof(CanChangePlacement))]
    [NotifyCanExecuteChangedFor(nameof(ToggleProjectMenuCommand), nameof(ToggleLocationMenuCommand), nameof(ToggleBaseMenuCommand))]
    public partial bool IsStarting { get; private set; }

    public bool CanChangePlacement => !IsStarting && !_started;

    /// <summary>Which chip's list is open.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsMenuOpen), nameof(IsBaseMenu))]
    public partial ChipMenu OpenMenu { get; private set; }

    public bool IsMenuOpen => OpenMenu != ChipMenu.None;

    /// <summary>The base list scrolls at a fixed height; the others are as tall as their choices.</summary>
    public bool IsBaseMenu => OpenMenu == ChipMenu.Base;

    /// <summary>The open list's choices, top to bottom.</summary>
    public ObservableCollection<ChipMenuItem> MenuItems { get; } = [];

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
        _subscription ??= Subscription.Start(token => _workspace.ObserveNewThreadAsync(Source, token), _services.Ui, Apply);

    public void Apply(NewThreadState state)
    {
        LocationLabel = state.Location.Label;
        Composer.ProjectPath = state.Location.DisplayPath ?? string.Empty;
        RunsLine = RunSentences.RunsLine(state.OtherWorkingThreads);
        ApplyOptions(state.Workspace);
        Composer.Apply(state.Composer);
        if (!_draftLoaded)
        {
            // The stored draft fills the form once; after that the form is what the user is typing.
            _draftLoaded = true;
            _applyingDraft = true;
            Composer.Text = state.DraftText;
            _applyingDraft = false;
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
        }
    }

    /// <summary>Closes the open list: a click outside it does this.</summary>
    [RelayCommand]
    public void CloseMenu() => Close(byKeyboard: false);

    public void Dispose()
    {
        _menuEscape?.Dispose();
        Composer.PropertyChanged -= OnComposerChanged;
        _subscription?.Dispose();
        FlushDraft();
        Composer.Detach();
    }

    [RelayCommand(CanExecute = nameof(CanChangePlacement))]
    private void ToggleProjectMenu() => Toggle(ChipMenu.Project);

    [RelayCommand(CanExecute = nameof(CanOpenLocationMenu))]
    private void ToggleLocationMenu() => Toggle(ChipMenu.Location);

    [RelayCommand(CanExecute = nameof(CanChangePlacement))]
    private void ToggleBaseMenu() => Toggle(ChipMenu.Base);

    private bool CanOpenLocationMenu() => CanChangePlacement && LocationHasMenu;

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

        MenuItems.Clear();
        foreach (ChipMenuItem item in ItemsFor(menu))
        {
            MenuItems.Add(item);
        }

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
        MenuItems.Clear();
        MenuClosed?.Invoke(closed, byKeyboard);
    }

    private IEnumerable<ChipMenuItem> ItemsFor(ChipMenu menu) => menu switch
    {
        ChipMenu.Project => ProjectItems(),
        ChipMenu.Location => (_options?.Kinds ?? []).Select(kind => new ChipMenuItem(
            PlaceSentences.LocationLabel(kind), isLiteral: false, kind == Location,
            kind == WorkspaceKind.Checkout ? PlaceSentences.CheckoutWarning(_services.Providers.Words) : string.Empty,
            new RelayCommand(() => ChooseLocation(kind)))),
        ChipMenu.Base => (_options?.Bases ?? []).Select(branch => new ChipMenuItem(
            branch.Name, isLiteral: true, branch.Name == BaseBranch && branch.IsRemote == _baseIsRemote, string.Empty, new RelayCommand(() => ChooseBase(branch)))),
        _ => [],
    };

    private IEnumerable<ChipMenuItem> ProjectItems()
    {
        yield return new ChipMenuItem(PlaceSentences.Scratchpad, isLiteral: false, Source is ScratchpadSource, string.Empty, new RelayCommand(() => ChooseSource(new ScratchpadSource())));
        foreach (ProjectRow project in _projects)
        {
            ProjectSource source = new(project.Id);
            yield return new ChipMenuItem(project.Name, isLiteral: false, Equals(Source, source), string.Empty, new RelayCommand(() => ChooseSource(source)));
        }
    }

    /// <summary>Another project, or the Scratchpad: the engine selects its new-thread form, which replaces this one.</summary>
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

        RemoveProjectResult result = await Task.Run(() => _workspace.RemoveProjectAsync(source.ProjectId, CancellationToken.None)).ConfigureAwait(false);
        if (result == RemoveProjectResult.Removed)
        {
            await Task.Run(() => _workspace.SelectAsync(new NewThreadSelected(new ScratchpadSource()), CancellationToken.None)).ConfigureAwait(false);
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

        OnPropertyChanged(nameof(UnderRowText));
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

        lock (_draftGate)
        {
            _pendingDraft = Composer.Text;
            _draftTimer?.Dispose();
            _draftTimer = _services.Time.CreateTimer(_ => FlushDraft(), null, DraftDebounce, Timeout.InfiniteTimeSpan);
        }
    }

    /// <summary>Saves the pending draft now, if there is one. Runs on a timer thread or as the form is left.</summary>
    private void FlushDraft()
    {
        string? draft;
        lock (_draftGate)
        {
            draft = _pendingDraft;
            _pendingDraft = null;
            _draftTimer?.Dispose();
            _draftTimer = null;
        }

        if (draft is not null)
        {
            DraftSave = Task.Run(() => _workspace.SaveDraftAsync(Source, draft, CancellationToken.None));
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
        StartThreadResult result = await Task.Run(() => placement is null
            ? _services.Threads.StartAsync(Source, text, CancellationToken.None)
            : _services.Threads.StartAsync(Source, text, placement, CancellationToken.None)).ConfigureAwait(false);
        if (result is ThreadStarted)
        {
            // The thread now holds the text. The engine has cleared the stored draft and selected the thread
            // itself; a second request from here could arrive late and undo what the user did meanwhile.
            DropPendingDraft();
            _services.Ui.Post(() =>
            {
                MarkStarted();
                _applyingDraft = true;
                Composer.Text = string.Empty;
                _applyingDraft = false;
            });
        }
        else if (result is ThreadRefused refused)
        {
            // Nothing was created; the draft is kept and the composer says why.
            _services.Ui.Post(() => Composer.Block = refused.Reason);
        }
    }
}
