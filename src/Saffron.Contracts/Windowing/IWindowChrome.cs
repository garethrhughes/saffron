namespace Saffron.Contracts.Windowing;

/// <summary>
/// The window's own frame, for the top bar. Where the operating system draws the window buttons (macOS, and
/// Windows until its title-bar integration is built) <see cref="DrawsWindowControls"/> is false and the top
/// bar shows none.
/// </summary>
public interface IWindowChrome
{
    /// <summary>True when the app draws minimise, maximise and close itself (Linux, GTK style).</summary>
    bool DrawsWindowControls { get; }

    /// <summary>
    /// Width the operating system's own window buttons take at the top bar's leading edge, which the bar leaves
    /// clear: the macOS traffic lights with the gap after them. Zero where nothing sits there.
    /// </summary>
    double LeadingInset => 0;

    /// <summary>Raised on the UI thread when <see cref="LeadingInset"/> changes: a Mac window in full screen has no buttons in the bar.</summary>
    event EventHandler? LeadingInsetChanged
    {
        add { }
        remove { }
    }

    void Minimise();

    /// <summary>Maximises the window, or restores it when it is already maximised.</summary>
    void ToggleMaximise();

    void Close();
}
