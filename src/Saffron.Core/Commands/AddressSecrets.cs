using System.Buffers;

namespace Saffron.Core.Commands;

/// <summary>
/// ADR 0081: the user name and password an address can hold (<c>scheme://user:password@host</c>), which git keeps in a
/// repository's settings and, for a pull from an address, in its reflog. Known as git and curl read an address: what stands
/// before the last <c>@</c> of the part between <c>://</c> and the first <c>/</c>, <c>?</c>, <c>#</c> or white space. A quote ends
/// nothing: git sends a password that holds one as it stands (seen with git 2.53.0). In bytes: a reflog's names need not be UTF-8.
/// </summary>
public static class AddressSecrets
{
    private static readonly SearchValues<byte> HostEnds = SearchValues.Create("/?# \t\r\n\f\v"u8);

    /// <summary>What every address with a scheme has: a text without it holds none.</summary>
    public static ReadOnlySpan<byte> SchemeEnd => "://"u8;

    /// <summary>Whether <paramref name="text"/> has an address with a user name or a password.</summary>
    public static bool Holds(ReadOnlySpan<byte> text) => Next(text, out _, out _);

    /// <summary>
    /// The content of a reflog with every address in a message (after a line's first tab) without its user name and password;
    /// null when none has any. Ids, names, times and lines stay as they are.
    /// </summary>
    public static byte[]? OfReflog(ReadOnlySpan<byte> reflog)
    {
        ArrayBufferWriter<byte>? kept = null;
        int copied = 0;
        for (int start = 0; start < reflog.Length;)
        {
            int length = reflog[start..].IndexOf((byte)'\n');
            int end = length < 0 ? reflog.Length : start + length;
            int tab = reflog[start..end].IndexOf((byte)'\t');
            for (int at = tab < 0 ? end : start + tab + 1; Next(reflog[at..end], out int from, out int to); at += to)
            {
                kept ??= new ArrayBufferWriter<byte>(reflog.Length);
                kept.Write(reflog[copied..(at + from)]);
                copied = at + to;
            }

            start = end + 1;
        }

        if (kept is null)
        {
            return null;
        }

        kept.Write(reflog[copied..]);
        return kept.WrittenSpan.ToArray();
    }

    /// <summary>Where the first user name and password in <paramref name="text"/> start, and end after their <c>@</c>.</summary>
    private static bool Next(ReadOnlySpan<byte> text, out int from, out int to)
    {
        from = 0;
        to = 0;
        for (int at = 0; text[at..].IndexOf(SchemeEnd) is >= 0 and int scheme;)
        {
            from = at + scheme + SchemeEnd.Length;
            int length = text[from..].IndexOfAny(HostEnds);
            int user = (length < 0 ? text[from..] : text.Slice(from, length)).LastIndexOf((byte)'@');
            if (user >= 0)
            {
                to = from + user + 1;
                return true;
            }

            at = from;
        }

        return false;
    }
}
