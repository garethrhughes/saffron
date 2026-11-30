namespace Saffron.Contracts.Input;

/// <summary>
/// Key chords seen before the focused control handles them. MAUI has no cross-platform key API, so each
/// platform supplies this.
/// </summary>
public interface IKeyboardService
{
    /// <summary>
    /// Calls <paramref name="handler"/> when <paramref name="chord"/> is pressed anywhere in the window. The
    /// handler returns true to consume the key (the focused control then never sees it). Dispose the result to
    /// stop listening.
    /// </summary>
    IDisposable Register(KeyChord chord, Func<bool> handler);

    /// <summary>
    /// The chord as this platform writes it on a key cap: "Ctrl K" on Linux and Windows, "\u2318K" on macOS
    /// (ADR 0003, amendment of 2026-11-30).
    /// </summary>
    string Describe(KeyChord chord);
}
