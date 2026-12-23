using System.Collections.ObjectModel;
using System.Runtime.CompilerServices;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Saffron.Contracts.Common;
using Saffron.Contracts.Connections;
using Saffron.Contracts.Input;
using Saffron.Contracts.Threads;
using Saffron.Contracts.Windowing;
using Saffron.UI.Controls;
using Saffron.UI.Infrastructure;

namespace Saffron.UI.Settings;

/// <summary>What the Connections page is given by its head.</summary>
/// <param name="Threads">Where the agents to choose from come from.</param>
/// <param name="Files">Opens the connections file; null when the head can't, and the page then says where the file is.</param>
public sealed record ConnectionsServices(IConnectionSettings Settings, IThreadService Threads, DialogPresenter Dialogs, IKeyboardService Keyboard, IUiDispatcher Ui, IFileOpener? Files = null);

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
}

/// <summary>
/// Settings, Connections (Connections.dc.html; feature 0040): the user's connections, and what one of them runs, is given, offers and is given to.
/// The engine is asked and answers off the UI thread, one change after the other. Each carries the version of the file the page shows, or of
/// Saffron's own last change to it, so nothing is changed that the user didn't see.
/// </summary>
public sealed partial class ConnectionsViewModel : ObservableObject
{
    private readonly ConnectionsServices _services;

    /// <summary>The versions Saffron's own changes took the file on from: a state that still has one was read before them.</summary>
    private readonly HashSet<string> _superseded = new(StringComparer.Ordinal);

    private readonly Once _look = new();
    private Subscription? _subscription;
    private Task _last = Task.CompletedTask;
    private string _version = string.Empty;
    private ConnectionsState? _state;
    private ConnectionsState? _withheld;
    private ConnectionRef? _wanted;

    public ConnectionsViewModel(ConnectionsServices services)
    {
        ArgumentNullException.ThrowIfNull(services);
        _services = services;
        Add = new ConnectionAddViewModel(this);
    }

    /// <summary>A sentence for the screen reader. Raised on the UI thread.</summary>
    public event Action<string>? Announced;

    /// <summary>Where focus belongs now, and the item it is about. Raised on the UI thread.</summary>
    public event Action<ConnectionsFocus, object?>? FocusAsked;

    public string Title { get; } = SettingsViewModel.ConnectionsSection;

    public ConnectionAddViewModel Add { get; }

    /// <summary>The user's own first, then a project's under its name (feature 0040, stream C).</summary>
    public ObservableCollection<ConnectionListGroup> Groups { get; } = [];

    /// <summary>What is wrong in the files, each with its line.</summary>
    public ObservableCollection<ConnectionFileNotice> FileProblems { get; } = [];

    /// <summary>Values that are kept with nothing to use them.</summary>
    public ObservableCollection<ConnectionLeftoverRow> Leftovers { get; } = [];

    public bool HasLeftovers => Leftovers.Count > 0;

    /// <summary>The connection on the page; null when there is none.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsDetail), nameof(ShowsNone))]
    public partial ConnectionDetailViewModel? Detail { get; private set; }

    /// <summary>The Add form is on the page, in place of a connection.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsDetail), nameof(ShowsNone))]
    public partial bool IsAdding { get; private set; }

    /// <summary>The engine has said how things stand.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsNone), nameof(Waiting), nameof(ShowsWaiting))]
    public partial bool IsRead { get; private set; }

    /// <summary>The engine couldn't say how things stand.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Waiting), nameof(ShowsWaiting))]
    public partial bool IsUnread { get; private set; }

    public bool ShowsDetail => !IsAdding && Detail is not null;

    public bool ShowsNone => !IsAdding && IsRead && Detail is null;

    public bool ShowsWaiting => !IsRead;

    public string Waiting => IsUnread ? ConnectionSentences.CouldNotRead : ConnectionSentences.Reading;

    /// <summary>The user's file has no mistake, so it can be changed.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(OpenAddCommand))]
    public partial bool CanChange { get; private set; }

    /// <summary>False where no server can be started on this system.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CannotRun), nameof(HasNotices))]
    public partial bool CanRun { get; private set; } = true;

    public bool CannotRun => !CanRun;

    /// <summary>There is something to say over what is open.</summary>
    public bool HasNotices => CannotRun || HasFileProblems || HasKeychainProblem || HasProblem;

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
        _superseded.Clear();
        _subscription = Subscription.Start(ReadAsync, _services.Ui, Take);
    }

    /// <summary>The page left the screen: nothing is read for it any more, and nothing typed as a value stays in it.</summary>
    public void Hide()
    {
        _subscription?.Dispose();
        _subscription = null;
        Detail?.Leave();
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
            IsUnread = true;
            return;
        }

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

        // The user's only: a project's group and its question are stream C's.
        Listed.Sync(Groups, [users], (group, now) => group.ProjectId == now.ProjectId, now => new ConnectionListGroup(now.ProjectId, Select));
        Groups[0].Show(users);
        Listed.Sync(FileProblems, users.Problems, (notice, problem) => notice.Problem == problem, problem => new ConnectionFileNotice(problem, ConnectionSentences.FileProblem(users.ShownPath, problem)));
        Listed.Sync(Leftovers, state.Leftovers, (row, left) => row.Leftover == left, left => new ConnectionLeftoverRow(left, DeleteLeftoverAsync));
        OnPropertyChanged(nameof(HasFileProblems));
        OnPropertyChanged(nameof(HasNotices));
        OnPropertyChanged(nameof(HasLeftovers));

        ConnectionRow? wanted = _wanted is { } just ? users.Connections.FirstOrDefault(row => row.Ref == just) : null;
        ConnectionRow? shown = wanted
            ?? (Detail is { } detail ? users.Connections.FirstOrDefault(row => row.Ref == detail.Ref) : null)
            ?? (users.Connections is [ConnectionRow first, ..] ? first : null);
        if (wanted is not null)
        {
            _wanted = null;
        }

        Open(shown);
        IsUnread = false;
        IsRead = true;
    }

    private void Open(ConnectionRow? row)
    {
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
            Detail = new ConnectionDetailViewModel(this, row);
        }

        MarkSelection();
    }

    private void MarkSelection()
    {
        foreach (ConnectionListRow row in Groups.SelectMany(group => group.Rows))
        {
            row.IsSelected = !IsAdding && row.Ref == Detail?.Ref;
        }
    }

    private void Select(ConnectionListRow row)
    {
        CloseAdd();
        Say(null);
        Open(row.Row);
    }

    // --- adding

    [RelayCommand(CanExecute = nameof(CanChange))]
    private void OpenAdd()
    {
        Say(null);
        Detail?.Leave();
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

    private Task DeleteLeftoverAsync(ConnectionLeftover left) => ChangeAsync((settings, _) => settings.DeleteValueAsync(left.Connection, left.Name, CancellationToken.None));

    // --- a change

    /// <summary>Says what came of a press, on the page and to the screen reader; null clears it.</summary>
    internal void Say(string? problem, bool inFile = false)
    {
        Problem = problem ?? string.Empty;
        ProblemIsInFile = inFile && HasProblem;
        if (HasProblem)
        {
            Announced?.Invoke(Problem);
        }
    }

    internal void Announce(string text) => Announced?.Invoke(text);

    internal void AskFocus(ConnectionsFocus focus, object? item = null) => FocusAsked?.Invoke(focus, item);

    /// <summary>
    /// Asks the engine for a change, once those asked for before it are answered. It is given the version the file has by then for the page.
    /// <paramref name="then"/> runs on the UI thread with the answer, together with what the page makes of it. Call on the UI thread.
    /// </summary>
    /// <param name="quiet"><paramref name="then"/> says what wasn't done, so the page doesn't.</param>
    internal Task ChangeAsync(Func<IConnectionSettings, string, Task<ConnectionChange>> change, Action<ConnectionChange>? then = null, bool quiet = false)
    {
        Task before = _last;
        return _last = Task.Run(async () =>
        {
            await before.ConfigureAwait(false);
            string version = await OnUiAsync(() => _version).ConfigureAwait(false);
            ConnectionChange answer;
            try
            {
                answer = await change(_services.Settings, version).ConfigureAwait(false);
            }
#pragma warning disable CA1031 // Any failure of the engine's becomes the sentence on the page; nothing of it is shown.
            catch (Exception exception)
#pragma warning restore CA1031
            {
                Subscription.Faulted?.Invoke(exception);
                answer = new ConnectionChange(ConnectionChangeOutcome.NotSaved);
            }

            await OnUiAsync(() =>
            {
                Took(answer, version, quiet);
                then?.Invoke(answer);
                return true;
            }).ConfigureAwait(false);
        });
    }

    /// <param name="given">The version the change was asked for with.</param>
    private void Took(ConnectionChange answer, string given, bool quiet)
    {
        // With another version drawn since, the engine has told the page of this change or a later one already.
        if (answer.Version is string version && version != given && _version == given)
        {
            _superseded.Add(given);
            _superseded.Remove(version);
            _version = version;
        }

        if (answer.Outcome == ConnectionChangeOutcome.FileChanged)
        {
            // What was held back for being older than Saffron's own change is what the file is again.
            _superseded.Clear();
            if (_withheld is { } state)
            {
                Take(state);
            }
        }

        string said = quiet && !answer.IsDone ? string.Empty : ConnectionSentences.Of(answer);
        Say(said, answer.Outcome is ConnectionChangeOutcome.FormNotChangeable or ConnectionChangeOutcome.FileHasProblem);
    }

    /// <summary>Shows a dialog and, for <paramref name="yes"/>, does what it asked about, on the UI thread. Call on the UI thread.</summary>
    internal async Task AskAsync(DialogRequest request, int yes, Func<Task> then)
    {
        if (await _services.Dialogs.ShowAsync(request).ConfigureAwait(false) == yes)
        {
            await (await OnUiAsync(then).ConfigureAwait(false)).ConfigureAwait(false);
        }
    }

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
/// One run at a time of what a button asks for: a press meanwhile is the same press. The button itself stays enabled, since one that goes dead under
/// the keyboard's focus loses it.
/// </summary>
internal sealed class Once
{
    private Task _run = Task.CompletedTask;

    public Task Run(Func<Task> act) => _run.IsCompleted ? _run = act() : _run;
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
