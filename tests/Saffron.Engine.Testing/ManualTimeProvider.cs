namespace Saffron.Engine.Testing;

/// <summary>
/// A clock a test moves by hand (feature brief 0001, section 7.4: time comes from <see cref="TimeProvider"/> and
/// is pinned). Timers fire on the thread that calls <see cref="Advance"/>, in the order they fall due.
/// </summary>
public sealed class ManualTimeProvider : TimeProvider
{
    private readonly Lock _gate = new();
    private readonly List<ManualTimer> _timers = [];
    private readonly List<(long DueTicks, TaskCompletionSource Armed)> _armedWaiters = [];
    private DateTimeOffset _now;
    private long _elapsedTicks;

    public ManualTimeProvider()
        : this(new DateTimeOffset(2026, 11, 30, 9, 0, 0, TimeSpan.Zero))
    {
    }

    public ManualTimeProvider(DateTimeOffset start) => _now = start;

    public override long TimestampFrequency => TimeSpan.TicksPerSecond;

    public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;

    public override DateTimeOffset GetUtcNow()
    {
        lock (_gate)
        {
            return _now;
        }
    }

    public override long GetTimestamp()
    {
        lock (_gate)
        {
            return _elapsedTicks;
        }
    }

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        ManualTimer timer = new(this, callback, state);
        timer.Change(dueTime, period);
        return timer;
    }

    /// <summary>The timers that are armed now: one that nobody disposed of is still among them.</summary>
    public int ArmedTimers
    {
        get
        {
            lock (_gate)
            {
                return _timers.Count;
            }
        }
    }

    /// <summary>Waits from <see cref="ArmedAtAsync"/> not yet answered or cancelled.</summary>
    public int ArmedWaiters
    {
        get
        {
            lock (_gate)
            {
                return _armedWaiters.Count;
            }
        }
    }

    /// <summary>
    /// Completes once a timer is armed to fire at <paramref name="timestamp"/> (on <see cref="GetTimestamp"/>'s clock), or at
    /// once if one is: a definite signal that code under test is waiting for that moment, in place of a delay.
    /// </summary>
    public Task ArmedAtAsync(long timestamp, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            if (_timers.Any(timer => timer.DueTicks == timestamp))
            {
                return Task.CompletedTask;
            }

            TaskCompletionSource armed = new(TaskCreationOptions.RunContinuationsAsynchronously);
            _armedWaiters.Add((timestamp, armed));
            CancellationTokenRegistration registration = cancellationToken.Register(() =>
            {
                lock (_gate)
                {
                    _armedWaiters.Remove((timestamp, armed));
                }

                armed.TrySetCanceled(cancellationToken);
            });
            _ = armed.Task.ContinueWith(_ => registration.Dispose(), CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
            return armed.Task;
        }
    }

    /// <summary>Moves the clock forward, firing every timer that falls due on the way, each at its own moment.</summary>
    public void Advance(TimeSpan by)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(by, TimeSpan.Zero);
        long target;
        lock (_gate)
        {
            target = _elapsedTicks + by.Ticks;
        }

        while (true)
        {
            ManualTimer? due;
            lock (_gate)
            {
                due = _timers.Where(timer => timer.DueTicks <= target).MinBy(timer => timer.DueTicks);
                if (due is null)
                {
                    MoveTo(target);
                    return;
                }

                MoveTo(Math.Max(_elapsedTicks, due.DueTicks));
                due.Rearm(_timers);
            }

            due.Fire();
        }
    }

    /// <summary>Called under the lock when a timer is armed.</summary>
    private void SignalArmed(long dueTicks)
    {
        foreach ((long waitedFor, TaskCompletionSource armed) in _armedWaiters.Where(waiter => waiter.DueTicks == dueTicks).ToList())
        {
            _armedWaiters.Remove((waitedFor, armed));
            armed.TrySetResult();
        }
    }

    private void MoveTo(long elapsedTicks)
    {
        _now += TimeSpan.FromTicks(elapsedTicks - _elapsedTicks);
        _elapsedTicks = elapsedTicks;
    }

    private sealed class ManualTimer(ManualTimeProvider owner, TimerCallback callback, object? state) : ITimer
    {
        private TimeSpan _period = Timeout.InfiniteTimeSpan;

        public long DueTicks { get; private set; }

        public bool Change(TimeSpan dueTime, TimeSpan period)
        {
            lock (owner._gate)
            {
                owner._timers.Remove(this);
                _period = period;
                if (dueTime != Timeout.InfiniteTimeSpan)
                {
                    DueTicks = owner._elapsedTicks + dueTime.Ticks;
                    owner._timers.Add(this);
                    owner.SignalArmed(DueTicks);
                }
            }

            return true;
        }

        /// <summary>Called under the owner's lock when the timer has come due.</summary>
        public void Rearm(List<ManualTimer> timers)
        {
            if (_period == Timeout.InfiniteTimeSpan || _period <= TimeSpan.Zero)
            {
                timers.Remove(this);
            }
            else
            {
                DueTicks += _period.Ticks;
                owner.SignalArmed(DueTicks);
            }
        }

        public void Fire() => callback(state);

        public void Dispose()
        {
            lock (owner._gate)
            {
                owner._timers.Remove(this);
            }
        }

        public ValueTask DisposeAsync()
        {
            Dispose();
            return ValueTask.CompletedTask;
        }
    }
}
