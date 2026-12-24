using Saffron.Contracts.Threads;

namespace Saffron.Core.Text;

/// <summary>
/// Turns a reply into what the view draws (feature 0041; feature brief 0001, section 6.5): the blocks
/// <see cref="BlockSplitter"/> cut, with their styles, links and cells. Anything it doesn't know stays as its source text.
/// Core carries no package (decision A-6, ADR 0084).
/// </summary>
public static class BlockParser
{
    /// <summary>The blocks of a whole message: what a finished message is stored and shown as.</summary>
    public static IReadOnlyList<TextBlock> ParseMessage(string text) => ParseMessage(text, static () => new BlockSplitter());

    /// <param name="failed">Told what was thrown when the message, or a block of it, is shown as its source for that.</param>
    internal static IReadOnlyList<TextBlock> ParseMessage(string text, Func<IBlockSplitter> newSplitter, Action<Exception>? failed = null)
    {
        ArgumentNullException.ThrowIfNull(text);
        try
        {
            return Split(text, newSplitter(), failed);
        }
        catch (Exception failure)
        {
            failed?.Invoke(failure);
            return [new TextBlock(TextBlockKind.Paragraph, [new TextSpan(Source(text))])];
        }
    }

    /// <summary>A message's text as it is shown when it can't be cut into blocks, by the rules the blocks' own text follows (AC-3a).</summary>
    internal static string Source(string text) => HiddenCharacters.ReplaceInProse(text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n'));

    private static List<TextBlock> Split(string text, IBlockSplitter splitter, Action<Exception>? failed)
    {
        List<SplitEvent> events = [];
        splitter.Append(text, events);
        splitter.Complete(events);
        List<TextBlock> blocks = [];
        foreach (SplitEvent split in events)
        {
            if (split.Block is { } block)
            {
                blocks.Add(Parse(block, failed));
            }
        }

        return blocks;
    }

    /// <summary>The tail block of a message that is still streaming: plain source text, not parsed.</summary>
    public static TextBlock Tail(TextBlockKind kind, string source) => new(kind, [new TextSpan(source)], IsClosed: false);

    /// <summary>What a closed block is drawn as. It never throws: a stored reply that can't be read must not break its thread each time it is opened (AC-4).</summary>
    public static TextBlock Parse(SplitBlock block) => Parse(block, failed: null);

    internal static TextBlock Parse(SplitBlock block, Action<Exception>? failed) => ParseOrSource(block, static each => Read(each, new StepCount()), failed);

    internal static TextBlock Parse(SplitBlock block, StepCount steps) => ParseOrSource(block, each => Read(each, steps));

    internal static TextBlock ParseOrSource(SplitBlock block, Func<SplitBlock, TextBlock> read, Action<Exception>? failed = null)
    {
        ArgumentNullException.ThrowIfNull(block);
        try
        {
            return read(block);
        }
        catch (Exception failure)
        {
            // Whatever went wrong, the text is what matters.
            failed?.Invoke(failure);
            return AsSource(block);
        }
    }

    private static TextBlock Read(SplitBlock block, StepCount steps) => block.Kind switch
    {
        _ when block.IsSource => AsSource(block),
        TextBlockKind.Code => New(block, [new TextSpan(HiddenCharacters.Replace(block.Content, keepLineBreaksAndTabs: true))]),
        TextBlockKind.Rule => AsSource(block),
        TextBlockKind.Table => Table(block, steps),
        TextBlockKind.ListItem => ListItem(block, steps),
        TextBlockKind.Heading => Inline(block, WithoutClosingHashes(block.Content), steps),
        _ => Inline(block, block.Content, steps),
    };

    private static TextBlock New(SplitBlock block, IReadOnlyList<TextSpan> spans) =>
        new(block.Kind, spans, block.Level, block.Marker is null ? null : HiddenCharacters.Replace(block.Marker)) { Within = block.Within };

    /// <summary>The block's text as it was written. A table is code then, so that its columns stay in line (AC-7).</summary>
    private static TextBlock AsSource(SplitBlock block)
    {
        TextBlock source = New(block, [new TextSpan(HiddenCharacters.ReplaceInProse(block.Content))]);
        return block.Kind == TextBlockKind.Table ? source with { Kind = TextBlockKind.Code } : source;
    }

    private static TextBlock Inline(SplitBlock block, string text, StepCount steps) =>
        InlineParser.Parse(text, new InlineBudget(), steps) is { } spans ? New(block, spans) : AsSource(block);

    private static TextBlock ListItem(SplitBlock block, StepCount steps)
    {
        string text = block.Content;
        bool isTask = text.Length > 3 && text[0] == '[' && text[1] is ' ' or 'x' or 'X' && text[2] == ']' && text[3] is ' ' or '\t' or '\n';
        return !isTask ? Inline(block, text, steps)
            : InlineParser.Parse(text[4..], new InlineBudget(), steps) is { } spans ? New(block, spans) with { IsDone = text[1] != ' ' } : AsSource(block);
    }

    private static TextBlock Table(SplitBlock block, StepCount steps)
    {
        TextBlock source = AsSource(block);
        return TableParser.Parse(block.Content, steps) is { } table ? source with { Kind = TextBlockKind.Table, Table = table } : source;
    }

    /// <summary><c>## Title ##</c>: the hashes at the end are a marker too, when a space is before them.</summary>
    private static string WithoutClosingHashes(string text)
    {
        string trimmed = text.TrimEnd(' ', '\t');
        string bare = trimmed.TrimEnd('#');
        return bare.Length == 0 || (bare.Length < trimmed.Length && bare[^1] is ' ' or '\t') ? bare : trimmed;
    }
}
