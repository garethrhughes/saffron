using System.Buffers;
using System.Collections.Frozen;

namespace Saffron.Core.Text;

/// <summary>
/// Whether a dotted name in a link's text is the file the link's address ends in, and can't be taken for a site (feature 0041, AC-12,
/// D-15; infosec's rule). Whoever wrote the link chose its path too, so that the path ends in the name proves nothing by itself: the
/// name must also be one that is no site's, or that no one reads as one.
/// </summary>
internal sealed class NamedFiles(string address)
{
    /// <summary>
    /// Extensions that aren't top-level domains. All the safety of the rule is here: with one that is (<c>md</c>, <c>rs</c>, <c>py</c>,
    /// <c>sh</c>, <c>zip</c>), <c>docs.rs</c> could lead anywhere unsaid. Checked against IANA's list, version 2026122400
    /// (data.iana.org/TLD/tlds-alpha-by-domain.txt): new ones are added, so check again when changing this.
    /// </summary>
    private static readonly FrozenSet<string> Extensions = FrozenSet.Create(
        StringComparer.OrdinalIgnoreCase,
        "cs", "csproj", "sln", "slnx", "props", "targets", "xaml", "razor", "cshtml", "fs", "vb", "ts", "tsx", "js", "jsx", "mjs", "cjs",
        "json", "xml", "yml", "yaml", "toml", "ini", "cfg", "conf", "lock", "log", "txt", "mdx", "rst", "csv", "sql", "html", "htm", "css",
        "scss", "vue", "svg", "png", "jpg", "gif", "pdf", "c", "h", "cpp", "hpp", "go", "rb", "php", "kt", "kts", "swift", "dart", "scala",
        "lua", "gradle", "proto", "ipynb", "diff", "patch", "gz");

    /// <summary>Names everyone knows as a file's, though a site could have them. Kept short; never one that is a known site.</summary>
    private static readonly FrozenSet<string> WellKnown = FrozenSet.Create(
        StringComparer.OrdinalIgnoreCase,
        "README.md", "CHANGELOG.md", "CONTRIBUTING.md", "LICENSE.md", "SECURITY.md", "CODE_OF_CONDUCT.md", "AGENTS.md", "CLAUDE.md",
        "SKILL.md", "main.rs", "lib.rs", "mod.rs", "main.py", "setup.py", "__init__.py", "__main__.py");

    /// <summary>After a name these make it a host with a path or a query. A colon and a hash don't: a line number follows them.</summary>
    private static readonly SearchValues<char> AfterSite = SearchValues.Create("/?\\\u2044\u2215\u29f8");

    /// <summary>What a relative path never has: besides those, a replaced character.</summary>
    private static readonly SearchValues<char> NotInPath = SearchValues.Create("?\\\u2044\u2215\u29f8\ufffd");

    private static readonly SearchValues<char> AfterPath = SearchValues.Create(":#");

    /// <summary>The parts of the address's path, without its query and fragment: as written, and percent-decoded once.</summary>
    private readonly (string Written, string Decoded)[] _parts = Parts(address);

    /// <summary>Whether the name of <paramref name="length"/> at <paramref name="start"/>, all its marks with it, is the file's.</summary>
    public bool IsFile(string text, int start, int length)
    {
        int end = start + length;
        string name = text.Substring(start, length).TrimEnd('.');
        string[] labels = name.Split('.');
        return labels.Length > 1 && !(end < text.Length && AfterSite.Contains(text[end])) && !name.Contains(HiddenCharacters.Replacement)
            && (Extensions.Contains(labels[^1]) || WellKnown.Contains(name) || IsNoDomain(labels))
            && EndsIn([name]);
    }

    /// <summary>
    /// A name of two labels with an underscore inside the first (<c>block_parser.rs</c>) can't be registered. One at its edge is easily
    /// overlooked (<c>_good.com</c>), and before more labels a site could stand (<c>good.com.sign_in.rs</c>).
    /// </summary>
    private static bool IsNoDomain(string[] labels) => labels.Length == 2 && labels[0].Trim('_').Contains('_', StringComparison.Ordinal);

    /// <summary>How much of <paramref name="text"/> is a relative path that the address ends in, a line number after it left out; 0 when the whole text isn't one.</summary>
    public int PathLength(string text)
    {
        int end = text.AsSpan().IndexOfAny(AfterPath);
        string path = end < 0 ? text : text[..end];
        string[] parts = path.Split('/');
        return parts.Length > 1 && !parts.Contains(string.Empty) && !parts[0].Contains('.', StringComparison.Ordinal)
            && !text.Any(char.IsWhiteSpace) && !text.Contains("://", StringComparison.Ordinal)
            && !path.Contains(NamedHosts.Www, StringComparison.OrdinalIgnoreCase) && !path.AsSpan().ContainsAny(NotInPath)
            && EndsIn(parts) ? path.Length : 0;
    }

    /// <summary>Compared part by part, so that an encoded slash is never one.</summary>
    private bool EndsIn(string[] parts) => parts.Length <= _parts.Length
        && parts.Zip(_parts[^parts.Length..]).All(pair => pair.First == pair.Second.Written || pair.First == pair.Second.Decoded);

    private static (string Written, string Decoded)[] Parts(string address)
    {
        int host = LinkAddress.SchemeLength(address, 0);
        int end = address.AsSpan(host).IndexOfAny('?', '#');
        string[] parts = (end < 0 ? address[host..] : address.Substring(host, end)).Split('/');
        return [.. parts.Skip(1).Select(part => (part, Uri.UnescapeDataString(part)))];
    }
}
