using Saffron.Contracts.Threads;

namespace Saffron.Core.Text;

/// <summary>
/// A Markdown file as a reply's blocks (feature 0050, AC-11 to AC-12): the replies' parser, which leaves nothing out, and what is only a file's: front matter, which is its
/// text. Runs off the UI thread.
/// </summary>
internal static class FormattedFile
{
    private const string FrontMatter = "---";

    /// <param name="text">The file as the view shows it: line feeds, and U+FFFD for what nobody sees.</param>
    public static (IReadOnlyList<TextBlock> Blocks, FileNotFormatted? NotFormatted) Read(string text) => Read(text, static () => new BlockSplitter());

    internal static (IReadOnlyList<TextBlock> Blocks, FileNotFormatted? NotFormatted) Read(string text, Func<IBlockSplitter> newSplitter)
    {
        // Before anything is parsed: what is too large to draw isn't read for it either.
        foreach (ReadOnlySpan<char> line in text.AsSpan().EnumerateLines())
        {
            if (line.Length > FileViewText.MostLineCharacters)
            {
                return ([], FileNotFormatted.LongLine);
            }
        }

        int front = FrontMatterOf(text);
        bool failed = false;
        IReadOnlyList<TextBlock> read = BlockParser.ParseMessage(text[front..], newSplitter, _ => failed = true);
        if (failed)
        {
            return ([], FileNotFormatted.NotRead);
        }

        List<TextBlock> blocks = front == 0 ? [.. read] : [new TextBlock(TextBlockKind.Code, [new TextSpan(text[..front].TrimEnd('\n'))]), .. read];
        return blocks.Count > BlockSplitter.MostBlocks ? ([], FileNotFormatted.TooManyBlocks)
            : blocks.Exists(static block => LengthOf(block) > FileViewText.MostBlockCharacters) ? ([], FileNotFormatted.LargeBlock)
            : (blocks, null);
    }

    /// <summary>How long the front matter is that <paramref name="text"/> begins with, its two lines of dashes and the line end after them included; 0 without any.</summary>
    private static int FrontMatterOf(string text)
    {
        if (!text.StartsWith(FrontMatter + "\n", StringComparison.Ordinal))
        {
            return 0;
        }

        int end = text.IndexOf("\n" + FrontMatter, FrontMatter.Length, StringComparison.Ordinal);
        int after = end < 0 ? 0 : end + 1 + FrontMatter.Length;
        return end < 0 ? 0 : after == text.Length ? after : text[after] == '\n' ? after + 1 : 0;
    }

    private static int LengthOf(TextBlock block) => block.Table is { } table
        ? table.Rows.Prepend(table.Header).Sum(static row => row.Sum(static cell => cell.Spans.Sum(static span => span.Text.Length)))
        : block.Spans.Sum(static span => span.Text.Length);
}
