namespace Saffron.UI.Terminal;

/// <summary>What an act that waits for a paste is, for when the paste isn't made.</summary>
public enum ShellWaiting
{
    /// <summary>Keys, text and pastes: meant to follow the paste, so dropped with it, and the user is told.</summary>
    Typed,

    /// <summary>The mouse and the wheel: dropped.</summary>
    Pointed,

    /// <summary>The end of something the program saw begin: always done.</summary>
    Ends,
}

/// <summary>
/// Keeps what the user does in a shell in the order they did it, while a paste is under way (feature 0045, AC-14): the clipboard belongs to another program, which can take its time, and a Return
/// typed after the paste must not get there first. What was typed after a paste that isn't made goes with it: on a line without the pasted text, a Return would run something else. UI thread only.
/// </summary>
public sealed class ShellInputOrder
{
    private readonly Queue<(Action Act, ShellWaiting Kind)> _behind = new();
    private object? _paste;

    public bool IsPasting => _paste is not null;

    /// <summary>Does it now, or once the paste under way is made.</summary>
    public void Do(ShellWaiting kind, Action act)
    {
        ArgumentNullException.ThrowIfNull(act);
        if (IsPasting)
        {
            _behind.Enqueue((act, kind));
        }
        else
        {
            act();
        }
    }

    /// <summary>A paste begins. What it gives back names it to <see cref="End"/>.</summary>
    public object Begin() => _paste = new object();

    /// <summary>The paste came to its end. False when it was given up before.</summary>
    /// <param name="goesOn">What was done after it is done now; else it is dropped.</param>
    /// <param name="isTypingDropped">Something typed was among it.</param>
    public bool End(object paste, bool goesOn, out bool isTypingDropped)
    {
        isTypingDropped = false;
        if (!ReferenceEquals(_paste, paste))
        {
            return false;
        }

        if (!goesOn)
        {
            isTypingDropped = GiveUp();
            return true;
        }

        _paste = null;

        // One of them can be the next paste.
        while (!IsPasting && _behind.TryDequeue(out (Action Act, ShellWaiting Kind) next))
        {
            next.Act();
        }

        return true;
    }

    /// <summary>Gives up the paste under way, and what was done after it. True when something typed was among it.</summary>
    public bool GiveUp()
    {
        _paste = null;
        bool isTypingDropped = false;
        while (_behind.TryDequeue(out (Action Act, ShellWaiting Kind) next))
        {
            if (next.Kind == ShellWaiting.Ends)
            {
                next.Act();
            }

            isTypingDropped |= next.Kind == ShellWaiting.Typed;
        }

        return isTypingDropped;
    }
}
