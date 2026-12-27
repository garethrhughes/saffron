namespace Saffron.Contracts.Input;

/// <summary>Modifier keys of a shortcut. <see cref="Primary"/> is Ctrl on Linux and Windows and Command on macOS (ADR 0003).</summary>
[Flags]
public enum KeyModifiers
{
    None = 0,
    Primary = 1,
    Shift = 2,
    Alt = 4,

    /// <summary>
    /// Shift where <see cref="Primary"/> is Ctrl (Linux and Windows), and nothing on macOS: for a shortcut whose
    /// Ctrl+letter a shell owns, such as Ctrl+D and Ctrl+T. The key cap is the same everywhere in the app, so it
    /// never changes under the user (DELTA-2026-12-01-design-answers.md, item 5). Each platform resolves it.
    /// </summary>
    ShiftWhereCtrl = 8,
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

    /// <summary>The space bar: turns a dialog's checkbox while it has focus (AgentsSheet, DQ-87 simplified).</summary>
    public const string Space = "Space";

    /// <summary>The Delete key (not Backspace): deletes the focused side-panel thread, after asking (DQ-23).</summary>
    public const string Delete = "Delete";

    /// <summary>The key that opens the menu of what the keyboard is on, and, with Shift, the one that does it where there is no such key.</summary>
    public const string Menu = "Menu";
    public const string F10 = "F10";
}
