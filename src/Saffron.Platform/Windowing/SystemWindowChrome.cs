using Saffron.Contracts.Windowing;

namespace Saffron.Platform.Windowing;

/// <summary>
/// For platforms where the operating system draws and handles the window buttons (macOS traffic lights, the
/// Windows caption buttons): the top bar shows none and has nothing to call.
/// </summary>
/// <param name="leadingInset">The space the system's buttons take at the top bar's leading edge (macOS); zero otherwise.</param>
public sealed class SystemWindowChrome(double leadingInset = 0) : IWindowChrome
{
    public bool DrawsWindowControls => false;

    public double LeadingInset { get; } = leadingInset;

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
