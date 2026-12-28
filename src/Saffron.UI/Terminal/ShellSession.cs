using Microsoft.Maui.Graphics;
using Saffron.Contracts.Shells;
using Saffron.UI.Design;
using Saffron.UI.Infrastructure;

namespace Saffron.UI.Terminal;

/// <summary>
/// One shell in a view (feature 0045, stream B): asks for its frames, one after the other was drawn, and gives it the user's keys, mouse, selection and pastes. It parses nothing. UI thread only, but for
/// the wait for a frame. Nothing the user typed, sees or pastes is in a log or an exception of it.
/// </summary>
public sealed class ShellSession : IDisposable
{
    /// <summary>How long the clipboard's owner has to answer a paste.</summary>
    internal static readonly TimeSpan ClipboardPatience = TimeSpan.FromSeconds(2);

    /// <summary>How often the view scrolls while a selection is drawn past its edge.</summary>
    internal static readonly TimeSpan EdgeStep = TimeSpan.FromMilliseconds(50);

    private const int MostEdgeLines = 10;

    private readonly IShellScreens _screens;
    private readonly IShellSurface _surface;
    private readonly IUiDispatcher _ui;
    private readonly TimeProvider _time;
    private readonly CancellationTokenSource _ended = new();
    private readonly CancellationToken _token;
    private readonly ShellInputOrder _order = new();

    private ShellLook? _look;
    private double _width;
    private double _height;
    private ShellSize? _size;
    private bool _isFocused;
    private bool _isListening;
    private TaskCompletionSource? _drawing;
    private CancellationTokenSource? _pasting;

    // The mouse: a button the program was told of, or a selection being drawn, or the scroll bar's thumb held, from the point it was taken hold of.
    private ShellMouseButton _told;
    private (int Column, int Row)? _toldCell;
    private (double X, double Y) _pointer;

    // The last the program saw of a button that is down.
    private ShellMouse? _seen;

    // The stream of frames ended with an error.
    private bool _isFailed;

    // A selection being drawn: where it began and in which cell of the view, null when it was there before; whether the pointer has left that cell; and whether anything was selected.
    private bool _isSelecting;
    private (ShellPoint At, (int, int, int) Cell)? _began;
    private bool _hasLeftCell;
    private bool _hasSelected;
    private ShellPoint? _extendedTo;
    private double? _thumbHeldAt;
    private ITimer? _edge;

    // The desktop's own selection is the user's to fill: once they made one here, the first that isn't this one is offered to it.
    private bool _isOfferDue;
    private long? _offered;
    private double _wheel;

    /// <param name="look">Null while the theme isn't known: nothing is drawn until <see cref="UseLook"/>.</param>
    public ShellSession(IShellScreens screens, ShellId shell, IShellSurface surface, ShellLook? look, IUiDispatcher ui, TimeProvider time)
    {
        (_screens, Shell, _surface, _look, _ui, _time) = (screens, shell, surface, look, ui, time);
        _token = _ended.Token;
        Watching = Task.Run(() => WatchAsync(_token));
    }

    public ShellId Shell { get; }

    /// <summary>The frame the user sees, or is about to.</summary>
    public ShellFrame? Frame { get; private set; }

    /// <summary>The wait for frames: for tests. Ends when the tab is closed, or with this.</summary>
    internal Task Watching { get; }

    /// <summary>Ctrl+`: the keys go to the composer.</summary>
    public event Action? LeaveRequested;

    /// <summary>The paste has a line end and the program would take it as Return: the user reads it and answers, with <see cref="ConfirmPaste"/> for yes.</summary>
    public event Action<ShellPasteQuestion>? PasteAsked;

    /// <summary>Nothing was pasted, and why.</summary>
    public event Action<ShellPasteFailure>? PasteRefused;

    /// <summary>The engine's stream of the shell ended with an error: its last picture stays, with no cursor, and no other will come.</summary>
    public event Action? WatchFailed;

    /// <summary>There is a selection, or another, or none any more.</summary>
    public event Action? SelectionChanged;

    /// <summary>The right button, at a point of the view.</summary>
    public event Action<Point>? MenuAsked;

    public void Dispose()
    {
        if (_ended.IsCancellationRequested)
        {
            return;
        }

        SetFocus(false);
        _ended.Cancel();
        _pasting?.Dispose();
        StopEdge();
        _order.GiveUp();
        LetGoOfHeld();
        _drawing?.TrySetCanceled(CancellationToken.None);
        _ended.Dispose();
    }

    // What the user does with a button from here on is no longer told.
    private void LetGoOfHeld()
    {
        if (_seen is { } held)
        {
            _seen = null;
            _screens.SendMouse(Shell, held with { Action = ShellMouseAction.Release });
        }
    }

    // All input goes through here, in its order.
    private void Send(ShellWaiting kind, Action act)
    {
        if (!_isFailed)
        {
            _order.Do(kind, act);
        }
    }

    // ---- What is drawn ----

    // Off the UI thread: the engine copies its screen in the call that asks for the next frame.
    private async Task WatchAsync(CancellationToken ended)
    {
        try
        {
            await foreach (ShellFrame frame in _screens.ObserveAsync(Shell, ended).ConfigureAwait(false))
            {
                TaskCompletionSource drawn = new(TaskCreationOptions.RunContinuationsAsynchronously);
                _ui.Post(() => Take(frame, drawn));
                await drawn.Task.WaitAsync(ended).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (ended.IsCancellationRequested)
        {
        }
        catch (Exception error)
        {
            string type = error.GetType().Name;
            _ui.Post(() => Fail(type));
        }
    }

    // The shell may well run on, but the user can't see it: the page says so, and nothing they do reaches it any more.
    private void Fail(string type)
    {
        if (_ended.IsCancellationRequested)
        {
            return;
        }

        _isSelecting = false;
        _thumbHeldAt = null;
        StopEdge();
        if (_order.IsPasting)
        {
            GiveUpPaste();
        }

        LetGoOfHeld();
        SetFocus(false);
        _isFailed = true;

        _surface.WatchFailed(type);
        if (Frame is { } last)
        {
            Frame = last with { Cursor = null };
            Draw();
        }

        WatchFailed?.Invoke();
    }

    private void Take(ShellFrame frame, TaskCompletionSource drawn)
    {
        if (_ended.IsCancellationRequested)
        {
            return;
        }

        long? before = Frame?.Selection?.Id;
        Frame = frame;
        _drawing = drawn;
        Draw();
        if (frame.Selection?.Id != before)
        {
            SelectionChanged?.Invoke();
        }

        if (_isSelecting)
        {
            ExtendToPointer();
        }
        else
        {
            OfferSelection();
        }
    }

    private void Draw()
    {
        if (Frame is { } frame && _look is { } look)
        {
            _surface.Show(new ShellPicture(frame, look, ShellScrollBar.Thumb(frame, _width, _height), ShellGrid.TopIn(_height)));
        }
    }

    /// <summary>What was last given to the surface is on the screen: the next frame is asked for. False when it was there before.</summary>
    public bool Drawn() => Interlocked.Exchange(ref _drawing, null)?.TrySetResult() == true;

    /// <summary>The theme changed.</summary>
    public void UseLook(ShellLook look)
    {
        _look = look;
        Draw();
    }

    /// <summary>The view's size, in the units it is drawn in.</summary>
    public void Resize(double width, double height)
    {
        if ((width, height) == (_width, _height) || width <= 0 || height <= 0)
        {
            return;
        }

        (_width, _height) = (width, height);
        ShellSize size = ShellGrid.SizeIn(width, height);
        if (size != _size)
        {
            _size = size;
            _screens.Resize(Shell, size);
        }

        Draw();
    }

    /// <summary>A screen reader reads the view: from now on it is told what changes (AC-12). Without one nothing is asked for.</summary>
    public void Listen()
    {
        if (!_isListening && !_ended.IsCancellationRequested)
        {
            _isListening = true;
            _ = Task.Run(() => SpeakAsync(_token));
        }
    }

    private async Task SpeakAsync(CancellationToken ended)
    {
        try
        {
            await foreach (ShellSpoken spoken in _screens.ObserveSpokenAsync(Shell, ended).ConfigureAwait(false))
            {
                _ui.Post(() =>
                {
                    if (!_ended.IsCancellationRequested)
                    {
                        _surface.Speak(spoken);
                    }
                });
            }
        }
        catch (OperationCanceledException) when (ended.IsCancellationRequested)
        {
        }
        catch (Exception error)
        {
            string type = error.GetType().Name;
            _ui.Post(() =>
            {
                if (!_ended.IsCancellationRequested)
                {
                    _surface.WatchFailed(type);
                }
            });
        }
    }

    // ---- Keys ----

    public void SetFocus(bool focused)
    {
        if (focused != _isFocused && !_isFailed && !_ended.IsCancellationRequested)
        {
            _isFocused = focused;
            _screens.SetFocus(Shell, focused);
        }
    }

    public void Press(ShellKey key)
    {
        switch (ShellKeys.UseOf(key))
        {
            case ShellKeyUse.Copy:
                Copy();
                break;
            case ShellKeyUse.Paste:
                Paste(ShellClipboard.Copied);
                break;
            case ShellKeyUse.Leave:
                LeaveRequested?.Invoke();
                break;
            case ShellKeyUse.Menu or ShellKeyUse.Saffron:
                break;
            default:
                if (_order.IsPasting && IsInterrupt(key))
                {
                    GiveUpPaste();
                }

                // One that scrolls isn't typing: nothing the user meant for the program is lost with it.
                Send(key.Scrolls ? ShellWaiting.Pointed : ShellWaiting.Typed, () => _screens.SendKey(Shell, key));
                break;
        }
    }

    public void ScrollToEnd() => Send(ShellWaiting.Pointed, () => _screens.ScrollToEnd(Shell));

    // Caps Lock makes it a capital.
    private static bool IsInterrupt(ShellKey key) =>
        key is { Name: ShellKeyName.Character, Modifiers: ShellModifiers.Control } && string.Equals(key.Text, "c", StringComparison.OrdinalIgnoreCase);

    /// <summary>What an input method or a dead key made.</summary>
    public void Type(string text) => Send(ShellWaiting.Typed, () => _screens.SendText(Shell, text));

    // ---- Copy and paste ----

    /// <summary>Copies the selection the user sees; nothing when there is none, or when its text has changed since.</summary>
    public void Copy() => _ = CopyAsync(ShellClipboard.Copied);

    private async Task CopyAsync(ShellClipboard to)
    {
        ShellSelectionText? text = await ReadSelectionAsync(ShellTextFor.Clipboard).ConfigureAwait(false);
        if (text is { Text.Length: > 0 })
        {
            _ui.Post(() =>
            {
                if (!_token.IsCancellationRequested)
                {
                    _surface.Write(to, text.Text);
                }
            });
        }
    }

    /// <summary>The text of the selection the user sees, or null when it is no longer that one.</summary>
    public async Task<ShellSelectionText?> ReadSelectionAsync(ShellTextFor use)
    {
        if (Frame?.Selection is not { } selection || _ended.IsCancellationRequested)
        {
            return null;
        }

        try
        {
            return await _screens.ReadSelectionAsync(Shell, selection.Id, use, _token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return null;
        }
    }

    // A selection is there for the middle button as soon as it is made, as in every program of the system.
    private void OfferSelection()
    {
        if (_isOfferDue && Frame?.Selection?.Id is { } selection && selection != _offered)
        {
            _offered = selection;
            _ = CopyAsync(ShellClipboard.Selected);
        }
    }

    /// <summary>For the menu's Copy and Send. Not offered for the middle button, as in a thread: the user picked nothing out, and every program of theirs can read what is offered (feature 0048, infosec L-1).</summary>
    public void SelectAll()
    {
        (_isOfferDue, _offered) = (false, Frame?.Selection?.Id);
        if (!_isFailed)
        {
            _screens.SelectAll(Shell);
        }
    }

    /// <summary>From Ctrl+Shift+V, the menu or the middle button.</summary>
    public void Paste(ShellClipboard from) => Send(ShellWaiting.Typed, () => Begin(async token =>
    {
        // Asked for on the UI thread, where the clipboard is.
        using CancellationTokenSource patience = new(ClipboardPatience, _time);
        using CancellationTokenSource either = CancellationTokenSource.CreateLinkedTokenSource(token, patience.Token);
        string? text = await _surface.ReadAsync(from, either.Token).WaitAsync(either.Token).ConfigureAwait(false);
        return text is { Length: > 0 } ? await _screens.PasteAsync(Shell, text, token).ConfigureAwait(false) : new ShellPasteRefused(ShellPasteRefusal.Empty);
    }));

    /// <summary>Text let go of over the view.</summary>
    public void Drop(string text) => Send(ShellWaiting.Typed, () => Begin(token => _screens.PasteAsync(Shell, text, token)));

    /// <summary>The user read the text of <see cref="PasteAsked"/> and said yes.</summary>
    public void ConfirmPaste(string question) => Send(ShellWaiting.Typed, () => Begin(token => _screens.ConfirmPasteAsync(Shell, question, token)));

    private void Begin(Func<CancellationToken, Task<ShellPasteResult>> paste)
    {
        if (_ended.IsCancellationRequested)
        {
            return;
        }

        CancellationTokenSource giveUp = _pasting = CancellationTokenSource.CreateLinkedTokenSource(_token);
        object named = _order.Begin();
        _ = PasteAsync(paste, named, giveUp);
    }

    private async Task PasteAsync(Func<CancellationToken, Task<ShellPasteResult>> paste, object named, CancellationTokenSource giveUp)
    {
        ShellPasteResult? result;
        try
        {
            result = await paste(giveUp.Token).ConfigureAwait(false);
        }
        catch (Exception)
        {
            // Its text could be in the exception: nothing of it is kept.
            result = null;
        }

        _ui.Post(() =>
        {
            giveUp.Dispose();
            bool goesOn = result is ShellPasted or ShellPasteRefused { Reason: ShellPasteRefusal.Empty };
            if (!_order.End(named, goesOn, out bool isTypingDropped) || goesOn)
            {
                return;
            }

            if (result is ShellPasteAsks asks)
            {
                PasteAsked?.Invoke(new ShellPasteQuestion(Shell, asks, isTypingDropped));
            }
            else
            {
                PasteRefused?.Invoke(new ShellPasteFailure(Shell, (result as ShellPasteRefused)?.Reason, isTypingDropped));
            }
        });
    }

    private void GiveUpPaste()
    {
        _pasting?.Cancel();
        _order.GiveUp();
    }

    // ---- The mouse ----

    /// <param name="presses">1, 2 or 3 and so on, for presses that follow each other at one place.</param>
    public void PressAt(double x, double y, ShellMouseButton button, int presses, ShellModifiers modifiers)
    {
        // The menu notes where the keys are before it moves them: Escape in it gives them back there (DQ-458).
        if (!OpensMenu(button, modifiers))
        {
            _surface.TakeFocus();
        }

        if (Frame is not { } frame)
        {
            return;
        }

        _pointer = (x, y);
        if (_isFailed)
        {
            // Its picture stands still. What is selected in it can still be copied, from the menu too.
            if (button == ShellMouseButton.Right)
            {
                MenuAsked?.Invoke(new Point(x, y));
            }

            return;
        }

        if (button == ShellMouseButton.Left && ShellScrollBar.IsOn(x, _width) && ShellScrollBar.Thumb(frame, _width, _height) is { } thumb)
        {
            // Beside the thumb, its middle comes under the pointer.
            _thumbHeldAt = y >= thumb.Top && y < thumb.Bottom ? y - thumb.Top : thumb.Height / 2;
            MoveThumb(frame, y);
            return;
        }

        bool shift = modifiers.HasFlag(ShellModifiers.Shift);
        if (frame.Mouse != ShellMouseReports.None && !shift)
        {
            _told = button;
            Tell(ShellMouseAction.Press, button, frame, modifiers);
            return;
        }

        switch (button)
        {
            case ShellMouseButton.Left:
                Select(frame, presses, extends: shift && frame.Mouse == ShellMouseReports.None && frame.Selection is not null);
                break;
            case ShellMouseButton.Middle:
                Paste(ShellClipboard.Selected);
                break;
            case ShellMouseButton.Right:
                MenuAsked?.Invoke(new Point(x, y));
                break;
            default:
                break;
        }
    }

    private bool OpensMenu(ShellMouseButton button, ShellModifiers modifiers) => button == ShellMouseButton.Right && Frame is { } frame
        && (_isFailed || frame.Mouse == ShellMouseReports.None || modifiers.HasFlag(ShellModifiers.Shift));

    public void MoveTo(double x, double y, ShellModifiers modifiers)
    {
        _pointer = (x, y);
        if (Frame is not { } frame)
        {
            return;
        }

        if (_thumbHeldAt is not null)
        {
            MoveThumb(frame, y);
        }
        else if (_isSelecting)
        {
            ExtendToPointer();
            ScrollAtEdge(frame);
        }
        else if ((frame.Mouse == ShellMouseReports.Moves && (_told != ShellMouseButton.None || !modifiers.HasFlag(ShellModifiers.Shift)))
            || (frame.Mouse == ShellMouseReports.Drags && _told != ShellMouseButton.None))
        {
            if (ShellGrid.CellAt(x, y, frame.Size, _height) != _toldCell)
            {
                Tell(ShellMouseAction.Move, _told, frame, modifiers);
            }
        }
    }

    public void LetGoAt(double x, double y, ShellMouseButton button, ShellModifiers modifiers)
    {
        _pointer = (x, y);
        if (button == ShellMouseButton.Left && (_thumbHeldAt is not null || _isSelecting))
        {
            _thumbHeldAt = null;
            if (_isSelecting)
            {
                ExtendToPointer();
                _isSelecting = false;
                StopEdge();
                _isOfferDue = _hasSelected;
                OfferSelection();
            }
        }
        else if (_told == button && Frame is { } frame)
        {
            _told = ShellMouseButton.None;
            Tell(ShellMouseAction.Release, button, frame, modifiers);
        }
    }

    /// <param name="lines">Down is positive; a touchpad gives parts of a line, which add up.</param>
    public void Wheel(double lines, double x, double y, ShellModifiers modifiers)
    {
        if (Frame is not { } frame)
        {
            return;
        }

        _wheel = Math.Sign(lines) == -Math.Sign(_wheel) ? lines : _wheel + lines;
        int whole = (int)_wheel;
        if (whole != 0)
        {
            _wheel -= whole;
            (int column, int row) = ShellGrid.CellAt(x, y, frame.Size, _height);
            Send(ShellWaiting.Pointed, () => _screens.SendWheel(Shell, whole, column, row, modifiers));
        }
    }

    private void Tell(ShellMouseAction action, ShellMouseButton button, ShellFrame frame, ShellModifiers modifiers)
    {
        (int column, int row) cell = ShellGrid.CellAt(_pointer.X, _pointer.Y, frame.Size, _height);
        _toldCell = cell;
        ShellMouse mouse = new(action, button, cell.column, cell.row, modifiers);
        Send(action == ShellMouseAction.Release ? ShellWaiting.Ends : ShellWaiting.Pointed, () =>
        {
            // A press that was dropped with a paste has no release.
            if (action != ShellMouseAction.Release || _seen?.Button == button)
            {
                _seen = action == ShellMouseAction.Release || button == ShellMouseButton.None ? null : mouse;
                _screens.SendMouse(Shell, mouse);
            }
        });
    }

    private void Select(ShellFrame frame, int presses, bool extends)
    {
        (_isSelecting, _extendedTo, _began, _hasLeftCell, _hasSelected) = (true, null, null, extends, extends);
        (_isOfferDue, _offered) = (false, frame.Selection?.Id);
        if (extends)
        {
            ExtendToPointer();
            return;
        }

        ShellSelectionUnit unit = ((presses - 1) % 3) switch
        {
            1 => ShellSelectionUnit.Word,
            2 => ShellSelectionUnit.Line,
            _ => ShellSelectionUnit.Character,
        };
        (int column, int row) = ShellGrid.CellAt(_pointer.X, _pointer.Y, frame.Size, _height);

        // A word is the one under the pointer: its cell, not the edge nearest to it.
        ShellPoint edge = frame.PointAt(ShellGrid.EdgeAt(_pointer.X, frame.Size), row);
        _extendedTo = edge;
        _began = (edge, CellOf(frame));
        _hasSelected = unit != ShellSelectionUnit.Character;
        _screens.BeginSelection(Shell, unit == ShellSelectionUnit.Character ? edge : edge with { Column = column }, unit);
    }

    // The pointer's cell, and how far past the text it is.
    private (int Column, int Row, int Past) CellOf(ShellFrame frame)
    {
        (int column, int row) = ShellGrid.CellAt(_pointer.X, _pointer.Y, frame.Size, _height);
        return (column, row, ShellGrid.RowsPast(_pointer.Y, frame.Size, _height));
    }

    private void ExtendToPointer()
    {
        if (Frame is not { } frame)
        {
            return;
        }

        (_, int row, int past) = CellOf(frame);
        int edge = ShellGrid.EdgeAt(_pointer.X, frame.Size);
        _hasLeftCell |= _began is { } from && from.Cell != CellOf(frame);
        ShellPoint until;
        if (_hasLeftCell)
        {
            until = frame.PointAt(past < 0 ? 0 : past > 0 ? frame.Size.Columns : edge, row);
        }
        else if (past == 0 && _began is { } began)
        {
            // Still in the cell of the press: at most that one character, and on its own line, wherever output has moved it.
            until = began.At with { Column = edge };
        }
        else
        {
            // A press above or under the text, and no more.
            return;
        }

        if (until != _extendedTo)
        {
            _extendedTo = until;
            _hasSelected = true;
            _screens.ExtendSelection(Shell, until);
        }
    }

    private void ScrollAtEdge(ShellFrame frame)
    {
        if (!_hasLeftCell || ShellGrid.RowsPast(_pointer.Y, frame.Size, _height) == 0)
        {
            StopEdge();
        }
        else
        {
            _edge ??= _time.CreateTimer(_ => _ui.Post(StepAtEdge), null, EdgeStep, EdgeStep);
        }
    }

    private void StepAtEdge()
    {
        if (_edge is not null && _isSelecting && Frame is { } frame)
        {
            // The frame that comes of it takes the selection along (Take).
            _screens.ScrollBy(Shell, Math.Clamp(ShellGrid.RowsPast(_pointer.Y, frame.Size, _height), -MostEdgeLines, MostEdgeLines));
        }
    }

    private void StopEdge()
    {
        _edge?.Dispose();
        _edge = null;
    }

    private void MoveThumb(ShellFrame frame, double y)
    {
        if (_thumbHeldAt is { } held && ShellScrollBar.Thumb(frame, _width, _height) is { } thumb)
        {
            _screens.ScrollToLine(Shell, frame.Layout, ShellScrollBar.LineAt(frame, y - held, thumb.Height, _height));
        }
    }
}
