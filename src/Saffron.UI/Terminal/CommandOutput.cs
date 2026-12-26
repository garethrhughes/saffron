using Saffron.Contracts.Threads;
using Saffron.UI.Controls;
using Saffron.UI.Design;

namespace Saffron.UI.Terminal;

/// <summary>One line of a command tab's text: every one is a row of the same height.</summary>
public abstract class TerminalRow;

/// <summary>The command, one row per line of it, <c>$</c> before the first.</summary>
public sealed class CommandTextRow(string text) : TerminalRow
{
    public string Text { get; } = text;
}

/// <summary>One line the command printed. Its number never changes, so a selection holds it by that.</summary>
public sealed class OutputRow(long number, StyledLine line) : TerminalRow
{
    public long Number { get; } = number;

    public StyledLine Line { get; } = line;
}

/// <summary>Saffron's own words: what was cut, or how the command ended.</summary>
public sealed class TerminalNoteRow(string text) : TerminalRow
{
    public string Text { get; } = text;
}

/// <summary>A finished command's kept output, laid out off the UI thread.</summary>
/// <param name="Rows">Null when none was kept.</param>
public sealed record KeptOutput(OutputRow[]? Rows, bool Truncated, int LongestLine)
{
    public static KeptOutput Of(ToolOutput? output)
    {
        if (output is null)
        {
            return new KeptOutput(null, Truncated: false, 0);
        }

        IReadOnlyList<StyledLine> lines = output.Styled ?? CommandOutput.Plain(output.Lines);
        return new KeptOutput([.. lines.Select((line, index) => new OutputRow(index, line))], output.Truncated, CommandOutput.Longest(lines));
    }

    /// <summary>Its name alone: a log or an exception must never hold the output.</summary>
    public override string ToString() => nameof(KeptOutput);
}

/// <summary>
/// The rows of a command's tab (feature 0044, AC-8, AC-9): the command, what it printed, and how it ended. A newer window of the live output, and then
/// the kept output, change only the rows that differ, by line number, so the view and a selection stay where they are.
/// </summary>
public sealed class CommandOutput
{
    private readonly string[] _command;
    private int _head;
    private long _first;
    private int _count;
    private string[] _notes = [];
    private int _longest;

    public CommandOutput(string command)
    {
        ArgumentNullException.ThrowIfNull(command);
        _command = command.ReplaceLineEndings("\n").Split('\n');
        _command[0] = "$ " + _command[0];
        _head = _command.Length;
        Rows.Reset(_command.Select(line => new CommandTextRow(line)));
        SetNotes(TerminalSentences.NoOutputYet);
    }

    public VirtualRows<TerminalRow> Rows { get; } = new();

    /// <summary>Raised when <see cref="ContentWidth"/> changed.</summary>
    public event Action? WidthChanged;

    /// <summary>How wide the rows are, so the text scrolls sideways to the end of the longest line.</summary>
    public double ContentWidth => Math.Ceiling(Math.Max(_longest, _command.Max(Columns)) * ColumnWidth) + Metrics.Terminal.TextPadding.HorizontalThickness;

    public static double ColumnWidth => Metrics.Terminal.FontSize * Metrics.ToolBox.MonoAdvanceEm;

    public bool HasLines => _count > 0;

    public long FirstLine => _first;

    /// <summary>The number of the newest line; one before <see cref="FirstLine"/> when there are none.</summary>
    public long LastLine => _first + _count - 1;

    public static IReadOnlyList<StyledLine> Plain(IReadOnlyList<string> lines) => [.. lines.Select(line => new StyledLine(line, []))];

    public static int Longest(IReadOnlyList<StyledLine> lines) => lines.Count == 0 ? 0 : lines.Max(line => Columns(line.Text));

    /// <summary>How many columns <paramref name="text"/> takes: two for a wide character (Chinese, Japanese, Korean, an emoji), one for any other.</summary>
    public static int Columns(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        int columns = text.Length;
        foreach (char character in text)
        {
            // The two halves of a character outside the first plane are two already.
            columns += character is (>= '\u1100' and <= '\u115F') or (>= '\u2E80' and <= '\uA4CF') or (>= '\uAC00' and <= '\uD7A3')
                or (>= '\uF900' and <= '\uFAFF') or (>= '\uFE30' and <= '\uFE6F') or (>= '\uFF00' and <= '\uFF60') or (>= '\uFFE0' and <= '\uFFE6') ? 1 : 0;
        }

        return columns;
    }

    /// <summary>The row that shows line <paramref name="number"/>.</summary>
    public int IndexOf(long number) => _head + (int)(number - _first);

    public bool Has(long from, long to) => _count > 0 && from >= _first && to <= LastLine;

    /// <summary>The shown text of lines <paramref name="from"/> to <paramref name="to"/>, joined by <c>\n</c>.</summary>
    public string TextOf(long from, long to) =>
        string.Join('\n', Enumerable.Range(IndexOf(from), (int)(to - from + 1)).Select(index => ((OutputRow)Rows[index]).Line.Text));

    /// <summary>The live output held now. Returns the number of the first line that is no longer what it was, the newest one's growth aside; null when none.</summary>
    public long? ShowLive(ToolOutputChanged output)
    {
        ArgumentNullException.ThrowIfNull(output);
        IReadOnlyList<StyledLine> lines = output.Lines.Count > 0 || output.Text.Length == 0 ? output.Lines : Plain(output.Text.TrimEnd('\n').Split('\n'));
        long? changed = Merge(output.FirstLine, lines.Count, index => lines[index], index => new OutputRow(output.FirstLine + index, lines[index]));
        SetStartCut(output.FirstLine > 0);
        SetNotes(_count == 0 ? TerminalSentences.NoOutputYet : null);
        SetLongest(Longest(lines));
        return changed;
    }

    /// <summary>The command ended and its kept output isn't read yet: what was live stays, with how it ended.</summary>
    public void ShowEnd(CommandRun run) => SetNotes(_count == 0 ? TerminalSentences.Reading : null, TerminalSentences.End(run));

    /// <summary>The kept output, in the place of the live lines; those stay when none was kept.</summary>
    public long? ShowKept(KeptOutput kept, CommandRun run)
    {
        ArgumentNullException.ThrowIfNull(kept);
        string? end = TerminalSentences.End(run);
        if (kept.Rows is not { } rows)
        {
            SetNotes(_count == 0 ? TerminalSentences.NoOutputKept : null, end);
            return null;
        }

        long? changed = Merge(0, rows.Length, index => rows[index].Line, index => rows[index]);
        SetStartCut(false);
        SetNotes(_count == 0 ? kept.Truncated ? TerminalSentences.NoOutputKept : TerminalSentences.NoOutput : null, _count > 0 && kept.Truncated ? TerminalSentences.EndCut : null, end);
        SetLongest(kept.LongestLine);
        return changed;
    }

    private long? Merge(long first, int count, Func<int, StyledLine> line, Func<int, OutputRow> row)
    {
        long end = first + count;
        if (_count == 0 || end <= _first || first > LastLine)
        {
            long? all = _count == 0 ? null : _first;
            Rows.RemoveRange(_head, _count);
            _first = first;
            _count = 0;
            Append(0, count, row);
            return all;
        }

        if (first > _first)
        {
            int gone = (int)(first - _first);
            Rows.RemoveRange(_head, gone);
            _first = first;
            _count -= gone;
        }

        int before = (int)(_first - first);
        int same = 0;
        while (same < _count && before + same < count && Same(((OutputRow)Rows[_head + same]).Line, line(before + same)))
        {
            same++;
        }

        long? changed = null;
        if (same == _count - 1 && before + same < count)
        {
            // The newest line grew, or was written over.
            Rows.Replace(_head + same, row(before + same));
            same++;
        }
        else if (same < _count)
        {
            changed = _first + same;
            Rows.RemoveRange(_head + same, _count - same);
            _count = same;
        }

        Append(before + same, count, row);
        if (before > 0)
        {
            Rows.InsertRange(_head, [.. Enumerable.Range(0, before).Select(row)]);
            _first = first;
            _count += before;
        }

        return changed;
    }

    private void Append(int from, int count, Func<int, OutputRow> row)
    {
        if (from < count)
        {
            Rows.InsertRange(_head + _count, [.. Enumerable.Range(from, count - from).Select(row)]);
            _count += count - from;
        }
    }

    private static bool Same(StyledLine a, StyledLine b) => a.Text == b.Text && (ReferenceEquals(a.Runs, b.Runs) || a.Runs.SequenceEqual(b.Runs));

    private void SetStartCut(bool cut)
    {
        bool shown = _head > _command.Length;
        if (cut && !shown)
        {
            Rows.InsertRange(_head, [new TerminalNoteRow(TerminalSentences.StartCut)]);
            _head++;
        }
        else if (!cut && shown)
        {
            _head--;
            Rows.RemoveRange(_head, 1);
        }
    }

    private void SetNotes(params string?[] notes)
    {
        string[] now = [.. notes.OfType<string>()];
        if (now.SequenceEqual(_notes))
        {
            return;
        }

        int at = _head + _count;
        Rows.RemoveRange(at, Rows.Count - at);
        Rows.InsertRange(at, [.. now.Select(note => new TerminalNoteRow(note))]);
        _notes = now;
    }

    private void SetLongest(int longest)
    {
        if (_longest != longest)
        {
            _longest = longest;
            WidthChanged?.Invoke();
        }
    }
}
