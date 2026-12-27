using System.Collections.ObjectModel;
using System.Runtime.CompilerServices;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Saffron.Contracts.Common;
using Saffron.Contracts.Connections;
using Saffron.Contracts.Input;
using Saffron.Contracts.Threads;
using Saffron.Contracts.Windowing;
using Saffron.Contracts.Workspace;
using Saffron.UI.Controls;
using Saffron.UI.Infrastructure;

namespace Saffron.UI.Settings;

/// <summary>What the Connections page is given by its head.</summary>
/// <param name="Projects">Takes the user's answers about a project's file.</param>
/// <param name="Threads">Where the agents to choose from come from.</param>
/// <param name="Files">Opens the connections file; null when the head can't, and the page then says where the file is.</param>
public sealed record ConnectionsServices(IConnectionSettings Settings, IProjectConnections Projects, IThreadService Threads, DialogPresenter Dialogs, IKeyboardService Keyboard, IUiDispatcher Ui, IFileOpener? Files = null)
{
    /// <summary>Reads another tool's settings file; null when the head has none, and Import a config isn't offered.</summary>
    public IConnectionImport? Import { get; init; }

    /// <summary>The system's file picker, for the same.</summary>
    public IFileChooser? FileChooser { get; init; }

    /// <summary>Signs in to web servers; null when the head can't, and the page then says nothing of it.</summary>
    public IConnectionSignIn? SignIn { get; init; }

    /// <summary>For the return address the user registers with a service; null when the head has none, and it isn't offered.</summary>
    public IClipboardWriter? Clipboard { get; init; }

    /// <summary>For the user's time zone.</summary>
    public TimeProvider Time { get; init; } = TimeProvider.System;
}

/// <summary>Where the page's focus goes after a press took away what had it.</summary>
public enum ConnectionsFocus
{
    /// <summary>The first field of the Add form.</summary>
    AddForm,

    /// <summary>The Add connection button.</summary>
    AddButton,

    /// <summary>The first field of the value being entered.</summary>
    ValueField,

    /// <summary>The first button of the value named by the item, or Add a value.</summary>
    Value,

    /// <summary>The Add chip under the agents.</summary>
    AgentChip,

    /// <summary>Start, or Restart.</summary>
    StartButton,

    /// <summary>"Replace" of the value named by the item, whose old value was in the file; Start, or Restart, where it isn't there.</summary>
    ReplaceOld,

    /// <summary>Delete of the kept value that is the item; with none, what is there in place of the last one.</summary>
    Leftover,

    /// <summary>The row of a project's file in the list; the item is the project's id.</summary>
    FileRow,

    /// <summary>What was just recognised comes into view, in the form that is open. The focus stays.</summary>
    FormShown,

    /// <summary>Command, in the form that is open: the Add form's, or the connection's.</summary>
    FormCommand,

    /// <summary>Arguments, there.</summary>
    FormArguments,

    /// <summary>The first answer to the setting that is the item, there.</summary>
    FormOffer,

    /// <summary>Split it, there.</summary>
    FormSplit,

    /// <summary>The first empty field of the value that is the item, there.</summary>
    FormValue,

    /// <summary>Add a value, there; Arguments where there is none.</summary>
    FormAddValue,

    /// <summary>The address of a web server, there.</summary>
    FormAddress,

    /// <summary>The first empty field of the key that is the item, there; with none, Add a key.</summary>
    FormKey,

    /// <summary>The beginning of the list of Import a config, where Enter chooses nothing.</summary>
    ImportList,

    /// <summary>What is wrong in the server that is the item, there: its name, or its keys.</summary>
    ImportRow,

    /// <summary>The tick of the server that is the item, there, or what stands in its place, if the keyboard is on the button that showed its rest and now goes.</summary>
    ImportRest,

    /// <summary>The same of the first new server, if the keyboard is on the button that showed the last ones and now goes.</summary>
    ImportNew,

    /// <summary>The Import a config button.</summary>
    ImportButton,

    /// <summary>Not now, for a press that would have gone to Accept or to a button that goes away; any other focus stays.</summary>
    NotNow,

    /// <summary>Show what it says now, which takes the place of a question, if the keyboard is in that question.</summary>
    ShowNow,

    /// <summary>The row of the project's file that is the item, if the keyboard is on what is about to go: a connection of that project, open or in the list.</summary>
    Replaced,

    /// <summary>The first button of the connection's sign-in.</summary>
    SignIn,

    /// <summary>The buttons of that part of the page are about to change: whether the keyboard is in it counts now.</summary>
    SignInChanging,

    /// <summary>They have changed: the first of them, if the keyboard was there.</summary>
    SignInChanged,

    /// <summary>The field for the user's own client id, there.</summary>
    ClientId,

    /// <summary>Something that stays, if the keyboard is on Start, which is about to go dead.</summary>
    StartGone,

    /// <summary>Something that stays, if the keyboard is on what is about to go: any part of the project that is the item, open or in the list.</summary>
    ProjectGone,
}

/// <summary>
/// Settings, Connections (Connections.dc.html; feature 0040): the user's connections, and what one of them runs, is given, offers and is given to.
/// The engine is asked and answers off the UI thread, one change after the other. Each carries the version of the file the user saw at the press, taken
/// on only by Saffron's own changes since (<see cref="SeenConnection"/>), so nothing is changed that the user didn't see.
/// </summary>
public sealed partial class ConnectionsViewModel : ObservableObject
{
    private readonly ConnectionsServices _services;

    /// <summary>The versions Saffron's own changes took the file on from: a state that still has one was read before them.</summary>
    private readonly HashSet<string> _superseded = new(StringComparer.Ordinal);

    /// <summary>What was seen at the presses that wait, for the engine or for an answer to a dialog.</summary>
    private readonly List<SeenConnection> _waiting = [];

    /// <summary>Each connection that was opened, with what was typed as its command. A value is never kept so.</summary>
    private readonly Dictionary<ConnectionRef, ConnectionDetailViewModel> _opened = [];

    private readonly Once _look = new();
    private Subscription? _subscription;
    private Task _last = Task.CompletedTask;
    private string _version = string.Empty;
    private ConnectionsState? _state;
    private ConnectionsState? _withheld;
    private ConnectionRef? _wanted;

    /// <summary>The project whose file, when that isn't there.</summary>
    private string? _wantedFile;

    // Counts what the user opened and left: an answer from before belongs to a page that isn't there any more.
    private int _moves;
    private readonly ReadingsOfConnections _readings = new();

    /// <summary>The page was opened with nothing drawn, and nothing is yet: what comes first takes nothing's place.</summary>
    private bool _opening = true;

    /// <summary>Something was open since the page was: no question opens by itself in its place, or after it.</summary>
    private bool _hadSomething;

    public ConnectionsViewModel(ConnectionsServices services)
    {
        ArgumentNullException.ThrowIfNull(services);
        _services = services;
        Add = new ConnectionAddViewModel(this);
        _leftPresses = new PressesInPlace(services.Time, services.Keyboard);
    }

    /// <summary>A sentence for the screen reader. Raised on the UI thread.</summary>
    public event Action<string>? Announced;

    /// <summary>Where focus belongs now, and the item it is about. Raised on the UI thread.</summary>
    public event Action<ConnectionsFocus, object?>? FocusAsked;

    public string Title { get; } = SettingsViewModel.ConnectionsSection;

    public ConnectionAddViewModel Add { get; }

    /// <summary>The user's own first, then each project's, by the project's name.</summary>
    public ObservableCollection<ConnectionListGroup> Groups { get; } = [];

    /// <summary>What is wrong in the files, each with its line.</summary>
    public ObservableCollection<ConnectionFileNotice> FileProblems { get; } = [];

    /// <summary>Values that are kept with nothing to use them.</summary>
    public ObservableCollection<ConnectionLeftoverRow> Leftovers { get; } = [];

    public bool HasLeftovers => Leftovers.Count > 0;

    /// <summary>What is left of sign-ins of connections that are gone, or that couldn't be deleted (feature 0043).</summary>
    public ObservableCollection<ConnectionSignInLeftRow> SignInsLeft { get; } = [];

    public bool HasSignInsLeft => SignInsLeft.Count > 0;

    /// <summary>There is a page of what is left: also for a sign-in with nothing kept here that its service can still count.</summary>
    public bool HasLeftOver => HasLeftovers || HasSignInsLeft;

    /// <summary>How many things are still kept (A-6).</summary>
    public int LeftOverCount => Leftovers.Count + SignInsLeft.Count(left => left.CanSignOut);

    public bool HasLeftOverCount => LeftOverCount > 0;

    public string LeftOverCountText => LeftOverCount.ToString("N0", System.Globalization.CultureInfo.CurrentCulture);

    public string LeftOverName => ConnectionSentences.LeftOver + (HasLeftOverCount ? $", {LeftOverCountText}" : string.Empty) + (IsOnLeft ? ConnectionSentences.Selected : string.Empty);

    /// <summary>What is left over is on the page, in place of a connection. It stays when the last of it goes, so that nothing comes under a press on its way.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(LeftOverName), nameof(ShowsDetail), nameof(ShowsFile), nameof(ShowsNone))]
    public partial bool IsOnLeft { get; private set; }

    public bool ShowsNothingLeft => !HasLeftOver;

    [RelayCommand]
    private void OpenLeft()
    {
        if (IsOnLeft)
        {
            return;
        }

        Moved();
        LeaveAdd();
        Say(null);
        Detail?.Leave();

        // What stands there now came under the press that opened it.
        _leftPresses.Restart();
        IsOnLeft = true;
        MarkSelection();
    }

    private void LeftChanged()
    {
        OnPropertyChanged(nameof(HasLeftovers));
        OnPropertyChanged(nameof(HasSignInsLeft));
        OnPropertyChanged(nameof(HasLeftOver));
        OnPropertyChanged(nameof(ShowsNothingLeft));
        OnPropertyChanged(nameof(HasLeftOverCount));
        OnPropertyChanged(nameof(LeftOverCountText));
        OnPropertyChanged(nameof(LeftOverName));
    }

    /// <summary>The connections the user signed out of whose Sign out isn't answered yet. On the UI thread.</summary>
    private readonly HashSet<ConnectionRef> _signingOut = [];

    /// <summary>For Sign out in that list: when a row goes, the next one's button comes where its was.</summary>
    private readonly PressesInPlace _leftPresses;

    internal bool IsSignInLeft(ConnectionRef connection) => _state?.SignInsLeft.Any(left => left.IsKept && left.Connection == connection) == true;

    /// <summary>The connection on the page; null when there is none.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsDetail), nameof(ShowsNone))]
    public partial ConnectionDetailViewModel? Detail { get; private set; }

    /// <summary>The project's file on the page, in place of a connection; null when there is none.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsDetail), nameof(ShowsFile), nameof(ShowsNone))]
    public partial ConnectionFileViewModel? File { get; private set; }

    /// <summary>The Add form is on the page, in place of a connection.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsDetail), nameof(ShowsFile), nameof(ShowsNone), nameof(ShowsImport))]
    public partial bool IsAdding { get; private set; }

    /// <summary>The engine has said how things stand.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsNone), nameof(ShowsWaiting))]
    public partial bool IsRead { get; private set; }

    /// <summary>The engine couldn't say how things stand.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsWaiting), nameof(HasStopped), nameof(HasNotices))]
    public partial bool IsUnread { get; private set; }

    /// <summary>What is on the page, if anything, was read before, and may be old by now.</summary>
    public bool HasStopped => IsUnread;

    public bool ShowsDetail => !IsAdding && !IsOnLeft && Import is null && File is null && Detail is not null;

    public bool ShowsFile => !IsAdding && !IsOnLeft && Import is null && File is not null;

    public bool ShowsNone => !IsAdding && !IsOnLeft && Import is null && IsRead && File is null && Detail is null;

    /// <summary>What the user could answer last.</summary>
    internal SeenQuestions Seen { get; } = new();

    private bool AnyFile(ProjectFileState state) => Groups.Any(group => group.FileRows.Any(row => row.Group.File!.State == state));

    public string NoneTitle => AnyFile(ProjectFileState.Waiting) ? ConnectionSentences.WaitingTitle : AnyFile(ProjectFileState.HasProblem) ? ConnectionSentences.UnusableTitle : ConnectionSentences.NoneTitle;

    public string NoneText => AnyFile(ProjectFileState.Waiting) ? ConnectionSentences.WaitingText : AnyFile(ProjectFileState.HasProblem) ? ConnectionSentences.UnusableText : ConnectionSentences.NoneText;

    public bool ShowsWaiting => !IsRead && !IsUnread;

    /// <summary>The user's file has no mistake, so it can be changed.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(OpenAddCommand), nameof(OpenImportCommand))]
    public partial bool CanChange { get; private set; }

    /// <summary>False where no server can be started on this system.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CannotRun), nameof(HasNotices))]
    public partial bool CanRun { get; private set; } = true;

    public bool CannotRun => !CanRun;

    /// <summary>There is something to say over what is open.</summary>
    public bool HasNotices => HasStopped || CannotRun || HasFileProblems || HasKeychainProblem || HasProblem || HasImportDone;

    public bool HasFileProblems => FileProblems.Count > 0;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasKeychainProblem), nameof(HasNotices), nameof(KeychainText), nameof(KeychainButton), nameof(KeychainButtonName), nameof(ShowsKeychainButton))]
    public partial SecretStoreProblem Keychain { get; private set; }

    public bool HasKeychainProblem => Keychain != SecretStoreProblem.None;

    public string KeychainText => ConnectionSentences.KeychainOf(Keychain);

    public string KeychainButton => Keychain == SecretStoreProblem.Locked ? ConnectionSentences.Unlock : ConnectionSentences.TryAgain;

    public string KeychainButtonName => $"{KeychainButton}: the system keychain";

    public bool ShowsKeychainButton => HasKeychainProblem && Keychain != SecretStoreProblem.NotSupportedOnThisPlatform;

    /// <summary>The window leaves the page too little width to have a value's name, state and buttons on one line. The view says so.</summary>
    [ObservableProperty]
    public partial bool IsNarrow { get; set; }

    /// <summary>What came of the last change, when it isn't what was asked for; empty otherwise.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasProblem), nameof(HasNotices))]
    public partial string Problem { get; private set; } = string.Empty;

    public bool HasProblem => Problem.Length > 0;

    /// <summary>The last change has to be made in the file.</summary>
    [ObservableProperty]
    public partial bool ProblemIsInFile { get; private set; }

    internal ConnectionsServices Services => _services;

    /// <summary>The page is on screen: it follows the engine from now on. Reading starts no server and shows no prompt.</summary>
    public void Show()
    {
        if (_subscription is not null)
        {
            return;
        }

        IsUnread = false;

        // What was open when the page was left is still drawn, and pressed at: only an empty page has no place to take.
        _opening = File is null && Detail is null;
        _hadSomething = !_opening;
        _readings.Asked();
        File?.Return();
        Read();
    }

    private void Read()
    {
        _subscription?.Dispose();
        _superseded.Clear();
        _subscription = Subscription.Start(ReadAsync, _services.Ui, Take);
    }

    /// <summary>Done when what is read for the page now has ended.</summary>
    internal Task Reading => _subscription?.Completion ?? Task.CompletedTask;

    [RelayCommand]
    private void ReadAgain()
    {
        if (_subscription is not null)
        {
            _readings.Asked();
            Read();
        }
    }

    /// <summary>The page left the screen: nothing is read for it any more, and nothing typed stays in it: a value, a command, or the Add form.</summary>
    public void Hide()
    {
        _subscription?.Dispose();
        _subscription = null;
        CloseAdd();
        File?.Leave();
        Seen.KeepOnly(File?.ProjectId);
        _opened.Clear();
        if (Detail is { } detail)
        {
            detail.Leave();
            detail.Forget();
            _opened[detail.Ref] = detail;
        }
    }

    /// <summary>The state, then null if it can't be read any further.</summary>
    private async IAsyncEnumerable<ConnectionsState?> ReadAsync([EnumeratorCancellation] CancellationToken cancellationToken)
    {
        IAsyncEnumerator<ConnectionsState> states = _services.Settings.ObserveAsync(cancellationToken).GetAsyncEnumerator(cancellationToken);
        await using (states.ConfigureAwait(false))
        {
            while (true)
            {
                bool more;
                try
                {
                    more = await states.MoveNextAsync().ConfigureAwait(false);
                }
#pragma warning disable CA1031 // The window outlives whatever the engine throws: it is reported, and the page says so.
                catch (Exception exception) when (exception is not OperationCanceledException)
#pragma warning restore CA1031
                {
                    Subscription.Faulted?.Invoke(exception);
                    more = false;
                }

                if (!more)
                {
                    yield return null;
                    yield break;
                }

                yield return states.Current;
            }
        }
    }

    private void Take(ConnectionsState? state)
    {
        if (state is null)
        {
            if (!IsUnread)
            {
                IsUnread = true;
                Announce(ConnectionSentences.CouldNotRead);
            }

            if (_readings.Failed())
            {
                Read();
            }

            return;
        }

        _readings.Gave(state);

        ConnectionGroup users = state.Groups[0];
        if (_superseded.Contains(users.Version))
        {
            // Read before Saffron's own last change: the one after it is on its way. Drawing this would take the change back for a moment.
            _withheld = state;
            return;
        }

        _superseded.Clear();
        _withheld = null;
        _version = users.Version;
        Draw(state);
    }

    private void Draw(ConnectionsState state)
    {
        _state = state;
        ConnectionGroup users = state.Groups[0];
        CanRun = state.CanRun;
        CanChange = users.CanChange;
        Keychain = state.Keychain;

        // Before any of it is redrawn, while what is about to go still has the keyboard.
        if (Detail is { Ref.ProjectId: string at } shownNow && state.Groups.All(group => group.Connections.All(row => row.Ref != shownNow.Ref)))
        {
            AskFocus(ConnectionsFocus.Replaced, at);
        }

        foreach (string gone in Groups.Select(group => group.ProjectId).OfType<string>().Where(id => state.Groups.All(group => group.ProjectId != id || group.File is null)).ToArray())
        {
            AskFocus(ConnectionsFocus.ProjectGone, gone);
        }

        // A project that is renamed is another heading.
        ConnectionGroup[] groups = [users, .. state.Groups.Where(group => group.File is not null).OrderBy(group => group.ProjectName, StringComparer.CurrentCultureIgnoreCase).ThenBy(group => group.ShownPath, StringComparer.Ordinal)];
        Listed.Sync(Groups, groups, (group, now) => group.ProjectId == now.ProjectId && (now.ProjectId is null || group.ProjectName == now.ProjectName), now => new ConnectionListGroup(now, Select, SelectFile));
        foreach ((ConnectionListGroup group, ConnectionGroup now) in Groups.Zip(groups))
        {
            group.Show(now);
        }

        Listed.Sync(FileProblems, users.Problems, (notice, problem) => notice.Problem == problem, problem => new ConnectionFileNotice(problem, ConnectionSentences.FileProblem(users.ShownPath, problem)));
        ConnectionLeftoverRow[] valuesWere = [.. Leftovers];
        Listed.Sync(Leftovers, state.Leftovers, (row, left) => row.Leftover == left, left => new ConnectionLeftoverRow(left, DeleteLeftoverAsync));
        OnPropertyChanged(nameof(HasFileProblems));
        OnPropertyChanged(nameof(HasNotices));
        ConnectionSignInLeftRow[] were = [.. SignInsLeft];
        Listed.Sync(SignInsLeft, _services.SignIn is null ? [] : state.SignInsLeft, (row, left) => row.Left == left, left => new ConnectionSignInLeftRow(left, SignOutLeftAsync, _leftPresses));
        if (!were.SequenceEqual(SignInsLeft) || !valuesWere.SequenceEqual(Leftovers))
        {
            _leftPresses.Restart();
        }

        LeftChanged();

        // A file with a mistake may list nothing for a moment: what was typed waits for it to be right again, and so does what was open.
        bool lists = users.Problems.Count == 0;
        ConnectionRow[] rows = [.. groups.SelectMany(group => group.Connections)];
        if (!lists && Detail is { Ref.IsUsers: true } open && users.Connections.All(row => row.Ref != open.Ref))
        {
            _wanted ??= open.Ref;
        }

        foreach (ConnectionRef gone in _opened.Keys.Where(connection => (lists || !connection.IsUsers) && rows.All(row => row.Ref != connection)).ToArray())
        {
            _opened.Remove(gone);
        }

        ConnectionRow? wanted = _wanted is { } just ? rows.FirstOrDefault(row => row.Ref == just) : null;
        ConnectionGroup? file = wanted is null && _wantedFile is { } sought && groups.FirstOrDefault(group => group.ProjectId == sought) is { File: not null } found ? found
            : wanted is null && File is { } asked ? groups.FirstOrDefault(group => group.ProjectId == asked.ProjectId) : null;
        ConnectionRow? shown = wanted ?? (file is null && Detail is { } detail ? rows.FirstOrDefault(row => row.Ref == detail.Ref) : null);

        // What was open is gone altogether: that is said, and nothing else comes in its place under a press that is on its way.
        if (wanted is null && file is null && !_opening && File is { } left)
        {
            file = left.Group with { File = new ProjectConnectionsFile(ProjectFileState.Gone), Version = string.Empty, Connections = [], Problems = [] };
        }

        // Its file changed, or isn't used any more: what the user looked at is for the file to say now.
        if (shown is null && file is null && Detail is { Ref.ProjectId: string project })
        {
            file = groups.FirstOrDefault(group => group.ProjectId == project);
        }

        shown ??= file is null ? rows.FirstOrDefault() : null;
        if (shown is null && file is null && !IsAdding && !IsOnLeft && Import is null && !_hadSomething)
        {
            file = groups.FirstOrDefault(group => group.File?.Question is not null);
        }

        _wantedFile = null;
        if (wanted is not null)
        {
            _wanted = null;
        }

        if (file is not null)
        {
            OpenFile(file, byItself: !_opening);
        }
        else
        {
            Open(shown);
        }

        IsUnread = false;
        IsRead = true;
        _opening = false;
        _hadSomething |= File is not null || Detail is not null;
        OnPropertyChanged(nameof(NoneTitle));
        OnPropertyChanged(nameof(NoneText));
    }

    private void Open(ConnectionRow? row)
    {
        LeaveFile();
        if (row is null)
        {
            Detail?.Leave();
            Detail = null;
        }
        else if (Detail?.Ref == row.Ref)
        {
            Detail.Show(row);
        }
        else
        {
            Detail?.Leave();
            if (_opened.TryGetValue(row.Ref, out ConnectionDetailViewModel? again))
            {
                again.Fold();
                Detail = again;
                again.Show(row, opened: true);
            }
            else
            {
                Detail = _opened[row.Ref] = new ConnectionDetailViewModel(this, row);
            }
        }

        MarkSelection();
    }

    /// <param name="byItself">Not by a press of the user's: it takes the place of what they looked at.</param>
    private void OpenFile(ConnectionGroup group, bool byItself)
    {
        if (File?.ProjectId == group.ProjectId)
        {
            File!.Show(group, byItself);
        }
        else
        {
            bool replaces = Detail?.Ref is { } open && open.ProjectId == group.ProjectId && group.Connections.All(row => row.Ref != open);
            LeaveFile();
            Detail?.Leave();
            File = new ConnectionFileViewModel(this, group, byItself);
            Detail = null;
            if (byItself && File.IsWithheld)
            {
                File.AnnounceNew();
            }
            else if (replaces)
            {
                ConnectionFileRow row = Groups.SelectMany(each => each.FileRows).Single(each => each.ProjectId == group.ProjectId);
                Announce($"{File.Title}: {row.State}" + (row.Reason.Length > 0 ? $". {row.Reason}" : string.Empty));
            }
        }

        MarkSelection();
    }

    private void LeaveFile()
    {
        File?.Leave();
        File = null;
    }

    private void MarkSelection()
    {
        foreach (ConnectionListRow row in Groups.SelectMany(group => group.Rows))
        {
            row.IsSelected = ShowsDetail && row.Ref == Detail?.Ref;
        }

        foreach (ConnectionFileRow row in Groups.SelectMany(group => group.FileRows))
        {
            row.IsSelected = ShowsFile && row.ProjectId == File?.ProjectId;
        }
    }

    /// <summary>The user goes elsewhere: what they were to be taken to is let go.</summary>
    private void Moved()
    {
        _moves++;
        (_wanted, _wantedFile) = (null, null);
        IsOnLeft = false;
        CloseImport();
    }

    /// <summary>
    /// The page is to be at <paramref name="connection"/>, or at the file of <paramref name="projectId"/>, by their stored ids; at what it was at, when they are gone. Nothing
    /// is started or accepted by it, and no button gets the keyboard.
    /// </summary>
    internal void Seek(ConnectionRef? connection, string? projectId)
    {
        Moved();
        LeaveAdd();
        Say(null);
        (_wanted, _wantedFile) = (connection, projectId);
        if (_subscription is null || _state is not { } state)
        {
            return;
        }

        (_wanted, _wantedFile) = (null, null);
        if (state.Groups.SelectMany(group => group.Connections).FirstOrDefault(row => row.Ref == connection) is { } there)
        {
            Open(there);
        }
        else if (projectId is not null && state.Groups.FirstOrDefault(group => group.ProjectId == projectId) is { File: not null } file)
        {
            OpenFile(file, byItself: true);
        }
    }

    private void Select(ConnectionListRow row)
    {
        Moved();
        LeaveAdd();
        Say(null);
        Open(row.Row);
    }

    private void SelectFile(ConnectionFileRow row)
    {
        Moved();
        LeaveAdd();
        Say(null);
        OpenFile(row.Group, byItself: false);
    }

    /// <summary>What was typed in the form stays, but for the values.</summary>
    private void LeaveAdd()
    {
        if (IsAdding)
        {
            Add.Leave();
            IsAdding = false;
        }
    }

    /// <summary>Not now: the question goes, and stays in the list.</summary>
    internal void CloseFile(ConnectionFileViewModel file)
    {
        Moved();
        Say(null);
        Open(Groups.SelectMany(group => group.Rows).FirstOrDefault()?.Row);
        FocusAsked?.Invoke(ConnectionsFocus.FileRow, file.ProjectId);
    }

    /// <summary>The file is accepted: the page goes to its first connection, now or when the engine tells of it. The keyboard goes to the list, where a second press starts nothing.</summary>
    internal void Accepted(string projectId, string? first)
    {
        FocusAsked?.Invoke(ConnectionsFocus.FileRow, projectId);
        Announce(ConnectionSentences.Accepted);
        ConnectionRef? connection = first is null ? null : new ConnectionRef(projectId, first);
        if (_state?.Groups.SelectMany(group => group.Connections).FirstOrDefault(row => row.Ref == connection) is { } there)
        {
            Open(there);
        }
        else
        {
            _wanted = connection;
        }
    }

    /// <summary>What a connection is called: with its project's name, when it is one's.</summary>
    internal string Called(ConnectionRef connection) => ConnectionSentences.Called(connection, ProjectNameOf(connection.ProjectId));

    /// <summary>As drawn; null when it isn't known.</summary>
    internal string? ProjectNameOf(string? projectId) => projectId is null ? null
        : _state?.Groups.FirstOrDefault(group => group.ProjectId == projectId)?.ProjectName ?? _state?.Projects.FirstOrDefault(project => project.Id == projectId)?.Name;

    internal IReadOnlyList<ConnectionProject> Projects => _state?.Projects ?? [];

    // --- adding

    [RelayCommand(CanExecute = nameof(CanChange))]
    private void OpenAdd()
    {
        Say(null);
        Moved();
        Detail?.Leave();
        Add.Opened();
        IsAdding = true;
        MarkSelection();
        FocusAsked?.Invoke(ConnectionsFocus.AddForm, null);
    }

    internal void CancelAdd()
    {
        CloseAdd();
        FocusAsked?.Invoke(ConnectionsFocus.AddButton, null);
    }

    private void CloseAdd()
    {
        Moved();
        IsAdding = false;
        Add.Clear();
        MarkSelection();
    }

    /// <summary>It was added: the page goes to it, now or when the engine tells of it.</summary>
    internal void Added(ConnectionRef connection)
    {
        CloseAdd();
        _wanted = connection;
        if (_state?.Groups[0].Connections.FirstOrDefault(row => row.Ref == connection) is { } there)
        {
            _wanted = null;
            Open(there);
        }

        FocusAsked?.Invoke(ConnectionsFocus.StartButton, connection);
    }

    // --- the file and the keychain

    /// <summary>Opens the user's connections file, by the path the engine gave and no other (AC-10).</summary>
    [RelayCommand(AllowConcurrentExecutions = true)]
    private async Task OpenFileAsync()
    {
        if (_state?.Groups[0] is not { Path: string path } users)
        {
            return;
        }

        bool opened = _services.Files is { } files && await Task.Run(() => files.OpenAsync(path, CancellationToken.None)).ConfigureAwait(false);
        if (!opened)
        {
            _services.Ui.Post(() => Say(ConnectionSentences.NotOpened(users.Path)));
        }
    }

    /// <summary>The keychain's prompt, on this press only (AC-3).</summary>
    [RelayCommand(AllowConcurrentExecutions = true)]
    private Task LookAgainAsync()
    {
        IConnectionSettings settings = _services.Settings;
        return _look.Run(() => Task.Run(async () =>
        {
            try
            {
                await settings.LookAgainAsync(mayPrompt: true, CancellationToken.None).ConfigureAwait(false);
            }
#pragma warning disable CA1031 // The state goes on saying what is wrong with the keychain.
            catch (Exception exception)
#pragma warning restore CA1031
            {
                Subscription.Faulted?.Invoke(exception);
            }
        }));
    }

    private Task DeleteLeftoverAsync(ConnectionLeftoverRow row)
    {
        ConnectionLeftover left = row.Leftover;
        int at = Leftovers.IndexOf(row);
        SeenConnection seen = See(left.Connection);
        return AskAsync(DeleteValueRequest(row.Text, cutsOff: false), yes: 1, () => ChangeAsync(seen, (settings, _) => settings.DeleteValueAsync(left.Connection, left.Name, CancellationToken.None), change =>
        {
            if (!change.IsDone)
            {
                return;
            }

            // The engine's state follows. The row goes now, so that the focus isn't given to what is about to go.
            Leftovers.Remove(row);
            _leftPresses.Restart();
            LeftChanged();
            AskFocus(ConnectionsFocus.Leftover, Leftovers.Count == 0 ? null : Leftovers[Math.Clamp(at, 0, Leftovers.Count - 1)], seen);
        }), seen);
    }

    private Task SignOutLeftAsync(ConnectionSignInLeftRow row)
    {
        int at = SignInsLeft.IndexOf(row);
        SeenConnection seen = See(row.Left.Connection);
        return SignOutAsync(seen, () => AskFocus(ConnectionsFocus.Leftover, SignInsLeft.Skip(Math.Max(at, 0)).Concat(SignInsLeft).FirstOrDefault(left => left.CanSignOut && !ReferenceEquals(left, row)), seen));
    }

    /// <summary>Has the access deleted here. That it wasn't is said with what follows from it: the state can't say that of a run that isn't there yet.</summary>
    /// <remarks>At once: the engine withholds the access from then on, and a change before this one can wait for the keychain for as long as the user likes.</remarks>
    /// <param name="done">Run when it was.</param>
    internal Task SignOutAsync(SeenConnection seen, Action? done = null)
    {
        if (_services.SignIn is not { } signIn || seen.Connection is not { } connection)
        {
            return Task.CompletedTask;
        }

        // Another press while it waits is the same one, wherever on the page it was made.
        if (!_signingOut.Add(connection))
        {
            LetGo(seen);
            return Task.CompletedTask;
        }

        // The user changed their mind since: a sign-in that hasn't been asked for yet isn't asked for after this.
        foreach (SeenConnection waiting in _waiting.Where(waiting => waiting.IsSignIn && waiting.Connection == connection))
        {
            waiting.IsDropped = true;
        }

        Task asked = ChangeAsync(seen, (_, _) => signIn.SignOutAsync(connection, CancellationToken.None), change =>
        {
            _signingOut.Remove(connection);
            ShowSignIn(connection);
            SayOf(change, connection, change.Outcome == ConnectionChangeOutcome.NotSaved ? SignInSentences.NotSignedOut : string.Empty);
            if (change.IsDone)
            {
                done?.Invoke();
            }
        }, quiet: true, atOnce: true);
        if (Detail is { } detail && detail.Ref == connection)
        {
            detail.SignIn.Forget();
        }

        ShowSignIn(connection);
        return asked;
    }

    /// <summary>A Sign out that waits for the keychain; until it is answered a sign-in isn't offered.</summary>
    internal bool IsSigningOut(ConnectionRef connection) => _signingOut.Contains(connection);

    /// <summary>Draws the connection's page anew, when that is what is open.</summary>
    private void ShowSignIn(ConnectionRef connection)
    {
        if (Detail is { } detail && detail.Ref == connection)
        {
            detail.Show(detail.Row);
        }
    }

    /// <summary>The question before a value is deleted, wherever it is listed.</summary>
    internal static DialogRequest DeleteValueRequest(string value, bool cutsOff) => new(
        ConnectionSentences.DeleteValueTitle,
        [new DialogRun(value, DialogRunStyle.Literal), new DialogRun(ConnectionSentences.DeleteValueBody)],
        cutsOff ? [[new DialogRun(ConnectionSentences.CutsOff)]] : [],
        [new DialogButton(ConnectionSentences.Cancel, DialogButtonKind.Ghost), new DialogButton(ConnectionSentences.Delete, DialogButtonKind.Danger)],
        FocusedButton: 0,
        CancelButton: 0);

    // --- a change

    /// <summary>Says what came of a press, on the page and, while that is on screen, to the screen reader; null clears it.</summary>
    /// <param name="about">The connection it is about, named when it isn't the one that is open.</param>
    internal void Say(string? problem, bool inFile = false, ConnectionRef? about = null)
    {
        ImportDone = string.Empty;
        bool named = !string.IsNullOrEmpty(problem) && about is not null && (IsAdding || IsOnLeft || Import is not null || Detail?.Ref != about);
        Problem = named ? $"{Called(about!)}: {problem}" : problem ?? string.Empty;
        ProblemIsInFile = inFile && HasProblem;
        if (HasProblem && _subscription is not null)
        {
            Announced?.Invoke(Problem);
        }
    }

    /// <summary>Says what a change left undone, if anything.</summary>
    /// <param name="more">Said after it.</param>
    internal void SayOf(ConnectionChange change, ConnectionRef? about, string more = "")
    {
        string said = ConnectionSentences.Of(change);
        if (said.Length > 0)
        {
            Say(more.Length > 0 ? $"{said} {more}" : said, change.Outcome is ConnectionChangeOutcome.FormNotChangeable or ConnectionChangeOutcome.FileHasProblem && about is null or { IsUsers: true }, about);
        }
    }

    internal void Announce(string text) => Announced?.Invoke(text);

    /// <param name="seen">What the press was made on: when the user has gone elsewhere since, the focus is left where it is.</param>
    internal void AskFocus(ConnectionsFocus focus, object? item = null, SeenConnection? seen = null)
    {
        if (seen is null || IsStill(seen))
        {
            FocusAsked?.Invoke(focus, item);
        }
    }

    /// <summary>The page shows what it showed at the press: the user opened nothing else and didn't leave.</summary>
    internal bool IsStill(SeenConnection seen) => seen.Moves == _moves;

    /// <summary>Goes up each time the user opens something else or leaves.</summary>
    internal int Moves => _moves;

    /// <summary>
    /// Takes down what the user sees at a press, for <see cref="ChangeAsync"/>. Every one goes to that, or to <see cref="AskAsync"/> first. Call on the UI thread.
    /// </summary>
    /// <param name="about">The connection the change is about, if one that is there.</param>
    /// <param name="row">As it is drawn; null where it doesn't matter what it runs, as for a value's deletion.</param>
    /// <param name="project">For a change of a project's file itself, the project.</param>
    /// <param name="sendsKey">A key is kept for a web server by it: that is for the address the user saw, and for no other, also when the user changed it meanwhile.</param>
    internal SeenConnection See(ConnectionRef? about = null, ConnectionRow? row = null, string? project = null, bool sendsKey = false)
    {
        string? file = about?.ProjectId ?? project;
        SeenConnection seen = new(about, file, file is null ? _version : _state?.Groups.FirstOrDefault(group => group.ProjectId == file)?.Version ?? string.Empty, row, _moves) { IsForThisAddress = sendsKey && row?.Web is not null };
        _waiting.Add(seen);
        return seen;
    }

    /// <summary>
    /// Asks the engine for a change, once those asked for before it are answered. It is given the version the user saw, or what Saffron's own changes
    /// made of that since; and it isn't asked at all when the connection runs another command by then, unless the user made that change too.
    /// <paramref name="then"/> runs on the UI thread with the answer, after what the page makes of it. The task never fails: neither does a later change.
    /// Call on the UI thread.
    /// </summary>
    /// <param name="quiet"><paramref name="then"/> says what is to be said, so the page doesn't.</param>
    /// <param name="atOnce">It waits for no change before it; those after it wait for it all the same. Only for one that goes by no version of the file.</param>
    internal Task ChangeAsync(SeenConnection seen, Func<IConnectionSettings, string, Task<ConnectionChange>> change, Action<ConnectionChange>? then = null, bool quiet = false, bool atOnce = false)
    {
        // The last press's; what comes of this one is said when it is known, and isn't cleared by one that waited behind it.
        Say(null);
        Task before = _last;
        Task asked = Task.Run(async () =>
        {
            if (!atOnce)
            {
                await before.ConfigureAwait(false);
            }

            try
            {
                string? version = await OnUiAsync(() => TakeUp(seen)).ConfigureAwait(false);
                ConnectionChange answer = version is null
                    ? new ConnectionChange(ConnectionChangeOutcome.FileChanged)
                    : await AskEngineAsync(change, version).ConfigureAwait(false);
                await OnUiAsync(() =>
                {
                    Guarded(() => Took(answer, seen, quiet, wasAsked: version is not null));
                    Guarded(() => then?.Invoke(answer));
                    return true;
                }).ConfigureAwait(false);
            }
#pragma warning disable CA1031 // The changes after this one go on.
            catch (Exception exception)
#pragma warning restore CA1031
            {
                Subscription.Faulted?.Invoke(exception);
            }
        });
        _last = atOnce ? Task.WhenAll(before, asked) : asked;
        return asked;
    }

    /// <summary>What a change asked for now would wait for.</summary>
    internal Task Before => _last;

    /// <summary>The version to ask with; null when the connection isn't run as the user saw it.</summary>
    private string? TakeUp(SeenConnection seen)
    {
        _waiting.Remove(seen);
        ConnectionRow? now = !seen.HasRow ? null : _state?.Groups.SelectMany(group => group.Connections).FirstOrDefault(row => row.Ref == seen.Connection);
        return now is null || seen.Runs(now) ? seen.Version : null;
    }

    private async Task<ConnectionChange> AskEngineAsync(Func<IConnectionSettings, string, Task<ConnectionChange>> change, string version)
    {
        try
        {
            return await change(_services.Settings, version).ConfigureAwait(false);
        }
#pragma warning disable CA1031 // Any failure of the engine's becomes the sentence on the page; nothing of it is shown.
        catch (Exception exception)
#pragma warning restore CA1031
        {
            Subscription.Faulted?.Invoke(exception);
            return new ConnectionChange(ConnectionChangeOutcome.NotSaved);
        }
    }

    private static void Guarded(Action act)
    {
        try
        {
            act();
        }
#pragma warning disable CA1031 // Whoever listens to the page can fail; the rest of the answer counts all the same.
        catch (Exception exception)
#pragma warning restore CA1031
        {
            Subscription.Faulted?.Invoke(exception);
        }
    }

    /// <summary>The user's own new command or address is in the file: what waits behind it was pressed for that one. The engine's state follows.</summary>
    /// <param name="change">What it did to how the connection is run.</param>
    internal void TookRun(SeenConnection seen, Func<ConnectionRow, ConnectionRow> change)
    {
        // Theirs first: what the user saw is compared with it.
        foreach (SeenConnection other in _waiting.Where(other => other.Connection == seen.Connection && other.SawTheSame(seen)).ToArray())
        {
            other.Take(change);
        }

        if (_state is { } state)
        {
            _state = state with
            {
                Groups = [state.Groups[0] with { Connections = [.. state.Groups[0].Connections.Select(row => row.Ref == seen.Connection && seen.Runs(row) ? change(row) : row)] }, .. state.Groups.Skip(1)],
            };
        }

        foreach (ConnectionListRow row in Groups.SelectMany(group => group.Rows).Where(row => row.Ref == seen.Connection && seen.Runs(row.Row)))
        {
            row.Row = change(row.Row);
        }
    }

    /// <param name="wasAsked">False when the engine wasn't: what was held back for being older than Saffron's own change still is.</param>
    private void Took(ConnectionChange answer, SeenConnection seen, bool quiet, bool wasAsked)
    {
        // A project's file is never written, so its version is only ever what the engine tells.
        string given = seen.Version;
        if (seen.File is null && answer.Version is string made && made != given)
        {
            foreach (SeenConnection other in _waiting.Where(other => other.File is null && other.Version == given))
            {
                other.Version = made;
            }
        }

        // With another version drawn since, the engine has told the page of this change or a later one already.
        if (seen.File is null && answer.Version is string version && version != given && _version == given)
        {
            _superseded.Add(given);
            _superseded.Remove(version);
            _version = version;
        }

        if (wasAsked && seen.File is null && answer.Outcome == ConnectionChangeOutcome.FileChanged)
        {
            // What was held back for being older than Saffron's own change is what the file is again.
            _superseded.Clear();
            if (_withheld is { } state)
            {
                Take(state);
            }
        }

        if (!quiet)
        {
            SayOf(answer, seen.Connection);
        }
    }

    /// <summary>
    /// Shows a dialog and, for <paramref name="yes"/>, does what it asked about, on the UI thread. Call on the UI thread.
    /// </summary>
    /// <param name="seen">What the user saw when it was asked, which the change is for.</param>
    internal async Task AskAsync(DialogRequest request, int yes, Func<Task> then, SeenConnection seen)
    {
        if (await _services.Dialogs.ShowAsync(request).ConfigureAwait(false) == yes)
        {
            await (await OnUiAsync(then).ConfigureAwait(false)).ConfigureAwait(false);
        }
        else
        {
            await OnUiAsync(() =>
            {
                LetGo(seen);
                return true;
            }).ConfigureAwait(false);
        }
    }

    /// <summary>How many presses wait for their turn.</summary>
    internal int Waiting => _waiting.Count;

    /// <summary>The press comes to nothing.</summary>
    internal void LetGo(SeenConnection seen) => _waiting.Remove(seen);

    internal Task<T> OnUiAsync<T>(Func<T> act)
    {
        TaskCompletionSource<T> done = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _services.Ui.Post(() =>
        {
            try
            {
                done.TrySetResult(act());
            }
#pragma warning disable CA1031 // Handed to the one who waits for it.
            catch (Exception exception)
#pragma warning restore CA1031
            {
                done.TrySetException(exception);
            }
        });
        return done.Task;
    }
}

/// <summary>
/// What the user saw of a connection at a press: the file's version, and the command it ran or the address it had. A press can wait behind others; only Saffron's own
/// changes take what was seen on, so that what another program did to the file meanwhile is never taken for it. Used on the UI thread only.
/// </summary>
internal sealed class SeenConnection(ConnectionRef? connection, string? file, string version, ConnectionRow? row, int moves)
{
    public ConnectionRef? Connection { get; } = connection;

    /// <summary>The project whose file it is; null for the user's own.</summary>
    public string? File { get; } = file;

    public string Version { get; set; } = version;

    // Null when it doesn't matter how it is run.
    private ConnectionRow? _row = row;

    public bool HasRow => _row is not null;

    /// <summary>It is a press of Sign in, which a Sign out after it takes back while it waits.</summary>
    public bool IsSignIn { get; set; }

    public bool IsDropped { get; set; }

    /// <summary>It isn't taken on by the user's own change of address either: a key goes only to the address that was beside it (feature 0042, F-1).</summary>
    public bool IsForThisAddress { get; init; }

    /// <summary>What the user had opened and left until then.</summary>
    public int Moves { get; } = moves;

    public bool Runs(ConnectionRow row) => _row is not null && RunAlike(_row, row);

    public bool SawTheSame(SeenConnection other) => _row is not null && other.Runs(_row);

    public void Take(Func<ConnectionRow, ConnectionRow> change) => _row = _row is null || IsForThisAddress ? _row : change(_row);

    /// <summary>The same program with the same arguments, or the same web server: all of its address.</summary>
    public static bool RunAlike(ConnectionRow one, ConnectionRow other) =>
        one.Command == other.Command && one.Arguments.SequenceEqual(other.Arguments, StringComparer.Ordinal) && one.Web?.Address == other.Web?.Address;
}

/// <summary>
/// One run at a time of what a button asks for: a press meanwhile is the same press, unless it is for something else. The button itself stays enabled,
/// since one that goes dead under the keyboard's focus loses it.
/// </summary>
internal sealed class Once
{
    private Task _run = Task.CompletedTask;
    private object? _what;

    /// <param name="what">What the press is for, such as the text in the fields.</param>
    public Task Run(Func<Task> act, object? what = null)
    {
        if (!_run.IsCompleted && Equals(what, _what))
        {
            return _run;
        }

        _what = what;
        return _run = act();
    }
}

/// <summary>Brings a drawn list up to date in place, so that what has the keyboard's focus or a text in it stays.</summary>
internal static class Listed
{
    public static void Sync<TRow, TModel>(ObservableCollection<TRow> rows, IReadOnlyList<TModel> models, Func<TRow, TModel, bool> same, Func<TModel, TRow> make, Action<TRow, TModel>? show = null)
    {
        for (int index = 0; index < models.Count; index++)
        {
            TModel model = models[index];
            int at = index;
            while (at < rows.Count && !same(rows[at], model))
            {
                at++;
            }

            if (at == rows.Count)
            {
                rows.Insert(index, make(model));
                continue;
            }

            if (at != index)
            {
                TRow row = rows[at];
                rows.RemoveAt(at);
                rows.Insert(index, row);
            }

            show?.Invoke(rows[index], model);
        }

        while (rows.Count > models.Count)
        {
            rows.RemoveAt(rows.Count - 1);
        }
    }
}
