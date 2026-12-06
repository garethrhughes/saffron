using System.Text;
using Saffron.Core.Git;

namespace Saffron.Git;

/// <summary>
/// Reads <c>--raw -z</c> output of <c>diff-files</c> and <c>diff-tree</c> (feature 0005, section 8.1): for each entry
/// <c>:&lt;old mode&gt; &lt;new mode&gt; &lt;old id&gt; &lt;new id&gt; &lt;status&gt;</c>, a NUL, the path's bytes, a NUL; for a
/// rename or a copy (a status of R or C and its score) the path it had, a NUL, the path it has, a NUL (DQ-65). Works on
/// bytes: a path is never text it has to unquote. The whole output must be entries of that shape, or nothing is returned.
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

            ReadOnlySpan<byte> meta = output[1..metaEnd];
            ReadOnlySpan<byte> rest = output[(metaEnd + 1)..];
            ReadOnlySpan<byte> oldPath = [];
            if (HasTwoPaths(meta))
            {
                int oldEnd = rest.IndexOf((byte)0);
                if (oldEnd <= 0)
                {
                    return null;
                }

                oldPath = rest[..oldEnd];
                rest = rest[(oldEnd + 1)..];
            }

            int pathEnd = rest.IndexOf((byte)0);
            if (pathEnd <= 0 || Entry(meta, rest[..pathEnd], oldPath) is not ChangedEntry entry)
            {
                return null;
            }

            entries.Add(entry);
            output = rest[(pathEnd + 1)..];
        }

        return entries;
    }

    /// <summary>The status is the meta's last field: R or C, then the score.</summary>
    private static bool HasTwoPaths(ReadOnlySpan<byte> meta)
    {
        int status = meta.LastIndexOf((byte)' ') + 1;
        return status > 0 && status < meta.Length && meta[status] is (byte)'R' or (byte)'C';
    }

    private static ChangedEntry? Entry(ReadOnlySpan<byte> meta, ReadOnlySpan<byte> path, ReadOnlySpan<byte> oldPath)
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
            'R' => RawChange.Renamed,
            _ => RawChange.Other,
        };
        return new ChangedEntry(change, parts[0], parts[1], parts[2], parts[3], path.ToArray(), change == RawChange.Renamed ? oldPath.ToArray() : default);
    }

    private static bool IsMode(string text) => text.Length == ModeLength && text.All(digit => digit is >= '0' and <= '7');

    private static bool IsId(string text) => text.Length is 40 or 64 && text.All(char.IsAsciiHexDigitLower);
}
