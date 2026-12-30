using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Maui;
using Saffron.Contracts.Input;
using Saffron.Contracts.Providers;
using Saffron.Contracts.Threads;
using Saffron.Contracts.Windowing;
using Saffron.Contracts.Workspace;
using Saffron.UI.Changes;
using Saffron.UI.Controls;
using Saffron.UI.Design;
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

    /// <summary>"No threads yet" under an empty Scratchpad (DQ-19): 12px, the secondary ink.</summary>
    EmptyNote,
}

/// <summary>One line of the side panel (docs/design/WsNew.dc.html, aside "Projects and threads").</summary>
public sealed class SidePanelEntry(SidePanelEntryKind kind, string text, IRelayCommand<SidePanelEntry>? select = null) : IKeyboardRow
{
    public SidePanelEntryKind Kind { get; } = kind;

    public string Text { get; } = text;

    /// <summary>The thread the row opens; null for a label, a project, or the row of a thread not started yet.</summary>
    public ThreadId? Thread { get; init; }

    /// <summary>The project a project row opens a new thread in (feature 0004, section 9.1); null for every other row.</summary>
    public string? ProjectId { get; init; }

    /// <summary>The thread or the project: the panel makes all of its rows anew when one of them changes.</summary>
    object? IKeyboardRow.Place => Thread is not null || ProjectId is not null ? (Kind, Thread, ProjectId) : null;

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
    /// row gets the same two (PLACEHOLDER, design question DQ-19). Either has the square of a thread the user stopped (DQ-433).
    /// </summary>
    public StatusMarkKind Mark { get; init; }

    public bool HasMark => Mark != StatusMarkKind.None;

    /// <summary>Where the mark sits: the diamond overhangs its slot as the frames draw it; the others are flush.</summary>
    public Thickness MarkMargin => Mark == StatusMarkKind.NeedsYou ? Metrics.SidePanel.DiamondMargin : Metrics.SidePanel.MarkMargin;

    /// <summary>The mark's accessible name, as the frames label it.</summary>
    public string MarkLabel => Mark switch
    {
        StatusMarkKind.NeedsYou => "Needs you",
        StatusMarkKind.StoppedByUser => Threads.RunSentences.StoppedByYou,
        _ => "Working",
    };

    /// <summary>
    /// Why a needs-you thread waits, where Saffron says it in words: "Waiting for you to publish" at a workflow's publish step (feature
    /// 0035, AC-1; DQ-243, provisional), the mark's tooltip. Empty for every other row.
    /// </summary>
    public string ReasonText { get; init; } = string.Empty;

    /// <summary>The mark's accessible name with the reason after it: "Needs you: Waiting for you to publish".</summary>
    public string MarkName => ReasonText.Length > 0 ? $"{MarkLabel}: {ReasonText}" : MarkLabel;

    public IRelayCommand<SidePanelEntry>? SelectCommand { get; } = select;

    /// <summary>
    /// Deletes the row's thread after asking (DQ-23): the row's context menu and the Delete key while the row has
    /// keyboard focus. Null for a row that is not a started thread.
    /// </summary>
    public IRelayCommand? DeleteCommand { get; init; }

    public bool IsSectionLabel => Kind == SidePanelEntryKind.SectionLabel;

    public bool IsScratchpadThread => Kind == SidePanelEntryKind.ScratchpadThread;

    public bool IsProject => Kind == SidePanelEntryKind.Project;

    public bool IsProjectThread => Kind == SidePanelEntryKind.ProjectThread;
}

/// <summary>
/// The Workspace destination: the side panel's lists and footer, and the one thing the main region shows
/// (a new thread, or an open one). Everything comes from <see cref="IWorkspaceService"/> as batches.
/// </summary>
public sealed partial class WorkspaceViewModel : ObservableObject, IDisposable, Agents.ISkillSources, IProjectList
{
    public const string NewThreadRowText = "New thread";
    private const string NotConnectedText = "Not connected";

    /// <summary>How long a refusal stays under Open folder when nothing else is picked (DQ-55, DQ-60).</summary>
    public static readonly TimeSpan RefusalShownFor = TimeSpan.FromSeconds(10);

    /// <summary>Opens the folder chooser from anywhere in the window (feature 0004, section 9.5; DQ-6).</summary>
    public static readonly KeyChord OpenFolderChord = new(KeyModifiers.Primary, "O");

    private readonly IWorkspaceService _workspace;
    private readonly ThreadServices _services;
    private readonly DraftSaves _draftSaves = new();
    private readonly IFolderPicker _folders;
    private readonly IFileChooser? _files;
    private readonly RelayCommand<SidePanelEntry> _select;
    private Subscription? _subscription;
    private IDisposable? _openFolderKey;
    private int _picking;
    private ITimer? _refusalTimer;

    // Something outside the window opened a thread and the user has not acted since: every thread shown holds its drafts. One flag for
    // the window, not the id asked for: two openings at once can arrive in either order (infosec over slice 5d, L-2). On the UI thread.
    private bool _openedUnasked;

    private WorkspaceSnapshot _snapshot = new([], [], new NewThreadSelected(new ScratchpadSource()), [], null);
    private bool _hasSnapshot;
    private readonly Terminal.ThreadMemories _memories = new();
    private MachineNoticeKind? _noticeShowing;

    /// <summary>The height of every thread's terminal drawer (feature 0044, AC-2).</summary>
    public Terminal.TerminalSize TerminalSize { get; }

    /// <summary>How wide the panel at a thread's right is, for every thread (feature 0050, AC-5).</summary>
    public PanelSize PanelSize { get; }

    /// <param name="files">The file chooser for a skill's package and Export (feature 0012); the folder chooser's own when it is one too.</param>
    public WorkspaceViewModel(IWorkspaceService workspace, ThreadServices services, IFolderPicker folders, IFileChooser? files = null)
    {
        _workspace = workspace;
        _services = services;
        _folders = folders;
        _files = files ?? folders as IFileChooser;
        TerminalSize = new Terminal.TerminalSize(services.WindowSizes, services.Ui, services.Time);
        PanelSize = new PanelSize(services.WindowSizes, services.Ui, services.Time);
        Agents = new Agents.AgentsViewModel(services, () => CurrentPlace, NewThreadWithAgentAsync, ImportFromFolderAsync, this);
        _select = new RelayCommand<SidePanelEntry>(entry => _ = SelectAsync(entry!));
        AllThreads = new AllThreadsViewModel(workspace, services, thread => SelectAsync(new ThreadSelected(thread)), NewScratchpadThreadCommand);
        OpenFolderKeyCap = services.Keyboard.Describe(OpenFolderChord);
        services.Providers.Changed += OnProvidersChanged;
        services.Dialogs.PropertyChanged += OnDialogChanged;
    }

    /// <summary>Whether the Changes panel is open, for every thread this window shows (feature 0005, O-12): in memory, closed at start.</summary>
    public ChangesPanelState ChangesPanel { get; } = new();

    /// <summary>The window's one modal dialog, which the window draws over everything (frame Dialogs).</summary>
    public DialogPresenter Dialogs => _services.Dialogs;

    /// <summary>Raised when a thread's Open the agent sends the user to Agents and skills (DQ-86): the shell switches destination.</summary>
    public event EventHandler? OpensAgents;

    /// <summary>
    /// Opens <paramref name="agent"/> on Agents and skills (the second miss's Open the agent, DQ-86): the destination opens
    /// it when it next lists the Workspace's place, which is the open thread's.
    /// </summary>
    public void OpenAgent(DefinitionRef agent)
    {
        Agents.OpenWhenShown(agent);
        OpensAgents?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>The Agents and skills destination, which lists the place this Workspace is on (feature 0010).</summary>
    public Agents.AgentsViewModel Agents { get; }

    /// <summary>Where a notice's Copy commands puts them (R-056). None: the notice offers OK only.</summary>
    public IClipboardWriter? Clipboard { get; init; }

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

    /// <summary>What the main region shows: a <see cref="NewThreadViewModel"/>, a <see cref="ThreadViewModel"/> or <see cref="AllThreads"/>.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NewThread))]
    [NotifyPropertyChangedFor(nameof(OpenThread))]
    [NotifyPropertyChangedFor(nameof(IsNewThread))]
    [NotifyPropertyChangedFor(nameof(IsThread))]
    [NotifyPropertyChangedFor(nameof(IsAllThreads))]
    public partial object? Current { get; private set; }

    public NewThreadViewModel? NewThread => Current as NewThreadViewModel;

    public ThreadViewModel? OpenThread => Current as ThreadViewModel;

    public bool IsNewThread => Current is NewThreadViewModel;

    public bool IsThread => Current is ThreadViewModel;

    /// <summary>All threads (feature 0037): one for the life of the window, so its filter is kept; it reads the engine only while it is shown.</summary>
    public AllThreadsViewModel AllThreads { get; }

    public bool IsAllThreads => Current is AllThreadsViewModel;

    /// <summary>How many threads wait on the user: the top bar's pill.</summary>
    [ObservableProperty]
    public partial int NeedsYouCount { get; private set; }

    /// <summary>
    /// The thread the pill opens (items 18 and 19): the one that has waited longest, or, while a waiting thread is open,
    /// the one after it, round to the first. Null when nothing waits.
    /// </summary>
    [ObservableProperty]
    public partial ThreadId? NextWaitingThread { get; private set; }

    /// <summary>The title of <see cref="NextWaitingThread"/>: the pill's tooltip. Empty when nothing waits.</summary>
    [ObservableProperty]
    public partial string NextWaitingTitle { get; private set; } = string.Empty;

    /// <summary>The open thread's title, for the window's title (item 7); empty on the new-thread form.</summary>
    [ObservableProperty]
    public partial string OpenThreadTitle { get; private set; } = string.Empty;

    /// <summary>The pill: opens <see cref="NextWaitingThread"/>. Does nothing when nothing waits.</summary>
    [RelayCommand]
    public Task OpenNextWaitingAsync() => NextWaitingThread is { } thread ? SelectAsync(new ThreadSelected(thread)) : Task.CompletedTask;

    /// <summary>The thread is listed, and no dialog waits for an answer about what is on screen (feature 0037, AC-15). On the UI thread.</summary>
    public bool CanOpen(ThreadId thread) => Dialogs.Current is null && RowOf(thread) is not null;

    /// <summary>
    /// Opens a thread as a click on its row does, but any program on the session bus can ask for it: nothing is sent for a draft
    /// until the user acts in the window (<see cref="UserActed"/>; infosec over stream C, L-3). On the UI thread.
    /// </summary>
    public Task OpenFromNotificationAsync(ThreadId thread)
    {
        _openedUnasked = true;
        return SelectUnaskedAsync(new ThreadSelected(thread));
    }

    /// <summary>The user pressed a key or a pointer button in the window. On the UI thread.</summary>
    public void UserActed()
    {
        _openedUnasked = false;
        ThreadViewModel? thread = Current as ThreadViewModel;
        thread?.Commit.AllowDrafts();
        _services.Presence?.Acted();
        if (_isShown && thread is not null)
        {
            _services.Presence?.Saw(thread.Id);
        }
    }

    /// <summary>The footer row: the whole row opens Providers (delta 2026-12-01, footer when not connected).</summary>
    [RelayCommand]
    private void OpenProviders() => _services.OpenProviders();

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

    /// <summary>
    /// The footer button's accessible name: what it says, that it is connected, which the mark shows by colour alone (PLACEHOLDER, DQ-312), and
    /// where it goes. Set whole, once its parts are there; empty before.
    /// </summary>
    [ObservableProperty]
    public partial string FooterAccessibleName { get; private set; } = string.Empty;

    partial void OnFooterMarkChanged(StatusMarkKind value) => OnPropertyChanged(nameof(FooterMarkLabel));

    public void Activate()
    {
        if (_subscription is null)
        {
            _ = TerminalSize.LoadAsync(CancellationToken.None);
            _ = PanelSize.LoadAsync(CancellationToken.None);
        }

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
            _services.Ui.Post(() => ShowRefusal(string.Empty));
            string? folder = await _folders.PickFolderAsync(CancellationToken.None).ConfigureAwait(false);
            if (folder is null)
            {
                return;
            }

            AddProjectResult result = await Task.Run(() => _workspace.AddProjectAsync(folder, CancellationToken.None)).ConfigureAwait(false);
            _services.Ui.Post(() => ShowRefusal(result is ProjectNotAdded refused ? PlaceSentences.ForRefusal(refused.Reason, ProjectName(refused.ExistingProjectId)) : string.Empty));
            if (result is ProjectNotAdded { Reason: ProjectRefusal.AlreadyOpen, ExistingProjectId: { } existing })
            {
                await SelectUnaskedAsync(new NewThreadSelected(new ProjectSource(existing))).ConfigureAwait(false);
            }
        }
        finally
        {
            Volatile.Write(ref _picking, 0);
        }
    }

    /// <summary>
    /// Import agents from a folder (feature 0009, section 7): the folder picker, the preview in one dialog, then the import
    /// as the user answers; the agent list opens again with the new agents. Nothing is written before the answer.
    /// </summary>
    public async Task ImportAgentsAsync(NewThreadViewModel form, ThreadSource into)
    {
        ArgumentNullException.ThrowIfNull(form);
        if (await ImportFromFolderAsync(into).ConfigureAwait(false))
        {
            _services.Ui.Post(() =>
            {
                if (ReferenceEquals(Current, form))
                {
                    form.ShowAgentsAgain();
                }
            });
        }
    }

    /// <summary>
    /// The import's flow for any caller (the agent list, the Agents and skills destination): true when something was
    /// imported. Whatever goes wrong is said in a dialog with its reason, never an exception's message (infosec 3c, L-1).
    /// </summary>
    public Task<bool> ImportFromFolderAsync(ThreadSource into)
    {
        ArgumentNullException.ThrowIfNull(into);
        return RunImportAsync(
            into,
            async () => await _folders.PickFolderAsync(CancellationToken.None).ConfigureAwait(false) is string folder
                ? await Task.Run(() => _services.Threads.PreviewImportAsync(into, folder, CancellationToken.None)).ConfigureAwait(false)
                : null,
            fromFolder: true);
    }

    /// <summary>A skill from a <c>.zip</c> or <c>.skill</c> package (feature 0012, section 2): the file chooser, then the same preview and import.</summary>
    public Task<bool> ImportFromFileAsync(ThreadSource into)
    {
        ArgumentNullException.ThrowIfNull(into);
        return RunImportAsync(
            into,
            async () => _files is not null && await _files.PickFileAsync(CancellationToken.None).ConfigureAwait(false) is string file
                ? await Task.Run(() => _services.Threads.PreviewSkillPackageImportAsync(into, file, CancellationToken.None)).ConfigureAwait(false)
                : null,
            fromFolder: false);
    }

    /// <summary>A skill from a public https Git address, in a folder inside it or at its top (feature 0012, section 3).</summary>
    public Task<bool> ImportFromGitAsync(ThreadSource into, string address, string? folder, Action previewed, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(into);
        ArgumentNullException.ThrowIfNull(address);
        ArgumentNullException.ThrowIfNull(previewed);
        return RunImportAsync(
            into, Once(() => _services.Threads.PreviewSkillGitImportAsync(into, address, folder, cancellationToken)), fromFolder: false, previewed, cancellationToken);
    }

    /// <summary>Import again to update (feature 0012, section 4): the same source, the same preview and import.</summary>
    public Task<bool> ImportAgainAsync(ThreadSource place, DefinitionRef skill)
    {
        ArgumentNullException.ThrowIfNull(place);
        ArgumentNullException.ThrowIfNull(skill);
        ThreadSource into = skill.Origin == AgentOrigin.EveryProject ? new ScratchpadSource() : place;
        return RunImportAsync(into, Once(() => _services.Threads.PreviewImportAgainAsync(place, skill, CancellationToken.None)), fromFolder: false);
    }

    /// <summary>Where Export writes: the file chooser's save, starting from <paramref name="suggestedName"/>; null when cancelled.</summary>
    public async Task<string?> PickExportFileAsync(string suggestedName) =>
        _files is null ? null : await _files.PickSaveFileAsync(suggestedName, CancellationToken.None).ConfigureAwait(false);

    /// <summary>A preview asked for once: Pick another, from a source that has no chooser, ends the flow.</summary>
    private static Func<Task<ImportPreviewResult?>> Once(Func<Task<ImportPreviewResult>> preview)
    {
        bool asked = false;
        return async () =>
        {
            if (asked)
            {
                return null;
            }

            asked = true;
            return await Task.Run(preview).ConfigureAwait(false);
        };
    }

    /// <summary>
    /// The preview, its dialog and the import as the user answers, for any source; <paramref name="next"/> chooses and
    /// previews again for "Pick another…", null when the user cancelled the chooser. <paramref name="previewed"/> is called
    /// before a preview's dialog opens; a preview stopped by <paramref name="cancellationToken"/> ends the flow with nothing said.
    /// </summary>
    private async Task<bool> RunImportAsync(
        ThreadSource into, Func<Task<ImportPreviewResult?>> next, bool fromFolder, Action? previewed = null, CancellationToken cancellationToken = default)
    {
        if (Interlocked.Exchange(ref _picking, 1) == 1)
        {
            return false;
        }

        ImportTarget target = into is ProjectSource ? ImportTarget.Project : ImportTarget.EveryProject;
        try
        {
            ImportPreview? preview = null;
            ImportChoice choice = ImportChoice.PickAnother;

            // "Pick another folder…" (DQ-87) opens the picker again; any other answer ends the loop.
            while (choice == ImportChoice.PickAnother)
            {
                if (await next().ConfigureAwait(false) is not ImportPreviewResult result)
                {
                    return false;
                }

                if (cancellationToken.IsCancellationRequested)
                {
                    // Cancelled while the preview was being made (infosec of feature 0015, I-1): it is let go, never shown.
                    if (result is ImportPreview made)
                    {
                        await Task.Run(() => _services.Threads.DiscardImportAsync(made.Id, CancellationToken.None), CancellationToken.None).ConfigureAwait(false);
                    }

                    return false;
                }

                if (result is ImportPreview)
                {
                    previewed?.Invoke();
                }

                DialogRequest dialog = result is ImportPreview shown
                    ? ImportSentences.PreviewDialog(shown)
                    : ImportSentences.RefusedDialog(((ImportRefused)result).Reason, ((ImportRefused)result).Detail, target, fromFolder);
                preview = result as ImportPreview;
                if (await AskUnlessCancelledAsync(dialog, cancellationToken).ConfigureAwait(false) is not DialogAnswer answer)
                {
                    // Cancelled between the check above and the dialog's turn on the UI thread: still never shown (re-review, nit).
                    if (preview is not null)
                    {
                        await Task.Run(() => _services.Threads.DiscardImportAsync(preview.Id, CancellationToken.None), CancellationToken.None).ConfigureAwait(false);
                    }

                    return false;
                }

                choice = ImportSentences.Answer(dialog, answer);
                if (preview is not null && choice is not (ImportChoice.AsWritten or ImportChoice.Rewrite))
                {
                    // Cancelled, closed or another folder picked: the engine lets go of the preview now (review 0001, 3c m-1).
                    string discarded = preview.Id;
                    preview = null;
                    await Task.Run(() => _services.Threads.DiscardImportAsync(discarded, CancellationToken.None), CancellationToken.None).ConfigureAwait(false);
                }
            }

            if (preview is null)
            {
                return false;
            }

            bool rewrite = choice == ImportChoice.Rewrite;
            string previewId = preview.Id;
            ImportResult done = await Task.Run(() => _services.Threads.ImportAsync(previewId, rewrite, CancellationToken.None), CancellationToken.None).ConfigureAwait(false);
            switch (done)
            {
                case ImportFailed failed:
                    await Dialogs.ShowFromAnyThreadAsync(_services.Ui, ImportSentences.RefusedDialog(failed.Reason, failed.Detail, target, fromFolder)).ConfigureAwait(false);
                    return false;
                case ImportPartial partial:
                    // What was written is in the place now: the caller's list is refreshed (review 0001, 3c m-2).
                    await Dialogs.ShowFromAnyThreadAsync(_services.Ui, ImportSentences.PartialDialog(partial, target)).ConfigureAwait(false);
                    return true;
                default:
                    return true;
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Cancel stopped the fetch (DQ-116): the user asked for it, so nothing is said.
            return false;
        }
#pragma warning disable CA1031 // The last line of the flow: any failure becomes the generic reason in a dialog, its message never shown.
        catch (Exception)
#pragma warning restore CA1031
        {
            await Dialogs.ShowFromAnyThreadAsync(_services.Ui, ImportSentences.RefusedDialog(ImportRefusal.FolderUnreadable, null, target, fromFolder)).ConfigureAwait(false);
            return false;
        }
        finally
        {
            Volatile.Write(ref _picking, 0);
        }
    }

    /// <summary>
    /// Shows <paramref name="dialog"/> from any thread, unless <paramref name="cancellationToken"/> is cancelled by the time
    /// its post runs on the UI thread, where Cancel runs too; null then, and nothing is shown.
    /// </summary>
    private Task<DialogAnswer?> AskUnlessCancelledAsync(DialogRequest dialog, CancellationToken cancellationToken)
    {
        TaskCompletionSource<DialogAnswer?> answer = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _services.Ui.Post(() =>
        {
            if (cancellationToken.IsCancellationRequested)
            {
                answer.TrySetResult(null);
                return;
            }

            _ = RelayAsync();
        });
        return answer.Task;

        async Task RelayAsync() => answer.TrySetResult(await Dialogs.AskAsync(dialog).ConfigureAwait(false));
    }

    /// <inheritdoc />
    public IReadOnlyList<ProjectRow> Projects => _snapshot.Projects;

    /// <inheritdoc />
    public event Action? ProjectsChanged;

    IAsyncRelayCommand IProjectList.OpenFolderCommand => OpenFolderCommand;

    /// <inheritdoc />
    public async Task RemoveProjectAsync(string projectId)
    {
        if (!await RemovingProjects.AskAsync(_workspace, Dialogs, _services.Ui, Projects.FirstOrDefault(project => project.Id == projectId)).ConfigureAwait(false))
        {
            return;
        }

        RemoveProjectResult result = await Task.Run(() => _workspace.RemoveProjectAsync(projectId, CancellationToken.None)).ConfigureAwait(false);
        if (result is not (RemoveProjectResult.Removed or RemoveProjectResult.RemovedValuesLeft))
        {
            return;
        }

        _services.Ui.Post(() =>
        {
            if (CurrentPlace is ProjectSource open && open.ProjectId == projectId)
            {
                _ = SelectUnaskedAsync(new NewThreadSelected(new ScratchpadSource()));
            }

            if (result == RemoveProjectResult.RemovedValuesLeft)
            {
                _ = Dialogs.ShowAsync(Saffron.UI.Settings.ConnectionSentences.ValuesLeftDialog());
            }
        });
    }

    /// <inheritdoc />
    public void NewThreadsStartIn(string projectId, WorkspaceKind kind)
    {
        if (NewThread is { Source: ProjectSource open } form && open.ProjectId == projectId)
        {
            form.ChooseLocation(kind);
        }
    }

    public void Apply(WorkspaceDeltaBatch batch)
    {
        WorkspaceSelection before = _snapshot.Selection;
        HashSet<ThreadId> gone = ThreadsOf(_snapshot);
        foreach (WorkspaceDelta delta in batch.Deltas)
        {
            _snapshot = Reduce(_snapshot, delta);
        }

        if (batch.Deltas.Any(delta => delta is WorkspaceReset or ProjectChanged or ProjectRemoved or ThreadRowChanged or ThreadRowRemoved))
        {
            ProjectsChanged?.Invoke();
        }

        // A thread can be deleted from its row, with another one open: what the window kept of it goes too (feature 0044, infosec L-3).
        gone.ExceptWith(ThreadsOf(_snapshot));
        foreach (ThreadId thread in gone)
        {
            _memories.Forget(thread);
        }

        bool first = !_hasSnapshot;
        _hasSnapshot = true;
        NeedsYouCount = _snapshot.NeedsYouCount;
        ApplyFooter(_snapshot.Footer);
        ApplyTitles();
        if (!Equals(before, _snapshot.Selection) && Agents.IsShown)
        {
            // The Agents and skills destination lists the Workspace's place (feature 0010, AC-2).
            _ = Agents.RefreshAsync(Agents.Opened);
        }

        if (first || !Equals(before, _snapshot.Selection))
        {
            Show(_snapshot.Selection);
        }

        Rebuild();
        ShowNotice();
    }

    private static HashSet<ThreadId> ThreadsOf(WorkspaceSnapshot snapshot) =>
        [.. snapshot.Scratchpad.Concat(snapshot.Projects.SelectMany(project => project.Threads)).Select(row => row.Id)];

    /// <summary>The rail's "New thread": a new Scratchpad thread. A project is never offered in slice 1.</summary>
    [RelayCommand]
    public Task NewScratchpadThreadAsync() => SelectAsync(new NewThreadSelected(new ScratchpadSource()));

    private bool _isShown = true;

    /// <summary>
    /// The window shows the Workspace, or another destination: All threads reads the engine's rows, and takes the paging keys, only
    /// while it is on screen (feature 0037, AC-11). Set by the shell, on the UI thread.
    /// </summary>
    public void SetShown(bool shown)
    {
        _isShown = shown;
        (Current as ThreadViewModel)?.SetInView(shown);
        if (IsAllThreads && shown)
        {
            AllThreads.Activate();
        }
        else if (IsAllThreads)
        {
            AllThreads.Deactivate();
        }
    }

    /// <summary>All threads, when there is any; with none it stays where it is (feature 0037, ADR 0077 point 11).</summary>
    public Task ShowAllThreadsAsync() => HasThreadOtherThan(null) ? SelectAsync(new AllThreadsSelected()) : Task.CompletedTask;

    private bool HasThreadOtherThan(ThreadId? id) =>
        _snapshot.Scratchpad.Concat(_snapshot.Projects.SelectMany(project => project.Threads)).Any(row => row.Id != id);

    /// <summary>
    /// Where the Workspace is (feature 0010, AC-2): the new-thread form's place, or the project of the open thread; the
    /// Scratchpad otherwise.
    /// </summary>
    public ThreadSource CurrentPlace => _snapshot.Selection switch
    {
        NewThreadSelected fresh => fresh.Source,
        ThreadSelected open when _snapshot.Projects.FirstOrDefault(project => project.Threads.Any(thread => thread.Id == open.Id)) is { } project
            => new ProjectSource(project.Id),
        _ => new ScratchpadSource(),
    };

    /// <summary>
    /// "Try in a thread" (feature 0010, section 4): a new thread of the place, with the agent chosen as the list would, from
    /// the root its file is in (review of the 0001 fixes, item 9).
    /// </summary>
    public async Task NewThreadWithAgentAsync(ThreadSource place, DefinitionRef agent)
    {
        ArgumentNullException.ThrowIfNull(place);
        ArgumentNullException.ThrowIfNull(agent);
        _pendingAgent = (place, agent);
        await SelectAsync(new NewThreadSelected(place)).ConfigureAwait(false);
        _services.Ui.Post(ApplyPendingAgent);
    }

    private (ThreadSource Place, DefinitionRef Agent)? _pendingAgent;

    private void ApplyPendingAgent()
    {
        if (_pendingAgent is ({ } place, { } agent) && Current is NewThreadViewModel form && Equals(form.Source, place))
        {
            _pendingAgent = null;
            _ = form.ChooseAgentNamedAsync(agent.Name, agent.Origin);
        }
    }

    /// <summary>
    /// Issue #73: the view shown is the Workspace's to let go of, and whoever takes it from here does so, once. A window that closes
    /// lets go on the UI thread; a signal that ends Saffron does it from its own, while a selection may be being shown.
    /// </summary>
    private readonly Lock _viewGate = new();
    private IDisposable? _ownedView;
    private bool _closed;

    /// <summary>The view to let go of, which is no one else's from now on; null when there is none.</summary>
    private IDisposable? TakeView(bool closes = false)
    {
        lock (_viewGate)
        {
            _closed |= closes;
            IDisposable? view = _ownedView;
            _ownedView = null;
            return view;
        }
    }

    /// <summary>Makes <paramref name="view"/> the Workspace's; false once the Workspace is closed, when the view has been let go of instead.</summary>
    private bool TryOwn(IDisposable view)
    {
        lock (_viewGate)
        {
            if (!_closed)
            {
                _ownedView = view;
                return true;
            }
        }

        view.Dispose();
        return false;
    }

    private bool IsClosed
    {
        get
        {
            lock (_viewGate)
            {
                return _closed;
            }
        }
    }

    /// <summary>Lets go of what the window shows; nothing is shown after it.</summary>
    public void Dispose()
    {
        IDisposable? view = TakeView(closes: true);
        _services.Providers.Changed -= OnProvidersChanged;
        _services.Dialogs.PropertyChanged -= OnDialogChanged;
        _refusalTimer?.Dispose();
        _openFolderKey?.Dispose();
        _subscription?.Dispose();
        view?.Dispose();
        AllThreads.Dispose();
    }

    /// <summary>
    /// A notice about this computer (R-056): shown once, in the window's dialog, when no other dialog is up (a second
    /// dialog would be answered at once and never seen); closing it, by either button, dismisses it for good.
    /// </summary>
    private void ShowNotice()
    {
        if (_snapshot.Notice is not { } notice || _noticeShowing is not null || Dialogs.Current is not null)
        {
            return;
        }

        _noticeShowing = notice.Kind;
        _ = AskNoticeAsync(notice);
    }

    private async Task AskNoticeAsync(MachineNotice notice)
    {
        DialogRequest dialog = WorkspaceNotices.DialogFor(notice, Clipboard is not null);
        int answer = await Dialogs.ShowAsync(dialog).ConfigureAwait(false);
        _services.Ui.Post(() =>
        {
            if (WorkspaceNotices.IsCopy(dialog, answer) && notice.ProfileFile is { } profile)
            {
                Clipboard?.SetText(WorkspaceNotices.InstallCommands(profile));
            }

            // Gone here at once, so nothing applied before the engine's own answer shows it again.
            if (_snapshot.Notice?.Kind == notice.Kind)
            {
                _snapshot = _snapshot with { Notice = null };
            }

            _noticeShowing = null;
        });
        await Task.Run(() => _workspace.DismissNoticeAsync(notice.Kind, CancellationToken.None)).ConfigureAwait(false);
    }

    private void OnDialogChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(DialogPresenter.Current) && Dialogs.Current is null)
        {
            ShowNotice();
        }
    }

    /// <summary>An upsert by id for a changed row; the index is where the row sits afterwards.</summary>
    public static WorkspaceSnapshot Reduce(WorkspaceSnapshot snapshot, WorkspaceDelta delta) => delta switch
    {
        WorkspaceReset reset => reset.Snapshot,
        ThreadRowChanged changed => Insert(Without(snapshot, changed.Row.Id), changed),
        ThreadRowRemoved removed => Without(snapshot, removed.Id),
        SelectionChanged changed => snapshot with { Selection = changed.Selection },
        NeedsYouChanged changed => snapshot with { NeedsYou = changed.OldestFirst },
        ProviderFooterChanged changed => snapshot with { Footer = changed.Footer },
        MachineNoticeChanged changed => snapshot with { Notice = changed.Notice },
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

    /// <summary>
    /// The user picked it in the window: also through a tool that presses no key and no button, which <see cref="UserActed"/> never
    /// hears of. On the UI thread.
    /// </summary>
    private Task SelectAsync(WorkspaceSelection selection)
    {
        _openedUnasked = false;
        return SelectUnaskedAsync(selection);
    }

    private Task SelectUnaskedAsync(WorkspaceSelection selection) =>
        Task.Run(() => _workspace.SelectAsync(selection, CancellationToken.None));

    private void Show(WorkspaceSelection selection)
    {
        if (Current is AllThreadsViewModel left)
        {
            left.Deactivate();
        }

        TakeView()?.Dispose();
        if (IsClosed)
        {
            return;
        }

        switch (selection)
        {
            case AllThreadsSelected:
                Current = AllThreads;
                if (_isShown)
                {
                    AllThreads.Activate();
                }

                break;
            case ThreadSelected selected:
                ThreadViewModel thread = new(_services, selected.Id, ChangesPanel, _memories.Of(selected.Id), TerminalSize, PanelSize) { OpenAgent = OpenAgent };
                thread.Removed += () =>
                {
                    _memories.Forget(thread.Id);

                    // The engine moves the selection when a thread goes; until that arrives, show nothing stale.
                    if (ReferenceEquals(Current, thread))
                    {
                        _ = SelectUnaskedAsync(HasThreadOtherThan(thread.Id) ? new AllThreadsSelected() : new NewThreadSelected(new ScratchpadSource()));
                    }
                };
                thread.Commit.DraftsAllowed += () => _openedUnasked = false;
                if (_openedUnasked)
                {
                    thread.Commit.HoldDrafts();
                }

                if (!TryOwn(thread))
                {
                    return;
                }

                Current = thread;
                thread.SetInView(_isShown);
                thread.Activate();
                break;
            case NewThreadSelected fresh:
                NewThreadViewModel form = new(_services, _workspace, fresh.Source, _draftSaves) { OpenFolder = OpenFolderCommand };
                form.ImportAgents = source => ImportAgentsAsync(form, source);
                form.SetProjects(_snapshot.Projects);
                if (!TryOwn(form))
                {
                    return;
                }

                Current = form;
                form.Activate();
                ApplyPendingAgent();
                break;
            default:
                Current = null;
                break;
        }
    }

    /// <summary>
    /// Connected: the provider at the left and the credential at the right. Otherwise "Not connected" at the left and the
    /// reason at the right (frame FirstRun, delta 2026-12-01).
    /// </summary>
    private void ApplyFooter(ProviderFooter? footer)
    {
        if (footer is null)
        {
            HasFooter = false;
            return;
        }

        ProviderWords words = _services.Providers.Words;
        (FooterMark, FooterName, FooterDetail) = footer.Connection switch
        {
            ProviderConnection.Connected => (StatusMarkKind.Connected, footer.ProviderName, footer.CredentialLabel),
            ProviderConnection.CredentialRejected => (StatusMarkKind.Broken, NotConnectedText, "Token rejected"),
            ProviderConnection.RuntimeMissing => (StatusMarkKind.Broken, NotConnectedText, $"{words.Runtime} not found"),

            // Delta 2026-12-07, side panel and footer: a keychain that can't be used is the danger dot; a runtime not
            // yet checked is the ring.
            ProviderConnection.RuntimeNotTrusted => (StatusMarkKind.Waiting, NotConnectedText, $"{words.Runtime} not checked"),
            ProviderConnection.SecretStoreUnavailable => (StatusMarkKind.Broken, NotConnectedText, "Keychain unavailable"),
            ProviderConnection.SecretStoreLocked => (StatusMarkKind.Broken, NotConnectedText, "Keychain locked"),
            _ => (StatusMarkKind.Waiting, NotConnectedText, "Add a token"),
        };
        string state = footer.Connection == ProviderConnection.Connected ? ", connected" : string.Empty;
        FooterAccessibleName = $"{FooterName}, {FooterDetail}{state}. Open Providers";
        HasFooter = true;
    }

    private void OnProvidersChanged() => ApplyFooter(_snapshot.Footer);

    /// <summary>The open thread's title and the pill's target, from the rows and the waiting list as they now are.</summary>
    private void ApplyTitles()
    {
        ThreadId? open = (_snapshot.Selection as ThreadSelected)?.Id;
        OpenThreadTitle = open is { } id ? TitleOf(id) : string.Empty;

        IReadOnlyList<ThreadId> waiting = _snapshot.NeedsYou;
        if (waiting.Count == 0)
        {
            (NextWaitingThread, NextWaitingTitle) = (null, string.Empty);
            return;
        }

        int current = open is { } selected ? waiting.ToList().IndexOf(selected) : -1;
        ThreadId next = waiting[(current + 1) % waiting.Count];
        (NextWaitingThread, NextWaitingTitle) = (next, TitleOf(next));
    }

    private string TitleOf(ThreadId id) => RowOf(id)?.Title ?? string.Empty;

    private ThreadRow? RowOf(ThreadId id) =>
        _snapshot.Scratchpad.Concat(_snapshot.Projects.SelectMany(project => project.Threads)).FirstOrDefault(row => row.Id == id);

    private string? ProjectName(string? projectId) =>
        projectId is null ? null : _snapshot.Projects.FirstOrDefault(project => project.Id == projectId)?.Name ?? projectId;

    /// <summary>Shows a refusal until the next pick or for ten seconds, whichever comes first; empty clears it. On the UI thread.</summary>
    private void ShowRefusal(string refusal)
    {
        _refusalTimer?.Dispose();
        _refusalTimer = null;
        RefusalText = refusal;
        if (refusal.Length > 0)
        {
            _refusalTimer = _services.Time.CreateTimer(_ => _services.Ui.Post(() => ShowRefusal(string.Empty)), null, RefusalShownFor, Timeout.InfiniteTimeSpan);
        }
    }

    private void Rebuild()
    {
        ThreadId? selected = (_snapshot.Selection as ThreadSelected)?.Id;
        ThreadSource? fresh = (_snapshot.Selection as NewThreadSelected)?.Source;
        List<SidePanelEntry> entries = [new SidePanelEntry(SidePanelEntryKind.SectionLabel, "SCRATCHPAD") { IsFirst = true }];
        if (_snapshot.Scratchpad.Count == 0)
        {
            // DQ-19 (frame FirstRun): an empty Scratchpad says so, and draws no row for the unsent thread.
            entries.Add(new SidePanelEntry(SidePanelEntryKind.EmptyNote, PlaceSentences.NoThreadsYet));
        }
        else if (fresh is ScratchpadSource)
        {
            // The frames draw the unsent thread's row under its project; a Scratchpad one goes first.
            entries.Add(new SidePanelEntry(SidePanelEntryKind.ScratchpadThread, NewThreadRowText) { IsSelected = true });
        }

        entries.AddRange(_snapshot.Scratchpad.Select(row => ThreadEntry(SidePanelEntryKind.ScratchpadThread, row, selected)));

        // DQ-59: the label is always drawn; with no project, Open folder (below the list) is its only row.
        entries.Add(new SidePanelEntry(SidePanelEntryKind.SectionLabel, "PROJECTS"));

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
        AllThreads.Update(_snapshot.NeedsYou, _snapshot.Projects);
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
            ThreadState.Stopped when row.StoppedByUser => StatusMarkKind.StoppedByUser,
            _ => StatusMarkKind.None,
        },
        ReasonText = row is { State: ThreadState.NeedsYou, Reason: ThreadStateReason.HeldPublish } ? Commits.CommitSentences.HeldPublish : string.Empty,
    };
}
