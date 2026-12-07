namespace Saffron.Core.Definitions;

/// <summary>
/// Rewrites one top-level line of a file's front matter and leaves every other line as it was (feature 0012, sections 6 to
/// 8): Duplicate's <c>name:</c>, Safety's <c>scripts:</c>, an agent's <c>skills:</c>. Only plain shapes are rewritten; any
/// other gives null, and the caller says so. The result still goes through Saffron's parser before it is written.
/// </summary>
public static class FrontMatterLines
{
    private const string Fence = "---";

    /// <summary>
    /// <paramref name="key"/>'s line set to <paramref name="value"/>, or added before the closing fence; null when the file
    /// has no front matter or the key's value runs on to more lines.
    /// </summary>
    public static string? Set(string text, string key, string value)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(key);
        ArgumentNullException.ThrowIfNull(value);
        if (Split(text) is not { } file)
        {
            return null;
        }

        string line = $"{key}: {value}";
        int at = file.KeyLine(key);
        if (at < 0)
        {
            file.Lines.Insert(file.End, line);
            return file.Join();
        }

        if (file.HasContinuation(at) || file.Lines[at][(key.Length + 1)..].Trim() is ">" or "|" or ">-" or "|-" or "")
        {
            return null;
        }

        file.Lines[at] = line;
        return file.Join();
    }

    /// <summary>
    /// <paramref name="item"/> added to the list under <paramref name="key"/>: a flow list <c>[a, b]</c> gains it, a block
    /// list gains a <c>- item</c> line with the same indent, no key becomes <c>key: [item]</c>. Null for any other shape.
    /// </summary>
    public static string? AddToList(string text, string key, string item)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(key);
        ArgumentNullException.ThrowIfNull(item);
        if (Split(text) is not { } file)
        {
            return null;
        }

        int at = file.KeyLine(key);
        if (at < 0)
        {
            file.Lines.Insert(file.End, $"{key}: [{item}]");
            return file.Join();
        }

        string rest = file.Lines[at][(key.Length + 1)..].Trim();
        if (rest.StartsWith('[') && rest.EndsWith(']') && !file.HasContinuation(at))
        {
            string inside = rest[1..^1].Trim();
            file.Lines[at] = inside.Length == 0 ? $"{key}: [{item}]" : $"{key}: [{inside}, {item}]";
            return file.Join();
        }

        if (rest.Length != 0)
        {
            return null;
        }

        int last = at;
        string indent = string.Empty;
        for (int index = at + 1; index < file.End; index++)
        {
            string trimmed = file.Lines[index].TrimStart();
            if (!trimmed.StartsWith("- ", StringComparison.Ordinal))
            {
                break;
            }

            indent = file.Lines[index][..^trimmed.Length];
            last = index;
        }

        if (last == at)
        {
            file.Lines[at] = $"{key}: [{item}]";
            return file.Join();
        }

        file.Lines.Insert(last + 1, $"{indent}- {item}");
        return file.Join();
    }

    private static FrontMatterFile? Split(string text)
    {
        string newline = text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        List<string> lines = [.. text.Split(newline)];
        if (lines.Count == 0 || lines[0].TrimEnd() != Fence)
        {
            return null;
        }

        int end = lines.FindIndex(1, line => line.TrimEnd() == Fence);
        return end < 0 ? null : new FrontMatterFile(lines, end, newline);
    }

    private sealed record FrontMatterFile(List<string> Lines, int End, string Newline)
    {
        public int KeyLine(string key) => Lines.FindIndex(1, End - 1, line => line.StartsWith(key + ":", StringComparison.Ordinal));

        /// <summary>The line after <paramref name="at"/> is indented: the key's value goes on.</summary>
        public bool HasContinuation(int at) => at + 1 < End && Lines[at + 1].Length > 0 && char.IsWhiteSpace(Lines[at + 1][0]);

        public string Join() => string.Join(Newline, Lines);
    }
}
