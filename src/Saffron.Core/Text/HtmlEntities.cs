using System.Collections.Frozen;
using System.Globalization;
using System.Text;

namespace Saffron.Core.Text;

/// <summary>
/// The HTML entities a reply is likely to hold (feature 0041). Any other name stays as its source, and so does one that would
/// give a hidden character (AC-3a).
/// </summary>
internal static class HtmlEntities
{
    /// <summary>The longest entity read, from its ampersand to its semicolon.</summary>
    private const int MostLength = 10;

    private static readonly FrozenDictionary<string, string> Named = new Dictionary<string, string>
    {
        ["amp"] = "&",
        ["lt"] = "<",
        ["gt"] = ">",
        ["quot"] = "\"",
        ["apos"] = "'",
        ["nbsp"] = "\u00A0",
        ["copy"] = "©",
        ["reg"] = "®",
        ["trade"] = "™",
        ["hellip"] = "…",
        ["mdash"] = "—",
        ["ndash"] = "–",
        ["lsquo"] = "‘",
        ["rsquo"] = "’",
        ["ldquo"] = "“",
        ["rdquo"] = "”",
        ["laquo"] = "«",
        ["raquo"] = "»",
        ["larr"] = "←",
        ["rarr"] = "→",
        ["uarr"] = "↑",
        ["darr"] = "↓",
        ["harr"] = "↔",
        ["rArr"] = "⇒",
        ["lArr"] = "⇐",
        ["times"] = "×",
        ["divide"] = "÷",
        ["plusmn"] = "±",
        ["minus"] = "−",
        ["middot"] = "·",
        ["bull"] = "•",
        ["deg"] = "°",
        ["le"] = "≤",
        ["ge"] = "≥",
        ["ne"] = "≠",
        ["asymp"] = "≈",
        ["infin"] = "∞",
        ["micro"] = "µ",
        ["sect"] = "§",
        ["para"] = "¶",
        ["euro"] = "€",
        ["pound"] = "£",
        ["yen"] = "¥",
        ["cent"] = "¢",
        ["frac12"] = "½",
        ["frac14"] = "¼",
        ["check"] = "✓",
    }.ToFrozenDictionary(StringComparer.Ordinal);

    /// <summary>What the entity at <paramref name="at"/> stands for, and its length in the source; null when there is none.</summary>
    public static string? Read(string text, int at, out int length)
    {
        ReadOnlySpan<char> window = text.AsSpan(at, Math.Min(MostLength, text.Length - at));
        int end = window.IndexOf(';');
        length = end + 1;
        if (end < 2)
        {
            return null;
        }

        ReadOnlySpan<char> name = window[1..end];
        if (name[0] != '#')
        {
            return Named.GetValueOrDefault(name.ToString());
        }

        bool hex = name.Length > 1 && name[1] is 'x' or 'X';
        ReadOnlySpan<char> digits = name[(hex ? 2 : 1)..];
        return int.TryParse(digits, hex ? NumberStyles.AllowHexSpecifier : NumberStyles.None, CultureInfo.InvariantCulture, out int value)
            && Rune.TryCreate(value, out Rune rune) && !HiddenCharacters.IsHidden(rune, hasBase: true)
            ? rune.ToString()
            : null;
    }
}
