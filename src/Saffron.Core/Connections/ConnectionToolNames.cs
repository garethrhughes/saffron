using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace Saffron.Core.Connections;

/// <summary>
/// What a connection's tool is offered as (feature 0039, AC-3; spike V6, <c>cli/naming.py</c>): <c>&lt;id&gt;__&lt;tool&gt;</c>, at most
/// 107 characters of <c>A-Z a-z 0-9 _ -</c>, which with the runtime's own prefix is the 128 a name may be. An id holds no underscore, so
/// the first <c>__</c> always ends it and no name equals one of the bridge's own. A tool's name that does not fit, or that already looks
/// like a shortened one, is cut and given a part of its SHA-256. Nothing is read back out of a name: the hub keeps the table.
/// </summary>
public static partial class ConnectionToolNames
{
    private const int KeptOfALongName = 55;
    private const int HashDigits = 16;

    // \z, not $: $ also matches before a final newline.
    [GeneratedRegex(@"^[a-z0-9](?:[a-z0-9-]{0,30}[a-z0-9])?\z", RegexOptions.CultureInvariant)]
    private static partial Regex Id();

    [GeneratedRegex(@"^[A-Za-z0-9_-]{1,73}\z", RegexOptions.CultureInvariant)]
    private static partial Regex Plain();

    [GeneratedRegex(@"-h[0-9a-f]{16}\z", RegexOptions.CultureInvariant)]
    private static partial Regex LooksShortened();

    /// <summary>Whether <paramref name="id"/> can be a connection's: 1 to 32 of <c>a-z 0-9 -</c>, starting and ending with a letter or digit.</summary>
    public static bool IsId(string id) => Id().IsMatch(id);

    /// <summary>The name <paramref name="tool"/> of the connection <paramref name="id"/> is offered as.</summary>
    public static string For(string id, string tool)
    {
        ArgumentNullException.ThrowIfNull(tool);
        if (!IsId(id))
        {
            throw new ArgumentException("Not a connection's id.", nameof(id));
        }

        if (Plain().IsMatch(tool) && !LooksShortened().IsMatch(tool))
        {
            return id + "__" + tool;
        }

        string digest = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(tool)))[..HashDigits];
        StringBuilder kept = new(KeptOfALongName);
        foreach (Rune rune in tool.EnumerateRunes().Take(KeptOfALongName))
        {
            kept.Append(rune.IsAscii && (char.IsAsciiLetterOrDigit((char)rune.Value) || rune.Value is '_' or '-') ? (char)rune.Value : '_');
        }

        return $"{id}__{kept}-h{digest}";
    }
}
