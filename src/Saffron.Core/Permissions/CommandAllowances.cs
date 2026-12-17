using System.Text.RegularExpressions;
using Saffron.Contracts.Threads;

namespace Saffron.Core.Permissions;

/// <summary>
/// Which thread allowance covers a command (feature 0031; ADR 0072, points 2 to 4): <see cref="ThreadAllowance.Reading"/>
/// when every part is a listed reading program in a listed form, <see cref="ThreadAllowance.BuildsAndTests"/> when the first
/// part is a listed build or test and every later part is reading, otherwise null. It parses the command
/// (<see cref="ShellWords"/>) and accepts only what its tables list: a positive allowlist that fails closed. Git is never
/// covered (D-1). Its lists grow only by record.
/// </summary>
public static partial class CommandAllowances
{
    /// <summary>The program that may lead a part, with a duration and nothing else (feature 0031, "Structure allowed").</summary>
    private const string Timeout = "timeout";

    /// <summary>Whether <paramref name="held"/> covers what <see cref="Classify"/> said of a command: builds and tests include reading (D-2).</summary>
    public static bool Covers(IReadOnlyCollection<ThreadAllowance> held, ThreadAllowance needed)
    {
        ArgumentNullException.ThrowIfNull(held);
        return held.Contains(needed) || (needed == ThreadAllowance.Reading && held.Contains(ThreadAllowance.BuildsAndTests));
    }

    /// <summary>The allowance that covers <paramref name="command"/>, or null when none does or it cannot be read.</summary>
    public static ThreadAllowance? Classify(string command)
    {
        ArgumentNullException.ThrowIfNull(command);
        if (ShellWords.Parts(command) is not { } parts)
        {
            return null;
        }

        ThreadAllowance result = ThreadAllowance.Reading;
        for (int index = 0; index < parts.Count; index++)
        {
            if (WithoutTimeout(parts[index]) is not { Count: > 0 } words || !IsProgramName(words[0]))
            {
                return null;
            }

            string program = words[0].Text;
            IReadOnlyList<ShellWord> arguments = [.. words.Skip(1)];
            if (index == 0 && IsBuildOrTest(program, arguments))
            {
                result = ThreadAllowance.BuildsAndTests;
                continue;
            }

            if (!ReadingPrograms.TryGetValue(program, out Func<IReadOnlyList<ShellWord>, bool>? accepts) || !accepts(arguments))
            {
                return null;
            }
        }

        return result;
    }

    /// <summary>The part's words after a leading <c>timeout &lt;duration&gt;</c>, or the part itself; null when the timeout has anything else.</summary>
    private static IReadOnlyList<ShellWord>? WithoutTimeout(IReadOnlyList<ShellWord> words)
    {
        if (words[0] is not { Text: Timeout, Quoted: false })
        {
            return words;
        }

        return words.Count > 2 && words[1] is { Quoted: false, HasGlob: false } duration && Duration().IsMatch(duration.Text) && words[2].Text != Timeout
            ? [.. words.Skip(2)]
            : null;
    }

    /// <summary>A program named by a plain word: no quotes, no glob, no path, no assignment.</summary>
    private static bool IsProgramName(ShellWord word) => word is { Quoted: false, HasGlob: false } && ProgramName().IsMatch(word.Text);

    [GeneratedRegex(@"^[0-9]+(\.[0-9]+)?[smhd]?$", RegexOptions.CultureInvariant)]
    private static partial Regex Duration();

    [GeneratedRegex(@"^[a-z0-9][a-z0-9._+-]*$", RegexOptions.CultureInvariant)]
    private static partial Regex ProgramName();

    // Builds and tests (feature 0031): the first part only, with any arguments that pass the structure rules and no glob.

    private static readonly string[] DotnetVerbs = ["build", "test", "restore"];
    private static readonly string[] CargoVerbs = ["build", "test", "check"];
    private static readonly string[] GoVerbs = ["build", "test", "vet"];

    /// <summary>
    /// As built: options that name a program for the build to run in place of its own (go's <c>-exec</c>, <c>-toolexec</c>,
    /// <c>-vettool</c>; cargo's <c>--config</c>, which can set a runner; npm's <c>--script-shell</c>) are not covered.
    /// </summary>
    private static bool IsBuildOrTest(string program, IReadOnlyList<ShellWord> arguments)
    {
        if (arguments.Any(argument => argument.HasGlob))
        {
            return false;
        }

        string verb = arguments.Count > 0 ? arguments[0].Text : string.Empty;
        return program switch
        {
            "dotnet" => DotnetVerbs.Contains(verb),
            "cargo" => CargoVerbs.Contains(verb) && !arguments.Any(argument => argument.Text.StartsWith("--config", StringComparison.Ordinal)),
            "go" => GoVerbs.Contains(verb) && !arguments.Any(argument => GoRunsAProgram().IsMatch(argument.Text)),
            "npm" => verb == "test" && !arguments.Any(argument => argument.Text.StartsWith("--script-shell", StringComparison.Ordinal)),
            "pytest" => true,
            "python" or "python3" => arguments.Count >= 2 && verb == "-m" && arguments[1].Text == "pytest",
            _ => false,
        };
    }

    [GeneratedRegex(@"^--?(exec|toolexec|vettool)(=|$)", RegexOptions.CultureInvariant)]
    private static partial Regex GoRunsAProgram();

    // Reading programs (feature 0031, the table "Reading programs and forms"). Each is a positive rule.

    private static readonly Dictionary<string, Func<IReadOnlyList<ShellWord>, bool>> ReadingPrograms = new(StringComparer.Ordinal)
    {
        // GNU grep: no option writes a file or runs a program. The ugrep options that do (a system whose grep is ugrep) are
        // refused as well, by name and by any abbreviation of it.
        ["grep"] = Grep,
        ["egrep"] = Grep,
        ["fgrep"] = Grep,
        ["rg"] = arguments => Options.Rg.Accepts(arguments),
        ["cat"] = arguments => Options.Cat.Accepts(arguments),
        ["head"] = arguments => Options.Head.Accepts(arguments),
        ["tail"] = arguments => Options.Tail.Accepts(arguments) && !arguments.Any(argument => argument.Text.StartsWith('+')),
        ["wc"] = arguments => Options.Wc.Accepts(arguments),
        ["ls"] = arguments => Options.Ls.Accepts(arguments),
        ["stat"] = arguments => Options.Stat.Accepts(arguments),
        ["pwd"] = arguments => Options.Pwd.Accepts(arguments),
        ["true"] = arguments => Options.True.Accepts(arguments),
        ["echo"] = arguments => true,
        ["file"] = arguments => Options.File.Accepts(arguments),
        ["find"] = FindAccepts,
        ["sed"] = SedAccepts,
        ["sort"] = arguments => Options.Sort.Accepts(arguments),
        ["uniq"] = arguments => Options.Uniq.Accepts(arguments),
        ["cut"] = arguments => Options.Cut.Accepts(arguments),
        ["tr"] = arguments => Options.Tr.Accepts(arguments),
        ["diff"] = arguments => Options.Diff.Accepts(arguments),
        ["which"] = WhichAccepts,
        ["cd"] = arguments => arguments is [{ HasGlob: false, Text: [not '-', ..] }],
    };

    /// <summary>
    /// grep's operands (D-3): a glob is allowed in a file operand, never in the pattern: the first operand when no
    /// <c>-e</c> or <c>-f</c> gives one, nor an argument of those options.
    /// </summary>
    private static bool Grep(IReadOnlyList<ShellWord> arguments) => Options.Grep.Accepts(arguments, patternOptions: "ef", patternLongOptions: ["--regexp", "--file"]);

    /// <summary>
    /// GNU find, positive: paths, then only the tests, options, operators and actions listed here, each with the arguments it
    /// takes. Every action that runs (<c>-exec</c>, <c>-execdir</c>, <c>-ok</c>, <c>-okdir</c>), deletes (<c>-delete</c>) or
    /// writes a file (<c>-fprint</c>, <c>-fprint0</c>, <c>-fprintf</c>, <c>-fls</c>) is absent, so not covered. No glob.
    /// </summary>
    private static bool FindAccepts(IReadOnlyList<ShellWord> arguments)
    {
        if (arguments.Any(argument => argument.HasGlob))
        {
            return false;
        }

        bool inExpression = false;
        for (int index = 0; index < arguments.Count; index++)
        {
            string word = arguments[index].Text;
            if (!inExpression && word is "-H" or "-L" or "-P")
            {
                continue;
            }

            if (word is "(" or ")" or "!" or ",")
            {
                inExpression = true;
                continue;
            }

            if (!word.StartsWith('-'))
            {
                // A path, before the expression; after it, a word find would not read as one.
                if (inExpression)
                {
                    return false;
                }

                continue;
            }

            inExpression = true;
            int takes = FindArity(word);
            if (takes < 0)
            {
                return false;
            }

            index += takes;
            if (index >= arguments.Count && takes > 0)
            {
                return false;
            }
        }

        return true;
    }

    private static readonly HashSet<string> FindWithoutArgument = new(StringComparer.Ordinal)
    {
        "-print", "-print0", "-ls", "-prune", "-quit", "-true", "-false", "-empty", "-readable", "-writable", "-executable", "-nouser",
        "-nogroup", "-depth", "-xdev", "-mount", "-noleaf", "-daystart", "-follow", "-ignore_readdir_race", "-noignore_readdir_race",
        "-warn", "-nowarn", "-not", "-a", "-o", "-and", "-or",
    };

    private static readonly HashSet<string> FindWithArgument = new(StringComparer.Ordinal)
    {
        "-name", "-iname", "-path", "-ipath", "-wholename", "-iwholename", "-regex", "-iregex", "-type", "-xtype", "-size", "-mtime",
        "-mmin", "-atime", "-amin", "-ctime", "-cmin", "-newer", "-anewer", "-cnewer", "-perm", "-user", "-group", "-uid", "-gid",
        "-links", "-inum", "-samefile", "-lname", "-ilname", "-used", "-fstype", "-maxdepth", "-mindepth", "-regextype", "-printf",
        "-files0-from",
    };

    /// <summary>How many arguments a find word takes, or -1 when it is not listed.</summary>
    private static int FindArity(string word) =>
        FindWithoutArgument.Contains(word) ? 0
        : FindWithArgument.Contains(word) || FindNewer().IsMatch(word) ? 1
        : -1;

    [GeneratedRegex("^-newer[aBcmt][aBcmt]$", RegexOptions.CultureInvariant)]
    private static partial Regex FindNewer();

    /// <summary>
    /// GNU sed, positive: only <c>-n</c>, <c>-E</c>, <c>-r</c>, <c>-s</c>, <c>-z</c>, <c>-u</c> and <c>-e SCRIPT</c>, no long
    /// option, and every script only <c>p</c> commands (<see cref="SedScript"/>). No glob.
    /// </summary>
    private static bool SedAccepts(IReadOnlyList<ShellWord> arguments)
    {
        if (arguments.Any(argument => argument.HasGlob))
        {
            return false;
        }

        List<string> scripts = [];
        bool operandScript = true;
        bool options = true;
        for (int index = 0; index < arguments.Count; index++)
        {
            string word = arguments[index].Text;
            if (options && word == "--")
            {
                options = false;
                continue;
            }

            if (options && word.Length > 1 && word[0] == '-')
            {
                if (word[1] == '-')
                {
                    return false;
                }

                for (int at = 1; at < word.Length; at++)
                {
                    char option = word[at];
                    if (option == 'e')
                    {
                        string? script = at + 1 < word.Length ? word[(at + 1)..] : index + 1 < arguments.Count ? arguments[++index].Text : null;
                        if (script is null)
                        {
                            return false;
                        }

                        scripts.Add(script);
                        operandScript = false;
                        break;
                    }

                    if (!"nErszu".Contains(option, StringComparison.Ordinal))
                    {
                        return false;
                    }
                }

                continue;
            }

            if (operandScript && scripts.Count == 0)
            {
                scripts.Add(word);
                operandScript = false;
            }
        }

        return scripts.Count > 0 && scripts.All(SedScript.PrintsOnly);
    }

    /// <summary>Debian's which: <c>-a</c> and <c>-s</c>, and names with no path and no glob.</summary>
    private static bool WhichAccepts(IReadOnlyList<ShellWord> arguments)
    {
        foreach (ShellWord argument in arguments)
        {
            if (argument.HasGlob || argument.Text.Contains('/', StringComparison.Ordinal) || argument.Text.Length == 0)
            {
                return false;
            }

            if (argument.Text.StartsWith('-') && argument.Text[1..].Any(option => option is not ('a' or 's')))
            {
                return false;
            }
        }

        return true;
    }
}
