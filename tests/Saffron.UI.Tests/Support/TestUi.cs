using Saffron.Contracts.Fakes;
using Saffron.Contracts.Input;
using Saffron.UI.Infrastructure;
using Saffron.UI.Threads;

namespace Saffron.UI.Tests.Support;

/// <summary>
/// Stands in for the UI thread: a post runs at once, one at a time, and is counted. A test waits for a
/// condition that a post makes true, so nothing is polled and nothing sleeps.
/// </summary>
public sealed class TestDispatcher : IUiDispatcher
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(10);

    private readonly Lock _gate = new();
    private readonly List<(Func<bool> Condition, TaskCompletionSource Done)> _waiters = [];

    public int Posts { get; private set; }

    public void Post(Action action)
    {
        lock (_gate)
        {
            action();
            Posts++;
            foreach ((Func<bool> condition, TaskCompletionSource done) in _waiters.ToArray())
            {
                if (condition())
                {
                    done.TrySetResult();
                    _waiters.RemoveAll(waiter => waiter.Done == done);
                }
            }
        }
    }

    /// <summary>Completes when <paramref name="condition"/> holds after a post, or fails after ten seconds.</summary>
    public Task Until(Func<bool> condition)
    {
        TaskCompletionSource done = new(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_gate)
        {
            if (condition())
            {
                return Task.CompletedTask;
            }

            _waiters.Add((condition, done));
        }

        return done.Task.WaitAsync(Patience);
    }
}

/// <summary>A clock a test moves by hand. Timers fire, in order, as time passes them.</summary>
public sealed class ManualTimeProvider : TimeProvider
{
    private readonly Lock _gate = new();
    private readonly List<ManualTimer> _timers = [];
    private DateTimeOffset _now = new(2026, 11, 30, 9, 0, 0, TimeSpan.Zero);

    public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;

    public override long TimestampFrequency => TimeSpan.TicksPerSecond;

    public override DateTimeOffset GetUtcNow()
    {
        lock (_gate)
        {
            return _now;
        }
    }

    public override long GetTimestamp() => GetUtcNow().UtcTicks;

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        ManualTimer timer = new(this, callback, state);
        lock (_gate)
        {
            _timers.Add(timer);
        }

        timer.Change(dueTime, period);
        return timer;
    }

    public void Advance(TimeSpan by)
    {
        DateTimeOffset target = GetUtcNow() + by;
        while (true)
        {
            ManualTimer? next;
            lock (_gate)
            {
                next = _timers.Where(timer => timer.Due is { } due && due <= target).OrderBy(timer => timer.Due).FirstOrDefault();
                _now = next?.Due is { } at && at > _now ? at : _now;
                if (next is null)
                {
                    _now = target;
                    return;
                }
            }

            next.Fire();
        }
    }

    private sealed class ManualTimer(ManualTimeProvider owner, TimerCallback callback, object? state) : ITimer
    {
        private TimeSpan _period;

        public DateTimeOffset? Due { get; private set; }

        public bool Change(TimeSpan dueTime, TimeSpan period)
        {
            _period = period;
            Due = dueTime == Timeout.InfiniteTimeSpan ? null : owner.GetUtcNow() + dueTime;
            return true;
        }

        public void Fire()
        {
            Due = _period == Timeout.InfiniteTimeSpan || _period == TimeSpan.Zero ? null : Due + _period;
            callback(state);
        }

        public void Dispose()
        {
            Due = null;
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

public sealed class TestKeyboard : IKeyboardService
{
    public IDisposable Register(KeyChord chord, Func<bool> handler) => throw new NotSupportedException();

    public string Describe(KeyChord chord) => chord.Modifiers == KeyModifiers.None ? chord.Key : $"{chord.Modifiers} {chord.Key}";
}

/// <summary>The fakes and what view models are built from, for one test.</summary>
public sealed class Harness : IDisposable
{
    public Harness(FakeWorld? world = null)
    {
        World = world ?? new FakeWorld(Time);
        Providers = new ProviderDirectory(World.Providers, Ui);
        Providers.Apply(World.Providers.Cards);
        Services = new ThreadServices(World.Threads, Ui, new TestKeyboard(), Providers, Time, () => ProvidersOpened++);
    }

    public ManualTimeProvider Time { get; } = new();

    public TestDispatcher Ui { get; } = new();

    public FakeWorld World { get; }

    public ProviderDirectory Providers { get; }

    public ThreadServices Services { get; }

    public int ProvidersOpened { get; private set; }

    public void Dispose()
    {
        World.Stop();
        Providers.Dispose();
    }
}
