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

    /// <summary>Key names Saffron.Contracts has no constant for yet: the keys that move a list.</summary>
    public const string PageUp = "PageUp";
    public const string PageDown = "PageDown";
    public const string Home = "Home";
    public const string End = "End";

    /// <summary>The return key as a key cap draws it on Linux and Windows, beside the modifier's word.</summary>
    public const string ReturnGlyph = "\u21b5";

    /// <summary>The chord for a key press, or null for a key Saffron has no name for (a bare modifier, an arrow, ...).</summary>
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
            >= 'a' and <= 'z' => ((char)(keyValue - 'a' + 'A')).ToString(),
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
    public static string Describe(KeyChord chord) =>
        KeyCapText.Describe(chord.Key == KeyNames.Enter && chord.Modifiers != KeyModifiers.None ? chord with { Key = ReturnGlyph } : chord, KeyCapStyle.Words);
}
