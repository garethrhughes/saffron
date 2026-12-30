using System.Globalization;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;
using Saffron.Contracts.Input;
using Saffron.UI.Controls;
using Saffron.UI.Design;
using Saffron.UI.Threads;

namespace Saffron.UI.Selecting;

/// <summary>
/// What the pointer and the keys do to the selection of a thread, or of another place in the window (feature 0048, AC-2, AC-6, AC-6a, AC-11 to AC-13 and AC-19 to AC-22). It answers
/// no card and no dialog and gives no button the keyboard: a press that is a selection is nobody else's, and while one is held a list shows nobody what comes by
/// (<see cref="VirtualList.IsSelecting"/>). UI thread only.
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

    private readonly TextSurface _surface;
    private readonly TextOnScreen _screen;
    private readonly List<IDisposable> _keys = [];
    private SelectablePlace? _place;

    // The press: where it went down, and once it selects, what it began with.
    private Point _pressedAt;
    private Point _pointer;
    private TextHit? _pressed;
    private bool _isSelecting;
    private Unit _unit;
    private (SelectionEnd First, SelectionEnd Last) _began;
    private (TextRow Row, View View, ISelectionBox Box)? _box;

    // The list or page that moves by itself in which the press was: what goes on from there stays in it.
    private TextArea? _area;
    private bool _isMoving;
    private long _movedAt;

    // The command's row that the first press of a double one may have opened or closed, and how it was.
    private (ToolCallRow Row, bool WasOpen, TextHit Hit)? _row;

    // Where Shift with Up and Down keeps to, and whether Shift has been down since a key moved an end.
    private double? _column;
    private bool _isByKeys;
    private bool _escapeWasAnothers;
    private bool _wasEscaped;

    // The menu has closed, and Enter or Space hasn't been pressed anew since.
    private bool _wasInMenu;

    // Its menu is open: it may be another place's too.
    private bool _hasMenu;

    // The text that was pressed last, and what had the keyboard then: Tab goes on from there while that is so (DQ-468).
    private (TextRow Row, int Part, object? Holder)? _pressedText;

    public ThreadSelector(VirtualList list)
        : this(new TextSurface(list))
    {
    }

    public ThreadSelector(TextSurface surface)
    {
        _surface = surface;
        _screen = new TextOnScreen(surface);
        TextDrag.SetDrag(surface.Root, new TextDrag { Pressed = Press, Moved = Move, Released = () => End(isReleased: true), Broken = () => End(isReleased: false) });
        SecondPress.SetPressed(surface.Root, PressSecond);
        surface.Root.SizeChanged += (_, _) => TellWidth();
        foreach (VirtualList list in surface.Lists)
        {
            if (!ReferenceEquals(list, surface.Root))
            {
                list.SizeChanged += (_, _) => TellWidth();
            }
        }

        surface.Hidden += OnHidden;
    }

    private ThreadSelection? Selection => _place?.Selection;

    /// <summary>Where it is drawn; for a test and the fidelity hooks.</summary>
    internal TextSurface Surface => _surface;

    /// <summary>Another thread is shown here, or another file, or nothing.</summary>
    public void Follow(SelectablePlace? place)
    {
        if (ReferenceEquals(place, _place))
        {
            return;
        }

        if (_place is { } before)
        {
            CloseMenu();
            before.Menu.Closing -= OnMenuCloses;
            before.Dialogs?.PropertyChanged -= OnDialog;
            LetGo();
            before.Places.Leaves(before);
        }

        foreach (IDisposable key in _keys)
        {
            key.Dispose();
        }

        _keys.Clear();
        _pressedText = null;
        _place = place;
        if (place is null)
        {
            return;
        }

        TellWidth();
        place.Menu.Closing += OnMenuCloses;
        place.Dialogs?.PropertyChanged += OnDialog;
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

        Listen(new KeyChord(KeyModifiers.Shift, KeyboardStop.End), () => Selection is { Exists: false } && Begins(KeyboardStop.End));
        Listen(new KeyChord(KeyModifiers.None, KeyNames.Tab), () => OnTab(isBack: false));
        Listen(new KeyChord(KeyModifiers.Shift, KeyNames.Tab), () => OnTab(isBack: true));

        void Listen(KeyChord chord, Func<bool> handler) => _keys.Add(place.Keyboard.RegisterFirst(chord, handler));
    }

    // It is hidden, itself or with what it is in: the user is somewhere else.
    private void OnHidden()
    {
        CloseMenu();
        LetGo();
        _place?.Places.Leaves(_place);
    }

    private void TellWidth() => Selection?.Width = _surface.Width;

    private void LetGo()
    {
        End(isReleased: false);
        if (Selection is { Exists: true } selection)
        {
            selection.LetGo();
            _place!.Held?.Invoke(false);
        }
    }

    // What says that a selection is being made here: the lists, for the cards in them, and a dialog, for its buttons.
    private void TellHeld()
    {
        bool isHeld = _isSelecting || _isByKeys;
        foreach (VirtualList list in _surface.Lists)
        {
            list.IsSelecting = isHeld;
            list.HasMenu = _hasMenu;
        }

        _place?.Held?.Invoke(isHeld || _hasMenu);
    }

    private TextPress Press(PointerSpot spot, int count)
    {
        End(isReleased: false);
        _pressedText = null;
        Point point = new(spot.X, spot.Y);
        if (Selection is not { } selection || TextUnder(point) is not { } on || IsOnButton(on.View, on.Texts, point))
        {
            _row = null;
            return TextPress.Passed;
        }

        ISelectionBox? box = on.Texts.Boxes.FirstOrDefault(box => box.Scrolls && _screen.BoundsOf(box.Pane).Contains(point));
        if ((box is null ? _screen.At(point, selection, on.Area) : _screen.At(point, on.Row, box)) is not { } hit)
        {
            return TextPress.Passed;
        }

        LeaveOthers();
        _place!.Places.Pressed = _place;
        _place.Places.Begins(selection);
        (_pressedAt, _pointer, _pressed) = (point, point, hit);
        _pressedText = (hit.End.Row, hit.End.Place.Part, KeyboardFocus.HolderInPlatform?.Invoke());
        _box = box is null ? null : (on.Row, on.View, box);
        _area = on.Area.Scrolls ? on.Area : null;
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

        bool had = selection.Exists;
        selection.LetGo();
        if (had)
        {
            _place.Held?.Invoke(false);
        }

        _row = on.Texts.RowButton is not null && on.Row is ToolCallRow call ? (call, call.IsOpen, hit) : null;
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
        TellHeld();
        _box?.Box.SetSelecting(true);
    }

    private void End(bool isReleased)
    {
        bool selected = _isSelecting;
        bool wasHeld = _isSelecting || _isByKeys;
        (_pressed, _isSelecting) = (null, false);
        (_isByKeys, _column) = (false, null);
        _box?.Box.SetSelecting(false);
        (_box, _area) = (null, null);
        if (wasHeld)
        {
            TellHeld();
        }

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

        if (_area is not { } area)
        {
            return _screen.At(_pointer, selection);
        }

        Rect pane = area.Pane;
        return _screen.At(new Point(area.IsWide ? Math.Clamp(_pointer.X, pane.Left, pane.Right) : _pointer.X, Math.Clamp(_pointer.Y, pane.Top, Math.Max(pane.Top, pane.Bottom))), selection, area);
    }

    // While the pointer is held past an edge, what is selected in moves under it, once for each frame that is painted.
    private void FollowPointer()
    {
        if (_isMoving || _place is not { } place || Step(1) == default)
        {
            return;
        }

        (_isMoving, _movedAt) = (true, place.Time.GetTimestamp());
        place.Keyboard.AfterPaint(MoveOn);
    }

    private void MoveOn()
    {
        _isMoving = false;
        if (!_isSelecting || _place is not { } place)
        {
            return;
        }

        // A window that stood still for a while doesn't jump.
        double seconds = Math.Min(place.Time.GetElapsedTime(_movedAt).TotalSeconds, 0.1);
        (double x, double y) = Step(seconds);
        bool isSoon = (x, y) != default && Math.Abs(x) < 1 && Math.Abs(y) < 1;
        bool moved = !isSoon && (_box is { } within ? within.Box.ScrollBy(x, y) : _area?.ScrollBy(x, y) == true);
        Reach();
        if (isSoon)
        {
            // Less than a pixel to go: what passed of the time counts for the next frame.
            _isMoving = true;
            place.Keyboard.AfterPaint(MoveOn);
        }
        else if (moved)
        {
            FollowPointer();
        }
    }

    private (double X, double Y) Step(double seconds)
    {
        if (_box is null && _area is null)
        {
            return default;
        }

        Rect pane = _box is { } within ? _screen.BoundsOf(within.Box.Pane) : _area!.Pane;
        return (_box is null && !_area!.IsWide ? 0 : Speed(_pointer.X, pane.Left, pane.Right) * seconds, Speed(_pointer.Y, pane.Top, pane.Bottom) * seconds);
    }

    private static double Speed(double at, double from, double to)
    {
        double past = at < from ? at - from : at > to ? at - to : 0;
        return past == 0 ? 0 : Math.Sign(past) * Math.Min(Metrics.TextSelection.ScrollSpeedMost, Metrics.TextSelection.ScrollSpeed + (Math.Abs(past) * Metrics.TextSelection.ScrollSpeedPerPixel));
    }

    private (SelectionEnd First, SelectionEnd Last) UnitAt(TextHit hit)
    {
        TextRow row = hit.End.Row;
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
            (RowPart first, RowPart last) = LineOf(text.Parts, part);
            return (At(first.Id, 0), At(last.Id, last.Text.Length));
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

    // All of a dialog is one row, with many such lines: only what stands on the pressed one.
    private static (RowPart First, RowPart Last) LineOf(IReadOnlyList<RowPart> parts, RowPart pressed)
    {
        int first = 0;
        while (parts[first].Id != pressed.Id)
        {
            first++;
        }

        int last = first;
        while (first > 0 && parts[first - 1].IsOfLine && !Breaks(parts[first]))
        {
            first--;
        }

        while (last < parts.Count - 1 && parts[last + 1].IsOfLine && !Breaks(parts[last + 1]))
        {
            last++;
        }

        return (parts[first], parts[last]);

        static bool Breaks(RowPart part) => part.Before.Contains('\n', StringComparison.Ordinal);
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

    /// <summary>What says something at a point: nothing beside the rows, or under the last of them.</summary>
    private (TextRow Row, View View, TextArea Area, IDrawsSelection Texts)? TextUnder(Point point)
    {
        if (_surface.IsCoveredAt?.Invoke(point) == true || _screen.RowAt(point.Y) is not { } on || !on.Row.HasText || TextOnScreen.TextsOn(on.View, on.Area) is not { } texts)
        {
            return null;
        }

        Rect bounds = on.Area is ListArea ? _screen.BoundsOf(on.View) : on.Area.Pane;
        Rect pane = on.Area.Pane;
        return point.Y >= bounds.Top && point.Y <= bounds.Bottom && point.Y >= pane.Top && point.Y <= pane.Bottom ? (on.Row, on.View, on.Area, texts) : null;
    }

    // What has the keyboard outside of the place lets go of it, as a field did when a text was pressed; nothing in it is given it (AC-6). In a dialog it stays where it is, on the
    // screen as for the dialog: Enter would answer with a button that doesn't look as if it had it (AC-22).
    private void LeaveOthers()
    {
        if (_place is { IsDialog: false } && !KeyboardFocus.IsIn(_surface.Root))
        {
            KeyboardFocus.LeaveInPlatform?.Invoke();
        }
    }

    private bool OnEscape()
    {
        if (_place is not { } place || Selection is not { } selection)
        {
            return false;
        }

        if (place.IsUnderAnother())
        {
            _escapeWasAnothers = true;
            return false;
        }

        // Still the press that closed the menu, or let go of the selection; or the one that closed what was on top, which is nothing to what is selected here.
        _escapeWasAnothers &= place.Keyboard.IsRepeat;
        if ((_wasEscaped && place.Keyboard.IsRepeat) || (_escapeWasAnothers && (selection.Exists || place.Menu.IsOpen)))
        {
            return true;
        }

        if (place.Menu.IsOpen)
        {
            place.Menu.Close();
            _wasEscaped = true;
            return true;
        }

        if ((selection.Exists || _isSelecting) && _surface.IsShown)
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
        _wasInMenu = _wasInMenu && _place is { Keyboard.IsRepeat: true };
        return _wasInMenu;
    }

    private bool OnCopy()
    {
        if (_place is { Menu.IsOpen: true } under)
        {
            under.Menu.Take(under.Keyboard.Describe(KeyboardStop.Copy));
            return true;
        }

        if (_place is not { } place || Selection is not { Exists: true } selection || !_surface.IsShown || IsStopElsewhere() || place.IsUnderAnother() || (place.IsDialog && IsTheFields()))
        {
            return false;
        }

        if (!place.Keyboard.IsRepeat)
        {
            _ = selection.CopyAsync(IsMoreThanShown(selection));
        }

        return true;
    }

    private bool OnSelectAll()
    {
        if (_place is { Menu.IsOpen: true } under)
        {
            under.Menu.Take(under.Keyboard.Describe(KeyboardStop.SelectAll));
            return true;
        }

        if (_place is not { } place || !HasTheKeys(place))
        {
            return false;
        }

        if (!place.Keyboard.IsRepeat)
        {
            SelectAll();
        }

        return true;
    }

    private void SelectAll()
    {
        End(isReleased: false);
        _ = Selection?.SelectAllAsync();
        _place?.Held?.Invoke(false);
    }

    private bool OnArrow(string key)
    {
        // One that the keys brought back to nothing goes on from where it began, while Shift is down.
        if (Selection is { Exists: false } nothing && !(_isByKeys && nothing.Moving is not null))
        {
            return Begins(key);
        }

        if (_place is not { } place || Selection is not { Moving: { } moving } selection || _isSelecting || !HasTheKeys(place))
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

        HoldByKeys(place, selection);
        if (to is { } end)
        {
            selection.Extend(end);
            ShowEnd(selection, end);
        }

        return true;
    }

    // Until Shift is up, what is on the screen is seen by nobody and no card can be answered, as with the pointer (AC-12, H-S22).
    private void HoldByKeys(SelectablePlace place, ThreadSelection selection)
    {
        if (_isByKeys)
        {
            return;
        }

        _isByKeys = true;
        TellHeld();
        place.Keyboard.WhenShiftIsUp(() =>
        {
            if (_isByKeys)
            {
                _isByKeys = false;
                _column = null;
                TellHeld();
                _ = selection.TakenAsync();
            }
        });
    }

    /// <summary>
    /// With nothing selected and the keyboard on a paragraph (DQ-467): Right begins at its first letter, Down takes its first line, End all of it, and Left and Up do nothing.
    /// Anywhere else the key isn't this one's (H-S21).
    /// </summary>
    private bool Begins(string key)
    {
        if (_place is not { } place || Selection is not { } selection || _isSelecting || !HasTheKeys(place) || ParagraphWithKeys() is not { } on || selection.TextOf(on.Row)?.Find(on.Part) is not { } part)
        {
            return false;
        }

        if (key is KeyboardStop.Left or KeyboardStop.Up)
        {
            return true;
        }

        SelectionEnd first = new(on.Row, new TextPlace(on.Part, 0));
        SelectionEnd last = first with { Place = new TextPlace(on.Part, part.Text.Length) };
        SelectionEnd to = key switch
        {
            KeyboardStop.Right => ByLetter(selection, first, 1) ?? first,
            // The last line has none under it in the same paragraph: all of it is taken, and nothing of the next.
            KeyboardStop.Down when ByLine(selection, first, 1) is { } under && ReferenceEquals(under.Row, on.Row) && under.Place.Part == on.Part => under,
            _ => last,
        };
        place.Places.Pressed = place;
        HoldByKeys(place, selection);
        selection.LetOthersGo();
        selection.Select(first, to);
        ShowEnd(selection, to);
        return true;
    }

    // The paragraph of a message or a reply that is the keyboard's own stop: not a link in it, a table or a box that scrolls, nor any text of a card.
    private (TextRow Row, int Part)? ParagraphWithKeys()
    {
        foreach (ListArea area in _surface.Areas.OfType<ListArea>())
        {
            foreach ((TextRow row, View view) in area.Rows)
            {
                if (row is not (UserMessageRow or AgentBlockRow) || !KeyboardFocus.IsIn(view) || TextOnScreen.TextsOn(view, area) is not { } drawn)
                {
                    continue;
                }

                HashSet<SelectableLabel> boxed = [.. drawn.Boxes.SelectMany(static box => box.Texts).Select(static text => text.Label)];
                foreach (PartLabel text in drawn.Texts)
                {
                    if (!boxed.Contains(text.Label) && KeyboardFocus.IsIn(text.Label))
                    {
                        return (row, text.Part);
                    }
                }
            }
        }

        return null;
    }

    // A press on text takes the keyboard from what is outside, and gives it to nothing: Tab goes to the next stop after what was pressed, and Shift+Tab to the one before
    // (DQ-468). Once something else has the keyboard, it goes on from that as ever. A dialog keeps its own until then, and knows its stops itself (DQ-539).
    private bool OnTab(bool isBack)
    {
        if (_pressedText is not { } pressed || _place is not { } place || !ReferenceEquals(place.Places.Pressed, place) || !_surface.IsShown || place.IsUnderAnother() || place.Menu.IsOpen)
        {
            return false;
        }

        _pressedText = null;
        return Equals(KeyboardFocus.HolderInPlatform?.Invoke(), pressed.Holder)
            && DrawnOf(pressed.Row)?.Texts.Where(text => text.Part == pressed.Part).Select(static text => text.Label).FirstOrDefault() is { } label
            && (place.IsDialog ? place.TabFrom?.Invoke(label, isBack) : KeyboardFocus.MoveFromInPlatform?.Invoke(label, isBack)) == true;
    }

    // The keys are this place's: no text or list elsewhere has them, and nothing is open over it that takes keys. Those that are nowhere are for the place that was pressed last.
    private bool HasTheKeys(SelectablePlace place) => _surface.IsShown && !IsStopElsewhere() && !IsInField() && !place.IsUnderAnother() && !place.Menu.IsOpen
        && (place.IsDialog || IsStopHere() || KeyboardFocus.IsIn(_surface.Root) || (place.Places.Pressed is { } pressed ? ReferenceEquals(pressed, place) : place.IsMain));

    private static bool IsInField() => KeyboardFocus.IsInTextInPlatform?.Invoke() == true;

    // Ctrl+C in a dialog's field: its own when something in it is selected, and always in a password field, where it copies nothing (DQ-492).
    private static bool IsTheFields() => IsInField() && KeyboardFocus.FieldInPlatform?.Invoke() is not (FieldWithKeys.NothingSelected or FieldWithKeys.None);

    private bool IsStopHere() => KeyboardStop.Focused is not null && !IsStopElsewhere();

    private bool IsStopElsewhere()
    {
        // Nothing under a dialog has the keys, also when it was given them as they were taken from a shell (AC-20).
        if (_place is { IsDialog: true })
        {
            return false;
        }

        for (Element? at = KeyboardStop.Focused; at is not null; at = at.Parent)
        {
            if (ReferenceEquals(at, _surface.Root))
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

            // Half a line further: a letter is lower than its line, and a point just beside it is in that line still (GTK).
            double y = step > 0 ? place.Bottom + (place.Height / 2) : place.Top - (place.Height / 2);
            Rect whole = _screen.BoundsOf(shown.Text.Label);
            if (y > whole.Top && y < whole.Bottom && OnLine(selection, at.Row, [shown with { Shown = whole }], new Point(x, y)) is { } other
                && TextOnScreen.PlaceOf(shown, other.Place.Letter) is { } there && (step > 0 ? IsUnder(there, place) : IsUnder(place, there)))
            {
                // Another line of the same text, also where a box doesn't show it. What a label has over its first line and under its last is no line.
                return other;
            }

            // The nearest text above or under it in the same row: not what is beside it.
            double edge = step > 0 ? whole.Bottom : whole.Top;
            ShownText[] beyond = [.. texts.Where(one => step > 0 ? one.Shown.Top >= edge - 1 : one.Shown.Bottom <= edge + 1)];
            if (beyond.Length > 0)
            {
                double line = step > 0 ? beyond.Min(one => one.Shown.Top) + 1 : beyond.Max(one => one.Shown.Bottom) - 1;
                return OnLine(selection, at.Row, beyond, new Point(x, line));
            }

            int row = selection.NextWithText(selection.IndexOf(at.Row) + step, step);
            if (part.Id < CallTexts.FirstLine && row >= 0 && Shown(selection.RowAt(row)) is { Count: > 0 } next)
            {
                double line = step > 0 ? next.Min(one => one.Shown.Top) + 1 : next.Max(one => one.Shown.Bottom) - 1;
                return OnLine(selection, selection.RowAt(row), next, new Point(x, line));
            }
        }

        // What has no view: the text before or after, as far in as here.
        return Beside(selection, at.Row, text, index, step) is { } beside
            ? beside.End with { Place = new TextPlace(beside.Part.Id, Math.Min(letter, beside.Part.Text.Length)) }
            : null;
    }

    // The place in the line at that point. Past the end of a line that the label breaks itself it is the letter before the break: the place after that is drawn on the next line.
    private static SelectionEnd? OnLine(ThreadSelection selection, TextRow row, IReadOnlyList<ShownText> texts, Point point)
    {
        if (TextOnScreen.In(row, texts, point)?.End is not { } end)
        {
            return null;
        }

        ShownText text = texts.First(one => one.Text.Part == end.Place.Part);
        return end.Place.Letter > 0 && ByLetter(selection, end, -1) is { } back && back.Place.Part == end.Place.Part && ReferenceEquals(back.Row, end.Row)
            && TextOnScreen.PlaceOf(text, end.Place.Letter) is { } place && TextOnScreen.PlaceOf(text, back.Place.Letter) is { } before
            && IsUnder(place, before) && point.Y < (before.Bottom + place.Top) / 2
            ? back : end;
    }

    // In a line lower down: in one line what is in a smaller font, as code is, has a lower place that isn't as high.
    private static bool IsUnder(Rect place, Rect other) => place.Center.Y > other.Bottom;

    private IReadOnlyList<ShownText> Shown(TextRow row) => DrawnOf(row) is { } drawn ? _screen.TextsOf(drawn) : [];

    private IDrawsSelection? DrawnOf(TextRow row)
    {
        foreach (TextArea area in _surface.Areas)
        {
            foreach ((TextRow shown, View view) in area.Rows)
            {
                if (ReferenceEquals(shown, row))
                {
                    return TextOnScreen.TextsOn(view, area);
                }
            }
        }

        return null;
    }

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

    private static (SelectionEnd End, RowPart Part)? Beside(ThreadSelection selection, TextRow row, RowText text, int index, int step)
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
        if (_surface.AreaOf(end.Row) is not { Scrolls: true } area)
        {
            return;
        }

        Rect view = area.Pane;
        ShownText? label = Shown(end.Row).Where(text => text.Text.Part == end.Place.Part).Select(text => (ShownText?)text).FirstOrDefault();
        if (label is not { } shown || TextOnScreen.PlaceOf(shown, end.Place.Letter) is not { } place)
        {
            // It is in a box and out of its view, or its row has none.
            double top = area.TopOf(end.Row) - view.Top;
            _ = area.ScrollBy(0, top < 0 ? top : top > view.Height ? top - (view.Height / 2) : 0);
            return;
        }

        ISelectionBox? box = DrawnOf(end.Row)?.Boxes.FirstOrDefault(box => box.Scrolls && box.Texts.Any(text => ReferenceEquals(text.Label, shown.Text.Label)));
        if (box is not null)
        {
            Rect pane = _screen.BoundsOf(box.Pane);
            (double x, double y) = (Past(place.Left, place.Right, pane.Left, pane.Right), Past(place.Top, place.Bottom, pane.Top, pane.Bottom));
            _ = box.ScrollBy(x, y);
            place = place.Offset(-x, -y);
        }

        _ = area.ScrollBy(area.IsWide ? Past(place.Left, place.Right, view.Left, view.Right) : 0, Past(place.Top, place.Bottom, view.Top, view.Bottom));
    }

    private static double Past(double from, double to, double first, double last) => from < first ? from - first : to > last ? to - last : 0;

    // AC-4b: an end that isn't on the screen, or something of a box that the user would have to scroll to.
    private bool IsMoreThanShown(ThreadSelection selection) => selection.Exists && IsMoreThanShown(selection.Rows, static row => row.Selected);

    private bool IsMoreThanShown(int count, Func<TextRow, RowSelection?> selectionOf)
    {
        foreach (TextArea area in _surface.Areas)
        {
            foreach ((TextRow row, View view) in area.Rows)
            {
                if (selectionOf(row) is not { } selected)
                {
                    continue;
                }

                count--;
                if (TextOnScreen.TextsOn(view, area) is { } drawn && IsCut(drawn, area, selected))
                {
                    return true;
                }
            }
        }

        return count > 0;
    }

    private bool IsCut(IDrawsSelection drawn, TextArea area, RowSelection selected)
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

        // In a list that isn't moved sideways nothing is beside it.
        Rect view = area.Pane;
        return texts.Any(text => IsOutside(text, selected, area.IsWide ? view : view with { X = double.MinValue / 4, Width = double.MaxValue / 2 }));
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
