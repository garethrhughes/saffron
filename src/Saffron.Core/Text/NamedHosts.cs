using System.Buffers;
using System.Globalization;
using System.Text;

namespace Saffron.Core.Text;

/// <summary>
/// The host a link's text names that isn't the one the link leads to (feature 0041, AC-12). The text is what is shown, so its hidden
/// characters are replaced already, and it is looked at as a person reads it: full-width and other forms of a letter are the plain
/// one. What looks like an address and can't be read as one counts as another host, and so does a name with a replaced character in it.
/// </summary>
internal static class NamedHosts
{
    /// <summary>The longest piece of a text that is given back: a host is never longer.</summary>
    public const int MostShown = 253;

    private const string Www = "www.";

    /// <summary>What ends a host in a text: what ends it in an address, the slashes that only look like one, and the marks around it.</summary>
    private static readonly SearchValues<char> HostEnds = SearchValues.Create("/?#\\()<>{}\"'`,;!| \t\n\u00ab\u00bb\u2018\u2019\u201c\u201d\u2044\u2215\u29f8");

    /// <summary>After a dotted name, these say that it is a host.</summary>
    private static readonly SearchValues<char> AfterHost = SearchValues.Create("/:?#\\\u2044\u2215\u29f8");

    /// <summary>
    /// Looked for: anything after <c>http://</c> or <c>https://</c>, any name that begins with <c>www.</c>, and a name with a dot in it
    /// at the text's end or before a slash, a colon, a question mark or a hash. Not such a name in the path of an address (<c>good.example/readme.md</c>).
    /// </summary>
    /// <param name="host">The link's host, in ASCII.</param>
    public static string? Other(string text, string host)
    {
        string seen = AsSeen(text);
        int lastLetter = LastLetter(seen);
        bool isInPath = false;
        for (int at = 0; at < seen.Length;)
        {
            int scheme = LinkAddress.SchemeLength(seen, at);
            if (scheme > 0)
            {
                at += scheme;
                int end = seen.AsSpan(at).IndexOfAny(HostEnds);
                string authority = WithoutEndMarks(end < 0 ? seen[at..] : seen.Substring(at, end));
                if (authority.Length > 0 && LinkAddress.HostOf(authority) is var read && read != host)
                {
                    return read ?? Shown(authority);
                }

                isInPath = authority.Length > 0;
                at = end < 0 ? seen.Length : at + end;
                continue;
            }

            int length = NameLength(seen, at);
            if (length == 0)
            {
                isInPath &= !char.IsWhiteSpace(seen[at]);
                at++;
                continue;
            }

            string name = seen.Substring(at, length).Trim('.', '-', '_');
            at += length;
            bool isWww = name.StartsWith(Www, StringComparison.OrdinalIgnoreCase);
            bool isAsHost = at > lastLetter || AfterHost.Contains(seen[at]);
            if (name.Contains('.', StringComparison.Ordinal) && (isWww || (isAsHost && !isInPath)))
            {
                string? named = LinkAddress.HostOf(name);
                if (named is null ? isWww || name.Contains(HiddenCharacters.Replacement) : named != host)
                {
                    return named ?? Shown(name);
                }

                isInPath |= named is not null;
            }
        }

        return null;
    }

    private static string Shown(string piece) => piece.Length <= MostShown ? piece : piece[..(char.IsHighSurrogate(piece[MostShown - 1]) ? MostShown - 1 : MostShown)];

    /// <summary>The ideographic full stop is a dot to whoever reads a host; its other forms are a plain dot or this one after the mapping.</summary>
    private static string AsSeen(string text) => text.Normalize(NormalizationForm.FormKC).Replace((char)0x3002, '.');

    private static int LastLetter(string text)
    {
        int last = text.Length - 1;
        while (last >= 0 && !char.IsLetterOrDigit(text[last]) && !char.IsLowSurrogate(text[last]))
        {
            last--;
        }

        return last;
    }

    /// <summary>How long the name at <paramref name="start"/> is, its dots with it. An address that begins inside it ends it.</summary>
    private static int NameLength(string text, int start)
    {
        int at = start;
        while (at < text.Length && Rune.TryGetRuneAt(text, at, out Rune rune) && IsInName(rune) && LinkAddress.SchemeLength(text, at) == 0)
        {
            at += rune.Utf16SequenceLength;
        }

        return at - start;
    }

    private static bool IsInName(Rune rune) => Rune.IsLetterOrDigit(rune) || rune.Value is '.' or '-' or '_' or HiddenCharacters.Replacement
        || Rune.GetUnicodeCategory(rune) is UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark;

    /// <summary>A sentence's or a bracket's end isn't the host's.</summary>
    private static string WithoutEndMarks(string authority)
    {
        string bare = authority.TrimEnd('.', ':', '*', '_', '~');
        return bare.StartsWith('[') ? bare : bare.TrimEnd(']', '.', ':');
    }
}
