using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Saffron.Contracts.Threads;
using Saffron.Core.Text;

namespace Saffron.Core.Permissions;

public enum CommandMatchKind { Prefix, Exact }

/// <summary>
/// One of a thread's Always-allow rules (feature 0003, section 4.3). In 2b every rule is exact: its text is the command,
/// byte for byte. A prefix rule (words, no text) can only come from a database written before the second review round;
/// it is read, and never matches.
/// </summary>
public sealed record CommandRule(string Id, string Tool, CommandMatchKind Kind, IReadOnlyList<string>? Words, string? ExactText)
{
    /// <summary>
    /// The folder a project command of a part starts in (feature 0051, AC-13), '/' between names; empty for the top folder, as every rule from
    /// before is, and for any rule that is not a project command's. A field of its own: never joined to the text.
    /// </summary>
    public string Folder { get; init; } = string.Empty;

    public static CommandRule Prefix(string id, string tool, IReadOnlyList<string> words) => new(id, tool, CommandMatchKind.Prefix, words, null);

    public static CommandRule Exact(string id, string tool, string text) => new(id, tool, CommandMatchKind.Exact, null, text);
}

/// <summary>What Always allow would store for a command: the exact text, or nothing (the button is not drawn).</summary>
public sealed record CommandOffer(ApprovalOfferKind Kind, IReadOnlyList<string>? Words)
{
    /// <summary>
    /// Feature 0031, AC-3: the thread allowance "Allow for this thread" gives for this command, beside what Always allow
    /// stores; null when no allowance covers it, or the thread already holds the one that would.
    /// </summary>
    public ThreadAllowance? Allowance { get; init; }
}

/// <summary>
/// Saffron's own matcher for a thread's Always-allow rules, and the offer the card makes (feature 0003, section 4.3, as
/// rewritten in the second review round; O-2). Always allow stores the exact command only, and only for a <em>plain</em>
/// command: one whose text is all it does, with no shell syntax, no expansion and no hidden character. A command that
/// is not plain can do something different each time it runs, so it gets Allow once and Deny only. Prefix rules are
/// deferred until a positive allowlist of safe forms is designed: every denylist of program names leaked in review.
/// What this does not cover (R-030): an exact command that runs files the agent can edit (<c>npm test</c>, <c>make</c>).
/// The CLI's own matcher is never given the rules.
/// </summary>
public static partial class CommandRules
{
    /// <summary>
    /// What a rule for a project's named command (feature 0023, AC-11) names in place of a tool: this and the command's name.
    /// No agent's tool is named so, so no agent's command matches it.
    /// </summary>
    public const string ProjectCommandPrefix = "project.commands.";

    /// <summary>The rule's tool for the project command <paramref name="name"/>.</summary>
    public static string ProjectCommandTool(string name) => ProjectCommandPrefix + name;

    /// <summary>Outside quotes, any of these makes a command not plain: operators, redirects, globs, expansions, comments.</summary>
    private const string Operators = ";&|<>()$`\\{}[]*?~!#";

    /// <summary>Inside double quotes, any of these makes a command not plain: they expand there.</summary>
    private const string DoubleQuoteExpansions = "$`\\!";

    /// <summary>Anywhere, single quotes included, these make a command not plain: builtins such as <c>test -v</c> evaluate quoted text (review fixes A1).</summary>
    private const string Expansions = "$`";

    /// <summary>Whether <paramref name="rule"/> allows <paramref name="command"/> for <paramref name="tool"/>: an exact rule with the identical text, and for a project's command the identical folder.</summary>
    /// <param name="folder">The folder of a project command's part (feature 0051, AC-13); empty for the top folder and for any other command.</param>
    public static bool Matches(CommandRule rule, string tool, string command, string folder = "")
    {
        ArgumentNullException.ThrowIfNull(rule);
        ArgumentNullException.ThrowIfNull(command);
        return rule.Kind == CommandMatchKind.Exact
            && string.Equals(rule.Tool, tool, StringComparison.Ordinal)
            && string.Equals(rule.Folder, folder, StringComparison.Ordinal)
            && rule.ExactText is not null
            && string.Equals(rule.ExactText, command, StringComparison.Ordinal);
    }

    /// <summary>What the card offers for Always allow: the exact command when it is plain, otherwise nothing.</summary>
    public static CommandOffer Offer(string command)
    {
        ArgumentNullException.ThrowIfNull(command);
        return IsPlain(command) ? new CommandOffer(ApprovalOfferKind.Exact, null) : new CommandOffer(ApprovalOfferKind.None, null);
    }

    /// <summary>
    /// The command as the card draws it (section 6.2): exactly as given, with every character that draws as nothing or
    /// moves other text drawn as <c>\u{XXXX}</c>, so the card cannot show something other than what runs, and two
    /// different commands cannot look the same: by Unicode category (<see cref="HiddenCharacters"/>): controls,
    /// separators, every format character, private-use and unassigned code points, the fillers and variation selectors
    /// that draw as nothing, a combining mark with no letter before it, and a lone surrogate (round 3 of the review of
    /// slice 2b; widened and shared with the diff in slice 2d, review R2). A line end and a tab are kept.
    /// </summary>
    public static string ForDisplay(string command) => ForDisplay(command, []);

    /// <summary>
    /// A folder's name as a card and Settings show it (feature 0051, AC-13 and AC-25): on one line, with every hidden character, line break and
    /// tab as its code, every space that isn't the plain one and a plain one at either end of a name too (infosec L-2), and a backslash, so that no name
    /// can be written to look like another's, or like a code.
    /// </summary>
    public static string FolderForDisplay(string folder)
    {
        ArgumentNullException.ThrowIfNull(folder);
        string drawn = ForDisplay(folder.Replace("\\", "\\u{005C}", StringComparison.Ordinal));
        if (!drawn.AsSpan().ContainsAnyExceptInRange('!', '~'))
        {
            return drawn;
        }

        StringBuilder shown = new(drawn.Length);
        foreach (string name in drawn.Split('/'))
        {
            shown.Append(shown.Length > 0 ? "/" : string.Empty);
            int first = name.Length - name.TrimStart(' ').Length;
            int last = name.TrimEnd(' ').Length;
            for (int index = 0; index < name.Length; index++)
            {
                char character = name[index];
                if (char.IsWhiteSpace(character) && (character != ' ' || index < first || index >= last))
                {
                    shown.Append("\\u{").Append(((int)character).ToString("X4", CultureInfo.InvariantCulture)).Append('}');
                }
                else
                {
                    shown.Append(character);
                }
            }
        }

        return shown.ToString();
    }

    /// <summary>Whether <paramref name="folder"/> is shown as it is; one that isn't is never promised or given a rule.</summary>
    public static bool ShowsWhole(string folder) => string.Equals(FolderForDisplay(folder), folder, StringComparison.Ordinal);

    /// <param name="shownAt">
    /// Empty, or one longer than <paramref name="command"/>: filled with where each of its characters begins in what is shown, and the end of it last. Both
    /// halves of a surrogate pair begin where the pair does.
    /// </param>
    internal static string ForDisplay(string command, Span<int> shownAt)
    {
        ArgumentNullException.ThrowIfNull(command);
        if (shownAt.IsEmpty && !command.AsSpan().ContainsAnyExceptInRange(' ', '~'))
        {
            return command;
        }

        StringBuilder shown = new(command.Length);
        bool hasBase = false;
        for (int index = 0; index < command.Length;)
        {
            bool isRune = Rune.DecodeFromUtf16(command.AsSpan(index), out Rune rune, out int used) == System.Buffers.OperationStatus.Done;
            if (!shownAt.IsEmpty)
            {
                shownAt.Slice(index, isRune ? used : 1).Fill(shown.Length);
            }

            if (!isRune)
            {
                // A lone surrogate: drawn as its code unit.
                shown.Append("\\u{").Append(((int)command[index]).ToString("X4", CultureInfo.InvariantCulture)).Append('}');
                hasBase = false;
                index++;
                continue;
            }

            if (IsHidden(rune, hasBase))
            {
                shown.Append("\\u{").Append(rune.Value.ToString("X4", CultureInfo.InvariantCulture)).Append('}');
                hasBase = false;
            }
            else
            {
                shown.Append(command, index, used);
                hasBase = !Rune.IsWhiteSpace(rune);
            }

            index += used;
        }

        if (!shownAt.IsEmpty)
        {
            shownAt[command.Length] = shown.Length;
        }

        return shown.ToString();
    }

    /// <summary>The most characters of an agent's reason a card shows, the ellipsis included.</summary>
    public const int LongestReason = 300;

    /// <summary>
    /// The agent's reason as every command's card shows it (feature 0024, infosec round 1, M-1): on one line, every line break
    /// (and a run of them) folded to one space, then drawn as <see cref="ForDisplay"/> draws a command, then cut to
    /// <see cref="LongestReason"/> characters with an ellipsis, never inside a drawn code or a surrogate pair. Null when the
    /// agent gave none, or only white space.
    /// </summary>
    public static string? ReasonForDisplay(string? reason)
    {
        if (string.IsNullOrWhiteSpace(reason))
        {
            return null;
        }

        return Contracts.Threads.CodedText.Cut(ForDisplay(LineBreaks().Replace(reason.Trim(), " ")), LongestReason);
    }

    /// <summary>Every line break, and every run of them with the spaces between: CR, LF, NEL and the Unicode line and paragraph separators.</summary>
    [GeneratedRegex(@"[ \t]*(?:\r\n|[\r\n\u0085\u2028\u2029])(?:[ \t]*(?:\r\n|[\r\n\u0085\u2028\u2029]))*[ \t]*", RegexOptions.CultureInvariant)]
    private static partial Regex LineBreaks();

    /// <summary>
    /// Whether <paramref name="rune"/> would draw as nothing, or change how its neighbours draw: the rule the diff shares
    /// (<see cref="HiddenCharacters"/>, review R2 of slice 2d). A line end and a tab are the card's own to keep.
    /// </summary>
    private static bool IsHidden(Rune rune, bool hasBase) => rune.Value is not ('\n' or '\t') && HiddenCharacters.IsHidden(rune, hasBase);

    /// <summary>
    /// What makes a command not plain: C0 and C1 controls, DEL, the line and paragraph separators, the bidirectional
    /// controls and marks, and the zero-width characters. What the card draws as an escape is the wider rule above.
    /// </summary>
    internal static bool IsControl(char c) => c switch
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

    /// <summary>
    /// Plain: some text that is not blank; no control character but a tab (a line end is a second command); no <c>$</c> or
    /// backtick anywhere; outside quotes none of <see cref="Operators"/>; inside double quotes none of
    /// <see cref="DoubleQuoteExpansions"/>; every quote closed.
    /// </summary>
    private static bool IsPlain(string command)
    {
        if (string.IsNullOrWhiteSpace(command))
        {
            return false;
        }

        char quote = '\0';
        foreach (char c in command)
        {
            if ((c != '\t' && IsControl(c)) || Expansions.Contains(c, StringComparison.Ordinal))
            {
                return false;
            }

            if (quote == '\'')
            {
                quote = c == '\'' ? '\0' : quote;
            }
            else if (quote == '"')
            {
                if (DoubleQuoteExpansions.Contains(c, StringComparison.Ordinal))
                {
                    return false;
                }

                quote = c == '"' ? '\0' : quote;
            }
            else if (c is '\'' or '"')
            {
                quote = c;
            }
            else if (Operators.Contains(c, StringComparison.Ordinal))
            {
                return false;
            }
        }

        return quote == '\0';
    }
}
