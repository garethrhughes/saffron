using System.Buffers;
using System.Text;
using System.Text.RegularExpressions;
using Saffron.Contracts.Threads;

namespace Saffron.Core.Text;

public enum SplitEventKind { Opened, Text, Closed }

/// <summary>
/// One thing that happened to the blocks of a message as text arrived. <see cref="SplitEventKind.Opened"/>: a
/// new tail block of <see cref="BlockKind"/>. <see cref="SplitEventKind.Text"/>: source text to append to the
/// tail, hidden characters replaced (feature 0041, AC-3a). <see cref="SplitEventKind.Closed"/>: the tail ended;
/// <see cref="Text"/> is its whole source, <see cref="BlockKind"/> what it turned out to be and <see cref="Block"/> what it holds.
/// </summary>
public readonly record struct SplitEvent(SplitEventKind Kind, int BlockIndex, TextBlockKind BlockKind, string Text, SplitBlock? Block = null)
{
    public override string ToString() => nameof(SplitEvent);
}

/// <summary>A block that has ended, without the markers that made it one.</summary>
/// <param name="Content">Its text: a heading without its hashes, code without its fences, a table's lines, each line without the quote and list marks before it.</param>
/// <param name="Level">A heading's level.</param>
/// <param name="Marker">A list item's bullet or number, or the language after a fence.</param>
/// <param name="IsSource">Its text is shown as it is: it is the lines beyond <see cref="BlockSplitter.MostBlocks"/>.</param>
public sealed record SplitBlock(TextBlockKind Kind, string Content, IReadOnlyList<TextContainer> Within, int Level = 0, string? Marker = null, bool IsSource = false)
{
    public override string ToString() => nameof(SplitBlock);
}

/// <summary>
/// Cuts an agent message into blocks while it streams (feature brief 0001, section 6.5; feature 0041). What a line starts is
/// decided once, at its first character that can't be part of a marker (or at its end), so the same text gives the same blocks
/// however it was cut into deltas, and prose is never held back. Two things are only known later and change the block that is
/// open: a line under a paragraph can make it a heading, and a delimiter row makes the line above it a table's header.
/// Nothing but white space and the marks of quotes is left out of the blocks' source.
/// </summary>
public sealed partial class BlockSplitter : IBlockSplitter
{
    /// <summary>Quotes and list items deeper than this are drawn at this depth (feature 0041, AC-4).</summary>
    public const int MostDepth = 8;

    /// <summary>
    /// A message is cut into this many blocks (feature 0041, AC-7), or one more where the last line that is read opens it. The lines after
    /// that are one plain paragraph, their source: text made to be many blocks would be as many rows.
    /// </summary>
    public const int MostBlocks = 5000;

    public const string Bullet = "•";

    private const int MaxHeadingLevel = 6;
    private const int MaxOrderedDigits = 9;
    private const int FenceLength = 3;
    private const int RuleLength = 3;
    private const int CodeIndent = 4;
    private const int TabWidth = 4;

    /// <summary>A nested block may be indented by two under any list item, as agents often write it, also where GitHub asks for three.</summary>
    private const int LeastItemIndent = 2;

    /// <summary>A line made only of these may still become a rule, an underline, a delimiter row or a fence, so it waits for the next character.</summary>
    private static readonly SearchValues<char> MarkerCharacters = SearchValues.Create(" \t>#-+*_=~`|:.)0123456789");

    /// <param name="Least">The indent from which a line belongs to the item, where its first character allows it.</param>
    /// <param name="Content">The indent of the item's own text.</param>
    private readonly record struct Container(TextContainer Kind, int Least, int Content);

    private readonly StringBuilder _held = new();
    private readonly StringBuilder _source = new();
    private readonly StringBuilder _content = new();
    private readonly StringBuilder _emit = new();
    private readonly List<Container> _containers = [];
    private readonly StepCount _steps;
    private IReadOnlyList<TextContainer>? _within;

    // The open block.
    private bool _open;
    private TextBlockKind _openedKind;
    private TextBlockKind _kind;
    private IReadOnlyList<TextContainer> _blockWithin = [];
    private int _level;
    private string? _marker;
    private int _contentLines;
    private int _contentLineStart;
    private int _sourceLineStart;
    private char _fence;
    private int _fenceLength;
    private int _fenceIndent;
    private int _blankLines;
    private bool _pendingNewline;
    private int _nextIndex;

    /// <summary>Beyond <see cref="MostBlocks"/>: whatever comes is the open paragraph's.</summary>
    private bool _isRest;
    private bool _afterReturn;

    // The line that is being read: held until its start is decided, then walked from the left.
    private bool _atLineStart = true;
    private bool _holdsWholeLine;
    private int _fenceRun;
    private char _lastHeld;
    private int? _lastNotDash;
    private int? _lastNotStar;
    private int? _lastNotUnderscore;
    private string _line = string.Empty;
    private int _at;
    private int _column;
    private int _spare;
    private int _from;
    private int _end;

    public BlockSplitter()
        : this(new StepCount())
    {
    }

    internal BlockSplitter(StepCount steps)
    {
        _steps = steps;
    }

    public void Append(string text, List<SplitEvent> output)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(output);
        _steps.Add(text.Length);
        foreach (char next in text)
        {
            // "\r", "\n" and "\r\n" each end a line once, also where the last is cut between two deltas.
            bool isSecondHalf = _afterReturn && next == '\n';
            _afterReturn = next == '\r';
            if (isSecondHalf)
            {
                continue;
            }

            char c = next == '\r' ? '\n' : next;
            if (!_isRest && _atLineStart && _held.Length == 0 && c != '\n' && _nextIndex >= MostBlocks)
            {
                Prepare(0, output);
                Open(TextBlockKind.Paragraph, output);
                _isRest = true;
            }

            if (_isRest)
            {
                _source.Append(c);
                _emit.Append(c);
            }
            else if (_atLineStart)
            {
                Hold(c, output);
            }
            else if (c == '\n')
            {
                EndLine(output);
            }
            else
            {
                _source.Append(c);
                _content.Append(c);
                _emit.Append(c);
            }
        }

        FlushText(output, isEnd: false);
    }

    /// <summary>The message has ended: whatever is held is decided, and the open block is closed.</summary>
    public void Complete(List<SplitEvent> output)
    {
        ArgumentNullException.ThrowIfNull(output);
        if (!_isRest && _atLineStart && _held.Length > 0)
        {
            StartLine(isWhole: true, output);
        }

        if (_open)
        {
            Close(output);
        }
    }

    private void Hold(char c, List<SplitEvent> output)
    {
        if (c == '\n')
        {
            StartLine(isWhole: true, output);
            return;
        }

        bool repeats = _held.Length > 0 && _fenceRun > 0 && _lastHeld == c;
        _fenceRun = c is '`' or '~' ? (repeats ? _fenceRun + 1 : 1) : 0;
        _lastHeld = c;
        _held.Append(c);

        // Whether three backticks are a fence depends on the rest of their line.
        _holdsWholeLine |= _fenceRun >= FenceLength;
        if (!_holdsWholeLine && !MarkerCharacters.Contains(c))
        {
            StartLine(isWhole: false, output);
        }
    }

    /// <summary>Decides what the held line is. When it is not whole, its last character is one that no marker holds, and the rest of the line is text of the block it opens.</summary>
    private void StartLine(bool isWhole, List<SplitEvent> output)
    {
        _line = _held.ToString();
        _held.Clear();
        _holdsWholeLine = false;
        _fenceRun = 0;
        (_at, _column, _spare, _from) = (0, 0, 0, 0);
        _lastNotDash = _lastNotStar = _lastNotUnderscore = null;
        _end = _line.AsSpan().TrimEnd(" \t").Length;
        _steps.Add(_line.Length);

        if (Read(isWhole, output))
        {
            _atLineStart = false;
            if (isWhole)
            {
                EndLine(output);
            }
        }
    }

    /// <summary>Returns true when the line's text went into a block that is still open.</summary>
    private bool Read(bool isWhole, List<SplitEvent> output)
    {
        int matched = MatchContainers();
        bool isInside = matched == _containers.Count;
        if (_open && _kind == TextBlockKind.Code)
        {
            if (isInside && ContinueCode(isWhole, output) is { } went)
            {
                return went;
            }

            Close(output);
        }

        bool opened = false;
        while (!IsBlank)
        {
            _steps.Add();
            bool continues = _open && _kind is TextBlockKind.Paragraph or TextBlockKind.ListItem && _contentLines > 0;
            int indent = Indent();
            int first = FirstVisible();
            char c = _line[first];
            if (indent >= CodeIndent && !IsInItem(matched))
            {
                if (continues || (_open && _kind == TextBlockKind.Table && isInside))
                {
                    break;
                }

                Prepare(matched, output);
                Open(TextBlockKind.Code, output);
                _fence = '\0';
                Consume(CodeIndent);
                AppendContentLine();
                return true;
            }

            if (c == '>')
            {
                if (matched < MostDepth)
                {
                    Prepare(matched, output);
                    Push(new Container(TextContainer.Quote, 0, 0));
                    matched++;
                    isInside = opened = true;
                }

                SkipIndent();
                Advance(1);
                Consume(1);
                continue;
            }

            if (isWhole && ReadWholeLine(first, c, matched, continues && isInside, output) is { } stays)
            {
                return stays;
            }

            if (c == '#' && HeadingLevel(first) is > 0 and int level)
            {
                Prepare(matched, output);
                Open(TextBlockKind.Heading, output);
                _level = level;
                SkipIndent();
                Advance(level);
                AppendTextLine();
                return true;
            }

            if (!TryItem(indent, first, matched, continues && isInside, output))
            {
                break;
            }

            matched = _containers.Count;
            isInside = opened = true;
        }

        if (IsBlank)
        {
            return EndAtBlank(opened, matched, output);
        }

        bool isText = _open && _kind is TextBlockKind.Paragraph or TextBlockKind.ListItem;
        bool goesOn = _open && (isText && _contentLines > 0 || (isInside && (isText || _kind == TextBlockKind.Table)));
        if (!goesOn)
        {
            Prepare(matched, output);
            Open(TextBlockKind.Paragraph, output);
        }

        AppendTextLine();
        return true;
    }

    /// <summary>A blank line ends the open block and any quote that isn't marked on it. A list item stays open for what follows.</summary>
    private bool EndAtBlank(bool opened, int matched, List<SplitEvent> output)
    {
        if (opened)
        {
            // Only marks on this line: an item with no text yet can get it on the next.
            return _open;
        }

        Prepare(matched, output);
        return false;
    }

    /// <summary>The forms that take their whole line. Null when the line is none of them; else whether a block is still open.</summary>
    private bool? ReadWholeLine(int first, char c, int matched, bool continues, List<SplitEvent> output)
    {
        if (continues && _kind == TextBlockKind.Paragraph && _contentLines == 1 && c is '=' or '-' && IsUnderline(first))
        {
            AppendSourceLine();
            _kind = TextBlockKind.Heading;
            _level = c == '=' ? 1 : 2;
            Close(output);
            return false;
        }

        if (continues && c is '|' or '-' or ':' && TableParser.Delimiter(_line[first.._end], _steps) is { } columns)
        {
            string header = _content.ToString(_contentLineStart, _content.Length - _contentLineStart);
            if (TableParser.IsHeader(header, columns.Count, _steps))
            {
                BecomeTable(header, output);
                return true;
            }
        }

        if (c is '-' or '*' or '_' && IsRule(first))
        {
            Prepare(matched, output);
            Open(TextBlockKind.Rule, output);
            AppendTextLine();
            Close(output);
            return false;
        }

        int run = c is '`' or '~' ? BacktickRuns.Run(_line, first) : 0;
        string words = run >= FenceLength ? _line[(first + run)..].Trim() : string.Empty;
        _steps.Add(run + words.Length);
        if (run < FenceLength || (c == '`' && words.Contains('`', StringComparison.Ordinal)))
        {
            return null;
        }

        int indent = Indent();
        Prepare(matched, output);
        Open(TextBlockKind.Code, output);
        (_fence, _fenceLength, _fenceIndent) = (c, run, indent);
        AppendSourceLine();
        if (LanguageName().IsMatch(words))
        {
            _marker = words;
        }
        else if (words.Length > 0)
        {
            // AC-9a: what is said above the code is drawn as a label, so a reply's own words can't be there. They are the code's first line.
            _content.Append(words);
            _contentLines = 1;
        }

        return true;
    }

    /// <summary>One word of at most 20 characters, as a language is named.</summary>
    [GeneratedRegex(@"^[A-Za-z0-9+#\-._]{1,20}\z", RegexOptions.CultureInvariant)]
    private static partial Regex LanguageName();

    /// <summary>
    /// The delimiter row has come: the paragraph's last line was a table's header (AC-5). A paragraph of that one line becomes
    /// the table; from a longer one the line moves to a block of its own.
    /// </summary>
    private void BecomeTable(string header, List<SplitEvent> output)
    {
        if (_contentLines == 1 && _kind == TextBlockKind.Paragraph)
        {
            _kind = TextBlockKind.Table;
        }
        else
        {
            string source = _source.ToString(_sourceLineStart, _source.Length - _sourceLineStart);
            _steps.Add(source.Length);
            FlushText(output, isEnd: true);
            bool isOnly = _contentLines == 1;
            _source.Length = isOnly ? _sourceLineStart : _sourceLineStart - 1;
            _content.Length = isOnly ? 0 : _contentLineStart - 1;
            Close(output);
            Open(TextBlockKind.Table, output);
            _source.Append(source);
            _emit.Append(source);
            _content.Append(header);
            _contentLines = 1;
            _pendingNewline = true;
        }

        AppendTextLine();
    }

    /// <summary>Inside code only the end of it is looked for. Null when the line isn't code any more; else whether the block is still open.</summary>
    private bool? ContinueCode(bool isWhole, List<SplitEvent> output)
    {
        if (_fence == '\0')
        {
            if (IsBlank)
            {
                _blankLines++;
                return false;
            }

            if (Indent() < CodeIndent)
            {
                return null;
            }

            for (; _blankLines > 0; _blankLines--)
            {
                _source.Append('\n');
                _emit.Append('\n');
                _content.Append('\n');
                _steps.Add();
            }

            Consume(CodeIndent);
            AppendContentLine();
            return true;
        }

        int indent = Indent();
        if (isWhole && !IsBlank && _line[FirstVisible()] == _fence && (indent < CodeIndent || indent <= _fenceIndent))
        {
            int first = FirstVisible();
            int run = BacktickRuns.Run(_line, first);
            _steps.Add(run);
            if (run >= _fenceLength && first + run == _end)
            {
                AppendSourceLine();
                Close(output);
                return false;
            }
        }

        Consume(Math.Min(indent, _fenceIndent));
        AppendContentLine();
        return true;
    }

    /// <summary>Walks past the marks of the quotes and items the line is still in. Returns how many it is in.</summary>
    private int MatchContainers()
    {
        for (int index = 0; index < _containers.Count; index++)
        {
            Container container = _containers[index];
            int indent = Indent();
            if (container.Kind == TextContainer.Quote)
            {
                if (IsBlank || (indent >= CodeIndent && !IsInItem(index)) || _line[FirstVisible()] != '>')
                {
                    return index;
                }

                SkipIndent();
                Advance(1);
                Consume(1);
            }
            else if (!IsBlank)
            {
                // "1. a" and then "  2. b" is the next item, not one inside the first.
                bool isLoose = indent >= container.Least && (_open && _kind == TextBlockKind.Code || !IsOrdered(FirstVisible(), out _, out _));
                if (indent < container.Content && !isLoose)
                {
                    return index;
                }

                Consume(Math.Min(indent, container.Content));
            }
        }

        return _containers.Count;
    }

    /// <summary>Opens a list item when the line starts one here.</summary>
    /// <param name="continues">The line could also go on with a paragraph, which only a bullet with text or the number 1 may interrupt.</param>
    private bool TryItem(int indent, int first, int matched, bool continues, List<SplitEvent> output)
    {
        string marker = Bullet;
        int width = 1;
        if (_line[first] is not ('-' or '*' or '+') && !IsOrdered(first, out marker, out width))
        {
            return false;
        }

        int after = first + width;
        bool isEmpty = after >= _end;
        if (_nextIndex >= MostBlocks || (!isEmpty && _line[after] is not (' ' or '\t')) || (continues && (isEmpty || (marker != Bullet && marker[..^1] != "1"))))
        {
            return false;
        }

        Prepare(matched, output);
        SkipIndent();
        Advance(width);
        int space = Indent();
        int content = indent + width + (isEmpty || space > CodeIndent ? 1 : space);
        Consume(content - indent - width);

        Container item = new(TextContainer.ListItem, indent + LeastItemIndent, content);
        if (_containers.Count == MostDepth)
        {
            Container last = _containers[^1];
            PopTo(MostDepth - 1);
            item = new Container(TextContainer.ListItem, last.Content + item.Least, last.Content + item.Content);
        }

        Push(item);
        Open(TextBlockKind.ListItem, output);
        _marker = marker;
        string source = _line[_from.._at];
        _source.Append(source);
        _emit.Append(source);
        _steps.Add(source.Length);
        _from = _at;
        return true;
    }

    private bool IsOrdered(int first, out string marker, out int width)
    {
        int digits = 0;
        while (first + digits < _end && digits <= MaxOrderedDigits && char.IsAsciiDigit(_line[first + digits]))
        {
            digits++;
        }

        width = digits + 1;
        bool isOrdered = digits is > 0 and <= MaxOrderedDigits && first + digits < _end && _line[first + digits] is '.' or ')'
            && (first + width >= _end || _line[first + width] is ' ' or '\t');
        marker = isOrdered ? _line.Substring(first, width) : string.Empty;
        return isOrdered;
    }

    private int HeadingLevel(int first)
    {
        int hashes = BacktickRuns.Run(_line, first);
        _steps.Add(hashes);
        return hashes <= MaxHeadingLevel && first + hashes < _end && _line[first + hashes] is ' ' or '\t' ? hashes : 0;
    }

    private bool IsUnderline(int first)
    {
        int run = BacktickRuns.Run(_line, first);
        _steps.Add(run);
        return run >= RuleLength && first + run == _end;
    }

    /// <summary>
    /// Three or more of one mark and nothing else but spaces. Asked at each item of a line like <c>- - - x</c>, so where the
    /// line stops being such a run is found once.
    /// </summary>
    private bool IsRule(int first)
    {
        char mark = _line[first];
        int lastOther = mark switch
        {
            '-' => _lastNotDash ??= LastOther(mark),
            '*' => _lastNotStar ??= LastOther(mark),
            _ => _lastNotUnderscore ??= LastOther(mark),
        };
        if (lastOther > first)
        {
            return false;
        }

        int count = 0;
        for (int at = first; at < _end && count < RuleLength; at++)
        {
            count += _line[at] == mark ? 1 : 0;
            _steps.Add();
        }

        return count == RuleLength;
    }

    private int LastOther(char mark)
    {
        _steps.Add(_line.Length);
        return _line.AsSpan().LastIndexOfAnyExcept(mark, ' ', '\t');
    }

    private bool IsBlank => _at >= _end;

    private bool IsInItem(int matched)
    {
        for (int index = 0; index < matched; index++)
        {
            if (_containers[index].Kind == TextContainer.ListItem)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>The columns of white space from here.</summary>
    private int Indent()
    {
        int column = _column;
        int at = _at;
        while (at < _line.Length && _line[at] is ' ' or '\t')
        {
            column += _line[at] == '\t' ? TabWidth - (column % TabWidth) : 1;
            at++;
            _steps.Add();
        }

        return column - _column + _spare;
    }

    private int FirstVisible()
    {
        int at = _at;
        while (at < _line.Length && _line[at] is ' ' or '\t')
        {
            at++;
            _steps.Add();
        }

        return at;
    }

    private void SkipIndent() => Consume(int.MaxValue);

    /// <summary>Walks past at most <paramref name="columns"/> of white space. What a tab has more than that stays as spare columns.</summary>
    private void Consume(int columns)
    {
        int fromSpare = Math.Min(_spare, columns);
        _spare -= fromSpare;
        columns -= fromSpare;
        while (columns > 0 && _at < _line.Length && _line[_at] is ' ' or '\t')
        {
            int width = _line[_at] == '\t' ? TabWidth - (_column % TabWidth) : 1;
            _at++;
            _column += width;
            _spare = Math.Max(0, width - columns);
            columns -= Math.Min(width, columns);
            _steps.Add();
        }
    }

    private void Advance(int characters)
    {
        _at += characters;
        _column += characters;
    }

    private void Push(Container container)
    {
        _containers.Add(container);
        _within = null;
    }

    private void PopTo(int count)
    {
        if (count < _containers.Count)
        {
            _containers.RemoveRange(count, _containers.Count - count);
            _within = null;
        }
    }

    /// <summary>Ends the open block and the containers the line isn't in, before something new opens.</summary>
    private void Prepare(int matched, List<SplitEvent> output)
    {
        if (_open)
        {
            Close(output);
        }

        PopTo(matched);
    }

    private void AppendTextLine()
    {
        SkipIndent();
        AppendContentLine();
    }

    /// <summary>The rest of the line goes to the block: all of it to its source, and from here on to its content.</summary>
    private void AppendContentLine()
    {
        AppendSourceLine();
        if (_contentLines > 0)
        {
            _content.Append('\n');
        }

        _contentLineStart = _content.Length;
        _contentLines++;
        _content.Append(' ', _spare).Append(_line, _at, _line.Length - _at);
        _steps.Add(_line.Length - _at);
    }

    private void AppendSourceLine()
    {
        if (_pendingNewline)
        {
            _source.Append('\n');
            _emit.Append('\n');
            _pendingNewline = false;
        }

        _sourceLineStart = _source.Length;
        _source.Append(_line, _from, _line.Length - _from);
        _emit.Append(_line, _from, _line.Length - _from);
        _steps.Add(_line.Length - _from);
    }

    private void EndLine(List<SplitEvent> output)
    {
        _atLineStart = true;
        if (_kind == TextBlockKind.Heading)
        {
            Close(output);
            return;
        }

        _pendingNewline = true;
    }

    private void Open(TextBlockKind kind, List<SplitEvent> output)
    {
        _open = true;
        _openedKind = _kind = kind;
        _within ??= [.. _containers.Select(container => container.Kind)];
        _blockWithin = _within;
        (_level, _marker, _contentLines, _contentLineStart, _blankLines, _pendingNewline) = (0, null, 0, 0, 0, false);
        output.Add(new SplitEvent(SplitEventKind.Opened, _nextIndex, kind, string.Empty));
        _nextIndex++;
    }

    private void Close(List<SplitEvent> output)
    {
        FlushText(output, isEnd: true);
        _steps.Add(_source.Length + _content.Length);
        string source = _source.ToString();
        SplitBlock block = _isRest ? new SplitBlock(_kind, source.TrimEnd('\n'), [], IsSource: true) : new SplitBlock(_kind, _content.ToString(), _blockWithin, _level, _marker);
        output.Add(new SplitEvent(SplitEventKind.Closed, _nextIndex - 1, _kind, source, block));
        _source.Clear();
        _content.Clear();
        _open = false;
        _pendingNewline = false;
        _atLineStart = true;
    }

    /// <summary>Gives out the text since the last time. Half a character stays until its other half comes.</summary>
    private void FlushText(List<SplitEvent> output, bool isEnd)
    {
        int length = !isEnd && EndsInHalf(_emit) ? _emit.Length - 1 : _emit.Length;
        if (length == 0)
        {
            return;
        }

        output.Add(new SplitEvent(SplitEventKind.Text, _nextIndex - 1, _openedKind, HiddenCharacters.ReplaceInProse(_emit.ToString(0, length))));
        _emit.Remove(0, length);
        _steps.Add(length);
    }

    private static bool EndsInHalf(StringBuilder text) => text.Length > 0 && char.IsHighSurrogate(text[^1]);
}
