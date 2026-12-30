using System.Buffers;
using System.Text;
using Saffron.Contracts.Threads;

namespace Saffron.Core.Text;

/// <summary>
/// <see cref="IReplyMarkdown"/>. Each block is written, read again with Saffron's own parser, and kept only when the same text is drawn and the same links are there; one
/// that can't be written so loses its styles, then its links, and is a code block at last (feature 0048, AC-4c.5). Keeps nothing.
/// </summary>
public sealed class MarkdownWriter : IReplyMarkdown
{
    private const string Quote = "> ";
    private const string Bullet = "- ";
    private const string Rule = "---";
    private const int LeastFence = 3;

    /// <summary>No address that Saffron opens, but others make a link of it.</summary>
    private const string Ftp = "ftp://";

    /// <summary>What a language is made of (AC-4c.4).</summary>
    private static readonly SearchValues<char> LanguageLetters = SearchValues.Create("ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789+-#._");

    /// <summary>A line of these alone may be a rule, the line under a title, or the one under a table's header.</summary>
    private static readonly SearchValues<char> RuleLetters = SearchValues.Create("-=:| \t");

    /// <summary>What a block is in, as it is written: a quote's sign, an item's room, or nothing for an item that isn't in the copy.</summary>
    private readonly record struct Container(TextContainer Kind, string Prefix);

    /// <param name="First">Before its first line: an item's mark.</param>
    /// <param name="IsCode">Its lines are as they are, blank ones too.</param>
    private readonly record struct Written(string First, string Text, bool IsCode);

    public string? Write(IReadOnlyList<CopiedPart> parts, int most)
    {
        ArgumentNullException.ThrowIfNull(parts);
        StringBuilder copy = new();
        List<Container> containers = [];
        CopiedBlock? last = null;
        foreach (CopiedPart part in parts)
        {
            if (part is CopiedBlock { Block.IsClosed: true } whole)
            {
                last = Add(copy, containers, whole, whole.FollowsTheLast ? last : null) ?? last;
            }
            else
            {
                (containers, last) = ([], null);
                Written text = part switch
                {
                    CopiedBlock { Block.Spans: var spans } => Plain(string.Concat(spans.Select(span => span.Text))),
                    CopiedText plain => Plain(plain.Text),
                    CopiedLines lines => Code(lines.Text, language: null),
                    _ => throw new ArgumentOutOfRangeException(nameof(parts)),
                };
                if (text.Text.Length > 0)
                {
                    copy.Append(copy.Length > 0 ? "\n\n" : string.Empty);
                    AddLines(copy, text, string.Empty, string.Empty);
                }
            }

            if (copy.Length > most)
            {
                return null;
            }
        }

        return copy.ToString();
    }

    /// <summary>Adds a block; null when there is nothing in it.</summary>
    private static CopiedBlock? Add(StringBuilder copy, List<Container> containers, CopiedBlock added, CopiedBlock? last)
    {
        TextBlock block = added.Block;
        bool isItem = block.Kind == TextBlockKind.ListItem;
        Written written = Of(block);
        if (written.Text.Length == 0 && !isItem)
        {
            return null;
        }

        if (last is null)
        {
            containers.Clear();
        }

        int outer = block.Within.Count - (isItem ? 1 : 0);
        int shared = 0;
        while (shared < outer && shared < containers.Count && containers[shared].Kind == block.Within[shared])
        {
            shared++;
        }

        if (copy.Length > 0)
        {
            copy.Append('\n');
            if (last is not { Block.Kind: TextBlockKind.ListItem } item || !CanFollow(item.Block, block, written))
            {
                copy.Append(ThroughLastQuote(containers[..shared]).TrimEnd(' ')).Append('\n');
            }
        }

        containers.RemoveRange(shared, containers.Count - shared);
        for (int index = shared; index < outer; index++)
        {
            containers.Add(new Container(block.Within[index], block.Within[index] == TextContainer.Quote ? Quote : string.Empty));
        }

        string before = Prefix(containers);
        if (isItem)
        {
            containers.Add(new Container(TextContainer.ListItem, new string(' ', MarkOf(block).Length)));
        }

        AddLines(copy, written with { First = before + written.First }, Prefix(containers), ThroughLastQuote(containers));
        return added;
    }

    /// <summary>What comes straight after an item: another, unless it is one inside it that an open line of text would take for its own; and what begins an empty one, but for text, which would be its own.</summary>
    private static bool CanFollow(TextBlock item, TextBlock next, Written written) => ReplyWords(item).Length == 0
        ? next.Kind != TextBlockKind.Paragraph && next.Within.Count >= item.Within.Count
        : next.Kind == TextBlockKind.ListItem && (next.Within.Count <= item.Within.Count || (written.Text.Length > 0 && (written.First == Bullet || written.First == "1. ")));

    private static string ReplyWords(TextBlock item) => string.Concat(item.Spans.Select(span => span.Text)) + (item.IsDone is null ? string.Empty : "x");

    private static string Prefix(List<Container> containers) => string.Concat(containers.Select(container => container.Prefix));

    private static string ThroughLastQuote(List<Container> containers) => Prefix(containers[..(containers.FindLastIndex(container => container.Kind == TextContainer.Quote) + 1)]);

    private static void AddLines(StringBuilder copy, Written written, string prefix, string blankPrefix)
    {
        bool isFirst = true;
        foreach (string line in written.Text.Split('\n'))
        {
            bool isBlank = line.AsSpan().Trim(" \t").IsEmpty;
            string before = isFirst ? written.First : isBlank ? blankPrefix : prefix;
            before = isFirst && written.IsCode ? prefix : before;
            copy.Append(isFirst ? string.Empty : "\n").Append(line.Length == 0 && !isFirst ? before.TrimEnd(' ') : before).Append(line);
            isFirst = false;
        }
    }

    // --- one block, without what it is in

    private static Written Of(TextBlock block)
    {
        switch (block.Kind)
        {
            case TextBlockKind.Rule:
                return new Written(string.Empty, Rule, IsCode: false);
            case TextBlockKind.Code:
                return Code(TextOf(block.Spans), block.Marker);
            case TextBlockKind.Table when block.Table is { } table:
                return Table(block, table);
            case TextBlockKind.ListItem:
                string mark = MarkOf(block);
                string box = block.IsDone is { } done ? done ? "[x] " : "[ ] " : string.Empty;
                return Checked(block, text => new Written(mark, box + text, IsCode: false)) ?? new Written(mark, box + Inline(Bare(block.Spans), Form.Words), IsCode: false);
            case TextBlockKind.Heading when string.IsNullOrWhiteSpace(TextOf(block.Spans)):
                // Hashes alone would be words.
                return default(Written) with { First = string.Empty, Text = string.Empty };
            case TextBlockKind.Heading:
                return Checked(block, text => new Written(string.Empty, $"{new string('#', block.Level)} {WithLastHash(text)}", IsCode: false)) ?? Plain(TextOf(block.Spans));
            default:
                return Checked(block, text => new Written(string.Empty, text, IsCode: false)) ?? Plain(TextOf(block.Spans));
        }
    }

    private static string MarkOf(TextBlock item) => item.Marker is { Length: > 0 } marker && char.IsAsciiDigit(marker[0]) ? marker + " " : Bullet;

    private static string TextOf(IReadOnlyList<TextSpan> spans) => string.Concat(spans.Select(span => span.Text));

    /// <summary>The first of the forms that draws the same text with the same links, and the same styles where that can be; null for none.</summary>
    private static Written? Checked(TextBlock block, Func<string, Written> make)
    {
        if (block.Spans.Count == 0)
        {
            return make(string.Empty);
        }

        Written? near = null;
        foreach (Form form in (ReadOnlySpan<Form>)[Form.Stars, Form.Underscores, Form.Links])
        {
            Written written = make(Inline(block.Spans, form));
            if (Read(written) is not [{ } read] || read.Kind != block.Kind || read.IsDone != block.IsDone || read.Level != block.Level || !IsSame(block.Spans, read.Spans, withStyles: false))
            {
                continue;
            }

            if (IsSame(block.Spans, read.Spans, withStyles: true))
            {
                return written;
            }

            near ??= written;
        }

        return near;
    }

    private static IReadOnlyList<TextBlock> Read(Written written)
    {
        StringBuilder alone = new();
        AddLines(alone, written, new string(' ', written.First.Length), string.Empty);
        return BlockParser.ParseMessage(alone.ToString());
    }

    /// <summary>The same letters in the same links, but for white space.</summary>
    private static bool IsSame(IReadOnlyList<TextSpan> one, IReadOnlyList<TextSpan> other, bool withStyles)
    {
        return Letters(one).SequenceEqual(Letters(other));

        IEnumerable<(char, SpanStyle, string?, string?)> Letters(IReadOnlyList<TextSpan> spans) => spans.SelectMany(span => span.Text.Where(letter => !char.IsWhiteSpace(letter))
            .Select(letter => (letter, withStyles ? MarkedStyles(span.Style) : SpanStyle.None, span.Link?.Address, span.Link?.Title)));
    }

    /// <summary>The styles that Markdown has marks for: that Core's own words are drawn quieter, and an address among them in Geist Mono, isn't one of them.</summary>
    private static SpanStyle MarkedStyles(SpanStyle style) => style.HasFlag(SpanStyle.Quiet) ? style & ~(SpanStyle.Quiet | SpanStyle.Code) : style;

    /// <summary>Hashes at the end of a heading would be marks.</summary>
    private static string WithLastHash(string text)
    {
        if (!text.EndsWith('#'))
        {
            return text;
        }

        int backslashes = text.Length - 1 - text.AsSpan(..^1).TrimEnd('\\').Length;
        return backslashes % 2 == 1 ? text : text[..^1] + "\\#";
    }

    /// <summary>Words that are drawn as they are: whole lines, with an empty one between paragraphs.</summary>
    private static Written Plain(string text)
    {
        StringBuilder plain = new();
        bool isAfterBlank = false;
        foreach (string whole in text.Split('\n'))
        {
            string line = whole.TrimEnd(' ', '\t');
            if (line.Length == 0)
            {
                isAfterBlank = plain.Length > 0;
                continue;
            }

            plain.Append(plain.Length == 0 ? string.Empty : isAfterBlank ? "\n\n" : "\n");
            AddWords(plain, line, isCell: false, isLineStart: true);
            isAfterBlank = false;
        }

        Written written = new(string.Empty, plain.ToString(), IsCode: false);
        IReadOnlyList<TextBlock> read = Read(written);
        return read.All(block => block.Kind == TextBlockKind.Paragraph) && IsSame([new TextSpan(text)], [.. read.SelectMany(block => block.Spans)], withStyles: true)
            ? written : Code(text, language: null);
    }

    private static Written Code(string text, string? language)
    {
        int longest = 0;
        int run = 0;
        foreach (char letter in text)
        {
            run = letter == '`' ? run + 1 : 0;
            longest = Math.Max(longest, run);
        }

        string fence = new('`', Math.Max(LeastFence, longest + 1));
        string word = language is not null && !language.AsSpan().ContainsAnyExcept(LanguageLetters) ? language : string.Empty;
        return new Written(string.Empty, $"{fence}{word}\n{text}\n{fence}", IsCode: true);
    }

    private static Written Table(TextBlock block, TextTable table)
    {
        foreach (Form form in (ReadOnlySpan<Form>)[Form.Stars, Form.Underscores, Form.Links, Form.Words])
        {
            StringBuilder text = new();
            AddRow(text, table.Header.Select(cell => Inline(cell.Spans, form, isCell: true)));
            AddRow(text.Append('\n'), table.Columns.Select(column => column switch
            {
                ColumnAlignment.Left => ":---",
                ColumnAlignment.Center => ":---:",
                ColumnAlignment.Right => "---:",
                _ => "---",
            }));
            foreach (IReadOnlyList<TableCell> row in table.Rows)
            {
                AddRow(text.Append('\n'), row.Select(cell => Inline(cell.Spans, form, isCell: true)));
            }

            Written written = new(string.Empty, text.ToString(), IsCode: false);
            if (Read(written) is [{ Table: { } read }] && read.Rows.Count == table.Rows.Count && Cells(read).Zip(Cells(table))
                .All(pair => IsSame(form == Form.Words ? Bare(pair.Second.Spans) : pair.Second.Spans, pair.First.Spans, withStyles: form is Form.Stars or Form.Underscores)))
            {
                return written;
            }
        }

        // Its rows with tabs, as in a plain copy.
        return Code(string.Join('\n', table.Rows.Prepend(table.Header).Select(row => string.Join('\t', row.Select(cell => TextOf(cell.Spans))))), language: null);

        static IEnumerable<TableCell> Cells(TextTable table) => table.Rows.Prepend(table.Header).SelectMany(row => row);
    }

    private static void AddRow(StringBuilder text, IEnumerable<string> cells)
    {
        text.Append('|');
        foreach (string cell in cells)
        {
            text.Append(' ').Append(cell).Append(cell.Length > 0 ? " |" : "|");
        }
    }

    // --- the words of a block

    /// <summary>Ways to write the same spans, the nearest first.</summary>
    private enum Form
    {
        Stars,

        /// <summary>Emphasis with underscores, which stands beside strong words where stars don't.</summary>
        Underscores,

        /// <summary>No styles but code.</summary>
        Links,

        /// <summary>The words alone.</summary>
        Words,
    }

    private static IReadOnlyList<TextSpan> Bare(IReadOnlyList<TextSpan> spans) => [new TextSpan(TextOf(spans))];

    private static string Inline(IReadOnlyList<TextSpan> spans, Form form, bool isCell = false)
    {
        StringBuilder text = new();
        AddSpans(text, Merged(form == Form.Words ? Bare(spans) : [.. spans.Select(span => span with { Style = form == Form.Links ? MarkedStyles(span.Style) & SpanStyle.Code : MarkedStyles(span.Style) })]), SpanStyle.None, isInLink: false, form, isCell);
        return text.ToString();
    }

    /// <summary>
    /// Neighbours that nothing would be written between are one: which signs of a text need a backslash is told from what follows them (infosec M-1). Two pieces of code stay
    /// two.
    /// </summary>
    private static TextSpan[] Merged(IReadOnlyList<TextSpan> spans)
    {
        List<TextSpan> merged = [];
        foreach (TextSpan span in spans)
        {
            if (merged.Count > 0 && merged[^1] is var last && last.Style == span.Style && !span.Style.HasFlag(SpanStyle.Code) && last.Link?.Address == span.Link?.Address && last.Link?.Title == span.Link?.Title)
            {
                merged[^1] = last with { Text = last.Text + span.Text };
            }
            else
            {
                merged.Add(span);
            }
        }

        return [.. merged];
    }

    /// <summary>The longest stretch of one style or one link is the outermost: marks that were read stand one in the other.</summary>
    private static void AddSpans(StringBuilder text, ReadOnlySpan<TextSpan> spans, SpanStyle within, bool isInLink, Form form, bool isCell)
    {
        while (!spans.IsEmpty)
        {
            TextSpan first = spans[0];
            int length = 1;
            SpanStyle style = SpanStyle.None;
            foreach (SpanStyle each in (ReadOnlySpan<SpanStyle>)[SpanStyle.Strong, SpanStyle.Emphasis, SpanStyle.Strikethrough])
            {
                int run = within.HasFlag(each) ? 0 : Stretch(spans, span => span.Style.HasFlag(each));
                if (run > (style == SpanStyle.None ? 0 : length))
                {
                    (style, length) = (each, run);
                }
            }

            int link = isInLink || first.Link is null ? 0 : Stretch(spans, span => span.Link is { } other && other.Address == first.Link.Address && other.Title == first.Link.Title);
            if (link > (style == SpanStyle.None ? 0 : length))
            {
                AddLink(text, spans[..link], first.Link!, within, form, isCell);
                length = link;
            }
            else if (style != SpanStyle.None)
            {
                string mark = style == SpanStyle.Strong ? "**" : style == SpanStyle.Strikethrough ? "~~" : form == Form.Underscores ? "_" : "*";
                text.Append(mark);
                AddSpans(text, spans[..length], within | style, isInLink, form, isCell);
                text.Append(mark);
            }
            else if (first.Style.HasFlag(SpanStyle.Code))
            {
                AddCode(text, first.Text, isCell);
            }
            else
            {
                AddWords(text, first.Text, isCell, isLineStart: !isCell && (text.Length == 0 || text[^1] == '\n'));
            }

            spans = spans[length..];
        }
    }

    private static int Stretch(ReadOnlySpan<TextSpan> spans, Func<TextSpan, bool> isIn)
    {
        int length = 0;
        while (length < spans.Length && isIn(spans[length]))
        {
            length++;
        }

        return length;
    }

    /// <summary>The address is the one that Saffron opens. None of its text, address or title can end it early (AC-4c.4).</summary>
    private static void AddLink(StringBuilder text, ReadOnlySpan<TextSpan> spans, TextLink link, SpanStyle within, Form form, bool isCell)
    {
        if (spans.Length == 1 && spans[0].Text == link.Address && (spans[0].Style & ~within) == SpanStyle.None && link.Title is null && link.Address.AsSpan().IndexOfAny('&', '|') < 0)
        {
            text.Append('<').Append(link.Address).Append('>');
            return;
        }

        text.Append('[');
        AddSpans(text, spans, within, isInLink: true, form, isCell);
        text.Append("](");
        AddEscaped(text, link.Address, "\\()<>&", isCell);
        if (link.Title is { } title)
        {
            text.Append(" \"");
            AddEscaped(text, title.Replace('\n', ' '), "\\\"&", isCell);
            text.Append('"');
        }

        text.Append(')');
    }

    private static void AddEscaped(StringBuilder text, string value, string marks, bool isCell)
    {
        for (int at = 0; at < value.Length; at++)
        {
            char letter = value[at];
            bool isMark = letter == '&' ? IsEntity(value, at) : marks.Contains(letter, StringComparison.Ordinal) || (isCell && letter == '|');
            text.Append(isMark ? "\\" : string.Empty).Append(letter);
        }
    }

    private static void AddCode(StringBuilder text, string code, bool isCell)
    {
        int ticks = 1;
        while (HasRunOf(code, ticks))
        {
            ticks++;
        }

        string fence = new('`', ticks);
        string pad = code.StartsWith('`') || code.EndsWith('`') || (code.StartsWith(' ') && code.EndsWith(' ')) ? " " : string.Empty;
        text.Append(fence).Append(pad).Append(isCell ? code.Replace("|", "\\|", StringComparison.Ordinal) : code).Append(pad).Append(fence);
    }

    private static bool HasRunOf(string code, int length)
    {
        for (int at = code.IndexOf('`', StringComparison.Ordinal); at >= 0;)
        {
            int run = BacktickRuns.Run(code, at);
            if (run == length)
            {
                return true;
            }

            int next = code.AsSpan(at + run).IndexOf('`');
            at = next < 0 ? -1 : at + run + next;
        }

        return false;
    }

    /// <summary>Words with a backslash before each sign that would begin a mark, a link, an image, HTML, an entity or an address (AC-4c.1). At the end, where what follows isn't known, a sign is taken to begin one.</summary>
    private static void AddWords(StringBuilder text, string words, bool isCell, bool isLineStart)
    {
        for (int at = 0; at < words.Length; at++)
        {
            if (isLineStart)
            {
                isLineStart = false;
                at = AddLineStart(text, words, at);
                if (at >= words.Length)
                {
                    return;
                }
            }

            char letter = words[at];
            char next = at + 1 < words.Length ? words[at + 1] : '\0';
            if (letter == '\n')
            {
                // A line with nothing but a break would end the block.
                text.Append(isCell ? " " : text.Length > 0 && text[^1] == '\n' ? string.Empty : "\n");
                isLineStart = !isCell;
                continue;
            }

            int scheme = letter is 'h' or 'H' ? LinkAddress.SchemeLength(words, at)
                : letter is 'f' or 'F' && string.Compare(words, at, Ftp, 0, Ftp.Length, StringComparison.OrdinalIgnoreCase) == 0 ? Ftp.Length : 0;
            if (scheme > 0)
            {
                int colon = words.IndexOf(':', at);
                text.Append(words, at, colon - at).Append('\\').Append(words, colon, at + scheme - colon);
                at += scheme - 1;
                continue;
            }

            bool isMark = letter switch
            {
                '\\' or '`' or '*' or '[' or ']' or '~' => true,
                '_' => at == 0 || !char.IsLetterOrDigit(words[at - 1]) || !char.IsLetterOrDigit(next),
                '!' => next is '[' or '\0',
                '<' => next is '\0' or '/' or '!' or '?' || char.IsAsciiLetter(next),
                '&' => next == '\0' || IsEntity(words, at),
                '|' => isCell,
                '.' => IsWww(words, at),
                _ => false,
            };
            text.Append(isMark ? "\\" : string.Empty).Append(letter);
        }
    }

    /// <summary>What a line begins with would make it a heading, an item, a quote, a rule, a table or code. Returns where to go on.</summary>
    private static int AddLineStart(StringBuilder text, string words, int at)
    {
        int end = words.IndexOf('\n', at) is >= 0 and int found ? found : words.Length;
        ReadOnlySpan<char> line = words.AsSpan(at..end);
        if (line.IsEmpty)
        {
            return at;
        }

        if (line[0] is ' ' or '\t')
        {
            // Room at the start is kept as an entity: four of them would make code, and fewer would be lost.
            text.Append("&#32;").Append(line[0] == '\t' ? "   " : string.Empty);
            return at + 1;
        }

        int digits = line.Length - line.TrimStart("0123456789").Length;
        if (digits > 0)
        {
            text.Append(line[..digits]);
            if (digits < line.Length && line[digits] is '.' or ')' && EndsMark(line, digits + 1))
            {
                text.Append('\\').Append(line[digits]);
                digits++;
            }

            return at + digits;
        }

        int hashes = line.Length - line.TrimStart('#').Length;
        bool isMark = line[0] switch
        {
            '>' => true,
            '#' => EndsMark(line, hashes),
            '+' => EndsMark(line, 1),
            '-' or '=' or ':' or '|' => (line[0] == '-' && EndsMark(line, 1)) || !line.ContainsAnyExcept(RuleLetters),
            _ => false,
        };
        if (!isMark)
        {
            return at;
        }

        text.Append('\\').Append(line[0]);
        return at + 1;

        static bool EndsMark(ReadOnlySpan<char> line, int at) => at >= line.Length || line[at] is ' ' or '\t';
    }

    /// <summary><c>&amp;name;</c> and <c>&amp;#1;</c>, also names that Saffron doesn't read and others may.</summary>
    private static bool IsEntity(string text, int at)
    {
        int end = at + 1 < text.Length && text[at + 1] == '#' ? at + 2 : at + 1;
        int first = end;
        while (end < text.Length && char.IsAsciiLetterOrDigit(text[end]))
        {
            end++;
        }

        return end > first && end < text.Length && text[end] == ';';
    }

    /// <summary>The dot of <c>www.</c>, which others make a link of.</summary>
    private static bool IsWww(string text, int at) => at >= 3 && string.Compare(text, at - 3, "www", 0, 3, StringComparison.OrdinalIgnoreCase) == 0 && (at == 3 || !char.IsLetterOrDigit(text[at - 4]));
}
