using Saffron.Contracts.Input;
using Saffron.Contracts.Shells;
using Saffron.UI.Threads;

namespace Saffron.UI.Terminal;

/// <summary>
/// A command that Saffron has put on a shell's prompt runs only by a Return made once the user could read it there (feature 0045, AC-15; infosec over stream C, P-1): the second
/// Return of a double press, or one meant for whatever had the keyboard before, is dropped. It waits from when the command is painted while the user has the keys, as
/// <see cref="CardPointerGuard"/> does, and until a new press: one that was dropped doesn't count by being held on.
/// </summary>
public sealed class PlacedReturn(TimeProvider time, IKeyboardService keyboard)
{
    // A program in the background can print without end: from here on its pictures no longer put off the Return.
    private static readonly TimeSpan MostPutOff = TimeSpan.FromSeconds(2);

    private readonly CardPointerGuard _guard = new(time, keyboard);
    private bool _isArmed;
    private bool _isPainted;
    private bool _awaitsPicture;
    private bool _putsOff;
    private bool _wasAtEnd = true;
    private long _since;
    private long _count;

    /// <summary>A text was put on the prompt.</summary>
    public void Arm()
    {
        _isArmed = true;
        _guard.Arm(++_count);
        (_awaitsPicture, _putsOff, _since) = (true, true, time.GetTimestamp());
    }

    /// <summary>The user has the keys in the shell.</summary>
    public void KeysCame()
    {
        if (_isArmed)
        {
            _guard.Restart();
        }
    }

    /// <summary>The shell is in a new view, which has shown nothing yet.</summary>
    public void ViewMade() => (_isPainted, _awaitsPicture) = (false, true);

    /// <summary>A new picture of the shell is on the screen. The first after the text was put there can be the one that shows it, or one that was on its way: those after it begin the wait again too, until the user types.
    /// So does the one with which the user comes back to the prompt, by whatever way: they see the command only then (infosec, IS-13).</summary>
    /// <param name="isAtEnd">The end of what was printed is in it, where the prompt is.</param>
    public void Painted(bool isAtEnd)
    {
        _isPainted = true;
        bool isBack = isAtEnd && !_wasAtEnd;
        _wasAtEnd = isAtEnd;
        if (_isArmed && (isBack || _awaitsPicture || (_putsOff && !_guard.AcceptsPointerPress() && time.GetElapsedTime(_since) < MostPutOff)))
        {
            _awaitsPicture = false;
            _guard.Restart();
        }
    }

    /// <summary>Whether the shell gets the key: every one but a Return that comes too early, or while the prompt is out of view, as the user has scrolled (infosec, IS-13).</summary>
    public bool Takes(ShellKey key, bool isAtEnd)
    {
        if (!_isArmed)
        {
            return true;
        }

        bool isRead = _isPainted && _guard.AcceptsKeyPress();
        if (!IsReturn(key))
        {
            // The user edits what they have read, or can see: what that prints is no new command. A double press has no such key between.
            _awaitsPicture &= !isRead;
            _putsOff &= _awaitsPicture;
            return true;
        }

        // The picture with the prompt may have come and not be on the screen yet: the last one painted counts too (infosec, L-3).
        if (!isAtEnd || !_wasAtEnd)
        {
            _guard.Restart();
            return false;
        }

        _isArmed = !isRead;
        return isRead;
    }

    // Ctrl+J and Ctrl+M are Return to a terminal, and an input method can give the character itself.
    private static bool IsReturn(ShellKey key) =>
        key.Name is ShellKeyName.Enter or ShellKeyName.KeypadEnter
        || (key.Name == ShellKeyName.Character
            && (key.Text.AsSpan().ContainsAny('\r', '\n') || (key.Modifiers.HasFlag(ShellModifiers.Control) && key.Text is ("j" or "J" or "m" or "M"))));
}
