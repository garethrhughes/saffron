using System.Buffers;
using System.Globalization;
using System.Text;
using Saffron.Contracts.Threads;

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

    /// <summary>The longest piece that is normalised at once: longer than any host.</summary>
    public const int MostAtOnce = 256;

    public const string Www = "www.";

    /// <summary>What ends a host in a text: what ends it in an address, the slashes that only look like one, and the marks around it.</summary>
    private static readonly SearchValues<char> HostEnds = SearchValues.Create("/?#\\()<>{}\"'`,;!| \t\n\u00ab\u00bb\u2018\u2019\u201c\u201d\u2044\u2215\u29f8");

    /// <summary>After a dotted name, these say that it is a host.</summary>
    private static readonly SearchValues<char> AfterHost = SearchValues.Create("/:?#\\\u2044\u2215\u29f8");

    /// <summary>
    /// Looked for: anything after <c>http://</c> or <c>https://</c>, any name that begins with <c>www.</c>, and a name with a dot in it
    /// at the text's end or before a slash, a colon, a question mark or a hash. Not such a name in the path of an address (<c>good.example/readme.md</c>),
    /// nor a file's name that the address ends in (<see cref="NamedFiles"/>). A leading <c>www.</c> makes no other host.
    /// </summary>
    public static string? Other(string text, TextLink link)
    {
        string host = WithoutWww(link.Host);
        string seen = AsSeen(text);
        NamedFiles files = new(link.Address);
        int lastLetter = LastLetter(seen);
        bool isInPath = false;
        for (int at = files.PathLength(seen); at < seen.Length;)
        {
            int scheme = LinkAddress.SchemeLength(seen, at);
            if (scheme > 0)
            {
                at += scheme;
                int end = seen.AsSpan(at).IndexOfAny(HostEnds);
                string authority = WithoutEndMarks(end < 0 ? seen[at..] : seen.Substring(at, end));
                if (authority.Length > 0 && LinkAddress.HostOf(authority) is var read && (read is null || WithoutWww(read) != host))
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
                at += Math.Max(DotsLength(seen, at), 1);
                continue;
            }

            int start = at;
            string name = seen.Substring(at, length).Trim('.', '-', '_');
            at += length;
            bool isWww = name.StartsWith(Www, StringComparison.OrdinalIgnoreCase);
            bool isAsHost = at > lastLetter || AfterHost.Contains(seen[at]);
            if (name.Contains('.', StringComparison.Ordinal) && (isWww || (isAsHost && !isInPath && !files.IsFile(seen, start, length))))
            {
                // Not a full check of a name that is no host: only www. and a replaced character warn then. Any other is prose (1.2.3).
                string? named = LinkAddress.HostOf(name);
                if (named is null ? isWww || name.Contains(HiddenCharacters.Replacement) : WithoutWww(named) != host)
                {
                    return named ?? Shown(name);
                }

                isInPath |= named is not null;
            }
        }

        return null;
    }

    /// <summary>One <c>www.</c> less, where what is left is still a name with a dot: <c>www.com</c> isn't <c>com</c>.</summary>
    private static string WithoutWww(string host) =>
        host.StartsWith(Www, StringComparison.Ordinal) && host.IndexOf('.', Www.Length) >= 0 ? host[Www.Length..] : host;

    private static string Shown(string piece) => piece.Length <= MostShown ? piece : piece[..(char.IsHighSurrogate(piece[MostShown - 1]) ? MostShown - 1 : MostShown)];

    /// <summary>The ideographic full stop is a dot to whoever reads a host; its other forms are a plain dot or this one after the mapping.</summary>
    private static string AsSeen(string text) => string.Concat(Pieces(text).Select(piece => piece.Normalize(NormalizationForm.FormKC))).Replace((char)0x3002, '.');

    /// <summary>
    /// <paramref name="text"/> in pieces to normalise, each at most <see cref="MostAtOnce"/> long: that puts marks in order, and its cost
    /// grows with the square of a run of them (AC-4). A piece ends before a plain ASCII character where it has one, which never joins what
    /// is before it, so the pieces give what the whole gives. Only within a longer run without one may a mark be left unjoined.
    /// </summary>
    internal static IEnumerable<string> Pieces(string text)
    {
        for (int start = 0, end; start < text.Length; start = end)
        {
            end = Math.Min(start + MostAtOnce, text.Length);
            if (end == text.Length)
            {
                yield return text[start..];
                yield break;
            }

            int whole = end;
            while (end > start && !char.IsAscii(text[end]))
            {
                end--;
            }

            end = end > start ? end : char.IsLowSurrogate(text[whole]) ? whole - 1 : whole;
            yield return text[start..end];
        }
    }

    private static int LastLetter(string text)
    {
        int last = text.Length - 1;
        while (last >= 0 && !char.IsLetterOrDigit(text[last]) && !char.IsLowSurrogate(text[last]))
        {
            last--;
        }

        return last;
    }

    /// <summary>How long the name at <paramref name="start"/> is, its dots with it. An address that begins inside it ends it, and so do two dots in a row (<c>to...good.example</c>).</summary>
    private static int NameLength(string text, int start)
    {
        int at = start;
        while (at < text.Length && Rune.TryGetRuneAt(text, at, out Rune rune) && IsInName(rune) && DotsLength(text, at) < 2 && LinkAddress.SchemeLength(text, at) == 0)
        {
            at += rune.Utf16SequenceLength;
        }

        return at - start;
    }

    private static int DotsLength(string text, int start)
    {
        int at = start;
        while (at < text.Length && text[at] == '.')
        {
            at++;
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
