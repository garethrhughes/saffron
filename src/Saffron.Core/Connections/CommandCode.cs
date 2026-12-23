using System.Text.RegularExpressions;
using Saffron.Contracts.Connections;

namespace Saffron.Core.Connections;

/// <summary>
/// What a proposed command runs, for the question about a project's file (feature 0040, AC-19, point 5; ADR 0083, amendment 4): code it fetches,
/// code written in the command, or nothing Saffron can tell. Read from the words alone: nothing is looked at, on the disk or the network, as nobody
/// has accepted the file yet.
///
/// What it says is a warning, and what it can't read it says it can't tell. A package is named only when the command is written in a plain form:
/// with an option that isn't listed here, which could name another source, only that something is fetched. Not the rule for what may be started:
/// that is <c>ProgramRule</c>'s, at each start.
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

        /// <summary>It fetches only when a word after it is so; otherwise it runs what is there.</summary>
        public Func<string, bool>? OnlyIf { get; init; }

        /// <summary>A word that means this only as the command itself, or in code: anywhere else it can be any program's own word.</summary>
        public bool IsPlainWord { get; init; }
    }

    private static readonly Fetcher Npm = new() { IsFixed = IsFixedNpm, Flags = ["-y", "--yes", "-q", "--quiet", "-s", "--silent", "--prefer-offline", "--prefer-online", "--bun"], Packages = ["-p", "--package"] };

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

    private static readonly Fetcher Deno = new()
    {
        IsFixed = IsFixedDeno,
        Flags = ["-A", "--allow-all", "--allow-read", "--allow-write", "--allow-net", "--allow-env", "--no-prompt", "-q", "--quiet"],
        OnlyIf = word => DenoRemote().IsMatch(word),
    };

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
        ["npm exec"] = Npm,
        ["npm x"] = Npm,
        ["npm init"] = Unread,
        ["npm create"] = Unread,
        ["npm install"] = Unread,
        ["npm i"] = Unread,
        ["uvx"] = Python,
        ["uv tool run"] = Python,
        ["pipx run"] = Python,
        ["uv run"] = Unread,
        ["pip install"] = Unread,
        ["docker run"] = Image,
        ["docker container run"] = Image,
        ["docker compose"] = Unread,
        ["docker pull"] = Unread,
        ["podman run"] = Image,
        ["podman container run"] = Image,
        ["podman pull"] = Unread,
        ["nerdctl run"] = Image,
        ["go run"] = new() { IsFixed = IsFixedGo, OnlyIf = word => word.Contains('@', StringComparison.Ordinal) },
        ["go install"] = Unread,
        ["deno run"] = Deno,
        ["cargo install"] = Unread,
        ["gem install"] = Unread,
        ["git clone"] = Unread,
        ["nix run"] = Unread,
        ["nix shell"] = Unread,
        ["nix-shell"] = Unread,
        ["pkgx"] = Unread,
        ["dnx"] = Unread,
        ["dx"] = UnreadPlainWord,
        ["curl"] = UnreadPlainWord,
        ["wget"] = UnreadPlainWord,
    };

    /// <summary>Programs that run code given in a word of the command, by the options that say so.</summary>
    private static readonly Dictionary<string, Regex> Writers = new(StringComparer.Ordinal)
    {
        ["node"] = NodeCode(),
        ["nodejs"] = NodeCode(),
        ["bun"] = NodeCode(),
        ["tsx"] = NodeCode(),
        ["python"] = CodeAfterC(),
        ["pypy"] = CodeAfterC(),
        ["ruby"] = CodeAfterE(),
        ["perl"] = CodeAfterE(),
        ["lua"] = CodeAfterE(),
        ["php"] = CodeAfterR(),
        ["osascript"] = CodeAfterE(),
        ["pwsh"] = PowerShellCode(),
        ["powershell"] = PowerShellCode(),
    };

    /// <summary>Options of the same programs that take the word after them.</summary>
    private static readonly string[] TakeAWord = ["-o", "+o", "-O", "+O", "-W", "-X", "-r", "--require", "--import", "-I", "-ExecutionPolicy"];

    private static readonly char[] BetweenWords = [' ', '\t', '\r', '\n', ';', '&', '|', '(', ')', '{', '}', '$', '`', '"', '\'', '<', '>', ','];

    [GeneratedRegex("^(ba|da|a|z|k|mk|fi|c|tc)?sh$", RegexOptions.CultureInvariant)]
    private static partial Regex Shell();

    // A shell's options can be run together, the c among them: -c, -lc, -ec.
    [GeneratedRegex("^-[A-Za-z]*c[A-Za-z]*$", RegexOptions.CultureInvariant)]
    private static partial Regex ShellCode();

    [GeneratedRegex("^(-e|-p|-pe|--eval|--print)(=|$)", RegexOptions.CultureInvariant)]
    private static partial Regex NodeCode();

    [GeneratedRegex("^-[A-Za-z]*c", RegexOptions.CultureInvariant)]
    private static partial Regex CodeAfterC();

    [GeneratedRegex("^-[A-Za-z]*[eE]", RegexOptions.CultureInvariant)]
    private static partial Regex CodeAfterE();

    [GeneratedRegex("^-[rBRE]", RegexOptions.CultureInvariant)]
    private static partial Regex CodeAfterR();

    [GeneratedRegex("^-(c|e|ec|command|encodedcommand)", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex PowerShellCode();

    /// <summary>A program's name with its version after it, as <c>python3.13</c> or <c>npx@latest</c>.</summary>
    [GeneratedRegex(@"^[a-z]+(?:-[a-z]+)*(?=$|[-.]?\d|[@=<>~!\[]|\.(exe|cmd|bat|js|mjs|cjs)$)", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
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

        // The first program that says what it is wins: what follows it is its own. One in front, as env or timeout, says nothing.
        for (int index = 0; index < words.Length; index++)
        {
            string name = NameOf(words[index]);
            if (IsWritten(name, words, index))
            {
                return new ConnectionCode(ConnectionCodeKind.Written) { AlsoFetches = words.Skip(index + 1).Any(word => NamesAFetcher(word, plainWords: true)) };
            }

            if (FetcherAt(name, words, index) is (Fetcher fetcher, int from) && (index == 0 || !fetcher.IsPlainWord))
            {
                return Fetched(fetcher, words, from);
            }
        }

        // A program written inside one word, as env -S "npx …" has it.
        return words.Any(word => NamesAFetcher(word, plainWords: false)) ? new ConnectionCode(ConnectionCodeKind.Fetched) : new ConnectionCode(ConnectionCodeKind.Unknown);
    }

    private static string NameOf(string word) => ProgramName().Match(word[(word.LastIndexOfAny(['/', '\\']) + 1)..]).Value.ToLowerInvariant();

    /// <summary>Its own options come before the first word that is none: what is after that is the program's it runs.</summary>
    private static bool IsWritten(string name, string[] words, int index)
    {
        if (name == "deno" && words.ElementAtOrDefault(index + 1) == "eval")
        {
            return true;
        }

        if ((Shell().IsMatch(name) ? ShellCode() : Writers.GetValueOrDefault(name)) is not Regex option)
        {
            return false;
        }

        for (int next = index + 1; next < words.Length && (words[next].StartsWith('-') || words[next].StartsWith('+')); next++)
        {
            if (option.IsMatch(words[next]))
            {
                return true;
            }

            next += TakeAWord.Contains(words[next]) ? 1 : 0;
        }

        return false;
    }

    /// <summary>The fetcher at <paramref name="index"/>, with the words that make it that one, and where its own arguments begin; null when there is none.</summary>
    private static (Fetcher Fetcher, int From)? FetcherAt(string name, string[] words, int index)
    {
        for (int more = Math.Min(2, words.Length - index - 1); more >= 0; more--)
        {
            if (Fetchers.TryGetValue(string.Join(' ', words.Skip(index + 1).Take(more).Prepend(name)), out Fetcher? found))
            {
                return found.OnlyIf is null || words.Skip(index + 1 + more).Any(found.OnlyIf) ? (found, index + 1 + more) : null;
            }
        }

        // Its own option before its command, as npm --prefix x exec: which word is the command is not read.
        return words.ElementAtOrDefault(index + 1)?.StartsWith('-') == true && words.Skip(index + 2).Any(word => Fetchers.ContainsKey(name + " " + word)) ? (Unread, words.Length) : null;
    }

    /// <summary>A program that fetches is named in <paramref name="word"/>, by itself or with its command after it.</summary>
    private static bool NamesAFetcher(string word, bool plainWords)
    {
        string[] parts = word.Split(BetweenWords, StringSplitOptions.RemoveEmptyEntries);
        return parts.Where((part, index) => FetcherAt(NameOf(part), parts, index) is (Fetcher fetcher, _) && (plainWords || !fetcher.IsPlainWord)).Any();
    }

    private static ConnectionCode Fetched(Fetcher fetcher, string[] words, int from)
    {
        ConnectionCode unread = new(ConnectionCodeKind.Fetched);
        if (fetcher.IsFixed is null)
        {
            return unread;
        }

        List<string> named = [];
        List<string> with = [];
        bool options = true;
        for (int index = from; index < words.Length; index++)
        {
            string word = words[index];
            if (options && word == "--")
            {
                options = false;
                continue;
            }

            if (options && word.StartsWith('-'))
            {
                string name = word.Split('=')[0];
                bool hasValue = name.Length < word.Length;
                bool takes = fetcher.Packages.Contains(name) || fetcher.Beside.Contains(name) || fetcher.Valued.Contains(name);
                if (!takes && !fetcher.Flags.Contains(name))
                {
                    return unread;
                }

                string? value = hasValue ? word[(name.Length + 1)..] : takes ? words.ElementAtOrDefault(++index) : null;
                (fetcher.Packages.Contains(name) ? named : fetcher.Beside.Contains(name) ? with : []).AddRange(value is null ? [] : [value]);
                continue;
            }

            named.AddRange(named.Count == 0 ? [word] : []);
            break;
        }

        return named.Count == 0 ? unread
            : new ConnectionCode(ConnectionCodeKind.Fetched) { Packages = [.. named, .. with], IsFixed = named.Concat(with).All(fetcher.IsFixed) };
    }
}
