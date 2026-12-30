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
/// file list, the files' lines, and the sentences for every state the frame does not draw. Nothing is
/// asked of the service until the panel is opened, and closing it lets go of both streams.
/// <para>
/// All the files stand under each other (feature 0050, AC-13): each has its header in <see cref="Lines"/>, and what is under it is read when the view comes near, one file at a
/// time. A file's lines are read and turned into rows off the UI thread, and come in as one change once all of them are there, so that a part never looks like the whole.
/// Every id names the snapshots the list is of; a new list with other ids takes all that was read with it.
/// </para>
/// </summary>
public sealed partial class ChangesViewModel(IChangesService changes, IUiDispatcher ui, TimeProvider time, ThreadId thread) : ObservableObject, IDisposable
{
    /// <summary>How long the selection must rest before a key's file is read, so holding a key does not start a git per row.</summary>
    public const int FileRestMilliseconds = 150;

    /// <summary>DQ-66: at most this many rows, then the list scrolls.</summary>
    public const int MostFileRowsShown = 8;

    /// <summary>DQ-85: how long a list may take before the panel says it is being read: a list that arrives sooner never shows the sentence.</summary>
    public const int ReadingDelayMilliseconds = 300;

    /// <summary>Feature 0050, AC-13 (DQ-545): a file with more lines than this starts folded.</summary>
    public const int MostOpenLines = 1000;

    /// <summary>With more lines than this, those of the files furthest from the view are let go, and read again when it comes back.</summary>
    public const int MostKeptLines = 200_000;

    private Subscription? _list;
    private Subscription? _file;
    private ITimer? _rest;
    private ITimer? _reading;
    private ChangesSnapshot? _snapshot;
    private bool _isOpen;

    // The files of the list, in its order; the one that is being read; those from one to another that the view is near, and the one at its top.
    private DiffFileRow[] _sections = [];
    private DiffFileRow? _readingFile;
    private (int First, int Last) _near;
    private int _top;
    private bool _isChanging;

    // What the user folded or opened, by path, for as long as the thread is shown.
    private readonly Dictionary<string, bool> _folds = new(StringComparer.Ordinal);

    /// <summary>Raised on the UI thread with a state sentence when it replaces the list (section 10.4).</summary>
    public event Action<string>? Announced;

    /// <summary>Raised on the UI thread with the selected row's index when a key moved the selection: the view keeps it in sight.</summary>
    public event Action<int>? SelectionMoved;

    /// <summary>The user pressed a file: the list takes the keyboard, so that its keys go on from there.</summary>
    public event Action? FilePressed;

    /// <summary>Raised when Open Providers was pressed under "Saffron can't run git" (DQ-67).</summary>
    public event Action? ProvidersRequested;

    /// <summary>A header, or Try again, was pressed: the keyboard is the diff's.</summary>
    public event Action? DiffPressed;

    /// <summary>The view is to go to <see cref="Place"/>: a file was pressed, or the changes were read again.</summary>
    public event Action? PlaceWanted;

    /// <summary>The user is about to fold or open a file, which moves nothing they see but what is under it.</summary>
    internal event Action? Folding;

    /// <summary>What stands under a file is about to change, and has: the view keeps what it shows where it is.</summary>
    internal event Action<DiffFileRow>? BodyChanging;

    /// <inheritdoc cref="BodyChanging"/>
    internal event Action<DiffFileRow>? BodyChanged;

    public VirtualRows<ChangedFileRow> Files { get; } = new();

    /// <summary>Every file's header, and under it its lines, or what is said in their place.</summary>
    public VirtualRows<DiffLineRow> Lines { get; } = new();

    /// <summary>The files' headers, in the list's order.</summary>
    internal IReadOnlyList<DiffFileRow> Sections => _sections;

    /// <summary>Where the reader is, or is to be. It outlives the list: when the changes are read again the same file is in view.</summary>
    public DiffPlace? Place { get; private set; }

    /// <summary>Saffron chose the place: it stands, and its file is the marked one, until the user scrolls. The end of the diff can't always bring it to the top.</summary>
    public bool HoldsPlace { get; private set; }

    /// <summary>What the panel says around its lists, each a row of the panel's selection (feature 0048, AC-19 and AC-24).</summary>
    internal WordsRow StatusWords { get; } = new();

    /// <inheritdoc cref="StatusWords"/>
    internal WordsRow NoteWords { get; } = new();

    /// <inheritdoc cref="StatusWords"/>
    internal WordsRow EmptyWords { get; } = new();

    /// <summary>All that the panel has to read, from top to bottom.</summary>
    internal JoinedRows Reading => field ??= new JoinedRows(WordsRow.Only(StatusWords), Files, WordsRow.Only(NoteWords), Lines, WordsRow.Only(EmptyWords));

    /// <summary>Those of <see cref="Reading"/> that are the diff: what Select all takes (DQ-488).</summary>
    internal (int First, int Count) DiffRows => Reading.RangeOf(Lines);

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

    /// <summary>True while a file near the view is still to be read.</summary>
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

    /// <summary>The panel is hidden: both streams are let go, which stops a git still running, and nothing is kept but the place to come back to and what the user folded.</summary>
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

    /// <summary>This round or Whole thread. The other comparison is asked for, and begins at the file in view.</summary>
    public void SelectScope(ChangesScope scope)
    {
        if (scope == Scope)
        {
            return;
        }

        Scope = scope;
        Place = Place is { } place ? new DiffPlace(place.Path, 0, 0) : null;
        if (!_isOpen)
        {
            return;
        }

        LetGo();
        Clear();
        Observe();
    }

    /// <summary>A click on a row: the diff goes to the file at once.</summary>
    public void Select(ChangedFileRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        if (row.IsMore || !_isOpen)
        {
            return;
        }

        StopRest();
        Mark(row);
        GoToMarked();
        FilePressed?.Invoke();
    }

    /// <summary>
    /// A key in the file list: the selection moves at once and the diff goes to its file once the selection has rested.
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

        HoldPlace();
        Mark(Files[target]);
        SelectionMoved?.Invoke(target);
        StopRest();
        _rest = time.CreateTimer(_ => ui.Post(GoToMarked), null, TimeSpan.FromMilliseconds(FileRestMilliseconds), Timeout.InfiniteTimeSpan);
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
        StopFile();
    }

    private void StopFile()
    {
        _file?.Dispose();
        (_file, _readingFile) = (null, null);
    }

    private void StopRest()
    {
        _rest?.Dispose();
        _rest = null;
    }

    private void Clear()
    {
        _snapshot = null;
        HoldPlace();
        _sections = [];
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
                        DiffFileRow[] sections = [.. snapshot.Files.Select((file, ordinal) => new DiffFileRow(file, ordinal, PressHeader, PressRetry))];
                        parts.Add(new ListPart(snapshot, rows, null) { Sections = sections });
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
                ShowList(new ChangesSnapshot(Scope, ChangesEmpty.Unreadable, [], 0, NoNotes, RecordingState.Idle, ThreadIsWorking: false, SharedFolder: false), [], []);
            }
            else if (part.Snapshot is { } snapshot)
            {
                ShowList(snapshot, part.Rows, part.Sections);
            }
            else if (part.Recording is { } changed && _snapshot is { } shown)
            {
                _snapshot = shown with { Recording = changed.Recording, ThreadIsWorking = changed.ThreadIsWorking };
                ShowState(_snapshot);
            }
        }
    }

    private void ShowList(ChangesSnapshot snapshot, ChangedFileRow[] rows, DiffFileRow[] sections)
    {
        StopReading();
        _snapshot = snapshot;
        string? wasMarked = Selected?.Path;
        Files.Reset(rows);
        HasFiles = rows.Length > 0;
        VisibleFileRows = Math.Min(rows.Length, MostFileRowsShown);
        ShowState(snapshot);
        IsLoaded = true;

        // The same files of the same two snapshots: what is read of them is still true.
        bool isSame = sections.Length > 0 && sections.Select(static file => file.Id).SequenceEqual(_sections.Select(static file => file.Id));
        if (!isSame)
        {
            ShowFiles(snapshot, sections);
        }
        else if (_sections.FirstOrDefault(file => file.Path == wasMarked) is { } marked)
        {
            Mark(rows[marked.Ordinal]);
        }
    }

    // Other files, or the same after another round: none of the lines there were are of it.
    private void ShowFiles(ChangesSnapshot snapshot, DiffFileRow[] sections)
    {
        StopRest();
        StopFile();
        HoldPlace();
        int before = Array.FindIndex(_sections, file => file.Path == Place?.Path);
        _sections = sections;
        DiffWidth = 0;
        List<DiffLineRow> rows = [];
        foreach (DiffFileRow file in sections)
        {
            file.IsFolded = _folds.GetValueOrDefault(file.Path, file.IsFolded);
            file.First = rows.Count;
            rows.Add(file);
            rows.AddRange(file.Under);
            file.Count = rows.Count - file.First;
        }

        if (sections.Length == 0)
        {
            Selected = null;
            IsFileLoading = false;
            Lines.Reset([]);
            return;
        }

        if (snapshot.MoreFiles > 0)
        {
            rows.Add(DiffLineRow.Note(ChangesSentences.MoreFilesNotShown(snapshot.MoreFiles)));
        }

        // A file that isn't in it any more: the one that has its place.
        int at = Array.FindIndex(sections, file => file.Path == Place?.Path);
        DiffFileRow top = sections[at >= 0 ? at : Math.Clamp(before, 0, sections.Length - 1)];
        Place = at >= 0 ? Place : new DiffPlace(top.Path, 0, 0);
        (_near, _top) = ((top.Ordinal, top.Ordinal), top.Ordinal);
        _isChanging = true;
        Lines.Reset(rows);
        _isChanging = false;
        Mark(Files[top.Ordinal]);
        SelectionMoved?.Invoke(top.Ordinal);
        PlaceWanted?.Invoke();
        ReadNear();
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
    }

    /// <summary>The user moved the diff: the place is where they go from now on.</summary>
    public void UserMoved()
    {
        HoldsPlace = false;
        StopRest();
    }

    /// <summary>The place stays as it is until the user moves: the diff is about to stand otherwise.</summary>
    internal void HoldPlace() => HoldsPlace = true;

    /// <summary>Goes to the marked file's header.</summary>
    private void GoToMarked()
    {
        if (!_isOpen || Selected is not { } marked || _sections.FirstOrDefault(file => file.Id == marked.Id) is not { } file)
        {
            return;
        }

        HoldPlace();
        Place = new DiffPlace(file.Path, 0, 0);
        (_near, _top) = ((file.Ordinal, file.Ordinal), file.Ordinal);
        PlaceWanted?.Invoke();
        ReadNear();
    }

    /// <summary>
    /// The view says what is in it or near it, by the rows' places: what is there and not read yet is read, from the top of the view down, and then what is above it. Of what is
    /// no longer near nothing more is read.
    /// </summary>
    /// <param name="first">The first row that is near the view.</param>
    /// <param name="last">The last one.</param>
    /// <param name="top">The one at its top edge.</param>
    /// <param name="over">How much of that one is above the edge.</param>
    internal void ShowsRows(int first, int last, int top, double over)
    {
        if (_isChanging || !_isOpen || _sections.Length == 0 || last >= Lines.Count)
        {
            return;
        }

        _near = (FileAt(first).Ordinal, FileAt(last).Ordinal);
        DiffFileRow file = FileAt(top);
        _top = file.Ordinal;
        if (!HoldsPlace)
        {
            Place = new DiffPlace(file.Path, top - file.First, over);
            if (Selected?.Id != file.Id)
            {
                Mark(Files[file.Ordinal]);
                SelectionMoved?.Invoke(file.Ordinal);
            }
        }

        ReadNear();
    }

    /// <summary>The file a row is of; the last one for what stands under all of them.</summary>
    internal DiffFileRow FileAt(int row) => Lines[row].File ?? _sections[^1];

    /// <summary>The row of <see cref="Place"/>: of a file that isn't read, or has fewer lines now, the nearest there is.</summary>
    internal (int Index, double Over)? PlacedAt()
    {
        if (Place is not { } place || _sections.FirstOrDefault(file => file.Path == place.Path) is not { } file)
        {
            return null;
        }

        return place.Row == 0 ? (file.First, place.Over)
            : file.IsFolded || file.State != DiffFileState.Read ? (file.First, 0)
            : place.Row < file.Count ? (file.First + place.Row, place.Over)
            : (file.First + file.Count - 1, 0);
    }

    /// <summary>Space or Enter on the marked file: folds it or opens it, or tries again to read it. False when there is none.</summary>
    internal bool ActOnMarked()
    {
        if (Selected is not { } marked || _sections.FirstOrDefault(file => file.Id == marked.Id) is not { } file)
        {
            return false;
        }

        if (file is { State: DiffFileState.Failed, IsFolded: false })
        {
            Retry(file);
        }
        else
        {
            Toggle(file);
        }

        return true;
    }

    // By the mouse, or by a screen reader: the keyboard goes to the diff.
    private void PressHeader(DiffFileRow file)
    {
        Toggle(file);
        DiffPressed?.Invoke();
    }

    private void PressRetry(DiffFileRow file)
    {
        Retry(file);
        DiffPressed?.Invoke();
    }

    private void Toggle(DiffFileRow file)
    {
        if (!IsShown(file))
        {
            return;
        }

        Folding?.Invoke();
        _folds[file.Path] = !file.IsFolded;
        if (ReferenceEquals(_readingFile, file))
        {
            // It was read to be counted, or to be shown, and is now for the other.
            StopFile();
            file.State = DiffFileState.NotRead;
        }

        if (file is { IsFolded: true, State: DiffFileState.Counted })
        {
            file.State = DiffFileState.NotRead;
        }

        file.IsFolded = !file.IsFolded;
        if (file.IsFolded && Place is { } place && place.Path == file.Path)
        {
            Place = place with { Row = 0, Over = 0 };
        }

        ShowUnder(file);
        ReadNear();
        Announced?.Invoke(file.AccessibleName);
    }

    private void Retry(DiffFileRow file)
    {
        if (!IsShown(file) || file.State != DiffFileState.Failed)
        {
            return;
        }

        file.State = DiffFileState.NotRead;
        ShowUnder(file);
        ReadNear();
    }

    // A button of the list that was there before does nothing.
    private bool IsShown(DiffFileRow file) => file.Ordinal < _sections.Length && ReferenceEquals(_sections[file.Ordinal], file);

    /// <summary>Puts under the file what is to stand there now: the new rows first, so that the view always has one of the file's to keep to.</summary>
    private void ShowUnder(DiffFileRow file)
    {
        IReadOnlyList<DiffLineRow> under = file.Under;
        int had = file.Count - 1;
        BodyChanging?.Invoke(file);
        _isChanging = true;
        Lines.InsertRange(file.First + 1 + had, under);
        Lines.RemoveRange(file.First + 1, had);
        file.Count = under.Count + 1;
        for (int index = file.Ordinal + 1; index < _sections.Length; index++)
        {
            _sections[index].First += under.Count - had;
        }

        _isChanging = false;
        BodyChanged?.Invoke(file);
    }

    private void ReadNear()
    {
        if (!_isOpen || _isChanging)
        {
            return;
        }

        if (_readingFile is { } reading)
        {
            if (reading.Ordinal >= _near.First && reading.Ordinal <= _near.Last)
            {
                return;
            }

            StopFile();
            reading.State = DiffFileState.NotRead;
        }

        DiffFileRow? next = null;
        for (int index = _top; index <= _near.Last && next is null; index++)
        {
            next = IsWanted(_sections[index]) ? _sections[index] : null;
        }

        for (int index = _top - 1; index >= _near.First && next is null; index--)
        {
            next = IsWanted(_sections[index]) ? _sections[index] : null;
        }

        IsFileLoading = next is not null;
        if (next is null)
        {
            return;
        }

        _readingFile = next;
        next.State = DiffFileState.Reading;
        (ChangesScope scope, string id) = (Scope, next.Id);
        int most = next.IsFolded ? 0 : _folds.ContainsKey(next.Path) ? int.MaxValue : MostOpenLines;
        _file = Subscription.Start(token => PrepareAsync(changes.ObserveFileAsync(thread, scope, id, token), next, most, token), ui, part => Apply(next, part));
    }

    // Of a folded one only the length is wanted.
    private static bool IsWanted(DiffFileRow file) => file.State == DiffFileState.NotRead && !(file.IsFolded && file.Length is not null);

    private void Apply(DiffFileRow file, FilePart part)
    {
        StopFile();
        file.Length = part.Lines ?? file.Length;
        file.IsAtLeast = part.IsAtLeast;
        (file.Body, file.BodyWidth) = (part.Rows, part.Width);
        file.State = part.State;
        bool folds = part.State == DiffFileState.Counted && !file.IsFolded;
        if (folds)
        {
            file.IsFolded = true;
        }

        if (folds || !file.IsFolded)
        {
            DiffWidth = Math.Max(DiffWidth, part.Width);
            ShowUnder(file);
        }

        LetFarOnesGo();
        ReadNear();
    }

    // Not from under a selection: what is copied of it is all that was selected.
    private void LetFarOnesGo()
    {
        int kept = _sections.Sum(static file => file.Body.Count);
        if (kept <= MostKeptLines || Selectable is { Selection.Exists: true })
        {
            return;
        }

        foreach (DiffFileRow file in _sections.Where(file => file.Body.Count > 0 && (file.Ordinal < _near.First || file.Ordinal > _near.Last))
            .OrderByDescending(file => Math.Max(_near.First - file.Ordinal, file.Ordinal - _near.Last)).ToArray())
        {
            if (kept <= MostKeptLines)
            {
                break;
            }

            kept -= file.Body.Count;
            file.Body = [];
            file.State = DiffFileState.NotRead;
            if (!file.IsFolded)
            {
                ShowUnder(file);
            }
        }
    }

    /// <summary>
    /// Turns what the service sends for a file into rows, on the thread that reads the stream: one part, once the last of it is there, or as soon as it is known that there are
    /// more than <paramref name="most"/> lines. A stream that ends in any other way failed. The first hunk's header isn't drawn: the file's own stands there (X2d-0-2).
    /// </summary>
    private static async IAsyncEnumerable<FilePart> PrepareAsync(IAsyncEnumerable<FileDiffBatch> batches, DiffFileRow file, int most, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        bool pastFirstHunk = false;
        FileDiffHeader? header = null;
        FileDiffCompleted? completed = null;
        List<DiffLineRow> rows = [];
        await using IAsyncEnumerator<FileDiffBatch> stream = batches.GetAsyncEnumerator(cancellationToken);
        while (completed is null)
        {
            try
            {
                if (!await stream.MoveNextAsync().ConfigureAwait(false))
                {
                    break;
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
#pragma warning disable CA1031 // As for the list: reported, said under the file's name, and the stream ends.
            catch (Exception failure)
#pragma warning restore CA1031
            {
                Subscription.Faulted?.Invoke(failure);
                break;
            }

            foreach (FileDiffDelta delta in stream.Current.Deltas)
            {
                switch (delta)
                {
                    case FileDiffOpened opened:
                        header = opened.Header;
                        rows.AddRange(ChangesSentences.ForFile(header));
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
                    case FileDiffCompleted done:
                        completed = done;
                        rows.AddRange(ChangesSentences.ForCompleted(done).Select(DiffLineRow.Note));
                        break;
                    default:
                        break;
                }
            }

            // The folded header says how much there is, so a file is counted even when nothing of it is to be shown.
            if (header is { Kind: not FileDiffKind.Unreadable } known && (most == 0 || known.Lines > most))
            {
                yield return new FilePart(DiffFileState.Counted, [], known.Lines, known.LinesAtLeast, 0);
                yield break;
            }
        }

        if (completed is null || header is null or { Kind: FileDiffKind.Unreadable })
        {
            yield return new FilePart(DiffFileState.Failed, [], null, false, 0);
            yield break;
        }

        DiffLineRow[] body = [DiffLineRow.Space(file), .. rows, DiffLineRow.Space(file)];
        foreach (DiffLineRow row in body)
        {
            row.File = file;
        }

        yield return new FilePart(DiffFileState.Read, body, header.Lines, header.LinesAtLeast, body.Max(static row => row.Width));
    }

    private sealed record FilePart(DiffFileState State, IReadOnlyList<DiffLineRow> Rows, int? Lines, bool IsAtLeast, double Width);

    /// <param name="Failed">The list's stream ended with an exception: there is nothing to list and the panel says so.</param>
    private sealed record ListPart(ChangesSnapshot? Snapshot, ChangedFileRow[] Rows, RecordingChanged? Recording, bool Failed = false)
    {
        public DiffFileRow[] Sections { get; init; } = [];
    }

    private static readonly ChangesNotes NoNotes = new(RecordedFrom: null, OutsideChanges: false, Gap: false, SkippedLarge: 0, SkippedNested: 0, SkippedOther: 0);
}
