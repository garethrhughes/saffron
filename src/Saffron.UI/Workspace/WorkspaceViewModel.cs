using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Saffron.Contracts.Input;
using Saffron.Contracts.Providers;
using Saffron.Contracts.Threads;
using Saffron.Contracts.Workspace;
using Saffron.UI.Changes;
using Saffron.UI.Controls;
using Saffron.UI.Infrastructure;
using Saffron.UI.Threads;

namespace Saffron.UI.Workspace;

/// <summary>What one line of the side panel is.</summary>
public enum SidePanelEntryKind
{
    /// <summary>"SCRATCHPAD", "PROJECTS".</summary>
    SectionLabel,

    /// <summary>A Scratchpad thread: the page icon and the title.</summary>
    ScratchpadThread,

    /// <summary>A project: the folder icon and the name.</summary>
    Project,

    /// <summary>A thread under a project, indented.</summary>
    ProjectThread,
}

/// <summary>One line of the side panel (docs/design/WsNew.dc.html, aside "Projects and threads").</summary>
public sealed class SidePanelEntry(SidePanelEntryKind kind, string text, IRelayCommand<SidePanelEntry>? select = null)
{
    public SidePanelEntryKind Kind { get; } = kind;

    public string Text { get; } = text;

    /// <summary>The thread the row opens; null for a label, a project, or the row of a thread not started yet.</summary>
    public ThreadId? Thread { get; init; }

    /// <summary>The project a project row opens a new thread in (feature 0004, section 9.1); null for every other row.</summary>
    public string? ProjectId { get; init; }

    /// <summary>A project whose folder was moved or deleted: drawn in the secondary ink, followed by "missing" (DQ-51).</summary>
    public bool IsMissing { get; init; }

    /// <summary>The row's accessible name: a missing project's says so (section 9.5).</summary>
    public string AccessibleName => IsProject ? PlaceSentences.ProjectRowName(Text, IsMissing) : Text;

    public string MissingText { get; } = PlaceSentences.Missing;

    public bool IsSelected { get; init; }

    /// <summary>The first label has a smaller top margin than the ones after it.</summary>
    public bool IsFirst { get; init; }

    /// <summary>A project with the selection under it is drawn in the title ink, semibold, as the frames draw it.</summary>
    public bool IsEmphasised { get; init; }

    /// <summary>
    /// The mark at the row's right. The frames draw Working and Needs you on project threads; a Scratchpad
    /// row gets the same two and no other (PLACEHOLDER, design question DQ-19).
    /// </summary>
    public StatusMarkKind Mark { get; init; }

    public bool HasMark => Mark != StatusMarkKind.None;

    /// <summary>The mark's accessible name, as the frames label it.</summary>
    public string MarkLabel => Mark == StatusMarkKind.NeedsYou ? "Needs you" : "Working";

    public IRelayCommand<SidePanelEntry>? SelectCommand { get; } = select;

    /// <summary>
    /// Deletes the row's thread after asking (DQ-23): the row's context menu and the Delete key while the row has
    /// keyboard focus. Null for a row that is not a started thread.
    /// </summary>
    public IRelayCommand? DeleteCommand { get; init; }

    public bool CanDelete => DeleteCommand is not null;

    /// <summary>The context menu's one item.</summary>
    public string DeleteItemText { get; } = PlaceSentences.DeleteThreadItem;

    public bool IsSectionLabel => Kind == SidePanelEntryKind.SectionLabel;

    public bool IsScratchpadThread => Kind == SidePanelEntryKind.ScratchpadThread;

    public bool IsProject => Kind == SidePanelEntryKind.Project;

    public bool IsProjectThread => Kind == SidePanelEntryKind.ProjectThread;
}

/// <summary>
/// The Workspace destination: the side panel's lists and footer, and the one thing the main region shows
/// (a new thread, or an open one). Everything comes from <see cref="IWorkspaceService"/> as batches.
/// </summary>
public sealed partial class WorkspaceViewModel : ObservableObject, IDisposable
{
    public const string NewThreadRowText = "New thread";
    private const string NotConnectedText = "Not connected";

    /// <summary>Opens the folder chooser from anywhere in the window (feature 0004, section 9.5; DQ-6).</summary>
    public static readonly KeyChord OpenFolderChord = new(KeyModifiers.Primary, "O");

    private readonly IWorkspaceService _workspace;
    private readonly ThreadServices _services;
    private readonly IFolderPicker _folders;
    private readonly RelayCommand<SidePanelEntry> _select;
    private Subscription? _subscription;
    private IDisposable? _openFolderKey;
    private int _picking;
    private WorkspaceSnapshot _snapshot = new([], [], new NewThreadSelected(new ScratchpadSource()), 0, null);
    private bool _hasSnapshot;

    public WorkspaceViewModel(IWorkspaceService workspace, ThreadServices services, IFolderPicker folders)
    {
        _workspace = workspace;
        _services = services;
        _folders = folders;
        _select = new RelayCommand<SidePanelEntry>(entry => _ = SelectAsync(entry!));
        OpenFolderKeyCap = services.Keyboard.Describe(OpenFolderChord);
    }

    /// <summary>Whether the Changes panel is open, for every thread this window shows (feature 0005, O-12): in memory, closed at start.</summary>
    public ChangesPanelState ChangesPanel { get; } = new();

    /// <summary>The window's one modal dialog, which the window draws over everything (frame Dialogs).</summary>
    public DialogPresenter Dialogs => _services.Dialogs;

    /// <summary>The Open folder row's words (Main.dc.html lines 74 to 77).</summary>
    public string OpenFolderText { get; } = PlaceSentences.OpenFolder;

    /// <summary>The Open folder row's key cap as this platform writes it: "Ctrl O", or "⌘O" on macOS.</summary>
    public string OpenFolderKeyCap { get; }

    /// <summary>Why the folder last picked was not opened as a project (DQ-55); empty when it was, or before any pick.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasRefusal))]
    public partial string RefusalText { get; private set; } = string.Empty;

    public bool HasRefusal => RefusalText.Length > 0;

    public string PanelTitle { get; } = "WORKSPACE";

    /// <summary>The side panel's lines, top to bottom.</summary>
    public ObservableCollection<SidePanelEntry> Entries { get; } = [];

    /// <summary>What the main region shows: a <see cref="NewThreadViewModel"/> or a <see cref="ThreadViewModel"/>.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NewThread))]
    [NotifyPropertyChangedFor(nameof(OpenThread))]
    [NotifyPropertyChangedFor(nameof(IsNewThread))]
    [NotifyPropertyChangedFor(nameof(IsThread))]
    public partial object? Current { get; private set; }

    public NewThreadViewModel? NewThread => Current as NewThreadViewModel;

    public ThreadViewModel? OpenThread => Current as ThreadViewModel;

    public bool IsNewThread => Current is NewThreadViewModel;

    public bool IsThread => Current is ThreadViewModel;

    /// <summary>How many threads wait on the user: the top bar's pill. Always zero from the engine in slice 1.</summary>
    [ObservableProperty]
    public partial int NeedsYouCount { get; private set; }

    [ObservableProperty]
    public partial bool HasFooter { get; private set; }

    [ObservableProperty]
    public partial string FooterName { get; private set; } = string.Empty;

    /// <summary>The credential's label when connected; otherwise "Not connected" (feature brief 0001, section 5.3).</summary>
    [ObservableProperty]
    public partial string FooterDetail { get; private set; } = string.Empty;

    /// <summary>The ok dot when connected; otherwise the waiting ring.</summary>
    [ObservableProperty]
    public partial StatusMarkKind FooterMark { get; private set; }

    /// <summary>The footer mark's accessible name.</summary>
    public string FooterMarkLabel => FooterMark == StatusMarkKind.Connected ? "Connected" : NotConnectedText;

    partial void OnFooterMarkChanged(StatusMarkKind value) => OnPropertyChanged(nameof(FooterMarkLabel));

    public void Activate()
    {
        _subscription ??= Subscription.Start(_workspace.ObserveAsync, _services.Ui, Apply);
        _openFolderKey ??= _services.Keyboard.Register(OpenFolderChord, () =>
        {
            _ = OpenFolderAsync();
            return true;
        });
    }

    /// <summary>
    /// Open folder: the OS chooser, then the chosen path handed to the engine as it is (feature 0004, section 2.2). The UI
    /// never reads the folder. Cancel does nothing; a refusal is said under the row; a folder already open selects its
    /// project. A second press while the chooser is open does nothing.
    /// </summary>
    [RelayCommand]
    public async Task OpenFolderAsync()
    {
        if (Interlocked.Exchange(ref _picking, 1) == 1)
        {
            return;
        }

        try
        {
            string? folder = await _folders.PickFolderAsync(CancellationToken.None).ConfigureAwait(false);
            if (folder is null)
            {
                return;
            }

            AddProjectResult result = await Task.Run(() => _workspace.AddProjectAsync(folder, CancellationToken.None)).ConfigureAwait(false);
            string refusal = result is ProjectNotAdded refused ? PlaceSentences.ForRefusal(refused.Reason) : string.Empty;
            _services.Ui.Post(() => RefusalText = refusal);
            if (result is ProjectNotAdded { Reason: ProjectRefusal.AlreadyOpen, ExistingProjectId: { } existing })
            {
                await SelectAsync(new NewThreadSelected(new ProjectSource(existing))).ConfigureAwait(false);
            }
        }
        finally
        {
            Volatile.Write(ref _picking, 0);
        }
    }

    public void Apply(WorkspaceDeltaBatch batch)
    {
        WorkspaceSelection before = _snapshot.Selection;
        foreach (WorkspaceDelta delta in batch.Deltas)
        {
            _snapshot = Reduce(_snapshot, delta);
        }

        bool first = !_hasSnapshot;
        _hasSnapshot = true;
        NeedsYouCount = _snapshot.NeedsYouCount;
        ApplyFooter(_snapshot.Footer);
        if (first || !Equals(before, _snapshot.Selection))
        {
            Show(_snapshot.Selection);
        }

        Rebuild();
    }

    /// <summary>The rail's "New thread": a new Scratchpad thread. A project is never offered in slice 1.</summary>
    [RelayCommand]
    public Task NewScratchpadThreadAsync() => SelectAsync(new NewThreadSelected(new ScratchpadSource()));

    public void Dispose()
    {
        _openFolderKey?.Dispose();
        _subscription?.Dispose();
        (Current as IDisposable)?.Dispose();
    }

    /// <summary>An upsert by id for a changed row; the index is where the row sits afterwards.</summary>
    public static WorkspaceSnapshot Reduce(WorkspaceSnapshot snapshot, WorkspaceDelta delta) => delta switch
    {
        WorkspaceReset reset => reset.Snapshot,
        ThreadRowChanged changed => Insert(Without(snapshot, changed.Row.Id), changed),
        ThreadRowRemoved removed => Without(snapshot, removed.Id),
        SelectionChanged changed => snapshot with { Selection = changed.Selection },
        NeedsYouCountChanged changed => snapshot with { NeedsYouCount = changed.Count },
        ProviderFooterChanged changed => snapshot with { Footer = changed.Footer },
        ProjectChanged changed => WithProject(snapshot, changed),
        ProjectRemoved removed => snapshot with { Projects = [.. snapshot.Projects.Where(project => project.Id != removed.ProjectId)] },
        _ => snapshot,
    };

    /// <summary>An upsert by id: the project, with its threads as sent, at the index given.</summary>
    private static WorkspaceSnapshot WithProject(WorkspaceSnapshot snapshot, ProjectChanged changed)
    {
        List<ProjectRow> projects = [.. snapshot.Projects.Where(project => project.Id != changed.Project.Id)];
        projects.Insert(Math.Clamp(changed.Index, 0, projects.Count), changed.Project);
        return snapshot with { Projects = projects };
    }

    private static WorkspaceSnapshot Without(WorkspaceSnapshot snapshot, ThreadId id) => snapshot with
    {
        Scratchpad = [.. snapshot.Scratchpad.Where(row => row.Id != id)],
        Projects = [.. snapshot.Projects.Select(project => project with { Threads = [.. project.Threads.Where(row => row.Id != id)] })],
    };

    private static WorkspaceSnapshot Insert(WorkspaceSnapshot snapshot, ThreadRowChanged changed) => changed.ProjectId is null
        ? snapshot with { Scratchpad = InsertAt(snapshot.Scratchpad, changed) }
        : snapshot with { Projects = [.. snapshot.Projects.Select(project => project.Id == changed.ProjectId ? project with { Threads = InsertAt(project.Threads, changed) } : project)] };

    private static List<ThreadRow> InsertAt(IReadOnlyList<ThreadRow> rows, ThreadRowChanged changed)
    {
        List<ThreadRow> list = [.. rows];
        list.Insert(Math.Clamp(changed.Index, 0, list.Count), changed.Row);
        return list;
    }

    private Task SelectAsync(SidePanelEntry entry) => entry switch
    {
        { Thread: { } thread } => SelectAsync(new ThreadSelected(thread)),
        { ProjectId: { } project } => SelectAsync(new NewThreadSelected(new ProjectSource(project))),
        _ => Task.CompletedTask,
    };

    private Task SelectAsync(WorkspaceSelection selection) =>
        Task.Run(() => _workspace.SelectAsync(selection, CancellationToken.None));

    private void Show(WorkspaceSelection selection)
    {
        (Current as IDisposable)?.Dispose();
        switch (selection)
        {
            case ThreadSelected selected:
                ThreadViewModel thread = new(_services, selected.Id, ChangesPanel);
                thread.Removed += () =>
                {
                    // The engine moves the selection when a thread goes; until that arrives, show nothing stale.
                    if (ReferenceEquals(Current, thread))
                    {
                        _ = NewScratchpadThreadAsync();
                    }
                };
                Current = thread;
                thread.Activate();
                break;
            case NewThreadSelected fresh:
                NewThreadViewModel form = new(_services, _workspace, fresh.Source);
                form.SetProjects(_snapshot.Projects);
                Current = form;
                form.Activate();
                break;
            default:
                Current = null;
                break;
        }
    }

    private void ApplyFooter(ProviderFooter? footer)
    {
        HasFooter = footer is not null;
        if (footer is null)
        {
            return;
        }

        bool connected = footer.Connection == ProviderConnection.Connected;
        FooterName = footer.ProviderName;
        FooterDetail = connected ? footer.CredentialLabel : NotConnectedText;
        FooterMark = connected ? StatusMarkKind.Connected : StatusMarkKind.Waiting;
    }

    private void Rebuild()
    {
        ThreadId? selected = (_snapshot.Selection as ThreadSelected)?.Id;
        ThreadSource? fresh = (_snapshot.Selection as NewThreadSelected)?.Source;
        List<SidePanelEntry> entries = [new SidePanelEntry(SidePanelEntryKind.SectionLabel, "SCRATCHPAD") { IsFirst = true }];
        if (fresh is ScratchpadSource)
        {
            // PLACEHOLDER (DQ-19): the frame draws the unsent thread's row under its project; a Scratchpad one goes first.
            entries.Add(new SidePanelEntry(SidePanelEntryKind.ScratchpadThread, NewThreadRowText) { IsSelected = true });
        }

        entries.AddRange(_snapshot.Scratchpad.Select(row => ThreadEntry(SidePanelEntryKind.ScratchpadThread, row, selected)));

        // An empty section is not drawn; Open folder, below the list, is always there.
        if (_snapshot.Projects.Count > 0)
        {
            entries.Add(new SidePanelEntry(SidePanelEntryKind.SectionLabel, "PROJECTS"));
        }

        foreach (ProjectRow project in _snapshot.Projects)
        {
            bool holdsNew = fresh is ProjectSource source && source.ProjectId == project.Id;
            bool holdsSelection = holdsNew || project.Threads.Any(row => row.Id == selected);
            entries.Add(new SidePanelEntry(SidePanelEntryKind.Project, project.Name, _select)
            {
                ProjectId = project.Id,
                IsEmphasised = holdsSelection,
                IsMissing = project.Availability == ProjectAvailability.Missing,
            });
            if (holdsNew)
            {
                entries.Add(new SidePanelEntry(SidePanelEntryKind.ProjectThread, NewThreadRowText) { IsSelected = true });
            }

            entries.AddRange(project.Threads.Select(row => ThreadEntry(SidePanelEntryKind.ProjectThread, row, selected)));
        }

        Entries.Clear();
        foreach (SidePanelEntry entry in entries)
        {
            Entries.Add(entry);
        }

        NewThread?.SetProjects(_snapshot.Projects);
    }

    private SidePanelEntry ThreadEntry(SidePanelEntryKind kind, ThreadRow row, ThreadId? selected) => new(kind, row.Title, _select)
    {
        Thread = row.Id,
        IsSelected = row.Id == selected,
        DeleteCommand = new AsyncRelayCommand(() => ThreadDeletion.AskAndDeleteAsync(_services, row.Id, row.Title)),
        Mark = row.State switch
        {
            ThreadState.Working => StatusMarkKind.Working,
            ThreadState.NeedsYou => StatusMarkKind.NeedsYou,
            _ => StatusMarkKind.None,
        },
    };
}
