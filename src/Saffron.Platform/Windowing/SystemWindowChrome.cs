using Saffron.Contracts.Windowing;

namespace Saffron.Platform.Windowing;

/// <summary>
/// For platforms where the operating system draws and handles the window buttons (macOS traffic lights, the
/// Windows caption buttons): the top bar shows none and has nothing to call.
/// </summary>
/// <param name="leadingInset">The space the system's buttons take at the top bar's leading edge (macOS); zero otherwise.</param>
public sealed class SystemWindowChrome(double leadingInset = 0) : IWindowChrome
{
    private bool _isFullScreen;

    public bool DrawsWindowControls => false;

    public double LeadingInset => _isFullScreen ? 0 : leadingInset;

    public event EventHandler? LeadingInsetChanged;

    /// <summary>In full screen macOS keeps its buttons in a strip of its own, so the bar leaves no room for them.</summary>
    public void SetFullScreen(bool fullScreen)
    {
        if (_isFullScreen != fullScreen)
        {
            _isFullScreen = fullScreen;
            LeadingInsetChanged?.Invoke(this, EventArgs.Empty);
        }
    }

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
