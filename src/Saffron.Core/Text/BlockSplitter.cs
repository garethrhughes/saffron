using System.Text;
using Saffron.Contracts.Threads;

namespace Saffron.Core.Text;

public enum SplitEventKind { Opened, Text, Closed }

/// <summary>
/// One thing that happened to the blocks of a message as text arrived. <see cref="SplitEventKind.Opened"/>: a
/// new tail block of <see cref="BlockKind"/>. <see cref="SplitEventKind.Text"/>: source text to append to the
/// tail. <see cref="SplitEventKind.Closed"/>: the tail ended, and <see cref="Text"/> is its whole source.
/// </summary>
public readonly record struct SplitEvent(SplitEventKind Kind, int BlockIndex, TextBlockKind BlockKind, string Text);

/// <summary>
/// Cuts an agent message into blocks while it streams (feature brief 0001, section 6.5): paragraphs, fenced
/// code, ATX headings and list items. A line is held back only until its first characters say which kind it
/// starts, so the same text gives the same blocks however it was cut into deltas. Nothing but white space
/// between blocks is left out of the blocks' source.
/// </summary>
public sealed class BlockSplitter
{
    private const int MaxHeadingLevel = 6;
    private const int MaxOrderedDigits = 9;
    private const int FenceLength = 3;
    private const int IndentedLine = 4;
    private const int ListContinuationIndent = 2;

    private enum LineStart { Undecided, Blank, Fence, Heading, List, Plain, CodeLine, ClosingFence }

    private readonly StringBuilder _held = new();
    private readonly StringBuilder _block = new();
    private readonly StringBuilder _emit = new();
    private bool _open;
    private TextBlockKind _kind;
    private bool _atLineStart = true;
    private bool _pendingNewline;
    private int _nextIndex;

    /// <summary>True while a block is open; <see cref="OpenKind"/> and <see cref="OpenText"/> describe it.</summary>
    public bool HasOpenBlock => _open;

    public TextBlockKind OpenKind => _kind;

    /// <summary>The source text of the open block so far.</summary>
    public string OpenText => _block.ToString();

    /// <summary>The index the open block has, or the next block will have.</summary>
    public int OpenIndex => _open ? _nextIndex - 1 : _nextIndex;

    public void Append(string text, List<SplitEvent> output)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(output);
        foreach (char c in text)
        {
            if (c == '\r')
            {
                continue;
            }

            if (_atLineStart)
            {
                _held.Append(c);
                LineStart decision = Classify(lineComplete: c == '\n');
                if (decision != LineStart.Undecided)
                {
                    ApplyLineStart(decision, output);
                }
            }
            else if (c == '\n')
            {
                EndLine(output);
            }
            else
            {
                AppendToBlock(c);
            }
        }

        FlushText(output);
    }

    /// <summary>The message has ended: whatever is held is decided, and the open block is closed.</summary>
    public void Complete(List<SplitEvent> output)
    {
        ArgumentNullException.ThrowIfNull(output);
        if (_atLineStart && _held.Length > 0)
        {
            ApplyLineStart(Classify(lineComplete: true), output);
        }

        if (_open)
        {
            Close(output);
        }
    }

    private LineStart Classify(bool lineComplete)
    {
        int length = _held.Length;
        if (length > 0 && _held[length - 1] == '\n')
        {
            length--;
        }

        int indent = 0;
        while (indent < length && (_held[indent] == ' ' || _held[indent] == '\t'))
        {
            indent++;
        }

        int rest = length - indent;
        if (_open && _kind == TextBlockKind.Code)
        {
            return ClassifyInCode(indent, length, lineComplete);
        }

        if (rest == 0)
        {
            return lineComplete ? LineStart.Blank : LineStart.Undecided;
        }

        if (indent >= IndentedLine || (_open && _kind == TextBlockKind.ListItem && indent >= ListContinuationIndent))
        {
            return LineStart.Plain;
        }

        char first = _held[indent];
        if (first == '`')
        {
            int ticks = Run(indent, length, '`');
            return ticks >= FenceLength ? LineStart.Fence : UnlessMoreMayCome(ticks == rest, lineComplete);
        }

        if (first == '#')
        {
            int hashes = Run(indent, length, '#');
            if (hashes > MaxHeadingLevel)
            {
                return LineStart.Plain;
            }

            return hashes == rest ? UnlessMoreMayCome(true, lineComplete) : _held[indent + hashes] == ' ' ? LineStart.Heading : LineStart.Plain;
        }

        if (first is '-' or '*' or '+')
        {
            return rest == 1 ? UnlessMoreMayCome(true, lineComplete) : _held[indent + 1] == ' ' ? LineStart.List : LineStart.Plain;
        }

        if (char.IsAsciiDigit(first))
        {
            return ClassifyOrdered(indent, length, lineComplete);
        }

        return LineStart.Plain;
    }

    private LineStart ClassifyOrdered(int indent, int length, bool lineComplete)
    {
        int digits = 0;
        while (indent + digits < length && char.IsAsciiDigit(_held[indent + digits]))
        {
            digits++;
        }

        if (digits > MaxOrderedDigits)
        {
            return LineStart.Plain;
        }

        int after = indent + digits;
        if (after == length)
        {
            return UnlessMoreMayCome(true, lineComplete);
        }

        if (_held[after] is not ('.' or ')'))
        {
            return LineStart.Plain;
        }

        if (after + 1 == length)
        {
            return UnlessMoreMayCome(true, lineComplete);
        }

        return _held[after + 1] == ' ' ? LineStart.List : LineStart.Plain;
    }

    /// <summary>Inside a fence a line is content unless it is only a closing fence, which shows at its end.</summary>
    private LineStart ClassifyInCode(int indent, int length, bool lineComplete)
    {
        if (indent >= IndentedLine)
        {
            return LineStart.CodeLine;
        }

        int ticks = Run(indent, length, '`');
        int position = indent + ticks;
        while (position < length && _held[position] == ' ')
        {
            position++;
        }

        if (position < length)
        {
            return LineStart.CodeLine;
        }

        if (!lineComplete)
        {
            return LineStart.Undecided;
        }

        return ticks >= FenceLength ? LineStart.ClosingFence : LineStart.CodeLine;
    }

    private static LineStart UnlessMoreMayCome(bool couldStillBecomeAMarker, bool lineComplete) =>
        couldStillBecomeAMarker && !lineComplete ? LineStart.Undecided : LineStart.Plain;

    private int Run(int start, int length, char c)
    {
        int count = 0;
        while (start + count < length && _held[start + count] == c)
        {
            count++;
        }

        return count;
    }

    private void ApplyLineStart(LineStart decision, List<SplitEvent> output)
    {
        bool ended = _held.Length > 0 && _held[^1] == '\n';
        string line = ended ? _held.ToString(0, _held.Length - 1) : _held.ToString();
        _held.Clear();

        switch (decision)
        {
            case LineStart.Blank:
                if (_open)
                {
                    Close(output);
                }

                return;
            case LineStart.ClosingFence:
                AppendLine(line);
                Close(output);
                return;
            case LineStart.CodeLine:
                AppendLine(line);
                break;
            case LineStart.Plain when _open:
                AppendLine(line);
                break;
            default:
                if (_open)
                {
                    Close(output);
                }

                Open(KindOf(decision), output);
                AppendLine(line);
                break;
        }

        _atLineStart = false;
        if (ended)
        {
            EndLine(output);
        }
    }

    private static TextBlockKind KindOf(LineStart decision) => decision switch
    {
        LineStart.Fence => TextBlockKind.Code,
        LineStart.Heading => TextBlockKind.Heading,
        LineStart.List => TextBlockKind.ListItem,
        _ => TextBlockKind.Paragraph,
    };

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

    private void AppendLine(string line)
    {
        if (_pendingNewline)
        {
            AppendToBlock('\n');
            _pendingNewline = false;
        }

        _block.Append(line);
        _emit.Append(line);
    }

    private void AppendToBlock(char c)
    {
        _block.Append(c);
        _emit.Append(c);
    }

    private void Open(TextBlockKind kind, List<SplitEvent> output)
    {
        _open = true;
        _kind = kind;
        _pendingNewline = false;
        output.Add(new SplitEvent(SplitEventKind.Opened, _nextIndex, kind, string.Empty));
        _nextIndex++;
    }

    private void Close(List<SplitEvent> output)
    {
        FlushText(output);
        output.Add(new SplitEvent(SplitEventKind.Closed, _nextIndex - 1, _kind, _block.ToString()));
        _block.Clear();
        _open = false;
        _pendingNewline = false;
        _atLineStart = true;
    }

    private void FlushText(List<SplitEvent> output)
    {
        if (_emit.Length == 0)
        {
            return;
        }

        output.Add(new SplitEvent(SplitEventKind.Text, _nextIndex - 1, _kind, _emit.ToString()));
        _emit.Clear();
    }
}
