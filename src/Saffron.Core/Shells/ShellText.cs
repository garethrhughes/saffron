using System.Globalization;
using System.Text;
using Saffron.Contracts.Shells;
using Saffron.Contracts.Threads;
using Saffron.Core.Text;

namespace Saffron.Core.Shells;

/// <summary>What of a text goes to a shell: a paste (feature 0045, AC-14) and a command of an agent's (AC-16, spike S7's rule 1). Neither can hold what would end a paste's marks, a Return, or a key.</summary>
public static class ShellText
{
    /// <summary>
    /// A paste as it would be sent: line ends as <c>\n</c>, tabs, and no other control character, so neither form of a paste's end mark is left in it. Everything else is the user's and stays.
    /// </summary>
    public static string CleanPaste(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return Kept(WithLineFeeds(text), rune => rune.Value is '\n' or '\t' || !Rune.IsControl(rune));
    }

    /// <summary>
    /// An agent's command as it would be put on the prompt: its line ends as <c>\n</c> and none at the end, each tab a space (a tab would complete a name), and no character that draws as nothing or
    /// moves other text (<see cref="HiddenCharacters.IsHidden"/>), so that what the user reads is what is there.
    /// </summary>
    public static string CleanCommand(string command)
    {
        ArgumentNullException.ThrowIfNull(command);
        StringBuilder kept = new(command.Length);
        bool hasBase = false;
        foreach (Rune rune in WithLineFeeds(command).EnumerateRunes())
        {
            if (rune.Value is '\n' or '\t')
            {
                kept.Append(rune.Value == '\n' ? '\n' : ' ');
                hasBase = false;
            }
            else if (!HiddenCharacters.IsHidden(rune, hasBase))
            {
                kept.Append(rune);
                hasBase = !Rune.IsWhiteSpace(rune);
            }
        }

        return kept.ToString().TrimEnd('\n');
    }

    /// <summary>Why the user reads <paramref name="cleaned"/> before it is put on the prompt.</summary>
    /// <param name="command">As the agent ran it.</param>
    /// <param name="roomInRow">The cells left in the prompt's row.</param>
    public static RunAgainReasons ReasonsToAsk(string command, string cleaned, ShellKind shell, int roomInRow)
    {
        ArgumentNullException.ThrowIfNull(cleaned);
        RunAgainReasons reasons = RunAgainReasons.None;
        reasons |= cleaned != command ? RunAgainReasons.Cleaned : 0;
        reasons |= cleaned.Contains('\n', StringComparison.Ordinal) ? RunAgainReasons.SeveralLines : 0;
        reasons |= cleaned.Any(character => character is (< ' ' or > '~') and not '\n') ? RunAgainReasons.NotAscii : 0;
        reasons |= shell != ShellKind.Fish && NamesHistory(cleaned) ? RunAgainReasons.HistoryExpansion : 0;
        reasons |= cleaned.Length > roomInRow ? RunAgainReasons.LongerThanRow : 0;
        return reasons;
    }

    /// <summary>Exactly <paramref name="cleaned"/>, with each character outside printable ASCII followed by its code: <c>é\u{00E9}</c>. A line end is a line end.</summary>
    /// <param name="codes">Gets the place of each code: the command can hold the same letters itself.</param>
    public static string Draw(string cleaned, List<TextMark>? codes = null)
    {
        ArgumentNullException.ThrowIfNull(cleaned);
        StringBuilder drawn = new(cleaned.Length);
        foreach (Rune rune in cleaned.EnumerateRunes())
        {
            drawn.Append(rune);
            if (rune.Value != '\n' && rune.Value is < ' ' or > '~')
            {
                int from = drawn.Length;
                drawn.Append("\\u{").Append(rune.Value.ToString("X4", CultureInfo.InvariantCulture)).Append('}');
                codes?.Add(new TextMark(from, drawn.Length - from));
            }
        }

        return drawn.ToString();
    }

    /// <summary>A program's name as Saffron shows it (AC-5): nothing hidden, no line end, and short.</summary>
    public static string ProgramName(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        string shown = HiddenCharacters.Replace(name.Trim());
        int length = Math.Min(shown.Length, ShellLimits.MostProgramCharacters);
        if (length < shown.Length && char.IsHighSurrogate(shown[length - 1]))
        {
            length--;
        }

        return shown.Length == 0 ? HiddenCharacters.Replacement.ToString() : shown[..length];
    }

    /// <summary><c>!</c> anywhere, and <c>^old^new</c>: a line that starts with <c>^</c> is the last command with one word changed.</summary>
    private static bool NamesHistory(string cleaned) => cleaned.Contains('!', StringComparison.Ordinal) || cleaned.StartsWith('^') || cleaned.Contains("\n^", StringComparison.Ordinal);

    private static string WithLineFeeds(string text) => text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');

    private static string Kept(string text, Predicate<Rune> isKept)
    {
        StringBuilder kept = new(text.Length);
        foreach (Rune rune in text.EnumerateRunes())
        {
            if (isKept(rune))
            {
                kept.Append(rune);
            }
        }

        return kept.ToString();
    }
}
