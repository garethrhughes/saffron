using System.Text;
using Saffron.Contracts.Shells;

namespace Saffron.Platform.Linux.Terminal;

/// <summary>GDK's key values as a shell's keys (gdkkeysyms.h).</summary>
internal static class TerminalKeyMap
{
    public const uint Menu = 0xff67;

    // What a keyboard of the PC's kind says for the key left of 1 (evdev's KEY_GRAVE, and X's eight).
    private const uint KeyLeftOf1 = 49;
    private const uint DeadGrave = 0xfe50;

    private const uint IsoLeftTab = 0xfe20;
    private const uint F1 = 0xffbe;
    private const uint F20 = 0xffd1;
    private const uint Keypad0 = 0xffb0;
    private const uint Keypad9 = 0xffb9;
    private const uint FirstOfNoCharacter = 0xfd00;
    private const uint UnicodeKey = 0x01000000;

    /// <summary>The key, or null for one a terminal has no use for: a modifier alone, a dead key, a key that turns the sound up.</summary>
    /// <param name="character">What the key types (<c>gdk_keyval_to_unicode</c>), or 0.</param>
    public static ShellKey? KeyOf(uint keyValue, uint character, bool shift, bool alt, bool control)
    {
        ShellModifiers modifiers = (shift || keyValue == IsoLeftTab ? ShellModifiers.Shift : 0) | (alt ? ShellModifiers.Alt : 0) | (control ? ShellModifiers.Control : 0);
        if (NameOf(keyValue) is { } name)
        {
            return ShellKey.Of(name, modifiers);
        }

        // The function keys' range has no character; a control character is a named key's.
        return keyValue is >= FirstOfNoCharacter and < UnicodeKey || !Rune.IsValid(character) || Rune.IsControl(new Rune(character)) || character == 0
            ? null
            : ShellKey.Of(new Rune(character).ToString(), modifiers);
    }

    /// <summary>
    /// Ctrl and the key left of 1, the way out of the shell by keyboard (AC-10): "`" is there in few layouts. By its place whatever it types, but not where Ctrl with that character is a shell's
    /// (Portuguese's "\" is Ctrl+\, which stops a program): there Ctrl+Shift+T is the way out. By its value where "`" is a dead key, wherever that is.
    /// </summary>
    /// <param name="keyValue">What the key types in the user's own layout.</param>
    public static bool IsWayOut(uint keyValue, uint character, uint keycode, ShellModifiers modifiers) =>
        modifiers == ShellModifiers.Control && (keyValue == DeadGrave || (keycode == KeyLeftOf1 && !HasControlCode(character)));

    /// <summary>Whether a press of the middle button is the shell's: a program's that has the mouse, or, with Shift or without such a program, a paste, which the desktop can turn off.</summary>
    public static bool IsMiddleOurs(ShellMouseReports reports, ShellModifiers modifiers, bool isPasteOn) => isPasteOn || (reports != ShellMouseReports.None && !modifiers.HasFlag(ShellModifiers.Shift));

    // Those Ctrl makes a control code of, as xterm has them.
    private static bool HasControlCode(uint character) => character is ' ' or '/' or (>= '2' and <= '8') or (>= '?' and <= '_') or (>= 'a' and <= '~');

    /// <summary>A key that is pressed with others and is none by itself.</summary>
    public static bool IsModifier(uint keyValue) => keyValue is (>= 0xffe1 and <= 0xffee) or (>= 0xfe01 and <= 0xfe13) or 0xff7e or 0xff7f;

    private static ShellKeyName? NameOf(uint keyValue) => keyValue switch
    {
        0xff0d => ShellKeyName.Enter,
        0xff09 or IsoLeftTab => ShellKeyName.Tab,
        0xff08 => ShellKeyName.Backspace,
        0xff1b => ShellKeyName.Escape,
        0xff52 or 0xff97 => ShellKeyName.Up,
        0xff54 or 0xff99 => ShellKeyName.Down,
        0xff51 or 0xff96 => ShellKeyName.Left,
        0xff53 or 0xff98 => ShellKeyName.Right,
        0xff50 or 0xff95 => ShellKeyName.Home,
        0xff57 or 0xff9c => ShellKeyName.End,
        0xff55 or 0xff9a => ShellKeyName.PageUp,
        0xff56 or 0xff9b => ShellKeyName.PageDown,
        0xff63 or 0xff9e => ShellKeyName.Insert,
        0xffff or 0xff9f => ShellKeyName.Delete,
        >= F1 and <= F20 => ShellKeyName.F1 + (int)(keyValue - F1),
        >= Keypad0 and <= Keypad9 => ShellKeyName.Keypad0 + (int)(keyValue - Keypad0),
        0xffac or 0xffae => ShellKeyName.KeypadDecimal,
        0xffaf => ShellKeyName.KeypadDivide,
        0xffaa => ShellKeyName.KeypadMultiply,
        0xffad => ShellKeyName.KeypadSubtract,
        0xffab => ShellKeyName.KeypadAdd,
        0xff8d => ShellKeyName.KeypadEnter,
        _ => null,
    };
}

/// <summary>
/// Whether a key's press is this shell's: a key held down since before the shell had the keys keeps coming, and the Return that answered a question must not run what is on the shell's line.
/// </summary>
internal sealed class HeldKeys
{
    private readonly HashSet<uint> _here = [];

    /// <param name="isRepeat">The key was down already.</param>
    public bool IsOurs(uint keycode, bool isRepeat)
    {
        if (!isRepeat)
        {
            _here.Add(keycode);
        }

        return _here.Contains(keycode);
    }

    /// <summary>A key was let go of: whether its press was this shell's.</summary>
    public bool Released(uint keycode) => _here.Remove(keycode);

    /// <summary>The keys went elsewhere.</summary>
    public void Forget() => _here.Clear();
}
