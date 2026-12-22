using System.Text;
using System.Text.RegularExpressions;

namespace Saffron.Git;

/// <summary>
/// Whether a filter's <c>%f</c>, the name of a file an agent makes, is read as code, or names the file that is run (ADR 0075, amendment 5).
/// Git writes it in single quotes of its own and hands the line to a shell, so a plain one is one word: safe as a program's argument, but not as
/// the program, nor as a shell's or an interpreter's script or code. Read from the words; what a script does with the name it is given is
/// not seen, nor a name that starts with a dash, which a program takes for an option (risk R-086).
/// </summary>
internal static partial class FileNameAsCode
{
    /// <summary>Words that only start the command after them. A shell is not one: its first word is a script.</summary>
    private static readonly HashSet<string> Prefixes = new(StringComparer.Ordinal)
    {
        "env", "exec", "command", "nohup", "nice", "ionice", "time", "timeout", "setsid", "xargs", "stdbuf", "sudo", "doas", "busybox",
        "if", "then", "elif", "else", "while", "until", "do", "!", "{",
    };

    private static readonly HashSet<string> Shells = new(StringComparer.Ordinal) { "sh", "bash", "dash", "zsh", "ksh", "ash", "mksh", "fish" };

    private static readonly HashSet<string> Awks = new(StringComparer.Ordinal) { "awk", "gawk", "mawk", "nawk" };

    public static bool Reads(string command)
    {
        ArgumentNullException.ThrowIfNull(command);
        return Words(command) is not { } commands || ValueOfC().IsMatch(command) || commands.Any(RunsName);
    }

    /// <summary>Whether <c>%f</c> is in the text, and not as <c>%%f</c>, which git writes as a plain <c>%f</c>.</summary>
    private static bool HasPath(string text) => text.Replace("%%", string.Empty, StringComparison.Ordinal).Contains("%f", StringComparison.Ordinal);

    /// <summary>The line's commands, each as its words without their quotes; null when a <c>%f</c> is inside quotes or after a backslash, where git's own quotes close them.</summary>
    private static List<List<string>>? Words(string command)
    {
        List<List<string>> commands = [[]];
        StringBuilder word = new();
        bool started = false;
        char quote = '\0';
        for (int index = 0; index < command.Length; index++)
        {
            char one = command[index];
            if (one == '%' && index + 1 < command.Length)
            {
                if (command[index + 1] == 'f' && quote != '\0')
                {
                    return null;
                }

                word.Append(one);
                started = true;
                if (command[index + 1] is 'f' or '%')
                {
                    word.Append(command[++index]);
                }
            }
            else if (one == '\\' && quote != '\'')
            {
                if (HasPath(command[(index + 1)..Math.Min(index + 3, command.Length)]))
                {
                    return null;
                }

                if (index + 1 < command.Length)
                {
                    word.Append(command[++index]);
                    started = true;
                }
            }
            else if (quote != '\0' ? one == quote : one is '\'' or '"')
            {
                quote = quote == '\0' ? one : '\0';
                started = true;
            }
            else if (quote == '\0' && (char.IsWhiteSpace(one) || one is ';' or '&' or '|' or '(' or ')' or '`' or '<' or '>'))
            {
                End();
                if (one is '<' or '>')
                {
                    commands[^1].Add(one.ToString());
                }
                else if (one is '\n' || !char.IsWhiteSpace(one))
                {
                    commands.Add([]);
                }
            }
            else
            {
                word.Append(one);
                started = true;
            }
        }

        End();
        return commands;

        void End()
        {
            if (started)
            {
                commands[^1].Add(word.ToString());
            }

            word.Clear();
            started = false;
        }
    }

    /// <summary>One command: past what only starts it, its program is the name, or runs it.</summary>
    private static bool RunsName(List<string> words)
    {
        bool prefixed = false;
        for (int index = 0; index < words.Count; index++)
        {
            string word = words[index];
            if (word is "<" or ">")
            {
                index++;
            }
            else if (prefixed && word.StartsWith('-'))
            {
                index += PrefixValue().IsMatch(word) ? 1 : 0;
            }
            else if (Prefixes.Contains(Path.GetFileName(word)))
            {
                prefixed = true;
            }
            else if (!Assignment().IsMatch(word) && !(prefixed && char.IsAsciiDigit(word.FirstOrDefault())))
            {
                string program = Path.GetFileName(word);
                List<string> rest = words[(index + 1)..];
                return HasPath(word)
                    || (program == "eval" ? rest.Any(HasPath)
                        : Awks.Contains(program) ? TakesName(rest, AwkValue(), AwkCode(), names: AwkVariable())
                        : program is "." or "source" || Shells.Contains(program) ? TakesName(rest, ShellValue(), ShellCode())
                        : Python().IsMatch(program) ? TakesName(rest, PythonValue(), PythonCode())
                        : program == "perl" ? TakesName(rest, PerlValue(), PerlCode())
                        : program == "sed" ? TakesName(rest, SedValue(), SedCode())
                        : program == "php" ? TakesName(rest, PhpValue(), PhpCode())
                        : Lua().IsMatch(program) ? TakesName(rest, LuaValue(), Never())
                        : program == "ruby" ? TakesName(rest, RubyValue(), RubyCode())
                        : program is "node" or "nodejs" && TakesName(rest, NodeValue(), NodeCode()));
            }
        }

        return false;
    }

    /// <summary>
    /// The name is among an interpreter's words up to its script, or in any code given by an option after which more options may follow. What
    /// comes after those is the script's to read.
    /// </summary>
    /// <param name="valued">An option whose value is the next word.</param>
    /// <param name="coded">An option that gives code (or a file of it): in the word itself (<c>code</c>) or, when that is empty, in the next one that is no option.</param>
    /// <param name="names">Options that only name values, which are not run.</param>
    private static bool TakesName(List<string> words, Regex valued, Regex coded, Regex? names = null)
    {
        bool given = false;
        bool pending = false;
        for (int index = 0; index < words.Count; index++)
        {
            string word = words[index];
            if (names?.Match(word) is { Success: true } named)
            {
                index += named.Groups["value"].Length == 0 ? 1 : 0;
                continue;
            }

            bool isOption = word == "<" || (word.Length > 1 && word[0] is '-' or '+');
            if (!isOption && given && !pending)
            {
                return false;
            }

            if (HasPath(word))
            {
                return true;
            }

            if (!isOption)
            {
                if (!pending)
                {
                    return false;
                }

                pending = false;
            }
            else if (coded.Match(word) is { Success: true } code)
            {
                given = true;
                pending = code.Groups["code"].Length == 0;
            }
            else if (!pending && valued.IsMatch(word) && ++index < words.Count && HasPath(words[index]))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Whatever the program, <c>-c %f</c> is likely to be a command (<c>su -c</c>, <c>flock x -c</c>).</summary>
    [GeneratedRegex(@"\s-[A-Za-z]*c\s+%f", RegexOptions.CultureInvariant)]
    private static partial Regex ValueOfC();

    [GeneratedRegex(@"\A[A-Za-z_][A-Za-z0-9_]*=", RegexOptions.CultureInvariant)]
    private static partial Regex Assignment();

    [GeneratedRegex(@"\A-[uCskInLPda]\z", RegexOptions.CultureInvariant)]
    private static partial Regex PrefixValue();

    [GeneratedRegex(@"\A(?:[-+][A-Za-z]*[oO]|--rcfile|--init-file)\z", RegexOptions.CultureInvariant)]
    private static partial Regex ShellValue();

    [GeneratedRegex(@"\A-[A-Za-z]*c[A-Za-z]*(?<code>)\z", RegexOptions.CultureInvariant)]
    private static partial Regex ShellCode();

    [GeneratedRegex(@"\A(?:python|pypy)[0-9.]*\z", RegexOptions.CultureInvariant)]
    private static partial Regex Python();

    [GeneratedRegex(@"\A(?:-[A-Za-z]*[WX]|--check-hash-based-pycs)\z", RegexOptions.CultureInvariant)]
    private static partial Regex PythonValue();

    [GeneratedRegex(@"\A-[bBdEhiIOPqRsSuvx]*[cm](?<code>.*)\z", RegexOptions.CultureInvariant | RegexOptions.Singleline)]
    private static partial Regex PythonCode();

    [GeneratedRegex(@"\A-I\z", RegexOptions.CultureInvariant)]
    private static partial Regex PerlValue();

    [GeneratedRegex(@"\A-[acfghlnpsStTuUwWX0-7]*[eE](?<code>.*)\z", RegexOptions.CultureInvariant | RegexOptions.Singleline)]
    private static partial Regex PerlCode();

    [GeneratedRegex(@"\A(?:-[IrCE]|--encoding|--external-encoding|--internal-encoding)\z", RegexOptions.CultureInvariant)]
    private static partial Regex RubyValue();

    [GeneratedRegex(@"\A-[aclnpsSvw0-7]*e(?<code>.*)\z", RegexOptions.CultureInvariant | RegexOptions.Singleline)]
    private static partial Regex RubyCode();

    [GeneratedRegex(@"\A(?:-r|-C|--require|--import|--loader|--experimental-loader|--conditions)\z", RegexOptions.CultureInvariant)]
    private static partial Regex NodeValue();

    [GeneratedRegex(@"\A(?:-pe|-e|-p|--eval|--print)(?:=(?<code>.*))?\z", RegexOptions.CultureInvariant | RegexOptions.Singleline)]
    private static partial Regex NodeCode();

    [GeneratedRegex(@"\A(?:-l|--line-length)\z", RegexOptions.CultureInvariant)]
    private static partial Regex SedValue();

    [GeneratedRegex(@"\A(?:-[nErsuz]*[ef]|--expression=?|--file=?)(?<code>.*)\z", RegexOptions.CultureInvariant | RegexOptions.Singleline)]
    private static partial Regex SedCode();

    [GeneratedRegex(@"\A-[dcztS]\z", RegexOptions.CultureInvariant)]
    private static partial Regex PhpValue();

    [GeneratedRegex(@"\A-[nq]*[rfBRFE](?<code>.*)\z", RegexOptions.CultureInvariant | RegexOptions.Singleline)]
    private static partial Regex PhpCode();

    [GeneratedRegex(@"\Alua(?:jit)?[0-9.]*\z", RegexOptions.CultureInvariant)]
    private static partial Regex Lua();

    /// <summary>Lua's code does not take its script's place: both run.</summary>
    [GeneratedRegex(@"\A-[el]\z", RegexOptions.CultureInvariant)]
    private static partial Regex LuaValue();

    [GeneratedRegex(@"(?!)", RegexOptions.CultureInvariant)]
    private static partial Regex Never();

    [GeneratedRegex(@"\A-F\z", RegexOptions.CultureInvariant)]
    private static partial Regex AwkValue();

    [GeneratedRegex(@"\A(?:-[fe]|--file=?|--source=?)(?<code>.*)\z", RegexOptions.CultureInvariant | RegexOptions.Singleline)]
    private static partial Regex AwkCode();

    [GeneratedRegex(@"\A(?:-v|--assign=?)(?<value>.*)\z", RegexOptions.CultureInvariant | RegexOptions.Singleline)]
    private static partial Regex AwkVariable();
}
