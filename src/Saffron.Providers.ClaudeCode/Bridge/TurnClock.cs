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
            return DeadlineHeld(open, idleDeadline, ceiling);
        }
    }

    /// <summary>
    /// <see cref="Deadline"/> and <see cref="Changed"/> read together, under one lock: any change not in the deadline
    /// completes the returned task, and it is complete by the time the change returns (only its continuations run later). A waiter whose timer fires asks <see cref="Reading.Stale"/> to tell a deadline that has passed from one that
    /// went stale first.
    /// </summary>
    public Reading Read(IEnumerable<(string Id, long OpenedAt)> open, long idleDeadline, TimeSpan ceiling, Task? lost)
    {
        ArgumentNullException.ThrowIfNull(open);
        lock (_gate)
        {
            // The change task is taken first: a change made while the deadline is worked out (on this thread, as the
            // lock lets it in again) completes it, so it is never missed.
            Task changed = _changed.Task;
            return new Reading(DeadlineHeld(open, idleDeadline, ceiling), changed, lost);
        }
    }

    /// <summary>
    /// A deadline with the signals that make it stale: <paramref name="Changed"/>, the clock's own change task taken with
    /// the deadline, and <paramref name="Lost"/>, the bridge's loss. Null signals are for a turn without the bridge.
    /// </summary>
    public readonly record struct Reading(long Deadline, Task? Changed, Task? Lost)
    {
        /// <summary>
        /// A timer that fired at <see cref="Deadline"/> is stale: the clock changed after the read (a request that started
        /// stops every timer) or the bridge was lost, so the caller computes the deadline again. The signals themselves
        /// are checked, never a task built on them: that one completes only when a queued continuation runs, which can be
        /// after the timer's (CI runs 47789864042 and 47792803214).
        /// </summary>
        public bool Stale => Changed is { IsCompleted: true } || Lost is { IsCompleted: true };
    }

    /// <summary><see cref="Deadline"/> itself, called with the lock held: it takes no lock of its own.</summary>
    private long DeadlineHeld(IEnumerable<(string Id, long OpenedAt)> open, long idleDeadline, TimeSpan ceiling)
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

    /// <summary>Called under the lock.</summary>
    private void Signal()
    {
        TaskCompletionSource previous = _changed;
        _changed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        previous.TrySetResult();
    }
}
