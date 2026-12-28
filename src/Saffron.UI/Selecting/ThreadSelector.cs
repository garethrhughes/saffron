using System.Globalization;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;
using Saffron.Contracts.Input;
using Saffron.UI.Controls;
using Saffron.UI.Design;
using Saffron.UI.Threads;

namespace Saffron.UI.Selecting;

/// <summary>
/// What the pointer and the keys do to a thread's selection (feature 0048, AC-2, AC-6, AC-6a and AC-11 to AC-13). It answers no card and gives no button the keyboard: a press that is a
/// selection is nobody else's, and while one is held the list shows nobody what comes by (<see cref="VirtualList.IsSelecting"/>). UI thread only.
/// </summary>
internal sealed partial class ThreadSelector
{
    private static readonly KeyChord Escape = new(KeyModifiers.None, KeyNames.Escape);

    private enum Unit
    {
        Letter,
        Word,
        Whole,
    }

    private readonly VirtualList _list;
    private readonly TextOnScreen _screen;
    private readonly List<IDisposable> _keys = [];
    private ThreadViewModel? _thread;

    // The press: where it went down, and once it selects, what it began with.
    private Point _pressedAt;
    private Point _pointer;
    private TextHit? _pressed;
    private bool _isSelecting;
    private Unit _unit;
    private (SelectionEnd First, SelectionEnd Last) _began;
    private (TranscriptRow Row, View View, ISelectionBox Box)? _box;
    private bool _isMoving;
    private long _movedAt;

    // The command's row that the first press of a double one may have opened or closed, and how it was.
    private (ToolCallRow Row, bool WasOpen, TextHit Hit)? _row;

    // Where Shift with Up and Down keeps to, and whether Shift has been down since a key moved an end.
    private double? _column;
    private bool _isByKeys;
    private bool _wasEscaped;

    // The menu has closed, and Enter or Space hasn't been pressed anew since.
    private bool _wasInMenu;

    public ThreadSelector(VirtualList list)
    {
        _list = list;
        _screen = new TextOnScreen(list);
        TextDrag.SetDrag(list, new TextDrag { Pressed = Press, Moved = Move, Released = () => End(isReleased: true), Broken = () => End(isReleased: false) });
        SecondPress.SetPressed(list, PressSecond);
        list.SizeChanged += (_, _) => TellWidth();
        list.Hidden += () =>
        {
            _thread?.TextMenu.Close(givesKeysBack: true);
            LetGo();
        };
    }

    private ThreadSelection? Selection => _thread?.Selection;

    /// <summary>Another thread is shown in the list, or none.</summary>
    public void Follow(ThreadViewModel? thread)
    {
        if (ReferenceEquals(thread, _thread))
        {
            return;
        }

        if (_thread is { } before)
        {
            before.TextMenu.Close(givesKeysBack: true);
            before.TextMenu.Closing -= OnMenuCloses;
            before.Dialogs.PropertyChanged -= OnDialog;
        }

        LetGo();
        foreach (IDisposable key in _keys)
        {
            key.Dispose();
        }

        _keys.Clear();
        _thread = thread;
        if (thread is null)
        {
            return;
        }

        TellWidth();
        thread.TextMenu.Closing += OnMenuCloses;
        thread.Dialogs.PropertyChanged += OnDialog;
        Listen(Escape, OnEscape);
        Listen(KeyboardStop.Menu, OnMenuKey);
        Listen(KeyboardStop.MenuAsKeys, OnMenuKey);
        Listen(new KeyChord(KeyModifiers.None, KeyNames.Enter), OnChoosing);
        Listen(new KeyChord(KeyModifiers.None, KeyNames.Space), OnChoosing);
        Listen(KeyboardStop.Copy, OnCopy);
        Listen(KeyboardStop.SelectAll, OnSelectAll);
        foreach (string key in new[] { KeyboardStop.Left, KeyboardStop.Right, KeyboardStop.Up, KeyboardStop.Down })
        {
            Listen(new KeyChord(KeyModifiers.Shift, key), () => OnArrow(key));
        }

        void Listen(KeyChord chord, Func<bool> handler) => _keys.Add(thread.Keyboard.RegisterFirst(chord, handler));
    }

    private void TellWidth() => Selection?.Width = _list.Width;

    private void LetGo()
    {
        End(isReleased: false);
        Selection?.LetGo();
    }

    private TextPress Press(PointerSpot spot, int count)
    {
        End(isReleased: false);
        Point point = new(spot.X, spot.Y);
        if (Selection is not { } selection || _screen.RowAt(point.Y) is not { } on || !on.Row.HasText || on.View is not IDrawsSelection drawn
            || point.Y < on.View.Y - _list.ScrollY || point.Y > on.View.Y + on.View.Height - _list.ScrollY || IsOnButton(on.View, drawn, point))
        {
            _row = null;
            return TextPress.Passed;
        }

        ISelectionBox? box = drawn.Boxes.FirstOrDefault(box => box.Scrolls && _screen.BoundsOf(box.Pane).Contains(point));
        if ((box is null ? _screen.At(point, selection) : _screen.At(point, on.Row, box)) is not { } hit)
        {
            return TextPress.Passed;
        }

        LeaveOthers();
        (_pressedAt, _pointer, _pressed) = (point, point, hit);
        _box = box is null ? null : (on.Row, on.View, box);
        if (spot.Shift && selection.Exists)
        {
            Begin(Unit.Letter);
            selection.MoveNearer(hit.End);
            _began = (selection.Anchor!.Value, selection.Anchor.Value);
            return TextPress.Selects;
        }

        if (count > 1)
        {
            // The first press may have opened the row, and moved it.
            hit = _row?.Hit ?? hit;
            PutRowBack();
            Begin(count == 2 ? Unit.Word : Unit.Whole);
            _began = UnitAt(hit);
            selection.LetOthersGo();
            selection.Select(_began.First, _began.Last);
            return TextPress.Selects;
        }

        selection.LetGo();
        _row = drawn.RowButton is not null && on.Row is ToolCallRow call ? (call, call.IsOpen, hit) : null;
        _began = (hit.End, hit.End);
        return TextPress.MayBecome;
    }

    private bool Move(PointerSpot spot)
    {
        _pointer = new Point(spot.X, spot.Y);
        if (_pressed is null || Selection is not { } selection)
        {
            return false;
        }

        if (!_isSelecting)
        {
            if (Math.Abs(_pointer.X - _pressedAt.X) <= Metrics.TextSelection.PressReach && Math.Abs(_pointer.Y - _pressedAt.Y) <= Metrics.TextSelection.PressReach)
            {
                return false;
            }

            Begin(Unit.Letter);
            selection.LetOthersGo();
            selection.Select(_began.First, _began.First);
        }
        else if (selection.Anchor is null)
        {
            // What was selected isn't there any more: the drag is over, and the rest of it is nobody's.
            End(isReleased: false);
            return true;
        }

        Reach();
        FollowPointer();
        return true;
    }

    private void Begin(Unit unit)
    {
        (_isSelecting, _unit) = (true, unit);
        _list.IsSelecting = true;
        _box?.Box.SetSelecting(true);
    }

    private void End(bool isReleased)
    {
        bool selected = _isSelecting;
        (_pressed, _isSelecting) = (null, false);
        (_isByKeys, _column) = (false, null);
        _box?.Box.SetSelecting(false);
        _box = null;
        _list.IsSelecting = false;
        if (selected && isReleased)
        {
            _ = Selection?.TakenAsync();
        }
    }

    /// <summary>The selection goes from what was pressed to what is under the pointer, by letters, words or paragraphs as it began.</summary>
    private void Reach()
    {
        if (Selection is not { Anchor: not null } selection || HitNow(selection) is not { } hit)
        {
            return;
        }

        (SelectionEnd first, SelectionEnd last) = _unit == Unit.Letter ? (hit.End, hit.End) : UnitAt(hit);
        if (selection.Compare(first, _began.First) < 0)
        {
            selection.Select(_began.Last, first);
        }
        else
        {
            selection.Select(_began.First, selection.Compare(last, _began.Last) > 0 || _unit == Unit.Letter ? last : _began.Last);
        }
    }

    private TextHit? HitNow(ThreadSelection selection)
    {
        if (_box is { } within)
        {
            return ReferenceEquals(within.View.BindingContext, within.Row) ? _screen.At(_pointer, within.Row, within.Box) : null;
        }

        return _screen.At(new Point(_pointer.X, Math.Clamp(_pointer.Y, 0, _list.Height)), selection);
    }

    // While the pointer is held past an edge, what is selected in moves under it, once for each frame that is painted.
    private void FollowPointer()
    {
        if (_isMoving || _thread is not { } thread || Step(1) == default)
        {
            return;
        }

        (_isMoving, _movedAt) = (true, thread.Time.GetTimestamp());
        thread.Frames.AfterPaint(MoveOn);
    }

    private void MoveOn()
    {
        _isMoving = false;
        if (!_isSelecting || _thread is not { } thread)
        {
            return;
        }

        // A window that stood still for a while doesn't jump.
        double seconds = Math.Min(thread.Time.GetElapsedTime(_movedAt).TotalSeconds, 0.1);
        (double x, double y) = Step(seconds);
        bool isSoon = (x, y) != default && Math.Abs(x) < 1 && Math.Abs(y) < 1;
        bool moved = !isSoon && (_box is { } within ? within.Box.ScrollBy(x, y) : y != 0 && _list.ScrollBySelection(y));
        Reach();
        if (isSoon)
        {
            // Less than a pixel to go: what passed of the time counts for the next frame.
            _isMoving = true;
            thread.Frames.AfterPaint(MoveOn);
        }
        else if (moved)
        {
            FollowPointer();
        }
    }

    private (double X, double Y) Step(double seconds)
    {
        if (_box is not { } within)
        {
            return (0, Speed(_pointer.Y, 0, _list.Height) * seconds);
        }

        Rect pane = _screen.BoundsOf(within.Box.Pane);
        return (Speed(_pointer.X, pane.Left, pane.Right) * seconds, Speed(_pointer.Y, pane.Top, pane.Bottom) * seconds);
    }

    private static double Speed(double at, double from, double to)
    {
        double past = at < from ? at - from : at > to ? at - to : 0;
        return past == 0 ? 0 : Math.Sign(past) * Math.Min(Metrics.TextSelection.ScrollSpeedMost, Metrics.TextSelection.ScrollSpeed + (Math.Abs(past) * Metrics.TextSelection.ScrollSpeedPerPixel));
    }

    private (SelectionEnd First, SelectionEnd Last) UnitAt(TextHit hit)
    {
        TranscriptRow row = hit.End.Row;
        if (Selection?.TextOf(row) is not { } text || text.Find(hit.End.Place.Part) is not { } part)
        {
            return (hit.End, hit.End);
        }

        if (_unit == Unit.Word)
        {
            Contracts.Windowing.TextPart word = WordAt.In(part, hit.On);
            return (At(part.Id, word.Start), At(part.Id, word.Start + word.Length));
        }

        if (part.IsOfLine)
        {
            RowPart last = text.Parts.Last(one => one.IsOfLine);
            return (At(text.Parts.First(one => one.IsOfLine).Id, 0), At(last.Id, last.Text.Length));
        }

        if (!part.HasLines)
        {
            return (At(part.Id, 0), At(part.Id, part.Text.Length));
        }

        int on = Math.Min(hit.End.Place.Letter, part.Text.Length);
        int end = part.Text.IndexOf('\n', on);
        return (At(part.Id, on == 0 ? 0 : part.Text.LastIndexOf('\n', on - 1) + 1), At(part.Id, end < 0 ? part.Text.Length : end));

        SelectionEnd At(int id, int letter) => new(row, new TextPlace(id, letter));
    }

    private void PutRowBack()
    {
        if (_row is { } pressed && pressed.Row.IsOpen != pressed.WasOpen && pressed.Row.ToggleCommand.CanExecute(null))
        {
            pressed.Row.ToggleCommand.Execute(null);
        }

        _row = null;
    }

    // A press on one is the button's, also when it can't be pressed; the one that is all of a command's row is text as well, and a link's stop lets the pointer through.
    private bool IsOnButton(View view, IDrawsSelection drawn, Point point) => ((IVisualTreeElement)view).GetVisualTreeDescendants().OfType<View>()
        .Any(button => button is ContentButton or Button or InputView or CheckBox or Switch && !button.InputTransparent && !ReferenceEquals(button, drawn.RowButton) && IsShownIn(button, view) && _screen.BoundsOf(button).Contains(point));

    private static bool IsShownIn(VisualElement part, VisualElement view)
    {
        for (Element? at = part; at is VisualElement element; at = at.Parent)
        {
            if (!element.IsVisible)
            {
                return false;
            }

            if (ReferenceEquals(element, view))
            {
                return true;
            }
        }

        return true;
    }

    // What has the keyboard outside of the thread lets go of it, as a field did when a text was pressed; nothing in the thread is given it (AC-6).
    private void LeaveOthers()
    {
        if (!KeyboardFocus.IsIn(_list))
        {
            KeyboardFocus.LeaveInPlatform?.Invoke();
        }
    }

    private bool OnEscape()
    {
        if (_thread is not { } thread || Selection is not { } selection || IsUnderAnother(thread))
        {
            return false;
        }

        // Still the press that closed the menu, or let go of the selection.
        if (_wasEscaped && thread.Keyboard.IsRepeat)
        {
            return true;
        }

        if (thread.TextMenu.IsOpen)
        {
            thread.TextMenu.Close();
            _wasEscaped = true;
            return true;
        }

        if ((selection.Exists || _isSelecting) && _list.IsShown)
        {
            LetGo();
            _wasEscaped = true;
            return true;
        }

        _wasEscaped = false;
        return false;
    }

    // Still the press that chose an entry: what has the keyboard again, as a call's row, isn't pressed by it.
    private bool OnChoosing()
    {
        _wasInMenu = _wasInMenu && _thread is { Keyboard.IsRepeat: true };
        return _wasInMenu;
    }

    private bool OnCopy()
    {
        if (_thread is { TextMenu.IsOpen: true } under)
        {
            under.TextMenu.Take(under.Keyboard.Describe(KeyboardStop.Copy));
            return true;
        }

        if (_thread is not { } thread || Selection is not { Exists: true } selection || !_list.IsShown || IsStopElsewhere() || IsUnderAnother(thread))
        {
            return false;
        }

        if (!thread.Keyboard.IsRepeat)
        {
            _ = selection.CopyAsync(IsMoreThanShown(selection));
        }

        return true;
    }

    private bool OnSelectAll()
    {
        if (_thread is { TextMenu.IsOpen: true } under)
        {
            under.TextMenu.Take(under.Keyboard.Describe(KeyboardStop.SelectAll));
            return true;
        }

        if (_thread is not { } thread || !IsForThread(thread))
        {
            return false;
        }

        if (!thread.Keyboard.IsRepeat)
        {
            SelectAll();
        }

        return true;
    }

    private void SelectAll()
    {
        End(isReleased: false);
        _ = Selection?.SelectAllAsync();
    }

    private bool OnArrow(string key)
    {
        if (_thread is not { } thread || Selection is not { Exists: true, Moving: { } moving } selection || _isSelecting || !IsForThread(thread))
        {
            return false;
        }

        SelectionEnd? to = key switch
        {
            KeyboardStop.Left => ByLetter(selection, moving, -1),
            KeyboardStop.Right => ByLetter(selection, moving, 1),
            KeyboardStop.Up => ByLine(selection, moving, -1),
            _ => ByLine(selection, moving, 1),
        };
        if (key is KeyboardStop.Left or KeyboardStop.Right)
        {
            _column = null;
        }

        if (!_isByKeys)
        {
            _isByKeys = true;
            _list.IsSelecting = true;
            thread.Keyboard.WhenShiftIsUp(() =>
            {
                if (_isByKeys)
                {
                    _isByKeys = false;
                    _column = null;
                    _list.IsSelecting = false;
                    _ = selection.TakenAsync();
                }
            });
        }

        if (to is { } end)
        {
            selection.Extend(end);
            ShowEnd(selection, end);
        }

        return true;
    }

    // The keys are the thread's: no text or list elsewhere has them, and nothing is open over it that takes keys.
    private bool IsForThread(ThreadViewModel thread) => _list.IsShown && !IsStopElsewhere() && KeyboardFocus.IsInTextInPlatform?.Invoke() != true
        && !IsUnderAnother(thread) && !thread.TextMenu.IsOpen;

    // What is on top has the keys (AC-20): a dialog, a menu or a list.
    private static bool IsUnderAnother(ThreadViewModel thread) => thread.Dialogs.Current is not null || thread.IsMoreMenuOpen || thread.Composer.IsAllowanceListOpen;

    private bool IsStopElsewhere()
    {
        for (Element? at = KeyboardStop.Focused; at is not null; at = at.Parent)
        {
            if (ReferenceEquals(at, _list))
            {
                return false;
            }
        }

        return KeyboardStop.Focused is not null;
    }

    private static SelectionEnd? ByLetter(ThreadSelection selection, SelectionEnd at, int step)
    {
        if (Settled(selection, at) is not { } settled)
        {
            return null;
        }

        (RowText text, int index, int letter) = settled;
        string own = text.Parts[index].Text;
        if (step > 0 ? letter < own.Length : letter > 0)
        {
            int to = step > 0 ? letter + StringInfo.GetNextTextElementLength(own, letter)
                : StringInfo.ParseCombiningCharacters(own).Last(start => start < letter);
            return at with { Place = new TextPlace(text.Parts[index].Id, to) };
        }

        return Beside(selection, at.Row, text, index, step) is { } next ? next.End with { Place = new TextPlace(next.Part.Id, step > 0 ? 0 : next.Part.Text.Length) } : null;
    }

    private SelectionEnd? ByLine(ThreadSelection selection, SelectionEnd at, int step)
    {
        if (Settled(selection, at) is not { } settled)
        {
            return null;
        }

        (RowText text, int index, int letter) = settled;
        RowPart part = text.Parts[index];
        IReadOnlyList<ShownText> texts = Shown(at.Row);
        ShownText? label = texts.Where(one => one.Text.Part == part.Id).Select(one => (ShownText?)one).FirstOrDefault();
        if (label is { } shown && TextOnScreen.PlaceOf(shown, letter) is { } place)
        {
            double x = _column ??= place.X;
            double y = step > 0 ? place.Bottom + 1 : place.Top - 1;
            Rect whole = _screen.BoundsOf(shown.Text.Label);
            if (y > whole.Top && y < whole.Bottom)
            {
                // Another line of the same text, also where a box doesn't show it.
                return TextOnScreen.In(at.Row, shown with { Shown = whole }, new Point(x, y))?.End;
            }

            // The nearest text above or under it in the same row: not what is beside it.
            double edge = step > 0 ? whole.Bottom : whole.Top;
            ShownText[] beyond = [.. texts.Where(one => step > 0 ? one.Shown.Top >= edge - 1 : one.Shown.Bottom <= edge + 1)];
            if (beyond.Length > 0)
            {
                double line = step > 0 ? beyond.Min(one => one.Shown.Top) + 1 : beyond.Max(one => one.Shown.Bottom) - 1;
                return TextOnScreen.In(at.Row, beyond, new Point(x, line))?.End;
            }

            int row = selection.NextWithText(selection.IndexOf(at.Row) + step, step);
            if (part.Id < CallTexts.FirstLine && row >= 0 && Shown(selection.RowAt(row)) is { Count: > 0 } next)
            {
                double line = step > 0 ? next.Min(one => one.Shown.Top) + 1 : next.Max(one => one.Shown.Bottom) - 1;
                return TextOnScreen.In(selection.RowAt(row), next, new Point(x, line))?.End;
            }
        }

        // What has no view: the text before or after, as far in as here.
        return Beside(selection, at.Row, text, index, step) is { } beside
            ? beside.End with { Place = new TextPlace(beside.Part.Id, Math.Min(letter, beside.Part.Text.Length)) }
            : null;
    }

    private IReadOnlyList<ShownText> Shown(TranscriptRow row) =>
        _list.RealisedRows.Select(one => one.View).FirstOrDefault(view => ReferenceEquals(view.BindingContext, row)) is IDrawsSelection drawn ? _screen.TextsOf(drawn) : [];

    // An end that is all of a row's, as the part and the letter it is.
    private static (RowText Text, int Index, int Letter)? Settled(ThreadSelection selection, SelectionEnd end)
    {
        if (selection.TextOf(end.Row) is not { Parts.Count: > 0 } text)
        {
            return null;
        }

        int index = end.Place == TextPlace.Start ? 0 : end.Place == TextPlace.End ? text.Parts.Count - 1 : text.IndexOf(end.Place.Part);
        return index < 0 ? null : (text, index, end.Place == TextPlace.End ? text.Parts[index].Text.Length : Math.Min(end.Place.Letter, text.Parts[index].Text.Length));
    }

    private static (SelectionEnd End, RowPart Part)? Beside(ThreadSelection selection, TranscriptRow row, RowText text, int index, int step)
    {
        if (index + step >= 0 && index + step < text.Parts.Count)
        {
            RowPart part = text.Parts[index + step];
            return (new SelectionEnd(row, new TextPlace(part.Id, 0)), part);
        }

        int beside = selection.NextWithText(selection.IndexOf(row) + step, step);
        if (beside < 0 || selection.TextOf(selection.RowAt(beside)) is not { } next)
        {
            return null;
        }

        RowPart first = next.Parts[step > 0 ? 0 : ^1];
        return (new SelectionEnd(selection.RowAt(beside), new TextPlace(first.Id, 0)), first);
    }

    // The end that a key moved is brought into view.
    private void ShowEnd(ThreadSelection selection, SelectionEnd end)
    {
        ShownText? label = Shown(end.Row).Where(text => text.Text.Part == end.Place.Part).Select(text => (ShownText?)text).FirstOrDefault();
        if (label is not { } shown || TextOnScreen.PlaceOf(shown, end.Place.Letter) is not { } place)
        {
            // It is in a box and out of its view, or its row has none.
            double top = _list.ShownTopOf(selection.IndexOf(end.Row));
            _ = _list.ScrollBySelection(top < 0 ? top : top > _list.Height ? top - (_list.Height / 2) : 0);
            return;
        }

        ISelectionBox? box = _list.RealisedRows.Select(row => row.View).OfType<IDrawsSelection>().Where(view => ReferenceEquals(((View)view).BindingContext, end.Row))
            .SelectMany(view => view.Boxes).FirstOrDefault(box => box.Scrolls && box.Texts.Any(text => ReferenceEquals(text.Label, shown.Text.Label)));
        if (box is not null)
        {
            Rect pane = _screen.BoundsOf(box.Pane);
            (double x, double y) = (Past(place.Left, place.Right, pane.Left, pane.Right), Past(place.Top, place.Bottom, pane.Top, pane.Bottom));
            _ = box.ScrollBy(x, y);
            place = place.Offset(-x, -y);
        }

        _ = _list.ScrollBySelection(Past(place.Top, place.Bottom, 0, _list.Height));
    }

    private static double Past(double from, double to, double first, double last) => from < first ? from - first : to > last ? to - last : 0;

    // AC-4b: an end that isn't on the screen, or something of a box that the user would have to scroll to.
    private bool IsMoreThanShown(ThreadSelection selection)
    {
        return selection.Range is { } range && IsMoreThanShown(range, static row => row.Selected);
    }

    private bool IsMoreThanShown((int First, int Last) range, Func<TranscriptRow, RowSelection?> selectionOf)
    {
        (int Index, View View)[] rows = [.. _list.RealisedRows.Where(row => row.Index >= range.First && row.Index <= range.Last)];
        if (rows.Length == 0 || rows[0].Index != range.First || rows[^1].Index != range.Last)
        {
            return true;
        }

        return rows.Any(row => row.View is IDrawsSelection drawn && row.View.BindingContext is TranscriptRow shown && selectionOf(shown) is { } selected && IsCut(drawn, selected));
    }

    private bool IsCut(IDrawsSelection drawn, RowSelection selected)
    {
        IReadOnlyList<ShownText> texts = _screen.TextsOf(drawn);
        foreach (ISelectionBox box in drawn.Boxes.Where(box => box.Scrolls))
        {
            // Both ends in what shows of it: what is between them shows too, but for lines that go on beside it.
            Rect pane = _screen.BoundsOf(box.Pane);
            ShownText[] inside = [.. texts.Where(text => box.Texts.Any(one => ReferenceEquals(one.Label, text.Text.Label)))];
            (int first, int last) = (Math.Max(selected.From.Part, box.Parts.First), Math.Min(selected.To.Part, box.Parts.Last));
            bool isTable = box is ReplyTableFrame;
            if (first <= last && (inside.Length == 0 || (!isTable && (first < inside[0].Text.Part || last > inside[^1].Text.Part)) || inside.Any(text => IsOutside(text, selected, pane))))
            {
                return true;
            }
        }

        Rect view = new(0, 0, _list.Width, _list.Height);
        return texts.Any(text => IsOutside(text, selected, view with { X = double.MinValue / 4, Width = double.MaxValue / 2 }));
    }

    // Some of what is selected of a label isn't in the pane: its first or its last letter.
    private static bool IsOutside(ShownText text, RowSelection selected, Rect pane)
    {
        if (selected.In(text.Text.Part, text.Text.Length) is not { } letters)
        {
            return false;
        }

        return !IsIn(TextOnScreen.PlaceOf(text, letters.Start)) || !IsIn(TextOnScreen.PlaceOf(text, letters.Start + letters.Length));

        bool IsIn(Rect? place) => place is not { } at || (at.Top >= pane.Top - 1 && at.Bottom <= pane.Bottom + 1 && at.Left >= pane.Left - 1 && at.Right <= pane.Right + 1);
    }
}
