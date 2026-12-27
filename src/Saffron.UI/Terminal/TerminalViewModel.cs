using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Saffron.Contracts.Shells;
using Saffron.Contracts.Threads;
using Saffron.UI.Controls;
using Saffron.UI.Threads;

namespace Saffron.UI.Terminal;

/// <summary>Where the drawer asks for keyboard focus.</summary>
public enum TerminalFocus
{
    /// <summary>The shown tab's text.</summary>
    Text,

    /// <summary>The thread's message.</summary>
    Composer,

    /// <summary>The user's shell in view: only for what they pressed for it (feature 0045, AC-10a).</summary>
    Shell,

    /// <summary>"Open a shell", in a drawer with nothing in it.</summary>
    OpenShell,
}

/// <summary>
/// The terminal drawer of a thread (feature 0044; frame WsTerminal): a tab for each command that runs, for the newest one, and for each the user kept. It
/// is fed by the thread's own batches, reads a finished command's output from the record, and asks the engine for nothing else.
/// </summary>
public sealed partial class TerminalViewModel : ObservableObject, IDisposable
{
    private readonly ThreadServices _services;
    private readonly ThreadId _thread;
    private readonly ThreadMemory _memory;
    private readonly Func<MessageAttachment, bool> _attach;
    private readonly CancellationToken _stopped;

    // The commands that have a tab or would have one: those that run, the newest, and those kept.
    private readonly SortedDictionary<long, CommandRun> _runs = [];

    // The newest output of each command that runs, for a tab that opens later; and the commands seen waiting, whose next state is their start.
    private readonly Dictionary<long, ToolOutputChanged> _live = [];
    private readonly HashSet<long> _waited = [];
    private long? _newest;
    private bool _hadSelection;
    private bool _isLoaded;

    /// <param name="attach">Puts lines on the composer; false when it refused them, which it says itself.</param>
    /// <param name="stopped">Cancelled when the thread's view closes.</param>
    public TerminalViewModel(ThreadServices services, ThreadId thread, ThreadMemory memory, TerminalSize size, Func<MessageAttachment, bool> attach, CancellationToken stopped)
    {
        _services = services;
        _thread = thread;
        _memory = memory;
        _attach = attach;
        _stopped = stopped;
        Size = size;
        Keys = services.Keyboard.Describe(ThreadViewModel.TerminalChord);
        WaitingGuard = new CardPointerGuard(services.Time, services.Keyboard);
        WaitingGuard.Arm(0);
        SendGuard = new CardPointerGuard(services.Time, services.Keyboard);
        SendGuard.Arm(0);
        TabsGuard = new CardPointerGuard(services.Time, services.Keyboard);
        TabsGuard.Arm(0);
        Shells = new ShellsViewModel(services, thread, memory.Shells, stopped);
        Shells.Arranged += OnArranged;
        Shells.KeysAsked += OnShellKeys;
        IsOpen = memory.IsTerminalOpen;
        IsMaximised = memory.IsTerminalMaximised;
        Refresh();
    }

    public event Action<TerminalFocus>? FocusMoves;

    /// <summary>The lines selected changed, in the shown tab: the rows in view are drawn again.</summary>
    public event Action? SelectionChanged;

    /// <summary>"Waiting for you" was pressed: the drawer is back at its height, and the waiting card is to be brought into view.</summary>
    public event Action<bool>? WaitingAsked;

    public TerminalSize Size { get; }

    /// <summary>The user's own shells, beside the commands (feature 0045).</summary>
    public ShellsViewModel Shells { get; }

    public ObservableCollection<TerminalTab> Tabs { get; } = [];

    /// <summary>The key, on the button's tooltip.</summary>
    public string Keys { get; }

    [ObservableProperty]
    public partial bool IsOpen { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(MaximiseText), nameof(ShowsWaiting))]
    public partial bool IsMaximised { get; private set; }

    public string MaximiseText => IsMaximised ? TerminalSentences.Restore : TerminalSentences.Maximise;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasTabs), nameof(HasAnyTab), nameof(IsEmpty), nameof(OffersRunAgain))]
    public partial TerminalTab? Selected { get; private set; }

    public bool HasTabs => Selected is not null;

    public bool IsEmpty => !HasTabs;

    /// <summary>A command's tab or a shell's.</summary>
    public bool HasAnyTab => HasTabs || Shells.Tabs.Count > 0;

    /// <summary>What the drawer says when it has nothing: where shells are supported, that there is one to open (feature 0045, AC-1).</summary>
    public string EmptyText => Shells.IsSupported ? ShellSentences.Empty : TerminalSentences.Empty;

    /// <summary>"Run again in my shell", on the shown command's bar (feature 0045, AC-15).</summary>
    public bool OffersRunAgain => Shells.IsSupported && Selected is { } tab && _memory.RunnableAgain.Contains(tab.Seq);

    /// <summary>The thread needs the user (AC-3); while the drawer is maximised its bar says so, as the card is under it.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsWaiting))]
    public partial bool IsWaiting { get; set; }

    public bool ShowsWaiting => IsMaximised && IsWaiting;

    /// <summary>The thread's place and branch, at the drawer's foot.</summary>
    [ObservableProperty]
    public partial string Foot { get; set; } = string.Empty;

    /// <summary>The shown text keeps its end in view; the view says so as it scrolls.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsJump))]
    public partial bool FollowsEnd { get; set; } = true;

    /// <summary>"Jump to the end" (AC-11): the command runs and its end isn't followed.</summary>
    public bool ShowsJump => Selected is { IsRunning: true } && !FollowsEnd;

    public LineSelection? Selection => Selected?.Selection;

    public bool HasSelection => Selection is not null;

    public string SelectionText => Selection is { } lines ? TerminalSentences.LinesSelected(lines.Count) : string.Empty;

    /// <summary>AC-19: "Send selection to thread" comes under the pointer as the lines are let go; the press that follows isn't for it.</summary>
    public CardPointerGuard SendGuard { get; }

    /// <summary>AC-19: a tab's × that came under the pointer because the tabs moved takes no press at once.</summary>
    public CardPointerGuard TabsGuard { get; }

    public CardPointerGuard WaitingGuard { get; }

    /// <summary>The last read of a kept output, for tests to await.</summary>
    internal Task Read { get; private set; } = Task.CompletedTask;

    /// <summary>How many commands' lines are held for a tab that opens while they run, for tests: none of one that ended.</summary>
    internal int LiveHeld => _live.Count;

    /// <summary>The thread's items were loaded again.</summary>
    public void Reset(IReadOnlyList<ThreadItem> items)
    {
        _runs.Clear();
        _waited.Clear();
        _newest = null;
        _isLoaded = true;
        foreach (ToolCallItem item in items.OfType<ToolCallItem>())
        {
            Note(item);
        }

        // One that ran when this thread was last shown, and is older than what is loaded, has ended; how isn't known here.
        foreach (long seq in _memory.Kept.Keys.Where(seq => !_runs.ContainsKey(seq)).ToArray())
        {
            KeptTab kept = _memory.Kept[seq];
            if (kept.Run.State == CommandState.Running)
            {
                _memory.Kept[seq] = kept with { Run = kept.Run with { State = CommandState.Unknown } };
            }
        }

        Refresh();
    }

    public void Take(ThreadItem item)
    {
        if (item is ToolCallItem call && Note(call))
        {
            Refresh();
        }

        OnPropertyChanged(nameof(OffersRunAgain));
    }

    public void ShowLive(ToolOutputChanged output)
    {
        ArgumentNullException.ThrowIfNull(output);
        if (_runs.TryGetValue(output.Seq, out CommandRun? run) && run.State == CommandState.Running)
        {
            _live[output.Seq] = output;
        }

        if (Find(output.Seq) is { } tab)
        {
            tab.ShowLive(output);
        }
    }

    /// <summary>The header's button, or the key.</summary>
    [RelayCommand]
    public void Toggle()
    {
        if (IsOpen)
        {
            Close();
        }
        else
        {
            Open();
        }
    }

    public void Open()
    {
        IsOpen = true;
        ReadSelected();
    }

    /// <summary>Close puts the drawer away at its height; the commands run on, and the tabs are there when it opens again.</summary>
    [RelayCommand]
    public void Close()
    {
        IsOpen = false;
        IsMaximised = false;
    }

    /// <summary>"Run again in my shell": nothing runs before the user presses Return there.</summary>
    [RelayCommand]
    public void RunAgain()
    {
        if (OffersRunAgain && Selected is { } tab && !_services.Keyboard.IsRepeat)
        {
            Shells.RunAgain(tab.Seq);
        }
    }

    /// <summary>"Take over in the terminal" on the rounds card (feature 0045, AC-17): the drawer opens at a shell. The card waits on.</summary>
    public void TakeOver()
    {
        Open();
        Shells.TakeOver();
    }

    /// <summary>Ctrl+` from anywhere but a shell (feature 0045, AC-10): the drawer opens and the user types in the shell they saw last; without one, "Open a shell" has the keyboard.</summary>
    public void EnterShell()
    {
        Open();
        if (!Shells.Enter())
        {
            FocusMoves?.Invoke(HasTabs ? TerminalFocus.Text : TerminalFocus.OpenShell);
        }
    }

    /// <summary>Ctrl+` in a shell: the composer, which a maximised drawer lies over.</summary>
    public void LeaveShell()
    {
        // A dialog that opened by itself waits for the user, who comes to it by the same key.
        if (_services.Dialogs.TakeKeys())
        {
            return;
        }

        IsMaximised = false;
        FocusMoves?.Invoke(TerminalFocus.Composer);
    }

    /// <summary>"Send selection to thread" on lines of the user's shell (feature 0045, AC-18): exactly what the engine reads of what they see selected, as a chip; nothing is sent.</summary>
    public void SendShellSelection(Func<Task<ShellSelectionText?>> read, ShellId? from = null)
    {
        ArgumentNullException.ThrowIfNull(read);
        Task<ShellSelectionText?> reading = read();
        Read = WaitAsync();

        async Task WaitAsync()
        {
            ShellSelectionText? lines;
            try
            {
                lines = await reading.WaitAsync(_stopped).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }

            _services.Ui.Post(() =>
            {
                if (!_stopped.IsCancellationRequested)
                {
                    SendShellLines(lines, from);
                }
            });
        }
    }

    private void SendShellLines(ShellSelectionText? lines, ShellId? from)
    {
        if (lines is null)
        {
            Shells.SelectionGone(from);
            return;
        }

        IsMaximised = false;
        _attach(new MessageAttachment(string.Empty, lines.Text) { Source = AttachmentSource.Shell, ShownAs = Shells.LabelOf(from) is { } shell ? ShellSentences.SelectedIn(shell) : null });
        FocusMoves?.Invoke(TerminalFocus.Composer);
    }

    /// <summary>"open in terminal" on a command's row (AC-7): its tab, which now stays, in the open drawer.</summary>
    /// <param name="canRunAgain">As its row says (feature 0045, AC-15a): the drawer knows nothing of a row above what is loaded.</param>
    public void Open(long seq, CommandRun run, bool canRunAgain = false)
    {
        ArgumentNullException.ThrowIfNull(run);
        _ = canRunAgain && _memory.RunnableAgain.Add(seq);
        _memory.Closed.Remove(seq);
        _runs[seq] = run;
        Keep(seq);
        _memory.Chosen = seq;
        Refresh();
        Shells.ShowCommands();
        Open();
        FocusMoves?.Invoke(TerminalFocus.Text);
    }

    [RelayCommand]
    public void ToggleMaximise() => IsMaximised = !IsMaximised;

    /// <summary>"Waiting for you" was pressed; <paramref name="byKey"/>, the keyboard goes to the card. A press of the pointer never sends it there (D-19).</summary>
    public void ShowWaiting(bool byKey = false)
    {
        IsMaximised = false;
        WaitingAsked?.Invoke(byKey);
    }

    /// <summary>The user pressed a tab: it stays until they close it, and no new command takes the view from it (AC-5).</summary>
    public void Select(TerminalTab tab)
    {
        ArgumentNullException.ThrowIfNull(tab);
        Keep(tab.Seq);
        _memory.Chosen = tab.Seq;
        Show(tab);
        Shells.ShowCommands();
    }

    /// <summary>The words of the tab the strip is at: in Split, the active place's.</summary>
    public string? ActiveName => ActiveShell?.AccessibleName ?? Selected?.AccessibleName;

    private ShellTabItem? ActiveShell => Shells.Active == DrawerPane.Right ? Shells.Right ?? (Shells.ShowsCommands ? null : Shells.Left) : Shells.Left;

    /// <summary>Left and Right (-1, 1) in the strip, and Home and End: the shells' tabs, then the commands'. A shell comes into view so; it gets no keys.</summary>
    public bool SelectTab(ListKey key)
    {
        if (!HasAnyTab)
        {
            return false;
        }

        int shells = Shells.Tabs.Count, last = shells + Tabs.Count - 1;
        int at = ActiveShell is { } shell ? Shells.Tabs.IndexOf(shell) : Selected is null ? 0 : shells + Tabs.IndexOf(Selected);
        int to = key switch
        {
            ListKey.LineUp => at - 1,
            ListKey.LineDown => at + 1,
            ListKey.Home => 0,
            ListKey.End => last,
            _ => at,
        };
        if (to < 0 || to > last || to == at)
        {
            return false;
        }

        if (to < shells)
        {
            Shells.Look(Shells.Tabs[to]);
        }
        else
        {
            Select(Tabs[to - shells]);
        }

        return true;
    }

    /// <summary>Delete on the strip: closes the tab it is at.</summary>
    public void CloseActive()
    {
        if (ActiveShell is { } shell)
        {
            Shells.Close(shell);
        }
        else if (Selected is { } tab)
        {
            CloseTab(tab);
        }
    }

    // The commands' tab is marked as shown only while the commands are in view.
    private void OnArranged()
    {
        Selected?.IsSelected = Shells.ShowsCommands;
        OnPropertyChanged(nameof(HasAnyTab));
    }

    private void OnShellKeys() => FocusMoves?.Invoke(TerminalFocus.Shell);

    public void Dispose()
    {
        Shells.Arranged -= OnArranged;
        Shells.KeysAsked -= OnShellKeys;
        Shells.Dispose();
    }

    /// <summary>A tab's ×, or Delete: the tab goes, never the command. The one beside it is shown.</summary>
    public void CloseTab(TerminalTab tab)
    {
        ArgumentNullException.ThrowIfNull(tab);
        int at = Tabs.IndexOf(tab);
        if (at < 0)
        {
            return;
        }

        TerminalTab? beside = at + 1 < Tabs.Count ? Tabs[at + 1] : at > 0 ? Tabs[at - 1] : null;
        _memory.Closed.Add(tab.Seq);
        _memory.Kept.Remove(tab.Seq);
        if (_memory.Chosen == tab.Seq)
        {
            _memory.Chosen = null;
        }

        bool wasShown = ReferenceEquals(tab, Selected);
        Refresh(wasShown ? beside : null);
    }

    /// <summary>A press on line <paramref name="number"/>: it alone, or with Shift, all from where the selection began (AC-12).</summary>
    public void Press(long number, bool extends)
    {
        if (Selected is { Output.HasLines: true } tab)
        {
            long line = Math.Clamp(number, tab.Output.FirstLine, tab.Output.LastLine);
            SetSelection(tab, new LineSelection(extends && tab.Selection is { } lines ? lines.Anchor : line, line));
        }
    }

    /// <summary>A drag reached line <paramref name="number"/>.</summary>
    public void DragTo(long number) => Press(number, extends: true);

    /// <summary>
    /// Shift with a key (AC-12): the selection's moving end goes there. With none, it begins at <paramref name="start"/>, the last line in view.
    /// Returns the line to bring into view, or null when there is no line.
    /// </summary>
    /// <param name="page">How many lines a page is.</param>
    public long? Extend(ListKey key, int page, long start)
    {
        if (Selected is not { Output: { HasLines: true } output } tab)
        {
            return null;
        }

        long from = tab.Selection?.Head ?? Math.Clamp(start, output.FirstLine, output.LastLine);
        long to = key switch
        {
            ListKey.LineUp when tab.Selection is null => from,
            ListKey.LineDown when tab.Selection is null => from,
            ListKey.LineUp => from - 1,
            ListKey.LineDown => from + 1,
            ListKey.PageUp => from - page,
            ListKey.PageDown => from + page,
            ListKey.Home => output.FirstLine,
            _ => output.LastLine,
        };
        to = Math.Clamp(to, output.FirstLine, output.LastLine);
        SetSelection(tab, new LineSelection(tab.Selection?.Anchor ?? from, to));
        return to;
    }

    public bool SelectAll()
    {
        if (Selected is not { Output: { HasLines: true } output } tab)
        {
            return false;
        }

        SetSelection(tab, new LineSelection(output.FirstLine, output.LastLine));
        return true;
    }

    /// <summary>Lets the selection go. False when there was none.</summary>
    public bool ClearSelection()
    {
        if (Selected is not { Selection: not null } tab)
        {
            return false;
        }

        tab.Selection = null;
        return true;
    }

    /// <summary>Ctrl+C (AC-13): the shown text of the lines selected; false, and nothing done, without any.</summary>
    public bool Copy()
    {
        if (Selected is not { Selection: { } lines } tab || _services.Clipboard is not { } clipboard)
        {
            return false;
        }

        clipboard.SetText(tab.Output.TextOf(lines.From, lines.To));
        return true;
    }

    /// <summary>"Send selection to thread" (AC-14): a chip on the composer, nothing sent, and the focus goes there.</summary>
    [RelayCommand]
    public void SendSelection()
    {
        if (Selected is not { Selection: { } lines } tab)
        {
            return;
        }

        // The composer is under a maximised drawer: what it says, taken or refused, has to be seen.
        IsMaximised = false;
        if (_attach(new MessageAttachment(tab.Run.Text, tab.Output.TextOf(lines.From, lines.To))))
        {
            tab.Selection = null;
        }

        FocusMoves?.Invoke(TerminalFocus.Composer);
    }

    partial void OnIsOpenChanged(bool value)
    {
        _memory.IsTerminalOpen = value;
        Shells.SetSeen(value);
    }

    partial void OnIsMaximisedChanged(bool value)
    {
        _memory.IsTerminalMaximised = value;
        WaitingGuard.Restart();
    }

    partial void OnIsWaitingChanged(bool value) => WaitingGuard.Restart();

    private void SetSelection(TerminalTab tab, LineSelection lines)
    {
        Keep(tab.Seq);
        tab.Selection = lines;
    }

    /// <summary>Holds what a call says of its command. False when that changes no tab.</summary>
    private bool Note(ToolCallItem item)
    {
        if (item.Run is not { } run)
        {
            return false;
        }

        _ = item.CanRunAgain ? _memory.RunnableAgain.Add(item.Seq) : _memory.RunnableAgain.Remove(item.Seq);
        if (run.State == CommandState.NotStarted)
        {
            _waited.Add(item.Seq);
            return false;
        }

        if (run.State != CommandState.Running)
        {
            _live.Remove(item.Seq);
        }

        bool waited = _waited.Remove(item.Seq);
        bool known = _runs.ContainsKey(item.Seq) || _memory.Kept.ContainsKey(item.Seq);
        bool starts = !known && (waited || _newest is not { } newest || item.Seq > newest || run.State == CommandState.Running);
        if (!known && !starts)
        {
            return false;
        }

        if (starts || (_newest ?? -1) < item.Seq)
        {
            _newest = item.Seq;
        }

        _runs[item.Seq] = run;
        return true;
    }

    private void Keep(long seq)
    {
        _memory.Closed.Remove(seq);
        if (_runs.TryGetValue(seq, out CommandRun? run))
        {
            _memory.Kept[seq] = new KeptTab(run, Find(seq)?.Selection);
        }
    }

    /// <summary>The thread's view closes: what is selected is kept with what it says, as the same lines can say something else when the user is back.</summary>
    public void Leave()
    {
        _memory.LeftShown = Selected?.Seq;
        foreach (TerminalTab tab in Tabs.Where(tab => tab.Selection is not null && _memory.Kept.ContainsKey(tab.Seq)))
        {
            _memory.Kept[tab.Seq] = _memory.Kept[tab.Seq] with { SelectedText = tab.SelectedText };
        }
    }

    private TerminalTab? Find(long seq) => Tabs.FirstOrDefault(tab => tab.Seq == seq);

    /// <summary>The tabs as ADR 0085, point 3 has them, each in its command's place, and the one shown.</summary>
    /// <param name="next">What to show when the tab shown has gone.</param>
    private void Refresh(TerminalTab? next = null)
    {
        foreach ((long seq, KeptTab kept) in _memory.Kept.ToArray())
        {
            if (_runs.TryGetValue(seq, out CommandRun? now))
            {
                _memory.Kept[seq] = kept with { Run = now };
            }
            else
            {
                _runs[seq] = kept.Run;
            }
        }

        foreach (long seq in _runs.Keys.Where(seq => !IsWanted(seq)).ToArray())
        {
            _runs.Remove(seq);
        }

        bool moved = false;
        for (int index = Tabs.Count - 1; index >= 0; index--)
        {
            if (!_runs.ContainsKey(Tabs[index].Seq) || _memory.Closed.Contains(Tabs[index].Seq))
            {
                Tabs[index].PropertyChanged -= OnTabChanged;
                Tabs.RemoveAt(index);
                moved = true;
            }
        }

        TerminalTab? added = null;
        int at = 0;
        foreach ((long seq, CommandRun run) in _runs.Where(entry => !_memory.Closed.Contains(entry.Key)))
        {
            if (at < Tabs.Count && Tabs[at].Seq == seq)
            {
                if (!Equals(Tabs[at].Run, run))
                {
                    Tabs[at].Take(run);
                }
            }
            else
            {
                TerminalTab tab = new(seq, run, Select, CloseTab) { Restored = _memory.Kept.GetValueOrDefault(seq) };
                tab.PropertyChanged += OnTabChanged;
                if (_live.TryGetValue(seq, out ToolOutputChanged? live))
                {
                    tab.ShowLive(live);
                }

                Tabs.Insert(at, tab);
                moved = true;
                added = seq == _newest ? tab : added;
            }

            at++;
        }

        if (moved)
        {
            TabsGuard.Restart();
        }

        TerminalTab? shown = Selected is { } selected && Tabs.Contains(selected) ? selected
            : Selected is null && _memory.LeftShown is { } left ? Find(left)
            : null;
        TerminalTab? chosen = _memory.Chosen is { } choice ? Find(choice) : null;
        Show(chosen
            ?? (shown is { HoldsSelection: true } ? shown : null)
            ?? added
            ?? shown
            ?? (next is not null && Tabs.Contains(next) ? next : null)
            ?? (Tabs.Count > 0 ? Tabs[^1] : null));
        OnPropertyChanged(nameof(ShowsJump));
        OnPropertyChanged(nameof(OffersRunAgain));
        Shells.SetCommands(HasTabs, _isLoaded);
        ReadSelected();
    }

    private bool IsWanted(long seq) => seq == _newest || _memory.Kept.ContainsKey(seq) || _runs[seq].State == CommandState.Running;

    private void Show(TerminalTab? tab)
    {
        if (ReferenceEquals(tab, Selected))
        {
            return;
        }

        if (Selected is { } before)
        {
            before.IsSelected = false;
        }

        FollowsEnd = true;
        Selected = tab;
        if (tab is not null)
        {
            tab.IsSelected = Shells.ShowsCommands;
        }

        OnSelection();
        OnPropertyChanged(nameof(ShowsJump));
        ReadSelected();
    }

    private void OnTabChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs args)
    {
        if (args.PropertyName != nameof(TerminalTab.Selection) || sender is not TerminalTab tab)
        {
            return;
        }

        if (_memory.Kept.TryGetValue(tab.Seq, out KeptTab? kept))
        {
            _memory.Kept[tab.Seq] = kept with { Selection = tab.Selection, SelectedText = null };
        }

        if (ReferenceEquals(tab, Selected))
        {
            OnSelection();
        }
    }

    private void OnSelection()
    {
        if (HasSelection && !_hadSelection)
        {
            SendGuard.Restart();
        }

        _hadSelection = HasSelection;
        OnPropertyChanged(nameof(Selection));
        OnPropertyChanged(nameof(HasSelection));
        OnPropertyChanged(nameof(SelectionText));
        SelectionChanged?.Invoke();
    }

    // The record is read once per tab, when the tab is looked at.
    private void ReadSelected()
    {
        if (IsOpen && Selected is { IsRunning: false, IsRead: false } tab)
        {
            tab.IsRead = true;
            Read = ReadAsync(tab);
        }
    }

    private async Task ReadAsync(TerminalTab tab)
    {
        KeptOutput kept;
        try
        {
            // Laid out here, off the UI thread; the post only shows the lines.
            kept = await Task.Run(async () => KeptOutput.Of(await _services.Threads.ReadToolOutputAsync(_thread, tab.Seq, _stopped).ConfigureAwait(false)), _stopped).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (_stopped.IsCancellationRequested)
        {
            return;
        }
        catch (Exception)
        {
            kept = KeptOutput.Of(null);
        }

        _services.Ui.Post(() =>
        {
            // The view can have closed since: what it left of the tab is the next one's.
            if (!_stopped.IsCancellationRequested)
            {
                tab.ShowKept(kept);
            }
        });
    }
}
