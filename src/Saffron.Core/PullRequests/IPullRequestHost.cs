using Saffron.Contracts.Common;
using Saffron.Core.Git;

namespace Saffron.Core.PullRequests;

/// <summary>
/// A service that hosts pull requests, such as GitHub.com (feature 0036; ADR 0076, points 1, 2, 4 and 10). Core asks each registered
/// host whether a push address is its own, and the one that recognises it opens the pull request, reads its checks and watches for
/// its merge. Another host is a new adapter and no engine change (ADR 0063, point 4). Every call takes the token for that one
/// action: a host never keeps one, never logs one and never puts one in a result.
/// </summary>
public interface IPullRequestHost
{
    /// <summary>The host's name, lower case, as a push URL names it (for example <c>github.com</c>). Safe to log.</summary>
    string Host { get; }

    /// <summary>
    /// Whether <paramref name="address"/>, the one effective push URL as <c>Saffron.Git</c> read it (<see cref="PushDestination.Address"/>,
    /// held in memory only, never stored or logged), is this host's, and if so which repository it names. Reads nothing from the network.
    /// </summary>
    AddressRecognition Recognise(PushAddress address);

    /// <summary>
    /// The pull request's own address, built from checked parts (ADR 0076, point 9), never taken from the host's reply. The engine
    /// opens it only on the user's click, and only when it starts with <see cref="LinkPrefix"/>.
    /// </summary>
    Uri LinkFor(PullRequestRepository repository, int number);

    /// <summary>The start every link from <see cref="LinkFor"/> has (for example <c>https://github.com/</c>).</summary>
    string LinkPrefix { get; }

    /// <summary>Reads the repository: its default branch. Also checks a pasted token before it is saved (feature 0036, AC-3).</summary>
    Task<HostResult<HostedRepository>> ReadRepositoryAsync(PullRequestRepository repository, SecretText token, CancellationToken cancellationToken);

    /// <summary>
    /// Opens a pull request from <see cref="PullRequestDraft.Branch"/> into the repository's default branch, or returns the one already
    /// open with that head (feature 0036, AC-8, steps 2 to 4). The opening is never retried; when it times out, the open pull requests
    /// are read once more before <see cref="PullRequestCodes.TimedOut"/> is returned.
    /// </summary>
    Task<HostResult<OpenedPullRequest>> OpenAsync(PullRequestRepository repository, PullRequestDraft draft, SecretText token, CancellationToken cancellationToken);

    /// <summary>The checks reported for a commit: its check runs and its commit statuses (feature 0036, AC-10).</summary>
    Task<HostResult<ChecksReport>> ReadChecksAsync(PullRequestRepository repository, string commit, SecretText token, CancellationToken cancellationToken);

    /// <summary>The pull request's state, for the merge watch (feature 0036, AC-11).</summary>
    Task<HostResult<PullRequestStatus>> ReadPullRequestAsync(PullRequestRepository repository, int number, SecretText token, CancellationToken cancellationToken);
}

/// <summary>A repository on a host. Each part passed the host's own strict name rules. Kept in the thread's record, never logged.</summary>
public sealed record PullRequestRepository(string Host, string Owner, string Name)
{
    /// <summary><c>owner/name</c>.</summary>
    public string FullName => Owner + "/" + Name;

    /// <summary>The host only: a repository's name is never logged (feature 0036, AC-15).</summary>
    public override string ToString() => $"PullRequestRepository {{ Host = {Host} }}";
}

/// <summary>What <see cref="IPullRequestHost.Recognise"/> found.</summary>
public abstract record AddressRecognition;

/// <summary>The address is not this host's: another host may recognise it.</summary>
public sealed record NotThisHost : AddressRecognition;

/// <summary>The address is this host's, but it names no repository Saffron accepts (<see cref="PullRequestCodes.NoRepository"/>).</summary>
public sealed record NoRepository : AddressRecognition;

/// <summary>The address is this host's and names <paramref name="Repository"/>.</summary>
public sealed record RepositoryRecognised(PullRequestRepository Repository) : AddressRecognition
{
    public override string ToString() => $"RepositoryRecognised {{ Repository = {Repository} }}";
}

/// <summary>What a host call came to: a value, or a fixed code.</summary>
public abstract record HostResult<T>;

/// <summary>The call succeeded.</summary>
public sealed record HostSucceeded<T>(T Value) : HostResult<T>;

/// <summary>The call failed.</summary>
/// <param name="Code">One of <see cref="PullRequestCodes"/>. Safe to log.</param>
/// <param name="RetryAt">With <see cref="PullRequestCodes.RateLimited"/>, when the host says the next call may be made; otherwise null.</param>
public sealed record HostFailed<T>(string Code, DateTimeOffset? RetryAt = null) : HostResult<T>;

/// <summary>What Saffron reads about a repository.</summary>
public sealed record HostedRepository(string DefaultBranch)
{
    /// <summary>No branch name.</summary>
    public override string ToString() => "HostedRepository";
}

/// <summary>What is sent to open a pull request (ADR 0076, point 10): exactly the editor's text, the pushed branch and the draft flag.</summary>
/// <param name="Branch">The pushed branch, on the same repository. It passed git's ref-name rules.</param>
public sealed record PullRequestDraft(string Branch, string Title, string Body, bool Draft)
{
    /// <summary>The draft flag only: never the branch, title or body.</summary>
    public override string ToString() => $"PullRequestDraft {{ Draft = {Draft} }}";
}

/// <summary>A pull request opened, or found already open with that head.</summary>
/// <param name="HeadCommit">The commit the pull request's head is at, as the host reports it.</param>
/// <param name="AlreadyOpen">It was open before Saffron asked; Saffron opened nothing.</param>
public sealed record OpenedPullRequest(int Number, bool Draft, string HeadCommit, bool AlreadyOpen);

/// <summary>Where a pull request stands.</summary>
public enum PullRequestState
{
    Open,

    /// <summary>Closed without being merged.</summary>
    Closed,

    Merged,
}

/// <summary>A pull request's state and head, as the host reports it.</summary>
public sealed record PullRequestStatus(int Number, PullRequestState State, string HeadCommit);

/// <summary>Where one check stands (feature 0036, AC-10).</summary>
public enum CheckState
{
    Running,
    Passed,
    Failed,
}

/// <summary>One check run or commit status. The name is for the panel only: never stored, logged or written to an event.</summary>
public sealed record CheckResult(string Name, CheckState State)
{
    /// <summary>The state only: never the check's name.</summary>
    public override string ToString() => $"CheckResult {{ State = {State} }}";
}

/// <summary>The checks for a commit.</summary>
/// <param name="MoreThanRead">The host reported more checks than Saffron reads (feature 0036, AC-10: at most 300 check runs).</param>
public sealed record ChecksReport(IReadOnlyList<CheckResult> Checks, bool MoreThanRead);

/// <summary>Fixed codes for pull requests (feature 0036, AC-1 and AC-8; DQ-249 and DQ-252 give each its sentence). Safe to log.</summary>
public static class PullRequestCodes
{
    /// <summary>The push address is no registered host's.</summary>
    public const string OtherHost = "other_host";

    /// <summary>The remote has several push URLs.</summary>
    public const string SeveralPushUrls = "several_push_urls";

    /// <summary>The push URL is a folder on this computer.</summary>
    public const string LocalFolder = "local_folder";

    /// <summary>The address is the host's but names no repository Saffron accepts.</summary>
    public const string NoRepository = "no_repository";

    /// <summary>Nothing can be pushed from this place (5b's reason).</summary>
    public const string NoPushDestination = "no_push_destination";

    /// <summary>The branch is not at the pushed commit, or has commits to push.</summary>
    public const string NotPushed = "not_pushed";

    /// <summary>No token is to hand.</summary>
    public const string NoToken = "no_token";

    /// <summary>The host refused the token (401).</summary>
    public const string TokenRefused = "token_refused";

    /// <summary>The token cannot see or change the repository (a 403 that is not a rate limit, or a 404).</summary>
    public const string NoAccess = "no_access";

    /// <summary>The repository was renamed or moved (301): the user updates their remote.</summary>
    public const string RepositoryMoved = "repository_moved";

    /// <summary>The branch is the repository's default branch.</summary>
    public const string BaseIsHead = "base_is_head";

    /// <summary>The branch has no commit the default branch lacks (a 422 the host names).</summary>
    public const string NoCommitsBetween = "no_commits_between";

    /// <summary>The repository does not allow draft pull requests (a 422 the host names).</summary>
    public const string DraftsUnavailable = "drafts_unavailable";

    /// <summary>The host refused the request for another reason (another 422).</summary>
    public const string Invalid = "invalid";

    /// <summary>The host's rate limit was reached; <see cref="HostFailed{T}.RetryAt"/> says when to try again.</summary>
    public const string RateLimited = "rate_limited";

    /// <summary>The host could not be reached, or answered with a server error.</summary>
    public const string Unreachable = "unreachable";

    /// <summary>The call ran past its limit.</summary>
    public const string TimedOut = "timed_out";

    /// <summary>A response was larger than Saffron reads.</summary>
    public const string ResponseTooLarge = "response_too_large";

    /// <summary>A response was not what Saffron expects: another status, a redirect other than 301, or a missing field.</summary>
    public const string UnexpectedResponse = "unexpected_response";

    /// <summary>The thread is working.</summary>
    public const string ThreadWorking = "thread_working";

    /// <summary>The user cancelled.</summary>
    public const string Cancelled = "cancelled";

    /// <summary>Something else failed.</summary>
    public const string Failed = "failed";
}
