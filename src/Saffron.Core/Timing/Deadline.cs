namespace Saffron.Core.Timing;

/// <summary>
/// Waiting for a moment on a <see cref="TimeProvider"/>'s clock. The moment is a timestamp taken from the
/// same provider, so a wait started late still ends on time, and a clock that moves between reading it and
/// arming the timer cannot strand the waiter.
/// </summary>
public static class Deadline
{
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
        return (long)Math.Ceiling(span.TotalSeconds * time.TimestampFrequency);
    }

    public static bool HasPassed(TimeProvider time, long deadline)
    {
        ArgumentNullException.ThrowIfNull(time);
        return time.GetTimestamp() >= deadline;
    }

    public static TimeSpan Remaining(TimeProvider time, long deadline)
    {
        ArgumentNullException.ThrowIfNull(time);
        long ticks = deadline - time.GetTimestamp();
        return ticks <= 0 ? TimeSpan.Zero : TimeSpan.FromSeconds((double)ticks / time.TimestampFrequency);
    }

    /// <summary>Completes when the clock reaches <paramref name="deadline"/>, or is cancelled.</summary>
    public static async Task WaitAsync(TimeProvider time, long deadline, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(time);
        while (!HasPassed(time, deadline))
        {
            cancellationToken.ThrowIfCancellationRequested();
            TaskCompletionSource reached = new(TaskCreationOptions.RunContinuationsAsynchronously);
            ITimer timer = time.CreateTimer(static state => ((TaskCompletionSource)state!).TrySetResult(), reached, Remaining(time, deadline), Timeout.InfiniteTimeSpan);
            await using (timer.ConfigureAwait(false))
            {
                // The clock may have moved between reading it and arming the timer; a timer armed after the
                // moment has passed would wait a second time.
                if (HasPassed(time, deadline))
                {
                    return;
                }

                using CancellationTokenRegistration registration = cancellationToken.Register(static state => ((TaskCompletionSource)state!).TrySetCanceled(), reached);
                await reached.Task.ConfigureAwait(false);
            }
        }
    }
}
