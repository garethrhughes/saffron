namespace Saffron.Hosts.GitHub;

/// <summary>GitHub's REST API as Saffron calls it (feature 0036, AC-4; ADR 0076, point 4). The only place these appear.</summary>
internal static class GitHubApi
{
    /// <summary>The one address every call goes to. Fixed: never read from configuration, a reply or the user.</summary>
    public static readonly Uri BaseAddress = new("https://api.github.com/");

    /// <summary>The only host a push address may name (compared after lower-casing).</summary>
    public const string Host = "github.com";

    /// <summary>A pull request's own page is built under this (ADR 0076, point 9).</summary>
    public const string LinkPrefix = "https://github.com/";

    public const string MediaType = "application/vnd.github+json";

    public const string ApiVersionHeader = "X-GitHub-Api-Version";

    /// <summary>
    /// The REST API version, pinned. 2026-03-10 was confirmed on 2026-12-22 from GitHub's REST docs ("API versions" and "Breaking
    /// changes"): none of its breaking changes removes a field Saffron reads from the endpoints it calls.
    /// </summary>
    public const string ApiVersion = "2026-03-10";

    /// <summary>No user details, no version: the product's name only.</summary>
    public const string UserAgent = "Saffron";

    /// <summary>Every call's limit (AGENTS.md's override of the shared rules).</summary>
    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);

    /// <summary>A response body is read to at most this many bytes.</summary>
    public const int MostResponseBytes = 1024 * 1024;

    /// <summary>Check runs are read in pages of this many…</summary>
    public const int CheckRunsPerPage = 100;

    /// <summary>…and at most this many pages (feature 0036, AC-10: 300 check runs).</summary>
    public const int MostCheckRunPages = 3;

    public const int StatusesPerPage = 100;

    /// <summary>The least wait after a secondary rate limit (GitHub: "wait at least one minute"; infosec over feature 0036, L-2).</summary>
    public static readonly TimeSpan LeastSecondaryWait = TimeSpan.FromSeconds(60);

    public const string RateLimitRemaining = "x-ratelimit-remaining";

    public const string RateLimitReset = "x-ratelimit-reset";

    /// <summary>GitHub's 422 messages Saffron names (feature 0036, AC-8).</summary>
    public const string NoCommitsBetween = "No commits between";

    public const string DraftsNotSupported = "Draft pull requests are not supported";

    public const string AlreadyExists = "A pull request already exists";
}
