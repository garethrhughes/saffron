using Saffron.Contracts.Threads;
using Saffron.Contracts.Windowing;
using Saffron.UI.Controls;
using Saffron.UI.Selecting;
using Saffron.UI.Tests.Support;
using Saffron.UI.Threads;

namespace Saffron.UI.Tests.Selecting;

/// <summary>The desktop's primary selection, written down.</summary>
internal sealed class PrimaryDouble : IPrimarySelection
{
    public List<string> Taken { get; } = [];

    public int Cleared { get; private set; }

    public event Action? TakenInWindow;

    /// <summary>The desktop refuses, with a message that holds the text.</summary>
    public bool Throws { get; set; }

    public void Take(string text)
    {
        if (Throws)
        {
            throw new InvalidOperationException(text);
        }

        Taken.Add(text);
    }

    public void Clear() => Cleared++;

    public void SomethingElseIsSelected() => TakenInWindow?.Invoke();
}

internal sealed class ClipboardDouble : IClipboardWriter
{
    public List<string> Copied { get; } = [];

    /// <summary>The desktop refuses, with a message that holds the text.</summary>
    public bool Throws { get; set; }

    public void SetText(string text)
    {
        if (Throws)
        {
            throw new InvalidOperationException(text);
        }

        Copied.Add(text);
    }
}

/// <summary>A thread's rows and its selection, without a view.</summary>
internal sealed class SelectionBench : IDisposable
{
    public const double Width = 800;

    public SelectionBench(params TranscriptRow[] rows)
        : this(PlainText.MostCharacters, rows)
    {
    }

    /// <param name="most">The most characters that are copied at once.</param>
    public SelectionBench(int most, params TranscriptRow[] rows)
    {
        Rows = ToolRuns.Follow(new VirtualRows<TranscriptRow>());
        Rows.AddRange(rows);
        Selection = new ThreadSelection(Rows, Ui, Time, Clipboard, Primary) { Width = Width, MostCharacters = most, Failed = Failures.Add };
        Selection.Announced += Said.Add;
    }

    public TestDispatcher Ui { get; } = new();

    public ManualTimeProvider Time { get; } = new();

    public VirtualRows<TranscriptRow> Rows { get; }

    public ThreadSelection Selection { get; }

    public PrimaryDouble Primary { get; } = new();

    public List<string> Copied => Clipboard.Copied;

    public ClipboardDouble Clipboard { get; } = new();

    /// <summary>What the head's log is told.</summary>
    public List<string> Failures { get; } = [];

    public List<string> Said { get; } = [];

    public static AgentBlockRow Paragraph(long seq, string text, int index = 0) => new(seq, index, new TextBlock(TextBlockKind.Paragraph, [new TextSpan(text)]));

    /// <summary>A block in what <paramref name="within"/> says, outermost first.</summary>
    public static AgentBlockRow Within(long seq, int index, string text, params TextContainer[] within) =>
        new(seq, index, new TextBlock(within[^1] == TextContainer.ListItem ? TextBlockKind.ListItem : TextBlockKind.Paragraph, [new TextSpan(text)], Marker: within[^1] == TextContainer.ListItem ? "•" : null) { Within = within });

    public static AgentBlockRow Item(long seq, int index, string text, string marker = "•", int depth = 1, bool? done = null) =>
        new(seq, index, new TextBlock(TextBlockKind.ListItem, [new TextSpan(text)], Marker: marker) { Within = [.. Enumerable.Repeat(TextContainer.ListItem, depth)], IsDone = done });

    public static AgentBlockRow Table(long seq, params string[][] cells) => new(seq, 0, new TextBlock(TextBlockKind.Table, [new TextSpan("source")])
    {
        Table = new TextTable([.. cells[0].Select(_ => ColumnAlignment.None)], Cells(cells[0]), [.. cells[1..].Select(Cells)]),
    });

    public static ToolCallItem Command(long seq, string line, ToolCallStatus status = ToolCallStatus.Succeeded, string? tail = null) => new(seq, "Bash", ToolKind.Command, line, status, tail);

    public static ToolCallRow Call(long seq, string line, ToolCallStatus status = ToolCallStatus.Succeeded, string? tail = null) => new(Command(seq, line, status, tail), GroupPosition.Only);

    /// <summary>A call opened, with its kept output.</summary>
    public static ToolCallRow Opened(long seq, string line, params string[] output)
    {
        ToolCallRow row = new(Command(seq, line), GroupPosition.Only, (_, show) => show(new OpenedOutput([.. output.Select(text => new OutputLine(text))])));
        row.ToggleCommand.Execute(null);
        return row;
    }

    public static SelectionEnd At(TranscriptRow row, int letter, int part = 0) => new(row, new TextPlace(part, letter));

    public static SelectionEnd StartOf(TranscriptRow row) => new(row, TextPlace.Start);

    public static SelectionEnd EndOf(TranscriptRow row) => new(row, TextPlace.End);

    /// <summary>What a copy of the selection is; null when nothing is copied.</summary>
    public async Task<string?> CopyAsync(bool isMoreThanShown = false)
    {
        int before = Copied.Count;
        await Selection.CopyAsync(isMoreThanShown);
        return Copied.Count > before ? Copied[^1] : null;
    }

    /// <summary>The letters a row's part is told are selected.</summary>
    public static TextPart? Drawn(TranscriptRow row, int part = 0) => row.Selected?.In(part, row.TextAt(Width)!.Find(part)!.Text.Length);

    public void Dispose() => Selection.Dispose();

    private static IReadOnlyList<TableCell> Cells(string[] texts) => [.. texts.Select(text => new TableCell([new TextSpan(text)]))];
}

/// <summary>Writes down which parts it was given: how Markdown looks is Core's.</summary>
internal sealed class MarkdownDouble : IReplyMarkdown
{
    public string? Write(IReadOnlyList<CopiedPart> parts, int most)
    {
        string made = string.Join('|', parts.Select(part => part switch
        {
            CopiedBlock block => $"{(block.FollowsTheLast ? "+" : string.Empty)}block:{block.Block.Kind}:{string.Concat(block.Block.Spans.Select(span => span.Text))}",
            Contracts.Threads.CopiedText text => "text:" + text.Text,
            CopiedLines lines => "lines:" + lines.Text,
            _ => throw new ArgumentOutOfRangeException(nameof(parts)),
        }));
        return made.Length > most ? null : made;
    }
}
