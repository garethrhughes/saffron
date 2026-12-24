using Saffron.Contracts.Threads;

namespace Saffron.Core.Text;

/// <summary>
/// The rows and cells of a table (feature 0041). A <c>|</c> parts cells unless a backslash is before it. In a row with too
/// many cells a <c>|</c> inside a code span is text, which GitHub's own rule would lose; if there are still too many, the
/// table is shown as its source, so that no cell is dropped (AC-3).
/// </summary>
internal static class TableParser
{
    public const int MostRows = 200;
    public const int MostColumns = 20;
    // A table is measured in one go when it is first shown, which takes at most 0.14 s at both of these, with every cell styled (feature 0041's measurements).
    public const int MostCells = 1000;
    public const int MostCharacters = 30_000;

    /// <summary>The columns when <paramref name="line"/> is a delimiter row (<c>|---|:-:|</c>), or null.</summary>
    public static IReadOnlyList<ColumnAlignment>? Delimiter(string line, StepCount steps)
    {
        steps.Add(line.Length);
        if (!line.Contains('|', StringComparison.Ordinal) || line.AsSpan().ContainsAnyExcept("|:- \t"))
        {
            return null;
        }

        List<string> cells = [];
        Split(line, cells, int.MaxValue, withCode: false, steps);
        List<ColumnAlignment> columns = [];
        foreach (string cell in cells)
        {
            bool left = cell.StartsWith(':');
            bool right = cell.Length > 1 && cell.EndsWith(':');
            ReadOnlySpan<char> dashes = cell.AsSpan((left ? 1 : 0)..(cell.Length - (right ? 1 : 0)));
            if (dashes.Length == 0 || dashes.ContainsAnyExcept('-'))
            {
                return null;
            }

            columns.Add((left, right) switch { (true, true) => ColumnAlignment.Center, (true, false) => ColumnAlignment.Left, (false, true) => ColumnAlignment.Right, _ => ColumnAlignment.None });
        }

        return columns.Count == 0 ? null : columns;
    }

    public static bool IsHeader(string line, int columns, StepCount steps) =>
        Split(line, null, 0, withCode: false, steps) == columns || Split(line, null, 0, withCode: true, steps) == columns;

    /// <summary>The table whose lines are <paramref name="source"/>, or null when it is to be shown as its source (AC-7).</summary>
    public static TextTable? Parse(string source, StepCount steps)
    {
        steps.Add(source.Length);
        int rows = source.AsSpan().Count('\n') - 1;
        string[] lines = rows > MostRows ? [] : source.Split('\n');
        if (lines.Length < 2 || Delimiter(lines[1], steps) is not { } columns || columns.Count > MostColumns || columns.Count * (rows + 1) > MostCells)
        {
            return null;
        }

        InlineBudget budget = new();
        List<IReadOnlyList<TableCell>> read = [];
        int characters = 0;
        for (int index = 0; index < lines.Length; index++)
        {
            if (index == 1)
            {
                continue;
            }

            if (Row(lines[index], columns.Count, budget, steps, ref characters) is not { } row)
            {
                return null;
            }

            read.Add(row);
        }

        return new TextTable(columns, read[0], read[1..]);
    }

    private static List<TableCell>? Row(string line, int columns, InlineBudget budget, StepCount steps, ref int characters)
    {
        List<string> texts = [];
        if (Split(line, texts, columns, withCode: false, steps) > columns)
        {
            texts.Clear();
            if (Split(line, texts, columns, withCode: true, steps) > columns)
            {
                return null;
            }
        }

        characters += texts.Sum(text => text.Length);
        if (characters > MostCharacters)
        {
            return null;
        }

        List<TableCell> cells = [];
        for (int column = 0; column < columns; column++)
        {
            if (InlineParser.Parse(column < texts.Count ? texts[column] : string.Empty, budget, steps) is not { } spans)
            {
                return null;
            }

            cells.Add(new TableCell(spans));
        }

        return cells;
    }

    /// <summary>Counts the cells of a row, and lists at most <paramref name="most"/> of them with <c>\|</c> read as <c>|</c>.</summary>
    private static int Split(string row, List<string>? cells, int most, bool withCode, StepCount steps)
    {
        string text = row.Trim();
        steps.Add(row.Length);
        BacktickRuns? ticks = withCode ? new BacktickRuns(text, steps) : null;
        int count = 0;
        int start = text.StartsWith('|') ? 1 : 0;
        int at = start;
        while (at < text.Length)
        {
            char c = text[at];
            if (c == '|')
            {
                Add(text, start, at);
                start = at + 1;
            }
            else if (c == '`' && ticks is not null)
            {
                int length = BacktickRuns.Run(text, at);
                int close = ticks.Close(at, length);
                at = (close < 0 ? at : close) + length;
                continue;
            }

            at += c == '\\' ? 2 : 1;
        }

        if (start < text.Length)
        {
            Add(text, start, text.Length);
        }

        return count;

        void Add(string from, int first, int end)
        {
            count++;
            if (cells is not null && cells.Count < most)
            {
                cells.Add(Unescaped(from[first..end]).Trim());
            }
        }
    }

    /// <summary>Only <c>\|</c> is read here, in code spans too; the other escapes are the inline parser's.</summary>
    private static string Unescaped(string cell)
    {
        if (!cell.Contains("\\|", StringComparison.Ordinal))
        {
            return cell;
        }

        System.Text.StringBuilder text = new(cell.Length);
        for (int at = 0; at < cell.Length; at++)
        {
            if (cell[at] == '\\' && at + 1 < cell.Length)
            {
                if (cell[at + 1] != '|')
                {
                    text.Append(cell[at]);
                }

                at++;
            }

            text.Append(cell[at]);
        }

        return text.ToString();
    }
}
