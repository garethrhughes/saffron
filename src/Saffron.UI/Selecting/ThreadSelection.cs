using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Saffron.Contracts.Threads;
using Saffron.Contracts.Windowing;
using Saffron.UI.Controls;
using Saffron.UI.Infrastructure;
using Saffron.UI.Threads;

namespace Saffron.UI.Selecting;

/// <summary>One end of a selection: a place in the content, never in a view.</summary>
internal readonly record struct SelectionEnd(TextRow Row, TextPlace Place)
{
    public override string ToString() => nameof(SelectionEnd);
}

/// <summary>What a copy came to.</summary>
/// <param name="Text">Empty when there is nothing to copy.</param>
/// <param name="Notice">What the user has to know of it, in fixed words; empty for nothing.</param>
internal sealed record ThreadCopy(string Text, string Notice = "")
{
    /// <summary>Some of what was asked for isn't in it: an output that was cut.</summary>
    public bool IsPart { get; init; }

    public override string ToString() => nameof(ThreadCopy);
}

/// <summary>
/// The one selection of a thread, or of another place in the window (feature 0048, AC-1): two places in its rows, in the order they are read. Rows with no text are passed over. It keeps to its text:
/// it stays while other rows come, go or change, and goes when what is selected does (AC-5). Each row is told which of its letters are in it; copying asks no view (AC-3).
/// UI thread only, but for putting the text together. Nothing here logs or stores what is selected (AC-8a).
/// </summary>
public sealed partial class ThreadSelection : ObservableObject, IDisposable
{
    /// <summary>How long a notice stays: long enough to be read, and it is said to a screen reader as well.</summary>
    internal static readonly TimeSpan NoticeStays = TimeSpan.FromSeconds(6);

    /// <summary>How long a copied table says so (DQ-367).</summary>
    internal static readonly TimeSpan CopiedStays = TimeSpan.FromSeconds(1.5);

    private const long MostParts = 1 << 19;

    private readonly IVirtualListSource _rows;
    private readonly IUiDispatcher _ui;
    private readonly TimeProvider _time;
    private readonly IClipboardWriter? _clipboard;
    private readonly IPrimarySelection? _primary;

    // The rows with text in the selection, in order; of those whose text can change, what it was.
    private readonly List<TextRow> _selected = [];
    private readonly Dictionary<TextRow, RowText> _held = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<TextRow> _changed = new(ReferenceEqualityComparer.Instance);

    private SelectionEnd? _anchor;
    private SelectionEnd? _moving;
    private bool _isAll;

    // It began as all of the thread, whatever the keys made of it since: the user never took it by hand, so it isn't put on the primary selection.
    private bool _isFromAll;
    private bool _areRowsChanged;
    private int _changes;
    private int _puts;

    // What was taken since: a text that was still being put together then isn't what the user has now.
    private int _turn;

    // Lines that left it, with the live window of an output.
    private int _textChanges;
    private ITimer? _noticeEnds;
    private bool _isPointedAt;

    // The table that says it was copied.
    private AgentBlockRow? _copiedTable;
    private ITimer? _copiedEnds;

    /// <param name="primary">Null where the desktop has none.</param>
    public ThreadSelection(IVirtualListSource rows, IUiDispatcher ui, TimeProvider time, IClipboardWriter? clipboard = null, IPrimarySelection? primary = null)
    {
        ArgumentNullException.ThrowIfNull(rows);
        (_rows, _ui, _time, _clipboard, _primary) = (rows, ui, time, clipboard, primary);
        _rows.WasReset += LetGo;
        _rows.Inserted += OnInserted;
        _rows.Removed += OnRemoved;
        _rows.Replaced += OnReplaced;
        _primary?.TakenInWindow += Drop;
    }

    /// <summary>Said to a screen reader: how much is selected, that it was copied. Never the text (AC-8a).</summary>
    public event Action<string>? Announced;

    /// <summary>What the user has to know about the last copy, over the thread for a while; empty for nothing (AC-4b).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNotice))]
    public partial string Notice { get; private set; } = string.Empty;

    public bool HasNotice => Notice.Length > 0;

    /// <summary>The notice is of a copy that isn't there, or isn't all: it has the triangle, and any other the info mark (DQ-464).</summary>
    public bool NoticeWarns { get; private set; }

    /// <summary>Something is selected.</summary>
    public bool Exists => _selected.Count > 0;

    /// <summary>How wide the thread is: what a call draws depends on it.</summary>
    public double Width
    {
        get;
        set
        {
            if (field != value)
            {
                field = value;
                _changed.UnionWith(_held.Keys);
                SettleNow();
            }
        }
    }

    /// <summary>
    /// Has the older rows of the thread that aren't loaded come, all of them; null when there are none. Set by the thread. False when some of them didn't: what there is then isn't
    /// all of the thread, and is neither copied nor counted as if it were.
    /// </summary>
    internal Func<Task<bool>>? LoadAll { get; set; }

    /// <summary>Told the type's name of an exception, and nothing else of it: its message may hold what is selected.</summary>
    internal Action<string>? Failed { get; init; }

    /// <summary>The window's places: one of them has a selection (AC-19), and the copy that was asked for last wins in all of them.</summary>
    internal SelectionPlaces Places { get; init; } = new();

    /// <summary>The most characters that are copied at once.</summary>
    internal int MostCharacters { get; set; } = PlainText.MostCharacters;

    /// <summary>All of it goes on to what comes under it later too: the files of a panel are read as the user comes near them (feature 0050, AC-13f).</summary>
    internal bool AllGoesOn { get; init; }

    /// <summary>The rows that Select all takes, of all there are to read; null: all of them. A panel's diff alone, a dialog's file alone (DQ-488, DQ-495); with none in it, all of them again.</summary>
    internal Func<(int First, int Count)>? AllIs { get; init; }

    /// <summary>It begins where the thread does: what isn't loaded yet is wanted too.</summary>
    internal bool WantsAll => _isAll;

    /// <summary>The end that a drag or a key moves.</summary>
    internal SelectionEnd? Moving => _moving;

    /// <summary>The end that stays.</summary>
    internal SelectionEnd? Anchor => _anchor;

    /// <summary>How many rows are in the selection.</summary>
    internal int Rows => _selected.Count;

    /// <summary>Selects from one place to another; between two that are the same nothing is, and the first is kept for a selection that begins there.</summary>
    internal void Select(SelectionEnd anchor, SelectionEnd moving)
    {
        _isAll = false;
        _turn++;
        (_anchor, _moving) = (anchor, moving);
        Show();
        if (Exists)
        {
            // It was of a copy of what was selected before. Rows that change under a selection leave it: a file that is read is no reason to take it from the user.
            Notice = string.Empty;
        }
    }

    /// <summary>Moves the end that was moved last.</summary>
    internal void Extend(SelectionEnd to)
    {
        if (_anchor is { } anchor)
        {
            Move(anchor, to, keepsStart: true);
        }
    }

    /// <summary>Shift with a press: the nearer end goes there, and is the one that moves from now on.</summary>
    internal void MoveNearer(SelectionEnd to)
    {
        if (_anchor is not { } anchor || _moving is not { } moving)
        {
            return;
        }

        (SelectionEnd first, SelectionEnd last) = Compare(anchor, moving) <= 0 ? (anchor, moving) : (moving, anchor);
        bool isNearFirst = Distance(first, to) < Distance(to, last);
        Move(isNearFirst ? last : first, to, keepsStart: !isNearFirst);
    }

    // As long as the end that stays is the thread's own start, the rows before what is loaded are still wanted: else it would begin at the oldest one that happened to be there.
    private void Move(SelectionEnd stays, SelectionEnd to, bool keepsStart)
    {
        bool wantsAll = _isAll && keepsStart;
        Select(stays, to);
        _isAll = wantsAll && Exists;
    }

    /// <summary>Everything in the thread, with what isn't loaded yet: that comes in while the selection stands, above the rest of it.</summary>
    internal async Task SelectAllAsync()
    {
        (int first, int last) = All();
        if (first < 0)
        {
            return;
        }

        LetOthersGo();
        Select(new SelectionEnd(RowAt(first), TextPlace.Start), new SelectionEnd(RowAt(last), TextPlace.End));
        (_isAll, _isFromAll) = (true, true);
        await (Taking = SayAsync(takesPrimary: false)).ConfigureAwait(false);
    }

    // The first and the last row with text of what Select all takes; -1 for none.
    private (int First, int Last) All()
    {
        if (AllIs?.Invoke() is ({ } from, > 0 and { } count) && NextWithText(from, 1) is >= 0 and int first && first < from + count)
        {
            return (first, NextWithText(from + count - 1, -1));
        }

        return (NextWithText(0, 1), NextWithText(_rows.Count - 1, -1));
    }

    /// <summary>What else in the window is selected isn't any more: there is one selection.</summary>
    internal void LetOthersGo()
    {
        _isFromAll = false;
        Places.Begins(this);
        _primary?.Clear();
    }

    /// <summary>The user has let go of the button, or of Shift: what they took goes to the primary selection, once, and a screen reader hears how much it is.</summary>
    internal Task TakenAsync() => Taking = SayAsync(takesPrimary: true);

    /// <summary>The last of those, or of a Select all, on its way: a test waits for it to see that there was none.</summary>
    internal Task Taking { get; private set; } = Task.CompletedTask;

    /// <summary>Lets go of it, on the desktop too.</summary>
    public void LetGo()
    {
        bool had = Exists;
        Drop();
        if (had)
        {
            _primary?.Clear();
        }
    }

    /// <summary>Copies it, as plain text, or as Markdown.</summary>
    /// <param name="isMoreThanShown">Some of it isn't on the screen.</param>
    /// <param name="markdown">Writes it as Markdown; null for plain text.</param>
    internal Task CopyAsync(bool isMoreThanShown, IReplyMarkdown? markdown = null) => !Exists ? Task.CompletedTask : CopyAsync(async () =>
    {
        // As it is now: what comes meanwhile isn't in it.
        bool isWholeThread = IsWholeThread;
        bool leavesOut = _selected.Any(static row => row.LeavesOut);
        (Outcome outcome, PlainSelection? made) = await MakeAsync(markdown).ConfigureAwait(false);
        ThreadCopy copy = Copy(outcome, made, isMoreThanShown, isWholeThread);
        return leavesOut && copy.Text.Length > 0 ? copy with { Notice = SelectionSentences.Join(copy.Notice, Changes.ChangesSentences.CopyLeavesOut), IsPart = true } : copy;
    });

    // Ctrl+A, and neither has an end been moved since nor has a row come after it. In a panel, a file or a dialog it isn't the thread that was taken.
    private bool IsWholeThread => LoadAll is not null && _isAll && _moving is { } end && end.Place == TextPlace.End && IndexOf(end.Row) == NextWithText(_rows.Count - 1, -1);

    /// <summary>Copies rows, all of each, whatever is selected (AC-4f): a reply, a message.</summary>
    internal Task CopyRowsAsync(IReadOnlyList<TextRow> rows, bool isMoreThanShown, IReplyMarkdown? markdown = null)
    {
        List<GatheredRow> gathered = Gather(rows, static _ => new RowSelection(TextPlace.Start, TextPlace.End));
        return CopyAsync(async () =>
        {
            (Outcome outcome, PlainSelection? made) = await PutTogetherAsync(gathered, markdown).ConfigureAwait(false);
            return Copy(outcome, made, isMoreThanShown);
        });
    }

    /// <summary>
    /// The one way to the clipboard from a thread (AC-4e): what the user asked for last wins, there is a most to it, and what goes wrong is said, with its type alone in the
    /// log. The user's own copy alone comes here (AC-8). <paramref name="make"/> begins at once, with what there is now.
    /// </summary>
    internal async Task CopyAsync(Func<Task<ThreadCopy>> make)
    {
        if (_clipboard is null)
        {
            return;
        }

        int copy = Places.Copies(this);
        ThreadCopy made;
        try
        {
            made = await make().ConfigureAwait(false);
        }
        catch (Exception failure)
        {
            Failed?.Invoke(failure.GetType().Name);
            made = new ThreadCopy(string.Empty, SelectionSentences.NotCopied);
        }

        _ui.Post(() =>
        {
            if (Places.IsLast(copy))
            {
                Put(made);
            }
        });
    }

    /// <summary>Nothing is there any more of what the menu was opened on.</summary>
    internal Task SayChangedAsync() => CopyAsync(static () => Task.FromResult(new ThreadCopy(string.Empty, SelectionSentences.HasChanged)));

    /// <summary>Copies a text that is at hand: a box's, a table's.</summary>
    internal void CopyInstead(string text)
    {
        _ = Places.Copies(this);
        _ = Put(new ThreadCopy(text));
    }

    /// <summary>Copies a table's source, and says so on its row once the clipboard has it: one that wasn't copied says nothing there (feature 0047, G-S17).</summary>
    internal void CopyTable(AgentBlockRow table, string source)
    {
        ArgumentNullException.ThrowIfNull(table);
        _ = Places.Copies(this);
        bool isCopied = Put(new ThreadCopy(source));
        _copiedEnds?.Dispose();
        _copiedEnds = null;
        _copiedTable?.IsCopied = false;
        _copiedTable = isCopied ? table : null;
        if (!isCopied)
        {
            return;
        }

        table.IsCopied = true;
        ITimer? ends = null;
        ends = _time.CreateTimer(_ => _ui.Post(() =>
        {
            // One that was already on its way when the next table was copied is no longer this one's.
            if (ReferenceEquals(_copiedEnds, ends))
            {
                table.IsCopied = false;
            }
        }), null, CopiedStays, Timeout.InfiniteTimeSpan);
        _copiedEnds = ends;
    }

    /// <returns>Whether the clipboard has the text.</returns>
    private bool Put(ThreadCopy copy)
    {
        // Nothing to copy, and why; no reason when what was selected went while it was put together.
        if (copy.Text.Length == 0)
        {
            if (copy.Notice.Length > 0)
            {
                Say(copy.Notice, warns: true);
            }

            return false;
        }

        if (copy.Text.Length > MostCharacters)
        {
            Say(SelectionSentences.TooLarge, warns: true);
            return false;
        }

        try
        {
            _clipboard?.SetText(copy.Text);
        }
        catch (Exception failure)
        {
            Failed?.Invoke(failure.GetType().Name);
            Say(SelectionSentences.NotCopied, warns: true);
            return false;
        }

        Announced?.Invoke(SelectionSentences.Copied);
        if (copy.Notice.Length > 0)
        {
            Say(copy.Notice, copy.IsPart);
        }
        else
        {
            Notice = string.Empty;
        }

        return true;
    }

    private static ThreadCopy Copy(Outcome outcome, PlainSelection? made, bool isMoreThanShown, bool isWholeThread = false) => outcome switch
    {
        Outcome.Made when made is not null => new ThreadCopy(made.Text, SelectionSentences.Join(
            isMoreThanShown && made.Text.Length > 0 ? isWholeThread ? SelectionSentences.CopiedWholeThread(made.Lines) : SelectionSentences.CopiedMoreThanShown(made.Lines) : string.Empty, made.HoldsCodes ? SelectionSentences.TextHoldsCodes : string.Empty)),
        Outcome.TooLarge => new ThreadCopy(string.Empty, SelectionSentences.TooLarge),
        _ => new ThreadCopy(string.Empty, SelectionSentences.NotCopied),
    };

    /// <summary>Another value once what is selected is another text, or none: a menu that was opened on it asks (AC-4f).</summary>
    internal (int, int) Version => (_turn, _textChanges);

    /// <summary>Several changes are one: what goes and comes back in between has not gone. Undone by <see cref="EndChange"/>.</summary>
    internal void BeginChange() => _changes++;

    internal void EndChange()
    {
        _changes--;
        SettleNow();
    }

    public void Dispose()
    {
        LetGo();
        Places.Leaves(this);
        _noticeEnds?.Dispose();
        _copiedEnds?.Dispose();
        _rows.WasReset -= LetGo;
        _rows.Inserted -= OnInserted;
        _rows.Removed -= OnRemoved;
        _rows.Replaced -= OnReplaced;
        _primary?.TakenInWindow -= Drop;
    }

    /// <summary>The nearest row with text from <paramref name="index"/> on, in the direction of <paramref name="step"/>; -1 for none.</summary>
    internal int NextWithText(int index, int step)
    {
        while (index >= 0 && index < _rows.Count && !RowAt(index).HasText)
        {
            index += step;
        }

        return index >= 0 && index < _rows.Count ? index : -1;
    }

    internal TextRow RowAt(int index) => (TextRow)_rows.RowAt(index);

    internal int IndexOf(TextRow row)
    {
        for (int index = _rows.Count - 1; index >= 0; index--)
        {
            if (ReferenceEquals(_rows.RowAt(index), row))
            {
                return index;
            }
        }

        return -1;
    }

    /// <summary>Which of two places is read first.</summary>
    internal int Compare(SelectionEnd one, SelectionEnd other) =>
        ReferenceEquals(one.Row, other.Row) ? one.Place.CompareTo(other.Place) : IndexOf(one.Row).CompareTo(IndexOf(other.Row));

    /// <summary>What a row draws, as it was when it was selected or as it is.</summary>
    internal RowText? TextOf(TextRow row) => _held.TryGetValue(row, out RowText? held) ? held : row.TextAt(Width);

    // Rows first, then parts, then letters: near enough to say which end is nearer. Less than nothing when the other is before the one.
    private long Distance(SelectionEnd one, SelectionEnd other)
    {
        // The end of a whole row is as far as a part can be, and still not a row away.
        int rows = IndexOf(other.Row) - IndexOf(one.Row);
        long parts = Math.Clamp((long)other.Place.Part - one.Place.Part, -MostParts, MostParts);
        return rows != 0 ? (long)rows << 40 : parts != 0 ? parts << 20 : other.Place.Letter - one.Place.Letter;
    }

    // As LetGo, when what took its place has the primary selection.
    private void Drop()
    {
        _turn++;
        _isAll = false;
        (_anchor, _moving) = (null, null);
        Put([], default, default);
    }

    /// <summary>Tells each row what of it is selected.</summary>
    private void Show()
    {
        if (_anchor is not { } anchor || _moving is not { } moving)
        {
            return;
        }

        (SelectionEnd first, SelectionEnd last) = Compare(anchor, moving) <= 0 ? (anchor, moving) : (moving, anchor);
        List<TextRow> rows = [];
        if (first != last)
        {
            int end = IndexOf(last.Row);
            int start = IndexOf(first.Row);
            rows.EnsureCapacity(end - start + 1);
            for (int index = start; index >= 0 && index <= end; index++)
            {
                TextRow row = RowAt(index);
                if (row.HasText)
                {
                    rows.Add(row);
                }
            }
        }

        Put(rows, first, last);
    }

    private void Put(List<TextRow> rows, SelectionEnd first, SelectionEnd last)
    {
        bool had = Exists;
        int put = ++_puts;
        foreach (TextRow row in rows)
        {
            row.SelectedAt = put;
        }

        foreach (TextRow row in _selected)
        {
            if (row.SelectedAt != put)
            {
                Forget(row);
                row.Selected = null;
            }
        }

        _selected.Clear();
        _selected.AddRange(rows);
        RowSelection whole = new(TextPlace.Start, TextPlace.End);
        foreach (TextRow row in rows)
        {
            bool isFirst = ReferenceEquals(row, first.Row);
            bool isLast = ReferenceEquals(row, last.Row);
            row.Selected = !isFirst && !isLast ? whole : new RowSelection(isFirst ? first.Place : TextPlace.Start, isLast ? last.Place : TextPlace.End);
            if (!row.IsTextFixed && !_held.ContainsKey(row) && row.TextAt(Width) is { } text)
            {
                _held.Add(row, text);
                row.PropertyChanged += OnRowChanged;
            }
        }

        if (had != Exists)
        {
            OnPropertyChanged(nameof(Exists));
        }
    }

    private void Forget(TextRow row)
    {
        if (_held.Remove(row))
        {
            row.PropertyChanged -= OnRowChanged;
            _changed.Remove(row);
        }
    }

    private void OnRowChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName != nameof(TextRow.Selected))
        {
            _changed.Add((TextRow)sender!);
            SettleNow();
        }
    }

    private void OnInserted(int index, int count)
    {
        if (Exists && AllGoesOn && _isAll && _moving is { } end && end.Place == TextPlace.End && index > IndexOf(end.Row))
        {
            _moving = end with { Row = RowAt(All().Last) };
            _areRowsChanged = true;
            SettleNow();
            return;
        }

        // Rows added below change nothing of it.
        if (Exists && index <= IndexOf(_selected[^1]))
        {
            _areRowsChanged = true;
            SettleNow();
        }
    }

    private void OnRemoved(int index, int count)
    {
        _areRowsChanged = true;
        SettleNow();
    }

    // A block that closed as another kind: another row for the same place in the reply.
    private void OnReplaced(int index)
    {
        _areRowsChanged = true;
        SettleNow();
    }

    /// <summary>
    /// What is selected of a row that has gone goes over to the one that stands for the same (<see cref="TextRow.Follows"/>): the card of the same request, made again as
    /// another waits behind it. False when there is none, or it says another thing where the selection is (AC-16).
    /// </summary>
    private bool GoOver()
    {
        HashSet<TextRow> there = new(Enumerable.Range(0, _rows.Count).Select(RowAt), ReferenceEqualityComparer.Instance);
        foreach (TextRow before in _selected.Where(row => !there.Contains(row)).ToArray())
        {
            int index = _rows.Count - 1;
            while (index >= 0 && !RowAt(index).Follows(before))
            {
                index--;
            }

            if (index < 0 || !_held.TryGetValue(before, out RowText? was) || before.Selected is not { } selection
                || RowAt(index).TextAt(Width) is not { } text || Kept(was, text, selection) is not { } kept)
            {
                return false;
            }

            TextRow now = RowAt(index);
            _anchor = Moved(_anchor);
            _moving = Moved(_moving);
            _selected[_selected.IndexOf(before)] = now;
            Forget(before);
            before.Selected = null;

            SelectionEnd? Moved(SelectionEnd? end) => end is not { } place || !ReferenceEquals(place.Row, before) ? end
                : new SelectionEnd(now, place.Place == selection.From ? kept.From : place.Place);
        }

        return true;
    }

    // Once what belongs together is over.
    private void SettleNow()
    {
        if (_changes > 0)
        {
            return;
        }

        if (_anchor is null)
        {
            _areRowsChanged = false;
            return;
        }

        foreach (TextRow row in _changed.ToArray())
        {
            _changed.Remove(row);
            if (!_held.TryGetValue(row, out RowText? was) || row.Selected is not { } selection)
            {
                continue;
            }

            if (row.TextAt(Width) is not { } now || Kept(was, now, selection) is not { } kept)
            {
                LetGo();
                return;
            }

            _held[row] = now;
            if (kept != selection)
            {
                _textChanges++;

                // Lines left the live window: the selection begins at the first there is.
                _anchor = From(_anchor);
                _moving = From(_moving);
                _areRowsChanged = true;
            }

            SelectionEnd? From(SelectionEnd? end) => end is { } place && ReferenceEquals(place.Row, row) && place.Place == selection.From ? place with { Place = kept.From } : end;
        }

        if (_areRowsChanged)
        {
            _areRowsChanged = false;
            FollowRows();
        }
    }

    private void FollowRows()
    {
        if (_isAll && All().First is >= 0 and int top)
        {
            _anchor = new SelectionEnd(RowAt(top), TextPlace.Start);
        }

        // Every row that was in it still is, in the same order; or what stands in its place is.
        if (!IsStillThere() && !(GoOver() && IsStillThere()))
        {
            LetGo();
            return;
        }

        Show();
    }

    private bool IsStillThere()
    {
        int first = _anchor is { } anchor ? IndexOf(anchor.Row) : -1;
        int last = _moving is { } moving ? IndexOf(moving.Row) : -1;
        if (first < 0 || last < 0)
        {
            return false;
        }

        (int index, int end) = (Math.Min(first, last), Math.Max(first, last));
        foreach (TextRow row in _selected)
        {
            while (index <= end && !ReferenceEquals(RowAt(index), row))
            {
                index++;
            }

            if (index++ > end)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// What is selected of a row whose text changed, or null when that isn't the same any more. What stands after the end may be anything. An output that comes, goes or
    /// loses its first lines is no other text, unless an end of the selection was in what has gone.
    /// </summary>
    private static RowSelection? Kept(RowText was, RowText now, RowSelection selection)
    {
        foreach (RowPart part in was.Parts)
        {
            bool isEnd = part.Id == selection.To.Part;
            if (part.Id < selection.From.Part || part.Id > selection.To.Part)
            {
                continue;
            }

            if (now.Find(part.Id) is not { } same)
            {
                if (isEnd || !part.ComesAndGoes)
                {
                    return null;
                }

                continue;
            }

            if (part.SaysWhatIsLeftOut && !isEnd && part.Id != selection.From.Part)
            {
                continue;
            }

            TextPart letters = selection.In(part.Id, part.Text.Length) ?? default;
            if ((!isEnd && same.Text.Length != part.Text.Length) || same.Text.Length < letters.Start + letters.Length
                || !same.Text.AsSpan(letters.Start, letters.Length).SequenceEqual(part.Text.AsSpan(letters.Start, letters.Length)))
            {
                return null;
            }
        }

        // Something new among what is selected.
        if (now.Parts.Any(part => !part.ComesAndGoes && part.Id > selection.From.Part && part.Id < selection.To.Part && was.Find(part.Id) is null))
        {
            return null;
        }

        if (selection.ComesFromAbove || now.Find(selection.From.Part) is not null)
        {
            return selection;
        }

        int first = ~now.IndexOf(selection.From.Part);
        return first < now.Parts.Count ? selection with { From = new TextPlace(now.Parts[first].Id, 0) } : null;
    }

    private async Task SayAsync(bool takesPrimary)
    {
        if (!Exists)
        {
            return;
        }

        int turn = _turn;
        (Outcome outcome, PlainSelection? made) = await MakeAsync().ConfigureAwait(false);
        _ui.Post(() =>
        {
            if (turn != _turn)
            {
                return;
            }

            takesPrimary &= !_isFromAll;
            try
            {
                if (outcome != Outcome.Made)
                {
                    if (takesPrimary)
                    {
                        // What was there is what was selected before this.
                        _primary?.Clear();
                    }

                    if (outcome != Outcome.Failed)
                    {
                        Say(outcome == Outcome.TooLarge ? SelectionSentences.TooLargeToCopy : SelectionSentences.NotAllLoaded, warns: true);
                    }

                    return;
                }

                if (made is not { Text.Length: > 0 })
                {
                    return;
                }

                if (takesPrimary)
                {
                    _primary?.Take(made.Text);
                }
            }
            catch (Exception failure)
            {
                Failed?.Invoke(failure.GetType().Name);
                return;
            }

            Announced?.Invoke(SelectionSentences.Selected(made.Words));
        });
    }

    /// <summary>What came of putting the text together.</summary>
    private enum Outcome
    {
        /// <summary>There is a text; an empty one when the selection went meanwhile.</summary>
        Made,
        TooLarge,

        /// <summary>All of the thread was wanted, and some of it didn't come.</summary>
        NotAll,
        Failed,
    }

    // Puts the text together off the UI thread: only which rows, and what each has now, is taken on it. Never throws: nobody waits for it who could say so.
    private async Task<(Outcome Outcome, PlainSelection? Text)> MakeAsync(IReplyMarkdown? markdown = null)
    {
        try
        {
            if (!_isAll || LoadAll is not { } load)
            {
                return await PutTogetherAsync(Gather(), markdown).ConfigureAwait(false);
            }

            // In turns of the UI thread that this comes back to.
            TaskCompletionSource<IReadOnlyList<GatheredRow>?> gathered = new(TaskCreationOptions.RunContinuationsAsynchronously);
            int turn = _turn;
            bool hasAll = await load().ConfigureAwait(false);
            _ui.Post(() =>
            {
                try
                {
                    // Another selection since is another copy's; one that is still there lacks what didn't come.
                    gathered.SetResult(turn != _turn ? [] : hasAll ? Gather() : null);
                }
                catch (Exception failure)
                {
                    gathered.SetException(failure);
                }
            });
            return await gathered.Task.ConfigureAwait(false) is { } rows ? await PutTogetherAsync(rows, markdown).ConfigureAwait(false) : (Outcome.NotAll, null);
        }
        catch (Exception failure)
        {
            Failed?.Invoke(failure.GetType().Name);
            return (Outcome.Failed, null);
        }
    }

    private async Task<(Outcome Outcome, PlainSelection? Text)> PutTogetherAsync(IReadOnlyList<GatheredRow> gathered, IReplyMarkdown? markdown)
    {
        double width = Width;
        try
        {
            return await Task.Run(Made).ConfigureAwait(false) is { } made ? (Outcome.Made, made) : (Outcome.TooLarge, null);
        }
        catch (OutOfMemoryException)
        {
            // As any that is too large: nothing is copied, and never a part.
            return (Outcome.TooLarge, null);
        }

        PlainSelection? Made()
        {
            // A text that never changes is asked for here: a file has a hundred thousand of them.
            SelectedRow[] rows = [.. gathered.Select(row => new SelectedRow(row.Text ?? row.Row.TextAt(width)!, row.Selection, row.FollowsTheLast) { Passed = row.Passed ?? [], Gaps = row.Gaps ?? [], Block = row.Block })];
            return markdown is null ? PlainText.Of(rows, MostCharacters) : MarkdownParts.Of(rows, markdown, MostCharacters);
        }
    }

    /// <summary>What is taken of a row on the UI thread.</summary>
    /// <param name="Text">What it draws now; null for one whose text never changes.</param>
    private readonly record struct GatheredRow(TextRow Row, RowText? Text, RowSelection Selection, bool FollowsTheLast, List<ReplyBlock>? Passed, ReplyBlock? Block, List<string>? Gaps)
    {
        public override string ToString() => nameof(GatheredRow);
    }

    private List<GatheredRow> Gather() => Gather(_selected, static row => row.Selected!.Value);

    /// <param name="chosen">In the thread's order.</param>
    private List<GatheredRow> Gather(IReadOnlyList<TextRow> chosen, Func<TextRow, RowSelection> selectionOf)
    {
        List<GatheredRow> rows = new(chosen.Count);
        int last = -1;
        int index = chosen.Count > 0 ? IndexOf(chosen[0]) : 0;
        foreach (TextRow row in chosen)
        {
            bool follows = true;
            List<ReplyBlock>? passed = null;
            List<string>? gaps = null;
            for (; !ReferenceEquals(RowAt(index), row); index++)
            {
                follows &= last < 0 || RowAt(index).DrawsNothing;
                if (last >= 0 && RowAt(index).PassedAs is { } gap)
                {
                    (gaps ??= []).Add(gap);
                }

                if (last >= 0 && RowAt(index) is AgentBlockRow { Block: { } between } reply)
                {
                    (passed ??= []).Add(new ReplyBlock(reply.Seq, between));
                }
            }

            last = index++;
            rows.Add(new GatheredRow(row, _held.GetValueOrDefault(row) ?? (row.IsTextFixed ? null : row.TextAt(Width)!), selectionOf(row), follows, passed, row is AgentBlockRow { Block: { } block } drawn ? new ReplyBlock(drawn.Seq, block) : null, gaps));
        }

        return rows;
    }

    private void Say(string notice, bool warns)
    {
        NoticeWarns = warns;
        Notice = notice;
        Announced?.Invoke(notice);
        EndNoticeLater();
    }

    /// <summary>The pointer is on the notice, which stays as long as it is, or has left it (DQ-463).</summary>
    internal void PointAtNotice(bool isOn)
    {
        _isPointedAt = isOn;
        EndNoticeLater();
    }

    private void EndNoticeLater()
    {
        _noticeEnds?.Dispose();
        _noticeEnds = null;
        if (_isPointedAt || !HasNotice)
        {
            return;
        }

        ITimer? ends = null;
        ends = _time.CreateTimer(_ => _ui.Post(() =>
        {
            // One that was already on its way when the pointer came, or another notice did, ends nothing.
            if (ReferenceEquals(_noticeEnds, ends))
            {
                Notice = string.Empty;
            }
        }), null, NoticeStays, Timeout.InfiniteTimeSpan);
        _noticeEnds = ends;
    }
}
