using System.Text.RegularExpressions;
using Saffron.Core.Diagnostics;

namespace Saffron.Mcp;

/// <summary>
/// The programs that run code they are pointed at, and which of their arguments may say where that code is (ADR 0083, amendment 1). A
/// folder there is an agent's code, not data, so <see cref="ProgramRule"/> lets no entry of the user's allow it. From each tool's own
/// documentation: <c>node &lt;folder&gt;</c> runs its <c>index.js</c>, <c>python &lt;folder&gt;</c> its <c>__main__.py</c>, <c>npx</c>
/// and <c>uvx</c> take a folder as a package, and all but <c>npm exec</c> hand on what follows the first word that is no option.
///
/// Where it cannot be told, the answer is code: an option that is not known may take the word after it, so one word more counts. A tool
/// that is not named here is not known to run what it is given (R-092).
/// </summary>
internal static partial class Launchers
{
    /// <summary>One tool's command line.</summary>
    private sealed record Launcher
    {
        /// <summary>Words that take no other, and subcommands to pass over.</summary>
        public string[] Flags { get; init; } = [];

        /// <summary>Options that take the word after them.</summary>
        public string[] Valued { get; init; } = [];

        /// <summary>With one of these the command line itself is code, or all of it names code.</summary>
        public string[] Inline { get; init; } = [];

        /// <summary>Options whose value is the code: what follows is the code's own.</summary>
        public string[] Last { get; init; } = [];

        /// <summary>Everything up to a <c>--</c> is the tool's own, or cannot be told from it.</summary>
        public bool TakesAll { get; init; }

        /// <summary>The first word after that <c>--</c> is code as well.</summary>
        public bool CodeAfterDashes { get; init; }

        /// <summary><c>NAME=value</c> before the first word sets the environment, which can say where code is.</summary>
        public bool Assigns { get; init; }
    }

    private static readonly Launcher Node = new()
    {
        Flags = ["inspect", "run", "--no-warnings", "--no-deprecation", "--enable-source-maps", "--trace-warnings", "--experimental-strip-types", "--inspect", "--watch", "--bun"],
        Valued = ["-r", "--require", "--import", "--loader", "--experimental-loader", "-C", "--conditions", "--title", "--cwd", "--tsconfig", "-P", "--project"],
        Inline = ["-e", "--eval", "-p", "--print", "-pe", "--test", "--run", "test", "install", "add", "link", "build", "create", "init", "exec"],
    };

    private static readonly Launcher Python = new()
    {
        Flags = ["-b", "-B", "-d", "-E", "-i", "-I", "-O", "-OO", "-P", "-q", "-s", "-S", "-u", "-v", "-x"],
        Valued = ["-W", "-X", "--check-hash-based-pycs"],
        Inline = ["-c"],
        Last = ["-m"],
    };

    private static readonly Launcher Shell = new() { Flags = ["-e", "-u", "-x", "-l", "-i", "--login", "--norc", "--noprofile"], Valued = ["-o", "-O", "--rcfile", "--init-file"], Inline = ["-c"] };

    private static readonly Launcher Npx = new()
    {
        Flags = ["-y", "--yes", "--no", "--no-install", "-q", "--quiet", "--silent", "--offline", "--prefer-offline", "--prefer-online", "--bun"],
        Valued = ["-p", "--package", "--prefix", "--cache", "--registry", "--userconfig", "-w", "--workspace"],
        Inline = ["-c", "--call"],
    };

    private static readonly Launcher Uvx = new()
    {
        Flags = ["--isolated", "-q", "--quiet", "-v", "--offline", "-n", "--no-cache", "--refresh", "--reinstall", "-U", "--upgrade", "--no-config", "--no-env-file", "--managed-python",
            "--no-managed-python", "--no-progress", "--no-index", "--no-build", "--no-project", "--no-sync", "--frozen", "--locked", "--no-dev", "--all-extras", "--lfs", "-s", "--script"],
        Valued = ["--from", "-w", "--with", "--with-editable", "--with-requirements", "-c", "--constraints", "-b", "--build-constraints", "--overrides", "--env-file", "-p", "--python", "--index",
            "--default-index", "-i", "--index-url", "--extra-index-url", "-f", "--find-links", "--cache-dir", "--directory", "--project", "--config-file", "--package", "--extra", "--group", "--spec", "--pip-args"],
        Last = ["-m", "--module"],
    };

    private static readonly Launcher Java = new()
    {
        Valued = ["-cp", "-classpath", "--class-path", "-p", "--module-path", "--add-modules"],
        Last = ["-jar", "-m", "--module"],
    };

    private static readonly Launcher Script = new()
    {
        Flags = ["-w", "-T", "-n", "run", "-A", "--allow-all", "--no-prompt"],
        Valued = ["-I", "-r", "-M", "-d", "-c", "-z", "--config", "--import-map"],
        Inline = ["-e", "-E", "--eval", "-S", "-B", "-R", "eval", "task", "test", "serve", "bench"],
        Last = ["-f"],
    };

    private static readonly Launcher Environment = new() { Flags = ["-i", "-", "-0", "-v"], Valued = ["-u", "--unset", "-C"], Inline = ["-S", "--split-string"], Assigns = true };
    private static readonly Launcher Tool = new() { TakesAll = true };
    private static readonly Launcher PackageManager = new() { TakesAll = true, CodeAfterDashes = true };

    private static readonly Dictionary<string, Launcher> Known = new(StringComparer.Ordinal)
    {
        ["node"] = Node,
        ["nodejs"] = Node,
        ["bun"] = Node,
        ["tsx"] = Node,
        ["ts-node"] = Node,
        ["ts-node-esm"] = Node,
        ["nodemon"] = Node,
        ["electron"] = Node,
        ["python"] = Python,
        ["pypy"] = Python,
        ["ipython"] = Python,
        ["sh"] = Shell,
        ["bash"] = Shell,
        ["dash"] = Shell,
        ["ash"] = Shell,
        ["zsh"] = Shell,
        ["ksh"] = Shell,
        ["mksh"] = Shell,
        ["fish"] = Shell,
        ["npx"] = Npx,
        ["bunx"] = Npx,
        ["pnpx"] = Npx,
        ["pnpm dlx"] = Npx,
        ["yarn dlx"] = Npx,
        ["bun x"] = Npx,
        ["uvx"] = Uvx,
        ["uv tool run"] = Uvx,
        ["uv run"] = Uvx,
        ["pipx run"] = Uvx,
        ["java"] = Java,
        ["ruby"] = Script,
        ["perl"] = Script,
        ["php"] = Script,
        ["deno"] = Script,
        ["env"] = Environment,
        ["npm"] = PackageManager,
        ["pnpm"] = PackageManager,
        ["yarn"] = PackageManager,
        ["uv"] = PackageManager,
        ["pipx"] = PackageManager,
        ["poetry"] = PackageManager,
        ["pdm"] = PackageManager,
        ["hatch"] = PackageManager,
        ["rye"] = PackageManager,
        ["pipenv"] = PackageManager,
        ["make"] = Tool,
        ["just"] = Tool,
        ["go"] = Tool,
        ["cargo"] = Tool,
        ["dotnet"] = Tool,
        ["gradle"] = Tool,
        ["mvn"] = Tool,
    };

    /// <summary>Programs that run the rest of their arguments as a command, after options of their own.</summary>
    private static readonly HashSet<string> Wrappers = new(["sudo", "doas", "nice", "ionice", "nohup", "setsid", "stdbuf", "timeout", "time", "xvfb-run", "dbus-run-session"], StringComparer.Ordinal);

    /// <summary>A version after a name, as in <c>python3.12</c>.</summary>
    [GeneratedRegex(@"[-.\d]+\z", RegexOptions.CultureInvariant)]
    private static partial Regex Version();

    /// <summary>For each argument, whether <paramref name="program"/>, or a launcher named among them, may take its code from it.</summary>
    public static bool[] CodeArguments(string program, IReadOnlyList<string> arguments)
    {
        bool[] code = new bool[arguments.Count];
        string name = NameOf(program);
        int own = 0;
        foreach (string known in new[] { name, NameOf(FolderPaths.Resolved(program) ?? program) }.Distinct(StringComparer.Ordinal))
        {
            own = Math.Max(own, Mark(known, 0));
        }

        for (int index = 0; index < arguments.Count; index++)
        {
            // The word after an option is most often its value, as in --language python, and not a command.
            bool startsACommand = index < own || index == 0 || Wrappers.Contains(name) || arguments[index - 1] is "--" || !arguments[index - 1].StartsWith('-');
            if (startsACommand)
            {
                own = Math.Max(own, Mark(NameOf(arguments[index]), index + 1));
            }
        }

        return code;

        int Mark(string launcher, int from)
        {
            if (Find(launcher, arguments, ref from) is not Launcher found)
            {
                return 0;
            }

            int end = EndOfCode(found, arguments, from);
            Array.Fill(code, true, from, end - from);
            return end;
        }
    }

    /// <summary>The launcher of that name, with the subcommands that make it another one passed over.</summary>
    private static Launcher? Find(string name, IReadOnlyList<string> arguments, ref int from)
    {
        for (int words = Math.Min(2, arguments.Count - from); words > 0; words--)
        {
            if (Known.TryGetValue(string.Join(' ', arguments.Skip(from).Take(words).Prepend(name)), out Launcher? found))
            {
                from += words;
                return found;
            }
        }

        return Known.GetValueOrDefault(name);
    }

    /// <summary>The first argument from <paramref name="from"/> on that is the code's own and no longer the launcher's.</summary>
    private static int EndOfCode(Launcher launcher, IReadOnlyList<string> arguments, int from)
    {
        int words = 1;
        bool options = true;
        for (int index = from; index < arguments.Count; index++)
        {
            string argument = arguments[index];
            if (options && argument == "--")
            {
                options = false;
                if (launcher.TakesAll && !launcher.CodeAfterDashes)
                {
                    return index + 1;
                }

                continue;
            }

            if (options && launcher.TakesAll)
            {
                continue;
            }

            if (options && (launcher.Inline.Contains(argument) || IsInlineCluster(launcher, argument)))
            {
                return arguments.Count;
            }

            if (options && launcher.Last.Contains(argument))
            {
                return Math.Min(index + 2, arguments.Count);
            }

            if (options && launcher.Valued.Contains(argument))
            {
                index++;
                continue;
            }

            if ((options && launcher.Flags.Contains(argument)) || (launcher.Assigns && argument.Contains('=', StringComparison.Ordinal)))
            {
                continue;
            }

            if (options && argument.Length > 1 && argument[0] == '-')
            {
                // Not known: it may take the next word, unless its value is in it.
                words += argument.Contains('=', StringComparison.Ordinal) ? 0 : 1;
                continue;
            }

            if (--words == 0)
            {
                return index + 1;
            }
        }

        return arguments.Count;
    }

    /// <summary>Several one-letter options in one word, one of which says that code follows, as <c>-uc</c>.</summary>
    private static bool IsInlineCluster(Launcher launcher, string argument) =>
        argument.Length > 2 && argument[0] == '-' && argument[1] != '-' && launcher.Inline.Any(inline => inline.Length == 2 && inline[0] == '-' && argument.Contains(inline[1], StringComparison.Ordinal))
        && !launcher.Valued.Contains(argument) && !launcher.Last.Contains(argument);

    /// <summary>A program's name without its folder, and without the version after it or after an <c>@</c>.</summary>
    private static string NameOf(string program)
    {
        string name = Path.GetFileName(program);
        int at = name.IndexOf('@', StringComparison.Ordinal);
        name = at > 0 ? name[..at] : name;
        string bare = Version().Replace(name, string.Empty);
        return bare.Length > 0 ? bare : name;
    }
}
