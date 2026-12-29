using System.Runtime.CompilerServices;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Saffron.Contracts.Changes;
using Saffron.Contracts.Threads;
using Saffron.UI.Controls;
using Saffron.UI.Infrastructure;
using Saffron.UI.Selecting;

namespace Saffron.UI.Changes;

/// <summary>Where a key moves the file list's selection (section 10.4).</summary>
public enum FileMove
{
    Up,
    Down,
    PageUp,
    PageDown,
    Home,
    End,
}

/// <summary>
/// The Changes panel of one thread (feature 0005, sections 8.4 and 10; Main.dc.html lines 189 to 218): the scope, the
/// file list, the lines of the one open file, and the sentences for every state the frame does not draw. Nothing is
/// asked of the service until the panel is opened, and closing it lets go of both streams. A list arrives as one post;
/// a file's lines are turned into rows off the UI thread and each batch is appended in one post.
/// </summary>
public sealed partial class ChangesViewModel(IChangesService changes, IUiDispatcher ui, TimeProvider time, ThreadId thread) : ObservableObject, IDisposable
{
    /// <summary>How long the selection must rest before a key's file is read, so holding a key does not start a git per row.</summary>
    public const int FileRestMilliseconds = 150;

    /// <summary>DQ-66: at most this many rows, then the list scrolls.</summary>
    public const int MostFileRowsShown = 8;

    /// <summary>DQ-85: how long a list may take before the panel says it is being read: a list that arrives sooner never shows the sentence.</summary>
    public const int ReadingDelayMilliseconds = 300;

    private Subscription? _list;
    private Subscription? _file;
    private ITimer? _rest;
    private ITimer? _reading;
    private ChangesSnapshot? _snapshot;
    private bool _isOpen;

    // The file whose lines are shown or on their way, and the path to select again in the next list.
    private string? _openId;
    private string? _wantedPath;

    /// <summary>Raised on the UI thread with a state sentence when it replaces the list (section 10.4).</summary>
    public event Action<string>? Announced;

    /// <summary>Raised on the UI thread with the selected row's index when a key moved the selection: the view keeps it in sight.</summary>
    public event Action<int>? SelectionMoved;

    /// <summary>The user pressed a file: the list takes the keyboard, so that its keys go on from there.</summary>
    public event Action? FilePressed;

    /// <summary>Raised when Open Providers was pressed under "Saffron can't run git" (DQ-67).</summary>
    public event Action? ProvidersRequested;

    public VirtualRows<ChangedFileRow> Files { get; } = new();

    public VirtualRows<DiffLineRow> Lines { get; } = new();

    /// <summary>What the panel says around its lists, each a row of the panel's selection (feature 0048, AC-19 and AC-24).</summary>
    internal WordsRow StatusWords { get; } = new();

    /// <inheritdoc cref="StatusWords"/>
    internal WordsRow NoteWords { get; } = new();

    /// <inheritdoc cref="StatusWords"/>
    internal WordsRow EmptyWords { get; } = new();

    /// <summary>All that the panel has to read, from top to bottom.</summary>
    internal JoinedRows Reading => field ??= new JoinedRows(WordsRow.Only(StatusWords), Files, WordsRow.Only(NoteWords), Lines, WordsRow.Only(EmptyWords));

    /// <summary>The panel as a place whose text can be selected; set by the thread it is of.</summary>
    internal SelectablePlace? Selectable { get; set; }

    partial void OnStatusTextChanged(string value) => StatusWords.Say([.. Said(value)]);

    partial void OnEmptyTextChanged(string value) => EmptyWords.Say([.. Said(value)]);

    partial void OnNotesChanged(IReadOnlyList<string> value) => NoteWords.Say([.. value.Select(static (note, index) => new RowPart(index, note, "\n"))]);

    private static IEnumerable<RowPart> Said(string text) => text.Length > 0 ? [new RowPart(0, text)] : [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsThisRound), nameof(IsWholeThread), nameof(ThisRoundName), nameof(WholeThreadName))]
    public partial ChangesScope Scope { get; private set; }

    public bool IsThisRound => Scope == ChangesScope.ThisRound;

    public bool IsWholeThread => Scope == ChangesScope.WholeThread;

    public string ThisRoundName => ChangesSentences.ScopeName(ChangesSentences.ThisRound, IsThisRound);

    public string WholeThreadName => ChangesSentences.ScopeName(ChangesSentences.WholeThread, IsWholeThread);

    /// <summary>True once the list of the scope shown has arrived since the panel was opened.</summary>
    [ObservableProperty]
    public partial bool IsLoaded { get; private set; }

    /// <summary>True from the moment a file is asked for until its last line has arrived.</summary>
    [ObservableProperty]
    public partial bool IsFileLoading { get; private set; }

    [ObservableProperty]
    public partial bool HasFiles { get; private set; }

    /// <summary>The sentence in place of the list (DQ-67); empty when there is a list.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasEmptyText), nameof(ShowsSpinner))]
    public partial string EmptyText { get; private set; } = string.Empty;

    public bool HasEmptyText => EmptyText.Length > 0;

    /// <summary>DQ-67, DQ-85: the 14 px spinner beside the sentence while something is happening.</summary>
    public bool ShowsSpinner => EmptyText is ChangesSentences.Reading or ChangesSentences.RecordingStart;

    /// <summary>DQ-67: "Saffron can't run git" carries a small Open Providers.</summary>
    [ObservableProperty]
    public partial bool ShowsOpenProviders { get; private set; }

    /// <summary>DQ-7: the scope group is disabled while neither scope can have anything to list.</summary>
    [ObservableProperty]
    public partial bool CanChooseScope { get; private set; } = true;

    /// <summary>DQ-70: how wide the diff is, its widest line's width: it scrolls sideways through it, all its lines together.</summary>
    [ObservableProperty]
    public partial double DiffWidth { get; private set; }

    /// <summary>Open Providers (DQ-67).</summary>
    [RelayCommand]
    private void OpenProviders() => ProvidersRequested?.Invoke();

    /// <summary>The line above the list: a round still running, a snapshot being taken, or one that failed.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasStatus))]
    public partial string StatusText { get; private set; } = string.Empty;

    public bool HasStatus => StatusText.Length > 0;

    [ObservableProperty]
    public partial bool StatusIsDanger { get; private set; }

    /// <summary>The lines under the list.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNotes))]
    public partial IReadOnlyList<string> Notes { get; private set; } = [];

    public bool HasNotes => Notes.Count > 0;

    // The snapshot's own notes; null while there is no list for them to stand under.
    private IReadOnlyList<string>? _ownNotes;
    private bool _saysShellChanges;

    /// <summary>The notes also say that the user's own changes show here.</summary>
    internal bool SaysShellChanges => _saysShellChanges;

    [ObservableProperty]
    public partial ChangedFileRow? Selected { get; private set; }

    /// <summary>How many rows the list is tall: every row up to <see cref="MostFileRowsShown"/>.</summary>
    [ObservableProperty]
    public partial int VisibleFileRows { get; private set; }

    /// <summary>The panel is shown: the list of the scope is asked for. Call on the UI thread.</summary>
    public void Open()
    {
        if (_isOpen)
        {
            return;
        }

        _isOpen = true;
        Observe();
    }

    /// <summary>The panel is hidden: both streams are let go, which stops a git still running, and nothing is kept but the path to come back to.</summary>
    public void Close()
    {
        if (!_isOpen)
        {
            return;
        }

        _isOpen = false;
        LetGo();
        Clear();
    }

    /// <summary>This round or Whole thread. The other comparison is asked for, and the open file again within it.</summary>
    public void SelectScope(ChangesScope scope)
    {
        if (scope == Scope)
        {
            return;
        }

        Scope = scope;
        if (!_isOpen)
        {
            return;
        }

        LetGo();
        Clear();
        Observe();
    }

    /// <summary>A click on a row: the file is read at once.</summary>
    public void Select(ChangedFileRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        if (row.IsMore || !_isOpen)
        {
            return;
        }

        StopRest();
        Mark(row);
        OpenSelected();
        FilePressed?.Invoke();
    }

    /// <summary>
    /// A key in the file list: the selection moves at once and its file is read once the selection has rested.
    /// Returns false when there is no file to select.
    /// </summary>
    /// <param name="rowsSeen">How many rows the list shows at once: a page is one less, so that one row of it is still seen.</param>
    public bool MoveSelection(FileMove move, int rowsSeen = MostFileRowsShown)
    {
        int last = Files.LastIndexOf(static row => !row.IsMore);
        if (last < 0)
        {
            return false;
        }

        int current = Selected is { } selected ? Files.LastIndexOf(row => ReferenceEquals(row, selected)) : -1;
        int page = Math.Max(1, rowsSeen - 1);
        int target = move switch
        {
            FileMove.Up => Math.Max(0, current - 1),
            FileMove.Down => Math.Min(last, current + 1),
            FileMove.PageUp => Math.Max(0, current - page),
            FileMove.PageDown => Math.Min(last, current + page),
            FileMove.Home => 0,
            _ => last,
        };
        if (target == current)
        {
            return true;
        }

        Mark(Files[target]);
        SelectionMoved?.Invoke(target);
        StopRest();
        _rest = time.CreateTimer(_ => ui.Post(OpenSelected), null, TimeSpan.FromMilliseconds(FileRestMilliseconds), Timeout.InfiniteTimeSpan);
        return true;
    }

    /// <summary>The thread is no longer shown: as <see cref="Close"/>, whatever the window's flag says.</summary>
    public void Dispose()
    {
        _isOpen = false;
        LetGo();
        Clear();
        Selectable?.Selection.Dispose();
        Reading.Dispose();
    }

    private void Observe()
    {
        ChangesScope scope = Scope;
        _list = Subscription.Start(token => PrepareAsync(changes.ObserveAsync(thread, scope, token), token), ui, Apply);

        // Review R9: a list that waits (a snapshot holds the thread's gate, or git is slow) is said to be on its way.
        _reading = time.CreateTimer(_ => ui.Post(SayReading), null, TimeSpan.FromMilliseconds(ReadingDelayMilliseconds), Timeout.InfiniteTimeSpan);
    }

    private void SayReading()
    {
        if (_isOpen && !IsLoaded && _reading is not null)
        {
            EmptyText = ChangesSentences.Reading;
        }
    }

    private void StopReading()
    {
        _reading?.Dispose();
        _reading = null;
    }

    private void LetGo()
    {
        StopRest();
        StopReading();
        _list?.Dispose();
        _list = null;
        _file?.Dispose();
        _file = null;
    }

    private void StopRest()
    {
        _rest?.Dispose();
        _rest = null;
    }

    private void Clear()
    {
        _snapshot = null;
        _openId = null;
        Selected = null;
        Files.Reset([]);
        Lines.Reset([]);
        DiffWidth = 0;
        IsLoaded = false;
        IsFileLoading = false;
        HasFiles = false;
        VisibleFileRows = 0;
        EmptyText = string.Empty;
        ShowsOpenProviders = false;
        CanChooseScope = true;
        StatusText = string.Empty;
        StatusIsDanger = false;
        Notes = [];
    }

    /// <summary>
    /// Makes a list's rows on the thread that reads the stream, so a list at the file bound costs the UI thread one
    /// reset and no more. A delta of a kind this build does not know is dropped here.
    /// </summary>
    private async IAsyncEnumerable<ListPart[]> PrepareAsync(IAsyncEnumerable<ChangesBatch> batches, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        bool failed = false;
        await using IAsyncEnumerator<ChangesBatch> stream = batches.GetAsyncEnumerator(cancellationToken);
        while (true)
        {
            // Review R9: a stream that ends with an exception is reported as every other is, and the panel says the
            // changes cannot be read instead of staying as it was.
            try
            {
                if (!await stream.MoveNextAsync().ConfigureAwait(false))
                {
                    break;
                }
            }
            catch (OperationCanceledException)
            {
                throw;
            }
#pragma warning disable CA1031 // Whatever the service throws, the window outlives it: reported, said, and the stream ends.
            catch (Exception failure)
#pragma warning restore CA1031
            {
                Subscription.Faulted?.Invoke(failure);
                failed = true;
                break;
            }

            ChangesBatch batch = stream.Current;
            List<ListPart> parts = [];
            foreach (ChangesDelta delta in batch.Deltas)
            {
                switch (delta)
                {
                    case ChangesReset reset:
                        ChangesSnapshot snapshot = reset.Snapshot;
                        ChangedFileRow[] rows =
                        [
                            .. snapshot.Files.Select(file => new ChangedFileRow(file, Select)),
                            .. snapshot.MoreFiles > 0 && snapshot.Files.Count > 0 ? [new ChangedFileRow(snapshot.MoreFiles)] : Array.Empty<ChangedFileRow>(),
                        ];
                        parts.Add(new ListPart(snapshot, rows, null));
                        break;
                    case RecordingChanged changed:
                        parts.Add(new ListPart(null, [], changed));
                        break;
                    default:
                        break;
                }
            }

            yield return [.. parts];
        }

        if (failed)
        {
            yield return [new ListPart(null, [], null, Failed: true)];
        }
    }

    /// <summary>Applies one batch, in order.</summary>
    private void Apply(ListPart[] batch)
    {
        foreach (ListPart part in batch)
        {
            if (part.Failed)
            {
                ShowList(new ChangesSnapshot(Scope, ChangesEmpty.Unreadable, [], 0, NoNotes, RecordingState.Idle, ThreadIsWorking: false, SharedFolder: false), []);
            }
            else if (part.Snapshot is { } snapshot)
            {
                ShowList(snapshot, part.Rows);
            }
            else if (part.Recording is { } changed && _snapshot is { } shown)
            {
                _snapshot = shown with { Recording = changed.Recording, ThreadIsWorking = changed.ThreadIsWorking };
                ShowState(_snapshot);
            }
        }
    }

    private void ShowList(ChangesSnapshot snapshot, ChangedFileRow[] rows)
    {
        StopReading();
        _snapshot = snapshot;
        Files.Reset(rows);
        HasFiles = rows.Length > 0;
        VisibleFileRows = Math.Min(rows.Length, MostFileRowsShown);
        ShowState(snapshot);
        IsLoaded = true;

        ChangedFileRow? pick = rows.FirstOrDefault(row => !row.IsMore && row.Path == _wantedPath) ?? rows.FirstOrDefault(static row => !row.IsMore);
        if (pick is null)
        {
            StopRest();
            _file?.Dispose();
            _file = null;
            _openId = null;
            Selected = null;
            IsFileLoading = false;
            Lines.Reset([]);
            DiffWidth = 0;
            return;
        }

        // The same file of the same two snapshots: its lines are already here, or on their way.
        Mark(pick);
        if (pick.Id != _openId)
        {
            StopRest();
            OpenSelected();
        }
    }

    /// <summary>Whether the notes also say that the user's own changes show here (feature 0045, AC-21).</summary>
    public void SayShellChanges(bool says)
    {
        if (_saysShellChanges != says)
        {
            _saysShellChanges = says;
            ShowNotes();
        }
    }

    private void ShowNotes() => Notes = _ownNotes is not { } notes ? [] : _saysShellChanges ? [.. notes, Terminal.ShellSentences.ChangesToo] : notes;

    private void ShowState(ChangesSnapshot snapshot)
    {
        string sentence = ChangesSentences.ForEmpty(snapshot.Empty, snapshot.Scope, snapshot.Recording, snapshot.MostListed);
        bool replaces = sentence.Length > 0 && sentence != EmptyText;
        EmptyText = sentence;
        ShowsOpenProviders = snapshot.Empty == ChangesEmpty.GitUnavailable;
        CanChooseScope = snapshot.Empty is not (ChangesEmpty.Scratchpad or ChangesEmpty.NotARepository or ChangesEmpty.GitUnavailable or ChangesEmpty.NothingRecorded);
        (StatusText, StatusIsDanger) = ChangesSentences.Status(snapshot);
        _ownNotes = snapshot.Empty is ChangesEmpty.None or ChangesEmpty.NoChanges ? ChangesSentences.Notes(snapshot, time.GetUtcNow(), time.LocalTimeZone) : null;
        ShowNotes();
        if (replaces)
        {
            Announced?.Invoke(sentence);
        }
    }

    private void Mark(ChangedFileRow row)
    {
        if (ReferenceEquals(Selected, row))
        {
            row.IsSelected = true;
            return;
        }

        Selected?.IsSelected = false;
        row.IsSelected = true;
        Selected = row;
        _wantedPath = row.Path;
    }

    /// <summary>Reads the selected file, unless it is the one already shown. Its "@@ path" line is drawn at once (section 10.2).</summary>
    private void OpenSelected()
    {
        if (!_isOpen || Selected is not { } row || row.Id == _openId)
        {
            return;
        }

        _file?.Dispose();
        _openId = row.Id;
        IsFileLoading = true;
        DiffLineRow header = DiffLineRow.FileHeader(row.Path);
        Lines.Reset([header]);
        DiffWidth = header.Width;
        ChangesScope scope = Scope;
        string id = row.Id;
        _file = Subscription.Start(token => PrepareAsync(changes.ObserveFileAsync(thread, scope, id, token), token), ui, Apply);
    }

    private void Apply(FilePart part)
    {
        Lines.AddRange(part.Rows);
        DiffWidth = Math.Max(DiffWidth, part.Width);
        if (part.IsLast)
        {
            IsFileLoading = false;
        }
    }

    /// <summary>
    /// Turns what the service sends for a file into rows, on the thread that reads the stream: one part per batch, so a
    /// batch of lines is one post and one append. The first hunk's header gives way to the "@@ path" line (X2d-0-2).
    /// </summary>
    private static async IAsyncEnumerable<FilePart> PrepareAsync(IAsyncEnumerable<FileDiffBatch> batches, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        bool pastFirstHunk = false;
        bool failed = false;
        await using IAsyncEnumerator<FileDiffBatch> stream = batches.GetAsyncEnumerator(cancellationToken);
        while (true)
        {
            try
            {
                if (!await stream.MoveNextAsync().ConfigureAwait(false))
                {
                    break;
                }
            }
            catch (OperationCanceledException)
            {
                throw;
            }
#pragma warning disable CA1031 // As for the list: reported, said under the file's name, and the stream ends.
            catch (Exception failure)
#pragma warning restore CA1031
            {
                Subscription.Faulted?.Invoke(failure);
                failed = true;
                break;
            }

            FileDiffBatch batch = stream.Current;
            List<DiffLineRow> rows = [];
            bool isLast = false;
            foreach (FileDiffDelta delta in batch.Deltas)
            {
                switch (delta)
                {
                    case FileDiffOpened opened:
                        rows.AddRange(ChangesSentences.ForFile(opened.Header));
                        break;
                    case DiffLinesAppended appended:
                        rows.EnsureCapacity(rows.Count + appended.Lines.Count);
                        foreach (DiffLine line in appended.Lines)
                        {
                            if (line.Kind == DiffLineKind.Hunk && !pastFirstHunk)
                            {
                                pastFirstHunk = true;
                                continue;
                            }

                            rows.Add(DiffLineRow.From(line));
                        }

                        break;
                    case FileDiffCompleted completed:
                        rows.AddRange(ChangesSentences.ForCompleted(completed).Select(DiffLineRow.Note));
                        isLast = true;
                        break;
                    default:
                        break;
                }
            }

            if (rows.Count > 0 || isLast)
            {
                yield return new FilePart(rows, isLast, rows.Count == 0 ? 0 : rows.Max(static row => row.Width));
            }
        }

        if (failed)
        {
            yield return new FilePart([DiffLineRow.Note(ChangesSentences.Unreadable)], IsLast: true, Width: 0);
        }
    }

    private sealed record FilePart(IReadOnlyList<DiffLineRow> Rows, bool IsLast, double Width);

    /// <param name="Failed">The list's stream ended with an exception: there is nothing to list and the panel says so.</param>
    private sealed record ListPart(ChangesSnapshot? Snapshot, ChangedFileRow[] Rows, RecordingChanged? Recording, bool Failed = false);

    private static readonly ChangesNotes NoNotes = new(RecordedFrom: null, OutsideChanges: false, Gap: false, SkippedLarge: 0, SkippedNested: 0, SkippedOther: 0);
}
