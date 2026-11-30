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
/// Conservative by design: a prefix rule matches only a <em>plain</em> command, one with no shell syntax at all, so it
/// cannot be stretched by appending an operator, a substitution, a redirect or a second line. The CLI's own matcher is
/// never given the rules. What it does not cover (R-030): a plain command whose program runs code the agent wrote.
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

    /// <summary>Outside quotes, any of these makes a command not plain (section 4.3, rule 2).</summary>
    private const string Operators = ";&|<>()$`\\{}[]*?~!#";

    /// <summary>Inside double quotes, any of these makes a command not plain: they expand there.</summary>
    private const string DoubleQuoteExpansions = "$`\\!";

    /// <summary>A second word that names a subcommand, so the offer is the first two words.</summary>
    private static bool IsSubcommand(string word) =>
        word.Length > 0 && word[0] is >= 'a' and <= 'z' && word.All(c => c is (>= 'a' and <= 'z') or (>= '0' and <= '9') or '-');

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

        if (rule.Words is not { Count: > 0 } words || Scan(command) is not { Plain: true } scanned || !FirstWordMayHavePrefix(scanned.Words[0]))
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
        if (scanned.HasControl || scanned.FirstWord is not { Length: > 0 } first || !FirstWordMayHavePrefix(first))
        {
            return new CommandOffer(ApprovalOfferKind.None, null);
        }

        if (!scanned.Plain)
        {
            return new CommandOffer(ApprovalOfferKind.Exact, null);
        }

        return scanned.Words.Count >= 2 && IsSubcommand(scanned.Words[1])
            ? new CommandOffer(ApprovalOfferKind.Prefix, [scanned.Words[0], scanned.Words[1]])
            : new CommandOffer(ApprovalOfferKind.Prefix, [scanned.Words[0]]);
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

    /// <summary>Rules 3 and 4 for the first word, after quote removal: no assignment, no path, not a wrapper.</summary>
    private static bool FirstWordMayHavePrefix(string first) =>
        !first.Contains('=', StringComparison.Ordinal) && !first.Contains('/', StringComparison.Ordinal) && !NoPrefix.Contains(first);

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
    private sealed record Scanned(bool Plain, bool HasControl, IReadOnlyList<string> Words, string? FirstWord);

    /// <summary>Splits on spaces and tabs with single and double quotes removed, noting anything that makes the command not plain.</summary>
    private static Scanned Scan(string command)
    {
        // A tab separates words; every other control character (a line end included: a second command) fails rule 1.
        bool hasControl = command.Any(c => c != '\t' && IsControl(c));
        List<string> words = [];
        StringBuilder word = new();
        bool inWord = false;
        bool syntax = false;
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
                }
            }
            else if (inWord)
            {
                words.Add(word.ToString());
            }
        }

        firstWord ??= words.Count > 0 ? words[0] : null;
        bool plain = !syntax && !hasControl && words.Count > 0;
        return new Scanned(plain, hasControl, words, firstWord);
    }
}
