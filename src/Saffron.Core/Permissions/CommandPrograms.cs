using System.Text.RegularExpressions;

namespace Saffron.Core.Permissions;

/// <summary>
/// Which programs a command starts, by its text alone (feature 0056, AC-10a): a no of the user's to one keeps every command that starts one of the same from running without anyone
/// being asked. It never lets anything run, so what it can't tell it says, and its caller then lets nothing run unasked. It is read by <see cref="ShellWords"/>, as the allowances are.
/// </summary>
/// <remarks>What a program starts in its turn isn't seen: <c>make test</c> isn't known to be a <c>dotnet test</c>.</remarks>
internal static partial class CommandPrograms
{
    /// <summary>What says nothing about what a command does.</summary>
    private static readonly HashSet<string> NotCounted = new(StringComparer.Ordinal) { "cd", "echo", "pwd", "true" };

    /// <summary>What runs the program or the text it is given, or changes what a name stands for, and the shell's own words.</summary>
    private static readonly HashSet<string> Launchers = new(StringComparer.Ordinal)
    {
        // Shells, and what runs a text.
        "sh", "bash", "dash", "zsh", "ksh", "csh", "tcsh", "fish", "ash", "pwsh", "powershell", "busybox", "toybox", "eval", "source", ".", "exec", "command", "builtin", "alias", "hash", "enable", "trap",
        "awk", "gawk", "mawk", "nawk",

        // What runs the program named after it.
        "env", "xargs", "parallel", "nice", "ionice", "nohup", "sudo", "doas", "su", "runuser", "time", "stdbuf", "unbuffer", "setsid", "script", "flock", "watch", "entr", "chroot", "unshare", "nsenter",
        "bwrap", "cross-env", "dotenv", "rtk", "strace", "ltrace", "valgrind", "gdb", "taskset", "chrt", "setarch", "systemd-run", "tini", "dumb-init", "xvfb-run", "dbus-run-session", "fakeroot", "dotnet-coverage", "coverage", "ssh", "docker", "podman",

        // What fetches a package and runs a program of it, or runs one of a project's.
        "npx", "corepack", "bunx", "pnpx", "uvx", "uv", "pipx", "poetry", "pipenv", "rye", "hatch", "conda", "mise", "asdf", "direnv", "nix", "nix-shell",

        // The shell's own words.
        "if", "then", "elif", "else", "fi", "for", "while", "until", "do", "done", "case", "esac", "select", "function", "coproc", "in",
    };

    /// <summary>What runs a text given in an option, by the short options and the long ones that give it.</summary>
    private static readonly Dictionary<string, (string Shorts, string[] Longs)> Interpreters = new(StringComparer.Ordinal)
    {
        ["python"] = ("c", []),
        ["node"] = ("ep", ["--eval", "--print"]),
        ["perl"] = ("eE", []),
        ["ruby"] = ("e", []),
        ["php"] = ("rBRE", ["--run", "--process-begin", "--process-code", "--process-end"]),
    };

    /// <summary>Names of one program, or of ones that do the same for a project.</summary>
    private static readonly Dictionary<string, string> Families = new(StringComparer.Ordinal)
    {
        ["pytest"] = "python",
        ["py.test"] = "python",
        ["pytest-3"] = "python",
        ["nodejs"] = "node",
        ["pnpm"] = "npm",
        ["yarn"] = "npm",
        ["yarnpkg"] = "npm",
        ["bun"] = "npm",
        ["egrep"] = "grep",
        ["fgrep"] = "grep",
        ["gmake"] = "make",
        ["gradlew"] = "gradle",
        ["mvnw"] = "mvn",
        ["pip3"] = "pip",
    };

    /// <summary>The programs whose builds and tests Saffron knows, by their family: named anywhere in a command the user denied, they count as started by it.</summary>
    private static readonly HashSet<string> BuildsAndTests = new(StringComparer.Ordinal) { "dotnet", "cargo", "go", "npm", "python", "make", "gradle", "mvn" };

    /// <summary>What runs the program or the text it is given only under one of its commands.</summary>
    private static readonly Dictionary<string, string> RunsUnder = new(StringComparer.Ordinal) { ["rustup"] = "run", ["deno"] = "eval" };

    /// <summary>With npm and its like, what runs a program of a package rather than a script of the project.</summary>
    private static readonly string[] PackageRuns = ["exec", "x", "dlx"];

    /// <returns>The programs' names, none for a command that only moves or prints; null when what it starts can't be told.</returns>
    public static IReadOnlySet<string>? Of(string command)
    {
        ArgumentNullException.ThrowIfNull(command);
        if (ShellWords.Parts(command) is not { } parts)
        {
            return null;
        }

        HashSet<string> found = new(StringComparer.Ordinal);
        foreach (IReadOnlyList<ShellWord> part in parts)
        {
            if (!AddTo(found, part))
            {
                return null;
            }
        }

        return found;
    }

    /// <summary>
    /// As <see cref="Of"/>, for a command the user said no to: a later word that names a known build or test counts too, as a program no list here holds may start it. It keeps more
    /// back than it needs to, never less.
    /// </summary>
    public static IReadOnlySet<string>? OfDenied(string command) =>
        Of(command) is { } programs && ShellWords.Parts(command) is { } parts
            ? programs.Union(parts.SelectMany(part => part.Skip(1)).Select(NameOf).OfType<string>().Select(FamilyOf).Where(BuildsAndTests.Contains)).ToHashSet(StringComparer.Ordinal)
            : null;

    private static bool AddTo(HashSet<string> found, IReadOnlyList<ShellWord> words)
    {
        int at = 0;
        while (at < words.Count && Assignment().IsMatch(words[at].Text))
        {
            at++;
        }

        if (at == words.Count)
        {
            return true;
        }

        if (NameOf(words[at]) == "timeout")
        {
            // Only the form the allowances read: with an option it can't be told where the program is.
            if (at + 2 >= words.Count || !CommandAllowances.Duration().IsMatch(words[at + 1].Text) || NameOf(words[at + 2]) == "timeout")
            {
                return false;
            }

            at += 2;
        }

        if (NameOf(words[at]) is not string name || Launchers.Contains(name))
        {
            return false;
        }

        string[] arguments = [.. words.Skip(at + 1).Select(word => word.Text)];
        string family = FamilyOf(name);
        if (Interpreters.TryGetValue(family, out (string Shorts, string[] Longs) inline) && Array.Exists(arguments, argument => GivesText(argument, inline.Shorts, inline.Longs)))
        {
            return false;
        }

        if (RunsUnder.TryGetValue(name, out string? under) && arguments.Contains(under))
        {
            return false;
        }

        if ((family == "npm" && arguments.Intersect(PackageRuns).Any()) || (name == "find" && Array.Exists(arguments, argument => argument.StartsWith("-exec", StringComparison.Ordinal) || argument.StartsWith("-ok", StringComparison.Ordinal))))
        {
            return false;
        }

        if (!NotCounted.Contains(name))
        {
            found.Add(family);
        }

        // python -m names the program it is.
        if (family == "python" && Array.IndexOf(arguments, "-m") is >= 0 and int module && module + 1 < arguments.Length)
        {
            found.Add(FamilyOf(arguments[module + 1].Split('.')[0].ToLowerInvariant()));
        }

        return true;
    }

    /// <summary>A short option holds the letter, alone or among others; what the reader isn't sure of counts too.</summary>
    private static bool GivesText(string argument, string shorts, string[] longs) =>
        argument is ['-', not '-', ..] ? argument.AsSpan(1).IndexOfAny(shorts) >= 0 : Array.Exists(longs, option => argument.StartsWith(option, StringComparison.Ordinal));

    /// <summary>The program's name without its folder; null when the word doesn't name one.</summary>
    private static string? NameOf(ShellWord word)
    {
        string name = word.Text[(word.Text.LastIndexOf('/') + 1)..].ToLowerInvariant();
        return word.HasGlob || name.Length == 0 ? null : name;
    }

    private static string FamilyOf(string name) => Versioned().Match(name) is { Success: true } found ? found.Groups[1].Value : Families.GetValueOrDefault(name, name);

    [GeneratedRegex(@"^[A-Za-z_][A-Za-z0-9_]*\+?=", RegexOptions.CultureInvariant)]
    private static partial Regex Assignment();

    [GeneratedRegex(@"^(python|node|perl|ruby|php)[0-9.]*$", RegexOptions.CultureInvariant)]
    private static partial Regex Versioned();
}
