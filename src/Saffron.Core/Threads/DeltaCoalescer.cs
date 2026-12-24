using Saffron.Contracts.Threads;
using Saffron.Core.Timing;

namespace Saffron.Core.Threads;

/// <summary>
/// Gathers one subscription's changes into batches, at most 30 a second (proposal 0001, section 6; feature
/// brief 0001, AC-23). Text for the same tail block is joined, so a batch holds at most one
/// <see cref="TailTextAppended"/> for a message; text for a block that closes in the same batch is left out,
/// because the closed block replaces it. A row replaced twice in a batch is sent once (feature 0002, section
/// 4.5, AC-22). Not thread-safe: its owner serialises calls.
/// </summary>
public sealed class DeltaCoalescer(TimeProvider time)
{
    public const int BatchesPerSecond = 30;

    private readonly long _interval = (time.TimestampFrequency + BatchesPerSecond - 1) / BatchesPerSecond;
    private List<ThreadDelta> _pending = [];
    private long _nextAllowed = long.MinValue;

    public bool HasPending => _pending.Count > 0;

    public void Post(ThreadDelta delta)
    {
        ArgumentNullException.ThrowIfNull(delta);
        switch (delta)
        {
            case TailTextAppended text:
                // Feature 0041, S-1: text that came after the message was replaced isn't joined to text from before it.
                int replacedAt = _pending.FindLastIndex(pending => pending is ItemReplaced replaced && replaced.Item.Seq == text.Seq);
                int earlier = _pending.FindIndex(replacedAt + 1, pending => pending is TailTextAppended tail && tail.Seq == text.Seq && tail.BlockIndex == text.BlockIndex);
                if (earlier >= 0)
                {
                    _pending[earlier] = text with { Text = ((TailTextAppended)_pending[earlier]).Text + text.Text };
                    return;
                }

                break;
            case BlockClosed closed:
                _pending.RemoveAll(pending => pending is TailTextAppended tail && tail.Seq == closed.Seq && tail.BlockIndex == closed.BlockIndex);
                break;
            case HeaderChanged:
                _pending.RemoveAll(pending => pending is HeaderChanged);
                break;
            case ComposerChanged:
                _pending.RemoveAll(pending => pending is ComposerChanged);
                break;
            case FailureChanged:
                _pending.RemoveAll(pending => pending is FailureChanged);
                break;
            case ApprovalChanged:
                _pending.RemoveAll(pending => pending is ApprovalChanged);
                break;
            case ToolOutputChanged live:
                // Feature 0022, AC-1: only a call's newest output is worth sending.
                _pending.RemoveAll(pending => pending is ToolOutputChanged earlier && earlier.Seq == live.Seq);
                break;
            case ItemReplaced replaced:
                if (FoldIntoPending(replaced))
                {
                    return;
                }

                break;
            default:
                break;
        }

        _pending.Add(delta);
    }

    /// <summary>Counts a batch sent outside the coalescer (the first, with the snapshot) against the rate.</summary>
    public void MarkSent() => _nextAllowed = time.GetTimestamp() + _interval;

    /// <summary>
    /// The next batch, if there is one and the rate allows it now. Otherwise <paramref name="readyAt"/> is the
    /// timestamp at which what is pending may be sent.
    /// </summary>
    public bool TryTake(out ThreadDeltaBatch? batch, out long readyAt)
    {
        readyAt = _nextAllowed;
        batch = null;
        if (_pending.Count == 0 || !Deadline.HasPassed(time, _nextAllowed))
        {
            return false;
        }

        batch = new ThreadDeltaBatch(_pending);
        _pending = [];
        MarkSent();
        return true;
    }

    /// <summary>
    /// A replacement drops an earlier pending replacement of the same row, unless a streaming message's block changes were made
    /// to that one, and when the row was appended in this
    /// batch it changes the appended row instead of following it. Not when a streaming message's block changes
    /// for that row are pending after the append: they must still apply before the replacement. True when the
    /// replacement was folded into an append and is not to be added.
    /// </summary>
    private bool FoldIntoPending(ItemReplaced replaced)
    {
        long seq = replaced.Item.Seq;
        int earlier = _pending.FindLastIndex(pending => pending is ItemReplaced replacement && replacement.Item.Seq == seq);
        if (earlier >= 0 && !_pending.Skip(earlier + 1).Any(pending => Touches(pending, seq)))
        {
            _pending.RemoveAt(earlier);
        }

        int appended = _pending.FindIndex(pending => pending is ItemsAppended append && append.Items.Any(item => item.Seq == seq));
        if (appended < 0 || _pending.Skip(appended + 1).Any(pending => Touches(pending, seq)))
        {
            return false;
        }

        ItemsAppended append = (ItemsAppended)_pending[appended];
        _pending[appended] = new ItemsAppended([.. append.Items.Select(item => item.Seq == seq ? replaced.Item : item)]);
        return true;
    }

    private static bool Touches(ThreadDelta delta, long seq) => delta switch
    {
        BlockOpened opened => opened.Seq == seq,
        TailTextAppended text => text.Seq == seq,
        BlockClosed closed => closed.Seq == seq,
        MessageClosed message => message.Seq == seq,
        _ => false,
    };
}
