using System.Text;
using Saffron.Contracts.Threads;

namespace Saffron.Core.Text;

/// <summary>
/// Turns one closed block's source into what the view draws (feature brief 0001, section 6.5). A fixed subset:
/// three inline styles (code, strong, emphasis), heading levels, list markers and fenced code. Anything else
/// stays as its source text. Core carries no package, so this is not a full Markdown parser (decision A-6).
/// </summary>
public static class BlockParser
{
    public const string Bullet = "•";

    private const int FenceLength = 3;

    /// <summary>The blocks of a whole message: what a finished message is stored and shown as.</summary>
    public static IReadOnlyList<TextBlock> ParseMessage(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        BlockSplitter splitter = new();
        List<SplitEvent> events = [];
        splitter.Append(text, events);
        splitter.Complete(events);
        List<TextBlock> blocks = [];
        foreach (SplitEvent split in events)
        {
            if (split.Kind == SplitEventKind.Closed)
            {
                blocks.Add(Parse(split.BlockKind, split.Text));
            }
        }

        return blocks;
    }

    /// <summary>The tail block of a message that is still streaming: plain source text, not parsed.</summary>
    public static TextBlock Tail(TextBlockKind kind, string source) => new(kind, [new TextSpan(source)], IsClosed: false);

    public static TextBlock Parse(TextBlockKind kind, string source)
    {
        ArgumentNullException.ThrowIfNull(source);
        return kind switch
        {
            TextBlockKind.Heading => Heading(source),
            TextBlockKind.ListItem => ListItem(source),
            TextBlockKind.Code => Code(source),
            _ => new TextBlock(TextBlockKind.Paragraph, Inline(source)),
        };
    }

    private static TextBlock Heading(string source)
    {
        string trimmed = source.TrimStart(' ', '\t');
        int level = 0;
        while (level < trimmed.Length && trimmed[level] == '#')
        {
            level++;
        }

        return new TextBlock(TextBlockKind.Heading, Inline(trimmed[level..].Trim()), Level: level);
    }

    private static TextBlock ListItem(string source)
    {
        string trimmed = source.TrimStart(' ', '\t');
        int markerLength = 1;
        while (markerLength < trimmed.Length && trimmed[markerLength] != ' ')
        {
            markerLength++;
        }

        string marker = char.IsAsciiDigit(trimmed[0]) ? trimmed[..markerLength] : Bullet;
        string content = markerLength < trimmed.Length ? trimmed[(markerLength + 1)..] : string.Empty;
        return new TextBlock(TextBlockKind.ListItem, Inline(content), Marker: marker);
    }

    /// <summary>The code between the fences as one span. The word after the opening fence, if any, is the marker.</summary>
    private static TextBlock Code(string source)
    {
        string[] lines = source.Split('\n');
        string info = lines[0].TrimStart(' ', '\t').TrimStart('`').Trim();
        int last = lines.Length - 1;
        bool closed = last > 0 && IsClosingFence(lines[last]);
        string code = string.Join('\n', lines[1..(closed ? last : lines.Length)]);
        return new TextBlock(TextBlockKind.Code, [new TextSpan(code)], Marker: info.Length == 0 ? null : info);
    }

    private static bool IsClosingFence(string line)
    {
        string trimmed = line.Trim();
        return trimmed.Length >= FenceLength && trimmed.AsSpan().IndexOfAnyExcept('`') < 0;
    }

    private static List<TextSpan> Inline(string text)
    {
        List<TextSpan> spans = [];
        Inline(text.AsSpan(), SpanStyle.None, spans);
        return spans;
    }

    private static void Inline(ReadOnlySpan<char> text, SpanStyle style, List<TextSpan> spans)
    {
        StringBuilder plain = new();
        int position = 0;
        while (position < text.Length)
        {
            char c = text[position];
            int consumed = c switch
            {
                '`' => TryCode(text, position, style, plain, spans),
                '*' => TryStarred(text, position, style, plain, spans),
                _ => 0,
            };

            if (consumed == 0)
            {
                plain.Append(c);
                consumed = 1;
            }

            position += consumed;
        }

        Flush(plain, style, spans);
    }

    /// <summary>A code span: a run of backticks, then the next run of the same length. Returns what it used, or 0.</summary>
    private static int TryCode(ReadOnlySpan<char> text, int start, SpanStyle style, StringBuilder plain, List<TextSpan> spans)
    {
        int ticks = Run(text, start, '`');
        int search = start + ticks;
        while (search < text.Length)
        {
            int next = text[search..].IndexOf('`');
            if (next < 0)
            {
                break;
            }

            int closeStart = search + next;
            int closeTicks = Run(text, closeStart, '`');
            if (closeTicks == ticks)
            {
                Flush(plain, style, spans);
                spans.Add(new TextSpan(text[(start + ticks)..closeStart].ToString(), style | SpanStyle.Code));
                return closeStart + ticks - start;
            }

            search = closeStart + closeTicks;
        }

        plain.Append('`', ticks);
        return ticks;
    }

    /// <summary>Strong (two stars) or emphasis (one), when a closing marker exists. Returns what it used, or 0.</summary>
    private static int TryStarred(ReadOnlySpan<char> text, int start, SpanStyle style, StringBuilder plain, List<TextSpan> spans)
    {
        bool strong = start + 1 < text.Length && text[start + 1] == '*';
        int markerLength = strong ? 2 : 1;
        int contentStart = start + markerLength;
        if (contentStart >= text.Length || char.IsWhiteSpace(text[contentStart]))
        {
            return 0;
        }

        int close = strong ? FindStrongClose(text, contentStart) : FindEmphasisClose(text, contentStart);
        if (close <= contentStart)
        {
            return 0;
        }

        Flush(plain, style, spans);
        Inline(text[contentStart..close], style | (strong ? SpanStyle.Strong : SpanStyle.Emphasis), spans);
        return close + markerLength - start;
    }

    private static int FindStrongClose(ReadOnlySpan<char> text, int from)
    {
        int search = from;
        while (search < text.Length)
        {
            int next = text[search..].IndexOf("**");
            if (next < 0)
            {
                return -1;
            }

            int close = search + next;

            // Three stars close an emphasis inside the strong: the last two are the strong's.
            if (close + 2 < text.Length && text[close + 2] == '*')
            {
                close++;
            }

            if (close > from && !char.IsWhiteSpace(text[close - 1]))
            {
                return close;
            }

            search = close + 1;
        }

        return -1;
    }

    private static int FindEmphasisClose(ReadOnlySpan<char> text, int from)
    {
        for (int position = from + 1; position < text.Length; position++)
        {
            if (text[position] != '*')
            {
                continue;
            }

            bool partOfStrong = (position + 1 < text.Length && text[position + 1] == '*') || text[position - 1] == '*';
            if (!partOfStrong && !char.IsWhiteSpace(text[position - 1]))
            {
                return position;
            }
        }

        return -1;
    }

    private static int Run(ReadOnlySpan<char> text, int start, char c)
    {
        int count = 0;
        while (start + count < text.Length && text[start + count] == c)
        {
            count++;
        }

        return count;
    }

    private static void Flush(StringBuilder plain, SpanStyle style, List<TextSpan> spans)
    {
        if (plain.Length == 0)
        {
            return;
        }

        spans.Add(new TextSpan(plain.ToString(), style));
        plain.Clear();
    }
}
