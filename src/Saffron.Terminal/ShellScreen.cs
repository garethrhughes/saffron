using System.Collections.Immutable;
using System.Text;
using Saffron.Contracts.Shells;
using XTerm.Buffer;
using XTerm.Input;
using Engine = XTerm.Terminal;

namespace Saffron.Terminal;

/// <summary>
/// One shell's screen: the engine, what of it is in view, and what is selected (feature 0045, AC-6 to AC-9, AC-11). It belongs to the shell's own thread: nothing here is safe from another, and
/// nothing but whole, unchanging frames leaves it. It knows no process: what is printed goes in by <see cref="Print"/>, and the engine's answers come out by <see cref="Replied"/>.
/// </summary>
internal sealed class ShellScreen : IDisposable
{
    /// <summary>The arrow keys or reports one turn of the wheel can come to.</summary>
    private const int MostWheelSteps = 50;

    private readonly Engine _engine;
    private readonly OutputFilter _filter;
    private readonly ShellSelections _selections;
    private Dictionary<BufferLine, DrawnRow> _drawn = new(ReferenceEqualityComparer.Instance);

    private TerminalBuffer _buffer;
    private int _resizes;
    private long _trimmed;

    /// <summary>The first line in view; null follows the end.</summary>
    private long? _top;

    /// <summary>In what is being printed: where bracketed paste was last turned on, and whether the terminal was reset.</summary>
    private int? _marksAt;
    private bool _wasReset;

    /// <summary>The line the cursor was on as bracketed paste was turned on, which a shell does as it begins to draw its prompt; null when that line is no longer known.</summary>
    private long? _promptStart;

    public ShellScreen(ShellSize size, int scrollbackLines, ShellColours? colours = null, OutputFilter? filter = null)
    {
        Size = Fit(size);
        ScrollbackLimit = scrollbackLines;
        _engine = new Engine(EngineSwitches.Create(Size, scrollbackLines));
        _engine.DataReceived += (_, answer) => Replied?.Invoke(answer.Data);
        _filter = filter ?? new OutputFilter();
        _filter.Answered += answer => Replied?.Invoke(answer);
        _filter.BracketedPasteSet += isOn =>
        {
            _marksAt = isOn ? _filter.Passed : null;
            BracketedPasteSet?.Invoke(isOn);
        };
        _filter.Marked += mark => Marked?.Invoke(mark);
        _filter.Reset += () => _wasReset = true;
        _buffer = _engine.Buffer;
        _resizes = _buffer.ResizeCount;
        _trimmed = _buffer.TrimmedLines;
        _selections = new ShellSelections(this);
        if (colours is not null)
        {
            UseColours(colours);
        }
    }

    /// <summary>An answer for the program, in the engine's own words.</summary>
    public event Action<string>? Replied;

    /// <inheritdoc cref="OutputFilter.BracketedPasteSet"/>
    public event Action<bool>? BracketedPasteSet;

    /// <inheritdoc cref="OutputFilter.Marked"/>
    public event Action<ShellMark>? Marked;

    public ShellSize Size { get; private set; }

    public int ScrollbackLimit { get; private set; }

    /// <summary>Lines were let go at a limit under the ordinary one (AC-7a).</summary>
    public bool IsScrollbackCut { get; private set; }

    /// <summary>Goes up at each change a frame could show.</summary>
    public long Changes { get; private set; }

    public long Layout { get; private set; }

    public bool TakesBracketedPaste => _engine.BracketedPasteMode;

    /// <summary>Something was printed since bracketed paste was last turned on.</summary>
    public bool HasPrintedSinceMarks { get; private set; }

    /// <summary>A program is drawing a screen that is to be shown whole (its own beginning and end say so).</summary>
    public bool IsDrawing => _engine.SynchronizedOutput;

    public bool IsAlternate => _engine.IsAlternateBufferActive;

    public long FirstLine => _buffer.TrimmedLines;

    public long EndLine => _buffer.TrimmedLines + _buffer.YBase + Size.Rows;

    private long LastTop => _buffer.TrimmedLines + _buffer.YBase;

    private long TopLine => _top is long top ? Math.Clamp(top, FirstLine, LastTop) : LastTop;

    /// <summary>The line the cursor is on, and the cell it is before; at a full line's end, the edge after its last cell.</summary>
    public (long Line, int Column) Cursor => (LastTop + _buffer.Y, Math.Clamp(_buffer.X, 0, Size.Columns));

    public ShellMouseReports Mouse => _engine.MouseTrackingMode switch
    {
        MouseTrackingMode.None => ShellMouseReports.None,
        MouseTrackingMode.ButtonEvent => ShellMouseReports.Drags,
        MouseTrackingMode.AnyEvent => ShellMouseReports.Moves,
        _ => ShellMouseReports.Presses,
    };

    private static ShellSize Fit(ShellSize size) =>
        new(Math.Clamp(size.Columns, ShellLimits.LeastColumns, ShellLimits.MostColumns), Math.Clamp(size.Rows, 1, ShellLimits.MostRows));

    /// <summary>What a program printed, in the pieces it was read in.</summary>
    public void Print(ReadOnlySpan<byte> output)
    {
        _marksAt = null;
        ReadOnlySpan<byte> passed = _filter.Pass(output);
        if (_marksAt is int marks)
        {
            _engine.Write(passed[..marks]);
            AfterChange();
            _promptStart = Cursor.Line;
            passed = passed[marks..];
            HasPrintedSinceMarks = false;
        }

        HasPrintedSinceMarks |= !passed.IsEmpty;

        _engine.Write(passed);
        if (_engine.Cols != Size.Columns || _engine.Rows != Size.Rows)
        {
            // No sequence that is let through can do it. The view's size is the terminal's all the same.
            _engine.Resize(Size.Columns, Size.Rows);
        }

        AfterChange();
    }

    public void Resize(ShellSize size)
    {
        ShellSize fitted = Fit(size);
        if (fitted == Size)
        {
            return;
        }

        long? rowsAbove = Cursor.Line - _promptStart;
        Size = fitted;
        _engine.Resize(fitted.Columns, fitted.Rows);
        AfterChange();

        // The lines have other numbers now, and the prompt is as far above the cursor as it was.
        _promptStart = Cursor.Line - rowsAbove;
    }

    /// <summary>How many lines are kept above the screen; fewer than there are lets the oldest go.</summary>
    public void LimitScrollback(int lines)
    {
        if (lines != ScrollbackLimit)
        {
            ScrollbackLimit = lines;
            _engine.Options.Scrollback = lines;
            AfterChange();
        }
    }

    public void UseColours(ShellColours colours) => _engine.Options.Theme = EngineSwitches.Theme(colours);

    public ShellFrame Draw()
    {
        long top = TopLine;
        ImmutableArray<ShellRow>.Builder rows = ImmutableArray.CreateBuilder<ShellRow>(Size.Rows);
        Dictionary<BufferLine, DrawnRow> drawn = new(Size.Rows, ReferenceEqualityComparer.Instance);
        for (int row = 0; row < Size.Rows; row++)
        {
            rows.Add(LineAt(top + row) is BufferLine line ? RowOf(line, IsWrapped(top + row), drawn) : ShellRow.Blank);
        }

        _drawn = drawn;
        return new ShellFrame(Size, Layout, FirstLine, top, EndLine, rows.MoveToImmutable(), CursorIn(top), _selections.Current)
        {
            IsAlternate = IsAlternate,
            Mouse = Mouse,
        };
    }

    /// <summary>The row drawn last for this line, when nothing of it has changed: the view keeps what it made for it.</summary>
    private ShellRow RowOf(BufferLine line, bool isWrapped, Dictionary<BufferLine, DrawnRow> drawn)
    {
        bool isReversed = _engine.ReverseVideo;
        if (!_drawn.TryGetValue(line, out DrawnRow last) || last.Version != line.Version || last.Row.IsWrapped != isWrapped || last.IsReversed != isReversed)
        {
            last = new DrawnRow(line.Version, isReversed, Rows.Draw(line, Size.Columns, isWrapped, isReversed));
        }

        drawn[line] = last;
        return last.Row;
    }

    private ShellCursor? CursorIn(long top)
    {
        (long line, int column) = Cursor;
        long row = line - top;
        if (!_engine.CursorVisible || row < 0 || row >= Size.Rows)
        {
            return null;
        }

        column = Math.Min(column, Size.Columns - 1);
        int cells = LineAt(line)?[column].Width == 2 && column + 1 < Size.Columns ? 2 : 1;
        ShellCursorShape shape = _engine.Options.CursorStyle switch
        {
            XTerm.Common.CursorStyle.Underline => ShellCursorShape.Underline,
            XTerm.Common.CursorStyle.Bar => ShellCursorShape.Bar,
            _ => ShellCursorShape.Block,
        };
        return new ShellCursor(column, (int)row, cells, shape, _engine.Options.CursorBlink);
    }

    public BufferLine? LineAt(long line)
    {
        long index = line - FirstLine;
        return index >= 0 && index < _buffer.Lines.Length ? _buffer.Lines[(int)index] : null;
    }

    /// <summary>The terminal broke the line at its end, so the next row is the same line.</summary>
    public bool IsWrapped(long line) => LineAt(line + 1) is { IsWrapped: true };

    public void ScrollBy(int lines) => ScrollTo(TopLine + lines);

    public void ScrollTo(long line)
    {
        long top = Math.Clamp(line, FirstLine, LastTop);
        long before = TopLine;
        _top = top >= LastTop ? null : top;
        if (before != TopLine)
        {
            Changes++;
        }
    }

    /// <summary>A page of the view, one line of the last still in it; or the oldest line, or the end.</summary>
    public void Scroll(ShellKeyName key)
    {
        int page = Math.Max(1, Size.Rows - 1);
        switch (key)
        {
            case ShellKeyName.PageUp:
                ScrollBy(-page);
                break;
            case ShellKeyName.PageDown:
                ScrollBy(page);
                break;
            case ShellKeyName.Home:
                ScrollTo(FirstLine);
                break;
            case ShellKeyName.End:
                ScrollToEnd();
                break;
        }
    }

    public void ScrollToEnd() => ScrollTo(long.MaxValue);

    public void Select(ShellPoint at, ShellSelectionUnit unit) => Selecting(() => _selections.Begin(at, unit));

    public void SelectUntil(ShellPoint until) => Selecting(() => _selections.Extend(until));

    public void SelectAll() => Selecting(_selections.All);

    public void ClearSelection() => Selecting(_selections.Clear);

    /// <summary>The selection's text as it is drawn, or null when that selection is over.</summary>
    public string? ReadSelection(long selection) => _selections.Read(selection);

    private void Selecting(Action change)
    {
        ShellSelection? before = _selections.Current;
        change();
        if (_selections.Current != before)
        {
            Changes++;
        }
    }

    /// <summary>The bytes a key is to the running program, as text of which each character is one byte or a character typed.</summary>
    public string KeyBytes(ShellKey key)
    {
        KeyModifiers modifiers = (KeyModifiers)(int)key.Modifiers;
        if (key.Name == ShellKeyName.Character)
        {
            return CharacterBytes(key.Text, modifiers);
        }

        string bytes = _engine.GenerateKeyInput(Enum.Parse<Key>(EngineName(key.Name)), modifiers);
        bool isAltPrefixed = key.Name is ShellKeyName.Enter or ShellKeyName.Tab or ShellKeyName.Escape or ShellKeyName.KeypadEnter;
        return isAltPrefixed && (modifiers & KeyModifiers.Alt) != 0 ? "\u001b" + bytes : bytes;
    }

    private string CharacterBytes(string text, KeyModifiers modifiers)
    {
        string typed = Typed(text);
        if (typed.Length == 0)
        {
            return string.Empty;
        }

        if (typed.Length == 1 && (modifiers & KeyModifiers.Control) != 0)
        {
            // The digits and the slash that have no control character of their own send what xterm sends for them.
            char? control = typed[0] switch { '2' => '\0', '3' => '\u001b', '4' => '\u001c', '5' => '\u001d', '6' => '\u001e', '7' or '/' => '\u001f', '8' => '\u007f', _ => null };
            if (control is char named)
            {
                return (modifiers & KeyModifiers.Alt) != 0 ? "\u001b" + named : named.ToString();
            }
        }

        // The engine takes one UTF-16 unit; with Alt a longer character is escaped by the same rule.
        return typed.Length == 1 ? _engine.GenerateCharInput(typed[0], modifiers) : (modifiers & KeyModifiers.Alt) != 0 ? "\u001b" + typed : typed;
    }

    /// <summary>Text the user typed: whole characters, no control among them (AC-10).</summary>
    public static string Typed(string text)
    {
        StringBuilder kept = new(text.Length);
        foreach (Rune rune in text.EnumerateRunes())
        {
            if (!Rune.IsControl(rune))
            {
                kept.Append(rune);
            }
        }

        return kept.ToString();
    }

    private static string EngineName(ShellKeyName name) => name switch
    {
        ShellKeyName.Up => nameof(Key.UpArrow),
        ShellKeyName.Down => nameof(Key.DownArrow),
        ShellKeyName.Left => nameof(Key.LeftArrow),
        ShellKeyName.Right => nameof(Key.RightArrow),
        _ => name.ToString(),
    };

    /// <summary>What a program that asked for the mouse is told; empty when it didn't ask for this.</summary>
    public string MouseBytes(ShellMouse mouse)
    {
        MouseButton button = mouse.Button switch
        {
            ShellMouseButton.Left => MouseButton.Left,
            ShellMouseButton.Middle => MouseButton.Middle,
            ShellMouseButton.Right => MouseButton.Right,
            _ => MouseButton.None,
        };
        MouseEventType kind = mouse.Action switch
        {
            ShellMouseAction.Press => MouseEventType.Down,
            ShellMouseAction.Release => MouseEventType.Up,
            _ => button == MouseButton.None ? MouseEventType.Move : MouseEventType.Drag,
        };
        return _engine.GenerateMouseEvent(button, Math.Clamp(mouse.Column, 0, Size.Columns - 1), Math.Clamp(mouse.Row, 0, Size.Rows - 1), kind, (KeyModifiers)(int)mouse.Modifiers);
    }

    /// <summary>The wheel, for a program that wants the mouse, or as arrow keys for a full-screen one that doesn't. Null: it is the view's, and has scrolled it.</summary>
    public string? Wheel(int lines, int column, int row, ShellModifiers modifiers)
    {
        int steps = (int)Math.Min(Math.Abs((long)lines), MostWheelSteps);
        if (Mouse != ShellMouseReports.None)
        {
            MouseButton button = lines > 0 ? MouseButton.WheelDown : MouseButton.WheelUp;
            MouseEventType kind = lines > 0 ? MouseEventType.WheelDown : MouseEventType.WheelUp;
            string report = _engine.GenerateMouseEvent(button, Math.Clamp(column, 0, Size.Columns - 1), Math.Clamp(row, 0, Size.Rows - 1), kind, (KeyModifiers)(int)modifiers);
            return string.Concat(Enumerable.Repeat(report, steps));
        }

        if (IsAlternate)
        {
            return string.Concat(Enumerable.Repeat(_engine.GenerateKeyInput(lines > 0 ? Key.DownArrow : Key.UpArrow), steps));
        }

        ScrollBy(lines);
        return null;
    }

    public string FocusBytes(bool isFocused) => _engine.GenerateFocusEvent(isFocused);

    /// <summary>The rows of the screen as text, and where the cursor is in it (AC-12).</summary>
    public (string Text, int Caret) ReadScreen()
    {
        StringBuilder text = new();
        (long cursorLine, int cursorColumn) = Cursor;
        int caret = 0;
        for (long line = LastTop; line < EndLine; line++)
        {
            if (line > LastTop)
            {
                text.Append('\n');
            }

            int start = text.Length;
            if (LineAt(line) is not BufferLine cells)
            {
                continue;
            }

            if (line == cursorLine)
            {
                Rows.Append(text, cells, 0, cursorColumn);
                caret = text.Length;
                Rows.Append(text, cells, cursorColumn, Size.Columns);
            }
            else
            {
                Rows.Append(text, cells, 0, Size.Columns);
            }

            int least = line == cursorLine ? caret : start;
            while (text.Length > least && text[^1] == ' ')
            {
                text.Length--;
            }
        }

        return (text.ToString(), caret);
    }

    /// <summary>
    /// What the prompt says: its rows from where bracketed paste was turned on, the last one up to the cursor, and apart from them all that is on the screen after the cursor: a prompt on the right, or a
    /// line the cursor was moved back in. Null when they aren't there.
    /// </summary>
    public (string Before, string After)? ReadPrompt()
    {
        (long line, int column) = Cursor;
        if (_promptStart is not long start || start < FirstLine || start > line)
        {
            return null;
        }

        StringBuilder text = new();
        for (long row = start; row <= line; row++)
        {
            if (LineAt(row) is BufferLine cells)
            {
                Rows.Append(text, cells, 0, row == line ? column : Size.Columns);
            }

            if (row < line)
            {
                // The cells a row ends with say how wide the screen was.
                while (text.Length > 0 && text[^1] == ' ')
                {
                    text.Length--;
                }

                text.Append('\n');
            }
        }

        StringBuilder after = new();
        for (long row = line; row < EndLine; row++)
        {
            if (LineAt(row) is BufferLine cells)
            {
                Rows.Append(after, cells, row == line ? column : 0, Size.Columns);
                after.Append('\n');
            }
        }

        // Where a prompt on the right stands is the window's: only what it says is compared.
        return (text.ToString(), after.ToString().Trim());
    }

    public void Dispose() => _engine.Dispose();

    private void AfterChange()
    {
        Changes++;
        TerminalBuffer buffer = _engine.Buffer;
        if (_wasReset || !ReferenceEquals(buffer, _buffer) || buffer.ResizeCount != _resizes || buffer.TrimmedLines < _trimmed)
        {
            // Lines are numbered anew: the view keeps its distance from the end, as the same text has another number now.
            long fromEnd = LastTop - TopLine;
            bool isSameBuffer = ReferenceEquals(buffer, _buffer);
            _buffer = buffer;
            _resizes = buffer.ResizeCount;
            Layout++;
            _top = _top is not null && isSameBuffer && !_wasReset && fromEnd > 0 ? Math.Max(FirstLine, LastTop - fromEnd) : null;
            _wasReset = false;
            _promptStart = null;
            _selections.Clear();
        }

        if (!IsAlternate && buffer.TrimmedLines > _trimmed && ScrollbackLimit < ShellLimits.ScrollbackLines && buffer.Lines.Length >= buffer.Lines.MaxLength)
        {
            IsScrollbackCut = true;
        }

        _trimmed = buffer.TrimmedLines;
        _selections.Check();
    }

    private readonly record struct DrawnRow(long Version, bool IsReversed, ShellRow Row);
}
