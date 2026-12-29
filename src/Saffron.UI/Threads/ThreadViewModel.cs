using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Saffron.Contracts.Changes;
using Saffron.Contracts.Commits;
using Saffron.Contracts.Input;
using Saffron.Contracts.Threads;
using Saffron.Contracts.Windowing;
using Saffron.UI.Changes;
using Saffron.UI.Commits;
using Saffron.UI.Controls;
using Saffron.UI.Design;
using Saffron.UI.Infrastructure;
using Saffron.UI.Selecting;
using Saffron.UI.Terminal;

namespace Saffron.UI.Threads;

/// <summary>What a thread view model is built from. One per window.</summary>
/// <param name="Changes">What a thread changed, for its Changes panel (feature 0005).</param>
/// <param name="Dialogs">The window's one modal dialog (frame Dialogs): deleting a thread asks there.</param>
/// <param name="Stages">A workflow thread's strip and Stages view (feature 0018).</param>
/// <param name="Files">Opens a path a step returned, read-only, in the file view (feature 0018, section 4).</param>
public sealed record ThreadServices(
    IThreadService Threads,
    IUiDispatcher Ui,
    IKeyboardService Keyboard,
    ProviderDirectory Providers,
    TimeProvider Time,
    Action OpenProviders,
    IChangesService Changes,
    DialogPresenter Dialogs,
    IThreadStages Stages,
    IThreadFiles Files)
{
    /// <summary>A thread's commit, for its Commit panel (feature 0020); null: the panel is never offered.</summary>
    public ICommitService? Commits { get; init; }

    /// <summary>The message drafted from the diff (feature 0020, AC-4).</summary>
    public ICommitMessageDrafts? CommitDrafts { get; init; }

    /// <summary>The project's review rule, read and changed in the Commit panel's rule section.</summary>
    public IReviewRules? ReviewRules { get; init; }

    /// <summary>A thread's pull request, for its Commit panel (feature 0036); null: the PR switch is drawn off.</summary>
    public IPullRequestService? PullRequests { get; init; }

    /// <summary>Opens the Connections page at a connection, or at a project's file, by what the thread stored of it (feature 0047, item 7); null: the row has no link.</summary>
    public Action<Saffron.Contracts.Connections.ConnectionRef?, string?>? OpenConnections { get; init; }

    /// <summary>For Ctrl+C on a reply's table (feature 0041); null: the key does nothing there.</summary>
    public IClipboardWriter? Clipboard { get; init; }

    /// <summary>What a middle press puts in another program (feature 0048, AC-8); null where the desktop has no such thing.</summary>
    public IPrimarySelection? PrimarySelection { get; init; }

    /// <summary>Writes a copy as Markdown (feature 0048, AC-4c); null: it isn't offered.</summary>
    public IReplyMarkdown? Markdown { get; init; }

    /// <summary>What selecting text needs of these, also outside of a thread: in a dialog (feature 0048).</summary>
    public Selecting.SelectionServices Selecting => new(Ui, Time, Clipboard, PrimarySelection, Markdown, Failed);

    /// <summary>Told the type's name of an exception that ends in the thread's view, for the log. Never the exception: its message may hold what the thread says.</summary>
    public Action<string>? Failed { get; init; }

    /// <summary>Told that the user is at the window, for a waiting thread's one reminder (feature 0049, AC-6); null: nobody asks.</summary>
    public IUserPresence? Presence { get; init; }

    /// <summary>Told why a thread's commit message is not being drafted, for the log (feature 0049, AC-16): a code and the thread, never a word of either.</summary>
    public Action<ThreadId, string>? DraftNotStarted { get; init; }

    /// <summary>Opens a reply's link in the browser, from its dialog alone (feature 0041, AC-13); null: links are text with their address, and nothing presses.</summary>
    public IReplyLinkOpener? LinkOpener { get; init; }

    /// <summary>The user's own shells (feature 0045); null, or not supported: nothing offers one.</summary>
    public Saffron.Contracts.Shells.IUserShells? Shells { get; init; }

    /// <summary>What the shells show, and what is typed in them.</summary>
    public Saffron.Contracts.Shells.IShellScreens? ShellScreens { get; init; }

    /// <summary>Where the drawer's height is kept (feature 0044, AC-2); null: it holds while Saffron runs.</summary>
    public IWindowSizes? WindowSizes { get; init; }
}

/// <summary>
/// One open thread: its header, its transcript rows, its composer, its event log and its Changes panel. Every change arrives as
/// a <see cref="ThreadDeltaBatch"/> and is applied in one post to the UI thread; commands are sent off the UI
/// thread and what they cause comes back as a batch (feature brief 0001, section 6.3).
/// </summary>
public sealed partial class ThreadViewModel : ObservableObject, IDisposable
{
    /// <summary>Opening reads the newest 200 items; scrolling to the top pages 200 older ones.</summary>
    public const int PageSize = 200;

    /// <summary>
    /// Changes: opens and closes the Changes panel from anywhere in the window while a thread is shown (feature 0005,
    /// section 10.3; DQ-76): Ctrl+Shift+D on Linux and Windows, where a shell owns Ctrl+D; ⌘D on macOS (delta 2026-12-01,
    /// item 5). Named Changes, as its button and its panel are (answers of 2026-12-07).
    /// </summary>
    public static readonly KeyChord ChangesChord = new(KeyModifiers.Primary | KeyModifiers.ShiftWhereCtrl, "D");

    /// <summary>Opens and closes the right-hand panel on its Events view: Ctrl+Shift+E on Linux and Windows, ⌘E on macOS (DQ-16, item 5).</summary>
    public static readonly KeyChord EventsChord = new(KeyModifiers.Primary | KeyModifiers.ShiftWhereCtrl, "E");

    /// <summary>
    /// Opens a workflow thread's Stages view at the step it is at, and from Stages goes back to the conversation: Ctrl+Shift+G
    /// on Linux and Windows, ⌘⇧G on macOS (feature 0018, AC-5; DQ-188).
    /// </summary>
    public static readonly KeyChord StagesChord = new(KeyModifiers.Primary | KeyModifiers.Shift, "G");

    /// <summary>
    /// Lets the Changes view fill the window beside the rail, and brings it back (feature 0050, AC-6; DQ-541): Ctrl+Shift+F on Linux and Windows, ⌘⇧F on macOS. M is a shell's
    /// menu (<see cref="ShellKeys"/>).
    /// </summary>
    public static readonly KeyChord WholeWindowChord = new(KeyModifiers.Primary | KeyModifiers.Shift, "F");

    /// <summary>
    /// The way into the user's shell from anywhere in the window (feature 0045, AC-10), and, in the shell, back to the composer. Ctrl on every system, as in other editors.
    /// </summary>
    public static readonly KeyChord ShellChord = new(KeyModifiers.Primary, "`");

    /// <summary>
    /// Opens and closes the terminal drawer from anywhere in the window while a thread is shown (feature 0044, AC-1): Ctrl+Shift+T on Linux and
    /// Windows, ⌘T on macOS.
    /// </summary>
    public static readonly KeyChord TerminalChord = new(KeyModifiers.Primary | KeyModifiers.ShiftWhereCtrl, "T");

    /// <summary>The Delete key: what the ⋯ menu's Delete thread… row shows as its key cap (frame Dialogs).</summary>
    public static readonly KeyChord DeleteChord = new(KeyModifiers.None, KeyNames.Delete);

    private static readonly KeyChord EscapeChord = new(KeyModifiers.None, KeyNames.Escape);

    private readonly ThreadServices _services;
    private readonly FileViewer _files;
    private readonly ThreadMemory _memory;

    // What a press on a link of a reply does; null where no link can be opened.
    private readonly Action<TextLink, string>? _openLink;
    private readonly CancellationTokenSource _filesStopped = new();
    private Subscription? _subscription;
    private IDisposable? _menuEscape;
    private IDisposable? _changesKey;
    private IDisposable? _eventsKey;
    private IDisposable? _stagesKey;
    private IDisposable? _terminalKey;
    private IDisposable? _shellKey;
    private bool _saysShellChanges;
    private readonly RelayCommand _terminalFromMenu;
    private IDisposable? _stagesEscape;
    private IDisposable? _wholeKey;
    private IDisposable? _wholeEscape;
    private Subscription? _stagesSubscription;
    private bool _isShown;
    private long _oldestLoadedSeq;
    private bool _isLoadingOlder;
    private readonly string _eventsKeyCap;
    private readonly string _deleteKeyCap;
    private readonly RelayCommand _eventsFromMenu;
    private readonly string _stagesKeyCap;
    private readonly RelayCommand _stagesFromMenu;
    private readonly RelayCommand _deleteFromMenu;
    private FailureCardRow? _card;
    private bool _headerSeen;
    private ApprovalCardRow? _approval;
    private QuestionCardRow? _question;

    // The requests whose cards were last brought into view, per kind of card (feature 0027): each is brought in once.
    private long? _revealedApproval;
    private long? _revealedQuestion;

    /// <param name="changesPanel">The window's open flag for the Changes panel; a thread built with none has its own, closed.</param>
    /// <param name="memory">What the window keeps of this thread (feature 0044); one of its own when null.</param>
    /// <param name="terminalSize">The window's height for the drawer; one of its own when null.</param>
    /// <param name="panelSize">The window's width for the panel at the right; one of its own when null.</param>
    public ThreadViewModel(ThreadServices services, ThreadId id, ChangesPanelState? changesPanel = null, ThreadMemory? memory = null, TerminalSize? terminalSize = null, PanelSize? panelSize = null)
    {
        _services = services;
        Id = id;
        Selection = new ThreadSelection(Rows, services.Ui, services.Time, services.Clipboard, services.PrimarySelection)
        {
            LoadAll = LoadAllOlderAsync,
            Failed = services.Failed,
            Places = services.Dialogs.Places,
        };
        Selection.Announced += OnChangesAnnounced;
        TextMenu.Announced += OnChangesAnnounced;
        Copies = new ThreadCopies(Rows, Selection, services.Markdown, seq => KeptOutputAsync(seq, _filesStopped.Token));
        Selectable = new SelectablePlace(Selection, TextMenu, services.Keyboard, services.Dialogs.Places)
        {
            Time = services.Time,
            Markdown = services.Markdown,
            Copies = Copies,
            Dialogs = services.Dialogs,
            IsUnderAnother = () => IsMoreMenuOpen || Composer?.IsAllowanceListOpen == true || services.Dialogs.Current is not null,
            IsMain = true,
        };
        ChangesPanel = changesPanel ?? new ChangesPanelState();
        PanelSize = panelSize ?? new PanelSize(services.WindowSizes, services.Ui, services.Time);
        Changes = new ChangesViewModel(services.Changes, services.Ui, services.Time, id);
        Changes.Selectable = PlaceFor(Changes.Reading, allGoesOn: true, () => Changes.DiffRows);
        Changes.Announced += OnChangesAnnounced;
        Changes.ProvidersRequested += services.OpenProviders;
        Commit = new CommitViewModel(services.Commits, services.CommitDrafts, services.Ui, services.Dialogs, id, new CardPointerGuard(services.Time, services.Keyboard)) { Rules = services.ReviewRules, ThreadFiles = services.Files, PullRequests = services.PullRequests, Agents = (project, stop) => services.Threads.ListAgentsAsync(new ProjectSource(project), stop), DraftNotStarted = why => services.DraftNotStarted?.Invoke(id, why.Code()) };
        Commit.WholeDiffRequested += ShowWholeDiff;
        Commit.OfferChanged += OnCommitOfferChanged;
        Commit.Announced += OnChangesAnnounced;
        ChangesKeys = services.Keyboard.Describe(ChangesChord);
        WholeWindowKeys = services.Keyboard.Describe(WholeWindowChord);
        _eventsKeyCap = services.Keyboard.Describe(EventsChord);
        _deleteKeyCap = services.Keyboard.Describe(DeleteChord);
        _eventsFromMenu = new RelayCommand(EventsFromMenu);
        _stagesKeyCap = services.Keyboard.Describe(StagesChord);
        _stagesFromMenu = new RelayCommand(StagesFromMenu);
        _files = new FileViewer(services, id, IsOnWaitingCard, CopyText, _filesStopped.Token);
        ReplyLinkDialog links = new(services, CopyText);
        _openLink = links.CanOpen ? (link, text) => _ = links.OpenAsync(link, text) : null;
        Strip = new WorkflowStripViewModel(OpenStages, ShowConversation, _files.Open);
        Stages = new StagesViewModel(services.Stages, services.Ui, id, DetailRowsFor, LeaveStages, _files.Open) { PlaceFor = PlaceFor };
        _deleteFromMenu = new RelayCommand(DeleteFromMenu);
        _memory = memory ??= new ThreadMemory();
        Terminal = new TerminalViewModel(services, id, memory, terminalSize ?? new TerminalSize(services.WindowSizes, services.Ui, services.Time), Attach, _filesStopped.Token);
        Terminal.PropertyChanged += OnTerminalChanged;
        Terminal.Shells.IsShown = () => ShowsTerminal && _inView;
        Terminal.Shells.PropertyChanged += OnShellsChanged;
        Terminal.WaitingAsked += RevealCard;
        _terminalFromMenu = new RelayCommand(TerminalFromMenu);
        MoreMenu = BuildMoreMenu();
        Composer = new ComposerViewModel(ComposerForm.Reply, services.Providers, SendAsync, services.OpenProviders)
        {
            IsKeyRepeat = () => services.Keyboard.IsRepeat,
            AttachmentsGuard = new CardPointerGuard(services.Time, services.Keyboard),
            OpenAttachment = attachment => _files.OpenUnsent(attachment, Composer!.ShellNote),
            DeleteThreadCommand = RequestDeleteCommand,
            RunAgainCommand = new AsyncRelayCommand(() => RetryAsync(note: null, [])),
            StartNowCommand = new AsyncRelayCommand(StartNowAsync),
            StartNowGuard = new CardPointerGuard(services.Time, services.Keyboard),
            ResumeQueueCommand = new AsyncRelayCommand(() => Task.Run(() => services.Threads.ResumeQueueAsync(CancellationToken.None))),
            Answers = new CheckerSwitchViewModel((choice, takenBack) => Task.Run(() => services.Threads.SetCheckerAsync(id, choice, takenBack), CancellationToken.None), services.Dialogs.ShowAsync),
            RegisterEscape = escape => services.Keyboard.Register(EscapeChord, escape),
        };

        Composer.HoldAttachments(memory.Attachments);

        // Feature 0031, AC-6: Remove in the permission chip's list withdraws the allowance; the engine's composer state follows.
        Composer.WithdrawAllowance = allowance => Task.Run(() => _services.Threads.WithdrawAllowanceAsync(Id, allowance, CancellationToken.None));
        Composer.WithdrawConnectionAllowance = allowance => Task.Run(() => _services.Threads.WithdrawConnectionAllowanceAsync(Id, allowance, CancellationToken.None));
        EventLog = new EventLogViewModel(services.Threads, services.Ui, id);
        OpenProvidersCommand = new RelayCommand(services.OpenProviders);
        services.Providers.Changed += OnProvidersChanged;
    }

    /// <summary>Raised on the UI thread when the thread was deleted.</summary>
    public event Action? Removed;

    /// <summary>
    /// Raised on the UI thread with a sentence for the screen reader: once when the approval card appears (feature 0003,
    /// section 6.3), when a sentence replaces the Changes panel's list (feature 0005, section 10.4), and when a workflow step
    /// ends: "Step 1, architect, Handed off" (feature 0013, section 6).
    /// </summary>
    public event Action<string>? Announced;

    public ThreadId Id { get; }

    /// <summary>Opens an agent on Agents and skills: the second miss's Open the agent (DQ-86). Null: the card does not offer it.</summary>
    public Action<DefinitionRef>? OpenAgent { get; init; }

    public VirtualRows<TranscriptRow> Rows { get; } = ToolRuns.Follow(new());

    /// <summary>The thread's one selection, over all its rows (feature 0048).</summary>
    public ThreadSelection Selection { get; }

    /// <summary>The menu of its text (feature 0048, part 2).</summary>
    public ThreadTextMenu TextMenu { get; } = new();

    /// <summary>What that menu copies.</summary>
    internal ThreadCopies Copies { get; }

    /// <summary>The transcript as a place whose text can be selected.</summary>
    internal SelectablePlace Selectable { get; }

    /// <summary>
    /// Another place of the thread, its Changes or a page of a stage, with a selection of its own (AC-19 to AC-21). It shares the thread's menu, which has nothing there but
    /// what is of the selection. The caller disposes the selection with the place.
    /// </summary>
    /// <param name="rows">What is read there, from top to bottom.</param>
    internal SelectablePlace PlaceFor(IVirtualListSource rows) => PlaceFor(rows, allGoesOn: false, allIs: null);

    private SelectablePlace PlaceFor(IVirtualListSource rows, bool allGoesOn, Func<(int First, int Count)>? allIs)
    {
        ThreadSelection selection = new(rows, _services.Ui, _services.Time, _services.Clipboard, _services.PrimarySelection) { Failed = _services.Failed, Places = _services.Dialogs.Places, AllGoesOn = allGoesOn, AllIs = allIs };
        selection.Announced += OnChangesAnnounced;
        return new SelectablePlace(selection, TextMenu, _services.Keyboard, _services.Dialogs.Places)
        {
            Time = _services.Time,
            Markdown = _services.Markdown,
            Dialogs = _services.Dialogs,
            IsUnderAnother = Selectable.IsUnderAnother,
        };
    }

    /// <summary>The keys of the window, for what the thread's view does with them.</summary>
    internal IKeyboardService Keyboard => _services.Keyboard;

    internal TimeProvider Time => _services.Time;

    public ComposerViewModel Composer { get; }

    public EventLogViewModel EventLog { get; }

    /// <summary>The terminal drawer (feature 0044).</summary>
    public TerminalViewModel Terminal { get; }

    /// <summary>The transcript and the composer show: neither Stages, the whole window's Changes nor a maximised drawer has their place (feature 0044, AC-3; feature 0050, AC-6).</summary>
    public bool ShowsThread => IsConversationShown && !IsWholeWindow && !(Terminal.IsOpen && Terminal.IsMaximised);

    /// <summary>The drawer shows: it is open, and Stages hasn't the thread's place.</summary>
    public bool ShowsTerminal => IsConversationShown && !IsWholeWindow && Terminal.IsOpen;

    /// <summary>The workflow strip under the header (feature 0018, section 2); not drawn on a thread that runs no workflow.</summary>
    public WorkflowStripViewModel Strip { get; }

    /// <summary>The Stages view (feature 0018, section 3), in place of the thread's middle and right panes while open.</summary>
    public StagesViewModel Stages { get; }

    /// <summary>Stages shows in place of the transcript, the composer and the right-hand panel (DQ-188).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsConversationShown), nameof(ShowsThread), nameof(ShowsTerminal))]
    public partial bool IsStagesOpen { get; private set; }

    /// <summary>The transcript and the composer show: Stages is not open.</summary>
    public bool IsConversationShown => !IsStagesOpen;

    /// <summary>The Changes panel's content. It asks for nothing until the panel is open and this thread is shown.</summary>
    public ChangesViewModel Changes { get; }

    public ChangesPanelState ChangesPanel { get; }

    /// <summary>How wide the user made the panel (feature 0050, AC-5).</summary>
    public PanelSize PanelSize { get; }

    /// <summary>The diff fills the window beside the rail (feature 0050, AC-6; DQ-541): the thread's header, its strip, the conversation and the drawer make room.</summary>
    public bool IsWholeWindow => ChangesPanel.IsWhole && ShowsChangesList && !IsStagesOpen;

    public bool ShowsHeader => !IsWholeWindow;

    /// <summary>The close button of the panel over the thread (DQ-91); the whole window has its own way back.</summary>
    public bool ShowsPanelClose => PanelOverlays && !IsWholeWindow;

    public bool ShowsStrip => Strip.IsShown && !IsWholeWindow;

    /// <summary>The whole window's Commit: there while the thread offers one, as the header's.</summary>
    public bool OffersCommitInWhole => IsWholeWindow && Commit.IsOffered;

    /// <summary>The key, on the button's tooltip.</summary>
    public string WholeWindowKeys { get; }

    public string WholeWindowName => IsWholeWindow ? ChangesSentences.BackToThread : ChangesSentences.WholeWindow;

    /// <summary>What the bar under the whole window's header says of the card that waits; null while none does. It is never answered from there (AC-6a).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasWaitingRequest))]
    public partial WaitingRequest? WaitingRequest { get; private set; }

    public bool HasWaitingRequest => WaitingRequest is not null;

    /// <summary>
    /// The Commit panel (feature 0020; WsDone): while it offers something, the panel's Changes view shows it in place of the diff,
    /// until View the whole diff asks for the diff; the header's button then says Commit.
    /// </summary>
    public CommitViewModel Commit { get; }

    // View the whole diff was chosen: the Changes view shows the diff until the header's Commit is pressed again.
    private bool _wholeDiff;

    private bool _inView = true;

    // Feature 0035, AC-1: the thread is held at a workflow's publish step, as its header last said.
    private bool _heldAtPublish;

    /// <summary>The last read of the thread's commit state the header started; completed when none was started. For tests to await.</summary>
    internal Task CommitRead { get; private set; } = Task.CompletedTask;

    /// <summary>The panel is open on Changes and shows the Commit panel there (WsDone).</summary>
    public bool ShowsCommit => IsChangesOpen && Commit.IsOffered && !_wholeDiff;

    /// <summary>The panel is open on Changes and shows the diff.</summary>
    public bool ShowsChangesList => IsChangesOpen && !ShowsCommit;

    /// <summary>The right-hand panel is open, on either view (DQ-16).</summary>
    public bool IsPanelOpen => ChangesPanel.IsOpen;

    /// <summary>The panel is open on Changes: the Changes button's border is the accent.</summary>
    public bool IsChangesOpen => ChangesPanel.IsOpen && ChangesPanel.View == ThreadPanelView.Changes;

    /// <summary>The panel is open on Events (the switch at its top, Ctrl+Shift+E, or Events in the ⋯ menu).</summary>
    public bool IsEventsOpen => ChangesPanel.IsOpen && ChangesPanel.View == ThreadPanelView.Events;

    /// <summary>The segmented control's state: which view the panel shows (selected even while it is closed).</summary>
    public bool IsChangesView => ChangesPanel.View == ThreadPanelView.Changes;

    public bool IsEventsView => ChangesPanel.View == ThreadPanelView.Events;

    /// <summary>The segmented control's two names (frame ThreadSingle).</summary>
    public string ChangesViewText { get; } = ChangesSentences.Title;

    public string EventsViewText { get; } = "Events";

    /// <summary>
    /// The two buttons' accessible names: apart from the header's Changes button, and saying which is pressed, as the
    /// scope group's do (section 10.4).
    /// </summary>
    public string ChangesViewName => ChangesSentences.ScopeName($"{ChangesViewText} view", IsChangesView);

    public string EventsViewName => ChangesSentences.ScopeName($"{EventsViewText} view", IsEventsView);

    /// <summary>
    /// The ⋯ button's menu (DQ-23, DQ-89; Details, Dialogs): Events at every width, then a line and Delete thread…. Terminal
    /// goes first in it once it leaves the row (a later slice's). DQ-23's extras are for later.
    /// </summary>
    [ObservableProperty]
    public partial IReadOnlyList<PopupMenuItem> MoreMenu { get; private set; }

    /// <summary>How far the header has given way (DQ-80). The view sets it from the widths it measures.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsFullChip), nameof(ShowsCompactChip), nameof(ShowsActivityText), nameof(ShowsChangesText), nameof(ShowsChangesIcon), nameof(ShowsTerminalButton))]
    public partial HeaderFit HeaderFit { get; set; }

    /// <summary>The location chip in full, or as its icon once the title is cut to 120 (DQ-80).</summary>
    public bool ShowsFullChip => HeaderFit < HeaderFit.Compact;

    public bool ShowsCompactChip => !ShowsFullChip;

    /// <summary>"Working" beside its dot, or the dot alone (DQ-80).</summary>
    public bool ShowsActivityText => HeaderFit < HeaderFit.Compact;

    /// <summary>Changes as its word, or as the panel icon at the last step (DQ-80).</summary>
    public bool ShowsChangesText => HeaderFit < HeaderFit.ChangesIcon;

    public bool ShowsChangesIcon => !ShowsChangesText;

    /// <summary>Terminal in the row, or first in the ⋯ menu once the header has given way (DQ-80).</summary>
    public bool ShowsTerminalButton => HeaderFit < HeaderFit.Compact;

    partial void OnHeaderFitChanged(HeaderFit oldValue, HeaderFit newValue)
    {
        if (oldValue < HeaderFit.Compact != newValue < HeaderFit.Compact)
        {
            MoreMenu = BuildMoreMenu();
        }
    }

    /// <summary>The ⋯ menu is open: Escape or a click outside it closes it.</summary>
    [ObservableProperty]
    public partial bool IsMoreMenuOpen { get; private set; }

    /// <summary>"Changes", or "Commit" while the thread offers a commit (WsDone's header; DQ-210).</summary>
    public string ChangesButtonText => Commit.IsOffered ? CommitSentences.Title : ChangesSentences.ChangesButton;

    /// <summary>
    /// The key is in the tooltip, not on the button (DQ-80), as its second part (DQ-92): "Ctrl Shift D", or "⌘D" on
    /// macOS. The tooltip's name is <see cref="ChangesButtonName"/>, so the warn form says "Changes. Some weren't recorded.".
    /// </summary>
    public string ChangesKeys { get; }

    /// <summary>
    /// Some changes weren't recorded: the Changes button carries the warn dot, open or closed, and its name says so, until
    /// a later turn is recorded (DQ-72; O-11, AC-7).
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ChangesButtonName))]
    public partial bool ChangesNotRecorded { get; private set; }

    public string ChangesButtonName => Commit.IsOffered ? CommitSentences.Title
        : ChangesNotRecorded ? ChangesSentences.ChangesButtonNotRecorded : ChangesSentences.ChangesButton;

    public IRelayCommand OpenProvidersCommand { get; }

    [ObservableProperty]
    public partial string Title { get; private set; } = string.Empty;

    /// <summary>"Scratchpad", or a project's name: the pill beside the title (PLACEHOLDER for a Scratchpad thread, design question DQ-28).</summary>
    [ObservableProperty]
    public partial string LocationLabel { get; private set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsActivityDot), nameof(IsQueued))]
    public partial ThreadState State { get; private set; }

    private bool _stoppedByUser;

    /// <summary>The header's word is no warning: the thread waits for a slot (DQ-264), or the user stopped it (DQ-433).</summary>
    [ObservableProperty]
    public partial bool IsActivityCalm { get; private set; }

    /// <summary>The thread waits for a free slot (feature 0037, AC-13).</summary>
    public bool IsQueued => State == ThreadState.Queued;

    /// <summary>
    /// The header's status while the thread works (ThreadSingle, DQ-17): "Thinking" until a reply's first text or tool
    /// call, then "Working"; that the user stopped it (DQ-433); at a publish stop, why the thread needs you (feature 0035, AC-1; DQ-243, provisional); empty in
    /// any other state.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasActivity), nameof(ShowsActivityDot))]
    public partial string ActivityText { get; private set; } = string.Empty;

    public bool HasActivity => ActivityText.Length > 0;

    /// <summary>The working dot: only while the thread works, as a compact header shows the dot alone (review of stream C, minor 7).</summary>
    public bool ShowsActivityDot => HasActivity && State == ThreadState.Working;

    /// <summary>Pause is drawn only while the engine says the thread can be paused (PLACEHOLDER for the other states, design question DQ-26).</summary>
    [ObservableProperty]
    public partial bool CanPause { get; private set; }

    /// <summary>The latest value the engine sent: true while older items can be paged in.</summary>
    [ObservableProperty]
    public partial bool HasOlder { get; private set; }

    /// <summary>
    /// The project's path, the home folder as <c>~</c>; empty for the Scratchpad. The header no longer draws it (DQ-80): it
    /// is in the chip's tooltip, and the composer's @ looks under it.
    /// </summary>
    [ObservableProperty]
    public partial string HeaderPath { get; private set; } = string.Empty;

    /// <summary>The header chip's text: a worktree's branch cut to 24, "my checkout", or the place's name (section 9.3; DQ-80).</summary>
    [ObservableProperty]
    public partial string LocationChipText { get; private set; } = string.Empty;

    /// <summary>"· worktree" after the branch, in the secondary ink (ThreadHeader); empty for any other place.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasLocationChipSuffix))]
    public partial string LocationChipSuffix { get; private set; } = string.Empty;

    public bool HasLocationChipSuffix => LocationChipSuffix.Length > 0;

    /// <summary>The chip's tooltip: the whole branch and its base, then the folder's path (DQ-80).</summary>
    [ObservableProperty]
    public partial string LocationChipTooltip { get; private set; } = string.Empty;

    /// <summary>The chip as its icon (DQ-80): the branch, the folder for My checkout, the page for the Scratchpad.</summary>
    [ObservableProperty]
    public partial string LocationIcon { get; private set; } = IconPaths.ScratchpadThread;

    /// <summary>The header chip's accessible name, with a worktree's base (O-12).</summary>
    [ObservableProperty]
    public partial string LocationChipName { get; private set; } = string.Empty;

    /// <summary>The branch icon is drawn in a worktree thread's chip only.</summary>
    [ObservableProperty]
    public partial bool ShowsBranchIcon { get; private set; }

    /// <summary>The folder icon is drawn in a My checkout thread's chip (DQ-63).</summary>
    [ObservableProperty]
    public partial bool ShowsFolderIcon { get; private set; }

    /// <summary>The thread is shown: it follows the engine, listens for the Changes chord, and opens its panel if the window's is open.</summary>
    public void Activate()
    {
        _subscription ??= Subscription.Start(token => _services.Threads.ObserveAsync(Id, PageSize, token), _services.Ui, Apply);
        _stagesSubscription ??= Subscription.Start(token => _services.Stages.ObserveStagesAsync(Id, token), _services.Ui, ApplyStages);
        Terminal.Shells.Activate();
        if (_isShown)
        {
            return;
        }

        _isShown = true;
        _changesKey = _services.Keyboard.Register(ChangesChord, () =>
        {
            Toggle(ThreadPanelView.Changes, PanelFocusReturn.WhereItWas);
            return true;
        });
        _eventsKey = _services.Keyboard.Register(EventsChord, () =>
        {
            Toggle(ThreadPanelView.Events, PanelFocusReturn.WhereItWas);
            return true;
        });
        _terminalKey = _services.Keyboard.Register(TerminalChord, () =>
        {
            if (!_inView)
            {
                return false;
            }

            if (_services.Dialogs.Current is null)
            {
                ToggleTerminal();
            }

            return true;
        });
        _shellKey = _services.Keyboard.Register(ShellChord, () =>
        {
            if (!Terminal.Shells.IsSupported || !_inView)
            {
                return false;
            }

            // Held since it brought the user out of the shell: it doesn't take them back. While a dialog is open, what is typed is the dialog's.
            if (!_services.Keyboard.IsRepeat && _services.Dialogs.Current is null)
            {
                ShowThreadForTerminal();
                Terminal.EnterShell();
            }

            return true;
        });
        _stagesKey = _services.Keyboard.Register(StagesChord, () =>
        {
            if (!Strip.IsShown)
            {
                return false;
            }

            if (IsStagesOpen)
            {
                LeaveStages();
            }
            else
            {
                OpenStages(null, StagesFocus.List);
            }

            return true;
        });
        _wholeKey = _services.Keyboard.Register(WholeWindowChord, () =>
        {
            if (!_inView)
            {
                return false;
            }

            // Held, it is one press: the view would go back and forth. A dialog is answered first; a menu goes, as what it lies on does.
            if (!_services.Keyboard.IsRepeat && _services.Dialogs.Current is null)
            {
                SetMoreMenu(false);
                Composer.CloseAllowanceListCommand.Execute(null);
                TextMenu.Close(givesKeysBack: false);
                ToggleWholeWindow();
            }

            return true;
        });
        ChangesPanel.PropertyChanged += OnChangesPanelChanged;
        FollowChangesPanel();
    }

    /// <summary>The thread's strip and Stages, whole, each time its workflow events change. A thread that runs none has neither.</summary>
    public void ApplyStages(StagesView view)
    {
        ArgumentNullException.ThrowIfNull(view);
        bool changed = !Strip.HasArrived || Strip.IsShown != view.IsWorkflow;
        Stages.Apply(view);
        Strip.Apply(view);
        OnPropertyChanged(nameof(ShowsStrip));
        // The view carries the report's path in Saffron's store, for the file view; saving names only the file (infosec, M-1).
        Commit.ReportName = view.ReportPath is { } report ? System.IO.Path.GetFileName(report) : null;
        if (changed)
        {
            MoreMenu = BuildMoreMenu();
        }

        if (!view.IsWorkflow && IsStagesOpen)
        {
            ShowConversation();
        }
    }

    /// <summary>
    /// Opens Stages in place of the conversation (AC-5) at <paramref name="key"/>, or at the step the workflow is at when
    /// it is null. A thread that runs no workflow has no Stages. Escape goes back while it shows.
    /// </summary>
    public void OpenStages(string? key) => OpenStages(key, focus: null);

    /// <summary>
    /// Where focus goes as Stages opens or closes by the keyboard or the menu: into the list, or back to the composer.
    /// A pill or the switch is clicked where it is, and focus stays there.
    /// </summary>
    public event Action<StagesFocus>? StagesFocusMoves;

    private void OpenStages(string? key, StagesFocus? focus)
    {
        if (!Strip.IsShown)
        {
            return;
        }

        SetMoreMenu(false);
        ChangesPanel.IsWhole = false;
        IsStagesOpen = true;
        Strip.IsStagesOpen = true;
        FollowCommitShown();
        Stages.Show(key);
        _stagesEscape ??= _services.Keyboard.Register(EscapeChord, () =>
        {
            if (!IsStagesOpen)
            {
                return false;
            }

            LeaveStages();
            return true;
        });
        if (focus is { } moved)
        {
            StagesFocusMoves?.Invoke(moved);
        }
    }

    // Escape or the chord: back to the conversation, and focus to the composer.
    private void LeaveStages()
    {
        ShowConversation();
        StagesFocusMoves?.Invoke(StagesFocus.Composer);
    }

    /// <summary>Back to the thread's conversation, with its scroll as it was (AC-5).</summary>
    public void ShowConversation()
    {
        IsStagesOpen = false;
        Strip.IsStagesOpen = false;
        FollowCommitShown();
        Stages.Hide();
        _stagesEscape?.Dispose();
        _stagesEscape = null;
    }

    /// <summary>Applies one batch, in order. A delta of a kind this build does not know is ignored.</summary>
    public void Apply(ThreadDeltaBatch batch)
    {
        Selection.BeginChange();
        try
        {
            ApplyDeltas(batch);
        }
        finally
        {
            Selection.EndChange();
        }
    }

    private void ApplyDeltas(ThreadDeltaBatch batch)
    {
        foreach (ThreadDelta delta in batch.Deltas)
        {
            switch (delta)
            {
                case ThreadReset reset:
                    ApplyHeader(reset.Snapshot.Header);
                    Composer.Apply(reset.Snapshot.Composer);
                    _card = null;
                    _approval = null;
                    _question = null;
                    _revealedApproval = null;
                    _revealedQuestion = null;
                    _newestStep = null;
                    Rows.Reset(reset.Snapshot.Items.SelectMany(RowsFor));
                    Terminal.Reset(reset.Snapshot.Items);
                    ShowCard(reset.Snapshot.Failure);
                    ShowApproval(reset.Snapshot.Approval);
                    ShowQuestion(reset.Snapshot.Gate is { } gate ? GateRow(gate)
                        : reset.Snapshot.Rounds is { } rounds ? RoundsRow(rounds) : null);
                    _oldestLoadedSeq = reset.Snapshot.OldestLoadedSeq;
                    HasOlder = reset.Snapshot.HasOlder;
                    ChangesNotRecorded = reset.Snapshot.ChangesNotRecorded;
                    break;
                case ChangesRecordingChanged recording:
                    ChangesNotRecorded = recording.NotRecorded;
                    break;
                case HeaderChanged changed:
                    ApplyHeader(changed.Header);
                    break;
                case ComposerChanged changed:
                    Composer.Apply(changed.Composer);
                    break;
                case PullRequestChanged changed:
                    // Feature 0036 (AC-10, AC-11): the checks and the merge watch reach the Commit panel without another read.
                    Commit.ShowPullRequest(changed.PullRequest);
                    break;
                case ItemsAppended appended:
                    // The cards are always the last rows: items that arrive while one shows go above it.
                    Rows.InsertRange(Rows.Count - CardRows, [.. appended.Items.SelectMany(RowsFor)]);
                    foreach (ThreadItem item in appended.Items)
                    {
                        Terminal.Take(item);
                    }

                    break;
                case ItemReplaced replaced:
                    Replace(replaced.Item);
                    Terminal.Take(replaced.Item);
                    break;
                case ToolOutputChanged output:
                    ShowLiveOutput(output);
                    Terminal.ShowLive(output);
                    break;
                case BlockOpened opened:
                    OpenBlock(opened);
                    break;
                case TailTextAppended tail:
                    if (FindBlock(tail.Seq, tail.BlockIndex) is (int index, AgentBlockRow row) && !row.IsClosed)
                    {
                        row.Append(tail.Text);
                        Rows.Invalidate(index);
                    }

                    break;
                case BlockClosed closed:
                    if (FindBlock(closed.Seq, closed.BlockIndex) is not (int closedIndex, AgentBlockRow closedRow))
                    {
                        break;
                    }

                    if (closedRow.IsClosed)
                    {
                        break;
                    }

                    AgentBlockRow? before = closedIndex > 0 ? BlockBefore(closedIndex, closed.Seq) : null;
                    AgentBlockRow other = new(closed.Seq, closed.BlockIndex, closed.Block) { CopyTable = CopyTable, OpenLink = _openLink };
                    if (!TranscriptRowTemplate.Instance.KeyOf(other).Equals(TranscriptRowTemplate.Instance.KeyOf(closedRow)))
                    {
                        // It turned out to be another kind (a paragraph that was a table's header), or a heading drawn larger than
                        // it streamed: a row's view is made for one, so the row is replaced.
                        Follow(before, other, closed.Block);
                        Rows.Replace(closedIndex, other);
                        if (closedIndex + 1 < Rows.Count && Rows[closedIndex + 1] is WritingRow dots)
                        {
                            dots.GapAbove = TranscriptRowTemplate.GapUnder(closed.Block.Kind);
                        }
                    }
                    else
                    {
                        Follow(before, closedRow, closed.Block);
                        closedRow.Close(closed.Block);
                        Rows.Invalidate(closedIndex);
                    }

                    break;
                case MessageClosed closed:
                    RemoveWritingRow(closed.Seq);
                    if (closed.WasInterrupted)
                    {
                        Rows.InsertRange(IndexAfter(closed.Seq), [new InterruptedRow(closed.Seq)]);
                    }

                    break;
                case FailureChanged changed:
                    ShowCard(changed.Card);
                    break;
                case ApprovalChanged changed:
                    ShowApproval(changed.Card);
                    break;
                case RoundsCardChanged changed:
                    if (changed.Card is not null || _question is RoundsCardRow)
                    {
                        ShowQuestion(changed.Card is null ? null : RoundsRow(changed.Card));
                    }

                    break;
                case GateCardChanged changed:
                    if (changed.Card is not null || _question is GateCardRow)
                    {
                        ShowQuestion(changed.Card is null ? null : GateRow(changed.Card));
                    }

                    break;
                case ThreadRemoved:
                    Removed?.Invoke();
                    break;
                default:
                    break;
            }
        }

        FoldRounds();
        ShowActivity();
        MarkRunningStep();
    }

    /// <summary>
    /// Feature 0016, section 4 (WsRounds): once a loop's round 2 or later has begun, its earlier rounds fold into one row
    /// ("Rounds 1 and 2") above the newest round. A fold already there takes the rounds that ended since, and older rows
    /// paged in above it (re-review of stream B, R1); an open fold keeps showing its rows. A loop run whose rounds are
    /// behind a step outside the loop is left as it is.
    /// </summary>
    private void FoldRounds()
    {
        int newest = Rows.LastIndexOf(row => row is StepHeaderRow { Round: >= 2 });
        if (newest < 0)
        {
            return;
        }

        int round = ((StepHeaderRow)Rows[newest]).Round!.Value;
        string? loop = ((StepHeaderRow)Rows[newest]).Loop;
        int first = newest;
        for (int index = newest - 1; index >= 0; index--)
        {
            // Review of streams A and B, Minor 1: a header of another loop with the same round number is not this round's,
            // but a loop inside this one, run in this round, is (and so is a fold of that inner loop's earlier rounds).
            StepHeaderRow? step = Rows[index] switch
            {
                StepHeaderRow header => header,
                RoundsFoldRow inner => inner.Folded.OfType<StepHeaderRow>().FirstOrDefault(),
                _ => null,
            };
            if (step is null && Rows[index] is not RoundsFoldRow)
            {
                continue;
            }

            if (step is null || RoundIn(step, loop) != round)
            {
                break;
            }

            if (Rows[index] is RoundsFoldRow dissolved)
            {
                // Re-review of streams A and B, decided: one fold per loop, as WsRounds draws. An inner loop's fold inside
                // this round goes back to its rows, as a thread loaded now draws it; an open one's rows already show.
                Rows.RemoveRange(index, 1);
                if (!dissolved.IsExpanded)
                {
                    Rows.InsertRange(index, [.. dissolved.Folded]);
                }
            }

            first = index;
        }

        (int start, int foldIndex) = EarlierRoundsStart(first, round, loop);
        if (start < 0)
        {
            return;
        }

        RoundsFoldRow? fold = foldIndex < 0 ? null : (RoundsFoldRow)Rows[foldIndex];
        int aboveEnd = fold is null ? start : foldIndex;
        int afterStart = fold is null ? start : foldIndex + 1 + (fold.IsExpanded ? fold.Folded.Count : 0);
        List<TranscriptRow> above = [.. Rows.Rows.Skip(start).Take(aboveEnd - start)];
        List<TranscriptRow> after = [.. Rows.Rows.Skip(afterStart).Take(first - afterStart)];
        if (above.Count == 0 && after.Count == 0)
        {
            return;
        }

        if (fold is null || above.Count > 0)
        {
            // A fold sorts where its first row did, so rows paged in above it make a new one, open or closed as it was.
            RoundsFoldRow made = new([.. above, .. fold?.Folded ?? [], .. after], round - 1, ToggleFold) { IsExpanded = fold?.IsExpanded ?? false };
            fold = made;
        }
        else
        {
            fold.Folded.AddRange(after);
            fold.LastRound = round - 1;
        }

        Rows.RemoveRange(start, first - start);
        Rows.InsertRange(start, fold.IsExpanded ? [fold, .. fold.Folded] : [fold]);
    }

    /// <summary>
    /// Where the earlier rounds of the loop run whose round <paramref name="round"/> starts at <paramref name="first"/>
    /// begin, and the fold already made for them (or -1): round 1's first step, the fold, or the first row shown when older
    /// rows are not loaded yet and no round-1 step is shown; -1 when there is nothing to fold. Going back, a header outside a
    /// loop, of another run of a loop (<paramref name="loop"/>, third review item 3), of a round not before
    /// <paramref name="round"/>, or of a round higher than the header after it, belongs to something else and ends the run. A
    /// header of a loop inside the run counts as a step of the outer round it ran in (<see cref="RoundIn"/>).
    /// </summary>
    private (int Start, int Fold) EarlierRoundsStart(int first, int round, string? loop)
    {
        int start = -1;
        int foldIndex = -1;
        int after = round;
        for (int index = first - 1; index >= 0; index--)
        {
            switch (Rows[index])
            {
                case RoundsFoldRow:
                    foldIndex = foldIndex < 0 ? index : foldIndex;
                    start = index;
                    continue;
                case StepHeaderRow step when RoundIn(step, loop) is not int earlier || earlier >= round || earlier > after:
                    return (start, foldIndex);
                case StepHeaderRow step:
                    after = RoundIn(step, loop)!.Value;
                    start = after == 1 ? index : start;
                    break;
                default:
                    break;
            }
        }

        // Re-review of stream B, R1: the walk reached the first row shown without leaving the loop or finding round 1's
        // first step, and older rows are not loaded: round 1 began above the window, so the run starts at its top. Third
        // review, item 1: a round-1 step that is shown starts it, so rows of a step before the loop are never folded.
        return (start >= 0 ? start : HasOlder && first > 0 ? 0 : -1, foldIndex);
    }

    /// <summary>
    /// The round of the run of <paramref name="loop"/> that <paramref name="step"/> ran in: its own round when it is a step
    /// of that run, the round taken from its loop name when it is a step of a loop inside that run (the engine names an
    /// inner loop's run <c>&lt;loop&gt;r&lt;round&gt;.…</c>; review of streams A and B, Minor 1), and null otherwise.
    /// </summary>
    private static int? RoundIn(StepHeaderRow step, string? loop)
    {
        if (string.Equals(step.Loop, loop, StringComparison.Ordinal))
        {
            return step.Round;
        }

        string prefix = loop + "r";
        if (loop is null || step.Loop is not string inner || !inner.StartsWith(prefix, StringComparison.Ordinal))
        {
            return null;
        }

        int dot = inner.IndexOf('.', prefix.Length);
        return dot > prefix.Length
            && int.TryParse(inner.AsSpan(prefix.Length, dot - prefix.Length), NumberStyles.None, CultureInfo.InvariantCulture, out int round)
            ? round
            : null;
    }

    /// <summary>Opens a fold of earlier rounds, its rows shown under it as they were, or folds them again.</summary>
    private void ToggleFold(RoundsFoldRow fold)
    {
        int index = Rows.LastIndexOf(row => ReferenceEquals(row, fold));
        if (index < 0)
        {
            return;
        }

        if (fold.IsExpanded)
        {
            // What is selected in them goes with them.
            Rows.RemoveRange(index + 1, fold.Folded.Count);
        }
        else
        {
            Rows.InsertRange(index + 1, [.. fold.Folded]);
        }

        fold.IsExpanded = !fold.IsExpanded;
        Rows.Invalidate(index);
    }

    /// <summary>The newest step's header so far: only it can be the running step (feature 0013, section 6).</summary>
    private StepHeaderRow? _newestStep;

    /// <summary>Keeps <paramref name="row"/> as the newest step's header when it is newer than the one kept; the older one stops running.</summary>
    private StepHeaderRow NewestStep(StepHeaderRow row)
    {
        if (_newestStep is null || row.Seq > _newestStep.Seq)
        {
            if (_newestStep is not null)
            {
                _newestStep.IsRunning = false;
            }

            _newestStep = row;
        }

        return row;
    }

    /// <summary>The newest step's header shows Working while the thread works; a step with no outcome otherwise shows nothing.</summary>
    private void MarkRunningStep()
    {
        if (_newestStep is not null)
        {
            _newestStep.IsRunning = State == ThreadState.Working;
        }
    }

    /// <summary>Thinking until the reply since the user's last message has text or a tool call, then Working (DQ-17).</summary>
    private void ShowActivity()
    {
        if (State != ThreadState.Working)
        {
            ActivityText = State switch
            {
                ThreadState.NeedsYou when _heldAtPublish => CommitSentences.HeldPublish,
                ThreadState.Queued => RunSentences.Queued,
                ThreadState.Stopped when _stoppedByUser => RunSentences.StoppedByYou,
                _ => string.Empty,
            };
            return;
        }

        string text = RunSentences.Thinking;
        for (int index = Rows.Count - 1; index >= 0; index--)
        {
            TranscriptRow row = Rows[index];
            if (row is UserMessageRow or RetriedRow)
            {
                break;
            }

            if (row is AgentBlockRow or ToolCallRow)
            {
                text = RunSentences.Working;
                break;
            }
        }

        ActivityText = text;
    }

    /// <summary>Asks the engine to stop the running turn. The Stopped state arrives as a batch.</summary>
    [RelayCommand]
    public Task PauseAsync() => Task.Run(() => _services.Threads.PauseAsync(Id, CancellationToken.None));

    /// <summary>Retry: continues the failed run with no note (feature 0002, section 5.3). What it causes arrives as a batch.</summary>
    public Task RetryFromCardAsync() => RetryAsync(note: null, Composer.AttachmentsToSend);

    /// <summary>Stop the thread: Failed to Stopped; the card goes and the error row stays. What it causes arrives as a batch.</summary>
    public Task StopThreadAsync() => Task.Run(() => _services.Threads.StopAsync(Id, CancellationToken.None));

    /// <summary>The Changes button: opens the panel on Changes, switches an open panel to it, or closes it (O-12, DQ-16).</summary>
    [RelayCommand]
    private void ToggleChanges()
    {
        // While the diff is shown in the commit's place, the header's Commit goes back to the Commit panel (DQ-210).
        if (_wholeDiff && Commit.IsOffered && IsChangesOpen && !IsStagesOpen)
        {
            _wholeDiff = false;
            FollowChangesPanel();
            Commit.AllowDrafts();
            return;
        }

        _wholeDiff = false;
        Toggle(ThreadPanelView.Changes, PanelFocusReturn.ChangesButton);

        // Last, so that closing the panel asks for no draft (feature 0037, AC-15).
        Commit.AllowDrafts();
    }

    /// <summary>View the whole diff, in the Commit panel's header: the Changes view shows the diff.</summary>
    private void ShowWholeDiff()
    {
        _wholeDiff = true;
        FollowChangesPanel();
    }

    private void OnCommitOfferChanged()
    {
        OnPropertyChanged(nameof(ChangesButtonText));
        OnPropertyChanged(nameof(ChangesButtonName));
        OnPropertyChanged(nameof(OffersCommitInWhole));
        FollowChangesPanel();
        HeaderTextChanged?.Invoke();
    }

    /// <summary>
    /// The thread was seen to reach Done or a publish stop, and its commit has been read since: the panel opens on what there is to commit or
    /// publish (AC-3). Decided once, from what was read: the offer may have been there already, for a report, and then says nothing of what
    /// the end added (feature 0049, AC-15).
    /// </summary>
    private void OpenCommitIfAny()
    {
        if (!Commit.HasChanges && !Commit.IsPublishStop)
        {
            return;
        }

        // The user is reading the whole diff: its header offers Commit, and it stays (AC-6).
        _wholeDiff = IsWholeWindow;
        if (_isShown && !IsWholeWindow && !(HasRequestToSee && PanelOverlays))
        {
            Open(ThreadPanelView.Changes, PanelFocusReturn.ChangesButton);
        }

        FollowChangesPanel();
    }

    /// <summary>The header's button changed its words: the view measures it again.</summary>
    public event Action? HeaderTextChanged;

    /// <summary>The Events chord's toggle: the same for the Events view (DQ-16, DQ-80).</summary>
    [RelayCommand]
    private void ToggleEvents() => Toggle(ThreadPanelView.Events, PanelFocusReturn.WhereItWas);

    /// <summary>
    /// Where focus goes when the panel closes from inside it (DQ-114): the control that opened it, the Changes button or
    /// ⋯ (Events is in its menu at every width); or, when its shortcut opened it, where focus was then. Set as it opens.
    /// </summary>
    public PanelFocusReturn PanelFocusTarget { get; private set; } = PanelFocusReturn.WhereItWas;

    /// <summary>
    /// The panel is closing from inside it, by its close button or Escape: the view moves focus to the target (DQ-114).
    /// Raised while the panel is still open, so the view's other path, for a close with focus inside (the chord's), finds
    /// focus already out and does not move it again (stream B review, finding 5).
    /// </summary>
    public event Action<PanelFocusReturn>? PanelFocusReturns;

    /// <summary>
    /// The right-hand panel lies over the thread, in a window under 1180 wide (DQ-71, DQ-91): it has a close button, and
    /// Escape inside it closes it. The view sets it from the window's width.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsPanelClose))]
    public partial bool PanelOverlays { get; set; }

    partial void OnPanelOverlaysChanged(bool value) => _ = CloseOverlayOverRequest();

    /// <summary>
    /// The panel over the thread would hide the right of a waiting card that allows something (infosec review of the third round, M-1). While a request waits in the shown thread it closes, and the screen
    /// reader is told; opening it over the thread then closes it again with the same sentence. It never reopens by
    /// itself. The docked panel hides nothing and is left open.
    /// </summary>
    private bool CloseOverlayOverRequest()
    {
        // AC-6b: the whole window has a bar for the request instead.
        if (!_isShown || !HasRequestToSee || !PanelOverlays || !ChangesPanel.IsOpen || IsWholeWindow)
        {
            return false;
        }

        string view = ChangesPanel.View == ThreadPanelView.Events ? EventsViewText : ChangesViewText;
        ChangesPanel.IsOpen = false;
        Announced?.Invoke(RunSentences.PanelClosedForRequest(view));
        return true;
    }

    /// <summary>A card waits that asks to allow something: an approval, or the question about a project's commands. A sign-off is not: the changes are read for it.</summary>
    private bool HasRequestToSee => _approval is not null || _question is GateCardRow { Card.Kind: GateCardKind.ProjectCommands };

    /// <summary>The close button of the panel over the thread (DQ-91; Details). Focus goes back as DQ-114 says.</summary>
    [RelayCommand]
    private void ClosePanel()
    {
        PanelFocusReturns?.Invoke(PanelFocusTarget);
        ChangesPanel.IsOpen = false;
    }

    /// <summary>
    /// Escape with focus in the panel: the whole window goes back first (feature 0050, AC-6); the panel over the thread closes (DQ-91) and focus goes back as DQ-114 says. The
    /// docked panel stays open, and focus goes back to the composer (feature 0005, section 10.4). True when it closed.
    /// </summary>
    public bool LeavePanel()
    {
        if (IsWholeWindow)
        {
            LeaveWhole();
            return true;
        }

        if (!PanelOverlays)
        {
            return false;
        }

        PanelFocusReturns?.Invoke(PanelFocusTarget);
        ChangesPanel.IsOpen = false;
        return true;
    }

    // The Commit panel stood where the whole diff now is: it is there again when that goes back.
    private bool _wholeOverCommit;

    // Between the parts of one change of the panel's state.
    private bool _settingPanel;
    private bool _wasWhole;

    // The request the bar last said; each is said once.
    private WaitingRequest? _said;

    /// <summary>The whole window opened (true) or went back (false): the view moves focus in, or back where it was.</summary>
    public event Action<bool>? WholeWindowChanged;

    /// <summary>The button at the end of the panel's header and its key: the diff fills the window beside the rail, or goes back beside the thread, with its file and its place (AC-6).</summary>
    [RelayCommand]
    private void ToggleWholeWindow()
    {
        if (IsWholeWindow)
        {
            LeaveWhole();
            return;
        }

        if (IsStagesOpen)
        {
            ShowConversation();
        }

        _wholeOverCommit = ShowsCommit;
        if (!ChangesPanel.IsOpen)
        {
            PanelFocusTarget = PanelFocusReturn.WhereItWas;
        }

        SetPanel(() =>
        {
            _wholeDiff = true;
            ChangesPanel.View = ThreadPanelView.Changes;
            ChangesPanel.IsWhole = true;
            ChangesPanel.IsOpen = true;
        });
    }

    private void LeaveWhole() => SetPanel(() =>
    {
        _wholeDiff = !_wholeOverCommit;
        ChangesPanel.IsWhole = false;
    });

    /// <summary>The whole window's Commit: back beside the thread, on the Commit panel.</summary>
    [RelayCommand]
    private void CommitFromWhole()
    {
        SetPanel(() =>
        {
            _wholeDiff = false;
            ChangesPanel.IsWhole = false;
        });
        Commit.AllowDrafts();
    }

    /// <summary>
    /// "Show it" on the bar: back to the thread, with the waiting card in view. It answers nothing, and what was pressed here is never a press on the card: its guard starts
    /// again now, and again once it is painted there (AC-6a).
    /// </summary>
    /// <param name="byKey">The keyboard goes to the card, which answers nothing by itself.</param>
    public void ShowRequest(bool byKey = false)
    {
        if (!IsWholeWindow || !HasWaitingRequest)
        {
            return;
        }

        SetPanel(() =>
        {
            _wholeDiff = !_wholeOverCommit;
            ChangesPanel.IsWhole = false;

            // Over the thread it would lie on the card.
            ChangesPanel.IsOpen &= !PanelOverlays;
        });
        Terminal.ShowWaiting(byKey);
    }

    private void SetPanel(Action change)
    {
        _settingPanel = true;
        change();
        _settingPanel = false;
        FollowChangesPanel();
    }

    private void FollowWhole()
    {
        if (ChangesPanel.IsWhole && !IsWholeWindow)
        {
            // Another view, Stages or a closed panel: what filled the window is no longer shown.
            ChangesPanel.IsWhole = false;
        }

        OnPropertyChanged(nameof(OffersCommitInWhole));
        if (_wasWhole == IsWholeWindow)
        {
            return;
        }

        _wasWhole = IsWholeWindow;
        if (_wasWhole)
        {
            _wholeEscape ??= _services.Keyboard.Register(EscapeChord, LeavePanelByKey);
        }
        else
        {
            _wholeEscape?.Dispose();
            _wholeEscape = null;

            // The key or press that went back was made here, over whatever of the thread comes in its place.
            CardCameIntoView();
        }

        // First: what has the keyboard is still shown.
        WholeWindowChanged?.Invoke(_wasWhole);
        OnPropertyChanged(nameof(IsWholeWindow));
        OnPropertyChanged(nameof(WholeWindowName));
        OnPropertyChanged(nameof(ShowsHeader));
        OnPropertyChanged(nameof(ShowsPanelClose));
        OnPropertyChanged(nameof(ShowsStrip));
        OnPropertyChanged(nameof(ShowsThread));
        OnPropertyChanged(nameof(ShowsTerminal));
        SayRequest();
    }

    /// <summary>
    /// Whether a card that waits for an answer shows <paramref name="path"/> (feature 0050, AC-11a, 3). By the file's name alone: the card can say the path another way, and one file
    /// too many opened on its source is a press away from the other.
    /// </summary>
    internal bool IsOnWaitingCard(string path)
    {
        string name = path.TrimEnd('/').Split('/')[^1];
        IEnumerable<string> shown = [.. _approval is { } approval ? [ApprovalCardRow.ContentOf(approval.Card)] : Array.Empty<string>(), .. _question?.TextAt(double.PositiveInfinity).Parts.Select(static part => part.Text) ?? []];
        return name.Length > 0 && shown.Any(text => text.Contains(name, StringComparison.OrdinalIgnoreCase));
    }

    // Escape is first what lies over the changes', whichever came first.
    private bool LeavePanelByKey() => IsWholeWindow && _inView && !IsUnderAnother && LeavePanel();

    private bool IsUnderAnother => IsMoreMenuOpen || TextMenu.IsOpen || Composer?.IsAllowanceListOpen == true || _services.Dialogs.Current is not null;

    private void FollowRequest()
    {
        WaitingRequest = WaitingRequest.Of(_approval, _question);
        SayRequest();
    }

    private void SayRequest()
    {
        if (!IsWholeWindow || WaitingRequest is not { } request)
        {
            return;
        }

        if ((_said?.RequestSeq, _said?.IsApproval) != (request.RequestSeq, request.IsApproval))
        {
            _said = request;
            Announced?.Invoke(request.Said);
        }
    }

    /// <summary>The segmented control at the panel's top: switches the view, never closes the panel.</summary>
    [RelayCommand]
    private void ShowChangesView() => ChangesPanel.View = ThreadPanelView.Changes;

    [RelayCommand]
    private void ShowEventsView() => ChangesPanel.View = ThreadPanelView.Events;

    private void Toggle(ThreadPanelView view, PanelFocusReturn opener)
    {
        // The panel is hidden while Stages shows: asking for it goes back to the conversation with it open.
        if (!IsStagesOpen && ChangesPanel.IsOpen && ChangesPanel.View == view)
        {
            ChangesPanel.IsOpen = false;
            return;
        }

        Open(view, opener);
    }

    /// <summary>Opens the panel on <paramref name="view"/>, or switches it there; the control that opened a closed one is kept (DQ-114).</summary>
    private void Open(ThreadPanelView view, PanelFocusReturn opener)
    {
        if (IsStagesOpen)
        {
            ShowConversation();
        }

        if (!ChangesPanel.IsOpen)
        {
            PanelFocusTarget = opener;
        }

        ChangesPanel.View = view;
        ChangesPanel.IsOpen = true;
    }

    private void OnChangesPanelChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs args)
    {
        if (!_settingPanel)
        {
            FollowChangesPanel();
        }
    }

    private void FollowChangesPanel()
    {
        if (CloseOverlayOverRequest())
        {
            return;
        }

        OnPropertyChanged(nameof(IsPanelOpen));
        OnPropertyChanged(nameof(IsChangesOpen));
        OnPropertyChanged(nameof(IsEventsOpen));
        OnPropertyChanged(nameof(IsChangesView));
        OnPropertyChanged(nameof(IsEventsView));
        OnPropertyChanged(nameof(ChangesViewName));
        OnPropertyChanged(nameof(EventsViewName));
        OnPropertyChanged(nameof(ShowsCommit));
        OnPropertyChanged(nameof(ShowsChangesList));
        FollowWhole();
        FollowCommitShown();
        if (ShowsChangesList)
        {
            Changes.Open();
        }
        else
        {
            Changes.Close();
        }

        SayShellChanges();
        if (IsEventsOpen)
        {
            EventLog.Activate();
        }
    }

    /// <summary>
    /// The window shows the Workspace, and in it this thread, or another destination (on the UI thread): a thread that finishes while the
    /// user is elsewhere drafts nothing until they come back to it (feature 0049, AC-15).
    /// </summary>
    public void SetInView(bool inView)
    {
        _inView = inView;
        FollowCommitShown();
    }

    // Stages has the panel's place while it is open.
    private void FollowCommitShown() => Commit.SetShown(ShowsCommit && _inView && !IsStagesOpen, IsChangesOpen);

    // AC-21 of feature 0045: once for the thread, from when the list first shows after a shell was opened until it goes.
    private void SayShellChanges()
    {
        bool says = _saysShellChanges ? ShowsChangesList : ShowsChangesList && Terminal.Shells.EverOpened && !_memory.Shells.ChangesNoted;
        _saysShellChanges = says;
        _memory.Shells.ChangesNoted |= says;
        Changes.SayShellChanges(says);
    }

    private void OnShellsChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(ShellsViewModel.EverOpened))
        {
            SayShellChanges();
        }
        else if (args.PropertyName == nameof(ShellsViewModel.IsTakenOver))
        {
            SayTakenOver();
        }
    }

    private void OnChangesAnnounced(string sentence) => Announced?.Invoke(sentence);

    /// <summary>The ⋯ button: opens its menu, or closes it. Escape closes it while it is open.</summary>
    [RelayCommand]
    private void ToggleMoreMenu() => SetMoreMenu(!IsMoreMenuOpen);

    /// <summary>A click outside the open menu.</summary>
    [RelayCommand]
    private void CloseMoreMenu() => SetMoreMenu(false);

    private void SetMoreMenu(bool open)
    {
        IsMoreMenuOpen = open;
        if (!open)
        {
            _menuEscape?.Dispose();
            _menuEscape = null;
            return;
        }

        _menuEscape ??= _services.Keyboard.Register(EscapeChord, () =>
        {
            if (!IsMoreMenuOpen)
            {
                return false;
            }

            SetMoreMenu(false);
            return true;
        });
    }

    // Events with the list icon, so the header never draws the page icon twice (DQ-90), a line, then Delete thread…
    // (DQ-89). The same at every width until Terminal, a later slice's, can leave the row.
    private IReadOnlyList<PopupMenuItem> BuildMoreMenu() =>
    [
        .. ShowsTerminalButton ? Array.Empty<PopupMenuItem>() : [new PopupMenuItem(TerminalSentences.Terminal, _terminalFromMenu, IconPaths.Terminal, Terminal.Keys)],
        new PopupMenuItem(EventsViewText, _eventsFromMenu, IconPaths.List, _eventsKeyCap),
        .. Strip.IsShown ? [new PopupMenuItem(StageSentences.Stages, _stagesFromMenu, IconPaths.Stages, _stagesKeyCap)] : Array.Empty<PopupMenuItem>(),
        new PopupMenuItem(PlaceSentences.DeleteThreadItem, _deleteFromMenu, IconPaths.Trash, _deleteKeyCap, IsDanger: true, StartsGroup: true),
    ];

    // Opens the panel on Events, or switches it there; never closes it (DQ-89).
    private void EventsFromMenu()
    {
        SetMoreMenu(false);
        Open(ThreadPanelView.Events, PanelFocusReturn.MoreButton);
    }

    /// <summary>The header's Terminal, or its key. Asked for from Stages or the whole window, it goes back to the conversation with the drawer open.</summary>
    [RelayCommand]
    public void ToggleTerminal()
    {
        if (IsStagesOpen || IsWholeWindow)
        {
            ShowThreadForTerminal();
            Terminal.Open();
            return;
        }

        Terminal.Toggle();
    }

    private void TerminalFromMenu()
    {
        SetMoreMenu(false);
        ToggleTerminal();
    }

    // "open in terminal" on a command's row, or on one of a step's in Stages.
    private void OpenInTerminal(long seq, CommandRun run, bool canRunAgain)
    {
        ShowThreadForTerminal();
        Terminal.Open(seq, run, canRunAgain);
    }

    // The drawer is under the conversation: it never opens, and no shell gets the keyboard, where neither is shown.
    private void ShowThreadForTerminal()
    {
        if (IsStagesOpen)
        {
            ShowConversation();
        }

        if (IsWholeWindow)
        {
            LeaveWhole();
        }
    }

    // "Take over in the terminal" on the rounds card (feature 0045, AC-17): the drawer opens with a shell, and the card waits as it is.
    private void TakeOver()
    {
        ShowThreadForTerminal();
        _memory.TakenOverAt = _question?.RequestSeq;
        Terminal.TakeOver();
        SayTakenOver();
    }

    // The line under the card's buttons (DQ-411). The buttons move as it comes or goes, so a press on its way was for what was there.
    private void SayTakenOver()
    {
        if (_question is RoundsCardRow card)
        {
            string? line = !Terminal.Shells.IsTakenOver || _memory.TakenOverAt != card.RequestSeq ? null
                : Terminal.IsOpen ? ShellSentences.TakenOver : ShellSentences.TakenOverClosed;
            if (card.TakenOver != line)
            {
                card.TakenOver = line;
                card.Restart();
            }
        }
    }

    private bool Attach(MessageAttachment attachment)
    {
        bool taken = Composer.Attach(attachment);
        if (!taken)
        {
            Announced?.Invoke(Composer.AttachmentProblem);
        }

        return taken;
    }

    private void OnTerminalChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs args)
    {
        if (args.PropertyName is nameof(TerminalViewModel.IsOpen) or nameof(TerminalViewModel.IsMaximised))
        {
            OnPropertyChanged(nameof(ShowsTerminal));
            OnPropertyChanged(nameof(ShowsThread));
            SayTakenOver();

            // The drawer came or went, so the waiting card moved: a press on its way was meant for what was there.
            CardCameIntoView();
        }
    }

    // "Waiting for you" on a maximised drawer (AC-3): the card is the last row.
    private void RevealCard(bool byKey) => Rows.RevealEnd();

    /// <summary>When the window has painted: for bringing the waiting card into view.</summary>
    internal IPressTiming Frames => _services.Keyboard;

    /// <summary>The window's dialog: what it lies over is not seen.</summary>
    internal DialogPresenter Dialogs => _services.Dialogs;

    /// <summary>The waiting card has been painted in view, or is about to get the keyboard: a press made before that was meant for something else.</summary>
    internal void CardCameIntoView()
    {
        _approval?.Restart();
        _question?.Restart();
    }

    // Opens Stages at the step the workflow is at (DQ-188: "Stages" in ⋯ after Events).
    private void StagesFromMenu()
    {
        SetMoreMenu(false);
        OpenStages(null, StagesFocus.List);
    }

    // The transcript's rows for an item of an opened Stages row: tools and messages drawn as the thread draws them.
    private IEnumerable<TranscriptRow> DetailRowsFor(ThreadItem item) => item is StepHeaderItem step ? [new StepHeaderRow(step)] : RowsFor(item);

    private void DeleteFromMenu()
    {
        SetMoreMenu(false);
        _ = RequestDeleteAsync();
    }

    /// <summary>
    /// Deleting always asks first, in the window's dialog, what the engine says it must offer (DQ-23, DQ-50; feature
    /// 0004, section 4.5). Only the answer chosen there deletes anything; the removal arrives as a batch.
    /// </summary>
    [RelayCommand]
    public Task RequestDeleteAsync() => ThreadDeletion.AskAndDeleteAsync(_services, Id, Title);

    /// <summary>Pages older items in above the ones shown. Called when the list is scrolled near its top, and again after one that didn't come.</summary>
    [RelayCommand]
    public Task LoadOlderAsync() => HasOlder && !_isLoadingOlder ? _loadingOlder = LoadOlderPageAsync() : Task.CompletedTask;

    private Task<bool>? _loadingOlder;

    // True once the page is shown. False for one that didn't come: Saffron is closing, or it couldn't be read.
    private async Task<bool> LoadOlderPageAsync()
    {
        _isLoadingOlder = true;
        long before = _oldestLoadedSeq;
        TaskCompletionSource<bool> shown = new(TaskCreationOptions.RunContinuationsAsynchronously);
        ThreadPage? page = null;
        try
        {
            page = await Task.Run(() => _services.Threads.ReadOlderAsync(Id, before, PageSize, CancellationToken.None)).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // Saffron is closing: its store reads nothing more, and this window is going too.
        }
        catch (Exception failure)
        {
            _services.Failed?.Invoke(failure.GetType().Name);
        }

        _services.Ui.Post(() =>
        {
            try
            {
                if (page is not null)
                {
                    ShowOlder(page);
                }
            }
            catch (Exception failure)
            {
                _services.Failed?.Invoke(failure.GetType().Name);
                page = null;
            }
            finally
            {
                _isLoadingOlder = false;
                shown.SetResult(page is not null);
            }
        });
        return await shown.Task.ConfigureAwait(false);
    }

    private void ShowOlder(ThreadPage page)
    {
        Selection.BeginChange();
        try
        {
            // Made first and put in last: whatever fails, the page is asked for again when it isn't in, and only then.
            TranscriptRow[] rows = [.. page.Items.SelectMany(RowsFor)];
            if (page.Items.Count > 0)
            {
                _oldestLoadedSeq = page.Items[0].Seq;
            }

            HasOlder = page.HasOlder;
            Rows.InsertRange(0, rows);

            // Re-review of stream B, R1: older rounds paged in above a fold go into it.
            FoldRounds();
            MarkRunningStep();
        }
        finally
        {
            Selection.EndChange();
        }
    }

    /// <summary>
    /// Everything older, a page at a time, for as long as all of the thread is selected (feature 0048, Ctrl+A): each is read off the UI thread and shown in a turn of its own.
    /// False when some of it didn't come, or isn't wanted any more.
    /// </summary>
    private async Task<bool> LoadAllOlderAsync()
    {
        while (true)
        {
            TaskCompletionSource<(Task<bool>? Page, bool HasAll)> next = new(TaskCreationOptions.RunContinuationsAsynchronously);
            _services.Ui.Post(() => next.SetResult(
                !HasOlder || !Selection.WantsAll ? (null, !HasOlder) : (_isLoadingOlder ? _loadingOlder : _loadingOlder = LoadOlderPageAsync(), false)));
            (Task<bool>? page, bool hasAll) = await next.Task.ConfigureAwait(false);
            if (page is null)
            {
                return hasAll;
            }

            if (!await page.ConfigureAwait(false))
            {
                return false;
            }
        }
    }

    public void Dispose()
    {
        _services.Providers.Changed -= OnProvidersChanged;
        _filesStopped.Cancel();
        _filesStopped.Dispose();
        _menuEscape?.Dispose();
        _changesKey?.Dispose();
        _changesKey = null;
        _eventsKey?.Dispose();
        _eventsKey = null;
        _stagesKey?.Dispose();
        _stagesKey = null;
        _wholeKey?.Dispose();
        _wholeKey = null;
        _wholeEscape?.Dispose();
        _wholeEscape = null;
        _terminalKey?.Dispose();
        _terminalKey = null;
        _shellKey?.Dispose();
        _shellKey = null;
        Selection.Dispose();
        Terminal.Leave();
        Terminal.Dispose();
        Terminal.PropertyChanged -= OnTerminalChanged;
        Terminal.Shells.PropertyChanged -= OnShellsChanged;
        Terminal.WaitingAsked -= RevealCard;
        _stagesEscape?.Dispose();
        _stagesEscape = null;
        _stagesSubscription?.Dispose();
        Stages.Dispose();
        if (_isShown)
        {
            _isShown = false;
            ChangesPanel.PropertyChanged -= OnChangesPanelChanged;

            // The window's: what comes in this thread's place starts beside its panel.
            ChangesPanel.IsWhole = false;
        }

        Commit.WholeDiffRequested -= ShowWholeDiff;
        Commit.OfferChanged -= OnCommitOfferChanged;
        Commit.Announced -= OnChangesAnnounced;
        Commit.Dispose();
        Changes.Announced -= OnChangesAnnounced;
        Changes.ProvidersRequested -= _services.OpenProviders;
        Changes.Dispose();
        _subscription?.Dispose();
        EventLog.Dispose();
        Composer.Detach();
    }

    /// <summary>
    /// What Send does: while a request waits it is a Deny with the text as the note (feature 0003, section 6.2); at a
    /// workflow's question it is Request changes or One more round with the text; while the failure card offers Retry it is a Retry with the text as the note; otherwise a message.
    /// </summary>
    private Task SendAsync(string text)
    {
        if (_approval is { } approval && approval.TryTakeAnswer(ApprovalAnswer.Deny))
        {
            return AnswerAsync(approval.Card.RequestSeq, ApprovalAnswer.Deny, text);
        }

        if (_question is GateCardRow { TakesRevise: true } gate && gate.TryTakeAnswer(GateAnswers.Revise))
        {
            // Feature 0016, section 5: Send at a gate is Request changes with the text as the feedback.
            return AnswerGateAsync(gate, GateAnswers.Revise, text);
        }

        if (_question is RoundsCardRow rounds)
        {
            // Issue #36: Send at a rounds card is One more round with the text as its note. With an answer already on its way
            // nothing is sent, and the text stays.
            return rounds.TryTakeAnswer(nameof(RoundsAnswer.OneMoreRound)) ? AnswerQuestionAsync(rounds, nameof(RoundsAnswer.OneMoreRound)) : Task.CompletedTask;
        }

        IReadOnlyList<MessageAttachment> attachments = Composer.AttachmentsToSend;
        return _card is { OffersRetry: true } ? RetryAsync(string.IsNullOrWhiteSpace(text) ? null : text, attachments) : SendMessageAsync(text, attachments);
    }

    /// <summary>A button on the approval card. A Deny carries the composer's text as its note when there is any; the others leave it.</summary>
    private Task AnswerFromCardAsync(ApprovalCardRow row, ApprovalAnswer answer)
    {
        string? note = answer == ApprovalAnswer.Deny && !string.IsNullOrWhiteSpace(Composer.Text) ? Composer.Text : null;
        return AnswerAsync(row.Card.RequestSeq, answer, note);
    }

    /// <summary>Sends the answer off the UI thread. A note the engine took is cleared from the composer, unless the text changed meanwhile.</summary>
    private async Task AnswerAsync(long requestSeq, ApprovalAnswer answer, string? note)
    {
        AnswerResult result = await Task.Run(() => _services.Threads.AnswerAsync(Id, requestSeq, answer, note, CancellationToken.None)).ConfigureAwait(false);
        _services.Ui.Post(() =>
        {
            if (result == AnswerResult.Accepted && note is not null && Composer.Text == note)
            {
                Composer.Text = string.Empty;
            }
        });
    }

    /// <summary>
    /// A button on a question card (feature 0016). Request changes needs the composer's text as its feedback (DQ-167);
    /// another of a gate's words carries none. One more round carries the text as its note when there is any (issue #36); the
    /// other rounds answers leave it where it is.
    /// </summary>
    private Task AnswerQuestionAsync(QuestionCardRow row, string word)
    {
        if (row is RoundsCardRow rounds)
        {
            RoundsAnswer answer = RoundsCardRow.AnswerOf(word);
            string? note = answer == RoundsAnswer.OneMoreRound && !string.IsNullOrWhiteSpace(Composer.Text) ? Composer.Text : null;
            IReadOnlyList<MessageAttachment> attachments = answer == RoundsAnswer.OneMoreRound ? Composer.AttachmentsToSend : [];
            return Answered(
                row,
                () => attachments.Count == 0
                    ? _services.Threads.AnswerRoundsAsync(Id, rounds.Card.RequestSeq, answer, note, CancellationToken.None)
                    : _services.Threads.AnswerRoundsAsync(Id, rounds.Card.RequestSeq, answer, note, attachments, CancellationToken.None),
                note,
                attachments);
        }

        if (word != GateAnswers.Revise)
        {
            // Review of stream B, Minor 2, on record: only Request changes takes the composer's text; Approve, Stop and a
            // gate's own words send no feedback and leave the draft where it is.
            return AnswerGateAsync((GateCardRow)row, word, feedback: null);
        }

        if (string.IsNullOrWhiteSpace(Composer.Text))
        {
            GiveBack(row, RunSentences.FeedbackNeeded);
            return Task.CompletedTask;
        }

        return AnswerGateAsync((GateCardRow)row, word, Composer.Text);
    }

    private Task AnswerGateAsync(GateCardRow row, string word, string? feedback) =>
        Answered(row, () => _services.Threads.AnswerGateAsync(Id, row.Card.RequestSeq, new GateAnswer(word, feedback), CancellationToken.None), feedback, []);

    /// <summary>
    /// Sends a card's answer off the UI thread. Taken: the feedback leaves the composer, unless the text changed meanwhile,
    /// and the card goes when the engine says so. Not taken: the buttons come back with the reason in the card (DQ-172).
    /// </summary>
    private async Task Answered(QuestionCardRow row, Func<Task<SendBlock>> answer, string? feedback, IReadOnlyList<MessageAttachment> attachments)
    {
        if (await TakenAsync(answer).ConfigureAwait(false) is not { } block)
        {
            _services.Ui.Post(() => GiveBack(row, TerminalSentences.NotSent));
            return;
        }

        _services.Ui.Post(() =>
        {
            if (block == SendBlock.None)
            {
                Composer.RemoveAttachments(attachments);
                if (feedback is not null && Composer.Text == feedback)
                {
                    Composer.Text = string.Empty;
                }

                return;
            }

            GiveBack(row, block == SendBlock.ThreadBusy ? null : RunSentences.ForBlock(block, _services.Providers.Words));
        });
    }

    /// <summary>The card's buttons come back with <paramref name="problem"/> in its line, which a screen reader is told (Minor 3).</summary>
    private void GiveBack(QuestionCardRow row, string? problem)
    {
        row.GiveBack(problem);
        if (problem is not null)
        {
            Announced?.Invoke(problem);
        }
    }

    /// <summary>Retries with <paramref name="note"/>, or the engine's fixed text when it is null. A refusal is said above the composer.</summary>
    private async Task RetryAsync(string? note, IReadOnlyList<MessageAttachment> attachments)
    {
        SendBlock? taken = await TakenAsync(() => attachments.Count == 0
            ? _services.Threads.RetryAsync(Id, note, CancellationToken.None)
            : _services.Threads.RetryAsync(Id, note, attachments, CancellationToken.None)).ConfigureAwait(false);
        if (taken is not { } block)
        {
            _services.Ui.Post(SayNotSent);
            return;
        }

        _services.Ui.Post(() =>
        {
            if (block != SendBlock.None)
            {
                Composer.Block = block;
                return;
            }

            // Accepted: the note itself arrives as a batch.
            Composer.RemoveAttachments(attachments);
            if (note is not null)
            {
                Composer.Text = string.Empty;
            }
        });
    }

    /// <summary>Start now (feature 0037, AC-5): begins over the cap. A refusal is said above the composer; busy means the queue began it first.</summary>
    private async Task StartNowAsync()
    {
        SendBlock block = await Task.Run(() => _services.Threads.StartNowAsync(Id, CancellationToken.None)).ConfigureAwait(false);
        if (block is not (SendBlock.None or SendBlock.ThreadBusy))
        {
            _services.Ui.Post(() => Composer.Block = block);
        }
    }

    /// <summary>
    /// What the engine answered, off the UI thread; null when it can't take what it was given, such as lines for a step that has moved on meanwhile: nothing was
    /// sent then, and the user must be told (feature 0044, infosec L-1). The exception's own words are for a log, never for the page.
    /// </summary>
    private static async Task<SendBlock?> TakenAsync(Func<Task<SendBlock>> send)
    {
        try
        {
            return await Task.Run(send).ConfigureAwait(false);
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    private void SayNotSent()
    {
        Composer.ShowNotSent();
        Announced?.Invoke(TerminalSentences.NotSent);
    }

    private async Task SendMessageAsync(string text, IReadOnlyList<MessageAttachment> attachments)
    {
        SendBlock? taken = await TakenAsync(() => attachments.Count == 0
            ? _services.Threads.SendAsync(Id, text, CancellationToken.None)
            : _services.Threads.SendAsync(Id, text, attachments, CancellationToken.None)).ConfigureAwait(false);
        if (taken is not { } block)
        {
            _services.Ui.Post(SayNotSent);
            return;
        }

        _services.Ui.Post(() =>
        {
            if (block == SendBlock.None)
            {
                // Accepted: the message itself arrives as a batch.
                Composer.Text = string.Empty;
                Composer.RemoveAttachments(attachments);
            }
            else
            {
                Composer.Block = block;
            }
        });
    }

    // A thread can be on screen before the first provider list has arrived: its error rows then name
    // "your provider", and are rewritten here once the card's names are known.
    private void OnProvidersChanged()
    {
        if (_card is not null)
        {
            _card.Body = RunSentences.ForFailureCard(_card.Card, _services.Providers.Words, _services.Time.LocalTimeZone);
        }

        for (int index = 0; index < Rows.Count; index++)
        {
            if (Rows[index] is ModelLineRow line && line.Family != _services.Providers.Words.ModelLineName)
            {
                line.Family = _services.Providers.Words.ModelLineName;
                Rows.Invalidate(index);
            }

            if (Rows[index] is RunErrorRow error)
            {
                string sentence = RunSentences.ForError(error.Kind, error.RetryAfter, _services.Providers.Words, _services.Time.LocalTimeZone);
                if (sentence != error.Sentence)
                {
                    error.Sentence = sentence;
                    Rows.Invalidate(index);
                }
            }
        }
    }

    private void ApplyHeader(ThreadHeader header)
    {
        Title = header.Title;
        LocationLabel = header.Location.Label;
        Terminal.Foot = TerminalSentences.Foot(header.Location);
        Terminal.IsWaiting = header.State == ThreadState.NeedsYou;
        HeaderPath = header.Location.DisplayPath ?? string.Empty;
        Composer.ProjectPath = HeaderPath;
        LocationChipText = PlaceSentences.ChipText(header.Location);
        LocationChipSuffix = PlaceSentences.ChipSuffix(header.Location);
        LocationChipTooltip = PlaceSentences.ChipTooltip(header.Location);
        LocationIcon = header.Location.Workspace switch
        {
            WorkspaceKind.Worktree => IconPaths.Branch,
            WorkspaceKind.Checkout => IconPaths.Project,
            _ => IconPaths.ScratchpadThread,
        };
        LocationChipName = PlaceSentences.ChipName(header.Location);
        ShowsBranchIcon = header.Location.Workspace == WorkspaceKind.Worktree;
        ShowsFolderIcon = header.Location.Workspace == WorkspaceKind.Checkout;
        ThreadState before = State;
        bool first = !_headerSeen;
        _headerSeen = true;
        bool heldBefore = _heldAtPublish;
        _heldAtPublish = header.State == ThreadState.NeedsYou && (header.Reason == ThreadStateReason.HeldPublish || header.PublishStep is not null);
        _stoppedByUser = header is { State: ThreadState.Stopped, StoppedByUser: true };
        State = header.State;
        IsActivityCalm = IsQueued || _stoppedByUser;
        Composer.IsQueued = IsQueued;
        CanPause = header.CanPause;
        if (header.Location.Workspace != WorkspaceKind.Scratchpad && (first || before != header.State || heldBefore != _heldAtPublish))
        {
            // AC-3: a thread seen working that reaches Done opens on its commit, and (feature 0035, AC-1) one that reaches a
            // publish stop. A working thread offers none; any other state reads the commit again. A Scratchpad thread never
            // reads it (AC-9).
            bool opens = !first
                && ((header.State == ThreadState.Done && before != ThreadState.Done) || (_heldAtPublish && !heldBefore));
            if (header.State is ThreadState.Working or ThreadState.Queued)
            {
                Commit.Withdraw();
            }
            else
            {
                CommitRead = Commit.RefreshAsync(opens ? OpenCommitIfAny : null);
            }
        }
    }

    private IReadOnlyList<SentAttachmentChip> ChipsOf(UserMessageItem message) =>
        [.. message.Attachments.Select((attachment, index) => new SentAttachmentChip(attachment, index, (at, sent) => _files.OpenAttachment(message.Seq, at, sent)))];

    private IEnumerable<TranscriptRow> RowsFor(ThreadItem item)
    {
        switch (item)
        {
            case UserMessageItem { IsRetry: true } retry:
                yield return new RetriedRow(retry.Seq, retry.Text, RunSentences.ClockTime(retry.At, _services.Time.LocalTimeZone)) { Attachments = ChipsOf(retry) };
                break;
            case UserMessageItem user:
                yield return new UserMessageRow(user.Seq, user.Text) { Attachments = ChipsOf(user) };
                break;
            case ReturnedItem returned:
                yield return new ReturnedRow(returned, MeasureAgain, _files.Open);
                break;
            case AskedAgainItem asked:
                yield return new AskedAgainRow(asked.Seq, RunSentences.ClockTime(asked.At, _services.Time.LocalTimeZone));
                break;
            case ConnectionLeftOutItem left:
                yield return new ConnectionLeftOutRow(left.Seq, left.Text, RunSentences.ClockTime(left.At, _services.Time.LocalTimeZone), left.IsSomeTools, _services.OpenConnections is { } open ? () => open(left.Connection, left.Connection?.ProjectId ?? left.FileOf) : null);
                break;
            case StepHeaderItem step:
                yield return NewestStep(new StepHeaderRow(step));
                break;
            case CommitItem commit:
                yield return new CommitRow(commit, RunSentences.ClockTime(commit.At, _services.Time.LocalTimeZone));
                break;
            case PushItem push:
                yield return new PushRow(push, RunSentences.ClockTime(push.At, _services.Time.LocalTimeZone));
                break;
            case PullRequestItem pullRequest:
                yield return new PullRequestRow(pullRequest, RunSentences.ClockTime(pullRequest.At, _services.Time.LocalTimeZone));
                break;
            case MergeOutcomeItem outcome:
                yield return new MergeOutcomeRow(outcome, RunSentences.ClockTime(outcome.At, _services.Time.LocalTimeZone));
                break;
            case ChangesNotRecordedItem notRecorded:
                yield return new ChangesNotRecordedRow(notRecorded.Seq, RunSentences.ClockTime(notRecorded.At, _services.Time.LocalTimeZone), OpenNotRecordedChangesCommand);
                break;
            case ToolCallItem tool:
                yield return new ToolCallRow(tool, GroupPosition.Only, ReadToolOutput, MeasureAgain, (seq, run) => OpenInTerminal(seq, run, tool.CanRunAgain)) { CopyText = CopyText };
                break;
            case AgentMessageItem agent:
                if (agent.Model is { } model)
                {
                    yield return new ModelLineRow(agent.Seq, _services.Providers.Words.ModelLineName, model);
                }

                AgentBlockRow? above = null;
                foreach (AgentBlockRow row in agent.Blocks.Select((block, index) => new AgentBlockRow(agent.Seq, index, block) { CopyTable = CopyTable, OpenLink = _openLink }).ToArray())
                {
                    Follow(above, row, row.Block);
                    yield return above = row;
                }

                if (agent.WasInterrupted)
                {
                    yield return new InterruptedRow(agent.Seq);
                }
                else if (agent.IsStreaming && agent.Blocks.Count > 0)
                {
                    yield return new WritingRow(agent.Seq) { GapAbove = TranscriptRowTemplate.GapUnder(agent.Blocks[^1].Kind) };
                }

                break;
            case RunErrorItem error:
                yield return new RunErrorRow(
                    error.Seq,
                    error.Kind,
                    error.RetryAfter,
                    RunSentences.ForError(error.Kind, error.RetryAfter, _services.Providers.Words, _services.Time.LocalTimeZone),
                    RunSentences.ErrorLeadsToProviders(error.Kind) ? OpenProvidersCommand : null);
                break;
            default:
                break;
        }
    }

    /// <summary>
    /// Swaps an item's rows for the ones its new value gives. A closed block whose parsed block is the same
    /// object keeps its row, so nothing that did not change is measured again.
    /// </summary>
    private void Replace(ThreadItem item)
    {
        // Re-review of stream B, Minor 2: an item folded away is replaced in its fold, not looked for among the rows shown.
        if (Rows.LastIndexOf(row => row is RoundsFoldRow { IsExpanded: false } fold && fold.Folded.Exists(folded => folded.Seq == item.Seq)) is int foldIndex and >= 0)
        {
            ReplaceFolded((RoundsFoldRow)Rows[foldIndex], item);
            return;
        }

        RoundsFoldRow? open = Rows.Rows.OfType<RoundsFoldRow>().FirstOrDefault(fold => fold.IsExpanded && fold.Folded.Exists(folded => folded.Seq == item.Seq));
        int last = Rows.LastIndexOf(row => row.Seq == item.Seq);
        if (last < 0)
        {
            // A message has no row until its first block opens, unless it has a model line. Its value can come before that: the
            // whole of a message that never streamed. Any other item without a row is in a page that isn't loaded, and so is one older
            // than the rows here.
            if (item is AgentMessageItem && !(HasOlder && item.Seq < _oldestLoadedSeq))
            {
                Rows.InsertRange(IndexAfter(item.Seq), [.. RowsFor(item)]);
            }

            return;
        }

        // A tool call's result changes its row in place; it is measured again only if it gained or lost its tail.
        if (item is ToolCallItem tool && Rows[last] is ToolCallRow toolRow)
        {
            if (toolRow.Update(tool))
            {
                Rows.Invalidate(last);
            }

            return;
        }

        // A step's outcome changes its header in place (feature 0013, section 6); the row's height changes only with a note under its line.
        if (item is StepHeaderItem step && Rows[last] is StepHeaderRow header)
        {
            bool hadNote = header.Note.Length > 0;

            // Review of 1e03c80, item 4: a step's end is said, as the approval card is.
            if (header.Update(step) && step.Outcome != StepOutcome.None)
            {
                Announced?.Invoke(header.Announcement);
            }

            if (header.Note.Length > 0 != hadNote)
            {
                Rows.Invalidate(last);
            }

            return;
        }

        int first = last;
        // Third review of stream B, item 2: an open fold has the seq of its first row, so the walk stops at it.
        while (first > 0 && Rows[first - 1].Seq == item.Seq && Rows[first - 1] is not RoundsFoldRow)
        {
            first--;
        }

        TranscriptRow[] replacement = [.. RowsFor(item)];
        int kept = 0;
        while (kept < replacement.Length && first + kept <= last && Unchanged(Rows[first + kept], replacement[kept]))
        {
            if (Rows[first + kept] is AgentBlockRow stays && replacement[kept] is AgentBlockRow now)
            {
                stays.JoinsNext = now.JoinsNext;
            }

            kept++;
        }

        Rows.RemoveRange(first + kept, last - first + 1 - kept);
        Rows.InsertRange(first + kept, replacement[kept..]);
        if (open is not null)
        {
            // An open fold shows its rows: it keeps the ones now shown in their place.
            int at = Rows.LastIndexOf(row => ReferenceEquals(row, open));
            int count = open.Folded.Count + replacement.Length - (last - first + 1);
            open.Folded.Clear();
            open.Folded.AddRange(Rows.Rows.Skip(at + 1).Take(count));
        }
    }

    /// <summary>Replaces an item's rows inside a closed fold, as <see cref="Replace"/> does for rows shown.</summary>
    private void ReplaceFolded(RoundsFoldRow fold, ThreadItem item)
    {
        List<TranscriptRow> rows = fold.Folded;
        int last = rows.FindLastIndex(row => row.Seq == item.Seq);
        switch (item, rows[last])
        {
            case (ToolCallItem tool, ToolCallRow toolRow):
                toolRow.Update(tool);
                return;
            case (StepHeaderItem step, StepHeaderRow header):
                header.Update(step);
                return;
            default:
                int first = rows.FindIndex(row => row.Seq == item.Seq);
                rows.RemoveRange(first, last - first + 1);
                rows.InsertRange(first, RowsFor(item));
                return;
        }
    }

    /// <summary>
    /// A running command's output so far (feature 0022, AC-1), at most every 100 ms from the engine: its row shows its last
    /// lines, and all of it while open. A row folded away takes it too, so it is current when the fold opens.
    /// </summary>
    private void ShowLiveOutput(ToolOutputChanged output)
    {
        int index = Rows.LastIndexOf(row => row is ToolCallRow && row.Seq == output.Seq);
        if (index >= 0)
        {
            if (((ToolCallRow)Rows[index]).ShowLive(output.Text, output.Tail, output.Appended, output.FirstLine > 0))
            {
                Rows.Invalidate(index);
            }

            return;
        }

        foreach (RoundsFoldRow fold in Rows.Rows.OfType<RoundsFoldRow>())
        {
            if (fold.Folded.Find(row => row is ToolCallRow && row.Seq == output.Seq) is ToolCallRow folded)
            {
                folded.ShowLive(output.Text, output.Tail, output.Appended, output.FirstLine > 0);
                return;
            }
        }
    }

    /// <summary>
    /// Reads a finished command's kept output off the UI thread and shows it on it (feature 0022, AC-3). A read that fails
    /// shows "No output kept."; one the closing view stopped shows nothing.
    /// </summary>
    private void ReadToolOutput(long callSeq, Action<OpenedOutput> show) => _ = ReadToolOutputAsync(callSeq, show);

    private async Task ReadToolOutputAsync(long callSeq, Action<OpenedOutput> show)
    {
        CancellationToken stopped = _filesStopped.Token;
        OpenedOutput output;
        try
        {
            output = await KeptOutputAsync(callSeq, stopped).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (stopped.IsCancellationRequested)
        {
            return;
        }
        catch (Exception failure) when (failure is not OperationCanceledException)
        {
            output = ToolCallRow.Kept(null);
        }

        _services.Ui.Post(() => show(output));
    }

    // Review of c90393f, m4: the lines are laid out here, off the UI thread; a post only shows them.
    private Task<OpenedOutput> KeptOutputAsync(long callSeq, CancellationToken stopped) =>
        Task.Run(async () => ToolCallRow.Kept(await _services.Threads.ReadToolOutputAsync(Id, callSeq, stopped).ConfigureAwait(false)), stopped);

    /// <summary>A row whose height changed by itself (the returned block's { } JSON) is measured again.</summary>
    private void MeasureAgain(TranscriptRow row)
    {
        int index = Rows.LastIndexOf(shown => ReferenceEquals(shown, row));
        if (index >= 0)
        {
            Rows.Invalidate(index);
        }
    }

    /// <summary>Why, on a turn whose changes weren't recorded (DQ-75): the panel, open on its Changes view.</summary>
    [RelayCommand]
    private void OpenNotRecordedChanges()
    {
        ChangesPanel.View = ThreadPanelView.Changes;
        ChangesPanel.IsOpen = true;
    }

    /// <summary>A row a replacement need not swap: the same model line, or a closed block with the same parsed block.</summary>
    private static bool Unchanged(TranscriptRow old, TranscriptRow now) => (old, now) switch
    {
        (ModelLineRow oldLine, ModelLineRow newLine) => oldLine.ModelAlias == newLine.ModelAlias,
        (AgentBlockRow { IsClosed: true } oldBlock, AgentBlockRow newBlock) => ReferenceEquals(oldBlock.Block, newBlock.Block),
        _ => false,
    };

    /// <summary>How many rows at the end are cards, which every other row goes above.</summary>
    private int CardRows => (_card is null ? 0 : 1) + (_approval is null ? 0 : 1) + (_question is null ? 0 : 1);

    /// <summary>
    /// Shows a workflow's question card (feature 0016: the rounds or the sign-off card) as the last row, in place of any
    /// before it, or removes it when null. The screen reader is told once when one appears where none was.
    /// </summary>
    private void ShowQuestion(QuestionCardRow? row)
    {
        bool appears = _question is null && row is not null;
        if (_question is not null)
        {
            RemoveCardRow(_question);
            row?.KeepGuardOf(_question);
        }

        _question = row;
        Composer.IsGateNote = row is GateCardRow { TakesRevise: true };
        Composer.RoundNoteFor = (row as RoundsCardRow)?.NextRoundLabel;
        Composer.IsAnswerFirst = row is GateCardRow { TakesRevise: false };
        if (row is null)
        {
            FollowRequest();
            return;
        }

        row.HeightChanged = () => MeasureAgain(row);
        SayTakenOver();
        Rows.Add(row);
        if (RevealWaiting(ref _revealedQuestion, row.RequestSeq))
        {
            // Defensive (infosec R3-1): a reveal always comes with a new row, whose guard starts at its first bind, so no test
            // can fail through this call; it holds if a reveal ever moves a card already shown.
            row.Restart();
        }

        FollowRequest();
        if (appears && !IsWholeWindow)
        {
            Announced?.Invoke(RunSentences.WorkflowWaiting);
        }

        _ = CloseOverlayOverRequest();
    }

    /// <summary>
    /// Feature 0027: a card that waits for the user, just added as the last row, is brought wholly into view even when the
    /// user had scrolled up, because it is what the thread waits on. Once per request: the same request shown again (its
    /// "more waiting" count changed) leaves a user who scrolled away to read where they are. Focus is not moved (D-19).
    /// The memo is kept per kind of card, so an approval and a question with the same sequence number are each revealed.
    /// Returns true when the end was asked for: the card is moved under the pointer, so its pointer guard starts again
    /// (round 4, infosec R3-1); it also starts when the list first binds the card's view for a request (infosec L-1).
    /// </summary>
    private bool RevealWaiting(ref long? revealed, long requestSeq)
    {
        if (revealed == requestSeq)
        {
            return false;
        }

        revealed = requestSeq;
        Rows.RevealEnd();
        return true;
    }

    private GateCardRow GateRow(GateCard card) => new(card, AnswerQuestionAsync, _services.Keyboard, _files.Open, _services.Time)
    {
        Sight = _memory.SightOf<GateCardRow>(card.RequestSeq, QuestionCardRow.ContentOf(card)),
    };

    private RoundsCardRow RoundsRow(RoundsCard card) => new(card, AnswerQuestionAsync, _services.Keyboard, _services.Time, Terminal.Shells.IsSupported ? TakeOver : null)
    {
        Sight = _memory.SightOf<RoundsCardRow>(card.RequestSeq, string.Empty),
    };

    private void RemoveCardRow(TranscriptRow card)
    {
        int index = Rows.LastIndexOf(row => ReferenceEquals(row, card));
        if (index >= 0)
        {
            Rows.RemoveRange(index, 1);
        }
    }

    /// <summary>
    /// Shows the approval card as the last row, in place of any card before it, or removes it when null. The screen
    /// reader is told once when a card appears where none was; a card that moves to the next request is not announced.
    /// </summary>
    private void ShowApproval(ApprovalCard? card)
    {
        bool appears = _approval is null && card is not null;
        ApprovalCardRow? previous = _approval;
        if (_approval is not null)
        {
            RemoveCardRow(_approval);
            _approval = null;
        }

        if (card is null)
        {
            FollowRequest();
            return;
        }

        ApprovalCardRow row = _approval = new(card, AnswerFromCardAsync, _services.Keyboard, _services.Time)
        {
            Sight = _memory.SightOf<ApprovalCardRow>(card.RequestSeq, ApprovalCardRow.ContentOf(card)),
            CopyText = CopyText,
        };
        row.HeightChanged = () => MeasureAgain(row);
        if (previous is not null)
        {
            _approval.KeepGuardOf(previous);
        }

        Rows.Add(_approval);
        if (RevealWaiting(ref _revealedApproval, card.RequestSeq))
        {
            // Defensive, as in ShowQuestion: no test can fail through this call.
            _approval.Restart();
        }

        FollowRequest();
        if (appears && !IsWholeWindow)
        {
            Announced?.Invoke(RunSentences.AgentWaiting);
        }

        _ = CloseOverlayOverRequest();
    }

    /// <summary>Shows <paramref name="card"/> as the last row, in place of any card before it, or removes the card when null.</summary>
    private void ShowCard(FailureCard? card)
    {
        if (_card is not null)
        {
            RemoveCardRow(_card);
        }

        _card = null;
        Composer.IsRetryNote = false;
        if (card is null)
        {
            return;
        }

        FailureCardRow row = new(
            card,
            RunSentences.ForFailureCard(card, _services.Providers.Words, _services.Time.LocalTimeZone),
            RetryFromCardAsync,
            StopThreadAsync,
            OpenProvidersCommand,
            OpenAgent);
        // DQ-18: a usage limit does not hold Retry; its sentence says when the limit resets.
        _card = row;
        Composer.IsRetryNote = card.CanRetry;
        Rows.Add(row);
    }

    /// <summary>
    /// A new block goes above the message's dots, which follow it from the first block on (DQ-17); the dots' row is
    /// told how much space the new block leaves under its text and is never measured again for it.
    /// </summary>
    private void OpenBlock(BlockOpened opened)
    {
        AgentBlockRow block = new(opened.Seq, opened.BlockIndex, opened.Kind) { CopyTable = CopyTable, OpenLink = _openLink };
        double gap = TranscriptRowTemplate.GapUnder(opened.Kind);
        if (FindWritingRow(opened.Seq) is (int index, WritingRow dots))
        {
            dots.GapAbove = gap;
            Follow(BlockBefore(index, opened.Seq), block, null);
            Rows.InsertRange(index, [block]);
            return;
        }

        int after = IndexAfter(opened.Seq);
        Rows.InsertRange(after, [block, new WritingRow(opened.Seq) { GapAbove = gap }]);
    }

    private AgentBlockRow? BlockBefore(int index, long seq) => index > 0 && Rows[index - 1] is AgentBlockRow row && row.Seq == seq ? row : null;

    /// <summary>
    /// Tells two rows, one after the other in a message, what they share. A quote that goes on is drawn as one, and a block after the last item of a list
    /// keeps the ordinary gap from it. What an open block sits in isn't known yet: until it closes, any that is no item ends the list.
    /// </summary>
    /// <param name="block">What <paramref name="row"/> shows, or is about to; null while it is open.</param>
    internal static void Follow(AgentBlockRow? previous, AgentBlockRow row, TextBlock? block)
    {
        if (previous?.Block is not { } before)
        {
            return;
        }

        int shared = block is null ? 0 : Shared(before, block);
        previous.JoinsNext = row.JoinsPrevious = shared;
        row.EndsList = before.Kind == TextBlockKind.ListItem
            && (block is null ? row.Kind != TextBlockKind.ListItem : before.Within.Contains(TextContainer.ListItem) && !before.Within.Take(shared).Contains(TextContainer.ListItem));
    }

    /// <summary>How many of the things two blocks sit in are the same, outermost first.</summary>
    private static int Shared(TextBlock block, TextBlock next) => block.Within.Zip(next.Within).TakeWhile(pair => pair.First == pair.Second).Count();

    private Action<string>? CopyText => _services.Clipboard is null ? null : Selection.CopyInstead;

    private Action<AgentBlockRow, string>? CopyTable => _services.Clipboard is null ? null : Selection.CopyTable;

    private void RemoveWritingRow(long seq)
    {
        if (FindWritingRow(seq) is (int index, _))
        {
            Rows.RemoveRange(index, 1);
        }
    }

    private (int Index, WritingRow Row)? FindWritingRow(long seq)
    {
        int index = Rows.LastIndexOf(row => row is WritingRow dots && dots.Seq == seq);
        return index < 0 ? null : (index, (WritingRow)Rows[index]);
    }

    /// <summary>The index just past the last row of the item <paramref name="seq"/>, or the end when it has no row yet.</summary>
    private int IndexAfter(long seq)
    {
        int last = Rows.LastIndexOf(row => row.Seq <= seq);
        return last + 1;
    }

    private (int Index, AgentBlockRow Row)? FindBlock(long seq, int blockIndex)
    {
        int index = Rows.LastIndexOf(row => row is AgentBlockRow block && block.Seq == seq && block.BlockIndex == blockIndex);
        return index < 0 ? null : (index, (AgentBlockRow)Rows[index]);
    }
}

/// <summary>Where focus goes as Stages opens or closes by the keyboard or the ⋯ menu (feature 0018).</summary>
public enum StagesFocus
{
    /// <summary>Into the Stages list.</summary>
    List,

    /// <summary>Back to the composer.</summary>
    Composer,
}

/// <summary>Where focus goes when the right-hand panel closes from inside it (DQ-114).</summary>
public enum PanelFocusReturn
{
    /// <summary>Its shortcut opened it from elsewhere: focus goes back where it was.</summary>
    WhereItWas,

    /// <summary>The header's Changes button opened it.</summary>
    ChangesButton,

    /// <summary>Events in the ⋯ menu opened it.</summary>
    MoreButton,
}
