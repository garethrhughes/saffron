using Saffron.Contracts.Threads;
using Saffron.UI.Controls;
using Saffron.UI.Threads;

namespace Saffron.UI.Selecting;

/// <summary>
/// What the menu of a thread's text copies when nothing is selected (feature 0048, part 2): each by its item, looked up as it is asked for, so that one that has gone or is
/// another text now copies nothing and says so (AC-4f). All of it goes through <see cref="ThreadSelection"/>'s one path. UI thread only.
/// </summary>
/// <param name="readOutput">Reads and lays out a finished command's kept output, off the UI thread.</param>
internal sealed class ThreadCopies(VirtualRows<TranscriptRow> rows, ThreadSelection selection, IReplyMarkdown? markdown, Func<long, Task<OpenedOutput>> readOutput)
{
    private static readonly Task<ThreadCopy> Changed = Task.FromResult(new ThreadCopy(string.Empty, SelectionSentences.HasChanged));

    public IReplyMarkdown? Markdown => markdown;

    /// <summary>Nothing is there any more of what the menu was opened on.</summary>
    public Task SayChangedAsync() => selection.CopyAsync(static () => Changed);

    /// <summary>The command as it was approved: whole, with codes for hidden characters, and only of one that began (AC-4a).</summary>
    /// <param name="command">What the menu was opened on.</param>
    public Task CommandAsync(long call, string command) => selection.CopyAsync(() =>
    {
        if (Call(call) is not { Run: { CanBeCopied: true } run } row || run.Text != command)
        {
            return Changed;
        }

        string text = command.TrimEnd('\n');
        int lines = text.AsSpan().Count('\n') + 1;
        string notice = lines > 1 ? SelectionSentences.CopiedMoreThanTheRow(lines)
            : text != CallTexts.TargetOf(row, selection.Width) ? SelectionSentences.CopiedWholeCommand
            : string.Empty;
        return Task.FromResult(new ThreadCopy(text, run.HoldsCodes ? Join(notice, SelectionSentences.HoldsCodes) : notice));
    });

    /// <summary>What the opened row shows of the output, or would: that of a running command as it is now (AC-4g). It opens nothing.</summary>
    /// <param name="isAllShown">Whether every line of it can be read on the screen.</param>
    public Task OutputAsync(long call, Func<ToolCallRow, bool> isAllShown) => selection.CopyAsync(() =>
    {
        if (Call(call) is not { CanOpen: true } row)
        {
            return Changed;
        }

        bool isShown = row.ShowsLines && isAllShown(row);
        OpenedOutput? now = row.OutputNow;
        return Task.Run(async () => Joined(now ?? await readOutput(call).ConfigureAwait(false), isShown));
    });

    private ThreadCopy Joined(OpenedOutput output, bool isShown)
    {
        if (output.Lines.All(static line => line.IsNote))
        {
            return new ThreadCopy(string.Empty, SelectionSentences.NothingCopied(WhyNone(output)));
        }

        // Added up first: it is joined only when it may be copied.
        if (output.Lines.Sum(static line => line.Text.Length + 1L) > selection.MostCharacters)
        {
            return new ThreadCopy(string.Empty, SelectionSentences.TooLarge);
        }

        string notice = isShown ? string.Empty : SelectionSentences.CopiedMoreThanShown(output.Lines.Length);
        return new ThreadCopy(string.Join('\n', output.Lines.Select(static line => line.Text)), output.IsCut ? Join(notice, SelectionSentences.OutputWasCut) : notice);
    }

    // Never a line's own text: a note can be one that isn't fixed (AC-8c).
    private static string WhyNone(OpenedOutput output) =>
        new[] { RunSentences.NoOutputKept, RunSentences.NoOutputYet }.FirstOrDefault(why => output.Lines.Any(line => line.Text == why)) ?? RunSentences.NoOutput;

    /// <summary>All the blocks of a reply there are now, a message, or a call as its row draws it.</summary>
    public Task ItemAsync(long item, bool asMarkdown, Func<IReadOnlyList<TranscriptRow>, bool> isAllShown)
    {
        List<TranscriptRow> own = RowsOf(item);
        return own.Count == 0 ? SayChangedAsync() : selection.CopyRowsAsync(own, !isAllShown(own), asMarkdown ? markdown : null);
    }

    private List<TranscriptRow> RowsOf(long item)
    {
        List<TranscriptRow> own = [];
        for (int index = rows.Count - 1; index >= 0 && (rows[index].Seq >= item || own.Count == 0); index--)
        {
            if (rows[index].Seq == item && rows[index].HasText)
            {
                own.Add(rows[index]);
            }
        }

        own.Reverse();
        return own;
    }

    private ToolCallRow? Call(long seq) => rows.LastIndexOf(row => row is ToolCallRow && row.Seq == seq) is >= 0 and int index ? (ToolCallRow)rows[index] : null;

    private static string Join(string one, string other) => one.Length == 0 ? other : $"{one} {other}";
}
