using Saffron.Contracts.Input;
using Saffron.Core.Input;

namespace Saffron.Platform.Linux.Input;

/// <summary>Translates GDK key values to <see cref="KeyChord"/>s and writes chords the way Linux key caps do.</summary>
public static class Gtk4KeyMap
{
    // GDK key values (gdkkeysyms.h). Letters and digits are their Latin-1 code points.
    private const uint Return = 0xff0d;
    private const uint KeypadEnter = 0xff8d;
    private const uint Escape = 0xff1b;
    private const uint Tab = 0xff09;
    private const uint IsoLeftTab = 0xfe20;
    private const uint HomeKey = 0xff50;
    private const uint EndKey = 0xff57;
    private const uint PageUpKey = 0xff55;
    private const uint PageDownKey = 0xff56;
    private const uint LeftKey = 0xff51;
    private const uint UpKey = 0xff52;
    private const uint RightKey = 0xff53;
    private const uint DownKey = 0xff54;
    private const uint KeypadLeft = 0xff96;
    private const uint KeypadUp = 0xff97;
    private const uint KeypadRight = 0xff98;
    private const uint KeypadDown = 0xff99;
    private const uint SpaceKey = 0x20;
    private const uint KeypadSpace = 0xff80;
    private const uint DeleteKey = 0xffff;
    private const uint KeypadDelete = 0xff9f;
    private const uint MenuKey = 0xff67;
    private const uint F10Key = 0xffc7;

    /// <summary>Key names Saffron.Contracts has no constant for yet: the keys that move a list.</summary>
    public const string PageUp = "PageUp";
    public const string PageDown = "PageDown";
    public const string Home = "Home";
    public const string End = "End";

    /// <summary>The keys that move within a keyboard stop (feature 0005, section 10.4; <see cref="ContainersAreNotKeyboardStops"/>).</summary>
    public const string Up = "Up";
    public const string Down = "Down";
    public const string Left = "Left";
    public const string Right = "Right";
    public const string Space = KeyNames.Space;

    // ` where it waits for a letter to stand on.
    private const uint DeadGrave = 0xfe50;

    /// <summary>The return key as a key cap draws it on Linux and Windows, beside the modifier's word.</summary>
    public const string ReturnGlyph = "\u21b5";

    /// <summary>The chord for a key press, or null for a key Saffron has no name for (a bare modifier, a function key, ...).</summary>
    public static KeyChord? ToChord(uint keyValue, bool control, bool shift, bool alt)
    {
        string? key = keyValue switch
        {
            Return or KeypadEnter => KeyNames.Enter,
            Escape => KeyNames.Escape,
            Tab or IsoLeftTab => KeyNames.Tab,
            PageUpKey => PageUp,
            PageDownKey => PageDown,
            HomeKey => Home,
            EndKey => End,
            UpKey or KeypadUp => Up,
            DownKey or KeypadDown => Down,
            LeftKey or KeypadLeft => Left,
            RightKey or KeypadRight => Right,
            SpaceKey or KeypadSpace => Space,
            DeleteKey or KeypadDelete => KeyNames.Delete,
            MenuKey => KeyNames.Menu,
            F10Key => KeyNames.F10,
            >= 'a' and <= 'z' => ((char)(keyValue - 'a' + 'A')).ToString(),
            '`' or DeadGrave => "`",
            (>= 'A' and <= 'Z') or (>= '0' and <= '9') => ((char)keyValue).ToString(),
            _ => null,
        };
        if (key is null)
        {
            return null;
        }

        KeyModifiers modifiers = (control ? KeyModifiers.Primary : KeyModifiers.None)
            | (shift ? KeyModifiers.Shift : KeyModifiers.None)
            | (alt ? KeyModifiers.Alt : KeyModifiers.None);
        return new KeyChord(modifiers, key);
    }

    /// <summary>"Ctrl K", "Ctrl Shift P": Linux shows and uses Ctrl (ADR 0003, amendment of 2026-11-30).</summary>
    public static string Describe(KeyChord chord)
    {
        chord = KeyCapText.Resolve(chord, KeyCapStyle.Words);
        return KeyCapText.Describe(chord.Key == KeyNames.Enter && chord.Modifiers != KeyModifiers.None ? chord with { Key = ReturnGlyph } : chord, KeyCapStyle.Words);
    }
}
