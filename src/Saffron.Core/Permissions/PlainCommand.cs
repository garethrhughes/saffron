using System.Text.RegularExpressions;

namespace Saffron.Core.Permissions;

/// <summary>
/// Issue #35 (ADR 0030, amendment 1): whether a command with a <c>[ … ]</c> test or a <c>{ …; }</c> group is made only of what is
/// listed here, none of which evaluates text or runs a program the command does not name. The git guard then says nothing of it;
/// it refuses any other. A positive reader: a character, form, assignment, command or argument not listed ends the reading, and
/// the command is refused as it was before. It accepts what bash would call an error; that only ever runs less.
/// <para>
/// Read: words of plain characters, single quotes, double quotes, and the expansions of <see cref="Braced"/>, <c>$name</c>,
/// <c>$1</c>, <c>$?</c>, <c>$#</c>, <c>$@</c> and <c>$( … )</c>, itself read so; <c>; &amp; &amp;&amp; || |</c> and line breaks; groups and
/// subshells; <c>if</c>, <c>while</c>, <c>until</c> and <c>for … in</c>; redirections to and from a file; a backslash only as a line
/// continuation after a blank, where it joins nothing. Not: any other escape, backquotes, <c>$(( ))</c>, <c>$' '</c>, here-documents,
/// <c>&lt;( )</c>, brace expansion, functions, arrays, <c>case</c>, <c>[[ ]]</c>.
/// </para>
/// </summary>
internal sealed partial class PlainCommand
{
    private const int DeepestNesting = 8;

    /// <summary>Commands whose arguments may be any words: no option or value of theirs is evaluated or run.</summary>
    private static readonly HashSet<string> AnyArguments = new(StringComparer.Ordinal)
    {
        "echo", "true", "false", ":", "cd", "pwd", "cat", "head", "tail", "wc", "ls", "cut", "tr", "basename", "dirname", "realpath", "readlink",
        "stat", "date", "sleep", "seq", "mkdir", "rmdir", "touch", "rm", "tee", "mktemp",
    };

    /// <summary>
    /// The builds, tests and package tools, each with its first words. They run what the project's own files say, which no
    /// guard on a command line sees; their arguments here are single plain words, so none is a command with arguments of its own.
    /// </summary>
    private static readonly Dictionary<string, HashSet<string>> Subcommands = new(StringComparer.Ordinal)
    {
        ["dotnet"] = ["build", "test", "restore", "format", "run"],
        ["npm"] = ["ci", "install", "test", "run", "ls"],
        ["cargo"] = ["build", "test", "check", "clippy", "fmt", "run"],
        ["go"] = ["build", "test", "vet", "fmt", "run"],
    };

    /// <summary>Names of lower-case letters that bash gives a meaning of its own.</summary>
    private static readonly HashSet<string> SpecialNames = new(StringComparer.Ordinal) { "histchars", "auto_resume" };

    private readonly string _text;
    private readonly List<IReadOnlyList<Word>> _commands = [];

    /// <summary>For each variable the command sets: whether every value it gives it starts as a plain path does, never as an option.</summary>
    private readonly Dictionary<string, bool> _startsPlain = new(StringComparer.Ordinal);
    private int _at;
    private int _nesting;
    private int _substitutions;
    private bool _hasTestOrGroup;

    private PlainCommand(string text) => _text = text;

    /// <summary>Whether <paramref name="command"/> has a test or a group and is read whole, and every command in it is a listed one.</summary>
    public static bool HasTestOrGroupAndIsRead(string command)
    {
        PlainCommand reader = new(command);
        return reader.List(inner: false) && reader.SetsOnlyOrdinaryNames() && reader._commands.TrueForAll(reader.IsListed) && reader._hasTestOrGroup;
    }

    /// <summary>A part of a word: text as written, or an expansion with the variable it reads when that is all it does.</summary>
    private sealed record Part(string Text, bool Expands);

    /// <param name="Written">The word as it stands in the command, to see an assignment or a keyword by.</param>
    /// <param name="Splits">It may become no word or several: an expansion outside quotes that is not a number, or <c>"$@"</c>.</param>
    /// <param name="Globs">It holds a glob, or a tilde, outside quotes.</param>
    private sealed record Word(string Written, IReadOnlyList<Part> Parts, bool Splits, bool Globs)
    {
        public bool Expands => Parts.Any(part => part.Expands);

        public string Text => string.Concat(Parts.Select(part => part.Text));

        /// <summary>One word, its value known: nothing in it expands.</summary>
        public bool IsLiteral => !Expands && !Globs;

        /// <summary>One word, whatever its value.</summary>
        public bool IsOne => !Splits && !Globs;
    }

    // --- the commands, from the text

    private char Next(int ahead = 0) => _at + ahead < _text.Length ? _text[_at + ahead] : '\0';

    private static bool EndsWord(char c) => c is '\0' or ' ' or '\t' or '\n' or ';' or '&' or '|' or '(' or ')' or '<' or '>';

    /// <summary>Reads commands up to the end of the text, or, inside parentheses, past the one that closes them.</summary>
    private bool List(bool inner)
    {
        List<Word> words = [];
        int groups = 0;

        void EndCommand()
        {
            if (words.Count > 0)
            {
                _commands.Add(words);
                words = [];
            }
        }

        while (true)
        {
            char c = Next();
            switch (c)
            {
                case '\0':
                    EndCommand();
                    return !inner && groups == 0 && _at >= _text.Length;
                case ' ' or '\t':
                    _at++;
                    continue;
                case '\\' when Next(1) == '\n' && _at > 0 && _text[_at - 1] is ' ' or '\t':
                    // After a blank a continuation joins nothing. Straight after anything else it could make another operator of it,
                    // and is refused as a word.
                    _at += 2;
                    continue;
                case '\n':
                    EndCommand();
                    _at++;
                    continue;
                case ';' when Next(1) is not (';' or '&' or '|'):
                    EndCommand();
                    _at++;
                    continue;
                case '&' when Next(1) == '>':
                    _at += Next(2) == '>' ? 3 : 2;
                    if (!Target())
                    {
                        return false;
                    }

                    continue;
                case '&' when Next(1) is not ('|' or ';'):
                    EndCommand();
                    _at += Next(1) == '&' ? 2 : 1;
                    continue;
                case '|' when Next(1) is not ('&' or ';'):
                    EndCommand();
                    _at += Next(1) == '|' ? 2 : 1;
                    continue;
                case '(' when words.Count == 0 && Next(1) != '(':
                    _at++;
                    if (!Nested())
                    {
                        return false;
                    }

                    continue;
                case ')' when inner:
                    EndCommand();
                    _at++;
                    return groups == 0;
                case '#' when _substitutions == 0:
                    while (Next() is not ('\0' or '\n'))
                    {
                        _at++;
                    }

                    continue;
                case '<' or '>':
                    if (!Redirection())
                    {
                        return false;
                    }

                    continue;
                default:
                    if (Read() is not Word word)
                    {
                        return false;
                    }

                    if (Next() is '<' or '>' && word.Written.All(char.IsAsciiDigit))
                    {
                        // The descriptor a redirection is for.
                        continue;
                    }

                    if (words.Count > 0)
                    {
                        words.Add(word);
                        continue;
                    }

                    switch (word.Written)
                    {
                        case "}" when groups > 0:
                            groups--;
                            continue;
                        case "{":
                            groups++;
                            _hasTestOrGroup = true;
                            continue;
                        case "}":
                            return false;
                        case "if" or "then" or "elif" or "else" or "while" or "until" or "do" or "fi" or "done" or "!":
                            continue;
                        default:
                            words.Add(word);
                            continue;
                    }
            }
        }
    }

    /// <summary>What is in parentheses, to a depth no one writes by hand.</summary>
    private bool Nested()
    {
        if (_nesting == DeepestNesting)
        {
            return false;
        }

        _nesting++;
        bool read = List(inner: true);
        _nesting--;
        return read;
    }

    /// <summary><c>&lt; file</c>, <c>&gt; file</c>, <c>&gt;&gt; file</c>, <c>&gt;| file</c> and <c>&gt;&amp;1</c>; nothing else that starts with either.</summary>
    private bool Redirection()
    {
        char first = Next();
        _at++;
        if (first == '<')
        {
            return Target();
        }

        if (Next() == '&')
        {
            _at++;
            int from = _at;
            while (char.IsAsciiDigit(Next()) || Next() == '-')
            {
                _at++;
            }

            return _at > from && EndsWord(Next());
        }

        _at += Next() is '>' or '|' ? 1 : 0;
        return Target();
    }

    private bool Target()
    {
        while (Next() is ' ' or '\t')
        {
            _at++;
        }

        return !EndsWord(Next()) && Read() is not null;
    }

    // --- one word

    private Word? Read()
    {
        int start = _at;
        List<Part> parts = [];
        bool splits = false;
        bool globs = false;
        while (!EndsWord(Next()))
        {
            char c = Next();
            switch (c)
            {
                case '\'':
                    int close = _text.IndexOf('\'', _at + 1);
                    if (close < 0 || _text.AsSpan((_at + 1)..close).ContainsAny(Unreadable))
                    {
                        return null;
                    }

                    parts.Add(new Part(_text[(_at + 1)..close], Expands: false));
                    _at = close + 1;
                    break;
                case '"':
                    _at++;
                    if (!Quoted(parts, ref splits))
                    {
                        return null;
                    }

                    break;
                case '$':
                    if (Expansion(parts) is not Kind kind)
                    {
                        return null;
                    }

                    splits |= kind != Kind.Number;
                    break;
                case '{' or '}' or '[' when _at == start && EndsWord(Next(1)):
                    parts.Add(new Part(c.ToString(), Expands: false));
                    _at++;
                    break;
                case '#' when _at == start:
                    // A comment inside a substitution: where that then ends is not worth deciding.
                    return null;
                case > ' ' and <= '~' and not ('\\' or '`' or '{' or '}'):
                    globs |= c is '*' or '?' or '[' or '~';
                    parts.Add(new Part(c.ToString(), Expands: false));
                    _at++;
                    break;
                default:
                    return null;
            }
        }

        // Nothing read: an operator that is not a listed one stands here.
        return _at == start ? null : new Word(_text[start.._at], parts, splits, globs);
    }

    private static readonly System.Buffers.SearchValues<char> Unreadable = System.Buffers.SearchValues.Create("\0\r\a\b\f\v\u001b\u007f");

    /// <summary>From after the opening double quote to after the closing one. No backslash and no backquote.</summary>
    private bool Quoted(List<Part> parts, ref bool splits)
    {
        parts.Add(new Part(string.Empty, Expands: false));
        while (true)
        {
            char c = Next();
            switch (c)
            {
                case '"':
                    _at++;
                    return true;
                case '\0' or '\\' or '`':
                    return false;
                case '$':
                    if (Expansion(parts) is not Kind kind)
                    {
                        return false;
                    }

                    splits |= kind == Kind.Words;
                    break;
                default:
                    if (Unreadable.Contains(c))
                    {
                        return false;
                    }

                    parts.Add(new Part(c.ToString(), Expands: false));
                    _at++;
                    break;
            }
        }
    }

    private enum Kind
    {
        Number,
        Text,

        /// <summary>One word for each argument, in quotes too.</summary>
        Words,
    }

    /// <summary>One expansion from its <c>$</c>; null when it is not a listed one.</summary>
    private Kind? Expansion(List<Part> parts)
    {
        _at++;
        char c = Next();
        if (c == '(')
        {
            if (Next(1) == '(')
            {
                return null;
            }

            _at++;
            _substitutions++;
            bool read = Nested();
            _substitutions--;
            parts.Add(new Part(string.Empty, Expands: true));
            return read ? Kind.Text : null;
        }

        if (c == '{')
        {
            Match braced = Braced().Match(_text, _at);
            if (!braced.Success)
            {
                return null;
            }

            _at += braced.Length;
            parts.Add(new Part(string.Empty, Expands: true));
            return braced.Groups["number"].Success ? Kind.Number : Kind.Text;
        }

        if (c is '?' or '#' or '@' or '*' || char.IsAsciiDigit(c))
        {
            _at++;
            parts.Add(new Part(string.Empty, Expands: true));
            return c is '?' or '#' ? Kind.Number : c is '@' or '*' ? Kind.Words : Kind.Text;
        }

        Match name = Name().Match(_text, _at);
        if (!name.Success)
        {
            return null;
        }

        _at += name.Length;
        parts.Add(new Part(name.Value, Expands: true));
        return Kind.Text;
    }

    /// <summary>
    /// <c>${name}</c>; its length; an exit status by its number; and a name with a plain default (<c>:-</c>, <c>-</c>, <c>:+</c>, <c>+</c>)
    /// or a plain pattern taken off it (<c>#</c>, <c>##</c>, <c>%</c>, <c>%%</c>). Never <c>@</c>, <c>!</c>, <c>:=</c>, a subscript or an offset.
    /// </summary>
    [GeneratedRegex(@"\G\{((?<number>#[A-Za-z_][A-Za-z0-9_]*|\?|#|PIPESTATUS\[[0-9]{1,3}\])|([A-Za-z_][A-Za-z0-9_]*|[0-9]+)((:?[-+]|##?|%%?)[A-Za-z0-9_./*]*)?)\}", RegexOptions.CultureInvariant)]
    private static partial Regex Braced();

    [GeneratedRegex(@"\G[A-Za-z_][A-Za-z0-9_]*", RegexOptions.CultureInvariant)]
    private static partial Regex Name();

    // --- what each command may be

    /// <summary>Any assignment, by how it is written: a name, an array's element, or an addition.</summary>
    [GeneratedRegex(@"^[A-Za-z_][A-Za-z0-9_]*(\[|\+?=)", RegexOptions.CultureInvariant)]
    private static partial Regex AnyAssignment();

    /// <summary>
    /// One to an ordinary name: lower-case letters, which no shell or program reads as a setting of its own but npm's
    /// (<c>npm_config_…</c>).
    /// </summary>
    [GeneratedRegex("^(?!npm_)(?<name>[a-z][a-z0-9_]*)=", RegexOptions.CultureInvariant)]
    private static partial Regex OrdinaryAssignment();

    [GeneratedRegex("^(?!npm_)[a-z][a-z0-9_]*$", RegexOptions.CultureInvariant)]
    private static partial Regex OrdinaryName();

    /// <summary>Every variable the command sets, by assignment or by <c>for</c>, has an ordinary name; and what each value starts with is kept.</summary>
    private bool SetsOnlyOrdinaryNames()
    {
        foreach (IReadOnlyList<Word> words in _commands)
        {
            foreach (Word word in words.TakeWhile(word => AnyAssignment().IsMatch(word.Written)))
            {
                Match assignment = OrdinaryAssignment().Match(word.Written);
                if (!assignment.Success || !Sets(assignment.Groups["name"].Value, StartsPlain(word.Text, word.Parts, assignment.Length)))
                {
                    return false;
                }
            }

            if (words[0].Written == "for"
                && (words.Count < 3 || words[2].Written != "in" || !OrdinaryName().IsMatch(words[1].Written)
                    || !Sets(words[1].Written, words.Skip(3).All(value => StartsPlain(value.Text, value.Parts, 0)))))
            {
                return false;
            }
        }

        return true;
    }

    private bool Sets(string name, bool startsPlain)
    {
        _startsPlain[name] = startsPlain && _startsPlain.GetValueOrDefault(name, true);
        return !SpecialNames.Contains(name);
    }

    /// <summary>The word from <paramref name="from"/> on starts with a character written there that starts a name or a relative path.</summary>
    private static bool StartsPlain(string text, IReadOnlyList<Part> parts, int from)
    {
        // Each part before the first expansion is text, so an index in the word's text is one in theirs.
        int written = parts.TakeWhile(part => !part.Expands).Sum(part => part.Text.Length);
        return from < written && IsPlainStart(text[from]);
    }

    private static bool IsPlainStart(char c) => char.IsAsciiLetterOrDigit(c) || c is '_' or '.';

    private bool IsListed(IReadOnlyList<Word> words)
    {
        if (words.All(word => AnyAssignment().IsMatch(word.Written)))
        {
            return true;
        }

        // An assignment before a command is no listed name, and so is refused: MSBuild for one reads any variable as a property.
        if (words[0].Written != words[0].Text)
        {
            return false;
        }

        IReadOnlyList<Word> arguments = [.. words.Skip(1)];
        string name = words[0].Written;
        switch (name)
        {
            case "for":
                return true;
            case "[":
                _hasTestOrGroup = true;
                return arguments.Count > 0 && arguments[^1] is { IsLiteral: true, Text: "]" } && IsPlainTest([.. arguments.SkipLast(1)]);
            case "test":
                return IsPlainTest(arguments);
            case "printf":
                return arguments.Count > 0 && arguments[0].IsLiteral && PlainFormat().IsMatch(arguments[0].Text);
            case "set":
                return PlainSet().IsMatch(string.Join(' ', arguments.Select(argument => argument.Written)));
            case "exit" or "return" or "break" or "continue":
                return arguments.Count == 0 || arguments is [{ IsOne: true }];
            case "cp" or "mv" or "ln" or "chmod":
                return arguments.All(argument => IsPlainArgument(argument));
            case "make":
                return arguments.All(argument => argument.IsLiteral && PlainTarget().IsMatch(argument.Text));
            case "pytest":
                return arguments.All(argument => IsPlainArgument(argument));
            case "node":
                IReadOnlyList<Word> file = arguments is [{ IsLiteral: true, Text: "--test" or "--check" }, ..] ? [.. arguments.Skip(1)] : arguments;
                return IsFile(file);
            case "npx":
                IReadOnlyList<Word> package = [.. arguments.SkipWhile(argument => argument.Written is "--no-install" or "--no" or "--yes" or "-y")];
                return package.Count > 0 && package.All(argument => IsPlainArgument(argument, scoped: true)) && !package[0].Text.StartsWith('-');
            case "dotnet" when arguments.Count > 0 && arguments[0].Text.EndsWith(".dll", StringComparison.Ordinal) && !arguments[0].Parts[^1].Expands:
                return IsFile(arguments);
            case var _ when Subcommands.TryGetValue(name, out HashSet<string>? subcommands):
                return arguments.Count > 0 && subcommands.Contains(arguments[0].Written) && arguments.All(argument => IsPlainArgument(argument, scoped: name == "npm"));
            default:
                return AnyArguments.Contains(name)
                    || (arguments.All(argument => !argument.Expands) && CommandAllowances.IsReading(name, [.. arguments.Select(argument => new ShellWord(argument.Text, argument.Globs, argument.Written != argument.Text))]));
        }
    }

    /// <summary>
    /// A test of one, two or three words after any <c>!</c>, in a form bash decides by the operator that is written, so no word
    /// that expands can be one; nor <c>-v</c> and <c>-R</c>, which read a variable's name, or <c>-a</c> and <c>-o</c>. No operand is
    /// evaluated: in <c>[</c>, unlike <c>[[</c>, <c>-eq</c> takes only a number as written.
    /// </summary>
    private static bool IsPlainTest(IReadOnlyList<Word> words)
    {
        if (!words.All(word => word.IsOne))
        {
            return false;
        }

        if (words is [{ IsLiteral: true, Text: "!" }, _, ..])
        {
            words = [.. words.Skip(1)];
        }

        return words switch
        {
            [_] => true,
            [{ IsLiteral: true } unary, _] => UnaryTest().IsMatch(unary.Text),
            [_, { IsLiteral: true } binary, _] => BinaryTest().IsMatch(binary.Text),
            _ => false,
        };
    }

    /// <summary>A program's file, by a word that cannot be an option, and then only plain arguments.</summary>
    private bool IsFile(IReadOnlyList<Word> arguments) =>
        arguments.Count > 0 && arguments[0] is { IsOne: true } file && !IsStream().IsMatch(file.Text)
        && (IsPlainArgument(file) ? !file.Text.StartsWith('-') : PlainFile().IsMatch(file.Text) && StartsAsAFile(file))
        && arguments.Skip(1).All(argument => IsPlainArgument(argument));

    /// <summary>It starts with plain text, or with a variable whose every value in this command does and, for when that is empty, plain text after it.</summary>
    private bool StartsAsAFile(Word file)
    {
        IReadOnlyList<Part> parts = [.. file.Parts.SkipWhile(part => !part.Expands && part.Text.Length == 0)];
        return parts.Count > 0
            && (parts[0].Expands
                ? _startsPlain.GetValueOrDefault(parts[0].Text) && (parts.Count == 1 || (!parts[1].Expands && (parts[1].Text is "/" || StartsPlain(parts[1].Text, [parts[1]], 0))))
                : IsPlainStart(parts[0].Text[0]));
    }

    /// <summary>One word as written, of characters that make no command, no glob and no escape to any of the listed programs.</summary>
    private static bool IsPlainArgument(Word word, bool scoped = false) =>
        word.IsLiteral && PlainArgument().IsMatch(word.Text) && !IsStream().IsMatch(word.Text) && (scoped || !word.Text.StartsWith('@'));

    [GeneratedRegex(@"^[A-Za-z0-9_./:=,@+-]+\z", RegexOptions.CultureInvariant)]
    private static partial Regex PlainArgument();

    [GeneratedRegex(@"^[A-Za-z0-9_./-]*\z", RegexOptions.CultureInvariant)]
    private static partial Regex PlainFile();

    [GeneratedRegex(@"^[A-Za-z0-9_.][A-Za-z0-9_./-]*\z", RegexOptions.CultureInvariant)]
    private static partial Regex PlainTarget();

    /// <summary>Its input, by a path or as <c>-</c>: what is there is text the command could have made.</summary>
    [GeneratedRegex(@"^-\z|(^|[=:/])(dev|proc)/", RegexOptions.CultureInvariant)]
    private static partial Regex IsStream();

    /// <summary>A format of text and the usual conversions; never one that starts as an option, nor <c>%n</c>, which names a variable.</summary>
    [GeneratedRegex(@"^(?!-)([^%]|%%|%[-+ 0#]*([1-9][0-9]*)?(\.[0-9]+)?[sbqdiuxXofeEgGc])*\z", RegexOptions.CultureInvariant)]
    private static partial Regex PlainFormat();

    /// <summary><c>set -e</c>, <c>-u</c> and <c>-o pipefail</c>: never <c>-x</c>, which expands PS4.</summary>
    [GeneratedRegex(@"^(-[eu]+|-[eu]*o pipefail)( (-[eu]+|-[eu]*o pipefail))*\z", RegexOptions.CultureInvariant)]
    private static partial Regex PlainSet();

    [GeneratedRegex(@"^-[bcdefghknprstuwxzGLNOS]\z", RegexOptions.CultureInvariant)]
    private static partial Regex UnaryTest();

    [GeneratedRegex(@"^(=|==|!=|<|>|-(eq|ne|lt|le|gt|ge|nt|ot|ef))\z", RegexOptions.CultureInvariant)]
    private static partial Regex BinaryTest();
}
