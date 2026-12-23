using System.Globalization;
using System.Text;

namespace Saffron.Mcp;

/// <summary>
/// Halves of a character written as an escape in JSON (<c>\ud83d</c> with no second half after it), as a server that cuts a text in the
/// middle sends. It is JSON, but no .NET string can be read from it: a call that was done came back as one that failed.
/// </summary>
internal static class HalfCharacters
{
    private const string Replacement = "\\ufffd";
    private const int EscapeLength = 6;

    public static bool AreIn(string json) => !ReferenceEquals(Replaced(json), json);

    /// <summary><paramref name="json"/> with U+FFFD for each half; the same instance when it holds none.</summary>
    public static string Replaced(string json)
    {
        StringBuilder? replaced = null;
        int copied = 0;
        int at = 0;
        while (json.IndexOf('\\', at) is >= 0 and int found)
        {
            if (Unit(json, found) is not char unit || !char.IsSurrogate(unit))
            {
                // Two characters of an escape: what follows a "\\" is no escape of its own.
                at = Math.Min(found + 2, json.Length);
                continue;
            }

            if (char.IsHighSurrogate(unit) && Unit(json, found + EscapeLength) is char second && char.IsLowSurrogate(second))
            {
                at = found + (2 * EscapeLength);
                continue;
            }

            replaced ??= new StringBuilder(json.Length);
            replaced.Append(json, copied, found - copied).Append(Replacement);
            at = copied = found + EscapeLength;
        }

        return replaced is null ? json : replaced.Append(json, copied, json.Length - copied).ToString();
    }

    /// <summary>What the <c>\uXXXX</c> at <paramref name="at"/> stands for; null when there is none.</summary>
    private static char? Unit(string json, int at) =>
        at + EscapeLength <= json.Length && json[at] == '\\' && json[at + 1] == 'u'
        && ushort.TryParse(json.AsSpan(at + 2, 4), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out ushort unit)
            ? (char)unit
            : null;
}
