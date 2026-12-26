using System.Text;
using Saffron.Contracts.Shells;

namespace Saffron.Terminal.Tests;

/// <summary>A screen of the test's own, and what is on it.</summary>
internal sealed class ScreenProbe : IDisposable
{
    public ScreenProbe(int columns = 80, int rows = 24, int scrollback = ShellLimits.ScrollbackLines, OutputFilter? filter = null)
    {
        Screen = new ShellScreen(new ShellSize(columns, rows), scrollback, filter: filter);
        Screen.Replied += Answers.Add;
    }

    public ShellScreen Screen { get; }

    public List<string> Answers { get; } = [];

    public ShellFrame Frame => Screen.Draw();

    public (int Column, int Row) Cursor => Frame.Cursor is { } cursor ? (cursor.Column, cursor.Row) : (-1, -1);

    public ScreenProbe Print(string output)
    {
        Screen.Print(Encoding.UTF8.GetBytes(output));
        return this;
    }

    public string Row(int row) => Text(Frame.Rows[row]);

    public string[] Rows(int count) => [.. Enumerable.Range(0, count).Select(Row)];

    public void Dispose() => Screen.Dispose();

    /// <summary>A row's text as it is drawn, less the blanks at its end.</summary>
    public static string Text(ShellRow row)
    {
        StringBuilder text = new();
        int column = 0;
        foreach (ShellRun run in row.Runs)
        {
            text.Append(' ', run.Column - column).Append(run.Text);
            column = run.Column + run.Cells;
        }

        return text.ToString().TrimEnd(' ');
    }
}
