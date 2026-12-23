using System.Text.RegularExpressions;
using Saffron.Contracts.Connections;

namespace Saffron.Core.Connections;

/// <summary>
/// What a proposed command runs, for the question about a project's file (feature 0040, AC-19, point 5; ADR 0083, amendment 4): code it fetches,
/// code written in the command, or nothing Saffron can tell. Read from the words alone: nothing is looked at, on the disk or the network, as nobody
/// has accepted the file yet.
///
/// What it says is a warning, and what it can't read it says it can't tell. A package is named only when what fetches it is the command itself, or
/// follows one of a few plain wrappers, and is written in a plain form: with an option that isn't listed here, which could name another source, only
/// that something is fetched. A package is one fixed version only when nothing else in the command fetches or is code (infosec over stream C, M-1).
/// Not the rule for what may be started: that is <c>ProgramRule</c>'s, at each start.
/// </summary>
internal static partial class CommandCode
{
    /// <summary>One program that fetches what it runs, in its plain form: some of these options, then the word that names what is fetched.</summary>
    private sealed record Fetcher
    {
        /// <summary>Whether a package, as this program names one, is one exact version. Null when no plain form is read: it fetches, and what isn't said.</summary>
        public Func<string, bool>? IsFixed { get; init; }

        /// <summary>Options that take no other word.</summary>
        public string[] Flags { get; init; } = [];

        /// <summary>Options that take the word after them, or have it after a <c>=</c>, and don't name what is fetched.</summary>
        public string[] Valued { get; init; } = [];

        /// <summary>Options whose value is what is fetched, in place of the first word.</summary>
        public string[] Packages { get; init; } = [];

        /// <summary>Options whose value is fetched beside it.</summary>
        public string[] Beside { get; init; } = [];

        /// <summary>Options whose value is code it runs.</summary>
        public string[] Code { get; init; } = [];

        /// <summary>It takes its own options after the first word too, up to a <c>--</c>: with one there nothing is named.</summary>
        public bool ReadsOptionsLater { get; init; }

        /// <summary>It fetches only when the word that names what it runs is so; otherwise it runs what is there.</summary>
        public Func<string, bool>? OnlyIf { get; init; }

        /// <summary>A word that means this only as the command itself, or in code: anywhere else it can be any program's own word.</summary>
        public bool IsPlainWord { get; init; }
    }

    private static readonly Fetcher Npm = new() { IsFixed = IsFixedNpm, Flags = ["-y", "--yes", "-q", "--quiet", "-s", "--silent", "--prefer-offline", "--prefer-online", "--bun"], Packages = ["-p", "--package"], Code = ["-c", "--call"] };

    private static readonly Fetcher NpmExec = Npm with { ReadsOptionsLater = true };

    private static readonly Fetcher Python = new()
    {
        IsFixed = IsFixedPython,
        Flags = ["-q", "--quiet", "--isolated", "--refresh", "--no-cache"],
        Valued = ["-p", "--python"],
        Packages = ["--from", "--spec"],
        Beside = ["-w", "--with"],
    };

    private static readonly Fetcher Image = new()
    {
        IsFixed = IsFixedImage,
        Flags = ["-i", "-t", "-it", "-ti", "--interactive", "--tty", "--rm", "--init", "--read-only", "--privileged"],
        Valued = ["-e", "--env", "-v", "--volume", "--mount", "--name", "--network", "--net", "-p", "--publish", "-w", "--workdir", "-u", "--user", "--env-file", "--pull"],
    };

    /// <summary>With no word of its own, it runs any name as a package's.</summary>
    private static readonly Fetcher DenoPackage = new()
    {
        IsFixed = IsFixedDeno,
        Flags = ["-A", "--allow-all", "--allow-read", "--allow-write", "--allow-net", "--allow-env", "--no-prompt", "-q", "--quiet"],
    };

    private static readonly Fetcher Deno = DenoPackage with { OnlyIf = word => DenoRemote().IsMatch(word) };

    private static readonly Fetcher Unread = new();
    private static readonly Fetcher UnreadPlainWord = new() { IsPlainWord = true };

    private static readonly Dictionary<string, Fetcher> Fetchers = new(StringComparer.Ordinal)
    {
        ["npx"] = Npm,
        ["bunx"] = Npm,
        ["pnpx"] = Npm,
        ["pnx"] = Npm,
        ["bun x"] = Npm,
        ["pnpm dlx"] = Npm,
        ["yarn dlx"] = Npm,
        ["npm exec"] = NpmExec,
        ["npm x"] = NpmExec,
        ["npm init"] = Unread,
        ["npm create"] = Unread,
        ["npm install"] = Unread,
        ["npm i"] = Unread,
        ["npm ci"] = Unread,
        ["npm add"] = Unread,
        ["npm update"] = Unread,
        ["pnpm install"] = Unread,
        ["pnpm i"] = Unread,
        ["pnpm add"] = Unread,
        ["pnpm create"] = Unread,
        ["yarn install"] = Unread,
        ["yarn add"] = Unread,
        ["yarn create"] = Unread,
        ["bun install"] = Unread,
        ["bun i"] = Unread,
        ["bun add"] = Unread,
        ["bun create"] = Unread,
        ["uvx"] = Python,
        ["uv tool run"] = Python,
        ["pipx run"] = Python,
        ["uv run"] = Unread,
        ["uv sync"] = Unread,
        ["uv add"] = Unread,
        ["uv pip"] = Unread,
        ["uv tool install"] = Unread,
        ["pipx install"] = Unread,
        ["pip install"] = Unread,
        ["pip download"] = Unread,
        ["docker run"] = Image,
        ["docker container run"] = Image,
        ["docker compose"] = Unread,
        ["docker-compose"] = Unread,
        ["docker mcp"] = Unread,
        ["docker build"] = Unread,
        ["docker create"] = Unread,
        ["docker pull"] = Unread,
        ["podman run"] = Image,
        ["podman container run"] = Image,
        ["podman compose"] = Unread,
        ["podman-compose"] = Unread,
        ["podman build"] = Unread,
        ["podman create"] = Unread,
        ["podman pull"] = Unread,
        ["nerdctl run"] = Image,
        ["go run"] = new() { IsFixed = IsFixedGo, OnlyIf = word => word.Contains('@', StringComparison.Ordinal) },
        ["go install"] = Unread,
        ["go get"] = Unread,
        ["deno"] = Deno,
        ["deno run"] = Deno,
        ["deno serve"] = Deno,
        ["deno x"] = DenoPackage,
        ["deno install"] = Unread,
        ["deno add"] = Unread,
        ["cargo install"] = Unread,
        ["gem install"] = Unread,
        ["dotnet tool exec"] = Unread,
        ["dotnet tool install"] = Unread,
        ["dotnet restore"] = Unread,
        ["git clone"] = Unread,
        ["git pull"] = Unread,
        ["nix run"] = Unread,
        ["nix shell"] = Unread,
        ["nix develop"] = Unread,
        ["nix-shell"] = Unread,
        ["pkgx"] = Unread,
        ["dnx"] = Unread,
        ["dx"] = UnreadPlainWord,
        ["curl"] = UnreadPlainWord,
        ["wget"] = UnreadPlainWord,
    };

    /// <summary>A program that runs code given in a word of its command.</summary>
    private sealed record Writer(Func<string, bool> IsCode)
    {
        /// <summary>Options that take the word after them.</summary>
        public Func<string, bool> TakesAWord { get; init; } = _ => false;

        /// <summary>Options with which the rest is another program's.</summary>
        public string[] Ends { get; init; } = [];

        /// <summary>Options that name a module to load, which can be written out as a <c>data:</c> address.</summary>
        public string[] Loads { get; init; } = [];
    }

    private static readonly Writer ShellWriter = new(ShellCode().IsMatch) { TakesAWord = ShellTakesAWord().IsMatch };

    private static readonly Writer NodeWriter = new(NodeCode().IsMatch)
    {
        TakesAWord = Among("-r", "--require", "--import", "--loader", "--experimental-loader", "-C", "--conditions", "--env-file", "--env-file-if-exists", "--input-type", "--title", "--tsconfig", "--preload"),
        Loads = ["--import", "--loader", "--experimental-loader"],
    };

    private static readonly Writer PythonWriter = new(CodeAfterC().IsMatch) { TakesAWord = Among("-X", "-W", "--check-hash-based-pycs"), Ends = ["-m"] };

    private static readonly Writer PowerShellWriter = new(IsPowerShellCode)
    {
        TakesAWord = word => IsShortFor(word, "-executionpolicy", 3) || word.ToLowerInvariant() is "-ep" or "-ex" || IsShortFor(word, "-inputformat", 4) || IsShortFor(word, "-outputformat", 2)
            || IsShortFor(word, "-workingdirectory", 3) || IsShortFor(word, "-windowstyle", 2) || IsShortFor(word, "-configurationname", 5) || IsShortFor(word, "-settingsfile", 4) || IsShortFor(word, "-version", 2),
        Ends = ["-File", "-file", "-f"],
    };

    private static readonly Dictionary<string, Writer> Writers = new(StringComparer.Ordinal)
    {
        ["node"] = NodeWriter,
        ["nodejs"] = NodeWriter,
        ["bun"] = NodeWriter,
        ["tsx"] = NodeWriter,
        ["ts-node"] = NodeWriter,
        ["python"] = PythonWriter,
        ["pypy"] = PythonWriter,
        ["ipython"] = PythonWriter,
        ["ruby"] = new(RubyCode().IsMatch) { TakesAWord = Among("-I", "-r", "-C", "-E", "--encoding", "--require") },
        ["perl"] = new(PerlCode().IsMatch) { TakesAWord = Among("-I") },
        ["lua"] = new(word => word.StartsWith("-e", StringComparison.Ordinal)) { TakesAWord = Among("-l") },
        ["php"] = new(PhpCode().IsMatch) { TakesAWord = Among("-c", "-d", "-z", "-t", "-S"), Ends = ["-f", "--file"] },
        ["osascript"] = new(word => word.StartsWith("-e", StringComparison.Ordinal)) { TakesAWord = Among("-l", "-s") },
        ["pwsh"] = PowerShellWriter,
        ["powershell"] = PowerShellWriter,
    };

    private static Func<string, bool> Among(params string[] options) => options.Contains;

    /// <summary>PowerShell takes an option cut short, in any case, with its value after it or behind a colon.</summary>
    private static bool IsPowerShellCode(string word) => IsShortFor(word, "-commandwithargs", 2) || IsShortFor(word, "-encodedcommand", 2) || word.Split(':')[0].ToLowerInvariant() is "-ec" or "-cwa";

    private static bool IsShortFor(string word, string option, int least) => word.Split(':')[0] is string name && name.Length >= least && option.StartsWith(name, StringComparison.OrdinalIgnoreCase);

    /// <summary>The folders a system keeps its programs in: a program of the right name anywhere else can be anything.</summary>
    private static readonly string[] SystemFolders = ["/usr/bin/", "/bin/", "/usr/local/bin/", "/opt/homebrew/bin/"];

    private static readonly char[] BetweenWords = [' ', '\t', '\r', '\n', ';', '&', '|', '(', ')', '{', '}', '$', '`', '"', '\'', '<', '>', ','];

    [GeneratedRegex("^(ba|da|a|z|k|mk|fi|c|tc)?sh$", RegexOptions.CultureInvariant)]
    private static partial Regex Shell();

    // A shell's options can be run together, the c among them: -c, -lc, -ec. The long ones and -C are fish's.
    [GeneratedRegex("^(-[A-Za-z]*c[A-Za-z]*|-C|--(init-)?command(=.*)?)$", RegexOptions.CultureInvariant | RegexOptions.Singleline)]
    private static partial Regex ShellCode();

    [GeneratedRegex("^([-+][A-Za-z]*[oO]|--rcfile|--init-file|--profile|--features|-f|-d|-D)$", RegexOptions.CultureInvariant)]
    private static partial Regex ShellTakesAWord();

    [GeneratedRegex("^(-e|-p|-pe|--eval|--print)(=|$)", RegexOptions.CultureInvariant)]
    private static partial Regex NodeCode();

    // In a run of options, only behind those that take nothing: what follows -m or -M is a module's name.
    [GeneratedRegex("^-[bBdEhiIOPqRsSuvVx?]*c", RegexOptions.CultureInvariant)]
    private static partial Regex CodeAfterC();

    [GeneratedRegex("^-[acfgnlpsStTuUvwWX0-9]*[eE]", RegexOptions.CultureInvariant)]
    private static partial Regex PerlCode();

    [GeneratedRegex("^-[acdlnpsSvwW0-9]*e", RegexOptions.CultureInvariant)]
    private static partial Regex RubyCode();

    [GeneratedRegex("^(-[rBRE]|--(run|process-begin|process-code|process-end)(=|$))", RegexOptions.CultureInvariant)]
    private static partial Regex PhpCode();

    [GeneratedRegex(@"^\d+(\.\d+)?[smhd]?$", RegexOptions.CultureInvariant)]
    private static partial Regex Duration();

    [GeneratedRegex(@"^-?\d+$", RegexOptions.CultureInvariant)]
    private static partial Regex WholeNumber();

    /// <summary>A program's name with its version after it, as <c>python3.13</c> or <c>npx@latest</c>.</summary>
    [GeneratedRegex(@"^[a-z]+(?:-[a-z]+)*(?=$|[-.]?\d|[@:=<>~!\[]|\.(exe|cmd|bat|js|mjs|cjs)$)", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex ProgramName();

    // One exact version by each tool's own rules: no range, no tag, no part left out.
    [GeneratedRegex(@"^(@[a-z0-9._~-]+/)?[a-z0-9._~-]+@=?v?\d+\.\d+\.\d+(-[0-9A-Za-z.-]+)?(\+[0-9A-Za-z.-]+)?$", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex ExactNpm();

    [GeneratedRegex(@"^[a-z0-9._-]+(\[[a-z0-9._,-]*\])?(==|===|@)v?(\d+!)?\d+(\.\d+)*((a|b|rc)\d+)?(\.post\d+)?(\.dev\d+)?(\+[a-z0-9.]+)?$", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex ExactPython();

    [GeneratedRegex("@sha256:[0-9a-f]{64}$", RegexOptions.CultureInvariant)]
    private static partial Regex ExactImage();

    [GeneratedRegex(@"@v\d+\.\d+\.\d+(-[0-9A-Za-z.-]+)?(\+[0-9A-Za-z.-]+)?$", RegexOptions.CultureInvariant)]
    private static partial Regex ExactGo();

    [GeneratedRegex("^(https?|npm|jsr):", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex DenoRemote();

    private static bool IsFixedNpm(string package) => ExactNpm().IsMatch(package);

    private static bool IsFixedPython(string package) => ExactPython().IsMatch(package);

    private static bool IsFixedImage(string image) => ExactImage().IsMatch(image);

    private static bool IsFixedGo(string package) => ExactGo().IsMatch(package);

    private static bool IsFixedDeno(string module) => !module.StartsWith("http", StringComparison.OrdinalIgnoreCase) && ExactNpm().IsMatch(module[(module.IndexOf(':', StringComparison.Ordinal) + 1)..].TrimStart('/'));

    /// <summary>What <paramref name="command"/> runs with <paramref name="arguments"/>. The packages are the file's own text, not made fit to draw.</summary>
    public static ConnectionCode Of(string command, IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(arguments);
        string[] words = [command, .. arguments];
        int at = AfterWrappers(words);
        string name = at < words.Length ? NameOf(words[at]) : string.Empty;
        if (at < words.Length && FetcherAt(name, words, at) is (Fetcher fetcher, int from) && IsTheProgram(words[at], name, orAVersion: fetcher.IsFixed is null))
        {
            return Fetched(fetcher, words, from);
        }

        // Whatever is found is said, wherever it is: a program in front that isn't known can run any of it.
        bool isSure = at < words.Length && CodeAt(name, words, at) == Written.Surely && IsTheProgram(words[at], name, orAVersion: true);
        (bool hasCode, bool fetches) = Found(words, at, plainWords: isSure);
        return new ConnectionCode { CannotTell = !isSure, HasCode = hasCode, Fetches = fetches };
    }

    /// <summary>Where the program begins that is run in the end: behind <c>nice</c>, <c>nohup</c> and <c>timeout 60</c>, in these plain forms only.</summary>
    private static int AfterWrappers(string[] words)
    {
        int at = 0;
        while (at < words.Length)
        {
            int more = !IsTheProgram(words[at], NameOf(words[at]), orAVersion: false) ? 0 : NameOf(words[at]) switch
            {
                "nohup" => 1,
                "nice" when words.ElementAtOrDefault(at + 1) == "-n" && WholeNumber().IsMatch(words.ElementAtOrDefault(at + 2) ?? string.Empty) => 3,
                "nice" => 1,
                "timeout" when Duration().IsMatch(words.ElementAtOrDefault(at + 1) ?? string.Empty) => 2,
                _ => 0,
            };
            if (more == 0)
            {
                return at;
            }

            at += more;
        }

        return at;
    }

    private static string NameOf(string word) => ProgramName().Match(word[(word.LastIndexOfAny(['/', '\\']) + 1)..]).Value.ToLowerInvariant();

    /// <summary><paramref name="word"/> is that program: its bare name, or that in one of the system's own folders.</summary>
    /// <param name="orAVersion">A version straight after the name, as <c>python3.13</c>, is right too.</param>
    private static bool IsTheProgram(string word, string name, bool orAVersion)
    {
        string file = SystemFolders.FirstOrDefault(folder => word.StartsWith(folder, StringComparison.Ordinal)) is string folder ? word[folder.Length..] : word;
        return name.Length > 0 && file.StartsWith(name, StringComparison.Ordinal) && (file.Length == name.Length || (orAVersion && file[name.Length..].All(character => char.IsAsciiDigit(character) || character is '.' or '-')));
    }

    private enum Written
    {
        No,

        /// <summary>An option that isn't known stands before it, and could make it something else.</summary>
        Perhaps,
        Surely,
    }

    /// <summary>
    /// Whether the program at <paramref name="index"/> is given code. Its own options come before the first word that is none: what is after that is
    /// for the program it runs. An option that isn't known may take the word after it.
    /// </summary>
    private static Written CodeAt(string name, string[] words, int index)
    {
        if (name == "deno")
        {
            return words.ElementAtOrDefault(index + 1) == "eval" || words.Skip(index + 1).Any(IsData) ? Written.Surely : Written.No;
        }

        if ((Shell().IsMatch(name) ? ShellWriter : Writers.GetValueOrDefault(name)) is not Writer writer)
        {
            return Written.No;
        }

        Written found = Written.Surely;
        for (int next = index + 1; next < words.Length; next++)
        {
            string word = words[next];
            string[] parts = word.Split('=', 2);
            if (!(word.StartsWith('-') || word.StartsWith('+')) || word is "-" or "--" || writer.Ends.Contains(word))
            {
                return Written.No;
            }

            if (writer.IsCode(word) || (writer.Loads.Contains(parts[0]) && IsData(parts.ElementAtOrDefault(1) ?? words.ElementAtOrDefault(next + 1) ?? string.Empty)))
            {
                return found;
            }

            if (writer.TakesAWord(word))
            {
                next++;
            }
            else if (parts.Length == 1 && next + 2 < words.Length && words[next + 1] is not ['-' or '+', ..] && words[next + 2] is ['-' or '+', ..])
            {
                (found, next) = (Written.Perhaps, next + 1);
            }
        }

        return Written.No;
    }

    private static bool IsData(string word) => word.StartsWith("data:", StringComparison.OrdinalIgnoreCase);

    /// <summary>The fetcher at <paramref name="index"/>, with the words that make it that one, and where its own arguments begin; null when there is none.</summary>
    private static (Fetcher Fetcher, int From)? FetcherAt(string name, string[] words, int index)
    {
        for (int more = Math.Min(2, words.Length - index - 1); more >= 0; more--)
        {
            int from = index + 1 + more;
            if (Fetchers.TryGetValue(string.Join(' ', words.Skip(index + 1).Take(more).Prepend(name)), out Fetcher? found) && (found.OnlyIf is null || NamesOne(found, words, from)))
            {
                return (found, from);
            }
        }

        // Its own option before its command, as npm --prefix x exec: which word is the command is not read.
        return words.ElementAtOrDefault(index + 1)?.StartsWith('-') == true && words.Skip(index + 2).Any(word => Fetchers.TryGetValue(name + " " + word, out Fetcher? later) && later.OnlyIf is null) ? (Unread, words.Length) : null;
    }

    /// <summary>The word that names what is run is one to fetch; behind an option that isn't known, any word could be that one.</summary>
    private static bool NamesOne(Fetcher fetcher, string[] words, int from)
    {
        int first = from;
        while (first < words.Length && fetcher.Flags.Contains(words[first].Split('=')[0]))
        {
            first++;
        }

        return first < words.Length && (words[first].StartsWith('-') ? words.Skip(first).Any(fetcher.OnlyIf!) : fetcher.OnlyIf!(words[first]));
    }

    /// <summary>What the words from <paramref name="from"/> on have in them: code, and programs that fetch, each as words of their own or written inside one.</summary>
    /// <param name="plainWords">A word as <c>curl</c> means the program: these words are run, not another program's own. The first is one anyway.</param>
    private static (bool HasCode, bool Fetches) Found(string[] words, int from, bool plainWords)
    {
        (bool hasCode, bool fetches) = (false, false);
        for (int index = from; index < words.Length; index++)
        {
            string name = NameOf(words[index]);
            string[] inside = words[index].Split(BetweenWords, StringSplitOptions.RemoveEmptyEntries);
            hasCode |= CodeAt(name, words, index) != Written.No || (inside.Length > 1 && inside.Where((part, at) => CodeAt(NameOf(part), inside, at) != Written.No).Any());
            fetches |= (FetcherAt(name, words, index) is (Fetcher fetcher, _) && (plainWords || index == from || !fetcher.IsPlainWord))
                || inside.Where((part, at) => FetcherAt(NameOf(part), inside, at) is (Fetcher found, _) && (plainWords || inside.Length > 1 || !found.IsPlainWord)).Any();
        }

        return (hasCode, fetches);
    }

    private static ConnectionCode Fetched(Fetcher fetcher, string[] words, int from)
    {
        List<string> named = [];
        List<string> with = [];
        int next = from;
        bool isPlain = fetcher.IsFixed is not null;
        bool hasCode = false;
        bool ended = false;
        for (; isPlain && next < words.Length; next++)
        {
            string word = words[next];
            if (ended || !word.StartsWith('-'))
            {
                break;
            }

            if (word == "--")
            {
                ended = true;
                continue;
            }

            string name = word.Split('=')[0];
            bool takes = fetcher.Packages.Contains(name) || fetcher.Beside.Contains(name) || fetcher.Valued.Contains(name);
            hasCode |= fetcher.Code.Contains(name);
            if (!takes && !fetcher.Flags.Contains(name))
            {
                isPlain = false;
                break;
            }

            string? value = name.Length < word.Length ? word[(name.Length + 1)..] : takes ? words.ElementAtOrDefault(++next) : null;
            if (takes && value is null)
            {
                isPlain = false;
                break;
            }

            (fetcher.Packages.Contains(name) ? named : fetcher.Beside.Contains(name) ? with : []).AddRange(value is null ? [] : [value]);
        }

        if (named.Count == 0 && next < words.Length)
        {
            named.Add(words[next++]);
        }

        (bool code, bool more) = Found(words, Math.Min(next, words.Length), plainWords: true);
        hasCode |= code;
        if (!isPlain || named.Count == 0 || (fetcher.ReadsOptionsLater && !ended && words.Skip(next).TakeWhile(word => word != "--").Any(word => word.StartsWith('-'))))
        {
            return new ConnectionCode { CannotTell = false, Fetches = true, HasCode = hasCode };
        }

        // The package can be a program that takes code itself. Its words are what comes after it.
        hasCode |= named.Any(package => CodeAt(NameOf(package.StartsWith("npm:", StringComparison.OrdinalIgnoreCase) ? package[4..] : package), [package, .. words.Skip(next)], 0) != Written.No);
        return new ConnectionCode { CannotTell = false, Fetches = true, HasCode = hasCode, Packages = [.. named, .. with], IsFixed = !hasCode && !more && named.Concat(with).All(fetcher.IsFixed!) };
    }
}
