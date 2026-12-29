using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Saffron.Contracts.Input;
using Saffron.Contracts.Shells;
using Saffron.Contracts.Threads;
using Saffron.UI.Controls;
using Saffron.UI.Infrastructure;
using Saffron.UI.Threads;

namespace Saffron.UI.Terminal;

/// <summary>One of the drawer's two places. Without Split only the active one is seen.</summary>
public enum DrawerPane
{
    /// <summary>A shell's.</summary>
    Left,

    /// <summary>The commands', or in Split another shell's.</summary>
    Right,
}

/// <summary>What a window keeps of where a thread's shells are in the drawer. The shells themselves are the engine's. UI thread only.</summary>
public sealed class ShellPlaces
{
    internal ShellId? Left { get; set; }

    /// <summary>Null: the commands.</summary>
    internal ShellId? Right { get; set; }

    internal bool IsSplit { get; set; }

    internal DrawerPane Active { get; set; } = DrawerPane.Right;

    /// <summary>The shell last seen in the open drawer.</summary>
    internal ShellId? LastSeen { get; set; }

    /// <summary>"Take over in the terminal" opened or showed a shell, and one has run ever since.</summary>
    internal bool TakenOver { get; set; }

    /// <summary>The Changes panel has said that the user's own changes show there too (AC-21).</summary>
    internal bool ChangesNoted { get; set; }

    /// <summary>How far each shell's notice of lines that were let go has come: it comes once for each (DQ-452).</summary>
    internal Dictionary<ShellId, ShellCut> Cuts { get; } = [];
}

/// <summary>A shell's notice that its oldest lines were let go.</summary>
internal sealed class ShellCut
{
    /// <summary>A screen reader has been told.</summary>
    internal bool IsSaid { get; set; }

    /// <summary>The user has read it.</summary>
    internal bool IsDismissed { get; set; }
}

/// <summary>
/// The user's own shells in a thread's drawer (feature 0045, stream C): their tabs, which of them is in view, and the questions before one opens, gets a text or closes. A shell starts only
/// from what the user presses (AC-1), and nothing here gives one the keys but what they pressed for (AC-10a). No folder, program's name, command or pasted text is ever in a log or an exception.
/// </summary>
public sealed partial class ShellsViewModel : ObservableObject, IDisposable
{
    private static readonly ShellSize UsualSize = new(80, 24);
    private static readonly KeyChord Escape = new(KeyModifiers.None, KeyNames.Escape);

    private readonly ThreadServices _services;
    private readonly IUserShells? _shells;
    private readonly ThreadId _thread;
    private readonly ShellPlaces _places;
    private readonly CancellationToken _stopped;
    private Subscription? _tabs;

    // A shell the user asked for whose tab hasn't come yet.
    private ShellId? _due;

    // Where the keys were as the user pressed for it, or where the closing of its question put them back: only from there does the shell get them.
    private object? _keysWere;

    // The shell that "Take over in the terminal" opened, until its tab is there.
    private ShellId? _takenBy;

    // The shell with a command on its prompt, until its tab is there to hold back a Return.
    private ShellId? _placed;

    // One question or start at a time: a second press while the first is under way is no second shell.
    private bool _isAsking;
    private IDisposable? _menuEscape;

    // The Escape that closed the menu, while it is held.
    private IDisposable? _heldEscape;
    private bool _isSeen;
    private bool _hasCommands;

    // Which tabs there are comes from two streams; until both have said, where the user was is left as it is.
    private bool _isLoaded;
    private bool _commandsAreKnown;

    public ShellsViewModel(ThreadServices services, ThreadId thread, ShellPlaces places, CancellationToken stopped)
    {
        ArgumentNullException.ThrowIfNull(services);
        _services = services;
        _shells = services.Shells is { IsSupported: true } shells ? shells : null;
        _thread = thread;
        _places = places;
        _stopped = stopped;
        CloseGuard = new CardPointerGuard(services.Time, services.Keyboard);
        CloseGuard.Arm(0);
    }

    /// <summary>The thread is shown: its shells' tabs are followed from now on.</summary>
    public void Activate()
    {
        if (_shells is { } shells)
        {
            _tabs ??= Subscription.Start(token => shells.ObserveAsync(_thread, token), _services.Ui, Take);
        }
    }

    /// <summary>What the panes show changed, or which of them is active.</summary>
    public event Action? Arranged;

    /// <summary>The user pressed for a shell, which is in view now: it gets the keys.</summary>
    public event Action? KeysAsked;

    /// <summary>Where shells aren't supported, nothing offers one (AC-1).</summary>
    public bool IsSupported => _shells is not null;

    /// <summary>The thread's tabs have come, though there may be none.</summary>
    internal bool HasArrived => _isLoaded;

    public IShellScreens? Screens => IsSupported ? _services.ShellScreens : null;

    public ObservableCollection<ShellTabItem> Tabs { get; } = [];

    /// <summary>A tab's × that came under the pointer because the tabs moved takes no press at once.</summary>
    public CardPointerGuard CloseGuard { get; }

    /// <summary>The size a new shell starts at: the view's room.</summary>
    public ShellSize Room { get; set; } = UsualSize;

    /// <summary>Where the keys are now, for the view to say: the shell or the message they are typed in, or null. What the user waited for doesn't take them from where they went on typing.</summary>
    public Func<object?>? KeysAreIn { get; set; }

    /// <summary>What Saffron has to say of the shells; null for nothing. Never a question, and it takes no keys.</summary>
    [ObservableProperty]
    public partial ShellNotice? Said { get; private set; }

    public string Notice => Said?.Text ?? string.Empty;

    public bool HasNotice => Said is not null;

    public bool OffersCopy => Said?.Copy is not null;

    /// <summary>Where it stands: over the shell it is about, and with that one out of view at the place that is active.</summary>
    public DrawerPane NoticePlace =>
        Said?.Shell is not { } shell ? (ShowsCommands ? DrawerPane.Right : Active) : Left?.Id == shell ? DrawerPane.Left : Right?.Id == shell ? DrawerPane.Right : Active;

    /// <summary>A shell was opened in the thread since Saffron started.</summary>
    [ObservableProperty]
    public partial bool EverOpened { get; private set; }

    /// <summary>The shell in the left place; null without one in view.</summary>
    public ShellTabItem? Left => IsSplitShown || _places.Active == DrawerPane.Left ? Find(_places.Left) : null;

    /// <summary>The second shell of a Split; null without one in view.</summary>
    public ShellTabItem? Right => IsSplitShown ? Find(_places.Right) : null;

    /// <summary>The commands are in view, or what the drawer says when it has nothing.</summary>
    public bool ShowsCommands => IsSplitShown ? _places.Right is null : _places.Active == DrawerPane.Right;

    public DrawerPane Active => _places.Active;

    /// <summary>The window has room for two (AC-20): not while the right panel lies over the thread.</summary>
    public bool FitsSplit { get; private set; } = true;

    /// <summary>Two tabs are side by side.</summary>
    public bool IsSplitShown => _places.IsSplit && FitsSplit;

    /// <summary>Split is in the bar.</summary>
    public bool ShowsSplit => IsSupported && FitsSplit;

    /// <summary>Split can be pressed: there is a shell (DQ-403). Beside one with nothing else in the drawer, the other place offers to open another.</summary>
    public bool OffersSplit => FitsSplit && Tabs.Count > 0;

    /// <summary>Why it can't be; empty when it can.</summary>
    public string SplitTooltip => OffersSplit ? string.Empty : ShellSentences.SplitNeedsShell;

    public string SplitName => IsSplitShown ? ShellSentences.SplitOn : OffersSplit ? ShellSentences.Split : $"{ShellSentences.Split}. {ShellSentences.SplitNeedsShell}";

    /// <summary>A shell has run since "Take over in the terminal" opened or showed one (DQ-411).</summary>
    public bool IsTakenOver => _places.TakenOver && Tabs.Any(tab => tab.Tab.IsRunning);

    /// <summary>What a shell's menu offers.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<PopupMenuItem> Menu { get; private set; } = [];

    [ObservableProperty]
    public partial bool IsMenuOpen { get; private set; }

    /// <summary>The menu goes without a choice: what had the keyboard in it is about to go. Told whether by Escape, which gives the keys back to where they were (DQ-458).</summary>
    public event Action<bool>? MenuCloses;

    /// <summary>The last thing asked of the engine, for tests to await.</summary>
    internal Task Asked { get; private set; } = Task.CompletedTask;

    public void Dispose()
    {
        HideMenu();
        _heldEscape?.Dispose();
        _tabs?.Dispose();
    }

    /// <summary>A key held down since an earlier press.</summary>
    internal bool IsKeyHeld => _services.Keyboard.IsRepeat;

    /// <summary>The window's frames, for what is placed once it has been laid out.</summary>
    internal IPressTiming Frames => _services.Keyboard;

    /// <summary>Holds back a press of the pointer that wasn't for what is there now.</summary>
    internal CardPointerGuard NewGuard() => new(_services.Time, _services.Keyboard);

    /// <summary>A shell's menu (AC-13; DQ-400), always with the same items; one that is null has nothing to act on and is dimmed.</summary>
    public void OpenMenu(Action? copy, Action? paste, Action? selectAll, Action? send)
    {
        Menu =
        [
            Item(ShellSentences.Copy, copy, _services.Keyboard.Describe(ShellKeys.CopyChord)),
            Item(ShellSentences.Paste, paste, _services.Keyboard.Describe(ShellKeys.PasteChord)),
            Item(ShellSentences.SelectAll, selectAll),
            Item(TerminalSentences.SendSelection, send) with { StartsGroup = true },
        ];
        IsMenuOpen = true;
        _menuEscape ??= _services.Keyboard.Register(Escape, () =>
        {
            // One held since before the menu came neither closes it nor moves the keys (H-S15).
            if (!IsKeyHeld)
            {
                EscapeMenu();
            }

            return true;
        });

        PopupMenuItem Item(string text, Action? act, string? keys = null) => new(text, new RelayCommand(() =>
        {
            // First: it says where the keyboard goes before the row that has it is gone.
            act?.Invoke();
            HideMenu();
        }))
        {
            Keys = keys,
            IsEnabled = act is not null,
        };
    }

    [RelayCommand]
    public void CloseMenu() => CloseMenu(byEscape: false);

    /// <summary>Escape in the menu (DQ-458).</summary>
    internal void EscapeMenu()
    {
        CloseMenu(byEscape: true);
        KeepHeldEscape();
    }

    private void CloseMenu(bool byEscape)
    {
        if (IsMenuOpen)
        {
            MenuCloses?.Invoke(byEscape);
            HideMenu();
        }
    }

    // Held on, it is nobody's: on the bar it would leave the shell, and in the message or on a card do what Escape does there. In a shell the platform holds it back.
    private void KeepHeldEscape()
    {
        _heldEscape?.Dispose();
        _heldEscape = _services.Keyboard.RegisterFirst(Escape, () =>
        {
            if (IsKeyHeld)
            {
                return true;
            }

            _heldEscape?.Dispose();
            _heldEscape = null;
            return false;
        });
    }

    private void HideMenu()
    {
        IsMenuOpen = false;
        _menuEscape?.Dispose();
        _menuEscape = null;
    }

    /// <summary>The drawer shows, or no longer does.</summary>
    internal void SetSeen(bool seen)
    {
        _isSeen = seen;
        NoteSeen();
        if (!seen)
        {
            CloseMenu();
        }
    }

    /// <summary>The drawer has commands' tabs, or none.</summary>
    /// <param name="known">The thread's items are loaded, so this is all of them.</param>
    internal void SetCommands(bool has, bool known)
    {
        if (_hasCommands != has || (known && !_commandsAreKnown))
        {
            // The last command's tab was closed: the shell beside it is alone again.
            if (_hasCommands && !has && _places is { IsSplit: true, Right: null })
            {
                Unsplit();
            }

            (_hasCommands, _commandsAreKnown) = (has, _commandsAreKnown || known);
            Arrange();
        }
    }

    public void SetFitsSplit(bool fits)
    {
        if (FitsSplit != fits)
        {
            FitsSplit = fits;
            Arrange();
        }
    }

    /// <summary>"+", or "Open a shell".</summary>
    [RelayCommand]
    public void Open() => Open(takesOver: false);

    private void Open(bool takesOver)
    {
        if (_shells is { } shells)
        {
            Ask(() => OpenAsync(shells, takesOver));
        }
    }

    /// <summary>"Take over in the terminal" (AC-17): the shell seen last, or a new one.</summary>
    public void TakeOver()
    {
        if (LastRunning() is { } shell)
        {
            _takenBy = shell.Id;
            NoteTakenOver();
            Show(shell.Id);
            KeysAsked?.Invoke();
        }
        else
        {
            Open(takesOver: true);
        }
    }

    // What the rounds card says is true only while a shell runs: it isn't said again of one opened by hand later.
    private void NoteTakenOver()
    {
        if (Find(_takenBy) is not null)
        {
            (_places.TakenOver, _takenBy) = (true, null);
        }

        if (_isLoaded && !Tabs.Any(tab => tab.Tab.IsRunning))
        {
            _places.TakenOver = false;
        }

        OnPropertyChanged(nameof(IsTakenOver));
    }

    /// <summary>Ctrl+` from elsewhere (AC-10): the shell in view, else the one seen last. False when the thread has none.</summary>
    public bool Enter()
    {
        if ((_places.Active == DrawerPane.Right ? Right ?? Left : Left ?? Right) is { } seen)
        {
            Activate(seen.Id);
        }
        else if ((Find(_places.LastSeen) ?? Tabs.LastOrDefault()) is { } last)
        {
            Show(last.Id);
        }
        else
        {
            return false;
        }

        KeysAsked?.Invoke();
        return true;
    }

    /// <summary>The user pressed its tab.</summary>
    public void Select(ShellTabItem tab)
    {
        ArgumentNullException.ThrowIfNull(tab);
        Show(tab.Id);
        KeysAsked?.Invoke();
    }

    /// <summary>The strip's keys brought it into view: the keys stay on the strip.</summary>
    internal void Look(ShellTabItem tab) => Show(tab.Id);

    /// <summary>The user pressed a command's tab: the commands are in view.</summary>
    internal void ShowCommands()
    {
        _places.Right = null;
        _places.Active = DrawerPane.Right;
        Arrange();
    }

    /// <summary>The user went into this place: it is the one a tab goes to.</summary>
    public void Activate(DrawerPane pane)
    {
        if (_places.Active != pane && IsSplitShown)
        {
            _places.Active = pane;
            Arrange();
        }
    }

    private void Activate(ShellId shell) => Activate(_places.Left == shell ? DrawerPane.Left : DrawerPane.Right);

    /// <summary>Split, and undone again: the place that is active stays.</summary>
    [RelayCommand]
    public void Split()
    {
        if (IsSplitShown)
        {
            Unsplit();
        }
        else if (OffersSplit)
        {
            if (_places.Active == DrawerPane.Left)
            {
                _places.Right = _hasCommands ? null : Tabs.LastOrDefault(tab => tab.Id != _places.Left)?.Id;
            }
            else
            {
                _places.Left = (Find(_places.LastSeen) ?? Tabs[^1]).Id;
            }

            _places.IsSplit = true;
        }

        Arrange();
    }

    private void Unsplit()
    {
        _places.IsSplit = false;
        if (_places is { Active: DrawerPane.Right, Right: { } right })
        {
            (_places.Left, _places.Right, _places.Active) = (right, null, DrawerPane.Left);
        }
    }

    /// <summary>A tab's ×, or Delete on the strip (AC-5). Something else than the shell that runs in it is asked about first.</summary>
    public void Close(ShellTabItem tab)
    {
        ArgumentNullException.ThrowIfNull(tab);
        if (_shells is not { } shells || tab.IsClosing || _services.Keyboard.IsRepeat)
        {
            return;
        }

        tab.IsClosing = true;
        Say(string.Empty);
        Run(async () =>
        {
            try
            {
                // Not the page's to cancel: what the user asked to end is ended, and what couldn't be is said, though they went to another thread.
                ShellCloseResult result = await shells.CloseAsync(tab.Id, endPrograms: false, CancellationToken.None).ConfigureAwait(false);
                if (result is ShellCloseAsks asks)
                {
                    if (await QuestionAsync(ShellDialogs.Close(tab.Label, asks.Programs), _ => { }).ConfigureAwait(false) != ShellDialogs.Yes)
                    {
                        return;
                    }

                    result = await shells.CloseAsync(tab.Id, endPrograms: true, CancellationToken.None).ConfigureAwait(false);
                }

                if (result is ShellClosed { StillRunning: { Any: true } left })
                {
                    Tell(ShellSentences.StillRunning(left));
                }
            }
            finally
            {
                _services.Ui.Post(() => tab.IsClosing = false);
            }
        });
    }

    /// <summary>"Run again in my shell" (AC-15, AC-16). Each question is answered once; nothing is on a prompt until the engine says so, and nothing is ever run.</summary>
    internal void RunAgain(long call)
    {
        if (_shells is not { } shells)
        {
            return;
        }

        Ask(() => RunAgainAsync(shells, new RunAgainRequest(_thread, call, InView(), Room)));
    }

    /// <summary>The shell in view, in Split the one with the keys; with the commands in view, the one seen last. None when it can't be shown any more: nobody would see what is put there.</summary>
    private ShellId? InView() => ((Active == DrawerPane.Right ? Right ?? Left : Left ?? Right) ?? Find(_places.LastSeen)) is { IsLost: false } seen ? seen.Id : null;

    private async Task RunAgainAsync(IUserShells shells, RunAgainRequest request)
    {
        while (true)
        {
            switch (await shells.RunAgainAsync(request, _stopped).ConfigureAwait(false))
            {
                case RunAgainPlaced placed:
                    Post(() =>
                    {
                        _placed = placed.Shell;
                        ShowAsked(placed.Shell);
                    });
                    return;

                case RunAgainAsksText asks:
                    string name = await OnUiAsync(() => NameOf(asks.Shell)).ConfigureAwait(false);
                    if (await QuestionAsync(ShellDialogs.RunAgain(name, asks), LeftAt).ConfigureAwait(false) != ShellDialogs.Yes)
                    {
                        return;
                    }

                    if (await OnUiAsync(() => Find(asks.Shell) is { IsLost: true }).ConfigureAwait(false))
                    {
                        // Lost while the user read: nobody would see what is put there.
                        Post(() => Say(ShellSentences.Lost, warns: true, asks.Shell));
                        return;
                    }

                    // The question names its shell: it goes there, or the engine says why not.
                    request = request with { Shown = asks.Shell, Text = asks.Id, Folder = null };
                    break;

                case RunAgainAsksFolder asks:
                    if (await AskFolderAsync(asks.Question with { OffersHome = false }).ConfigureAwait(false) is not { } answer)
                    {
                        return;
                    }

                    request = request with { Folder = answer };
                    break;

                case RunAgainRefused refused:
                    Post(() =>
                    {
                        Say(ShellSentences.Refused(refused), refused is { Reason: RunAgainRefusal.NoShell } && ShellSentences.Warns(refused.NoShell ?? ShellRefusal.StartFailed), refused.Opened, refused.Copy);
                        if (refused.Opened is { } opened)
                        {
                            ShowAsked(opened, givesKeys: false);
                        }
                    });
                    return;
            }
        }
    }

    /// <summary>The refused command, on the clipboard.</summary>
    [RelayCommand]
    public void CopyRefused()
    {
        if (Said?.Copy is { } text && _services.Clipboard is { } clipboard)
        {
            clipboard.SetText(text);
            Say(string.Empty);
        }
    }

    [RelayCommand]
    public void DismissNotice() => Say(string.Empty);

    /// <summary>A paste a program would run (AC-14): the text is shown and the shell named. <paramref name="yes"/> runs on the UI thread, once, for the user's yes alone; it is told whether the shell may have the keys.</summary>
    public void AskPaste(ShellId shell, ShellPasteAsks asks, bool droppedTyping, Action<bool> yes)
    {
        ArgumentNullException.ThrowIfNull(asks);
        ArgumentNullException.ThrowIfNull(yes);
        if (_services.Dialogs.Current is not null)
        {
            Say(ShellSentences.PasteOverQuestion, at: shell);
            return;
        }

        // Shown before this returns: the next key the user presses is the question's.
        object? left = null;
        Task<int> answer = ShowQuestion(ShellDialogs.Paste(NameOf(shell), asks, droppedTyping), keys => left = keys);
        Asked = WaitAsync();

        async Task WaitAsync()
        {
            if (await answer.ConfigureAwait(false) == ShellDialogs.Yes)
            {
                Post(() => yes(MayHaveKeys && Equals(KeysAreIn?.Invoke(), left)));
            }
        }
    }

    /// <summary>Nothing was pasted, and why; null when the program that has the clipboard didn't answer.</summary>
    public void PasteRefused(ShellId shell, ShellPasteRefusal? reason, bool droppedTyping)
    {
        string why = reason is { } known ? ShellSentences.Refused(known) : ShellSentences.ClipboardSilent;
        Say(!droppedTyping ? why : why.Length == 0 ? ShellSentences.TypingDropped : $"{why} {ShellSentences.TypingDropped}", at: shell);
    }

    /// <summary>The selection was no longer what the user saw.</summary>
    internal void SelectionGone(ShellId? shell) => Say(ShellSentences.SelectionGone, at: shell);

    private async Task OpenAsync(IUserShells shells, bool takesOver)
    {
        ShellFolderAnswer? answer = null;
        while (true)
        {
            switch (await shells.OpenAsync(new ShellOpenRequest(_thread, Room, answer), _stopped).ConfigureAwait(false))
            {
                case ShellOpened opened:
                    Post(() =>
                    {
                        _takenBy = takesOver ? opened.Shell : null;
                        NoteTakenOver();
                        ShowAsked(opened.Shell);
                    });
                    return;

                case ShellFolderAsks asks:
                    answer = await AskFolderAsync(asks.Question).ConfigureAwait(false);
                    if (answer is null)
                    {
                        return;
                    }

                    break;

                case ShellRefused refused:
                    Post(() => Say(ShellSentences.Refused(refused.Reason), ShellSentences.Warns(refused.Reason)));
                    return;
            }
        }
    }

    // Asked again whenever the engine asks again: an answer is for one question, and isn't kept.
    private async Task<ShellFolderAnswer?> AskFolderAsync(ShellFolderQuestion question)
    {
        int button = await QuestionAsync(ShellDialogs.Folder(question), LeftAt).ConfigureAwait(false);
        return ShellDialogs.FolderChoice(question, button) is { } choice ? new ShellFolderAnswer(question.Id, choice) : null;
    }

    private void LeftAt(object? keys) => _keysWere = keys;

    // From any thread. The user pressed for it, so when another is open it isn't dropped without a word.
    private Task<int> QuestionAsync(DialogRequest request, Action<object?> closed)
    {
        TaskCompletionSource<int> answer = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _services.Ui.Post(() => _ = RelayAsync());
        return answer.Task;

        async Task RelayAsync()
        {
            if (_services.Dialogs.Current is not null)
            {
                Say(ShellSentences.OverQuestion);
            }

            answer.TrySetResult(await ShowQuestion(request, closed).ConfigureAwait(false));
        }
    }

    /// <param name="closed">Told where the keys are once it is closed and they were put back: in the same turn, before the user can go anywhere else.</param>
    private Task<int> ShowQuestion(DialogRequest request, Action<object?> closed)
    {
        // The window's dialog has heard of each change before this does: it was there first.
        Task<int> answer = _services.Dialogs.ShowAsync(request);
        if (ReferenceEquals(_services.Dialogs.Current, request))
        {
            _services.Dialogs.PropertyChanged += OnClosed;
        }

        return answer;

        void OnClosed(object? sender, System.ComponentModel.PropertyChangedEventArgs args)
        {
            if (args.PropertyName == nameof(DialogPresenter.Current))
            {
                _services.Dialogs.PropertyChanged -= OnClosed;
                closed(KeysAreIn?.Invoke());
            }
        }
    }

    private void Ask(Func<Task> ask)
    {
        if (_isAsking)
        {
            return;
        }

        _isAsking = true;
        _keysWere = KeysAreIn?.Invoke();
        Say(string.Empty);
        Run(async () =>
        {
            try
            {
                await ask().ConfigureAwait(false);
            }
            finally
            {
                Post(() => _isAsking = false);
            }
        });
    }

    private void Run(Func<Task> act) => Asked = Task.Run(async () =>
    {
        try
        {
            await act().ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (_stopped.IsCancellationRequested)
        {
            // The page is gone.
        }
#pragma warning disable CA1031 // Whatever the engine throws, the window outlives it. What is said names nothing of the shell's.
        catch (Exception)
#pragma warning restore CA1031
        {
            Post(() => Say(ShellSentences.Failed, warns: true));
        }
    });

    // What still runs is always said: over the terminals, or in a dialog once the page is gone.
    private void Tell(string sentence) => _services.Ui.Post(() =>
    {
        if (_stopped.IsCancellationRequested)
        {
            _ = _services.Dialogs.TellAsync(ShellDialogs.StillRunning(sentence));
        }
        else
        {
            Say(sentence, warns: true);
        }
    });

    private void Post(Action action) => _services.Ui.Post(() =>
    {
        if (!_stopped.IsCancellationRequested)
        {
            action();
        }
    });

    private Task<T> OnUiAsync<T>(Func<T> read)
    {
        TaskCompletionSource<T> done = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _services.Ui.Post(() => done.TrySetResult(read()));
        return done.Task;
    }

    /// <param name="at">The shell it is about; without one it is about what the user did in the place that is active, and stays there.</param>
    private void Say(string notice, bool warns = false, ShellId? at = null, string? copy = null) =>
        Said = notice.Length == 0 ? null : new ShellNotice(notice, warns, at ?? (Active == DrawerPane.Right ? Right : Left)?.Id, copy);

    /// <summary>"Shell 1"; null when its tab is gone.</summary>
    internal string? LabelOf(ShellId? shell) => Find(shell)?.Label;

    private string NameOf(ShellId shell) => Find(shell)?.Label ?? ShellSentences.YourShell;

    private ShellTabItem? Find(ShellId? shell) => shell is { } id ? Tabs.FirstOrDefault(tab => tab.Id == id) : null;

    private ShellTabItem? LastRunning() =>
        Find(InView()) is { Tab.IsRunning: true } seen ? seen : Tabs.LastOrDefault(tab => tab is { Tab.IsRunning: true, IsLost: false });

    // What the user pressed for has come. It is shown whatever they looked at meanwhile, and gets the keys only if they are where the press or its question left them.
    private void ShowAsked(ShellId shell, bool givesKeys = true)
    {
        if (Find(shell) is null)
        {
            _due = givesKeys ? shell : null;
            return;
        }

        _due = null;
        if (_placed == shell)
        {
            _placed = null;
            Find(shell)!.Placed.Arm();
        }

        bool stayed = MayHaveKeys && KeysAreIn?.Invoke() is var now && (Equals(now, _keysWere) || Equals(now, shell));
        Show(shell);
        if (givesKeys && stayed)
        {
            KeysAsked?.Invoke();
        }
    }

    /// <summary>
    /// No shell gets the keys while a dialog is open, whoever opened it: what is typed is the dialog's. Nor one that isn't shown (feature 0050, review): what is typed never
    /// runs in a shell the user doesn't see.
    /// </summary>
    public bool MayHaveKeys => _services.Dialogs.Current is null && IsShown();

    /// <summary>Whether the drawer is where the user sees it. Set by the thread.</summary>
    internal Func<bool> IsShown { get; set; } = static () => true;

    private void Show(ShellId shell)
    {
        if (IsSplitShown && (_places.Left == shell || _places.Right == shell))
        {
            _places.Active = _places.Left == shell ? DrawerPane.Left : DrawerPane.Right;
        }
        else if (IsSplitShown && (_places.Active == DrawerPane.Right || (_places.Right is null && !_hasCommands)))
        {
            (_places.Right, _places.Active) = (shell, DrawerPane.Right);
        }
        else
        {
            (_places.Left, _places.Active) = (shell, DrawerPane.Left);
        }

        Arrange();
    }

    private void Take(ShellTabs tabs)
    {
        bool moved = !_isLoaded;
        _isLoaded = true;
        for (int index = Tabs.Count - 1; index >= 0; index--)
        {
            if (!tabs.Shells.Any(tab => tab.Id == Tabs[index].Id))
            {
                Leave(Tabs[index], index);
                _places.Cuts.Remove(Tabs[index].Id);
                Tabs.RemoveAt(index);
                moved = true;
            }
        }

        foreach (ShellTab tab in tabs.Shells)
        {
            if (Find(tab.Id) is { } known)
            {
                known.Tab = tab;
            }
            else
            {
                if (!_places.Cuts.TryGetValue(tab.Id, out ShellCut? cut))
                {
                    _places.Cuts.Add(tab.Id, cut = new ShellCut());
                }

                Tabs.Add(new ShellTabItem(tab, _services.Time.LocalTimeZone, Select, Close, new PlacedReturn(_services.Time, _services.Keyboard)) { Cut = cut });
                moved = true;
            }
        }

        EverOpened = tabs.EverOpened;
        if (moved)
        {
            CloseGuard.Restart();
            Arrange();
        }

        if (_due is { } due)
        {
            ShowAsked(due);
        }

        NoteTakenOver();
    }

    // A tab in view goes: in Split the other one stays, alone; else the one beside it is shown.
    private void Leave(ShellTabItem gone, int at)
    {
        if (_places.LastSeen == gone.Id)
        {
            _places.LastSeen = null;
        }

        if (_places.IsSplit && (_places.Left == gone.Id || _places.Right == gone.Id))
        {
            _places.Active = _places.Left == gone.Id ? DrawerPane.Right : DrawerPane.Left;
            Unsplit();
        }

        if (_places.Left == gone.Id)
        {
            _places.Left = (at + 1 < Tabs.Count ? Tabs[at + 1] : at > 0 ? Tabs[at - 1] : null)?.Id;
        }
    }

    // Puts right what the tabs that are left can't show, once both kinds are known, and says what is in view.
    private void Arrange()
    {
        if (_isLoaded && _commandsAreKnown)
        {
            _places.Left = Find(_places.Left)?.Id;
            _places.Right = Find(_places.Right)?.Id;
            if (_places.IsSplit && _places.Left is null)
            {
                Unsplit();
            }

            if (_places is { Active: DrawerPane.Left, Left: null })
            {
                _places.Active = DrawerPane.Right;
            }

            if (_places.Active == DrawerPane.Right && _places.Right is null && !_hasCommands && Tabs.Count > 0)
            {
                (_places.Left, _places.Active) = ((Find(_places.IsSplit ? _places.Left : _places.LastSeen) ?? Tabs[^1]).Id, DrawerPane.Left);
            }
        }

        foreach (ShellTabItem tab in Tabs)
        {
            tab.IsSelected = ReferenceEquals(tab, Left) || ReferenceEquals(tab, Right);
        }

        NoteSeen();
        OnPropertyChanged(nameof(ShowsSplit));
        OnPropertyChanged(nameof(OffersSplit));
        OnPropertyChanged(nameof(SplitTooltip));
        OnPropertyChanged(nameof(IsSplitShown));
        OnPropertyChanged(nameof(SplitName));
        Arranged?.Invoke();
    }

    private void NoteSeen()
    {
        if (_isSeen && ((Active == DrawerPane.Right ? Right ?? Left : Left ?? Right)?.Id is { } seen))
        {
            _places.LastSeen = seen;
        }
    }
}
