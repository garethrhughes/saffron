using Saffron.Contracts.Hosting;

namespace Saffron.Contracts.Fakes;

/// <summary>An engine that starts with whatever outcome it was built with, and counts its calls.</summary>
public sealed class FakeEngineHost(EngineStart start) : IEngineHost
{
    public const string FixtureLogDirectory = "~/.local/share/saffron/logs";

    private int _startCalls;
    private int _stopCalls;

    public FakeEngineHost()
        : this(new EngineStart(EngineStartOutcome.Ready, FixtureLogDirectory))
    {
    }

    public int StartCalls => _startCalls;

    public int StopCalls => _stopCalls;

    public Task<EngineStart> StartAsync(CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref _startCalls);
        return Task.FromResult(start);
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref _stopCalls);
        return Task.CompletedTask;
    }
}
