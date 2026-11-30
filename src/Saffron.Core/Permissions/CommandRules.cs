using System.Globalization;
using System.Text;
using Saffron.Contracts.Threads;

namespace Saffron.Core.Permissions;

public enum CommandMatchKind { Prefix, Exact }

/// <summary>One of a thread's Always-allow rules (feature 0003, section 4.3). A prefix rule has words and no text; an exact rule the reverse.</summary>
public sealed record CommandRule(string Id, string Tool, CommandMatchKind Kind, IReadOnlyList<string>? Words, string? ExactText)
{
    public static CommandRule Prefix(string id, string tool, IReadOnlyList<string> words) => new(id, tool, CommandMatchKind.Prefix, words, null);

    public static CommandRule Exact(string id, string tool, string text) => new(id, tool, CommandMatchKind.Exact, null, text);
}

/// <summary>What Always allow would store for a command: a prefix of words, the exact text, or nothing (the button is not drawn).</summary>
public sealed record CommandOffer(ApprovalOfferKind Kind, IReadOnlyList<string>? Words);

/// <summary>
/// Saffron's own matcher for a thread's Always-allow rules, and the offer the card makes (feature 0003, section 4.3; O-2 a).
/// Conservative by design: a prefix rule matches only a <em>plain</em> command, one with no shell syntax at all (and no
/// <c>$</c> or backtick even inside single quotes), so it cannot be stretched by appending an operator, a substitution, a
/// redirect or a second line. No prefix rule is offered or matched for a bash builtin or reserved word, an interpreter,
/// shell or launcher, or a program whose arguments can name a command (review fixes A, 2026-12-01). The CLI runs each
/// command with <c>/bin/bash -c</c> (CLI 2.1.332, traced), which is what these lists are written against. The CLI's own
/// matcher is never given the rules. What it does not cover (R-030): a plain command whose program runs code the agent
/// wrote.
/// </summary>
public static class CommandRules
{
    /// <summary>
    /// First words that never get a prefix rule: shells and wrappers that run their arguments as a command, and runners
    /// of arbitrary text (section 4.3, rule 4). Adding a name only narrows. Beyond the design's list: <c>coproc</c>,
    /// <c>stdbuf</c>, <c>chrt</c>, <c>taskset</c>, <c>flock</c>, <c>script</c>, <c>busybox</c>, <c>run0</c>,
    /// <c>unbuffer</c>, <c>faketime</c>, which run their arguments too.
    /// </summary>
    public static IReadOnlySet<string> NoPrefix { get; } = new HashSet<string>(StringComparer.Ordinal)
    {
        "sh", "bash", "zsh", "dash", "ksh", "fish", "env", "sudo", "doas", "su", "pkexec", "xargs", "exec", "eval", "source",
        ".", "command", "builtin", "nohup", "setsid", "timeout", "nice", "ionice", "time", "watch", "strace", "ltrace",
        "chroot", "unshare", "nsenter", "bwrap", "firejail", "flatpak-spawn", "systemd-run", "ssh",
        "find", "awk", "gawk", "sed", "perl", "python", "python3", "node", "bun", "deno", "ruby", "php", "lua", "Rscript",
        "pwsh", "npx", "bunx", "pnpx", "uvx",
        "coproc", "stdbuf", "chrt", "taskset", "flock", "script", "busybox", "run0", "unbuffer", "faketime",
    };

    /// <summary>
    /// Every bash 5.3 builtin and reserved word (<c>compgen -b -k</c>). Several evaluate quoted text as code (<c>test -v</c>,
    /// <c>printf -v</c>, <c>declare</c>, <c>read</c>, <c>let</c> with an array subscript; <c>trap</c>), so none gets a prefix
    /// rule; the exact text is still offered. A test compares this with bash itself.
    /// </summary>
    public static IReadOnlySet<string> BashBuiltinsAndReservedWords { get; } = new HashSet<string>(StringComparer.Ordinal)
    {
        ".", ":", "[", "alias", "bg", "bind", "break", "builtin", "caller", "cd", "command", "compgen", "complete", "compopt",
        "continue", "declare", "dirs", "disown", "echo", "enable", "eval", "exec", "exit", "export", "false", "fc", "fg",
        "getopts", "hash", "help", "history", "jobs", "kill", "let", "local", "logout", "mapfile", "popd", "printf", "pushd",
        "pwd", "read", "readarray", "readonly", "return", "set", "shift", "shopt", "source", "suspend", "test", "times", "trap",
        "true", "type", "typeset", "ulimit", "umask", "unalias", "unset", "wait",
        "if", "then", "else", "elif", "fi", "case", "esac", "for", "select", "while", "until", "do", "done", "in", "function",
        "time", "{", "}", "!", "[[", "]]", "coproc",
    };

    /// <summary>
    /// Interpreters, shells and launchers beyond <see cref="NoPrefix"/>, matched by normalised name (trailing version
    /// digits, dots and dashes removed): no offer at all, as for <see cref="NoPrefix"/>. Anything whose normalised name
    /// ends in <c>sh</c>, or starts with <c>python</c> or <c>pypy</c>, is in this family too.
    /// </summary>
    public static IReadOnlySet<string> Interpreters { get; } = new HashSet<string>(StringComparer.Ordinal)
    {
        "python", "pypy", "node", "nodejs", "ts-node", "tsx", "perl", "ruby", "irb", "php", "lua", "luajit", "awk", "gawk",
        "mawk", "nawk", "R", "Rscript", "julia", "tclsh", "wish", "expect", "gdb", "lldb", "vi", "vim", "nvim", "ex", "view",
        "emacs", "ed", "parallel", "prlimit", "setpriv", "runuser", "sg", "newgrp", "fakeroot", "torsocks", "proxychains",
        "tmux", "screen", "dbus-run-session", "xvfb-run", "osascript", "jshell", "groovy", "scala", "guile", "racket",
    };

    /// <summary>
    /// Programs whose arguments or options can name a command to run (<c>git -c alias.x='!cmd'</c>, <c>git rebase -x</c>,
    /// <c>tar --to-command</c>, <c>rsync -e</c>, <c>make --eval</c>, <c>sort --compress-program</c>, <c>man -P</c>, …): the
    /// exact text only, never a prefix.
    /// </summary>
    public static IReadOnlySet<string> ExactOnly { get; } = new HashSet<string>(StringComparer.Ordinal)
    {
        "git", "tar", "rsync", "make", "gmake", "cmake", "scp", "sftp", "zip", "cpio", "sort", "man", "less", "more", "sdiff",
        "docker", "podman", "kubectl", "uv", "poetry", "pipx", "conda", "ssh-agent", "xdg-open", "patch",
    };

    /// <summary>The second words that make a two-word prefix (review fixes A3). Anything else gets the exact text.</summary>
    private static readonly Dictionary<string, HashSet<string>> KnownSubcommands = new(StringComparer.Ordinal)
    {
        ["npm"] = new(StringComparer.Ordinal) { "install", "ci", "test", "ls", "outdated", "audit" },
        ["pnpm"] = new(StringComparer.Ordinal) { "install", "test", "ls", "outdated", "audit" },
        ["yarn"] = new(StringComparer.Ordinal) { "install", "test" },
        ["cargo"] = new(StringComparer.Ordinal) { "build", "check", "test", "fmt", "clippy", "doc", "tree" },
        ["dotnet"] = new(StringComparer.Ordinal) { "build", "test", "restore", "format" },
        ["go"] = new(StringComparer.Ordinal) { "build", "test", "vet", "fmt" },
    };

    /// <summary>Outside quotes, any of these makes a command not plain (section 4.3, rule 2).</summary>
    private const string Operators = ";&|<>()$`\\{}[]*?~!#";

    /// <summary>Inside double quotes, any of these makes a command not plain: they expand there.</summary>
    private const string DoubleQuoteExpansions = "$`\\!";

    /// <summary>Anywhere, single quotes included, these make a command not plain (review fixes A1): builtins evaluate quoted text.</summary>
    private const string Expansions = "$`";

    /// <summary>These end a word; any other syntax inside the first word leaves the program unknown (review fixes A4).</summary>
    private const string WordEnds = ";&|<>";

    private static bool IsKnownSubcommand(string program, string word) =>
        KnownSubcommands.TryGetValue(program, out HashSet<string>? known) && known.Contains(word);

    /// <summary>The words a prefix rule may hold: one, or a program and one of its known subcommands.</summary>
    private static bool IsPrefixShape(IReadOnlyList<string> words) =>
        words.Count == 1 || (words.Count == 2 && IsKnownSubcommand(words[0], words[1]));

    /// <summary>Whether <paramref name="rule"/> allows <paramref name="command"/> for <paramref name="tool"/>.</summary>
    public static bool Matches(CommandRule rule, string tool, string command)
    {
        ArgumentNullException.ThrowIfNull(rule);
        ArgumentNullException.ThrowIfNull(command);
        if (!string.Equals(rule.Tool, tool, StringComparison.Ordinal))
        {
            return false;
        }

        if (rule.Kind == CommandMatchKind.Exact)
        {
            return rule.ExactText is not null && string.Equals(rule.ExactText, command, StringComparison.Ordinal);
        }

        if (rule.Words is not { Count: > 0 } words || !IsPrefixShape(words) || !FirstWordMayHavePrefix(words[0])
            || Scan(command) is not { Plain: true } scanned || !FirstWordMayHavePrefix(scanned.Words[0]))
        {
            return false;
        }

        if (scanned.Words.Count < words.Count)
        {
            return false;
        }

        for (int index = 0; index < words.Count; index++)
        {
            if (!string.Equals(scanned.Words[index], words[index], StringComparison.Ordinal))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>What the card offers for Always allow (section 4.3's table).</summary>
    public static CommandOffer Offer(string command)
    {
        ArgumentNullException.ThrowIfNull(command);
        Scanned scanned = Scan(command);
        if (scanned.HasControl || scanned.FirstWordCut || scanned.FirstWord is not { Length: > 0 } first || NeverOffered(first))
        {
            return new CommandOffer(ApprovalOfferKind.None, null);
        }

        if (!scanned.Plain || !FirstWordMayHavePrefix(first))
        {
            return new CommandOffer(ApprovalOfferKind.Exact, null);
        }

        IReadOnlyList<string> words = scanned.Words;
        if (words.Count == 1)
        {
            return new CommandOffer(ApprovalOfferKind.Prefix, [words[0]]);
        }

        return IsKnownSubcommand(words[0], words[1])
            ? new CommandOffer(ApprovalOfferKind.Prefix, [words[0], words[1]])
            : new CommandOffer(ApprovalOfferKind.Exact, null);
    }

    /// <summary>
    /// The command as the card draws it (section 6.2): exactly as given, with every control, separator, invisible and
    /// bidirectional character but a line end and a tab drawn as <c>\u{XXXX}</c>, so the card cannot show something
    /// other than what runs.
    /// </summary>
    public static string ForDisplay(string command)
    {
        ArgumentNullException.ThrowIfNull(command);
        StringBuilder shown = new(command.Length);
        foreach (char c in command)
        {
            if (c is not ('\n' or '\t') && IsControl(c))
            {
                shown.Append("\\u{").Append(((int)c).ToString("X4", CultureInfo.InvariantCulture)).Append('}');
            }
            else
            {
                shown.Append(c);
            }
        }

        return shown.ToString();
    }

    /// <summary>No Always allow at all: an assignment, a path, a wrapper (rules 3 and 4), or an interpreter family (review fixes A2).</summary>
    private static bool NeverOffered(string first) =>
        first.Contains('=', StringComparison.Ordinal) || first.Contains('/', StringComparison.Ordinal) || NoPrefix.Contains(first) || IsInterpreter(first);

    /// <summary>A prefix rule may name this first word: it is offered at all, and is not a builtin or a command-naming program.</summary>
    private static bool FirstWordMayHavePrefix(string first) =>
        !NeverOffered(first) && !BashBuiltinsAndReservedWords.Contains(first) && !ExactOnly.Contains(first);

    /// <summary>An interpreter, shell or launcher by normalised name (trailing version digits, dots and dashes removed).</summary>
    private static bool IsInterpreter(string first)
    {
        string name = first.TrimEnd("0123456789.-".ToCharArray());
        return name.Length == 0 || name.EndsWith("sh", StringComparison.Ordinal) || name.StartsWith("python", StringComparison.Ordinal)
            || name.StartsWith("pypy", StringComparison.Ordinal) || Interpreters.Contains(name) || NoPrefix.Contains(name);
    }

    /// <summary>
    /// Rule 1: C0 and C1 controls, DEL, the line and paragraph separators, the bidirectional controls and marks, and
    /// the zero-width characters (the last three groups beyond the design's list; adding them only narrows).
    /// </summary>
    private static bool IsControl(char c) => c switch
    {
        <= (char)0x1F or (char)0x7F => true,
        >= (char)0x80 and <= (char)0x9F => true,
        (char)0x2028 or (char)0x2029 => true,
        >= (char)0x202A and <= (char)0x202E => true,
        >= (char)0x2066 and <= (char)0x2069 => true,
        >= (char)0x200B and <= (char)0x200F => true,
        (char)0x061C or (char)0xFEFF => true,
        _ => false,
    };

    /// <param name="Plain">Rules 1 and 2 hold: the words are the command's whole meaning.</param>
    /// <param name="HasControl">Rule 1 fails.</param>
    /// <param name="FirstWord">The first word after quote removal, as far as it could be read before any syntax; null when there is none.</param>
    /// <param name="FirstWordCut">Syntax other than a word end stopped the scan inside the first word: the program is not known (review fixes A4).</param>
    private sealed record Scanned(bool Plain, bool HasControl, IReadOnlyList<string> Words, string? FirstWord, bool FirstWordCut);

    /// <summary>Splits on spaces and tabs with single and double quotes removed, noting anything that makes the command not plain.</summary>
    private static Scanned Scan(string command)
    {
        // A tab separates words; every other control character (a line end included: a second command) fails rule 1.
        bool hasControl = command.Any(c => c != '\t' && IsControl(c));
        List<string> words = [];
        StringBuilder word = new();
        bool inWord = false;
        bool syntax = false;
        bool cut = false;
        string? firstWord = null;
        char quote = '\0';
        foreach (char c in command)
        {
            if (quote == '\'')
            {
                if (c == '\'')
                {
                    quote = '\0';
                }
                else if (Expansions.Contains(c, StringComparison.Ordinal))
                {
                    syntax = true;
                    cut = words.Count == 0;
                    firstWord ??= words.Count == 0 ? word.ToString() : null;
                    break;
                }
                else
                {
                    word.Append(c);
                }

                continue;
            }

            if (quote == '"')
            {
                if (c == '"')
                {
                    quote = '\0';
                }
                else
                {
                    if (DoubleQuoteExpansions.Contains(c, StringComparison.Ordinal))
                    {
                        syntax = true;
                        cut = words.Count == 0;
                        firstWord ??= words.Count == 0 && inWord ? word.ToString() : null;
                        break;
                    }

                    word.Append(c);
                }

                continue;
            }

            if (c is ' ' or '\t')
            {
                if (inWord)
                {
                    words.Add(word.ToString());
                    word.Clear();
                    inWord = false;
                }

                continue;
            }

            if (Operators.Contains(c, StringComparison.Ordinal))
            {
                syntax = true;
                if (words.Count == 0 && inWord)
                {
                    firstWord = word.ToString();
                    cut = !WordEnds.Contains(c, StringComparison.Ordinal);
                }

                break;
            }

            inWord = true;
            if (c is '\'' or '"')
            {
                quote = c;
            }
            else
            {
                word.Append(c);
            }
        }

        if (!syntax)
        {
            if (quote != '\0')
            {
                // An unclosed quote: not plain (rule 2). What was read of the first word still names the program.
                syntax = true;
                if (words.Count == 0 && inWord)
                {
                    firstWord = word.ToString();
                    cut = true;
                }
            }
            else if (inWord)
            {
                words.Add(word.ToString());
            }
        }

        firstWord ??= words.Count > 0 ? words[0] : null;
        bool plain = !syntax && !hasControl && words.Count > 0;
        return new Scanned(plain, hasControl, words, firstWord, cut);
    }
}
