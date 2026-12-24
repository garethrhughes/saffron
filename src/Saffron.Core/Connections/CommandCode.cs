using System.Text.RegularExpressions;
using Saffron.Contracts.Connections;

namespace Saffron.Core.Connections;

/// <summary>
/// What a proposed command runs, for the question about a project's file (feature 0040, AC-19, point 5; ADR 0083, amendment 4): code it fetches,
/// code written in the command, or nothing Saffron can tell. Read from the words alone: nothing is looked at, on the disk or the network, as nobody
/// has accepted the file yet.
///
/// What it says is a warning, and what it can't read it says it can't tell. The one assurance, that a package is one fixed version, is given only for
/// a command in one of the exact shapes listed here for each tool, each from that tool's own documentation, when nothing here says that more runs:
/// no code or fetcher after the package, no option that names a source, and no package that is itself a fetcher, a runtime or a shell (infosec over
/// stream C, M-1). It says which version the command names and no more: any package can fetch when it runs. In any other shape it says that something is fetched, and names nothing: a tool that takes the word
/// after an option as that option's value runs another word than the one that looks like the package.
/// Not the rule for what may be started: that is <c>ProgramRule</c>'s, at each start.
/// </summary>
internal static partial class CommandCode
{
    /// <summary>A program that fetches what it runs.</summary>
    private sealed record Fetcher
    {
        /// <summary>The one shape in which its package is named. Null when there is none: it fetches, and what isn't said.</summary>
        public Shape? Shape { get; init; }

        /// <summary>Options whose value is code it runs.</summary>
        public string[] Code { get; init; } = [];

        /// <summary>What it is told to run can be a path on this computer: then it is no program of the package's.</summary>
        public bool RunsPaths { get; init; }

        /// <summary>The first word after its package is the program that runs, not one for the package's own.</summary>
        public bool RunsNextWord { get; init; }

        /// <summary>It fetches only when the word that names what it runs is so; otherwise it runs what is there.</summary>
        public Func<string, bool>? OnlyIf { get; init; }

        /// <summary>Options that can stand before that word.</summary>
        public string[] Before { get; init; } = [];

        /// <summary>A word that means this only as the command itself, or in code: anywhere else it can be any program's own word.</summary>
        public bool IsPlainWord { get; init; }
    }

    /// <summary>
    /// An exact shape: some of <paramref name="Options"/> as they are written here, then the package, then words for the program in it. Only what the
    /// tool's documentation, or its source, says is here: with a shape that is missing the user is told less, with one that is wrong something false.
    /// </summary>
    /// <param name="IsFixed">Whether a package, as this tool names one, is one exact version.</param>
    private sealed record Shape(Func<string, bool> IsFixed, params string[] Options)
    {
        /// <summary>A <c>--</c> stands before the package, as the tool reads its own options after it too.</summary>
        public bool AfterDashes { get; init; }

        /// <summary>Options that take the word after them, which has to be a name alone, as a connection's own value has under <c>env</c>.</summary>
        public string[] WithAName { get; init; } = [];

        /// <summary>That what follows the package is never the tool's own option isn't documented, so none may follow.</summary>
        public bool NoOptionsLater { get; init; }
    }

    private static readonly Fetcher NodePackage = new() { Code = ["-c", "--call", "--shell-mode"], RunsPaths = true };

    // docs.npmjs.com/cli/v11/commands/npx: "npx -- <pkg>[@<version>] [args...]", and "-y"/"--yes" under "yes". npm 11's bin/npx-cli.js puts a "--"
    // before the first word that is no option, and takes the word after an option it doesn't know as its value.
    private static readonly Fetcher Npx = NodePackage with { Shape = new Shape(ExactNpm, "-y", "--yes") };

    // docs.npmjs.com/cli/v11/commands/npm-exec: "npm exec -- <pkg>[@<version>] [args...]"; "alias: x".
    private static readonly Fetcher NpmExec = NodePackage with { Shape = new Shape(ExactNpm, "-y", "--yes") { AfterDashes = true } };

    // bun.com/docs/pm/bunx: "bunx [flags] <package>[@version] [flags and arguments for the package]"; "bunx is an alias for bun x".
    private static readonly Fetcher Bunx = NodePackage with { Shape = new Shape(ExactNpm) };

    // pnpm.io/cli/dlx: "pnx yarn@4 install"; "Aliases: pnpm dlx, pnpx". Which options pnpm takes after the package isn't said.
    private static readonly Fetcher PnpmDlx = NodePackage with { Shape = new Shape(ExactNpm) { NoOptionsLater = true } };

    // yarnpkg.com/cli/dlx: "yarn dlx <command> ...". Its source (plugin-dlx) has the rest as Option.Proxy, which reads no option after the command.
    private static readonly Fetcher YarnDlx = NodePackage with { Shape = new Shape(ExactNpm) };

    // docs.astral.sh/uv/reference/cli, uv tool run: "uv tool run [OPTIONS] [COMMAND]", "an exact version in the format <package>@<version>", "their
    // behavior is identical" of uvx; docs.astral.sh/uv/concepts/tools: "uvx ruff@0.6.0 --version". That name==1.2.3 is read too is in its source
    // (commands/tool/run.rs, Target::Unspecified), and that python and its like are the interpreter, no package.
    private static readonly Fetcher UvTool = new() { Shape = new Shape(ExactUv), RunsPaths = true };

    // pipx run --help: "pipx run [options] app ...", "app/package name and any arguments to be passed to it". Its source (commands/run.py, main.py)
    // reads app as a requirement, and everything after it as the app's.
    private static readonly Fetcher PipxRun = new() { Shape = new Shape(ExactPipx), RunsPaths = true };

    // docs.docker.com/reference/cli/docker/container/run: "docker container run [OPTIONS] IMAGE [COMMAND] [ARG...]", alias "docker run"; "-i,
    // --interactive" and "--rm" take no word. The same in docs.podman.io, podman-run(1), and in nerdctl's docs/command-reference.md.
    private static readonly Fetcher Image = new() { Shape = new Shape(ExactImage, "-i", "--interactive", "--rm"), RunsNextWord = true };

    // The same, and a value by its name alone. docker, "Set environment variables": "-e MYVAR1", a name with no "=" has its value from "your local
    // environment"; podman-run(1), --env: "If an environment variable is specified without a value, Podman checks the host environment for a value",
    // and one ending in * is several. nerdctl's reference says only "Set environment variables", so it has none here.
    private static readonly Fetcher ImageWithValues = Image with { Shape = Image.Shape! with { WithAName = ["-e", "--env"] } };

    // go help run: "go run [build flags] [-exec xprog] package [arguments...]"; with a version suffix, "ignoring the go.mod file".
    private static readonly Fetcher GoRun = new() { Shape = new Shape(ExactGo), RunsPaths = true, OnlyIf = word => word.Contains('@', StringComparison.Ordinal) };

    private static readonly Fetcher DenoServe = new()
    {
        OnlyIf = word => DenoRemote().IsMatch(word),
        Before = ["-A", "--allow-all", "--allow-read", "--allow-write", "--allow-net", "--allow-env", "--no-prompt", "-q", "--quiet"],
    };

    // docs.deno.com/runtime/fundamentals/node: "deno run -R -E npm:cowsay@1.5.0 "Hello there!""; /runtime/reference/cli/run: "deno run -A", and "the
    // run subcommand is optional"; /runtime/getting_started/command_line_interface: "Anything passed after the script name is a script argument".
    private static readonly Fetcher DenoRun = DenoServe with { Shape = new Shape(ExactDeno, "-A", "--allow-all") };

    private static readonly Fetcher Unread = new();
    private static readonly Fetcher UnreadPlainWord = new() { IsPlainWord = true };

    private static readonly Dictionary<string, Fetcher> Fetchers = new(StringComparer.Ordinal)
    {
        ["npx"] = Npx,
        ["bunx"] = Bunx,
        ["pnpx"] = PnpmDlx,
        ["pnx"] = PnpmDlx,
        ["bun x"] = Bunx,
        ["pnpm dlx"] = PnpmDlx,
        ["yarn dlx"] = YarnDlx,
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
        ["uvx"] = UvTool,
        ["uv tool run"] = UvTool,
        ["pipx run"] = PipxRun,
        ["uv run"] = Unread,
        ["uv sync"] = Unread,
        ["uv add"] = Unread,
        ["uv pip"] = Unread,
        ["uv tool install"] = Unread,
        ["pipx install"] = Unread,
        ["pip install"] = Unread,
        ["pip download"] = Unread,
        ["docker run"] = ImageWithValues,
        ["docker container run"] = ImageWithValues,
        ["docker compose"] = Unread,
        ["docker-compose"] = Unread,
        ["docker mcp"] = Unread,
        ["docker build"] = Unread,
        ["docker create"] = Unread,
        ["docker pull"] = Unread,
        ["podman run"] = ImageWithValues,
        ["podman container run"] = ImageWithValues,
        ["podman compose"] = Unread,
        ["podman-compose"] = Unread,
        ["podman build"] = Unread,
        ["podman create"] = Unread,
        ["podman pull"] = Unread,
        ["nerdctl run"] = Image,
        ["go run"] = GoRun,
        ["go install"] = Unread,
        ["go get"] = Unread,
        ["deno"] = DenoRun,
        ["deno run"] = DenoRun,
        ["deno serve"] = DenoServe,
        ["deno x"] = Unread,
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

    /// <summary>The programs of <see cref="Fetchers"/>: with any other name nothing after it is looked at.</summary>
    private static readonly HashSet<string> FirstWords = [.. Fetchers.Keys.Select(words => words.Split(' ')[0])];

    /// <summary>Programs that run what the words after them say, beside those in the tables here: as a package, or first after an image, they leave nothing fixed.</summary>
    private static readonly HashSet<string> Runners = new(StringComparer.Ordinal)
    {
        // Package managers of a language, and what brings one along.
        "npm", "npx", "pnpm", "yarn", "bun", "deno", "corepack", "nvm", "fnm", "volta", "uv", "pip", "pipx", "pipenv", "poetry", "pdm", "hatch", "rye", "conda", "mamba", "micromamba", "easy_install",
        "go", "cargo", "rustup", "gem", "bundle", "bundler", "composer", "dotnet", "nuget", "mvn", "gradle", "java", "jbang", "luarocks", "cpan", "cpanm", "mise", "asdf", "pkgx",

        // Those of a system.
        "apt", "apt-get", "aptitude", "dpkg", "apk", "dnf", "microdnf", "yum", "rpm", "zypper", "pacman", "brew", "snap", "flatpak", "nix", "nix-shell", "nix-env", "emerge", "xbps-install", "opkg", "tdnf",

        // What fetches a file or a repository, runs an image, or runs the program named after it.
        "git", "curl", "wget", "docker", "podman", "nerdctl", "docker-compose", "podman-compose",
        "env", "nice", "nohup", "timeout", "sudo", "doas", "su", "xargs", "exec", "busybox", "toybox", "tini", "dumb-init", "setsid", "stdbuf", "awk",
    };

    /// <summary>The scopes npm and yarn's makers publish them in, under other names.</summary>
    private static readonly string[] RunnersScopes = ["@pnpm/", "@yarnpkg/", "@npmcli/"];

    private static readonly string[] SourceOptions = ["--from", "--with", "--spec"];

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

    /// <summary>An option with one of these among the words of its name: <c>--extra-index-url</c>, <c>--@scope:registry</c>.</summary>
    [GeneratedRegex("^-.*(?<![a-z])(registry|registries|index|indexes|package|packages|source|sources|mirror|links|repo)(?![a-z])", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex NamesASource();

    [GeneratedRegex(@"^\d+(\.\d+)?[smhd]?$", RegexOptions.CultureInvariant)]
    private static partial Regex Duration();

    [GeneratedRegex(@"^-?\d+$", RegexOptions.CultureInvariant)]
    private static partial Regex WholeNumber();

    /// <summary>A program's name with its version after it, as <c>python3.13</c> or <c>npx@latest</c>.</summary>
    [GeneratedRegex(@"^[a-z]+(?:-[a-z]+)*(?=$|[-.]?\d|[@:=<>~!\[]|\.(exe|cmd|bat|js|mjs|cjs)$)", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex ProgramName();

    // One exact version by each tool's own rules, in ASCII alone: no range, no tag, no part left out. npm takes what isn't a right version for a tag,
    // which can be moved, and a name that begins with a dot or anything that ends as an archive for a file (npm-package-arg).
    [GeneratedRegex(@"^(@[A-Za-z0-9][A-Za-z0-9._-]*/)?[A-Za-z0-9][A-Za-z0-9._-]*@" + SemVer + @"\z", RegexOptions.CultureInvariant)]
    private static partial Regex NpmVersion();

    [GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9._-]*(\[[A-Za-z0-9._,-]*\])?==" + PythonVersion + @"\z", RegexOptions.CultureInvariant)]
    private static partial Regex PythonRequirement();

    [GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9._-]*@" + PythonVersion + @"\z", RegexOptions.CultureInvariant)]
    private static partial Regex UvVersion();

    [GeneratedRegex(@"^(c?python|pypy|graalpy|pyodide)w?[0-9.]*[@=\[]", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex PythonItself();

    // A name with a tag, or with a word and a colon before it as podman's "oci:" and "dir:", isn't one of these.
    [GeneratedRegex(@"^(([a-z0-9-]+(\.[a-z0-9-]+)+|localhost)(:[0-9]+)?/)?[a-z0-9][a-z0-9._-]*(/[a-z0-9][a-z0-9._-]*)*@sha256:[0-9a-f]{64}\z", RegexOptions.CultureInvariant)]
    private static partial Regex ImageDigest();

    [GeneratedRegex(@"^[a-z0-9][a-z0-9-]*(\.[a-z0-9-]+)+(/[A-Za-z0-9_~-][A-Za-z0-9._~-]*)*@v" + SemVer + @"(\+incompatible)?\z", RegexOptions.CultureInvariant)]
    private static partial Regex GoVersion();

    [GeneratedRegex(@"\.(tgz|tar|gz|zip|whl)(?=[@=\[]|\z)", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex Archive();

    private const string WholePart = "(0|[1-9][0-9]{0,8})";
    private const string SemVerWord = "(0|[1-9][0-9]{0,8}|[0-9]*[A-Za-z-][0-9A-Za-z-]*)";
    private const string SemVer = WholePart + @"\." + WholePart + @"\." + WholePart + "(-" + SemVerWord + @"(\." + SemVerWord + ")*)?";
    private const string PythonVersion = @"[0-9]{1,9}(\.[0-9]{1,9})*((a|b|rc)[0-9]{1,9})?(\.post[0-9]{1,9})?(\.dev[0-9]{1,9})?";

    /// <summary>A longer word is no version: npm takes none of more than 256 characters.</summary>
    private const int MostOfAPackage = 200;

    [GeneratedRegex("^(https?|npm|jsr):", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex DenoRemote();

    private static bool Exact(Regex form, string package) => package.Length <= MostOfAPackage && form.IsMatch(package) && !Archive().IsMatch(package);

    private static bool ExactNpm(string package) => Exact(NpmVersion(), package);

    private static bool ExactPipx(string package) => Exact(PythonRequirement(), package);

    private static bool ExactUv(string package) => (Exact(PythonRequirement(), package) || Exact(UvVersion(), package)) && !PythonItself().IsMatch(package);

    private static bool ExactImage(string image) => Exact(ImageDigest(), image);

    private static bool ExactGo(string package) => Exact(GoVersion(), package);

    private static bool ExactDeno(string module) => module.StartsWith(NpmAddress, StringComparison.Ordinal) && ExactNpm(module[NpmAddress.Length..]);

    private const string NpmAddress = "npm:";

    /// <summary>What <paramref name="command"/> runs with <paramref name="arguments"/>. The packages are the file's own text, not made fit to draw.</summary>
    public static ConnectionCode Of(string command, IReadOnlyList<string> arguments) => Of(command, arguments, new Looks());

    /// <summary>The most words after a program that are looked at for what it runs. One with more options of its own can't be told.</summary>
    internal const int MostOptions = 64;

    /// <summary>What reading one command took.</summary>
    internal sealed class Looks
    {
        /// <summary>How often a word was looked at.</summary>
        public int Count { get; private set; }

        /// <summary>A program had more words after it than are looked at, so there can be more than was seen.</summary>
        public bool WereCutShort { get; private set; }

        /// <summary>The words from <paramref name="from"/> on that count for the program before them.</summary>
        public IEnumerable<string> From(string[] words, int from)
        {
            for (int at = from; May(words, from, at); at++)
            {
                yield return words[at];
            }
        }

        /// <summary>There is a word at <paramref name="at"/>, and it is one to look at.</summary>
        public bool May(string[] words, int from, int at)
        {
            if (at >= words.Length)
            {
                return false;
            }

            WereCutShort |= at - from >= MostOptions;
            Count++;
            return at - from < MostOptions;
        }
    }

    internal static ConnectionCode Of(string command, IReadOnlyList<string> arguments, Looks looks)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(arguments);
        string[] words = [command, .. arguments];
        int at = AfterWrappers(words);
        string name = at < words.Length ? NameOf(words[at]) : string.Empty;
        if (at < words.Length && FetcherAt(name, words, at, looks) is (Fetcher fetcher, int from) && IsTheProgram(words[at], name, orAVersion: fetcher.Shape is null))
        {
            return Fetched(fetcher, words, from, looks);
        }

        // Whatever is found is said, wherever it is: a program in front that isn't known can run any of it.
        bool isSure = at < words.Length && CodeAt(name, words, at, looks) == Written.Surely && IsTheProgram(words[at], name, orAVersion: true);
        (bool hasCode, bool fetches) = Found(words, at, plainWords: isSure, looks);
        return new ConnectionCode { CannotTell = !isSure || looks.WereCutShort, HasCode = hasCode, Fetches = fetches };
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

    private static string NameOf(string word)
    {
        string name = word[(word.LastIndexOfAny(['/', '\\']) + 1)..];
        return ProgramName().Match(name.StartsWith(NpmAddress, StringComparison.OrdinalIgnoreCase) ? name[NpmAddress.Length..] : name).Value.ToLowerInvariant();
    }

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
    private static Written CodeAt(string name, string[] words, int index, Looks looks)
    {
        if (name == "deno")
        {
            return words.ElementAtOrDefault(index + 1) == "eval" || looks.From(words, index + 1).Any(IsData) ? Written.Surely : Written.No;
        }

        if ((Shell().IsMatch(name) ? ShellWriter : Writers.GetValueOrDefault(name)) is not Writer writer)
        {
            return Written.No;
        }

        Written found = Written.Surely;
        for (int next = index + 1; looks.May(words, index + 1, next); next++)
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
    private static (Fetcher Fetcher, int From)? FetcherAt(string name, string[] words, int index, Looks looks)
    {
        if (!FirstWords.Contains(name))
        {
            return null;
        }

        for (int more = Math.Min(2, words.Length - index - 1); more >= 0; more--)
        {
            int from = index + 1 + more;
            if (Fetchers.TryGetValue(string.Join(' ', words.Skip(index + 1).Take(more).Prepend(name)), out Fetcher? found) && (found.OnlyIf is null || NamesOne(found, words, from, looks)))
            {
                return (found, from);
            }
        }

        // Its own option before its command, as npm --prefix x exec: which word is the command is not read.
        return words.ElementAtOrDefault(index + 1)?.StartsWith('-') == true && looks.From(words, index + 2).Any(word => Fetchers.TryGetValue(name + " " + word, out Fetcher? later) && later.OnlyIf is null) ? (Unread, words.Length) : null;
    }

    /// <summary>The word that names what is run is one to fetch; behind an option that isn't known, any word could be that one.</summary>
    private static bool NamesOne(Fetcher fetcher, string[] words, int from, Looks looks)
    {
        int first = from;
        while (looks.May(words, from, first) && fetcher.Before.Contains(words[first].Split('=')[0]))
        {
            first++;
        }

        return first < words.Length && (words[first].StartsWith('-') ? looks.From(words, first).Any(fetcher.OnlyIf!) : fetcher.OnlyIf!(words[first]));
    }

    /// <summary>What the words from <paramref name="from"/> on have in them: code, and programs that fetch, each as words of their own or written inside one.</summary>
    /// <param name="plainWords">A word as <c>curl</c> means the program: these words are run, not another program's own. The first is one anyway.</param>
    private static (bool HasCode, bool Fetches) Found(string[] words, int from, bool plainWords, Looks looks)
    {
        (bool hasCode, bool fetches) = (false, false);
        for (int index = from; index < words.Length; index++)
        {
            string name = NameOf(words[index]);
            string[] inside = words[index].Split(BetweenWords, StringSplitOptions.RemoveEmptyEntries);
            hasCode |= CodeAt(name, words, index, looks) != Written.No || (inside.Length > 1 && inside.Where((part, at) => CodeAt(NameOf(part), inside, at, looks) != Written.No).Any());
            fetches |= (FetcherAt(name, words, index, looks) is (Fetcher fetcher, _) && (plainWords || index == from || !fetcher.IsPlainWord))
                || inside.Where((part, at) => FetcherAt(NameOf(part), inside, at, looks) is (Fetcher found, _) && (plainWords || inside.Length > 1 || !found.IsPlainWord)).Any();
        }

        return (hasCode, fetches);
    }

    private static ConnectionCode Fetched(Fetcher fetcher, string[] words, int from, Looks looks)
    {
        int? package = fetcher.Shape is Shape shape ? PackageIn(shape, words, from) : null;
        (bool hasCode, bool fetches) = Found(words, package ?? from, plainWords: true, looks);
        if (package is int at && !(fetcher.RunsPaths && BeginsAsAPath(words[at])))
        {
            return new ConnectionCode { CannotTell = looks.WereCutShort, Fetches = true, HasCode = hasCode, Packages = [words[at]], IsFixed = !looks.WereCutShort && !hasCode && !fetches && !RunsMore(fetcher, words, at) && fetcher.Shape!.IsFixed(words[at]) };
        }

        // Which word runs isn't known, so each counts as if it were the one.
        IEnumerable<string> rest = words.Skip(from);
        return new ConnectionCode
        {
            CannotTell = looks.WereCutShort || (fetcher.RunsPaths && rest.Any(MayBeAPath)),
            Fetches = true,
            HasCode = hasCode || rest.Any(word => fetcher.Code.Contains(word.Split('=')[0])),
        };
    }

    /// <summary>The package is one that runs what it is told, or the words after it name another source.</summary>
    private static bool RunsMore(Fetcher fetcher, string[] words, int package) =>
        IsRunner(words[package]) || (fetcher.RunsNextWord && words.Length > package + 1 && IsRunner(words[package + 1]))
        || words.Skip(package + 1).Select(word => word.Split('=')[0]).Any(option => SourceOptions.Contains(option, StringComparer.OrdinalIgnoreCase) || NamesASource().IsMatch(option));

    private static bool IsRunner(string word)
    {
        string name = NameOf(word);
        return Runners.Contains(name) || Fetchers.ContainsKey(name) || Writers.ContainsKey(name) || Shell().IsMatch(name) || RunnersScopes.Any(scope => word.Contains(scope, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Where the package stands when the words from <paramref name="from"/> on have that shape exactly; null when they don't.</summary>
    private static int? PackageIn(Shape shape, string[] words, int from)
    {
        int at = from;
        while (at < words.Length && (shape.Options.Contains(words[at]) || shape.WithAName.Contains(words[at])))
        {
            if (shape.WithAName.Contains(words[at]) && (++at == words.Length || ConnectionsFile.WhyNotAName(words[at]) is not null))
            {
                return null;
            }

            at++;
        }

        if (shape.AfterDashes && (at == words.Length || words[at++] != "--"))
        {
            return null;
        }

        return at < words.Length && words[at] is not (['-', ..] or []) && !(shape.NoOptionsLater && words.Skip(at + 1).Any(word => word.StartsWith('-'))) ? at : null;
    }

    private static bool BeginsAsAPath(string word) => word is ['/' or '\\' or '.' or '~', ..] or [_, ':', '\\' or '/', ..];

    /// <summary>A path, or an option with one behind its <c>=</c>. A package's own slash follows a scope, and an address has a colon.</summary>
    private static bool MayBeAPath(string word)
    {
        string value = word.StartsWith('-') ? word[(word.IndexOf('=', StringComparison.Ordinal) + 1)..] : word;
        return !value.StartsWith('-') && (BeginsAsAPath(value) || (value.AsSpan().ContainsAny('/', '\\') && !value.StartsWith('@') && !value.Contains(':', StringComparison.Ordinal)));
    }
}
