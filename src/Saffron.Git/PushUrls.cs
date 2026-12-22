using System.Text.RegularExpressions;
using Saffron.Core.Git;

namespace Saffron.Git;

/// <summary>Where one push URL goes: its host, lower case, with no user name or port; or a folder on this computer.</summary>
/// <param name="Address">For a remote with exactly one push URL, that URL's <see cref="PushUrls.Address"/>; otherwise null.</param>
internal sealed record PushWhere(string? Host, bool LocalFolder, PushAddress? Address = null);

/// <summary>
/// Reads a push URL as <c>remote get-url --push</c> prints it (infosec over feature 0035, M-2 and L-4), by git's own rules: a
/// <c>&lt;transport&gt;::&lt;address&gt;</c> is a remote helper's; a URL with <c>://</c> has a scheme, <c>file</c> a local one; otherwise a
/// colon before any slash makes it ssh's <c>[user@]host:path</c>, and anything else is a local path. The URL is never logged or kept:
/// only a host that is plainly a host name or an address is handed on.
/// </summary>
internal static partial class PushUrls
{
    private const string SchemeMark = "://";
    private const string HelperMark = "::";
    private const string FileScheme = "file";
    private const string ExtTransport = "ext";
    private const int MostHostCharacters = 253;

    public static PushWhere Where(string url)
    {
        ArgumentNullException.ThrowIfNull(url);
        if (url.Length == 0)
        {
            return new PushWhere(null, false);
        }
        if (Helper(url) is (string transport, string address))
        {
            return transport.Equals(ExtTransport, StringComparison.OrdinalIgnoreCase) ? new PushWhere(null, false) : Where(address);
        }

        if (LocalPath(url) is not null)
        {
            return new PushWhere(null, true);
        }

        int scheme = url.IndexOf(SchemeMark, StringComparison.Ordinal);
        if (scheme >= 0)
        {
            string rest = url[(scheme + SchemeMark.Length)..];
            int end = rest.IndexOfAny(['/', '?', '#']);
            string authority = end < 0 ? rest : rest[..end];
            return new PushWhere(HostOf(authority[(authority.LastIndexOf('@') + 1)..]), false);
        }

        string before = url[..url.IndexOf(':', StringComparison.Ordinal)];
        return new PushWhere(HostOf(before[(before.LastIndexOf('@') + 1)..].Trim('[', ']')), false);
    }

    /// <summary>
    /// The scheme, host, port and path of a push URL (feature 0036, AC-1), for a host adapter to read the repository from; any user name and
    /// password dropped. Null for a folder on this computer, a remote helper's URL (<c>ext::</c> among them), a URL with a query or a
    /// fragment, one whose host is not plainly a host name or an address, or whose port is not a port.
    /// </summary>
    public static PushAddress? Address(string url)
    {
        ArgumentNullException.ThrowIfNull(url);
        if (url.Length == 0 || Helper(url) is not null || LocalPath(url) is not null || url.IndexOfAny(['?', '#']) >= 0)
        {
            return null;
        }

        int scheme = url.IndexOf(SchemeMark, StringComparison.Ordinal);
        if (scheme >= 0)
        {
            string rest = url[(scheme + SchemeMark.Length)..];
            int slash = rest.IndexOf('/', StringComparison.Ordinal);
            string authority = slash < 0 ? rest : rest[..slash];
            string path = slash < 0 ? string.Empty : rest[(slash + 1)..];
            return Address(url[..scheme].ToLowerInvariant(), authority[(authority.LastIndexOf('@') + 1)..], path);
        }

        // git's scp-like form, [user@]host:path, which is ssh.
        int colon = url.IndexOf(':', StringComparison.Ordinal);
        string before = url[..colon];
        return Address(SshScheme, before[(before.LastIndexOf('@') + 1)..], url[(colon + 1)..], scpLike: true);
    }

    private const string SshScheme = "ssh";
    private const int MostPort = 65535;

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
        if (!Transport().IsMatch(scheme) || host is null || (portText is not null && (scpLike || !IsPort(portText))))
        {
            return null;
        }

        return new PushAddress(scheme, host, portText is null ? null : int.Parse(portText, System.Globalization.CultureInfo.InvariantCulture), path);
    }

    private static bool IsPort(string text) =>
        text.Length is > 0 and <= 5 && text.All(char.IsAsciiDigit) && int.Parse(text, System.Globalization.CultureInfo.InvariantCulture) is > 0 and <= MostPort;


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

        int scheme = url.IndexOf(SchemeMark, StringComparison.Ordinal);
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

    private static (string Transport, string Address)? Helper(string url)
    {
        int mark = url.IndexOf(HelperMark, StringComparison.Ordinal);
        return mark > 0 && Transport().IsMatch(url[..mark]) ? (url[..mark], url[(mark + HelperMark.Length)..]) : null;
    }

    /// <summary>A host name or address plainly written, lower case, the port dropped; null for anything else.</summary>
    private static string? HostOf(string hostAndPort)
    {
        string host = hostAndPort.StartsWith('[')
            ? hostAndPort[..(hostAndPort.IndexOf(']', StringComparison.Ordinal) + 1)]
            : hostAndPort.Split(':')[0];
        host = host.ToLowerInvariant();
        return host.Length is > 0 and <= MostHostCharacters && (HostName().IsMatch(host) || Address6().IsMatch(host)) ? host : null;
    }

    [GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9+.\-]*$", RegexOptions.CultureInvariant)]
    private static partial Regex Transport();

    [GeneratedRegex(@"^[a-z0-9]([a-z0-9_.\-]*[a-z0-9])?$", RegexOptions.CultureInvariant)]
    private static partial Regex HostName();

    [GeneratedRegex(@"^\[[0-9a-f:.]+\]$", RegexOptions.CultureInvariant)]
    private static partial Regex Address6();
}
