namespace Saffron.UI.Threads;

/// <summary>
/// Feature 0027, round 2 (infosec L-1): a card that waits for the user ignores a pointer press for a short while after it is
/// bound or brought into view, so a click aimed at whatever was under the pointer before the card moved there does not
/// answer it. Keyboard activation of a focused button is not guarded (D-19: only a focused button answers from the keys,
/// and focus never jumps to a card by itself).
/// </summary>
/// <param name="pressAge">How long ago the press now handled was made (<c>IKeyboardService.PressAge</c>): one made before the wait was over doesn't count, however late the window gets to it.</param>
public sealed class CardPointerGuard(TimeProvider time, Func<TimeSpan>? pressAge = null)
{
    /// <summary>
    /// 400 ms. The reveal lands within a frame or two (a few tens of ms), but a click that was already on its way when the
    /// card moved arrives up to a human reaction time later (about 250 ms), plus the press itself (about 100 ms). Reading a
    /// card and deciding takes well over a second, so a deliberate press is never held back.
    /// </summary>
    public static readonly TimeSpan Length = TimeSpan.FromMilliseconds(400);

    // A timestamp, not the wall clock (round 4, infosec R3-2): a system time set back must not hold presses back.
    private long _armedAt;
    private long? _armedFor;

    /// <summary>
    /// The card's view was bound for <paramref name="request"/>: the guard starts, unless it already started for that request
    /// (round 3: a rebind, or a "more waiting" update of the same request, does not move the card under the pointer).
    /// </summary>
    public void Arm(long request)
    {
        if (_armedFor == request)
        {
            return;
        }

        _armedFor = request;
        _armedAt = time.GetTimestamp();
    }

    /// <summary>A reveal moved the card under the pointer: the guard starts again, whatever the request.</summary>
    public void Restart() => _armedAt = time.GetTimestamp();

    /// <summary>True when the press handled now was made once the guard had passed since the card was first bound for its request; false before it was bound.</summary>
    public bool AcceptsPointerPress() => _armedFor is not null && time.GetElapsedTime(_armedAt) - (pressAge?.Invoke() ?? TimeSpan.Zero) >= Length;
}
