using Saffron.Contracts.Windowing;

namespace Saffron.Platform.Windowing;

/// <summary>
/// For platforms where the operating system draws and handles the window buttons (macOS traffic lights, the
/// Windows caption buttons): the top bar shows none and has nothing to call.
/// </summary>
public sealed class SystemWindowChrome : IWindowChrome
{
    public bool DrawsWindowControls => false;

    public void Minimise()
    {
    }

    public void ToggleMaximise()
    {
    }

    public void Close()
    {
    }
}
