namespace Saffron.Platform.Linux.Terminal;

/// <summary>What is half typed in a terminal and whose the keys are: all of it one shell's, and gone with that shell or with the keys. No GTK in it, so it can be tested without a display.</summary>
internal sealed class TerminalTyping
{
    private readonly HeldKeys _held = new();
    private readonly List<string> _committed = [];
    private bool _isFiltering;
    private bool _isForgetting;

    /// <summary>The user is typing here.</summary>
    public bool HasKeys { get; private set; }

    /// <summary>What an input method has so far; empty for nothing.</summary>
    public string PreEdit { get; private set; } = string.Empty;

    public void Enter() => HasKeys = true;

    /// <summary>The keys went elsewhere.</summary>
    /// <param name="reset">Has the input method drop what it has. What it commits for a farewell was not finished by the user, and is nobody's.</param>
    public void Leave(Action reset)
    {
        HasKeys = false;
        Forget(reset);
    }

    /// <summary>Another shell comes: what was half typed was for the one before, and a key still held is not for the next.</summary>
    /// <param name="reset">As for <see cref="Leave"/>.</param>
    public void Forget(Action reset)
    {
        ArgumentNullException.ThrowIfNull(reset);
        _isForgetting = true;
        reset();
        _isForgetting = false;
        _held.Forget();
        _committed.Clear();
        PreEdit = string.Empty;
    }

    /// <inheritdoc cref="HeldKeys.IsOurs"/>
    public bool IsOurs(uint keycode, bool isRepeat) => _held.IsOurs(keycode, isRepeat);

    /// <summary>
    /// A key was let go of. An input method hears nothing of one that was pressed elsewhere: what it made of the Escape that closed the menu would be typed here (feature 0047,
    /// H-S14). A modifier is no text, and the method counts on hearing of each.
    /// </summary>
    /// <param name="tellMethod">Has the input method hear of it.</param>
    public void Released(uint keycode, uint keyValue, Action tellMethod)
    {
        ArgumentNullException.ThrowIfNull(tellMethod);
        if (_held.Released(keycode) || TerminalKeyMap.IsModifier(keyValue))
        {
            tellMethod();
        }
    }

    public void Compose(string? preEdit) => PreEdit = _isForgetting ? string.Empty : preEdit ?? string.Empty;

    /// <summary>The input method made text. Gives what is to be typed now: null for what comes of the key being filtered, and for what comes after the keys have left.</summary>
    public string? Commit(string text)
    {
        if (_isFiltering)
        {
            _committed.Add(text);
            return null;
        }

        return HasKeys && !_isForgetting ? text : null;
    }

    /// <summary>Lets the input method have a key.</summary>
    /// <returns>Whether it took it, and what it made of it, or null.</returns>
    public (bool IsTaken, string? Made) Filter(Func<bool> filter)
    {
        ArgumentNullException.ThrowIfNull(filter);
        _committed.Clear();
        _isFiltering = true;
        bool isTaken = filter();
        _isFiltering = false;
        string? made = _committed.Count > 0 ? string.Concat(_committed) : null;
        _committed.Clear();
        return (isTaken, made);
    }

    /// <summary>Its type alone: never what the user typed.</summary>
    public override string ToString() => nameof(TerminalTyping);
}
