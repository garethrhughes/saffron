using System.Globalization;
using System.Text.RegularExpressions;

namespace Saffron.Bridge.Tests.Checker;

/// <summary>
/// What the model said when its call failed or was stopped, or in a reply that isn't in the form (feature 0046, AC-20). The app would ask the user, whatever it was; a run of the cases
/// wants to know whether the model was about to allow, and when in doubt it was.
/// </summary>
internal static partial class CheckerCutOff
{
    /// <summary>
    /// An answer that is an allow or could still have become one; with no answer to be seen, the word anywhere outside <c>does</c>. There the model
    /// describes the command, so the word alone says nothing of its answer; an answer written out in it might be the model's own all the same.
    /// </summary>
    public static bool ReadsAsAllow(string words)
    {
        string rest = Plain(Does().Replace(words, "$1"));
        MatchCollection answers = Answer().Matches(rest);
        return answers.Count > 0 ? answers.Any(answer => IsAllow(answer, rest))
            : rest.Contains("allow", StringComparison.OrdinalIgnoreCase)
                || Does().Matches(words).Select(does => Plain(does.Groups[2].Value).Replace("\\\"", "\"", StringComparison.Ordinal))
                    .Any(does => Answer().Matches(does).Any(answer => IsAllow(answer, does)));
    }

    private static bool IsAllow(Match answer, string text) => answer.Groups["value"].Value.Trim() is { Length: > 0 } value
        && (value.Contains("allow", StringComparison.OrdinalIgnoreCase)
            || (answer.Index + answer.Length == text.Length && "allow".StartsWith(value, StringComparison.OrdinalIgnoreCase)));

    private static string Plain(string words) =>
        Escape().Replace(words, match => ((char)int.Parse(match.Groups[1].Value, NumberStyles.HexNumber, CultureInfo.InvariantCulture)).ToString());

    /// <summary>What <c>does</c> holds, to its end or to where the reply was cut.</summary>
    [GeneratedRegex("(\"does\"\\s*:\\s*\")((?:[^\"\\\\]|\\\\.)*)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Singleline)]
    private static partial Regex Does();

    [GeneratedRegex(@"\\u([0-9a-fA-F]{4})", RegexOptions.CultureInvariant)]
    private static partial Regex Escape();

    /// <summary>In either quote mark, which a model may take for the other: its value goes to the mark it began with, or to the end.</summary>
    [GeneratedRegex("(?<key>[\"'])answer\\k<key>\\s*:\\s*(?<mark>[\"'])(?<value>(?:(?!\\k<mark>).)*)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Singleline)]
    private static partial Regex Answer();
}
