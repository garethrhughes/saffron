using Saffron.Core.Git;
using Saffron.Core.PullRequests;

namespace Saffron.Hosts.GitHub;

/// <summary>
/// Reads the owner and repository from the push address as <c>Saffron.Git</c> read it (feature 0036, AC-1; ADR 0076, point 2): its
/// scheme, its lower-case ASCII host, its port and its path, with any user name already dropped. The host must be exactly
/// <c>github.com</c>; anything else is another host's. On GitHub.com, a scheme other than https or ssh, any port, or a path that is not
/// exactly <c>owner/repo</c> (a trailing <c>/</c> and then <c>.git</c> dropped) with names that pass the rules is <see cref="NoRepository"/>.
/// </summary>
internal static class GitHubAddress
{
    private const string GitSuffix = ".git";
    private const string HttpsScheme = "https";
    private const string SshScheme = "ssh";

    public static AddressRecognition Recognise(PushAddress address)
    {
        ArgumentNullException.ThrowIfNull(address);
        if (!string.Equals(address.Host, GitHubApi.Host, StringComparison.Ordinal))
        {
            return new NotThisHost();
        }

        bool plain = address.Scheme is HttpsScheme or SshScheme && address.Port is null;
        return plain ? FromPath(address.Path ?? "") : new NoRepository();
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
}
