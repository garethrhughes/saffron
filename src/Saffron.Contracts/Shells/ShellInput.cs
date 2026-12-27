namespace Saffron.Contracts.Shells;

/// <summary>The keys as they are on the keyboard: Control is Control on every system, never Command (compare <see cref="Input.KeyModifiers"/>).</summary>
[Flags]
public enum ShellModifiers
{
    None = 0,
    Shift = 1,
    Alt = 2,
    Control = 4,
}

/// <summary>A key a terminal has a code for. <see cref="Character"/>: a key that types <see cref="ShellKey.Text"/>.</summary>
public enum ShellKeyName
{
    Character,
    Enter, Tab, Backspace, Escape,
    Up, Down, Left, Right, Home, End, PageUp, PageDown, Insert, Delete,
    F1, F2, F3, F4, F5, F6, F7, F8, F9, F10, F11, F12, F13, F14, F15, F16, F17, F18, F19, F20,
    Keypad0, Keypad1, Keypad2, Keypad3, Keypad4, Keypad5, Keypad6, Keypad7, Keypad8, Keypad9,
    KeypadDecimal, KeypadDivide, KeypadMultiply, KeypadSubtract, KeypadAdd, KeypadEnter,
}

/// <summary>
/// A key pressed, or repeated by being held; releases aren't sent. The engine turns it into the bytes the running program expects at that point. With Num Lock off a keypad key is
/// given by what it then is (<see cref="ShellKeyName.Home"/>).
/// </summary>
/// <param name="Text">For <see cref="ShellKeyName.Character"/>: the one character the key types in the user's layout, Shift already in it ("a", "A", "@", " "). Else empty.</param>
public readonly record struct ShellKey(ShellKeyName Name, string Text, ShellModifiers Modifiers)
{
    public static ShellKey Of(ShellKeyName name, ShellModifiers modifiers = ShellModifiers.None) => new(name, string.Empty, modifiers);

    public static ShellKey Of(string character, ShellModifiers modifiers = ShellModifiers.None) => new(ShellKeyName.Character, character, modifiers);

    /// <summary>
    /// Shift alone with Page Up, Page Down, Home or End (DQ-399): it scrolls the view while the program uses the ordinary screen, and is the program's on the alternate one. Which of the two is so
    /// is the engine's to say, in the key's own turn: a view knows only the screen it drew last.
    /// </summary>
    public bool Scrolls => Modifiers == ShellModifiers.Shift && Name is ShellKeyName.PageUp or ShellKeyName.PageDown or ShellKeyName.Home or ShellKeyName.End;

    /// <summary>Its type alone: a log or an exception must never hold what the user typed.</summary>
    public override string ToString() => nameof(ShellKey);
}

public enum ShellMouseAction
{
    Press,
    Release,

    /// <summary>The pointer is over another cell, with or without a button.</summary>
    Move,
}

public enum ShellMouseButton { None, Left, Middle, Right }

/// <param name="Column">From 0, of the frame shown.</param>
/// <param name="Row">From 0, the screen's top row.</param>
public readonly record struct ShellMouse(ShellMouseAction Action, ShellMouseButton Button, int Column, int Row, ShellModifiers Modifiers);

/// <summary>What a paste came to (AC-14).</summary>
public abstract record ShellPasteResult;

/// <summary>It is in the queue with the user's keys.</summary>
public sealed record ShellPasted : ShellPasteResult;

/// <summary>Nothing was sent: the program would take a line end in it as Return, so the user reads the text and answers first (<see cref="IShellScreens.ConfirmPasteAsync"/>).</summary>
/// <param name="Id">Good once, for this text and the program that had the terminal then.</param>
/// <param name="Text">Exactly what would be sent, already cleaned, a last line end included. The clipboard's (confidential).</param>
public sealed record ShellPasteAsks(string Id, string Text) : ShellPasteResult
{
    /// <summary>Its name alone: a log or an exception must never hold the text.</summary>
    public override string ToString() => nameof(ShellPasteAsks);
}

/// <summary>Nothing was sent.</summary>
public sealed record ShellPasteRefused(ShellPasteRefusal Reason) : ShellPasteResult;

public enum ShellPasteRefusal
{
    /// <summary>Nothing is left of it once cleaned. The page says nothing.</summary>
    Empty,

    /// <summary>Over <see cref="ShellLimits.MostPasteCharacters"/>.</summary>
    TooLong,

    /// <summary>What was pasted before still waits for the program to read it, and with this it would be over <see cref="ShellLimits.MostWaitingPasteCharacters"/>.</summary>
    TooMuchWaiting,

    /// <summary>The shell has ended, or its tab is gone.</summary>
    Ended,

    /// <summary>For <see cref="IShellScreens.ConfirmPasteAsync"/>: another program has the terminal than when it was asked, or the question is no longer held.</summary>
    ProgramChanged,
}
