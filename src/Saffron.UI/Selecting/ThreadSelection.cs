using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Saffron.Contracts.Windowing;
using Saffron.UI.Controls;
using Saffron.UI.Infrastructure;
using Saffron.UI.Threads;

namespace Saffron.UI.Selecting;

/// <summary>One end of a selection: a place in the content, never in a view.</summary>
internal readonly record struct SelectionEnd(TranscriptRow Row, TextPlace Place)
{
    public override string ToString() => nameof(SelectionEnd);
}

/// <summary>
/// A thread's one selection (feature 0048, AC-1): two places in its rows, in the order they are read. Rows with no text, a card among them, are passed over. It keeps to its text:
/// it stays while other rows come, go or change, and goes when what is selected does (AC-5). Each row is told which of its letters are in it; copying asks no view (AC-3).
/// UI thread only, but for putting the text together. Nothing here logs or stores what is selected (AC-8a).
/// </summary>
public sealed partial class ThreadSelection : ObservableObject, IDisposable
{
    /// <summary>How long a notice stays: long enough to be read, and it is said to a screen reader as well.</summary>
    internal static readonly TimeSpan NoticeStays = TimeSpan.FromSeconds(6);

    private readonly VirtualRows<TranscriptRow> _rows;
    private readonly IUiDispatcher _ui;
    private readonly TimeProvider _time;
    private readonly IClipboardWriter? _clipboard;
    private readonly IPrimarySelection? _primary;

    // The rows with text in the selection, in order; of those whose text can change, what it was.
    private readonly List<TranscriptRow> _selected = [];
    private readonly Dictionary<TranscriptRow, RowText> _held = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<TranscriptRow> _changed = new(ReferenceEqualityComparer.Instance);

    private SelectionEnd? _anchor;
    private SelectionEnd? _moving;
    private bool _isAll;
    private bool _areRowsChanged;
    private int _changes;

    // What was taken since: a text that was still being put together then isn't what the user has now.
    private int _turn;
    private int _copies;
    private ITimer? _noticeEnds;

    /// <param name="primary">Null where the desktop has none.</param>
    public ThreadSelection(VirtualRows<TranscriptRow> rows, IUiDispatcher ui, TimeProvider time, IClipboardWriter? clipboard = null, IPrimarySelection? primary = null)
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

    /// <summary>Has the older rows of the thread that aren't loaded come, all of them; null when there are none. Set by the thread.</summary>
    internal Func<Task>? LoadAll { get; set; }

    /// <summary>All of the thread is wanted, also what isn't loaded yet.</summary>
    internal bool WantsAll => _isAll;

    /// <summary>The end that a drag or a key moves.</summary>
    internal SelectionEnd? Moving => _moving;

    /// <summary>The end that stays.</summary>
    internal SelectionEnd? Anchor => _anchor;

    /// <summary>The rows of the selection, for what is asked of the screen: the first and the last.</summary>
    internal (int First, int Last)? Range => Exists ? (IndexOf(_selected[0]), IndexOf(_selected[^1])) : null;

    /// <summary>Selects from one place to another; between two that are the same nothing is, and the first is kept for a selection that begins there.</summary>
    internal void Select(SelectionEnd anchor, SelectionEnd moving)
    {
        _isAll = false;
        _turn++;
        (_anchor, _moving) = (anchor, moving);
        Show();
    }

    /// <summary>Moves the end that was moved last.</summary>
    internal void Extend(SelectionEnd to)
    {
        if (_anchor is { } anchor)
        {
            Select(anchor, to);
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
        bool isNearFirst = Compare(to, first) <= 0 || (Compare(to, last) < 0 && Distance(first, to) < Distance(to, last));
        Select(isNearFirst ? last : first, to);
    }

    /// <summary>Everything in the thread, with what isn't loaded yet: that comes in while the selection stands, above the rest of it.</summary>
    internal async Task SelectAllAsync()
    {
        int first = NextWithText(0, 1);
        int last = NextWithText(_rows.Count - 1, -1);
        if (first < 0)
        {
            return;
        }

        LetOthersGo();
        Select(new SelectionEnd(_rows[first], TextPlace.Start), new SelectionEnd(_rows[last], TextPlace.End));
        _isAll = true;
        await SayAsync(takesPrimary: false).ConfigureAwait(false);
    }

    /// <summary>What else in the window is selected isn't any more: there is one selection.</summary>
    internal void LetOthersGo() => _primary?.Clear();

    /// <summary>The user has let go of the button, or of Shift: what they took goes to the primary selection, once, and a screen reader hears how much it is.</summary>
    internal Task TakenAsync() => Taking = SayAsync(takesPrimary: true);

    /// <summary>The last of those, on its way: a test waits for it to see that there was none.</summary>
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

    /// <summary>Copies it, as plain text. The user's own copy alone comes here (AC-8).</summary>
    /// <param name="isMoreThanShown">Some of it isn't on the screen.</param>
    internal async Task CopyAsync(bool isMoreThanShown)
    {
        if (!Exists || _clipboard is null)
        {
            return;
        }

        int copy = ++_copies;
        PlainSelection? made = await MakeAsync().ConfigureAwait(false);
        _ui.Post(() =>
        {
            if (copy != _copies)
            {
                return;
            }

            if (made is null)
            {
                Say(SelectionSentences.TooLarge);
                return;
            }

            // It went while it was put together.
            if (made.Text.Length == 0)
            {
                return;
            }

            _clipboard.SetText(made.Text);
            Announced?.Invoke(SelectionSentences.Copied);
            if (isMoreThanShown)
            {
                Say(SelectionSentences.CopiedMoreThanShown(made.Lines));
            }
            else
            {
                Notice = string.Empty;
            }
        });
    }

    /// <summary>Something else in the thread is copied: a selection still being put together doesn't take its place.</summary>
    internal void CopyInstead(string text)
    {
        _copies++;
        _clipboard?.SetText(text);
    }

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
        _noticeEnds?.Dispose();
        _rows.WasReset -= LetGo;
        _rows.Inserted -= OnInserted;
        _rows.Removed -= OnRemoved;
        _rows.Replaced -= OnReplaced;
        _primary?.TakenInWindow -= Drop;
    }

    /// <summary>The nearest row with text from <paramref name="index"/> on, in the direction of <paramref name="step"/>; -1 for none.</summary>
    internal int NextWithText(int index, int step)
    {
        while (index >= 0 && index < _rows.Count && !_rows[index].HasText)
        {
            index += step;
        }

        return index >= 0 && index < _rows.Count ? index : -1;
    }

    internal TranscriptRow RowAt(int index) => _rows[index];

    internal int IndexOf(TranscriptRow row) => _rows.LastIndexOf(other => ReferenceEquals(other, row));

    /// <summary>Which of two places is read first.</summary>
    internal int Compare(SelectionEnd one, SelectionEnd other) =>
        ReferenceEquals(one.Row, other.Row) ? one.Place.CompareTo(other.Place) : IndexOf(one.Row).CompareTo(IndexOf(other.Row));

    /// <summary>What a row draws, as it was when it was selected or as it is.</summary>
    internal RowText? TextOf(TranscriptRow row) => _held.TryGetValue(row, out RowText? held) ? held : row.TextAt(Width);

    // Rows first, then parts, then letters: near enough to say which end is nearer.
    private long Distance(SelectionEnd one, SelectionEnd other)
    {
        (int rows, int parts) = (IndexOf(other.Row) - IndexOf(one.Row), other.Place.Part - one.Place.Part);
        return rows != 0 ? (long)rows << 40 : parts != 0 ? (long)parts << 20 : other.Place.Letter - one.Place.Letter;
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
        List<TranscriptRow> rows = [];
        if (first != last)
        {
            int end = IndexOf(last.Row);
            for (int index = IndexOf(first.Row); index >= 0 && index <= end; index++)
            {
                if (_rows[index].HasText)
                {
                    rows.Add(_rows[index]);
                }
            }
        }

        Put(rows, first, last);
    }

    private void Put(List<TranscriptRow> rows, SelectionEnd first, SelectionEnd last)
    {
        bool had = Exists;
        HashSet<TranscriptRow> now = new(rows, ReferenceEqualityComparer.Instance);
        foreach (TranscriptRow row in _selected)
        {
            if (!now.Contains(row))
            {
                Forget(row);
                row.Selected = null;
            }
        }

        _selected.Clear();
        _selected.AddRange(rows);
        foreach (TranscriptRow row in rows)
        {
            row.Selected = new RowSelection(
                ReferenceEquals(row, first.Row) ? first.Place : TextPlace.Start,
                ReferenceEquals(row, last.Row) ? last.Place : TextPlace.End);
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

        if (Exists)
        {
            Notice = string.Empty;
        }
    }

    private void Forget(TranscriptRow row)
    {
        if (_held.Remove(row))
        {
            row.PropertyChanged -= OnRowChanged;
            _changed.Remove(row);
        }
    }

    private void OnRowChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName != nameof(TranscriptRow.Selected))
        {
            _changed.Add((TranscriptRow)sender!);
            SettleNow();
        }
    }

    private void OnInserted(int index, int count)
    {
        // Rows added below change nothing of it; those that come above do when all of the thread is selected.
        if (Exists && (_isAll || index <= IndexOf(_selected[^1])))
        {
            _areRowsChanged = true;
            SettleNow();
        }
    }

    private void OnRemoved(int index, int count)
    {
        if (_anchor is not null)
        {
            _areRowsChanged = true;
            SettleNow();
        }
    }

    // A block that closed as another kind: another row for the same place in the reply.
    private void OnReplaced(int index)
    {
        if (_rows[index] is not AgentBlockRow now || _held.Keys.OfType<AgentBlockRow>().FirstOrDefault(row => row.Seq == now.Seq && row.BlockIndex == now.BlockIndex) is not { } before)
        {
            _areRowsChanged |= _anchor is not null;
            SettleNow();
            return;
        }

        RowSelection selection = before.Selected!.Value;
        if (now.TextAt(Width) is not { } text || Kept(_held[before], text, selection) is null)
        {
            LetGo();
            return;
        }

        _anchor = Moved(_anchor);
        _moving = Moved(_moving);
        Show();

        SelectionEnd? Moved(SelectionEnd? end) => end is { } place && ReferenceEquals(place.Row, before) ? place with { Row = now } : end;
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
            _changed.Clear();
            _areRowsChanged = false;
            return;
        }

        foreach (TranscriptRow row in _changed.ToArray())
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
                // Lines left the live window: the selection begins at the first there is.
                _anchor = From(_anchor);
                _moving = From(_moving);
                _areRowsChanged = true;
            }

            if (row.IsTextFixed)
            {
                Forget(row);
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
        if (_isAll && NextWithText(0, 1) is >= 0 and int top)
        {
            _anchor = new SelectionEnd(_rows[top], TextPlace.Start);
        }

        int first = _anchor is { } anchor ? IndexOf(anchor.Row) : -1;
        int last = _moving is { } moving ? IndexOf(moving.Row) : -1;
        if (first < 0 || last < 0)
        {
            LetGo();
            return;
        }

        // Every row that was in it still is, in the same order.
        (int index, int end) = (Math.Min(first, last), Math.Max(first, last));
        foreach (TranscriptRow row in _selected)
        {
            while (index <= end && !ReferenceEquals(_rows[index], row))
            {
                index++;
            }

            if (index++ > end)
            {
                LetGo();
                return;
            }
        }

        Show();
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
                if (isEnd || part.Id < CallTexts.AllowedBy)
                {
                    return null;
                }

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
        if (now.Parts.Any(part => part.Id < CallTexts.AllowedBy && part.Id > selection.From.Part && part.Id < selection.To.Part && was.Find(part.Id) is null))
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
        PlainSelection? made = await MakeAsync().ConfigureAwait(false);
        _ui.Post(() =>
        {
            if (turn != _turn || made is not { Text.Length: > 0 })
            {
                return;
            }

            if (takesPrimary)
            {
                _primary?.Take(made.Text);
            }

            Announced?.Invoke(SelectionSentences.Selected(made.Words));
        });
    }

    // Puts the text together off the UI thread: only which rows, and what each has now, is taken on it.
    private async Task<PlainSelection?> MakeAsync()
    {
        if (_isAll && LoadAll is { } load)
        {
            // In turns of the UI thread that this comes back to.
            TaskCompletionSource<IReadOnlyList<SelectedRow>> gathered = new(TaskCreationOptions.RunContinuationsAsynchronously);
            int turn = _turn;
            await load().ConfigureAwait(false);
            _ui.Post(() => gathered.SetResult(turn == _turn ? Gather() : []));
            return await PutTogetherAsync(await gathered.Task.ConfigureAwait(false)).ConfigureAwait(false);
        }

        return await PutTogetherAsync(Gather()).ConfigureAwait(false);
    }

    private static async Task<PlainSelection?> PutTogetherAsync(IReadOnlyList<SelectedRow> rows)
    {
        try
        {
            return await Task.Run(() => PlainText.Of(rows)).ConfigureAwait(false);
        }
        catch (OutOfMemoryException)
        {
            // As any that is too large: nothing is copied, and never a part.
            return null;
        }
    }

    private List<SelectedRow> Gather()
    {
        List<SelectedRow> rows = new(_selected.Count);
        int last = -1;
        int index = Exists ? IndexOf(_selected[0]) : 0;
        foreach (TranscriptRow row in _selected)
        {
            bool follows = true;
            for (; !ReferenceEquals(_rows[index], row); index++)
            {
                follows &= last < 0 || _rows[index].DrawsNothing;
            }

            last = index++;
            rows.Add(new SelectedRow(TextOf(row)!, row.Selected!.Value, follows));
        }

        return rows;
    }

    private void Say(string notice)
    {
        Notice = notice;
        Announced?.Invoke(notice);
        _noticeEnds?.Dispose();
        _noticeEnds = _time.CreateTimer(_ => _ui.Post(() => Notice = Notice == notice ? string.Empty : Notice), null, NoticeStays, Timeout.InfiniteTimeSpan);
    }
}
