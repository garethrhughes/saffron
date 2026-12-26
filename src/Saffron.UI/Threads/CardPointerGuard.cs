using Saffron.Contracts.Input;

namespace Saffron.UI.Threads;

/// <summary>
/// Feature 0027, round 2 (infosec L-1): a card that waits for the user ignores a pointer press until a short while after it is
/// painted where it was bound or brought into view, so a click aimed at whatever was under the pointer before the card moved there does not
/// answer it. A key press waits as long (feature 0044): it can have been typed ahead, for what had the keyboard before the card's button did. It waits from when
/// the card is painted in view, or a button of it gets the keyboard otherwise than by the user's own move; and a key that is held never counts (D-19).
/// </summary>
/// <param name="presses">How long ago the press now handled was made: one made before the wait was over doesn't count, however late the window gets to it; and when the card was painted.</param>
public sealed class CardPointerGuard(TimeProvider time, IPressTiming presses)
{
    /// <summary>
    /// 400 ms. The reveal lands within a frame or two (a few tens of ms), but a click that was already on its way when the
    /// card moved arrives up to a human reaction time later (about 250 ms), plus the press itself (about 100 ms). Reading a
    /// card and deciding takes well over a second, so a deliberate press is never held back.
    /// </summary>
    public static readonly TimeSpan Length = TimeSpan.FromMilliseconds(400);

    // A timestamp, not the wall clock (round 4, infosec R3-2): a system time set back must not hold presses back. Null until what is guarded has been painted.
    private long? _shownAt;
    private long? _armedFor;
    private int _starts;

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
        Restart();
    }

    /// <summary>
    /// A reveal moved the card under the pointer: the guard starts again, whatever the request. Until the window has painted it there no press counts, and the wait begins
    /// then: laying a card out can take long, and the user still sees what was there before (infosec M-1 over the links).
    /// </summary>
    public void Restart()
    {
        _shownAt = null;
        int start = ++_starts;
        presses.AfterPaint(() =>
        {
            if (start == _starts)
            {
                _shownAt = time.GetTimestamp();
            }
        });
    }

    /// <summary>Whether a key press on the card's button counts: as a pointer's does, and not one held since it was pressed somewhere else (feature 0044).</summary>
    public bool AcceptsKeyPress() => presses is not IKeyboardService { IsRepeat: true } && AcceptsPointerPress();

    /// <summary>True when the press handled now was made once the guard had passed since the card was first painted for its request; false before that.</summary>
    public bool AcceptsPointerPress() => _armedFor is not null && _shownAt is { } shown && time.GetElapsedTime(shown) - presses.PressAge >= Length;
}
