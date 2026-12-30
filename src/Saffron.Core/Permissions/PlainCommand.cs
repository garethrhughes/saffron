using System.Text;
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
/// continuation after a blank, where it joins nothing. Not: any other escape but <c>\n</c> in double quotes, backquotes, <c>$(( ))</c>, <c>$' '</c>, here-documents,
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

    /// <summary>
    /// Feature 0055 (rule (b)): whether <paramref name="command"/>, which has git in it, is read whole and every command in it is a listed one, git in a form that
    /// <paramref name="isPlainGit"/> knows, a <c>for</c> or a <c>read</c> that sets only names nothing else reads, or a plain <c>set</c>. No <c>cd</c> and no assignment.
    /// </summary>
    /// <param name="isPlainGit">Told each word's text, and whether it expands or globs.</param>
    public static bool IsReadBesideGit(string command, Func<IReadOnlyList<(string Text, bool Expands, bool Globs)>, bool> isPlainGit)
    {
        PlainCommand reader = new(command);
        return reader.List(inner: false) && reader._commands.TrueForAll(words => words[0].Written switch
        {
            "git" => isPlainGit([.. words.Select(word => (word.Text, word.Expands, word.Globs))]),
            "for" => words.Count >= 3 && words[2].Written == "in" && IsUnreadName(words[1].Written),
            "read" => IsPlainRead(words),
            "IFS=" => IsPlainRead([.. words.Skip(1)]),
            "set" => SetBesideGit().IsMatch(string.Join(' ', words.Skip(1).Select(word => word.Written))),
            "cd" => false,
            "grep" or "sed" when ReadsOneFile().IsMatch(string.Join(' ', words.SkipLast(3).Select(word => word.Written)))
                && words is [.., { IsLiteral: true } what, { Written: "--" }, { Written: ['"', '$', .. var name, '"'] }] && OrdinaryName().IsMatch(name) =>
                words[0].Written == "sed" ? PrintedLines().IsMatch(what.Text) : !what.Text.StartsWith('-'),
            _ => !AnyAssignment().IsMatch(words[0].Written) && reader.IsListed(words),
        });
    }

    /// <summary>A <c>grep</c> or <c>sed</c> up to its pattern or lines, with options that only choose what it prints.</summary>
    [GeneratedRegex(@"^(grep( -[nilcvwEFHho]+)*|sed -n)\z")]
    private static partial Regex ReadsOneFile();

    [GeneratedRegex(@"^[0-9]+(,([0-9]+|\$))?p\z")]
    private static partial Regex PrintedLines();

    /// <summary><c>read -r name …</c>, with a <c>-d ''</c> or without.</summary>
    private static bool IsPlainRead(IReadOnlyList<Word> words)
    {
        string[] written = [.. words.Select(word => word.Written)];
        return written is ["read", "-r", "-d", "''", _, ..] ? written.Skip(4).All(IsUnreadName) : written is ["read", "-r", _, ..] && written.Skip(2).All(IsUnreadName);
    }

    /// <summary>A variable's name that no shell, git or package tool reads as a setting.</summary>
    private static bool IsUnreadName(string written) =>
        OrdinaryName().IsMatch(written) && !SpecialNames.Contains(written) && !written.EndsWith("_proxy", StringComparison.Ordinal);

    /// <param name="Written">The word as it stands in the command, to see an assignment or a keyword by.</param>
    /// <param name="Text">What is written in it, without the quotes; an expansion adds nothing.</param>
    /// <param name="Splits">It may become no word or several: an expansion outside quotes that is not a number, or <c>"$@"</c>.</param>
    /// <param name="Globs">It holds a glob, or a tilde, outside quotes.</param>
    private sealed record Word(string Written, string Text, bool Expands, bool Splits, bool Globs)
    {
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
                case '1' or '2' or '>' when Duplicate().Match(_text, _at) is { Success: true } duplicate:
                    _at += duplicate.Length;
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

    /// <summary><c>&lt; file</c>, <c>&gt; file</c>, <c>&gt;&gt; file</c>, and <c>&gt;| file</c>; nothing else that starts with either.</summary>
    private bool Redirection()
    {
        char first = Next();
        _at++;
        if (first == '<')
        {
            return Target();
        }

        _at += Next() is '>' or '|' ? 1 : 0;
        return Target();
    }

    /// <summary>One output sent where the other goes, only as these are written: bash ends <c>&gt;&amp;-</c> at the dash and reads on.</summary>
    [GeneratedRegex(@"\G(2>&1|1?>&2)(?=[ \t\n;&|)]|\z)", RegexOptions.CultureInvariant)]
    private static partial Regex Duplicate();

    private bool Target()
    {
        while (Next() is ' ' or '\t')
        {
            _at++;
        }

        return Read() is not null;
    }

    // --- one word

    private Word? Read()
    {
        int start = _at;
        StringBuilder text = new();
        bool expands = false;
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

                    text.Append(_text, _at + 1, close - _at - 1);
                    _at = close + 1;
                    break;
                case '"':
                    _at++;
                    if (!Quoted(text, ref expands, ref splits))
                    {
                        return null;
                    }

                    break;
                case '$':
                    if (Expansion(ref expands) is not Kind kind)
                    {
                        return null;
                    }

                    splits |= kind != Kind.Number;
                    break;
                case '{' or '}' or '[' when _at == start && EndsWord(Next(1)):
                    text.Append(c);
                    _at++;
                    break;
                case '#' when _at == start:
                    // A comment inside a substitution: where that then ends is not worth deciding.
                    return null;
                // Only ASCII: what else bash takes for a blank depends on the locale.
                case > ' ' and <= '~' and not ('\\' or '`' or '{' or '}'):
                    globs |= c is '*' or '?' or '[' or '~';
                    text.Append(c);
                    _at++;
                    break;
                default:
                    return null;
            }
        }

        // Nothing read: an operator that is not a listed one stands here.
        return _at == start ? null : new Word(_text[start.._at], text.ToString(), expands, splits, globs);
    }

    private static readonly System.Buffers.SearchValues<char> Unreadable = System.Buffers.SearchValues.Create("\0\r\a\b\f\v\u001b\u007f");

    /// <summary>From after the opening double quote to after the closing one. No backslash but in <c>\n</c>, and no backquote.</summary>
    private bool Quoted(StringBuilder text, ref bool expands, ref bool splits)
    {
        while (true)
        {
            char c = Next();
            switch (c)
            {
                case '"':
                    _at++;
                    return true;
                case '\\' when Next(1) == 'n':
                    // Inside double quotes bash leaves these two as they are: a line break to printf.
                    text.Append("\\n");
                    _at += 2;
                    break;
                case '\0' or '\\' or '`':
                    return false;
                case '$':
                    if (Expansion(ref expands) is not Kind kind)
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

                    text.Append(c);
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
    private Kind? Expansion(ref bool expands)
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
            expands = true;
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
            expands = true;
            return braced.Groups["number"].Success ? Kind.Number : Kind.Text;
        }

        if (c is '?' or '#' or '@' or '*' || char.IsAsciiDigit(c))
        {
            _at++;
            expands = true;
            return c is '?' or '#' ? Kind.Number : c is '@' or '*' ? Kind.Words : Kind.Text;
        }

        Match name = Name().Match(_text, _at);
        if (!name.Success)
        {
            return null;
        }

        _at += name.Length;
        expands = true;
        return Kind.Text;
    }

    /// <summary>
    /// <c>${name}</c>; its length; an exit status by its number; and a name with a plain default (<c>:-</c>, <c>-</c>, <c>:+</c>, <c>+</c>)
    /// or a plain pattern taken off it (<c>#</c>, <c>##</c>, <c>%</c>, <c>%%</c>). Never <c>@</c>, <c>!</c>, <c>:=</c>, a subscript or an offset.
    /// </summary>
    [GeneratedRegex(@"\G\{((?<number>#[A-Za-z_][A-Za-z0-9_]*|\?|#|PIPESTATUS\[[0-9]{1,3}\])|([A-Za-z_][A-Za-z0-9_]*|[0-9]+)((:?[-+]|##?|%%?)[A-Za-z0-9_./*]*)?)\}", RegexOptions.CultureInvariant)]
    internal static partial Regex Braced();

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

    /// <summary>Every variable the command sets, by assignment or by <c>for</c>, has an ordinary name.</summary>
    private bool SetsOnlyOrdinaryNames()
    {
        foreach (IReadOnlyList<Word> words in _commands)
        {
            foreach (Word word in words.TakeWhile(word => AnyAssignment().IsMatch(word.Written)))
            {
                Match assignment = OrdinaryAssignment().Match(word.Written);
                if (!assignment.Success || SpecialNames.Contains(assignment.Groups["name"].Value))
                {
                    return false;
                }
            }

            if (words[0].Written == "for"
                && (words.Count < 3 || words[2].Written != "in" || !OrdinaryName().IsMatch(words[1].Written)
                    || SpecialNames.Contains(words[1].Written)))
            {
                return false;
            }
        }

        return true;
    }

    private bool IsListed(IReadOnlyList<Word> words)
    {
        if (words.All(word => AnyAssignment().IsMatch(word.Written)))
        {
            return true;
        }

        if (words is [{ Written: "timeout" }, { IsLiteral: true } limit, _, ..] && CommandAllowances.Duration().IsMatch(limit.Text))
        {
            words = [.. words.Skip(2)];
        }

        IReadOnlyList<Word> arguments = [.. words.Skip(1)];

        // As written, so a name with a quote or an expansion in it is not listed. Nor is an assignment before a command: MSBuild for
        // one reads any variable as a property.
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
                return arguments.Take(2).TakeWhile(argument => argument.IsLiteral).Count() is int written && HasPlainFormat([.. arguments.Take(written).Select(argument => argument.Text)]);
            case "set":
                return PlainSet().IsMatch(string.Join(' ', arguments.Select(argument => argument.Written)));
            case "exit" or "return" or "break" or "continue":
                return arguments.Count == 0 || (arguments.Count == 1 && (arguments[0].Written == "$?" || arguments[0].Written.All(char.IsAsciiDigit)));
            case "cp" or "mv" or "ln" or "chmod":
                return arguments.All(argument => IsPlainArgument(argument));
            case "make":
                return arguments.All(argument => argument.IsLiteral && PlainTarget().IsMatch(argument.Text));
            case "pytest":
                // Its debugger, by an option or in a setting's value, runs what it is sent.
                return arguments.All(argument => IsPlainArgument(argument) && !Debugger().IsMatch(argument.Text));
            case "node":
                IReadOnlyList<Word> file = arguments is [{ IsLiteral: true, Text: "--test" or "--check" }, ..] ? [.. arguments.Skip(1)] : arguments;
                // Written as a path: "inspect" is a debugger, which runs what it is sent.
                return file.Count > 0 && !file[0].Text.StartsWith('-') && file[0].Text.AsSpan().ContainsAny('.', '/') && file.All(argument => IsPlainArgument(argument));
            case "dotnet" when arguments is [{ IsOne: true } program, ..] && PlainAssembly().IsMatch(program.Written):
                // Whatever its start becomes, one word that ends so is no command or option of dotnet's that takes a value (tried with SDK 11).
                return arguments.Skip(1).All(argument => IsPlainArgument(argument));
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

    /// <summary>One word as written, of characters that make no command, no glob and no escape to any of the listed programs.</summary>
    private static bool IsPlainArgument(Word word, bool scoped = false) =>
        word.IsLiteral && PlainArgument().IsMatch(word.Text) && !IsStream().IsMatch(word.Text) && (scoped || !word.Text.StartsWith('@'));

    [GeneratedRegex(@"^[A-Za-z0-9_./:=,@+-]+\z", RegexOptions.CultureInvariant)]
    private static partial Regex PlainArgument();

    [GeneratedRegex(@"\.dll""?\z", RegexOptions.CultureInvariant)]
    private static partial Regex PlainAssembly();

    [GeneratedRegex("pdb|--tr", RegexOptions.CultureInvariant)]
    private static partial Regex Debugger();

    /// <summary>A target, or how many to make at once.</summary>
    [GeneratedRegex(@"^(-j[0-9]+|[A-Za-z0-9_.][A-Za-z0-9_./-]*)\z", RegexOptions.CultureInvariant)]
    private static partial Regex PlainTarget();

    /// <summary>Its input, by a path or as <c>-</c>: what is there is text the command could have made.</summary>
    [GeneratedRegex(@"^-\z|(^|[=:/])(dev|proc)/", RegexOptions.CultureInvariant)]
    private static partial Regex IsStream();

    /// <summary>A format of text and the usual conversions; never one that starts as an option, nor <c>%n</c>, which names a variable.</summary>
    [GeneratedRegex(@"^(?!-)([^%]|%%|%[-+ 0#]*([1-9][0-9]*)?(\.[0-9]+)?[sbqdiuxXofeEgGc])*\z", RegexOptions.CultureInvariant)]
    private static partial Regex PlainFormat();

    /// <summary>Whether what <c>printf</c> is given starts with such a format, or with <c>--</c> and then one, which may start with a dash.</summary>
    internal static bool HasPlainFormat(IReadOnlyList<string> arguments) =>
        arguments is ["--", var format, ..] ? PlainFormat().IsMatch(format.TrimStart('-')) : arguments.Count > 0 && PlainFormat().IsMatch(arguments[0]);

    /// <summary><c>set -e</c>, <c>-u</c> and <c>-o pipefail</c>: never <c>-x</c>, which expands PS4.</summary>
    [GeneratedRegex(@"^(-[eu]+|-[eu]*o pipefail)( (-[eu]+|-[eu]*o pipefail))*\z", RegexOptions.CultureInvariant)]
    private static partial Regex PlainSet();

    /// <summary>Beside git: what stops a script sooner or later, or shows it, turned on or off, and nothing else of <c>set</c>.</summary>
    [GeneratedRegex(@"^([-+][eux]+|[-+][eux]*o (errexit|nounset|xtrace|pipefail))( ([-+][eux]+|[-+][eux]*o (errexit|nounset|xtrace|pipefail)))*\z", RegexOptions.CultureInvariant)]
    internal static partial Regex SetBesideGit();

    [GeneratedRegex(@"^-[bcdefghknprstuwxzGLNOS]\z", RegexOptions.CultureInvariant)]
    private static partial Regex UnaryTest();

    [GeneratedRegex(@"^(=|==|!=|<|>|-(eq|ne|lt|le|gt|ge|nt|ot|ef))\z", RegexOptions.CultureInvariant)]
    private static partial Regex BinaryTest();
}
