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
    /// <param name="isPrompt">Whether bracketed paste is on now: then this Return leaves a prompt, which has to be seen to be left and to come back.</param>
    public void Given(string bytes, bool isPrompt)
    {
        if (bytes is Return or Interrupt)
        {
            _isTyped = false;
            _isEntered = true;
            _wasLeft = !isPrompt;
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
