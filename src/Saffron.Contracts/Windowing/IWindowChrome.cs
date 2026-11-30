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

    void Minimise();

    /// <summary>Maximises the window, or restores it when it is already maximised.</summary>
    void ToggleMaximise();

    void Close();
}
