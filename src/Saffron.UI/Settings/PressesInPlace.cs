using Saffron.Contracts.Input;
using Saffron.UI.Threads;

namespace Saffron.UI.Settings;

/// <summary>
/// For buttons that come where others were (feature 0043): a press meant for the one doesn't count for the other. Whether a press counts is settled as it begins: not when
/// the buttons there are now hadn't been in view for a moment, nor for a key that is only still held, as the keyboard goes on to the next button.
/// </summary>
internal sealed class PressesInPlace
{
    private readonly IKeyboardService _keyboard;
    private readonly CardPointerGuard _guard;
    private (object Button, bool Counts)? _press;

    public PressesInPlace(TimeProvider time, IKeyboardService keyboard)
    {
        _keyboard = keyboard;
        _guard = new CardPointerGuard(time, keyboard);
        _guard.Arm(0);
    }

    /// <summary>The buttons are others, or elsewhere. What began before that is forgotten.</summary>
    public void Restart()
    {
        _press = null;
        _guard.Restart();
    }

    /// <summary>Whether a press that begins or ends now counts, for a button that asks itself (<see cref="Controls.ContentButton.AcceptsPointerPress"/>).</summary>
    public bool Accepts(bool isPointer) => _guard.AcceptsPointerPress() && (isPointer || !_keyboard.IsRepeat);

    public void Began(object button, bool isPointer) => _press = (button, Accepts(isPointer));

    /// <summary>The press is made: whether it counts. Where the platform doesn't tell of its beginning, its end is all there is.</summary>
    public bool Counts(object button)
    {
        bool counts = _press is { } press && press.Button.Equals(button) ? press.Counts : _guard.AcceptsPointerPress();
        _press = null;
        return counts;
    }
}
