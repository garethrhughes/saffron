namespace Saffron.Engine.Testing;

/// <summary>
/// A clock that runs in real time and that a test can also move forward by hand (feature 0036): the engine's short timers (its
/// delta pacing, a gate's few seconds) run on the system's clock, so a turn and a thread's view move as they do in the app, while
/// every timer of <see cref="LongTimer"/> or more (a checks wait's 30 seconds, the merge watch's 10 minutes, a call's 60-second
/// bound) fires only when <see cref="Advance"/> moves the clock past it. A test waits for such a timer to be armed
/// (<see cref="ArmedAsync"/>), a definite signal, and never on time itself (ADR 0056).
/// </summary>
public sealed class ShiftableTimeProvider : TimeProvider
{
    /// <summary>The shortest timer that waits for <see cref="Advance"/>, unless <see cref="Shortest"/> says otherwise.</summary>
    public static readonly TimeSpan LongTimer = TimeSpan.FromSeconds(10);

    /// <summary>The shortest timer of this clock that waits for <see cref="Advance"/>.</summary>
    public TimeSpan Shortest { get; init; } = LongTimer;

    private readonly Lock _gate = new();
    private readonly List<LongTimerEntry> _timers = [];
    private readonly List<(Func<TimeSpan, bool> Which, int Count, TaskCompletionSource Armed)> _waiters = [];
    private readonly DateTimeOffset _startedAt = System.GetUtcNow();
    private readonly long _startedTicks = System.GetTimestamp();
    private long _shiftTicks;

    public override long TimestampFrequency => TimeSpan.TicksPerSecond;

    public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;

    public override DateTimeOffset GetUtcNow() => _startedAt + TimeSpan.FromTicks(GetTimestamp());

    public override long GetTimestamp()
    {
        long real = System.GetElapsedTime(_startedTicks).Ticks;
        lock (_gate)
        {
            return real + _shiftTicks;
        }
    }

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        if (dueTime < Shortest && dueTime != Timeout.InfiniteTimeSpan)
        {
            return System.CreateTimer(callback, state, dueTime, period);
        }

        LongTimerEntry timer = new(this, callback, state);
        timer.Change(dueTime, period);
        return timer;
    }

    /// <summary>Completes once a long timer whose wait <paramref name="which"/> accepts is armed and has not fired, or at once if one is.</summary>
    public Task ArmedAsync(Func<TimeSpan, bool> which, CancellationToken cancellationToken) => ArmedAsync(which, 1, cancellationToken);

    /// <summary>Completes once <paramref name="count"/> long timers whose wait <paramref name="which"/> accepts are armed and have not fired.</summary>
    public Task ArmedAsync(Func<TimeSpan, bool> which, int count, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(which);
        lock (_gate)
        {
            if (_timers.Count(timer => which(timer.Wait)) >= count)
            {
                return Task.CompletedTask;
            }

            TaskCompletionSource armed = new(TaskCreationOptions.RunContinuationsAsynchronously);
            _waiters.Add((which, count, armed));
            return armed.Task.WaitAsync(cancellationToken);
        }
    }

    /// <summary>How many long timers whose wait <paramref name="which"/> accepts are armed and have not fired, now.</summary>
    public int ArmedCount(Func<TimeSpan, bool> which)
    {
        ArgumentNullException.ThrowIfNull(which);
        lock (_gate)
        {
            return _timers.Count(timer => which(timer.Wait));
        }
    }

    /// <summary>Moves the clock forward by <paramref name="by"/>, firing every long timer that is then due, in the order they fall due.</summary>
    public void Advance(TimeSpan by)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(by, TimeSpan.Zero);
        lock (_gate)
        {
            _shiftTicks += by.Ticks;
        }

        long now = GetTimestamp();
        while (true)
        {
            LongTimerEntry? due;
            lock (_gate)
            {
                due = _timers.Where(timer => timer.DueTicks <= now).MinBy(timer => timer.DueTicks);
                if (due is null)
                {
                    return;
                }

                _timers.Remove(due);
            }

            due.Fire();
            if (due.Period > TimeSpan.Zero)
            {
                Arm(due, due.Period);
            }
        }
    }

    private void Arm(LongTimerEntry timer, TimeSpan wait)
    {
        List<TaskCompletionSource> reached = [];
        long due = GetTimestamp() + wait.Ticks;
        lock (_gate)
        {
            _timers.Remove(timer);
            timer.DueTicks = due;
            timer.Wait = wait;
            _timers.Add(timer);
            foreach ((Func<TimeSpan, bool> which, int count, TaskCompletionSource armed) in
                _waiters.Where(waiter => _timers.Count(armedTimer => waiter.Which(armedTimer.Wait)) >= waiter.Count).ToList())
            {
                _waiters.Remove((which, count, armed));
                reached.Add(armed);
            }
        }

        foreach (TaskCompletionSource armed in reached)
        {
            armed.TrySetResult();
        }
    }

    private void Disarm(LongTimerEntry timer)
    {
        lock (_gate)
        {
            _timers.Remove(timer);
        }
    }

    private sealed class LongTimerEntry(ShiftableTimeProvider owner, TimerCallback callback, object? state) : ITimer
    {
        public long DueTicks { get; set; }

        public TimeSpan Wait { get; set; }

        public TimeSpan Period { get; private set; }

        public bool Change(TimeSpan dueTime, TimeSpan period)
        {
            Period = period == Timeout.InfiniteTimeSpan ? TimeSpan.Zero : period;
            if (dueTime == Timeout.InfiniteTimeSpan)
            {
                owner.Disarm(this);
            }
            else
            {
                owner.Arm(this, dueTime);
            }

            return true;
        }

        public void Fire() => callback(state);

        public void Dispose() => owner.Disarm(this);

        public ValueTask DisposeAsync()
        {
            Dispose();
            return ValueTask.CompletedTask;
        }
    }
}
