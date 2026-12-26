namespace Saffron.Terminal;

/// <summary>
/// (d) of AC-15: whether anything was typed or pasted since the last Return or Ctrl+C, and whether the shell's prompt has come back since. It is known by the shell's own signals, bracketed paste
/// turned off as a command starts and on again with the next prompt, never by time. For the shell's own thread.
/// </summary>
internal sealed class PromptWatch
{
    private const string Return = "\r";
    private const string Interrupt = "\u0003";

    private bool _isTyped;
    private bool _isEntered;
    private bool _wasLeft;

    /// <summary>Nothing of the user's is on the line, as far as what they gave and what the shell said tell.</summary>
    public bool IsEmptyLine => !_isTyped && !_isEntered;

    /// <summary>Something is on the line that nobody has entered yet: waiting won't change it.</summary>
    public bool IsTyped => _isTyped;

    /// <summary>The user's key, text or mouse, as the bytes it is written as.</summary>
    /// <param name="isPrompt">Whether bracketed paste is on now, as at a prompt.</param>
    public void Given(string bytes, bool isPrompt)
    {
        if (bytes == Return)
        {
            // From here a prompt has to be seen to be left and to come back, also when none is there now: the one that is on its way may be the one that takes this Return.
            _isTyped = false;
            _isEntered = true;
            _wasLeft = false;
        }
        else if (bytes == Interrupt)
        {
            // Given to a program, it leaves nothing for the prompt that comes next, which is then empty; given at a prompt, that prompt has to be left.
            _isTyped = false;
            _wasLeft = !isPrompt && (_wasLeft || !_isEntered);
            _isEntered = true;
        }
        else if (bytes.Length > 0)
        {
            Typed();
        }
    }

    /// <summary>A paste, or a command put on the prompt: never an empty line, whatever is in it.</summary>
    public void Typed() => _isTyped = true;

    public void BracketedPasteSet(bool isOn)
    {
        if (!isOn)
        {
            _wasLeft = true;
        }
        else if (_wasLeft)
        {
            _isEntered = false;
        }
    }
}
