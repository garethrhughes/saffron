using System.Text;

namespace Saffron.Core.Permissions;

/// <summary>
/// Whether a command's text leaves the thread's working folder (feature 0022, AC-9 and AC-12; ADR 0066, point 5). Pure and
/// lexical: no file is looked at and nothing is run. Refused: a <c>cd</c> or <c>pushd</c> (as a command word, after any of
/// <c>; &amp;&amp; || | ( $( `</c> or a line end) whose target, resolved from the folder the command starts in, is outside
/// the working folder; a <c>cd</c> to home, to the last folder, or to a target the text cannot tell (an expansion, a
/// substitution or a glob); <c>popd</c>; and any relative word whose <c>..</c> climbs above the working folder. An absolute
/// path that is not a <c>cd</c> or <c>pushd</c> target is not refused: the sandbox decides what it can see.
/// Redirections and their targets are not arguments, a backslash before a line end joins the lines, and a heredoc's body is
/// not command text. Also refused (review of c90393f, m1): a <c>cd</c> target with a brace, any <c>CDPATH</c> assignment,
/// <c>eval</c>, and <c>sh</c>, <c>bash</c> or <c>dash</c> <c>-c</c> whose script leaves the folder by the same check or
/// cannot be read; <c>builtin</c>, <c>command</c> and <c>exec</c> before a <c>cd</c> make it a <c>cd</c>.
/// </summary>
/// <remarks>
/// A text check is defence in depth and can be got round by a command that hides its target (risk R-075): the remembered
/// folder never leaving the working folder (AC-11) and the sandbox are behind it.
/// </remarks>
public static class FolderCheck
{
    private static readonly HashSet<string> KeepCommandPosition = new(StringComparer.Ordinal)
    {
        "if", "then", "else", "elif", "do", "while", "until", "!", "{", "time",
    };

    /// <summary>Words that run the command after them: <c>builtin cd /</c> is a <c>cd</c>.</summary>
    private static readonly HashSet<string> RunsTheNextWord = new(StringComparer.Ordinal) { "builtin", "command", "exec" };

    /// <summary>Shells whose <c>-c</c> script is read as a command of its own.</summary>
    private static readonly HashSet<string> Shells = new(StringComparer.Ordinal) { "sh", "bash", "dash", "zsh", "ksh" };

    /// <summary>The characters a backslash escapes inside double quotes; before any other, it is kept (review of c90393f, m2).</summary>
    private const string EscapedInDoubleQuotes = "$`\"\\\n";

    /// <param name="workingFolder">The working folder, resolved (<c>FolderPaths.Resolved</c>), with no trailing separator.</param>
    /// <param name="startFolder">The folder the command starts in, resolved; taken as the working folder when it is outside it (AC-11).</param>
    public static bool Leaves(string command, string workingFolder, string startFolder)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(workingFolder);
        ArgumentNullException.ThrowIfNull(startFolder);
        string working = Trimmed(workingFolder);
        List<string> start = Inside(Trimmed(startFolder), working) ?? [];
        Walker walker = new(working, start);
        foreach (Piece piece in Pieces(command))
        {
            if (walker.Take(piece))
            {
                return true;
            }
        }

        return walker.Finish();
    }

    private static string Trimmed(string folder) => folder.Length > 1 ? folder.TrimEnd('/') : folder;

    /// <summary>The parts of <paramref name="path"/> under <paramref name="working"/>, or null when it is not there.</summary>
    private static List<string>? Inside(string path, string working)
    {
        if (string.Equals(path, working, StringComparison.Ordinal))
        {
            return [];
        }

        string prefix = working == "/" ? "/" : working + "/";
        return path.StartsWith(prefix, StringComparison.Ordinal) ? Normalised(path[prefix.Length..]) : null;
    }

    /// <summary>A path's parts with <c>.</c> and empty parts gone and each <c>..</c> taken; null when it climbs above its start.</summary>
    private static List<string>? Normalised(string relative)
    {
        List<string> parts = [];
        return Walk(parts, relative) ? parts : null;
    }

    /// <summary>Walks <paramref name="relative"/> from <paramref name="parts"/>; false when a <c>..</c> climbs above them.</summary>
    private static bool Walk(List<string> parts, string relative)
    {
        foreach (string part in relative.Split('/'))
        {
            if (part.Length == 0 || part == ".")
            {
                continue;
            }

            if (part == "..")
            {
                if (parts.Count == 0)
                {
                    return false;
                }

                parts.RemoveAt(parts.Count - 1);
                continue;
            }

            parts.Add(part);
        }

        return true;
    }

    /// <summary>A word as the shell would see it: its text with quotes taken off, and what in it the text cannot tell.</summary>
    /// <param name="Brace">An unquoted <c>{</c>: a brace expansion the text does not expand.</param>
    private sealed record Word(string Text, bool Unknown, bool Tilde, bool Brace = false);

    /// <summary>What the text is made of, in order: words, and the boundaries between commands.</summary>
    private abstract record Piece;

    private sealed record WordPiece(Word Word) : Piece;

    /// <summary>The end of one command: the next word is a command word.</summary>
    private sealed record Boundary : Piece;

    /// <summary>A subshell or substitution opens: its folder changes do not outlast it.</summary>
    private sealed record Open : Piece;

    private sealed record Close : Piece;

    /// <summary>A redirection: the next word is its target, not an argument.</summary>
    private sealed record Redirect : Piece;

    /// <summary>A heredoc waiting for its body, which starts at the next line end. Not a piece: its body is skipped.</summary>
    private sealed record Heredoc(string Word, bool StripsTabs);

    /// <summary>Reads the text into words, redirections and boundaries, quoting and escapes honoured, comments and heredoc bodies left out.</summary>
    private static List<Piece> Pieces(string command)
    {
        StringBuilder text = new();
        bool inWord = false;
        bool unknown = false;
        bool tilde = false;
        bool brace = false;
        char quote = '\0';
        Stack<char> quotes = new();
        List<Piece> pieces = [];
        List<Heredoc> heredocs = [];

        void EndWord()
        {
            if (inWord)
            {
                pieces.Add(new WordPiece(new Word(text.ToString(), unknown, tilde, brace)));
            }

            Clear();
        }

        void Clear()
        {
            text.Clear();
            inWord = false;
            unknown = false;
            tilde = false;
            brace = false;
        }

        for (int index = 0; index < command.Length; index++)
        {
            char character = command[index];
            if (quote == '\'')
            {
                if (character == '\'')
                {
                    quote = '\0';
                }
                else
                {
                    text.Append(character);
                }

                continue;
            }

            if (character == '\\' && index + 1 < command.Length)
            {
                char next = command[index + 1];
                if (next == '\n')
                {
                    // A line continued: the two lines are one.
                    index++;
                    continue;
                }

                inWord = true;
                if (quote == '"' && !EscapedInDoubleQuotes.Contains(next, StringComparison.Ordinal))
                {
                    text.Append(character);
                    continue;
                }

                text.Append(next);
                index++;
                continue;
            }

            if (character == '$' && index + 1 < command.Length && command[index + 1] == '(')
            {
                // A substitution: its own commands, which a cd inside cannot outlast.
                inWord = true;
                unknown = true;
                EndWordKeepingUnknown();
                quotes.Push(quote);
                quote = '\0';
                pieces.Add(new Open());
                index++;
                continue;
            }

            if (character == '`')
            {
                unknown = true;
                inWord = true;
                EndWordKeepingUnknown();
                pieces.Add(new Boundary());
                continue;
            }

            if (character == '$')
            {
                unknown = true;
                inWord = true;
                text.Append(character);
                continue;
            }

            if (quote == '"')
            {
                if (character == '"')
                {
                    quote = '\0';
                }
                else
                {
                    text.Append(character);
                }

                continue;
            }

            switch (character)
            {
                case '\'' or '"':
                    quote = character;
                    inWord = true;
                    break;
                case ' ' or '\t':
                    EndWord();
                    break;
                case '#' when !inWord:
                    while (index + 1 < command.Length && command[index + 1] != '\n')
                    {
                        index++;
                    }

                    break;
                case '<' or '>':
                    index = ReadRedirection(index);
                    break;
                case '&' when index + 1 < command.Length && command[index + 1] == '>':
                    // &> and &>>: both streams to the target.
                    EndWord();
                    index++;
                    if (index + 1 < command.Length && command[index + 1] == '>')
                    {
                        index++;
                    }

                    pieces.Add(new Redirect());
                    break;
                case '\n':
                    EndWord();
                    pieces.Add(new Boundary());
                    index = SkipHeredocBodies(index);
                    break;
                case ';' or '&' or '|':
                    EndWord();
                    pieces.Add(new Boundary());
                    break;
                case '(':
                    EndWord();
                    quotes.Push('\0');
                    pieces.Add(new Open());
                    break;
                case ')':
                    EndWord();
                    if (quotes.TryPop(out char outer))
                    {
                        quote = outer;
                        pieces.Add(new Close());
                    }
                    else
                    {
                        pieces.Add(new Boundary());
                    }

                    break;
                case '*' or '?' or '[':
                    unknown = true;
                    inWord = true;
                    text.Append(character);
                    break;
                case '{':
                    brace = true;
                    inWord = true;
                    text.Append(character);
                    break;
                case '~' when !inWord:
                    tilde = true;
                    inWord = true;
                    text.Append(character);
                    break;
                default:
                    inWord = true;
                    text.Append(character);
                    break;
            }
        }

        EndWord();
        return pieces;

        // The word so far ends where a substitution starts, and the whole word cannot be known.
        void EndWordKeepingUnknown()
        {
            pieces.Add(new WordPiece(new Word(text.ToString(), Unknown: true, tilde, brace)));
            Clear();
        }

        // < > >> >& <& >| <> and a number before them; << starts a heredoc, <<< takes a word.
        int ReadRedirection(int index)
        {
            string written = text.ToString();
            if (inWord && !unknown && written.Length > 0 && written.All(char.IsAsciiDigit))
            {
                // 2> : the number is the stream, not a word.
                Clear();
            }
            else
            {
                EndWord();
            }

            if (command[index] == '<' && index + 1 < command.Length && command[index + 1] == '<')
            {
                if (index + 2 < command.Length && command[index + 2] == '<')
                {
                    pieces.Add(new Redirect());
                    return index + 2;
                }

                return ReadHeredocWord(index + 2);
            }

            while (index + 1 < command.Length && command[index + 1] is '>' or '&' or '|')
            {
                index++;
            }

            pieces.Add(new Redirect());
            return index;
        }

        // <<WORD or <<-WORD, the word's quotes taken off; its body starts at the next line end.
        int ReadHeredocWord(int index)
        {
            bool stripsTabs = index < command.Length && command[index] == '-';
            if (stripsTabs)
            {
                index++;
            }

            while (index < command.Length && command[index] is ' ' or '\t')
            {
                index++;
            }

            StringBuilder word = new();
            while (index < command.Length && !char.IsWhiteSpace(command[index]) && command[index] is not (';' or '&' or '|' or '<' or '>' or '(' or ')'))
            {
                if (command[index] is not ('\'' or '"' or '\\'))
                {
                    word.Append(command[index]);
                }

                index++;
            }

            heredocs.Add(new Heredoc(word.ToString(), stripsTabs));
            return index - 1;
        }

        // After a line end: the bodies of the heredocs started on the line, each up to its word on a line of its own.
        int SkipHeredocBodies(int index)
        {
            foreach (Heredoc heredoc in heredocs)
            {
                while (index + 1 < command.Length)
                {
                    int lineEnd = command.IndexOf('\n', index + 1);
                    string line = lineEnd < 0 ? command[(index + 1)..] : command[(index + 1)..lineEnd];
                    index = lineEnd < 0 ? command.Length - 1 : lineEnd;
                    if ((heredoc.StripsTabs ? line.TrimStart('\t') : line) == heredoc.Word)
                    {
                        break;
                    }
                }
            }

            heredocs.Clear();
            return index;
        }
    }

    /// <summary>Follows the folder the shell is in through the command's pieces.</summary>
    private sealed class Walker(string working, List<string> start)
    {
        private readonly Stack<List<string>> _saved = new();
        private List<string> _current = [.. start];
        private string? _command;
        private readonly List<Word> _arguments = [];
        private bool _redirectTarget;

        /// <summary>Takes one piece; true when the command leaves the folder.</summary>
        public bool Take(Piece piece)
        {
            switch (piece)
            {
                case WordPiece { Word: var word }:
                    if (ClimbsAbove(word) || SetsCdpath(word.Text))
                    {
                        return true;
                    }

                    if (_redirectTarget)
                    {
                        _redirectTarget = false;
                        return false;
                    }

                    if (_command is not null && RunsTheNextWord.Contains(_command) && _arguments.Count == 0)
                    {
                        // builtin cd, command -p cd, exec cd: the next word that is not an option is the command.
                        if (!word.Text.StartsWith('-'))
                        {
                            _command = word.Text;
                        }

                        return false;
                    }

                    if (_command is null)
                    {
                        if (KeepCommandPosition.Contains(word.Text) || IsAssignment(word.Text) || word.Text.Length == 0)
                        {
                            return false;
                        }

                        _command = word.Text;
                    }
                    else
                    {
                        _arguments.Add(word);
                    }

                    return false;
                case Redirect:
                    _redirectTarget = true;
                    return false;
                case Open:
                    if (EndCommand())
                    {
                        return true;
                    }

                    _saved.Push([.. _current]);
                    return false;
                case Close:
                    bool left = EndCommand();
                    if (_saved.TryPop(out List<string>? outer))
                    {
                        _current = outer;
                    }

                    return left;
                default:
                    return EndCommand();
            }
        }

        public bool Finish() => EndCommand();

        /// <summary>A relative word whose <c>..</c> climbs above the working folder, taken whole and after each <c>=</c>.</summary>
        private bool ClimbsAbove(Word word)
        {
            IEnumerable<string> candidates = [word.Text, .. word.Text.Split('=').Skip(1)];
            foreach (string candidate in candidates)
            {
                if (candidate.Length == 0 || candidate[0] == '/' || !candidate.Split('/').Contains(".."))
                {
                    continue;
                }

                if (!Walk([.. _current], candidate))
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>The command that has just ended, if it was a <c>cd</c>, <c>pushd</c> or <c>popd</c>: true when it leaves.</summary>
        private bool EndCommand()
        {
            string? command = _command;
            List<Word> arguments = [.. _arguments];
            _command = null;
            _arguments.Clear();
            _redirectTarget = false;
            return command switch
            {
                null => false,
                "popd" or "eval" => true,
                "cd" or "pushd" => ChangesFolderOut(command, arguments),
                _ when Shells.Contains(Path.GetFileName(command)) => ScriptLeaves(arguments),
                _ => false,
            };
        }

        /// <summary><c>CDPATH=...</c> anywhere, alone or after <c>export</c>: it changes where every later <c>cd</c> goes.</summary>
        private static bool SetsCdpath(string word) =>
            word.StartsWith("CDPATH=", StringComparison.Ordinal) || word.StartsWith("CDPATH+=", StringComparison.Ordinal);

        /// <summary>
        /// A shell's <c>-c</c> script, read as a command started from the current folder; one that cannot be read is refused.
        /// A shell given a file to run is not read: the remembered folder (AC-11) and the sandbox are behind it.
        /// </summary>
        private bool ScriptLeaves(List<Word> arguments)
        {
            int option = arguments.FindIndex(word => word.Text.Length > 1 && word.Text[0] == '-' && word.Text != "--" && word.Text.Contains('c', StringComparison.Ordinal));
            if (option < 0)
            {
                return false;
            }

            int script = arguments.FindIndex(option + 1, word => !word.Text.StartsWith('-'));
            if (script < 0)
            {
                return true;
            }

            Word text = arguments[script];
            string here = _current.Count == 0 ? working : (working == "/" ? "/" : working + "/") + string.Join('/', _current);
            return text.Unknown || Leaves(text.Text, working, here);
        }

        private bool ChangesFolderOut(string command, List<Word> arguments)
        {
            int index = 0;
            while (index < arguments.Count && arguments[index].Text.StartsWith('-') && arguments[index].Text != "-")
            {
                bool ends = arguments[index].Text == "--";
                index++;
                if (ends)
                {
                    break;
                }
            }

            // No target: home for cd, a swap of the stack for pushd. A pushd +N or -N turns the stack.
            if (index >= arguments.Count)
            {
                return true;
            }

            Word target = arguments[index];
            if (target.Unknown || target.Tilde || target.Brace || target.Text == "-" || target.Text.Length == 0 || (command == "pushd" && target.Text[0] == '+'))
            {
                return true;
            }

            List<string>? next;
            if (target.Text[0] == '/')
            {
                next = Inside(Trimmed(Normal(target.Text)), working);
            }
            else
            {
                next = [.. _current];
                if (!Walk(next, target.Text))
                {
                    next = null;
                }
            }

            if (next is null)
            {
                return true;
            }

            _current = next;
            return false;
        }

        /// <summary>An absolute path with its <c>.</c> and <c>..</c> taken, lexically; a <c>..</c> at the root stays at the root.</summary>
        private static string Normal(string absolute)
        {
            List<string> parts = [];
            foreach (string part in absolute.Split('/'))
            {
                if (part.Length == 0 || part == ".")
                {
                    continue;
                }

                if (part == "..")
                {
                    if (parts.Count > 0)
                    {
                        parts.RemoveAt(parts.Count - 1);
                    }

                    continue;
                }

                parts.Add(part);
            }

            return "/" + string.Join('/', parts);
        }

        private static bool IsAssignment(string word)
        {
            int equals = word.IndexOf('=', StringComparison.Ordinal);
            return equals > 0 && word[..equals].All(character => char.IsLetterOrDigit(character) || character == '_') && !char.IsDigit(word[0]);
        }
    }
}
