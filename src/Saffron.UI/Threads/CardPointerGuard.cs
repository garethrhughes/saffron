namespace Saffron.UI.Threads;

/// <summary>
/// Feature 0027, round 2 (infosec L-1): a card that waits for the user ignores a pointer press for a short while after it is
/// bound or brought into view, so a click aimed at whatever was under the pointer before the card moved there does not
/// answer it. Keyboard activation of a focused button is not guarded (D-19: only a focused button answers from the keys,
/// and focus never jumps to a card by itself).
/// </summary>
public sealed class CardPointerGuard(TimeProvider time)
{
    /// <summary>
    /// 400 ms. The reveal lands within a frame or two (a few tens of ms), but a click that was already on its way when the
    /// card moved arrives up to a human reaction time later (about 250 ms), plus the press itself (about 100 ms). Reading a
    /// card and deciding takes well over a second, so a deliberate press is never held back.
    /// </summary>
    public static readonly TimeSpan Length = TimeSpan.FromMilliseconds(400);

    private DateTimeOffset _armedAt = time.GetUtcNow();

    /// <summary>The card was bound or brought into view: the guard starts again.</summary>
    public void Arm() => _armedAt = time.GetUtcNow();

    /// <summary>True once the guard has passed since the card last moved under the pointer.</summary>
    public bool AcceptsPointerPress() => time.GetUtcNow() - _armedAt >= Length;
}
