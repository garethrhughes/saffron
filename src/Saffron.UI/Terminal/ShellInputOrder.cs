namespace Saffron.UI.Terminal;

/// <summary>
/// Keeps what the user does in a shell in the order they did it, while a paste is under way (feature 0045, AC-14): the clipboard belongs to another program, which can take its time, and a Return
/// typed after the paste must not get there first. What was typed after a paste that isn't made goes with it: on a line without the pasted text, a Return would run something else. UI thread only.
/// </summary>
public sealed class ShellInputOrder
{
    private readonly Queue<Action> _behind = new();
    private object? _paste;

    public bool IsPasting => _paste is not null;

    /// <summary>Does it now, or once the paste under way is made.</summary>
    public void Do(Action act)
    {
        ArgumentNullException.ThrowIfNull(act);
        if (IsPasting)
        {
            _behind.Enqueue(act);
        }
        else
        {
            act();
        }
    }

    /// <summary>A paste begins. What it gives back names it to <see cref="End"/>.</summary>
    public object Begin() => _paste = new object();

    /// <summary>The paste came to its end. False when it was given up before.</summary>
    /// <param name="goesOn">What was typed after it is done now; else it is dropped.</param>
    public bool End(object paste, bool goesOn)
    {
        if (!ReferenceEquals(_paste, paste))
        {
            return false;
        }

        _paste = null;
        if (!goesOn)
        {
            _behind.Clear();
        }

        // One of them can be the next paste.
        while (!IsPasting && _behind.TryDequeue(out Action? act))
        {
            act();
        }

        return true;
    }

    /// <summary>Gives up the paste under way, and what was typed after it.</summary>
    public void GiveUp()
    {
        _paste = null;
        _behind.Clear();
    }
}
