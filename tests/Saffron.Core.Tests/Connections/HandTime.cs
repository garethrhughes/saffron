namespace Saffron.Core.Tests.Connections;

/// <summary>A clock whose timers are due when the test says so, each on the test's own thread.</summary>
internal sealed class HandTime : TimeProvider
{
    private readonly List<Due> _timers = [];

    public int Timers => _timers.Count;

    public void Tick()
    {
        foreach (Due timer in _timers.ToList())
        {
            timer.Run();
        }
    }

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        Due timer = new(this, () => callback(state));
        _timers.Add(timer);
        return timer;
    }

    private sealed class Due(HandTime time, Action run) : ITimer
    {
        public void Run() => run();

        public bool Change(TimeSpan dueTime, TimeSpan period) => true;

        public void Dispose() => time._timers.Remove(this);

        public ValueTask DisposeAsync()
        {
            Dispose();
            return ValueTask.CompletedTask;
        }
    }
}
