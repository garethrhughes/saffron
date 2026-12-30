using System.Text;
using System.Text.RegularExpressions;
using Saffron.Core.Diagnostics;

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
public static partial class FolderCheck
{
    /// <summary>The shell's words after which another command word follows.</summary>
    internal static readonly HashSet<string> KeepCommandPosition = new(StringComparer.Ordinal)
    {
        "if", "then", "else", "elif", "do", "while", "until", "!", "{", "time",
    };

    /// <summary>Words that run the command after them: <c>builtin cd /</c> is a <c>cd</c>.</summary>
    private static readonly HashSet<string> RunsTheNextWord = new(StringComparer.Ordinal) { "builtin", "command", "exec" };

    /// <summary>Shells whose <c>-c</c> script is read as a command of its own.</summary>
    private static readonly HashSet<string> Shells = new(StringComparer.Ordinal) { "sh", "bash", "dash", "zsh", "ksh" };

    /// <summary>More places than this that a list of <c>cd</c>s may lead to are not followed.</summary>
    private const int MostPlaces = 64;

    private const int NotArithmetic = -1;

    private const int Unreadable = -2;

    /// <summary>Joined lines of a heredoc that are longer than its word already: no word holds a line's end.</summary>
    private const string Longer = ">\n";

    /// <summary>The characters a backslash escapes inside double quotes; before any other, it is kept (review of c90393f, m2).</summary>
    private const string EscapedInDoubleQuotes = "$`\"\\\n";

    /// <summary>What the check says of a command. All but the first are refused.</summary>
    internal enum Finding
    {
        Stays,
        Leaves,

        /// <summary>For a <c>cd</c> or <c>pushd</c> to <c>/tmp</c> or a folder in it, written out: what it does there works with full paths (feature 0055, AC-5).</summary>
        LeavesForTmp,

        /// <summary>The text, or a shell's <c>-c</c> script in it, can't be read to its end, so it is refused, never skipped (re-check of 476eff0, n1 and N-2).</summary>
        Unreadable,
    }

    /// <param name="workingFolder">The working folder, resolved (<c>FolderPaths.Resolved</c>), with no trailing separator.</param>
    /// <param name="startFolder">The folder the command starts in, resolved; taken as the working folder when it is outside it (AC-11).</param>
    public static bool Leaves(string command, string workingFolder, string startFolder) => Read(command, workingFolder, startFolder) != Finding.Stays;

    /// <summary><see cref="Leaves"/>, and which of its reasons it was.</summary>
    internal static Finding Read(string command, string workingFolder, string startFolder)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(workingFolder);
        ArgumentNullException.ThrowIfNull(startFolder);
        string working = Trimmed(workingFolder);
        List<string> start = Inside(Trimmed(startFolder), working) ?? [];
        Walker walker = new(working, start);
        if (Pieces(command) is not { } pieces)
        {
            return Finding.Unreadable;
        }

        return pieces.Exists(walker.Take) || walker.Finish() ? walker.Refusal : Finding.Stays;
    }

    /// <summary>
    /// Whether each of the folders <paramref name="targets"/> names, one <c>cd</c> after the other from <paramref name="startFolder"/>, is in the working
    /// folder with every link on its way followed (feature 0055, AC-6). One that may be skipped, or whose folder isn't there now, may leave the shell where it was, and
    /// so may every one after it: each place it may be is checked. It looks at the links and folders there are now. What holds when a command changes one meanwhile: on Linux git's repository, work tree and settings are pinned
    /// for every run (<see cref="Commands.CommandPolicy"/>), so the folder decides neither, and the sandbox shows only the folders it was given. A Mac must be
    /// checked for both (ADR 0030, amendment 2, point 5). A folder that is there but can't be entered counts as entered: a Mac must check that too.
    /// </summary>
    internal static bool StaysInside(IReadOnlyList<FolderChange> targets, string workingFolder, string startFolder)
    {
        string working = Trimmed(workingFolder);
        HashSet<string> places = new(StringComparer.Ordinal) { Trimmed(startFolder) };
        bool taken = true;
        foreach (FolderChange target in targets)
        {
            HashSet<string> after = new(StringComparer.Ordinal);
            taken &= target.Taken;
            foreach (string place in places)
            {
                // The shell takes a ".." from the path as written, and from where the links lead when that fails: both must be inside.
                string next = Path.Combine(place, target.Folder);
                string current = Path.GetFullPath(next);
                if (Inside(Trimmed(current), working) is null || !FolderPaths.IsInside(next, working) || !FolderPaths.IsInside(current, working))
                {
                    return false;
                }

                _ = after.Add(Trimmed(current));
                taken &= Directory.Exists(next);
            }

            if (!taken)
            {
                after.UnionWith(places);
            }

            if (after.Count > MostPlaces)
            {
                return false;
            }

            places = after;
        }

        return true;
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
    /// <param name="Expands">Its word has no quotes, so a backslash at a line's end in the body joins the lines.</param>
    /// <param name="Depth">How many substitutions and subshells it stands in.</param>
    private sealed record Heredoc(string Word, bool StripsTabs, bool Expands, int Depth);

    /// <summary>The longest run of redirection marks any operator has, with one to spare.</summary>
    private const int LongestRedirection = 4;

    /// <summary>
    /// Feature 0055 (infosec, L-2): from a redirection's first character, one whose end bash sees elsewhere than it looks. A line continuation parts or follows the
    /// operator, or a <c>-</c> that closes a stream has a word right after it, which starts the next one.
    /// </summary>
    [GeneratedRegex(@"\G(?:[<>](?:\\\n|[<>&|]{1,3}-?\\\n)|[<>]&(?:[ \t]|\\\n)*-[^ \t\n;&|<>()])")]
    private static partial Regex UncertainRedirection();

    /// <summary>
    /// How many marks of redirections stand from <paramref name="index"/> on, counted no further than one more than <see cref="LongestRedirection"/>: a long run must not be
    /// read again at each of its marks.
    /// </summary>
    internal static int RedirectionRun(string command, int index)
    {
        int length = 0;
        while (length <= LongestRedirection && index + length < command.Length && command[index + length] is '<' or '>' or '&' or '|')
        {
            length++;
        }

        return length;
    }

    /// <summary>A <c>${ }</c> whose end bash sees where it looks: no quote, bracket or <c>$[</c> in it but one more such, and no escape of one. A <c>${</c> with a blank or a <c>|</c>
    /// after it is commands that this shell runs itself (bash 5.3), so it isn't one.</summary>
    [GeneratedRegex(@"\G\$\{(?![ \t\n|])(?:(?!\$\[)[^{}'""\\`()]|\\[^{}'""\\`()\n]|\$\{(?:(?!\$\[)[^{}'""\\`()])*\})*\}")]
    private static partial Regex PlainBraces();

    /// <summary>A <c>${name:-$(…)}</c> of plain words, which is read on, so that a <c>cd</c> in it is seen.</summary>
    [GeneratedRegex(@"\G\$\{[A-Za-z0-9_]+:-\$\([A-Za-z0-9_./ -]*\)\}")]
    private static partial Regex BracesAroundCommand();

    /// <summary>A <c>$[</c>; a <c>$$</c> right before what a dollar opens; and a dollar that a line continuation joins to what follows.</summary>
    [GeneratedRegex(@"\G\$(?:\[|\\\n|\$(?:\\\n)*[({[])")]
    private static partial Regex UncertainDollars();

    [GeneratedRegex(@"^[A-Za-z_][A-Za-z0-9_]*\z")]
    private static partial Regex VariableName();

    /// <summary>From its <c>[</c>, a subscript that holds what would end a word elsewhere: bash reads it whole.</summary>
    [GeneratedRegex(@"\G\[[^\]\s'""\\`#<>;&|()\[{}]*[\s'""\\`#<>;&|()\[{}]")]
    private static partial Regex UncertainSubscript();

    /// <summary>From the start of <c>$'…'</c>, one with an escaped quote: only some shells read on after it.</summary>
    [GeneratedRegex(@"\G\$'[^']*(?<!\\)(?:\\\\)*\\'")]
    private static partial Regex EscapedQuote();

    /// <summary>
    /// Reads the text into words, redirections and boundaries, quoting and escapes honoured, comments, arithmetic and heredoc
    /// bodies left out. Null when the text cannot be read to its end: a quote, a <c>(</c>, <c>$(</c> or <c>((</c> left open, a
    /// heredoc whose word never comes, or arithmetic with a substitution in it. A reader that skips text it takes for a body
    /// must fail closed (re-check of 476eff0, n1 and N-2).
    /// </summary>
    private static List<Piece>? Pieces(string command)
    {
        bool failed = false;
        StringBuilder text = new();
        bool inWord = false;
        bool unknown = false;
        bool tilde = false;
        bool brace = false;
        char quote = '\0';
        Stack<(char Quote, bool InWord)> quotes = new();
        int wordGoesOn = -1;
        List<Piece> pieces = [];
        List<Heredoc> heredocs = [];
        int backquoteEnd = -1;
        int backquoteDepth = 0;
        Stack<int> arrays = new();

        void EndWord()
        {
            if (inWord)
            {
                // In a substitution, a bracket of a case's own pattern closes nothing.
                failed |= quotes.Count > 0 && text.Equals("case") && StartsCommand();
                pieces.Add(new WordPiece(new Word(text.ToString(), unknown, tilde, brace)));
            }

            Clear();
        }

        // Whether the next word stands where the shell looks for a reserved word.
        bool StartsCommand()
        {
            int before = pieces.Count - 1;
            while (before >= 0 && pieces[before] is WordPiece { Word.Text: var word } && (KeepCommandPosition.Contains(word) || word is "-p" or "--" or "coproc"))
            {
                before--;
            }

            return before < 0 || pieces[before] is Boundary or Open or Close;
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
            if (failed)
            {
                return null;
            }

            if (character == '\n' && quote != '\0' && heredocs.Count > 0)
            {
                // A heredoc's body starts after a line's end; which one isn't certain when a quote holds one.
                return null;
            }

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
                    wordGoesOn = wordGoesOn == index ? index + 2 : wordGoesOn;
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

            if (character == '$' && (UncertainDollars().IsMatch(command, index) || (quote == '\0' && EscapedQuote().IsMatch(command, index))))
            {
                return null;
            }

            if (character == '$' && index + 1 < command.Length && command[index + 1] == '{')
            {
                // Infosec over f046b86b: bash reads it whole, so nothing in it is a comment, a redirection or a word of its own.
                if (PlainBraces().Match(command, index) is { Success: true } braces)
                {
                    if (heredocs.Count > 0 && braces.ValueSpan.Contains('\n'))
                    {
                        return null;
                    }

                    unknown = true;
                    inWord = true;
                    text.Append(braces.ValueSpan);
                    index += braces.Length - 1;
                    continue;
                }

                if (!BracesAroundCommand().IsMatch(command, index))
                {
                    return null;
                }
            }

            if (character == '$' && index + 1 < command.Length && command[index + 1] == '$')
            {
                // $$: a value of its own; the second dollar opens nothing.
                unknown = true;
                inWord = true;
                text.Append("$$");
                index++;
                continue;
            }

            if (character == '$' && index + 2 < command.Length && command[index + 1] == '(' && command[index + 2] == '(')
            {
                // $(( … )): arithmetic, a value the text cannot know; a << in it is a shift, not a heredoc.
                int end = ArithmeticEnd(index + 3);
                if (end == Unreadable)
                {
                    return null;
                }

                if (end != NotArithmetic)
                {
                    inWord = true;
                    unknown = true;
                    index = end;
                    continue;
                }
            }

            if (character == '$' && index + 1 < command.Length && command[index + 1] == '(')
            {
                // A substitution: its own commands, which a cd inside cannot outlast.
                inWord = true;
                unknown = true;
                EndWordKeepingUnknown();
                quotes.Push((quote, InWord: true));
                quote = '\0';
                pieces.Add(new Open());
                index++;
                continue;
            }

            if (character == '`' && index == backquoteEnd)
            {
                if (quotes.Count != backquoteDepth)
                {
                    // A bracket in it closed one that isn't its own.
                    return null;
                }

                EndWord();
                backquoteEnd = -1;
                (quote, _) = quotes.Pop();
                wordGoesOn = index + 1;
                pieces.Add(new Close());
                continue;
            }

            if (character == '`')
            {
                // To bash it ends at the next one with no backslash, in quotes or not; its own text must be whole by then.
                backquoteEnd = index + 1;
                while (backquoteEnd < command.Length && command[backquoteEnd] != '`')
                {
                    backquoteEnd += command[backquoteEnd] == '\\' ? 2 : 1;
                }

                if (backquoteEnd >= command.Length || Pieces(command[(index + 1)..backquoteEnd]) is null)
                {
                    return null;
                }

                EndWordKeepingUnknown();
                quotes.Push((quote, InWord: true));
                backquoteDepth = quotes.Count;
                quote = '\0';
                pieces.Add(new Open());
                continue;
            }

            if (character == '$' && quote == '\0' && index + 1 < command.Length && command[index + 1] is '\'' or '"')
            {
                // $'…' and $"…": the dollar is no part of the word, whose text may be another.
                unknown = true;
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
                    wordGoesOn = index + 1;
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
                case '#' when !inWord && index != wordGoesOn:
                    while (index + 1 < command.Length && command[index + 1] != '\n' && index + 1 != backquoteEnd)
                    {
                        index++;
                    }

                    break;
                case '<' or '>':
                    index = ReadRedirection(index);
                    if (failed)
                    {
                        return null;
                    }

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
                    if (heredocs.Exists(heredoc => heredoc.Depth != quotes.Count))
                    {
                        // Its line went on into, or out of, a substitution: where its body starts isn't certain.
                        return null;
                    }

                    EndWord();
                    pieces.Add(new Boundary());
                    index = SkipHeredocBodies(index);
                    if (failed)
                    {
                        return null;
                    }

                    break;
                case ';' or '&' or '|':
                    EndWord();
                    pieces.Add(new Boundary());
                    break;
                case '(' when index + 1 < command.Length && command[index + 1] == '(' && ArithmeticEnd(index + 2) is int end && end != NotArithmetic:
                    // (( … )): an arithmetic command; a << in it is a shift, not a heredoc.
                    if (end == Unreadable)
                    {
                        return null;
                    }

                    EndWord();
                    index = end;
                    break;
                case '(':
                    bool array = inWord && text.Length > 0 && text[^1] == '=';
                    EndWord();

                    // An array's brackets and those of <( ) are part of a word that goes on after them.
                    quotes.Push(('\0', InWord: array || (index > 0 && command[index - 1] is '<' or '>')));
                    if (array)
                    {
                        arrays.Push(quotes.Count);
                    }

                    pieces.Add(new Open());
                    break;
                case ')':
                    EndWord();
                    if (arrays.TryPeek(out int innermost) && quotes.Count == innermost)
                    {
                        _ = arrays.Pop();
                    }

                    if (quotes.TryPop(out (char Quote, bool InWord) outer))
                    {
                        quote = outer.Quote;
                        wordGoesOn = outer.InWord ? index + 1 : wordGoesOn;
                        pieces.Add(new Close());
                    }
                    else
                    {
                        pieces.Add(new Boundary());
                    }

                    break;
                case '[' when UncertainSubscript().IsMatch(command, index) && (inWord ? VariableName().IsMatch(text.ToString()) : arrays.TryPeek(out int depth) && quotes.Count == depth):
                    // a[ … ]=, or [ … ]= in an array's own brackets.
                    return null;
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
        return failed || quote != '\0' || quotes.Count > 0 || heredocs.Count > 0 ? null : pieces;

        // The word so far ends where a substitution starts, and the whole word cannot be known.
        void EndWordKeepingUnknown()
        {
            pieces.Add(new WordPiece(new Word(text.ToString(), Unknown: true, tilde, brace)));
            Clear();
        }

        // < > >> >& <& >| <> and a number before them; << starts a heredoc, <<< takes a word.
        int ReadRedirection(int index)
        {
            if (RedirectionRun(command, index) > LongestRedirection || UncertainRedirection().IsMatch(command, index))
            {
                failed = true;
                return index;
            }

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

            int start = index;

            // The word as the shell reads it, quotes honoured: <<"E O" ends at the line "E O" (re-check of 476eff0, n1).
            StringBuilder word = new();
            char quoted = '\0';
            for (; index < command.Length; index++)
            {
                char at = command[index];
                if (quoted != '\0')
                {
                    if (at == quoted)
                    {
                        quoted = '\0';
                    }
                    else if (quoted == '"' && at == '\\' && index + 1 < command.Length && EscapedInDoubleQuotes.Contains(command[index + 1], StringComparison.Ordinal))
                    {
                        word.Append(command[++index]);
                    }
                    else
                    {
                        word.Append(at);
                    }

                    continue;
                }

                if (char.IsWhiteSpace(at) || at is ';' or '&' or '|' or '<' or '>' or '(' or ')')
                {
                    break;
                }

                if (at is '\'' or '"')
                {
                    quoted = at;
                }
                else if (at == '\\' && index + 1 < command.Length)
                {
                    word.Append(command[++index]);
                }
                else
                {
                    word.Append(at);
                }
            }

            // Bash keeps a word that would expand as it is written, which this reader doesn't follow.
            string ends = word.ToString();
            failed |= quoted != '\0' || ends.AsSpan().IndexOfAny("\n$`") >= 0 || ends.Length == 0;
            heredocs.Add(new Heredoc(ends, stripsTabs, Expands: command.AsSpan(start..index).IndexOfAny("'\"\\") < 0, quotes.Count));
            return index - 1;
        }

        // From just inside (( or $((: the index of the closing "))"; NotArithmetic when a ")" closes alone, so the text is
        // nested subshells, as "((ls); ls)" is; Unreadable when it never closes or holds a substitution.
        int ArithmeticEnd(int from)
        {
            int depth = 0;
            for (int at = from; at < command.Length; at++)
            {
                switch (command[at])
                {
                    case '`':
                        return Unreadable;
                    case '$' when at + 1 < command.Length && command[at + 1] == '(':
                        return Unreadable;
                    case '(':
                        depth++;
                        break;
                    case ')' when depth > 0:
                        depth--;
                        break;
                    case ')':
                        return at + 1 < command.Length && command[at + 1] == ')' ? at + 1 : NotArithmetic;
                }
            }

            return Unreadable;
        }

        // After a line end: the bodies of the heredocs started on the line, each up to its word on a line of its own.
        int SkipHeredocBodies(int index)
        {
            foreach (Heredoc heredoc in heredocs)
            {
                bool ended = false;
                string before = string.Empty;
                while (!ended && index + 1 < command.Length)
                {
                    int lineEnd = command.IndexOf('\n', index + 1);
                    string line = lineEnd < 0 ? command[(index + 1)..] : command[(index + 1)..lineEnd];
                    index = lineEnd < 0 ? command.Length - 1 : lineEnd;
                    line = heredoc.StripsTabs ? line.TrimStart('\t') : line;
                    ended = line == heredoc.Word;

                    // Lines a backslash joins are one line to bash: refused where that makes the word, or takes it apart.
                    string whole = before.Length > 0 ? before[1..] + line : line;
                    failed |= before.Length > 0 && (ended || whole == heredoc.Word);

                    // In a substitution bash may end it at a line that only starts with the word.
                    failed |= quotes.Count > 0 && !ended && whole.StartsWith(heredoc.Word, StringComparison.Ordinal);
                    bool joins = heredoc.Expands && (line.Length - line.AsSpan().TrimEnd('\\').Length) % 2 == 1;
                    before = !joins ? string.Empty : line.Length + before.Length > heredoc.Word.Length + 2 ? Longer : (before.Length > 0 ? before : ">") + line[..^1];
                }

                // A word that never comes: the rest is not known to be a body, so the text is refused.
                failed |= !ended;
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

        /// <summary>Why the piece it said true of is refused.</summary>
        public Finding Refusal { get; private set; } = Finding.Leaves;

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
            if (script < 0 || arguments[script].Unknown)
            {
                Refusal = Finding.Unreadable;
                return true;
            }

            string here = _current.Count == 0 ? working : (working == "/" ? "/" : working + "/") + string.Join('/', _current);
            if (Read(arguments[script].Text, working, here) is var finding && finding == Finding.Stays)
            {
                return false;
            }

            Refusal = finding;
            return true;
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
                string normal = Trimmed(Normal(target.Text));
                next = Inside(normal, working);
                Refusal = next is null && Inside(normal, "/tmp") is not null ? Finding.LeavesForTmp : Finding.Leaves;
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
