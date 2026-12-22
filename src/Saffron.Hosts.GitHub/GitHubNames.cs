using System.Text.RegularExpressions;
using Saffron.Core.Git;
using Saffron.Core.PullRequests;

namespace Saffron.Hosts.GitHub;

/// <summary>
/// The strict rules for every part of a request's address (feature 0036, AC-1 and AC-4): an owner, a repository, a branch, a commit
/// and a number. A part that breaks them is never sent. A refusal names the rule, never the value.
/// </summary>
internal static partial class GitHubNames
{
    [GeneratedRegex("^[A-Za-z0-9](?:[A-Za-z0-9-]{0,38})$")]
    private static partial Regex OwnerPattern();

    [GeneratedRegex("^[A-Za-z0-9._-]{1,100}$")]
    private static partial Regex RepositoryPattern();

    [GeneratedRegex("^(?:[0-9a-f]{40}|[0-9a-f]{64})$")]
    private static partial Regex CommitPattern();

    public static bool IsOwner(string? owner) => owner is not null && OwnerPattern().IsMatch(owner);

    public static bool IsRepositoryName(string? name) => name is not null && name is not "." and not ".." && RepositoryPattern().IsMatch(name);

    public static bool IsCommit(string? commit) => commit is not null && CommitPattern().IsMatch(commit);

    /// <summary>5b's rule for a name a push carries (<c>GitCommands.IsPushName</c>): git's ref-name rules and no leading <c>+</c>.</summary>
    public static bool IsBranch(string? branch) => WorktreeBranches.IsValid(branch) && !branch!.StartsWith('+');

    public static void CheckRepository(PullRequestRepository repository)
    {
        ArgumentNullException.ThrowIfNull(repository);
        if (repository.Host != GitHubApi.Host || !IsOwner(repository.Owner) || !IsRepositoryName(repository.Name))
        {
            throw new ArgumentException("The repository is not a GitHub.com owner and name Saffron accepts.", nameof(repository));
        }
    }

    public static void CheckBranch(string branch)
    {
        if (!IsBranch(branch))
        {
            throw new ArgumentException("The branch breaks the rules for a pushed branch's name.", nameof(branch));
        }
    }

    public static void CheckCommit(string commit)
    {
        if (!IsCommit(commit))
        {
            throw new ArgumentException("A commit is 40 or 64 lower-case hex characters.", nameof(commit));
        }
    }

    public static void CheckNumber(int number) => ArgumentOutOfRangeException.ThrowIfNegativeOrZero(number);

    /// <summary>The longest token Saffron sends.</summary>
    public const int MostTokenCharacters = 255;

    /// <summary>
    /// A token's shape (feature 0036, AC-3): 1 to 255 printable ASCII characters, with no space or control character, so it can only ever be
    /// one header value. Checked before any request; the value is never named.
    /// </summary>
    public static bool IsTokenShape(string token) =>
        token.Length is > 0 and <= MostTokenCharacters && token.All(character => character is > ' ' and <= '~');
}
