namespace Saffron.Core.Timing;

/// <summary>
/// Waiting for a moment on a <see cref="TimeProvider"/>'s clock. The moment is a timestamp taken from the
/// same provider, so a wait started late still ends on time, and a clock that moves between reading it and
/// arming the timer cannot strand the waiter or make it late.
/// </summary>
public static class Deadline
{
    /// <summary>A clock that has moved less than this between two readings (half a millisecond) has not moved enough to re-arm a timer for.</summary>
    private const int SettledFractionOfASecond = 2000;

    /// <summary>The timestamp <paramref name="after"/> from now on <paramref name="time"/>'s clock.</summary>
    public static long In(TimeProvider time, TimeSpan after)
    {
        ArgumentNullException.ThrowIfNull(time);
        return time.GetTimestamp() + Ticks(time, after);
    }

    /// <summary><paramref name="span"/> in the units of <paramref name="time"/>'s timestamps.</summary>
    public static long Ticks(TimeProvider time, TimeSpan span)
    {
        ArgumentNullException.ThrowIfNull(time);

        // Whole-number arithmetic, rounded up: a span is never a tick short or a tick long from rounding in
        // floating point, on any clock's frequency.
        return (long)((((Int128)span.Ticks * time.TimestampFrequency) + TimeSpan.TicksPerSecond - 1) / TimeSpan.TicksPerSecond);
    }

    public static bool HasPassed(TimeProvider time, long deadline)
    {
        ArgumentNullException.ThrowIfNull(time);
        return time.GetTimestamp() >= deadline;
    }

    public static TimeSpan Remaining(TimeProvider time, long deadline)
    {
        ArgumentNullException.ThrowIfNull(time);
        return Between(time, time.GetTimestamp(), deadline);
    }

    /// <summary>Completes when the clock reaches <paramref name="deadline"/>, or is cancelled.</summary>
    public static async Task WaitAsync(TimeProvider time, long deadline, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(time);
        long settled = Math.Max(1, time.TimestampFrequency / SettledFractionOfASecond);
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            long armedAt = time.GetTimestamp();
            if (armedAt >= deadline)
            {
                return;
            }

            TaskCompletionSource reached = new(TaskCreationOptions.RunContinuationsAsynchronously);
            ITimer timer = time.CreateTimer(static state => ((TaskCompletionSource)state!).TrySetResult(), reached, Between(time, armedAt, deadline), Timeout.InfiniteTimeSpan);
            await using (timer.ConfigureAwait(false))
            {
                // A timer counts from when it is armed, not from when the clock was read. If the clock moved in
                // between (a clock a test moves by hand jumps; a real one creeps), the timer is set again for
                // what now remains, until the clock is found where it was read. Otherwise the wait would end
                // late by however far the clock had moved, and on a clock that then stops, never.
                for (int rearmed = 0; ; rearmed++)
                {
                    long now = time.GetTimestamp();
                    if (now >= deadline)
                    {
                        return;
                    }

                    // Settled: the clock has not moved at all, or (a real clock never stands still) it has
                    // been set again already and what it moved since is under half a millisecond.
                    if (now == armedAt || (rearmed > 0 && now - armedAt < settled))
                    {
                        break;
                    }

                    armedAt = now;
                    timer.Change(Between(time, armedAt, deadline), Timeout.InfiniteTimeSpan);
                }

                using CancellationTokenRegistration registration = cancellationToken.Register(static state => ((TaskCompletionSource)state!).TrySetCanceled(), reached);
                await reached.Task.ConfigureAwait(false);
            }
        }
    }

    /// <summary>From one timestamp to a later one, rounded up, so a timer armed for it never fires before the later one.</summary>
    private static TimeSpan Between(TimeProvider time, long from, long to)
    {
        long ticks = to - from;
        return ticks <= 0 ? TimeSpan.Zero : TimeSpan.FromTicks((long)((((Int128)ticks * TimeSpan.TicksPerSecond) + time.TimestampFrequency - 1) / time.TimestampFrequency));
    }
}
