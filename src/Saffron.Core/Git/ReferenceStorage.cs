using System.Text.RegularExpressions;

namespace Saffron.Core.Git;

/// <summary>
/// ADR 0081, point 11: a repository whose branches and tags, with their reflogs, are kept in another folder: <c>extensions.refStorage</c> with an address
/// (<c>files:///path</c>, <c>reftable://../path</c>; git 2.54 and later, chosen when the repository is made). Saffron protects a
/// repository's git folder, not that one, so it runs no command and no git of its own there.
/// </summary>
public static partial class ReferenceStorage
{
    /// <summary>Why a repository, or a command, is refused for it.</summary>
    public const string ElsewhereCode = "references_elsewhere";

    /// <summary>Whether <paramref name="value"/> is a format's name alone, as git writes one it keeps in the git folder.</summary>
    public static bool IsInGitFolder(string? value) => value is "files" or "reftable";

    /// <summary>
    /// Whether the text of a repository's <c>config</c> may put its references elsewhere. Read as text, not as git reads it, so nothing written another
    /// way (quoted, continued on the next line, after its header on one line, in another section) passes: every <c>refStorage</c> key, in any case, must
    /// have a format's plain name. The word elsewhere, as in a comment, a branch's name or an alias, is no key: git takes one only at the start of a line
    /// or right after a header, white space passed over.
    /// </summary>
    public static bool IsElsewhere(string config)
    {
        ArgumentNullException.ThrowIfNull(config);
        return Key().Count(config) != PlainlyInGitFolder().Count(config);
    }

    /// <summary>Where a key can stand: a line's start, or the text's with its mark, then any headers. A header's quoted name may hold a <c>]</c>.</summary>
    private const string BeforeKey = @"(?:\A\uFEFF?|\n)[ \t\r]*(?:\[(?:[^\]""\n]|""(?:\\[^\n]|[^\\""\n])*"")*\][ \t\r]*)*";

    [GeneratedRegex(BeforeKey + @"refstorage(?![\w\-])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Key();

    [GeneratedRegex(BeforeKey + @"(?i:refstorage)[ \t]*=[ \t]*(?:files|reftable)[ \t]*(?=\r?\n|[#;]|\z)", RegexOptions.CultureInvariant)]
    private static partial Regex PlainlyInGitFolder();
}
