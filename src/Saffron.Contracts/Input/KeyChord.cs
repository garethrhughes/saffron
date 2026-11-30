namespace Saffron.Contracts.Input;

/// <summary>Modifier keys of a shortcut. <see cref="Primary"/> is Ctrl on Linux and Windows and Command on macOS (ADR 0003).</summary>
[Flags]
public enum KeyModifiers
{
    None = 0,
    Primary = 1,
    Shift = 2,
    Alt = 4,
}

/// <summary>
/// A key with its modifiers. <paramref name="Key"/> is the upper-case letter or digit, or one of the names in
/// <see cref="KeyNames"/>.
/// </summary>
public sealed record KeyChord(KeyModifiers Modifiers, string Key);

/// <summary>Names for the keys that are not a single character.</summary>
public static class KeyNames
{
    public const string Enter = "Enter";
    public const string Escape = "Escape";
    public const string Tab = "Tab";
}
