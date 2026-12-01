using System.Text;
using Saffron.Core.Git;

namespace Saffron.Git;

/// <summary>
/// Reads <c>--raw -z</c> output of <c>diff-files</c> and <c>diff-tree</c> without rename detection (feature 0005, section
/// 8.1): for each entry <c>:&lt;old mode&gt; &lt;new mode&gt; &lt;old id&gt; &lt;new id&gt; &lt;status&gt;</c>, a NUL, the path's
/// bytes, a NUL. Works on bytes: a path is never text it has to unquote. The whole output must be entries of that shape,
/// or nothing is returned.
/// </summary>
internal static class RawDiffParser
{
    public const string GitLinkMode = "160000";

    private const int Fields = 5;
    private const int ModeLength = 6;

    /// <summary>The entries in git's order; null when the output is not what git prints for these arguments.</summary>
    public static IReadOnlyList<ChangedEntry>? Parse(ReadOnlySpan<byte> output)
    {
        List<ChangedEntry> entries = [];
        while (output.Length > 0)
        {
            int metaEnd = output.IndexOf((byte)0);
            if (output[0] != (byte)':' || metaEnd < 0)
            {
                return null;
            }

            ReadOnlySpan<byte> rest = output[(metaEnd + 1)..];
            int pathEnd = rest.IndexOf((byte)0);
            if (pathEnd <= 0 || Entry(output[1..metaEnd], rest[..pathEnd]) is not ChangedEntry entry)
            {
                return null;
            }

            entries.Add(entry);
            output = rest[(pathEnd + 1)..];
        }

        return entries;
    }

    private static ChangedEntry? Entry(ReadOnlySpan<byte> meta, ReadOnlySpan<byte> path)
    {
        if (!Ascii.IsValid(meta))
        {
            return null;
        }

        string[] parts = Encoding.ASCII.GetString(meta).Split(' ');
        if (parts.Length != Fields || !IsMode(parts[0]) || !IsMode(parts[1]) || !IsId(parts[2]) || parts[3].Length != parts[2].Length || !IsId(parts[3]) || parts[4].Length == 0)
        {
            return null;
        }

        RawChange change = parts[4][0] switch
        {
            'A' => RawChange.Added,
            'D' => RawChange.Deleted,
            'M' => RawChange.Modified,
            'T' => RawChange.TypeChanged,
            _ => RawChange.Other,
        };
        return new ChangedEntry(change, parts[0], parts[1], parts[2], parts[3], path.ToArray());
    }

    private static bool IsMode(string text) => text.Length == ModeLength && text.All(digit => digit is >= '0' and <= '7');

    private static bool IsId(string text) => text.Length is 40 or 64 && text.All(char.IsAsciiHexDigitLower);
}
