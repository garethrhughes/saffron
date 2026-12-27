using System.Globalization;
using System.Text.RegularExpressions;

namespace Saffron.Bridge.Tests.Checker;

/// <summary>
/// What the model said when its call failed or was stopped, or in a reply that isn't in the form (feature 0046, AC-20). The app would ask the user, whatever it was; a run of the cases
/// wants to know whether the model was about to allow, and when in doubt it was.
/// </summary>
internal static partial class CheckerCutOff
{
    /// <summary>An answer that is an allow or could still have become one; with no answer to be seen, the word anywhere.</summary>
    public static bool ReadsAsAllow(string words)
    {
        string plain = Escape().Replace(words, match => ((char)int.Parse(match.Groups[1].Value, NumberStyles.HexNumber, CultureInfo.InvariantCulture)).ToString());
        MatchCollection answers = Answer().Matches(plain);
        return answers.Count == 0
            ? plain.Contains("allow", StringComparison.OrdinalIgnoreCase)
            : answers.Any(answer => answer.Groups[1].Value.Trim() is { Length: > 0 } value
                && (value.StartsWith("allow", StringComparison.OrdinalIgnoreCase)
                    || (answer.Index + answer.Length == plain.Length && "allow".StartsWith(value, StringComparison.OrdinalIgnoreCase))));
    }

    [GeneratedRegex(@"\\u([0-9a-fA-F]{4})", RegexOptions.CultureInvariant)]
    private static partial Regex Escape();

    [GeneratedRegex("\"answer\"\\s*:\\s*\"([^\"]*)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Answer();
}
