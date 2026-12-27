using Saffron.Contracts.Input;
using Saffron.Contracts.Shells;

namespace Saffron.UI.Terminal;

/// <summary>What a key pressed in a shell is for.</summary>
public enum ShellKeyUse
{
    /// <summary>It is the running program's.</summary>
    Shell,
    Copy,
    Paste,

    /// <summary>To the composer.</summary>
    Leave,

    /// <summary>The terminal's menu, at the cursor (DQ-400).</summary>
    Menu,

    /// <summary>Another of Saffron's, or none: never the program's.</summary>
    Saffron,
}

/// <summary>Which keys a shell doesn't get (feature 0045, AC-10; DQ-6): Ctrl+Shift with a letter, Ctrl+` and the Menu key. Every other one it does; but one that <see cref="ShellKey.Scrolls"/> only while a program has the whole screen.</summary>
public static class ShellKeys
{
    /// <summary>As the menu names them.</summary>
    public static readonly KeyChord CopyChord = new(KeyModifiers.Primary | KeyModifiers.Shift, "C");
    public static readonly KeyChord PasteChord = new(KeyModifiers.Primary | KeyModifiers.Shift, "V");

    private const ShellModifiers SaffronModifiers = ShellModifiers.Control | ShellModifiers.Shift;

    /// <param name="key">Its text is the letter of the layout, in either case; from a layout with no Latin letters, that of the Latin one.</param>
    public static ShellKeyUse UseOf(ShellKey key)
    {
        if (key.Name != ShellKeyName.Character)
        {
            return ShellKeyUse.Shell;
        }

        if (key.Modifiers == ShellModifiers.Control && key.Text == "`")
        {
            return ShellKeyUse.Leave;
        }

        return key.Modifiers != SaffronModifiers || !IsLetter(key.Text) ? ShellKeyUse.Shell : key.Text.ToUpperInvariant() switch
        {
            "C" => ShellKeyUse.Copy,
            "V" => ShellKeyUse.Paste,
            "M" => ShellKeyUse.Menu,
            _ => ShellKeyUse.Saffron,
        };
    }

    /// <summary>Whether a chord pressed while a shell has the keys may be one of the window's own. Any other goes to the shell before the window looks at it.</summary>
    public static bool IsSaffrons(KeyChord? chord) =>
        chord is { Modifiers: KeyModifiers.Primary | KeyModifiers.Shift, Key: { Length: 1 } key } && IsLetter(key);

    private static bool IsLetter(string text) => text is [var only] && char.IsLetter(only);
}
