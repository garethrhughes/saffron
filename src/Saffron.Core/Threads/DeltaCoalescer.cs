using Saffron.Contracts.Threads;
using Saffron.Core.Timing;

namespace Saffron.Core.Threads;

/// <summary>
/// Gathers one subscription's changes into batches, at most 30 a second (proposal 0001, section 6; feature
/// brief 0001, AC-23). Text for the same tail block is joined, so a batch holds at most one
/// <see cref="TailTextAppended"/> for a message; text for a block that closes in the same batch is left out,
/// because the closed block replaces it. Not thread-safe: its owner serialises calls.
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
                int earlier = _pending.FindIndex(pending => pending is TailTextAppended tail && tail.Seq == text.Seq && tail.BlockIndex == text.BlockIndex);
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
}
