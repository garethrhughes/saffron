using Saffron.Core.PullRequests;

namespace Saffron.Hosts.GitHub;

/// <summary>
/// Reads the owner and repository from the effective push URL, held in memory only (feature 0036, AC-1; ADR 0076, point 2). The
/// forms are <c>https://github.com/o/r(.git)</c>, <c>ssh://git@github.com/o/r(.git)</c> and <c>git@github.com:o/r(.git)</c>, with a
/// trailing <c>/</c> dropped. The host must be exactly <c>github.com</c> after lower-casing; anything else is another host's. On
/// GitHub.com, a port, another scheme, a query, extra path parts or a name that breaks the rules is <see cref="NoRepository"/>.
/// </summary>
internal static class GitHubAddress
{
    private const string GitSuffix = ".git";

    public static AddressRecognition Recognise(string? pushAddress)
    {
        if (string.IsNullOrEmpty(pushAddress) || pushAddress.Any(character => char.IsControl(character) || char.IsWhiteSpace(character) || character == '\\'))
        {
            return ParsedHostIsGitHub(pushAddress) ? new NoRepository() : new NotThisHost();
        }

        int scheme = pushAddress.IndexOf("://", StringComparison.Ordinal);
        return scheme < 0 ? RecogniseScp(pushAddress) : RecogniseUrl(pushAddress);
    }

    /// <summary>A URL with a scheme: only https and ssh, on the default port, with no query or fragment.</summary>
    private static AddressRecognition RecogniseUrl(string pushAddress)
    {
        if (!Uri.TryCreate(pushAddress, UriKind.Absolute, out Uri? uri) || !IsGitHub(uri.IdnHost))
        {
            return new NotThisHost();
        }

        bool https = uri.Scheme == Uri.UriSchemeHttps && uri.IsDefaultPort && !HasExplicitPort(pushAddress);
        bool ssh = uri.Scheme == "ssh" && !HasExplicitPort(pushAddress);
        if ((!https && !ssh) || uri.Query.Length > 0 || uri.Fragment.Length > 0)
        {
            return new NoRepository();
        }

        // The raw path, not Uri's: Uri folds dot segments and unescapes, and a name with either is refused anyway.
        string rawPath = RawPath(pushAddress);
        return rawPath.StartsWith('/') ? FromPath(rawPath[1..]) : new NoRepository();
    }

    /// <summary>The scp form, <c>[user@]github.com:owner/repo(.git)</c>.</summary>
    private static AddressRecognition RecogniseScp(string pushAddress)
    {
        int colon = pushAddress.IndexOf(':', StringComparison.Ordinal);
        int slash = pushAddress.IndexOf('/', StringComparison.Ordinal);
        if (colon <= 0 || (slash >= 0 && slash < colon))
        {
            return new NotThisHost();
        }

        string userAndHost = pushAddress[..colon];
        int at = userAndHost.LastIndexOf('@');
        string host = at < 0 ? userAndHost : userAndHost[(at + 1)..];
        if (!IsGitHub(host))
        {
            return new NotThisHost();
        }

        return at == 0 ? new NoRepository() : FromPath(pushAddress[(colon + 1)..]);
    }

    /// <summary><c>owner/repo</c>, with a trailing <c>/</c> and then <c>.git</c> dropped, and nothing more.</summary>
    private static AddressRecognition FromPath(string path)
    {
        if (path.EndsWith('/'))
        {
            path = path[..^1];
        }

        if (path.EndsWith(GitSuffix, StringComparison.Ordinal))
        {
            path = path[..^GitSuffix.Length];
        }

        string[] parts = path.Split('/');
        if (parts.Length != 2 || !GitHubNames.IsOwner(parts[0]) || !GitHubNames.IsRepositoryName(parts[1]))
        {
            return new NoRepository();
        }

        return new RepositoryRecognised(new PullRequestRepository(GitHubApi.Host, parts[0], parts[1]));
    }

    private static bool IsGitHub(string host) => string.Equals(host.ToLowerInvariant(), GitHubApi.Host, StringComparison.Ordinal);

    /// <summary>The authority's own text has a <c>:port</c>, whatever the port: even <c>:443</c> is not the plain form.</summary>
    private static bool HasExplicitPort(string pushAddress)
    {
        string authority = Authority(pushAddress);
        int at = authority.LastIndexOf('@');
        return authority[(at + 1)..].Contains(':', StringComparison.Ordinal);
    }

    private static string Authority(string pushAddress)
    {
        int start = pushAddress.IndexOf("://", StringComparison.Ordinal) + 3;
        int end = pushAddress.IndexOfAny(['/', '?', '#'], start);
        return end < 0 ? pushAddress[start..] : pushAddress[start..end];
    }

    private static string RawPath(string pushAddress)
    {
        int start = pushAddress.IndexOf("://", StringComparison.Ordinal) + 3;
        int slash = pushAddress.IndexOf('/', start);
        return slash < 0 ? "" : pushAddress[slash..];
    }

    /// <summary>For an address with a space or control character: is its host still GitHub.com, so it is ours to refuse?</summary>
    private static bool ParsedHostIsGitHub(string? pushAddress)
    {
        if (string.IsNullOrEmpty(pushAddress))
        {
            return false;
        }

        int scheme = pushAddress.IndexOf("://", StringComparison.Ordinal);
        string authority = scheme < 0 ? pushAddress.Split(':')[0] : Authority(pushAddress);
        int at = authority.LastIndexOf('@');
        string host = authority[(at + 1)..].Split(':')[0];
        return IsGitHub(host);
    }
}
