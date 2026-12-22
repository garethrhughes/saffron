using Saffron.Contracts.Workspace;

namespace Saffron.Contracts.Fakes;

/// <summary>The running cap and the notifications switch in memory (feature 0037, AC-8): two threads and on, until changed.</summary>
public sealed class FakeRunSettings : IRunSettings
{
    private readonly Lock _gate = new();
    private RunSettings _current = new(RunSettings.DefaultCap, Notifications: true);

    /// <summary>Raised with the new cap once it has changed.</summary>
    public event Action<int>? CapChanged;

    public Task<RunSettings> ReadAsync(CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            return Task.FromResult(_current);
        }
    }

    public Task<RunSettings> SetRunningCapAsync(int cap, CancellationToken cancellationToken)
    {
        RunSettings after;
        lock (_gate)
        {
            if (cap is < RunSettings.LeastCap or > RunSettings.MostCap || cap == _current.RunningCap)
            {
                return Task.FromResult(_current);
            }

            after = _current = _current with { RunningCap = cap };
        }

        CapChanged?.Invoke(cap);
        return Task.FromResult(after);
    }

    public Task<RunSettings> SetNotificationsAsync(bool enabled, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            return Task.FromResult(_current = _current with { Notifications = enabled });
        }
    }
}
