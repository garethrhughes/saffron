namespace Saffron.Contracts.Input;

/// <summary>
/// Key chords seen before the focused control handles them. MAUI has no cross-platform key API, so each
/// platform supplies this.
/// </summary>
public interface IKeyboardService : IPressTiming
{
    /// <summary>
    /// Calls <paramref name="handler"/> when <paramref name="chord"/> is pressed anywhere in the window. The
    /// handler returns true to consume the key (the focused control then never sees it). Dispose the result to
    /// stop listening.
    /// </summary>
    IDisposable Register(KeyChord chord, Func<bool> handler);

    /// <summary>
    /// As <see cref="Register"/>, but asked before every handler that isn't registered so: for what takes a key only while the user has begun something with it that
    /// comes before all else, as Escape with text selected (feature 0048, AC-6a).
    /// </summary>
    IDisposable RegisterFirst(KeyChord chord, Func<bool> handler) => Register(chord, handler);

    /// <summary>Calls <paramref name="released"/> once, when no Shift is down any more, or the window has lost the keys. At once where the platform doesn't tell.</summary>
    void WhenShiftIsUp(Action released)
    {
        ArgumentNullException.ThrowIfNull(released);
        released();
    }

    /// <summary>
    /// Whether the key pressed last is held and has been pressed again by that alone. For what a held key must not answer (feature 0041, D-37); a handler
    /// is called for each repeat as for the first press.
    /// </summary>
    bool IsRepeat { get; }

    /// <summary>
    /// The chord as this platform writes it on a key cap: "Ctrl K" on Linux and Windows, "\u2318K" on macOS
    /// (ADR 0003, amendment of 2026-11-30).
    /// </summary>
    string Describe(KeyChord chord);
}
