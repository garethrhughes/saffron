using System.Text;
using Saffron.Contracts.Threads;
using Saffron.Core.Text;

namespace Saffron.Core.Threads;

/// <summary>
/// A message that is still streaming: its reserved sequence number, its text so far and its blocks. It never throws for what the
/// text holds (feature 0041, AC-4; infosec S-1): when the splitter throws it is not used again, and from then on the message is
/// one plain paragraph, its source, until it ends. Not thread-safe: called under the thread's lock.
/// </summary>
/// <param name="model">The model alias when it is the first message of its reply (DQ-17); null otherwise.</param>
internal sealed class LiveMessage(long seq, long openedAt, string? model, ReplyReader replies)
{
    private readonly List<TextBlock> _closed = [];
    private readonly ReplyReader.Telling _telling = new(replies);

    /// <summary>Null until the first text, and for good once it has thrown (<see cref="_isPlain"/>).</summary>
    private IBlockSplitter? _splitter;
    private bool _isPlain;

    /// <summary>The open block's text as it was given out, or null when no block is open. Kept here, so that whoever opens the thread never asks the splitter.</summary>
    private StringBuilder? _open;
    private TextBlockKind _openKind;

    /// <summary>The first half of a character or of a line's end (<c>\r\n</c>), whose other half may still come, while the message is plain.</summary>
    private string _half = string.Empty;

    public long Seq { get; } = seq;

    public string? Model { get; } = model;

    /// <summary>What the provider sent, as it sent it: what is stored.</summary>
    public StringBuilder Text { get; } = new();

    /// <summary>The clock's timestamp at the last checkpoint (or at opening).</summary>
    public long CheckpointedAt { get; set; } = openedAt;

    /// <summary>Text has arrived since the last checkpoint.</summary>
    public bool Dirty { get; set; }

    /// <summary>Takes the next text and says what every subscriber is to be sent for it.</summary>
    public IReadOnlyList<ThreadDelta> Append(string text)
    {
        Text.Append(text);
        Dirty = true;
        if (_isPlain)
        {
            string more = Plain(text);
            _open!.Append(more);
            return more.Length == 0 ? [] : [new TailTextAppended(Seq, 0, more)];
        }

        try
        {
            return Split(text);
        }
        catch (Exception failure)
        {
            // What the call gave out before it threw was sent to no one: the whole text so far replaces every block there was.
            _telling.Tell(failure);
            _isPlain = true;
            _splitter = null;
            _closed.Clear();
            _openKind = TextBlockKind.Paragraph;
            _open = new StringBuilder(Plain(Text.ToString()));
            return [new ItemReplaced(Snapshot())];
        }
    }

    /// <summary>Ends the message with <paramref name="text"/>, the whole text the provider gave: the durable one, which replaces what streamed when they differ (section 2.2).</summary>
    public IReadOnlyList<ThreadDelta> Close(string text, bool interrupted)
    {
        if (!_isPlain && string.Equals(text, Text.ToString(), StringComparison.Ordinal))
        {
            try
            {
                List<SplitEvent> split = [];
                _splitter?.Complete(split);
                return [.. Shown(split), new MessageClosed(Seq, interrupted)];
            }
            catch (Exception failure)
            {
                _telling.Tell(failure);
            }
        }

        return [new ItemReplaced(new AgentMessageItem(Seq, _telling.ParseMessage(text), IsStreaming: false, interrupted, Model))];
    }

    public AgentMessageItem Snapshot() =>
        new(Seq, _open is null ? [.. _closed] : [.. _closed, BlockParser.Tail(_openKind, _open.ToString())], IsStreaming: true, WasInterrupted: false, Model);

    private List<ThreadDelta> Split(string text)
    {
        _splitter ??= replies.NewSplitter();
        List<SplitEvent> split = [];
        _splitter.Append(text, split);
        return Shown(split);
    }

    private List<ThreadDelta> Shown(List<SplitEvent> split)
    {
        List<ThreadDelta> deltas = [];
        foreach (SplitEvent change in split)
        {
            switch (change.Kind)
            {
                case SplitEventKind.Opened:
                    (_open, _openKind) = (new StringBuilder(), change.BlockKind);
                    deltas.Add(new BlockOpened(Seq, change.BlockIndex, change.BlockKind));
                    break;
                case SplitEventKind.Text:
                    _open!.Append(change.Text);
                    deltas.Add(new TailTextAppended(Seq, change.BlockIndex, change.Text));
                    break;
                default:
                    TextBlock block = BlockParser.Parse(change.Block!, _telling.Tell);
                    _closed.Add(block);
                    _open = null;
                    deltas.Add(new BlockClosed(Seq, change.BlockIndex, block));
                    break;
            }
        }

        return deltas;
    }

    /// <summary>The next text as it is shown while the message is plain. Half a character waits for its other half, and so does half a line's end.</summary>
    private string Plain(string text)
    {
        string whole = _half + text;
        _half = whole.Length > 0 && (char.IsHighSurrogate(whole[^1]) || whole[^1] == '\r') ? whole[^1..] : string.Empty;
        return BlockParser.Source(whole[..^_half.Length]);
    }
}
