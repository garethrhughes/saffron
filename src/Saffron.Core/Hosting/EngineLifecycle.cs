namespace Saffron.Core.Hosting;

/// <summary>
/// Whether the engine's services may be called. Before <c>IEngineHost.StartAsync</c> has returned Ready, or
/// after any other outcome, or after it has stopped, a service call is a fault in the caller.
/// </summary>
internal sealed class EngineLifecycle
{
    private volatile bool _ready;

    public bool IsReady => _ready;

    public void MarkReady() => _ready = true;

    public void MarkStopped() => _ready = false;

    public void EnsureReady()
    {
        if (!_ready)
        {
            throw new InvalidOperationException("The engine is not ready: call IEngineHost.StartAsync and use the services only after it returns Ready, and not after StopAsync.");
        }
    }
}
