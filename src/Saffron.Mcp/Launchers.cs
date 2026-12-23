using System.Text.RegularExpressions;
using Saffron.Core.Diagnostics;

namespace Saffron.Mcp;

/// <summary>
/// The programs that run code they are pointed at, and which of their arguments may say where that code is (ADR 0083, amendment 1). A
/// folder there is an agent's code, not data, so <see cref="ProgramRule"/> lets no entry of the user's allow it: <c>node &lt;folder&gt;</c>
/// runs its <c>index.js</c>, <c>python &lt;folder&gt;</c> its <c>__main__.py</c>, and <c>npx</c> and <c>uvx</c> take a folder as a package.
///
/// Only a few plain forms are read, such as <c>npx -y package …</c> and <c>node script …</c>: what follows the package or the script is
/// its own. A launcher written in any other way, with an option that is not listed here above all, may take its code from every argument.
/// So a missing entry refuses too much and never too little; only a wrong one could let code through, and each is from the tool's own
/// documentation. A program that is not named here is not known to run what it is given (R-092).
/// </summary>
internal static partial class Launchers
{
    /// <summary>The plain form of one launcher: some of these options, then the word that names the code.</summary>
    private sealed record Launcher
    {
        /// <summary>Options that take no other word.</summary>
        public string[] Flags { get; init; } = [];

        /// <summary>Options that take the word after them, or have it after a <c>=</c>.</summary>
        public string[] Valued { get; init; } = [];

        /// <summary>Options whose value names the code: nothing after it is the launcher's.</summary>
        public string[] Last { get; init; } = [];

        /// <summary>First words that are commands of the launcher's own, and not the code.</summary>
        public string[] Commands { get; init; } = [];

        /// <summary>How many words there are up to the code; none when only <see cref="Last"/> can name it.</summary>
        public int Words { get; init; } = 1;

        /// <summary>An option with a value that is what the code may read, and never the code; null for none.</summary>
        public string? Data { get; init; }

        /// <summary><c>NAME=value</c> may come before the first word.</summary>
        public bool Assigns { get; init; }
    }

    /// <summary>Runs the file, or the command, that is its first word, when no option comes before it.</summary>
    private static readonly Launcher First = new();

    /// <summary>Has no plain form: every argument may say where code is.</summary>
    private static readonly Launcher Never = new() { Words = 0 };

    private static readonly Launcher Node = new()
    {
        Flags = ["--no-warnings", "--no-deprecation", "--enable-source-maps"],
        Valued = ["-r", "--require", "--import", "--env-file"],
        Commands = ["inspect"],
    };

    private static readonly Launcher Python = new()
    {
        Flags = ["-b", "-B", "-E", "-I", "-O", "-OO", "-P", "-q", "-s", "-S", "-u"],
        Valued = ["-W", "-X"],
        Last = ["-m"],
    };

    private static readonly Launcher Npx = new() { Flags = ["-y", "--yes", "--quiet", "--prefer-offline"], Valued = ["-p", "--package"] };
    private static readonly Launcher Bunx = new() { Flags = ["--bun"], Valued = ["-p", "--package"] };
    private static readonly Launcher YarnDlx = new() { Flags = ["-q", "--quiet"], Valued = ["-p", "--package"] };
    private static readonly Launcher PnpmDlx = new() { Flags = ["-s", "--silent"], Valued = ["--package"] };
    private static readonly Launcher Uvx = new() { Flags = ["-q", "--quiet", "--isolated", "--offline", "--refresh"], Valued = ["--from", "-w", "--with", "--with-editable", "-p", "--python", "--directory", "--project"] };

    private static readonly Launcher UvRun = new()
    {
        Flags = ["-q", "--quiet", "--isolated", "--offline", "--no-sync", "--locked", "--frozen", "--no-project", "-s", "--script"],
        Valued = ["-w", "--with", "--with-editable", "--with-requirements", "--package", "-p", "--python", "--directory", "--project"],
        Last = ["-m", "--module"],
    };

    private static readonly Dictionary<string, Launcher> Known = new(StringComparer.Ordinal)
    {
        ["node"] = Node,
        ["nodejs"] = Node,
        ["tsx"] = First with { Commands = ["watch"] },
        ["python"] = Python,
        ["npx"] = Npx,
        ["bunx"] = Bunx,
        ["bun x"] = Bunx,
        ["bun run"] = First,
        ["pnpx"] = PnpmDlx,
        ["pnpm dlx"] = PnpmDlx,
        ["yarn dlx"] = YarnDlx,
        ["uvx"] = Uvx,
        ["uv tool run"] = Uvx,
        ["uv run"] = UvRun,
        ["pipx run"] = new() { Flags = ["-q", "--quiet", "--no-cache"], Valued = ["--spec", "--python"] },
        ["deno run"] = new() { Flags = ["-A", "--allow-all", "--allow-read", "--allow-write", "--allow-net", "--allow-env"], Data = "--allow-read=" },
        ["java"] = new() { Valued = ["-cp", "-classpath", "--class-path", "-p", "--module-path"], Last = ["-jar", "-m", "--module"], Words = 0 },
        ["env"] = new() { Flags = ["-i"], Assigns = true },
        ["sudo"] = new() { Assigns = true },
        ["nice"] = new() { Valued = ["-n"] },
        ["timeout"] = new() { Words = 2 },
    };

    [GeneratedRegex("^(ba|da|a|z|k|mk|fi)?sh$|^(ruby|perl|php|ts-node|doas|nohup|setsid|time|stdbuf|ionice|xvfb-run|dbus-run-session)$", RegexOptions.CultureInvariant)]
    private static partial Regex RunsItsFirstWord();

    [GeneratedRegex("^(bun|deno|dx|dnx|pkgx|npm|pnpm|pnx|yarn|uv|pip|pipx|poetry|pdm|hatch|rye|pipenv|pypy|ipython|ts-node-esm|nodemon|electron|make|just|go|cargo|dotnet|gradle|mvn)$", RegexOptions.CultureInvariant)]
    private static partial Regex HasNoPlainForm();

    [GeneratedRegex("^--(directory|project)(=|$)", RegexOptions.CultureInvariant)]
    private static partial Regex UvsFolder();

    /// <summary>Options whose value is the name of a language and no program.</summary>
    private static readonly string[] NamesALanguage = ["--language", "--lang"];

    private static readonly char[] BetweenWords = [' ', '\t', '\r', '\n', '=', ';', '"', '\''];

    /// <summary>A tool's name with a version after it, as <c>python3.13t</c>, <c>tsx@latest</c> or <c>ipython==8</c>; a registry before it, as in <c>npm:tsx</c>, is taken off first.</summary>
    [GeneratedRegex(@"^[a-z]+(?:-[a-z]+)*(?=$|[-.]?\d|[@=<>~!\[])", RegexOptions.CultureInvariant)]
    private static partial Regex ToolName();

    /// <summary>For each argument, whether <paramref name="program"/>, or a launcher named among them, may take its code from it.</summary>
    /// <param name="withoutFolders">The same arguments without the folders in them: a folder is no launcher, whatever its name.</param>
    public static bool[] CodeArguments(string program, IReadOnlyList<string> arguments, IReadOnlyList<string> withoutFolders)
    {
        bool[] code = new bool[arguments.Count];
        int own = Math.Max(Mark(program, 0), Mark(FolderPaths.Resolved(program) ?? program, 0));
        for (int index = 0; index < arguments.Count; index++)
        {
            string[] words = withoutFolders[index].Split(BetweenWords, StringSplitOptions.RemoveEmptyEntries);
            if (words.SkipLast(1).Any(word => Find(word, [], 0) is not null))
            {
                // The launcher and what follows it are in one argument, so what comes after may be its own or not.
                Array.Fill(code, true, index, code.Length - index);
                return code;
            }

            if (words.Length > 0 && !IsALanguage(index))
            {
                own = Math.Max(own, Mark(words[^1], index + 1));
            }
        }

        return code;

        bool IsALanguage(int index) => NamesALanguage.Any(option =>
            arguments[index].StartsWith(option + "=", StringComparison.Ordinal) || (index > 0 && arguments[index - 1] == option));

        // The end of what may name code when the launcher's own arguments begin at from.
        int Mark(string name, int from)
        {
            if (Find(name, arguments, from) is not (Launcher launcher, int start))
            {
                return 0;
            }

            int end = EndOfCode(launcher, arguments, start);
            for (int index = from; index < end; index++)
            {
                code[index] |= launcher.Data is null || !arguments[index].StartsWith(launcher.Data, StringComparison.Ordinal);
            }

            return end;
        }
    }

    /// <summary>The launcher <paramref name="program"/> is, with the words that make it that one, and where its own arguments begin; null when it is none.</summary>
    private static (Launcher Launcher, int Start)? Find(string program, IReadOnlyList<string> arguments, int from)
    {
        string name = ToolName().Match(Path.GetFileName(program).Split(':')[^1]).Value;
        while (name == "uv" && from < arguments.Count && UvsFolder().Match(arguments[from]) is { Success: true } option)
        {
            // uv takes these before its command as well: uv --directory x run.
            from += option.Value.EndsWith('=') ? 1 : 2;
        }

        for (int words = Math.Min(2, arguments.Count - from); words >= 0; words--)
        {
            if (Known.TryGetValue(string.Join(' ', arguments.Skip(from).Take(words).Prepend(name)), out Launcher? found))
            {
                return (found, from + words);
            }
        }

        return RunsItsFirstWord().IsMatch(name) ? (First, from) : HasNoPlainForm().IsMatch(name) ? (Never, from) : null;
    }

    /// <summary>Where the arguments of the code itself begin; the end of them all when the launcher is not written in its plain form.</summary>
    private static int EndOfCode(Launcher launcher, IReadOnlyList<string> arguments, int from)
    {
        int words = 0;
        bool options = true;
        for (int index = from; index < arguments.Count; index++)
        {
            string argument = arguments[index];
            string name = argument.Split('=')[0];
            bool hasValue = name.Length < argument.Length;
            if (options && argument == "--")
            {
                options = false;
            }
            else if (options && (argument.StartsWith('-') || argument.StartsWith('+')))
            {
                if (launcher.Last.Contains(argument) && index + 1 < arguments.Count)
                {
                    return index + 2;
                }

                if (launcher.Valued.Contains(name))
                {
                    index += hasValue ? 0 : 1;
                }
                else if (!launcher.Flags.Contains(name))
                {
                    return arguments.Count;
                }
            }
            else if (launcher.Commands.Contains(argument))
            {
                return arguments.Count;
            }
            else if (!(launcher.Assigns && hasValue) && ++words == launcher.Words)
            {
                return index + 1;
            }
        }

        return arguments.Count;
    }
}
