using Saffron.Core.Timing;

namespace Saffron.Providers.ClaudeCode.Bridge;

/// <summary>
/// The turn's deadline (feature 0003, section 5.4; D-12), shared by the stream loop and the permission tool. While a
/// request waits for the user there is no deadline at all; a call that was allowed has the tool ceiling from the moment
/// it was allowed; otherwise idle, as before. Every change completes <see cref="Changed"/>, so a wait is woken to
/// compute its deadline again.
/// </summary>
public sealed class TurnClock(TimeProvider time)
{
    private readonly Lock _gate = new();
    private readonly Dictionary<string, long> _allowedAt = new(StringComparer.Ordinal);
    private TaskCompletionSource _changed = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int _waiting;

    /// <summary>A deadline that never comes.</summary>
    public const long Never = long.MaxValue;

    /// <summary>Requests waiting for an answer from Core now.</summary>
    public int Waiting
    {
        get
        {
            lock (_gate)
            {
                return _waiting;
            }
        }
    }

    /// <summary>Completes at the next change.</summary>
    public Task Changed
    {
        get
        {
            lock (_gate)
            {
                return _changed.Task;
            }
        }
    }

    /// <summary>A request was handed to Core: every timer stops until it is answered.</summary>
    public void RequestStarted()
    {
        lock (_gate)
        {
            _waiting++;
            Signal();
        }
    }

    /// <summary>A request was answered (or given up). An allowed call's ceiling runs from now.</summary>
    public void RequestEnded(string callId, bool allowed)
    {
        lock (_gate)
        {
            _waiting--;
            if (allowed)
            {
                _allowedAt[callId] = time.GetTimestamp();
            }

            Signal();
        }
    }

    /// <summary>The call's result arrived.</summary>
    public void Finished(string callId)
    {
        lock (_gate)
        {
            _allowedAt.Remove(callId);
        }
    }

    /// <summary>
    /// The deadline now: <see cref="Never"/> while a request waits; with calls open, the oldest one's ceiling, from when it
    /// was allowed (or, for a call the hub never saw, from when it arrived); otherwise <paramref name="idleDeadline"/>.
    /// </summary>
    public long Deadline(IEnumerable<(string Id, long OpenedAt)> open, long idleDeadline, TimeSpan ceiling)
    {
        ArgumentNullException.ThrowIfNull(open);
        lock (_gate)
        {
            if (_waiting > 0)
            {
                return Never;
            }

            long? oldest = null;
            foreach ((string id, long openedAt) in open)
            {
                long from = _allowedAt.TryGetValue(id, out long allowed) ? allowed : openedAt;
                oldest = oldest is long earlier ? Math.Min(earlier, from) : from;
            }

            return oldest is long start ? start + Core.Timing.Deadline.Ticks(time, ceiling) : idleDeadline;
        }
    }

    /// <summary>
    /// <see cref="Deadline"/> and <see cref="Changed"/> read together, under one lock: any change after the deadline was
    /// computed completes the returned task, and it is complete by the time the change returns (only its continuations run
    /// later). A waiter whose timer fires checks it to tell a deadline that has passed from one that went stale first.
    /// </summary>
    public (long Deadline, Task Changed) Read(IEnumerable<(string Id, long OpenedAt)> open, long idleDeadline, TimeSpan ceiling)
    {
        lock (_gate)
        {
            return (Deadline(open, idleDeadline, ceiling), _changed.Task);
        }
    }

    /// <summary>Called under the lock.</summary>
    private void Signal()
    {
        TaskCompletionSource previous = _changed;
        _changed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        previous.TrySetResult();
    }
}
