using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;
using Saffron.Contracts.Threads;

namespace Saffron.Core.Text;

/// <summary>
/// The one rule for an address in a reply that may be opened, and its one form (feature 0041, AC-6; infosec M-1). Browsers,
/// .NET and GTK can read the same text differently, so anything they could disagree about is refused, and what is left is
/// written one way: ASCII, the host in lower case and as <c>xn--</c>, the rest percent-encoded. Reading a canonical address
/// gives the same address, so whoever opens one checks it here again and compares.
/// </summary>
public static class LinkAddress
{
    public const int MostLength = 2048;

    private const string Http = "http://";
    private const string Https = "https://";
    private const string Punycode = "xn--";
    private const int HttpPort = 80;
    private const int HttpsPort = 443;
    private const int MostPortDigits = 5;
    private const int MostHostLength = 253;
    private const int MostLabelLength = 63;

    /// <summary>Printable ASCII that isn't kept as it is in a path, a query or a fragment: some reader would change it, or end the address there.</summary>
    private const string Encoded = "\"<>`{}|^'[]";

    /// <summary>The link to <paramref name="written"/>, its entities and escapes already decoded; null when it may not be opened.</summary>
    public static TextLink? Read(string written, string? title = null) => Read(written, title, MostLength);

    /// <param name="mostLength">In place of <see cref="MostLength"/>, for an address that isn't a reply's.</param>
    public static TextLink? Read(string written, string? title, int mostLength)
    {
        ArgumentNullException.ThrowIfNull(written);
        if (written.Length == 0 || written.Length > mostLength || !IsAllVisible(written) || SchemeOf(written) is not { } scheme)
        {
            return null;
        }

        int end = written.AsSpan(scheme.Length).IndexOfAny('/', '?', '#');
        string authority = end < 0 ? written[scheme.Length..] : written.Substring(scheme.Length, end);
        if (!TryAuthority(authority, scheme == Https ? HttpsPort : HttpPort, out string? host, out string? readable, out string port))
        {
            return null;
        }

        string rest = end < 0 ? string.Empty : Rest(written[(scheme.Length + end)..]);
        string address = scheme + host + port + rest;

        // A second line, which no known input reaches: what was built from checked parts must be read by .NET as the same host with
        // no user name, or the rule above has a hole.
        return address.Length <= mostLength && Uri.TryCreate(address, UriKind.Absolute, out Uri? uri) && uri.UserInfo.Length == 0 && uri.IdnHost == host.Trim('[', ']')
            ? new TextLink(address, host, readable == host ? null : readable, title)
            {
                Port = port.Length == 0 ? null : int.Parse(port.AsSpan(1), CultureInfo.InvariantCulture),
                IsEncrypted = scheme == Https,
                IsLocal = IsLocal(host),
            }
            : null;
    }

    /// <summary>The host that <paramref name="text"/>, shown for <paramref name="link"/>, names beside the link's own; null when it names none (AC-12).</summary>
    internal static string? OtherHost(TextLink link, string text)
    {
        // A text that is the address itself names the host it leads to, whatever its path and query hold.
        return text == link.Address || Read(text)?.Address == link.Address ? null : NamedHosts.Other(text, link);
    }

    /// <summary>The host of an address's part before its path, in ASCII; null when the rule refuses it.</summary>
    internal static string? HostOf(string authority) =>
        TryAuthority(authority, defaultPort: 0, out string? host, out _, out _) ? host : null;

    /// <summary>
    /// This computer or the local network, told from the text alone (AC-11): localhost, a name in <c>.local</c> or without a dot, and the
    /// loopback, unspecified, private and link-local addresses. A public name can lead to such an address too; no one is asked.
    /// </summary>
    private static bool IsLocal(string host)
    {
        if (!IPAddress.TryParse(host, out IPAddress? address))
        {
            return !host.Contains('.', StringComparison.Ordinal) || host.EndsWith(".local", StringComparison.Ordinal) || host.EndsWith(".localhost", StringComparison.Ordinal);
        }

        address = address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address;
        if (address.AddressFamily == AddressFamily.InterNetworkV6)
        {
            return IPAddress.IsLoopback(address) || address.Equals(IPAddress.IPv6Any) || address.IsIPv6LinkLocal || address.IsIPv6UniqueLocal;
        }

        byte[] parts = address.GetAddressBytes();
        return parts is [0 or 10 or 127, ..] or [172, >= 16 and <= 31, ..] or [192, 168, ..] or [169, 254, ..];
    }

    /// <summary>Whether <paramref name="text"/> begins as an <c>http</c> or <c>https</c> address at <paramref name="at"/>, and how long that beginning is.</summary>
    internal static int SchemeLength(string text, int at) =>
        string.Compare(text, at, Https, 0, Https.Length, StringComparison.OrdinalIgnoreCase) == 0 ? Https.Length
        : string.Compare(text, at, Http, 0, Http.Length, StringComparison.OrdinalIgnoreCase) == 0 ? Http.Length : 0;

    private static string? SchemeOf(string written) => SchemeLength(written, 0) switch
    {
        0 => null,
        int length => length == Https.Length ? Https : Http,
    };

    /// <summary>No backslash, white space, control, bidirectional or invisible character, and no broken surrogate.</summary>
    private static bool IsAllVisible(string written)
    {
        bool hasBase = false;
        foreach (Rune rune in written.EnumerateRunes())
        {
            if (rune.Value is '\\' or HiddenCharacters.Replacement || Rune.IsWhiteSpace(rune) || HiddenCharacters.IsHidden(rune, hasBase))
            {
                return false;
            }

            hasBase = true;
        }

        return true;
    }

    private static bool TryAuthority(string authority, int defaultPort, [NotNullWhen(true)] out string? host, [NotNullWhen(true)] out string? readable, out string port)
    {
        (host, readable, port) = (null, null, string.Empty);
        // A second line: IsLabel refuses an at sign too, also one the mapping made. Here it is refused before anything splits at a colon,
        // so no user name is ever taken for a host.
        if (authority.Length == 0 || authority.AsSpan().IndexOfAny('@', '%') >= 0)
        {
            return false;
        }

        int hostEnd = authority[0] == '[' ? authority.IndexOf(']', StringComparison.Ordinal) + 1 : authority.IndexOf(':', StringComparison.Ordinal);
        if (hostEnd == 0)
        {
            return false;
        }

        hostEnd = hostEnd < 0 ? authority.Length : hostEnd;
        if (hostEnd < authority.Length)
        {
            string digits = authority[(hostEnd + 1)..];
            if (authority[hostEnd] != ':' || digits.Length is 0 or > MostPortDigits || !digits.All(char.IsAsciiDigit)
                || int.Parse(digits, CultureInfo.InvariantCulture) is not (> 0 and <= ushort.MaxValue and int number))
            {
                return false;
            }

            port = number == defaultPort ? string.Empty : string.Create(CultureInfo.InvariantCulture, $":{number}");
        }

        // Before the mapping and .NET read it, whose work grows with the name: a link's text can name one of any length.
        if (hostEnd > MostHostLength)
        {
            return false;
        }

        string name = authority[..hostEnd];
        return name[0] == '[' ? TryVersion6(name, out host, out readable) : TryName(name, out host, out readable);
    }

    private static bool TryVersion6(string name, [NotNullWhen(true)] out string? host, [NotNullWhen(true)] out string? readable)
    {
        bool isAddress = IPAddress.TryParse(name.AsSpan(1, name.Length - 2), out IPAddress? address) && address.AddressFamily == AddressFamily.InterNetworkV6;
        host = readable = isAddress ? $"[{address}]" : null;
        return isAddress;
    }

    private static bool TryName(string name, [NotNullWhen(true)] out string? host, [NotNullWhen(true)] out string? readable)
    {
        (host, readable) = (null, null);
        string ascii;
        string unicode;
        try
        {
            // A plain ASCII name isn't mapped, only lowered: the mapping refuses some names that are in use.
            IdnMapping mapping = new();
            ascii = Ascii.IsValid(name) ? name.ToLowerInvariant() : mapping.GetAscii(name).ToLowerInvariant();
            unicode = ascii.Contains(Punycode, StringComparison.Ordinal) ? mapping.GetUnicode(ascii) : ascii;
            // A second line for the readable form alone: where decoding and encoding disagree, it would name another host than the one opened.
            if (unicode != ascii && !string.Equals(mapping.GetAscii(unicode), ascii, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
        }
        catch (ArgumentException)
        {
            return false;
        }

        // The name as written was looked at already, but an xn-- one is plain ASCII there: only its readable form shows a joiner or
        // another character no one sees, and the round trip accepts those the scripts' rules allow. So this look is needed by itself.
        string[] labels = ascii.Split('.');
        if (ascii.Length > MostHostLength || !IsAllVisible(unicode) || !labels.All(IsLabel) || !IsReadable(labels, unicode.Split('.'))
            || (IsNumber(labels[^1]) && !IsPlainVersion4(labels)))
        {
            return false;
        }

        (host, readable) = (ascii, unicode);
        return true;
    }

    /// <summary>Whether every <c>xn--</c> label was decoded, each by itself. This machine's mapping throws for one that can't be; one that leaves it as it was is caught here.</summary>
    private static bool IsReadable(string[] labels, string[] readable) => labels.Length == readable.Length
        && labels.Zip(readable).All(pair => !pair.First.StartsWith(Punycode, StringComparison.Ordinal) || pair.First != pair.Second);

    /// <summary>Checked after the name was mapped: a full-width slash or at sign has become a plain one by then.</summary>
    private static bool IsLabel(string label) => label.Length is > 0 and <= MostLabelLength && label.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_');

    /// <summary>A browser reads a name whose last part is a number (<c>2130706433</c>, <c>0x7f.1</c>) as an IPv4 address.</summary>
    private static bool IsNumber(string label) => label.All(char.IsAsciiDigit)
        || (label.StartsWith("0x", StringComparison.Ordinal) && label.Skip(2).All(char.IsAsciiHexDigit));

    private static bool IsPlainVersion4(string[] labels) => labels.Length == 4
        && labels.All(label => label.Length <= 3 && label.All(char.IsAsciiDigit) && (label.Length == 1 || label[0] != '0') && int.Parse(label, CultureInfo.InvariantCulture) <= byte.MaxValue);

    private static string Rest(string rest)
    {
        int pathEnd = rest.AsSpan().IndexOfAny('?', '#');
        string path = pathEnd < 0 ? rest : rest[..pathEnd];
        return WithoutDots(Encode(path)) + (pathEnd < 0 ? string.Empty : Encode(rest[pathEnd..]));
    }

    private static string Encode(string text)
    {
        StringBuilder encoded = new(text.Length);
        bool inFragment = false;
        Span<byte> bytes = stackalloc byte[4];
        int index = 0;
        foreach (Rune rune in text.EnumerateRunes())
        {
            char c = rune.IsAscii ? (char)rune.Value : '\0';
            bool keep = c != '\0' && !Encoded.Contains(c, StringComparison.Ordinal) && !(c == '#' && inFragment)
                && (c != '%' || (index + 2 < text.Length && char.IsAsciiHexDigit(text[index + 1]) && char.IsAsciiHexDigit(text[index + 2])));
            inFragment |= c == '#';
            index += rune.Utf16SequenceLength;
            if (keep)
            {
                encoded.Append(c);
                continue;
            }

            foreach (byte value in bytes[..rune.EncodeToUtf8(bytes)])
            {
                encoded.Append(CultureInfo.InvariantCulture, $"%{value:X2}");
            }
        }

        return encoded.ToString();
    }

    /// <summary>The path with its <c>.</c> and <c>..</c> parts worked out, as a browser does before it asks for it. An empty path becomes <c>/</c>.</summary>
    private static string WithoutDots(string path)
    {
        string[] parts = path.Length == 0 ? [string.Empty] : path[1..].Split('/');
        List<string> kept = [];
        for (int index = 0; index < parts.Length; index++)
        {
            string plain = parts[index].Replace("%2e", ".", StringComparison.OrdinalIgnoreCase);
            if (plain == ".." && kept.Count > 0)
            {
                kept.RemoveAt(kept.Count - 1);
            }

            if (plain is not ("." or ".."))
            {
                kept.Add(parts[index]);
            }
            else if (index == parts.Length - 1)
            {
                kept.Add(string.Empty);
            }
        }

        return "/" + string.Join('/', kept);
    }
}
