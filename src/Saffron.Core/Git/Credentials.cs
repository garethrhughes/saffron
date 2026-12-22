using Saffron.Contracts.Common;

namespace Saffron.Core.Git;

/// <summary>
/// What Saffron asks the user's git credential helper for (feature 0036, AC-2; ADR 0076, point 3): an https credential for one host and,
/// when the user's <c>credential.useHttpPath</c> asks for it, one repository. Git passes the path to a helper only then. Neither part
/// is ever logged.
/// </summary>
/// <param name="Host">A plain host name, lower case (for example <c>github.com</c>). Anything else is refused before git runs.</param>
/// <param name="Path">
/// The repository's path on that host, as <c>owner/repo.git</c>: letters, digits, <c>.</c>, <c>_</c>, <c>-</c> and <c>/</c> between
/// non-empty parts, none of them <c>.</c> or <c>..</c>. Anything else is refused before git runs.
/// </param>
public sealed record CredentialRequest(string Host, string Path);

/// <summary>What asking git for a credential came to (feature 0036, AC-2).</summary>
public abstract record CredentialFill;

/// <summary>
/// The helper gave a password (the token) for the host asked about, over https. Only the password is kept: the user name, the expiry
/// and any refresh token are dropped. The caller holds it for one action and then lets it go (ADR 0076, point 3).
/// </summary>
public sealed record CredentialFound(SecretText Token) : CredentialFill;

/// <summary>No credential was taken.</summary>
/// <param name="Code">One of <see cref="CredentialCodes"/> other than <see cref="CredentialCodes.Found"/>.</param>
public sealed record CredentialNotFound(string Code) : CredentialFill;

/// <summary>The outcomes of <c>git credential fill</c> (feature 0036, AC-2). Fixed codes, safe to log.</summary>
public static class CredentialCodes
{
    /// <summary>The helper gave a token for the host asked about.</summary>
    public const string Found = "found";

    /// <summary>No helper is set, or none had a credential: git would have had to ask in a terminal, which it may not.</summary>
    public const string None = "none";

    /// <summary>
    /// A helper failed or told git to stop, or answered for another host or protocol, or with no password, or with a reply Saffron
    /// cannot read. Nothing it gave is taken.
    /// </summary>
    public const string HelperFailed = "helper_failed";

    /// <summary>Git and its helper ran past the limit and were killed, with every process they started.</summary>
    public const string TimedOut = "timed_out";

    /// <summary>The caller cancelled; git and its helper were killed.</summary>
    public const string Cancelled = "cancelled";

    /// <summary>
    /// The repository's configuration is one Saffron's git refuses, its worktree link was rewritten, or a helper, include or
    /// configuration file it would use is inside the work tree, which an agent can write (ADR 0075's amendment, point 8).
    /// </summary>
    public const string RepositoryUnsupported = "repository_unsupported";

    /// <summary>Git, or the program that starts it in a session of its own, cannot be run.</summary>
    public const string GitUnavailable = "git_unavailable";

    /// <summary>The place or the request is not one Saffron would hand to git: git was not run.</summary>
    public const string InvalidRequest = "invalid_request";
}
