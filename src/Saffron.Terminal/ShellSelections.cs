using System.Text;
using Saffron.Contracts.Shells;
using XTerm.Buffer;

namespace Saffron.Terminal;

/// <summary>
/// What is selected in a shell (feature 0045, AC-18, AC-18a). It is lines by their number, so it stays on its text as the screen scrolls, and it is let go as soon as that text is another:
/// what is copied or attached is always what the user saw marked.
/// </summary>
internal sealed class ShellSelections(ShellScreen screen)
{
    private const string WordEnds = "()[]{}<>'\"`,;|&*!?$^";

    private long _lastId;
    private ShellPoint? _anchor;
    private ShellSelectionUnit _unit;

    /// <summary>The selected text of each line that could still change, as it was when it was selected.</summary>
    private readonly List<(long Line, BufferLine Cells, long Version, string Text)> _covered = [];

    public ShellSelection? Current { get; private set; }

    public void Begin(ShellPoint at, ShellSelectionUnit unit)
    {
        Clear();
        if (at.Layout != screen.Layout || screen.LineAt(at.Line) is null)
        {
            return;
        }

        _anchor = at;
        _unit = unit;
        if (unit != ShellSelectionUnit.Character)
        {
            Set(at, at);
        }
    }

    public void Extend(ShellPoint until)
    {
        if (_anchor is not { } anchor || until.Layout != anchor.Layout)
        {
            return;
        }

        if (anchor.Line < screen.FirstLine)
        {
            Clear();
            return;
        }

        long line = Math.Clamp(until.Line, screen.FirstLine, screen.EndLine - 1);
        ShellPoint end = new(until.Layout, line, line == until.Line ? until.Column : line < until.Line ? screen.Size.Columns : 0);
        bool isBackwards = (end.Line, end.Column).CompareTo((anchor.Line, anchor.Column)) < 0;
        Set(isBackwards ? end : anchor, isBackwards ? anchor : end);
    }

    public void All()
    {
        _unit = ShellSelectionUnit.Character;
        _anchor = new ShellPoint(screen.Layout, screen.FirstLine, 0);
        (long line, _) = screen.Cursor;
        long last = Math.Max(line, LastWithText());
        Set(_anchor.Value, new ShellPoint(screen.Layout, last, screen.Size.Columns));
    }

    public void Clear()
    {
        Current = null;
        _anchor = null;
        _covered.Clear();
    }

    /// <summary>Lets the selection go when its text is no longer what it was, or has begun to be let go.</summary>
    public void Check()
    {
        if (Current is not { } current)
        {
            return;
        }

        if (current.Start.Layout != screen.Layout || current.Start.Line < screen.FirstLine)
        {
            Clear();
            return;
        }

        for (int index = 0; index < _covered.Count; index++)
        {
            (long line, BufferLine cells, long version, string text) = _covered[index];
            BufferLine? now = screen.LineAt(line);
            if (ReferenceEquals(now, cells) && now.Version == version)
            {
                continue;
            }

            // Written again: with the same text, as a full-screen program does, it is still what the user marked.
            if (now is null || TextOf(line, current) != text)
            {
                Clear();
                return;
            }

            _covered[index] = (line, now, now.Version, text);
        }
    }

    public string? Read(long selection)
    {
        if (Current is not { } current || current.Id != selection)
        {
            return null;
        }

        StringBuilder text = new();
        for (long line = current.Start.Line; line <= current.End.Line; line++)
        {
            text.Append(TextOf(line, current));
            if (!screen.IsWrapped(line) || line == current.End.Line)
            {
                while (text.Length > 0 && text[^1] == ' ')
                {
                    text.Length--;
                }

                if (line < current.End.Line)
                {
                    text.Append('\n');
                }
            }
        }

        return text.ToString();
    }

    private void Set(ShellPoint start, ShellPoint end)
    {
        (ShellPoint from, ShellPoint to) = _unit switch
        {
            ShellSelectionUnit.Line => (LineStart(start), LineEnd(end)),
            ShellSelectionUnit.Word => (WordStart(start), WordEnd(end)),
            _ => (OnCharacter(start, isEnd: false), OnCharacter(end, isEnd: true)),
        };
        if (from.Line == to.Line && from.Column >= to.Column)
        {
            Current = null;
            _covered.Clear();
            return;
        }

        if (Current is { } current && current.Start == from && current.End == to)
        {
            return;
        }

        Current = new ShellSelection(++_lastId, from, to);
        _covered.Clear();

        // What has scrolled off the screen can't be written to again, but by a reset, which ends every selection.
        for (long line = Math.Max(from.Line, screen.EndLine - screen.Size.Rows); line <= to.Line; line++)
        {
            if (screen.LineAt(line) is BufferLine cells)
            {
                _covered.Add((line, cells, cells.Version, TextOf(line, Current)));
            }
        }
    }

    private string TextOf(long line, ShellSelection selection)
    {
        if (screen.LineAt(line) is not BufferLine cells)
        {
            return string.Empty;
        }

        StringBuilder text = new();
        Rows.Append(text, cells, line == selection.Start.Line ? selection.Start.Column : 0, line == selection.End.Line ? Math.Min(selection.End.Column, screen.Size.Columns) : screen.Size.Columns);
        return text.ToString();
    }

    private long LastWithText()
    {
        for (long line = screen.EndLine - 1; line > screen.FirstLine; line--)
        {
            if (screen.LineAt(line) is BufferLine cells && cells.GetTrimmedLength() > 0)
            {
                return line;
            }
        }

        return screen.FirstLine;
    }

    /// <summary>An edge that falls inside a wide character is moved out of it, so that the character is whole.</summary>
    private ShellPoint OnCharacter(ShellPoint at, bool isEnd)
    {
        int column = Math.Clamp(at.Column, 0, screen.Size.Columns);
        bool isInside = column > 0 && column < screen.Size.Columns && screen.LineAt(at.Line) is BufferLine line && line[column - 1].Width == 2;
        return at with { Column = isInside ? column + (isEnd ? 1 : -1) : column };
    }

    private ShellPoint LineStart(ShellPoint at)
    {
        long line = at.Line;
        while (line > screen.FirstLine && screen.IsWrapped(line - 1))
        {
            line--;
        }

        return at with { Line = line, Column = 0 };
    }

    /// <summary>No further than the last row: after a smaller size the engine can keep lines below it, which no row shows.</summary>
    private ShellPoint LineEnd(ShellPoint at)
    {
        long line = at.Line;
        while (line < screen.EndLine - 1 && screen.IsWrapped(line))
        {
            line++;
        }

        return at with { Line = line, Column = screen.Size.Columns };
    }

    /// <summary>The word, or the run of blanks or of one mark, that the cell at the point is in. It goes on over a line the terminal broke.</summary>
    private ShellPoint WordStart(ShellPoint at)
    {
        (long line, int column) = CellAt(at);
        int kind = KindOf(line, column);
        while (Before(line, column) is (long, int) before && KindOf(before.Line, before.Column) == kind)
        {
            (line, column) = before;
        }

        return at with { Line = line, Column = column };
    }

    private ShellPoint WordEnd(ShellPoint at)
    {
        (long line, int column) = CellAt(at);
        int kind = KindOf(line, column);
        while (After(line, column) is (long, int) after && KindOf(after.Line, after.Column) == kind)
        {
            (line, column) = after;
        }

        return OnCharacter(at with { Line = line, Column = column + 1 }, isEnd: true);
    }

    private (long Line, int Column) CellAt(ShellPoint at) => (at.Line, Math.Clamp(at.Column, 0, screen.Size.Columns - 1));

    private (long Line, int Column)? Before(long line, int column) =>
        column > 0 ? (line, column - 1) : line > screen.FirstLine && screen.IsWrapped(line - 1) ? (line - 1, screen.Size.Columns - 1) : null;

    private (long Line, int Column)? After(long line, int column) =>
        column < screen.Size.Columns - 1 ? (line, column + 1) : line < screen.EndLine - 1 && screen.IsWrapped(line) ? (line + 1, 0) : null;

    /// <summary>0 for a blank, 1 for a word's character, and each mark its own.</summary>
    private int KindOf(long line, int column)
    {
        if (screen.LineAt(line) is not BufferLine cells)
        {
            return 0;
        }

        // The second cell of a wide character is of the first.
        if (column > 0 && cells[column - 1].Width == 2)
        {
            column--;
        }

        StringBuilder text = new();
        Rows.Append(text, cells, column, column + 1);
        char first = text.Length > 0 ? text[0] : ' ';
        return first == ' ' ? 0 : WordEnds.Contains(first, StringComparison.Ordinal) ? first : 1;
    }
}
