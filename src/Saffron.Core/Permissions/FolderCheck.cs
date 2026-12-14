using System.Text;

namespace Saffron.Core.Permissions;

/// <summary>
/// Whether a command's text leaves the thread's working folder (feature 0022, AC-9 and AC-12; ADR 0066, point 5). Pure and
/// lexical: no file is looked at and nothing is run. Refused: a <c>cd</c> or <c>pushd</c> (as a command word, after any of
/// <c>; &amp;&amp; || | ( $( `</c> or a line end) whose target, resolved from the folder the command starts in, is outside
/// the working folder; a <c>cd</c> to home, to the last folder, or to a target the text cannot tell (an expansion, a
/// substitution or a glob); <c>popd</c>; and any relative word whose <c>..</c> climbs above the working folder. An absolute
/// path that is not a <c>cd</c> or <c>pushd</c> target is not refused: the sandbox decides what it can see.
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
    private sealed record Word(string Text, bool Unknown, bool Tilde);

    /// <summary>What the text is made of, in order: words, and the boundaries between commands.</summary>
    private abstract record Piece;

    private sealed record WordPiece(Word Word) : Piece;

    /// <summary>The end of one command: the next word is a command word.</summary>
    private sealed record Boundary : Piece;

    /// <summary>A subshell or substitution opens: its folder changes do not outlast it.</summary>
    private sealed record Open : Piece;

    private sealed record Close : Piece;

    /// <summary>Reads the text into words and boundaries, quoting and escapes honoured, comments left out.</summary>
    private static List<Piece> Pieces(string command)
    {
        StringBuilder text = new();
        bool inWord = false;
        bool unknown = false;
        bool tilde = false;
        char quote = '\0';
        Stack<char> quotes = new();
        List<Piece> pieces = [];

        void EndWord()
        {
            if (inWord)
            {
                pieces.Add(new WordPiece(new Word(text.ToString(), unknown, tilde)));
            }

            text.Clear();
            inWord = false;
            unknown = false;
            tilde = false;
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
                inWord = true;
                text.Append(command[++index]);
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
                case ';' or '&' or '|' or '\n':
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
            pieces.Add(new WordPiece(new Word(text.ToString(), Unknown: true, tilde)));
            text.Clear();
            inWord = false;
            unknown = false;
            tilde = false;
        }
    }

    /// <summary>Follows the folder the shell is in through the command's pieces.</summary>
    private sealed class Walker(string working, List<string> start)
    {
        private readonly Stack<List<string>> _saved = new();
        private List<string> _current = [.. start];
        private string? _command;
        private readonly List<Word> _arguments = [];

        /// <summary>Takes one piece; true when the command leaves the folder.</summary>
        public bool Take(Piece piece)
        {
            switch (piece)
            {
                case WordPiece { Word: var word }:
                    if (ClimbsAbove(word))
                    {
                        return true;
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
            return command switch
            {
                "popd" => true,
                "cd" or "pushd" => ChangesFolderOut(command, arguments),
                _ => false,
            };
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
            if (target.Unknown || target.Tilde || target.Text == "-" || target.Text.Length == 0 || (command == "pushd" && target.Text[0] == '+'))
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
