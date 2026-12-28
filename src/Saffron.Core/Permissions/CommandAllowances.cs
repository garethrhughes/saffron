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

    /// <summary>
    /// The shell's own commands, which no program on the search path can stand in for (round 2, infosec L-3).
    /// </summary>
    private static readonly HashSet<string> Builtins = new(StringComparer.Ordinal) { "cd", "echo", "pwd", "true" };

    /// <summary>
    /// The allowance that covers <paramref name="command"/> by its text alone, or null when none does or it cannot be read.
    /// For tests only (round 3, infosec N-4): every program counts as found.
    /// </summary>
    internal static ThreadAllowance? Classify(string command) => Classify(command, static _ => true);

    /// <summary>
    /// The allowance that covers <paramref name="command"/>, or null when none does or it cannot be read. Round 2 (infosec
    /// L-3): every reading program, and <c>timeout</c>, must be one <paramref name="systemProgram"/> finds in the system's own
    /// folders; a shell builtin needs no lookup, except under <c>timeout</c>, which runs a program by that name (round 3,
    /// infosec N-2); a build's program is found wherever the toolchains put it.
    /// </summary>
    public static ThreadAllowance? Classify(string command, Func<string, bool> systemProgram)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(systemProgram);
        if (ShellWords.Parts(command) is not { } parts)
        {
            return null;
        }

        ThreadAllowance result = ThreadAllowance.Reading;
        for (int index = 0; index < parts.Count; index++)
        {
            if (PartOf(parts[index], systemProgram) is not { } part)
            {
                return null;
            }

            if (index == 0 && BuildArguments.Accepts(part.Program, part.Arguments))
            {
                result = ThreadAllowance.BuildsAndTests;
                continue;
            }

            if (!IsReading(part, systemProgram))
            {
                return null;
            }
        }

        return result;
    }

    /// <summary>One part of a command as its program and arguments, with a leading <c>timeout</c> taken off.</summary>
    internal sealed record CommandPart(string Program, IReadOnlyList<ShellWord> Arguments, bool UnderTimeout);

    /// <summary>
    /// The part, or null when its program isn't a plain name, its <c>timeout</c> isn't the listed form, or an argument reaches outside
    /// the folder by a glob, a device or another process's view. Shared with <see cref="NetworkCommand"/>.
    /// </summary>
    internal static CommandPart? PartOf(IReadOnlyList<ShellWord> part, Func<string, bool> systemProgram)
    {
        if (WithoutTimeout(part) is not { Count: > 0 } words || !IsProgramName(words[0]))
        {
            return null;
        }

        bool underTimeout = words.Count != part.Count;
        if (underTimeout && !systemProgram(Timeout))
        {
            return null;
        }

        IReadOnlyList<ShellWord> arguments = [.. words.Skip(1)];
        return arguments.Any(argument => ReachesOutside(argument) || NamesADevice(Tidy(argument.Text)) || NamesAProcessRoot(Tidy(argument.Text)))
            ? null
            : new CommandPart(words[0].Text, arguments, underTimeout);
    }

    /// <summary>Whether <paramref name="part"/> is a listed reading program, the system's own or a builtin, in a listed form.</summary>
    internal static bool IsReading(CommandPart part, Func<string, bool> systemProgram) =>
        IsReading(part.Program, part.Arguments) && ((!part.UnderTimeout && Builtins.Contains(part.Program)) || systemProgram(part.Program));

    /// <summary>Whether <paramref name="program"/> is a listed reading program and <paramref name="arguments"/> a listed form of it, by their text alone (issue #35: the git guard's question, not an allowance).</summary>
    internal static bool IsReading(string program, IReadOnlyList<ShellWord> arguments) =>
        ReadingPrograms.TryGetValue(program, out Func<IReadOnlyList<ShellWord>, bool>? accepts) && accepts(arguments);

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
    internal static partial Regex Duration();

    [GeneratedRegex(@"^[a-z0-9][a-z0-9._+-]*$", RegexOptions.CultureInvariant)]
    private static partial Regex ProgramName();

    // Builds and tests (feature 0031): the first part only, with the arguments BuildArguments lists (round 2, infosec M-1).

    /// <summary>Round 3 (B3): the word with every <c>//</c> made one slash and every <c>/./</c> taken out, as the system reads a path.</summary>
    private static string Tidy(string word)
    {
        string tidied = word;
        string previous;
        do
        {
            previous = tidied;
            tidied = tidied.Replace("//", "/", StringComparison.Ordinal).Replace("/./", "/", StringComparison.Ordinal);
        }
        while (tidied != previous);

        return tidied;
    }

    /// <summary>
    /// Round 3 (B3): a glob in a word that names a place outside the folder: a path from the root, after an option's
    /// <c>=</c> or <c>:</c> or a short option, or one that climbs with <c>..</c>. What it expands to cannot be checked.
    /// </summary>
    private static bool ReachesOutside(ShellWord word) =>
        word.HasGlob && (Rooted(word.Text) || word.Text.Split('/').Contains(".."));

    /// <summary>Whether a <c>/</c> in the word starts a path from the root.</summary>
    private static bool Rooted(string word)
    {
        for (int at = word.IndexOf('/', StringComparison.Ordinal); at >= 0; at = word.IndexOf('/', at + 1))
        {
            if (RootedAt(word[..at]))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Whether a path that follows <paramref name="before"/> in a word starts from the root (or climbs to it).</summary>
    private static bool RootedAt(string before) =>
        before.Length == 0 || before[^1] is '=' or ':' || before.EndsWith("..", StringComparison.Ordinal) || ShortOption().IsMatch(before);

    /// <summary>
    /// Round 3 (B3): a word that reaches another process's view of the system through <c>/proc</c>: its <c>root</c>,
    /// <c>cwd</c>, <c>fd</c> or <c>map_files</c> (<c>/proc/self/root/dev/zero</c>, <c>/proc/self/fd/0</c>).
    /// </summary>
    private static bool NamesAProcessRoot(string word)
    {
        for (int at = word.IndexOf("/proc/", StringComparison.Ordinal); at >= 0; at = word.IndexOf("/proc/", at + 1, StringComparison.Ordinal))
        {
            if (RootedAt(word[..at]) && word[(at + 6)..].Split('/').Skip(1).Any(segment => segment is "root" or "cwd" or "fd" or "map_files" or "task"))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Round 2 (infosec L-5): a word that names a device other than <c>/dev/null</c> (<c>/dev/zero</c>, <c>/dev/tty</c>, the
    /// folder itself), alone, after an option's <c>=</c> or <c>:</c>, after a short option, or reached by climbing with
    /// <c>..</c>. A folder named <c>dev</c> inside the project (<c>scripts/dev/x</c>) is not one.
    /// </summary>
    private static bool NamesADevice(string word)
    {
        for (int at = word.IndexOf("/dev", StringComparison.Ordinal); at >= 0; at = word.IndexOf("/dev", at + 1, StringComparison.Ordinal))
        {
            bool whole = at + 4 == word.Length || word[at + 4] == '/';
            if (whole && RootedAt(word[..at]) && !string.Equals(word[at..], "/dev/null", StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    [GeneratedRegex("^-[A-Za-z]+$", RegexOptions.CultureInvariant)]
    private static partial Regex ShortOption();

    // Reading programs (feature 0031, the table "Reading programs and forms"). Each is a positive rule. One added here is also let
    // through by the git guard beside a test or in a group (PlainCommand, ADR 0030 amendment 1).

    private static readonly Dictionary<string, Func<IReadOnlyList<ShellWord>, bool>> ReadingPrograms = new(StringComparer.Ordinal)
    {
        // GNU grep: no option writes a file or runs a program. The ugrep options that do (a system whose grep is ugrep) are
        // refused as well, by name and by any abbreviation of it.
        ["grep"] = Grep,
        ["egrep"] = Grep,
        ["fgrep"] = Grep,
        ["rg"] = arguments => Options.Rg.Operands(arguments) is { } operands && !operands.Any(IsTheRoot),
        ["cat"] = arguments => Options.Cat.Accepts(arguments),
        ["head"] = arguments => Options.Head.Accepts(arguments),
        ["tail"] = arguments => Options.Tail.Accepts(arguments),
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
    /// <c>-e</c> or <c>-f</c> gives one, nor an argument of those options. Round 3 (B3): and no operand is the root, whose
    /// search would reach <c>/dev</c>.
    /// </summary>
    private static bool Grep(IReadOnlyList<ShellWord> arguments) =>
        Options.Grep.Operands(arguments, patternOptions: "ef", patternLongOptions: ["--regexp", "--file"]) is { } operands && !operands.Any(IsTheRoot);

    /// <summary>
    /// Round 3 (B3): an operand that is the root, however written (<c>/</c>, <c>//</c>, <c>/.</c>). Round 4 (reviewer, D-29):
    /// or that may reach it: a path from the root with a <c>..</c> segment (<c>/usr/..</c>), or a relative path that climbs
    /// above the working folder (<c>../x</c>), whose depth the classifier cannot know.
    /// </summary>
    private static bool IsTheRoot(ShellWord operand)
    {
        string path = Tidy(operand.Text);
        string[] segments = path.Split('/');
        if (path.StartsWith('/'))
        {
            return path.TrimEnd('.').Trim('/').Length == 0 || segments.Contains("..");
        }

        int depth = 0;
        foreach (string segment in segments)
        {
            depth += segment switch { ".." => -1, "" or "." => 0, _ => 1 };
            if (depth < 0)
            {
                return true;
            }
        }

        return false;
    }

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
