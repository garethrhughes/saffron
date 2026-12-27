namespace Saffron.Terminal;

/// <summary>
/// (d) of AC-15: whether the shell's line is empty and nothing given to it is still to be run. Known by what the user gave and by the shell's own marks, bracketed paste turned on at each prompt, never
/// by time. For the shell's own thread.
/// </summary>
/// <remarks>
/// <para>
/// One line is followed at a time. It has to begin at a prompt that was seen empty and at rest (<see cref="Saw"/>). Then its one Return is the only thing on its way, and the next prompt says that it was
/// taken. Anything more on its way, whatever it is, and it isn't known which of them a prompt answers: no count of marks can tell, as a program takes any number of line ends and prints marks of its own,
/// bash answers one Ctrl+C with two prompts, and fish 4 turns the marks off and on for a key too.
/// </para>
/// <para>
/// A key can be bound to a function, which may draw a prompt anew or run lines of its own, before the Return after it is taken. So a line with such a key isn't followed either. fish 4 alone says enough to
/// do better: it has marks for its prompts and its commands, and turns the paste's marks off while a function runs. There the line is followed if the shell rests as Return is pressed.
/// </para>
/// <para>
/// Two things end not knowing, and both are the shell seen at rest at its line's editor, with nothing on its way to it. In any shell: the user begins a line at its empty prompt, which came after the last
/// line end given. In fish 4: the user presses Return, whatever is on the line. The prompt before that is not used. A Return pressed while a command runs, or an answer typed to a program, so costs one
/// more command before the shell is used again.
/// </para>
/// </remarks>
/// <param name="isFish">
/// fish 3 turns the marks off by a function it runs before a command, and leaves that out for an empty line, and for the next command after a Ctrl+C that came while it was busy. It turns them on for
/// every prompt all the same. And no fish says anything of a Ctrl+C at its prompt, which only clears the line.
/// </param>
internal sealed class PromptWatch(bool isFish = false)
{
    private const string Return = "\r";
    public const char Interrupt = '\u0003';

    /// <summary>What a shell may take as the end of a line, or run it for: Return, Ctrl+J, and Ctrl+O in bash.</summary>
    private static readonly char[] LineEnds = ['\r', '\n', '\u000f'];

    /// <summary>
    /// Tab, Backspace, Delete, Home, End and the arrows, as the terminal sends them. They can be bound to a function too, but every line has them, and what shells have on them completes, finds and moves.
    /// </summary>
    private static readonly HashSet<string> EditingKeys = new(StringComparer.Ordinal)
    {
        "\t", "\u007f", "\u001b[3~", "\u001b[A", "\u001b[B", "\u001b[C", "\u001b[D", "\u001b[H", "\u001b[F", "\u001bOA", "\u001bOB", "\u001bOC", "\u001bOD", "\u001bOH", "\u001bOF",
    };

    /// <summary>A new shell was given nothing: its first prompt is empty.</summary>
    private Line _line = Line.IsBack;
    private bool _isNew = true;

    /// <summary>A fish that marks its prompts: its first one had its mark. Then a prompt isn't one without it.</summary>
    private bool _marksPrompts;
    private bool _isTyped;

    /// <summary>In fish 4: a key that may run a function was given since the shell was last seen at rest.</summary>
    private bool _hasFunctionKey;

    /// <summary>fish was given a Ctrl+C at its prompt, or may read it there. The line is still the one that was followed, but whether it is cleared isn't said.</summary>
    private bool _isInterrupted;

    /// <summary>The marks went off since what is on its way was given.</summary>
    private bool _wasLeft;

    /// <summary>The marks were turned on since the last line end was given.</summary>
    private bool _isPromptSince;

    /// <summary>In fish 4: there was something on the line that is on its way, so it is run as a command, and that is said.</summary>
    private bool _isCommandAwaited;

    /// <summary>The shell said that it ran a command.</summary>
    private bool _hasRunCommand;

    private enum Line
    {
        /// <summary>It was seen empty at a prompt at rest, and nothing but what was typed since is on it. Or, in fish 4, all that is on it was seen to be there, with nothing on its way.</summary>
        IsKnown,

        /// <summary>One Return, or bash's one Ctrl+C, was given to a known line, and no prompt has come back for it.</summary>
        IsTaken,

        /// <summary>The prompt came back for it, so nothing is to come. It has to be seen before a line begun there is followed.</summary>
        IsBack,

        IsUnknown,
    }

    /// <summary>Nothing of the user's is on the line or on its way, as far as what they gave and what the shell said tell.</summary>
    public bool IsEmptyLine => !_isTyped && !_isInterrupted && _line is Line.IsKnown or Line.IsBack;

    /// <summary>The line is empty, or will be once the shell has taken what it was given: waiting for the shell may help.</summary>
    public bool MayBeEmptySoon => !_isTyped && !_isInterrupted && _line != Line.IsUnknown;

    /// <summary>Before the user's next key: whether it matters that the prompt is looked at, for <see cref="Saw"/>.</summary>
    public bool WantsLook => _line == Line.IsBack || (_line == Line.IsUnknown && _isPromptSince);

    /// <summary>The prompt was seen empty and at rest, with nothing on its way to the shell.</summary>
    public void Saw()
    {
        _line = Line.IsKnown;
        _hasFunctionKey = false;
    }

    /// <summary>
    /// Before these bytes are given: whether it matters that the shell rests, for <see cref="SawRest"/>. Only for a Return, as it is the one that may be followed: what is given between a sight of rest and
    /// the Return would be on its way too.
    /// </summary>
    public bool WantsRest(string bytes) => bytes == Return && _marksPrompts && (_line != Line.IsKnown || _hasFunctionKey);

    /// <summary>fish 4 was seen at rest with nothing on its way to it, and no function running: whatever is on the line, the next Return is the only thing it has to take.</summary>
    public void SawRest()
    {
        _line = Line.IsKnown;
        _isTyped = true;
        _hasFunctionKey = false;
    }

    /// <summary>The user's key, text or mouse, or a paste without marks, as the bytes it is written as: at least one.</summary>
    /// <param name="mayFishRead">A Ctrl+C while fish itself has the terminal, in its line editor's mode.</param>
    public void Given(string bytes, bool mayFishRead = false)
    {
        _isNew = false;
        if (bytes == Return)
        {
            Enter(_line == Line.IsKnown && !_hasFunctionKey);
            _isTyped = false;
            _isInterrupted = false;
        }
        else if (bytes is [Interrupt])
        {
            GivenInterrupt(mayFishRead);
            _isTyped = false;
        }
        else if (bytes.AsSpan().ContainsAny(LineEnds))
        {
            Enter(isFollowed: false);
        }
        else
        {
            Typed();
            if (!EditingKeys.Contains(bytes) && bytes.Any(char.IsControl))
            {
                GivenFunctionKey();
            }
        }
    }

    /// <summary>A paste in its marks, or a command put on the prompt: never an empty line, whatever is in it.</summary>
    public void Typed()
    {
        _isNew = false;
        _isTyped = true;
    }

    public void BracketedPasteSet(bool isOn)
    {
        // A line is followed from a prompt, where the marks are on: they are on again here, or on still.
        bool isPrompt = isOn && !_marksPrompts && (_wasLeft || isFish);
        _isPromptSince |= isOn;
        _wasLeft |= !isOn;
        if (_line == Line.IsTaken && isPrompt)
        {
            _line = Line.IsBack;
        }
    }

    /// <summary>
    /// Before <see cref="Marked"/>: fish 4 begins a prompt after a line with something on it that it didn't run, and it has run none before. So that line was the answer to a question of its start-up files, which
    /// was taken for the prompt; or, seldom, a line that it refused.
    /// </summary>
    public bool IsAfterAnswer(ShellMark mark) => _marksPrompts && !_hasRunCommand && _isCommandAwaited && mark == ShellMark.Prompt;

    /// <summary>
    /// fish 4 says what it begins. Any program can say it too, as it can turn the paste's marks on: it is asked for beside them, never instead. After a command its prompt has to come, as a function
    /// draws one too; an empty line has none.
    /// </summary>
    public void Marked(ShellMark mark)
    {
        if (mark == ShellMark.Command)
        {
            _isCommandAwaited = false;
            _hasRunCommand = true;

            // The prompt that is asked for is the one after it.
            _isPromptSince = false;
            return;
        }

        _marksPrompts |= isFish && _isNew;
        if (_marksPrompts && _line == Line.IsTaken && _isPromptSince && !_isCommandAwaited)
        {
            _line = Line.IsBack;
        }
    }

    private void Enter(bool isFollowed)
    {
        _line = isFollowed ? Line.IsTaken : Line.IsUnknown;
        _isCommandAwaited = _isTyped;
        _wasLeft = false;
        _isPromptSince = false;
    }

    private void GivenFunctionKey()
    {
        if (_marksPrompts)
        {
            _hasFunctionKey = true;
            return;
        }

        // Its function may still turn the marks on, more than once: only a prompt after it is looked at.
        _line = Line.IsUnknown;
        _isPromptSince = false;
    }

    private void GivenInterrupt(bool mayFishRead)
    {
        if (_line == Line.IsTaken && _wasLeft)
        {
            // To the program that runs: the next prompt is the one that comes back for the Return all the same. fish itself may read it only there, and clear what is on the line by then.
            _isInterrupted |= mayFishRead;
            return;
        }

        if (!isFish)
        {
            Enter(_line == Line.IsKnown);
        }
        else if (_line == Line.IsKnown)
        {
            _isInterrupted = true;
        }
        else
        {
            _line = Line.IsUnknown;
        }
    }
}
