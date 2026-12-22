using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Saffron.Core.Git;

namespace Saffron.Git;

/// <summary>Where one push URL goes: its host, lower case, with no user name or port; or a folder on this computer.</summary>
/// <param name="Address">For a remote with exactly one push URL, that URL's <see cref="PushUrls.Address"/>; otherwise null.</param>
/// <param name="Several">The remote pushes to more than one URL.</param>
internal sealed record PushWhere(string? Host, bool LocalFolder, PushAddress? Address = null, bool Several = false);

/// <summary>
/// Reads a push URL as <c>remote get-url --push</c> prints it (infosec over feature 0035, M-2 and L-4), by git's own rules: a
/// <c>&lt;transport&gt;::&lt;address&gt;</c> is a remote helper's; a URL has a scheme name (a letter, then letters, digits, <c>+</c>,
/// <c>-</c> or <c>.</c>) right before <c>://</c>, as git's <c>is_url</c> asks, and <c>file</c> is a local one; otherwise a colon before any
/// slash makes it ssh's <c>[user@]host:path</c>, and anything else is a local path. The URL is never logged or kept: only a host that is
/// plainly a host name or an address, in an authority with at most one <c>@</c>, is handed on.
/// </summary>
internal static partial class PushUrls
{
    private const string SchemeMark = "://";
    private const string HelperMark = "::";
    private const string FileScheme = "file";
    private const string ExtTransport = "ext";
    private const string SshScheme = "ssh";
    private static readonly string[] GitsOwnHelpers = ["http", "https", "ftp", "ftps"];

    /// <summary>
    /// The schemes git takes to the host in the address, compared as written, as git does. Any other, <c>HTTPS</c> among them, goes to the program
    /// <c>git-remote-&lt;scheme&gt;</c>, as <c>&lt;scheme&gt;::</c> does, which sends it where it likes: no host is named for it.
    /// </summary>
    private static readonly string[] GitsOwnSchemes = [.. GitsOwnHelpers, SshScheme, "git", "git+ssh", "ssh+git"];
    private const int MostHostCharacters = 253;
    private const int MostPort = 65535;

    public static PushWhere Where(string url)
    {
        ArgumentNullException.ThrowIfNull(url);
        if (url.Length == 0)
        {
            return new PushWhere(null, false);
        }

        if (Helper(url) is (string transport, string address))
        {
            // Only git's own helpers are known to go to the address: any other is a program of that name.
            return GitsOwnHelpers.Contains(transport) ? Where(address) : new PushWhere(null, false);
        }

        if (LocalPath(url) is not null)
        {
            return new PushWhere(null, true);
        }

        int scheme = SchemeEnd(url);
        if (scheme >= 0)
        {
            if (!GitsOwnSchemes.Contains(url[..scheme]))
            {
                return new PushWhere(null, false);
            }

            string rest = url[(scheme + SchemeMark.Length)..];
            int end = rest.IndexOfAny(['/', '?', '#']);
            return new PushWhere(HostOf(WithoutUser(end < 0 ? rest : rest[..end])), false);
        }

        string before = url[..url.IndexOf(':', StringComparison.Ordinal)];
        return new PushWhere(HostOf(WithoutUser(before)?.Trim('[', ']')), false);
    }

    /// <summary>
    /// The scheme, host, port and path of a push URL (feature 0036, AC-1), for a host adapter to read the repository from; any user name and
    /// password dropped. Null for a folder on this computer, a remote helper's URL (<c>ext::</c> and a scheme git does not know among them), a URL with a query or a
    /// fragment, one whose host is not plainly a host name or an address, whose authority holds more than one <c>@</c>, or whose port is
    /// not a port.
    /// </summary>
    public static PushAddress? Address(string url)
    {
        ArgumentNullException.ThrowIfNull(url);
        if (url.Length == 0 || Helper(url) is not null || LocalPath(url) is not null || url.IndexOfAny(['?', '#']) >= 0)
        {
            return null;
        }

        int scheme = SchemeEnd(url);
        if (scheme >= 0)
        {
            if (!GitsOwnSchemes.Contains(url[..scheme]))
            {
                return null;
            }

            string rest = url[(scheme + SchemeMark.Length)..];
            int slash = rest.IndexOf('/', StringComparison.Ordinal);
            string? authority = WithoutUser(slash < 0 ? rest : rest[..slash]);
            string path = slash < 0 ? string.Empty : rest[(slash + 1)..];
            return authority is null ? null : Address(url[..scheme], authority, path);
        }

        // git's scp-like form, [user@]host:path, which is ssh.
        int colon = url.IndexOf(':', StringComparison.Ordinal);
        string? host = WithoutUser(url[..colon]);
        return host is null ? null : Address(SshScheme, host, url[(colon + 1)..], scpLike: true);
    }

    /// <summary>The folder a local push URL names, as written (relative to where git runs, the work tree's top); null for any other URL.</summary>
    public static string? LocalPath(string url)
    {
        ArgumentNullException.ThrowIfNull(url);
        if (url.Length == 0)
        {
            return null;
        }

        if (Helper(url) is (string transport, string address))
        {
            return transport.Equals(ExtTransport, StringComparison.OrdinalIgnoreCase) ? null : LocalPath(address);
        }

        int scheme = SchemeEnd(url);
        if (scheme >= 0)
        {
            if (!url[..scheme].Equals(FileScheme, StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            // file:///path, or file://host/path, whose host git does not use.
            string rest = url[(scheme + SchemeMark.Length)..];
            string path = rest.StartsWith('/') ? rest : rest[Math.Max(rest.IndexOf('/', StringComparison.Ordinal), 0)..];
            return Uri.UnescapeDataString(path);
        }

        int colon = url.IndexOf(':', StringComparison.Ordinal);
        int slash = url.IndexOf('/', StringComparison.Ordinal);
        return colon < 0 || (slash >= 0 && slash < colon) ? url : null;
    }

    /// <summary>The command of an <c>ext::</c> URL, which git runs to push (when the user allowed the <c>ext</c> protocol); null for any other.</summary>
    public static string? ExtCommand(string url) =>
        Helper(url ?? throw new ArgumentNullException(nameof(url))) is (string transport, string address) && transport.Equals(ExtTransport, StringComparison.OrdinalIgnoreCase)
            ? address
            : null;

    /// <summary>
    /// Where the scheme of a URL ends (the index of its <c>://</c>), or -1 when the text is no URL: as git's <c>is_url</c>, only a scheme name
    /// right before <c>://</c> makes one (review of stream A1, Minor 6). <c>tools/r://x</c> is no URL but a local path.
    /// </summary>
    private static int SchemeEnd(string url)
    {
        int mark = url.IndexOf(SchemeMark, StringComparison.Ordinal);
        return mark > 0 && SchemeName().IsMatch(url[..mark]) ? mark : -1;
    }

    /// <summary>
    /// An authority with its user information dropped; null when it holds more than one <c>@</c> (review of stream A1, Minor 5): git, curl
    /// and ssh do not agree where such a host begins, so it names none Saffron trusts.
    /// </summary>
    private static string? WithoutUser(string authority)
    {
        int first = authority.IndexOf('@', StringComparison.Ordinal);
        int last = authority.LastIndexOf('@');
        return first != last ? null : authority[(last + 1)..];
    }

    /// <param name="authority">The host, an address in brackets, either with <c>:port</c>; the user name already dropped.</param>
    private static PushAddress? Address(string scheme, string authority, string path, bool scpLike = false)
    {
        string hostPart = authority;
        string? portText = null;
        int close = authority.StartsWith('[') ? authority.IndexOf(']', StringComparison.Ordinal) : -1;
        int colon = authority.IndexOf(':', close + 1);
        if (colon >= 0)
        {
            hostPart = authority[..colon];
            portText = authority[(colon + 1)..];
        }

        string? host = HostOf(hostPart);
        if (host is null || (portText is not null && (scpLike || !IsPort(portText))))
        {
            return null;
        }

        return new PushAddress(scheme, host, portText is null ? null : int.Parse(portText, CultureInfo.InvariantCulture), path);
    }

    private static bool IsPort(string text) =>
        text.Length is > 0 and <= 5 && text.All(char.IsAsciiDigit) && int.Parse(text, CultureInfo.InvariantCulture) is > 0 and <= MostPort;

    private static (string Transport, string Address)? Helper(string url)
    {
        int mark = url.IndexOf(HelperMark, StringComparison.Ordinal);
        return mark > 0 && Transport().IsMatch(url[..mark]) ? (url[..mark], url[(mark + HelperMark.Length)..]) : null;
    }

    /// <summary>A host name or address plainly written, lower case, the port dropped; null for anything else.</summary>
    private static string? HostOf(string? hostAndPort)
    {
        if (hostAndPort is null)
        {
            return null;
        }

        string host = hostAndPort.StartsWith('[')
            ? hostAndPort[..(hostAndPort.IndexOf(']', StringComparison.Ordinal) + 1)]
            : hostAndPort.Split(':')[0];
        // Infosec over feature 0036 (nit): ASCII before lower case, which would turn a Kelvin sign (U+212A) into "k".
        if (!Ascii.IsValid(host))
        {
            return null;
        }

        host = host.ToLowerInvariant();
        return host.Length is > 0 and <= MostHostCharacters && (HostName().IsMatch(host) || Address6().IsMatch(host)) ? host : null;
    }

    [GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9+.\-]*$", RegexOptions.CultureInvariant)]
    private static partial Regex Transport();

    /// <summary>git's <c>is_urlschemechar</c>: a letter first, then letters, digits, <c>+</c>, <c>-</c> or <c>.</c>.</summary>
    [GeneratedRegex(@"^[A-Za-z][A-Za-z0-9+.\-]*$", RegexOptions.CultureInvariant)]
    private static partial Regex SchemeName();

    [GeneratedRegex(@"^[a-z0-9]([a-z0-9_.\-]*[a-z0-9])?$", RegexOptions.CultureInvariant)]
    private static partial Regex HostName();

    [GeneratedRegex(@"^\[[0-9a-f:.]+\]$", RegexOptions.CultureInvariant)]
    private static partial Regex Address6();
}
