using System.Globalization;
using Microsoft.Extensions.Http;
using Microsoft.Extensions.Logging;
using Saffron.Contracts.Common;
using Saffron.Core.Git;
using Saffron.Core.PullRequests;

namespace Saffron.Hosts.GitHub;

/// <summary>
/// GitHub.com, Core's first pull request host (feature 0036, AC-1, AC-4, AC-8, AC-10 and AC-11; ADR 0076). A singleton: each call
/// takes a fresh <see cref="GitHubClient"/> from <c>IHttpClientFactory</c>, and the token only for that call.
/// </summary>
public sealed class GitHubPullRequestHost(IHttpClientFactory clients, ITypedHttpClientFactory<GitHubClient> typed, ILogger<GitHubPullRequestHost> logger) : IPullRequestHost
{
    // Fixed operation names for the log: never a path.
    private const string RepositoryOperation = "repository";
    private const string FindOperation = "pulls.find";
    private const string CreateOperation = "pulls.create";
    private const string ReadOperation = "pulls.read";
    private const string CheckRunsOperation = "checks.runs";
    private const string StatusOperation = "checks.status";

    private const string OpenState = "open";
    private const string ClosedState = "closed";
    private const string CompletedStatus = "completed";

    private static readonly HashSet<string> FailedConclusions = new(StringComparer.Ordinal) { "failure", "timed_out", "cancelled", "action_required", "startup_failure" };
    private static readonly HashSet<string> PassedConclusions = new(StringComparer.Ordinal) { "success", "neutral", "skipped" };

    public string Host => GitHubApi.Host;

    public string LinkPrefix => GitHubApi.LinkPrefix;

    public AddressRecognition Recognise(PushAddress address) => GitHubAddress.Recognise(address);

    public Uri LinkFor(PullRequestRepository repository, int number)
    {
        GitHubNames.CheckRepository(repository);
        GitHubNames.CheckNumber(number);
        return new Uri(string.Create(CultureInfo.InvariantCulture, $"{GitHubApi.LinkPrefix}{repository.Owner}/{repository.Name}/pull/{number}"));
    }

    public async Task<HostResult<HostedRepository>> ReadRepositoryAsync(PullRequestRepository repository, SecretText token, CancellationToken cancellationToken)
    {
        GitHubNames.CheckRepository(repository);
        ArgumentNullException.ThrowIfNull(token);
        if (!GitHubNames.IsTokenShape(token.Reveal()))
        {
            return new HostFailed<HostedRepository>(PullRequestCodes.TokenRefused);
        }

        Reply<RepositoryJson> reply = await Client().GetAsync(RepositoryOperation, RepositoryPath(repository), GitHubJsonContext.Default.RepositoryJson, token, cancellationToken);
        if (reply.Value is not { } value)
        {
            return reply.AsFailed<HostedRepository>();
        }

        return GitHubNames.IsBranch(value.DefaultBranch)
            ? new HostSucceeded<HostedRepository>(new HostedRepository(value.DefaultBranch))
            : new HostFailed<HostedRepository>(PullRequestCodes.UnexpectedResponse);
    }

    public async Task<HostResult<OpenedPullRequest>> OpenAsync(PullRequestRepository repository, PullRequestDraft draft, SecretText token, CancellationToken cancellationToken)
    {
        GitHubNames.CheckRepository(repository);
        ArgumentNullException.ThrowIfNull(draft);
        ArgumentNullException.ThrowIfNull(draft.Title);
        ArgumentNullException.ThrowIfNull(draft.Body);
        ArgumentNullException.ThrowIfNull(token);
        GitHubNames.CheckBranch(draft.Branch);
        if (!GitHubNames.IsTokenShape(token.Reveal()))
        {
            return new HostFailed<OpenedPullRequest>(PullRequestCodes.TokenRefused);
        }

        HostResult<HostedRepository> facts = await ReadRepositoryAsync(repository, token, cancellationToken);
        if (facts is not HostSucceeded<HostedRepository> { Value.DefaultBranch: { } defaultBranch })
        {
            return Carry<HostedRepository, OpenedPullRequest>(facts);
        }

        if (string.Equals(defaultBranch, draft.Branch, StringComparison.Ordinal))
        {
            return new HostFailed<OpenedPullRequest>(PullRequestCodes.BaseIsHead);
        }

        HostResult<OpenedPullRequest?> open = await FindOpenAsync(repository, draft.Branch, token, cancellationToken);
        switch (open)
        {
            case HostFailed<OpenedPullRequest?> failed:
                return new HostFailed<OpenedPullRequest>(failed.Code, failed.RetryAt);
            case HostSucceeded<OpenedPullRequest?> { Value: { } found }:
                Log.Opened(logger, found.Number, alreadyOpen: true);
                return new HostSucceeded<OpenedPullRequest>(found);
        }

        CreatePullRequestJson body = new(draft.Title, draft.Body, draft.Branch, defaultBranch, draft.Draft);
        Reply<PullRequestJson> created = await Client().PostAsync(
            CreateOperation, PullsPath(repository), body, GitHubJsonContext.Default.CreatePullRequestJson, GitHubJsonContext.Default.PullRequestJson, token, cancellationToken);
        if (created.Value is { } value)
        {
            return Opened(value, alreadyOpen: false) is { } opened ? Succeeded(opened) : new HostFailed<OpenedPullRequest>(PullRequestCodes.UnexpectedResponse);
        }

        return created.Code switch
        {
            PullRequestCodes.TimedOut => await LookAgainAsync(repository, draft.Branch, token, cancellationToken),
            PullRequestCodes.Invalid => await RefusedAsync(repository, draft.Branch, created.ErrorText ?? "", token, cancellationToken),
            _ => created.AsFailed<OpenedPullRequest>(),
        };
    }

    public async Task<HostResult<ChecksReport>> ReadChecksAsync(PullRequestRepository repository, string commit, SecretText token, CancellationToken cancellationToken)
    {
        GitHubNames.CheckRepository(repository);
        GitHubNames.CheckCommit(commit);
        ArgumentNullException.ThrowIfNull(token);
        if (!GitHubNames.IsTokenShape(token.Reveal()))
        {
            return new HostFailed<ChecksReport>(PullRequestCodes.TokenRefused);
        }
        GitHubClient client = Client();

        List<CheckResult> checks = [];
        int total = 0;
        int pages = 0;
        for (int page = 1; page <= GitHubApi.MostCheckRunPages; page++)
        {
            string path = string.Create(CultureInfo.InvariantCulture, $"{RepositoryPath(repository)}/commits/{commit}/check-runs?per_page={GitHubApi.CheckRunsPerPage}&page={page}");
            Reply<CheckRunsJson> reply = await client.GetAsync(CheckRunsOperation, path, GitHubJsonContext.Default.CheckRunsJson, token, cancellationToken);
            if (reply.Value is not { } runs)
            {
                return reply.AsFailed<ChecksReport>();
            }

            if (runs.TotalCount < 0)
            {
                return new HostFailed<ChecksReport>(PullRequestCodes.UnexpectedResponse);
            }

            pages++;
            total = runs.TotalCount;
            checks.AddRange(runs.CheckRuns.Select(run => new CheckResult(run.Name, RunState(run))));
            if (runs.CheckRuns.Count < GitHubApi.CheckRunsPerPage || checks.Count >= total)
            {
                break;
            }
        }

        int runCount = checks.Count;
        string statusPath = string.Create(CultureInfo.InvariantCulture, $"{RepositoryPath(repository)}/commits/{commit}/status?per_page={GitHubApi.StatusesPerPage}");
        Reply<CombinedStatusJson> combined = await client.GetAsync(StatusOperation, statusPath, GitHubJsonContext.Default.CombinedStatusJson, token, cancellationToken);
        if (combined.Value is not { } statuses)
        {
            return combined.AsFailed<ChecksReport>();
        }

        checks.AddRange(statuses.Statuses.Select(status => new CheckResult(status.Context, StatusState(status.State))));

        bool moreThanRead = total > runCount;
        Log.ChecksRead(logger, runCount, pages, statuses.Statuses.Count, moreThanRead);
        return new HostSucceeded<ChecksReport>(new ChecksReport(checks, moreThanRead));
    }

    public async Task<HostResult<PullRequestStatus>> ReadPullRequestAsync(PullRequestRepository repository, int number, SecretText token, CancellationToken cancellationToken)
    {
        GitHubNames.CheckRepository(repository);
        GitHubNames.CheckNumber(number);
        ArgumentNullException.ThrowIfNull(token);
        if (!GitHubNames.IsTokenShape(token.Reveal()))
        {
            return new HostFailed<PullRequestStatus>(PullRequestCodes.TokenRefused);
        }

        string path = string.Create(CultureInfo.InvariantCulture, $"{PullsPath(repository)}/{number}");
        Reply<PullRequestJson> reply = await Client().GetAsync(ReadOperation, path, GitHubJsonContext.Default.PullRequestJson, token, cancellationToken);
        if (reply.Value is not { } value)
        {
            return reply.AsFailed<PullRequestStatus>();
        }

        PullRequestState? state = (value.State, value.Merged) switch
        {
            (OpenState, false) => PullRequestState.Open,
            (ClosedState, false) => PullRequestState.Closed,
            (ClosedState, true) => PullRequestState.Merged,
            _ => null,
        };
        if (state is null || value.Number != number || !GitHubNames.IsCommit(value.Head.Sha))
        {
            return new HostFailed<PullRequestStatus>(PullRequestCodes.UnexpectedResponse);
        }

        Log.PullRequestRead(logger, number, state.Value);
        return new HostSucceeded<PullRequestStatus>(new PullRequestStatus(number, state.Value, value.Head.Sha));
    }

    /// <summary>The open pull request with this head, or none (a succeeded null).</summary>
    private async Task<HostResult<OpenedPullRequest?>> FindOpenAsync(PullRequestRepository repository, string branch, SecretText token, CancellationToken cancellationToken)
    {
        string head = Uri.EscapeDataString(repository.Owner + ":" + branch);
        Reply<IReadOnlyList<PullRequestJson>> reply = await Client().GetAsync(
            FindOperation, $"{PullsPath(repository)}?head={head}&state={OpenState}", GitHubJsonContext.Default.IReadOnlyListPullRequestJson, token, cancellationToken);
        if (reply.Value is not { } list)
        {
            return new HostFailed<OpenedPullRequest?>(reply.Code ?? PullRequestCodes.Failed, reply.RetryAt);
        }

        if (list.Count == 0)
        {
            return new HostSucceeded<OpenedPullRequest?>(null);
        }

        return Opened(list[0], alreadyOpen: true) is { } found
            ? new HostSucceeded<OpenedPullRequest?>(found)
            : new HostFailed<OpenedPullRequest?>(PullRequestCodes.UnexpectedResponse);
    }

    /// <summary>The opening timed out: it may have been made. Look once for it before saying it timed out.</summary>
    private async Task<HostResult<OpenedPullRequest>> LookAgainAsync(PullRequestRepository repository, string branch, SecretText token, CancellationToken cancellationToken)
    {
        HostResult<OpenedPullRequest?> again = await FindOpenAsync(repository, branch, token, cancellationToken);
        if (again is HostSucceeded<OpenedPullRequest?> { Value: { } found })
        {
            Log.LookedAgain(logger, found: true);
            return Succeeded(found with { AlreadyOpen = false });
        }

        Log.LookedAgain(logger, found: false);
        return new HostFailed<OpenedPullRequest>(PullRequestCodes.TimedOut);
    }

    /// <summary>A 422: one of GitHub's named refusals, or one opened meanwhile with that head, or <see cref="PullRequestCodes.Invalid"/>.</summary>
    private async Task<HostResult<OpenedPullRequest>> RefusedAsync(PullRequestRepository repository, string branch, string errorText, SecretText token, CancellationToken cancellationToken)
    {
        if (errorText.Contains(GitHubApi.NoCommitsBetween, StringComparison.Ordinal))
        {
            return new HostFailed<OpenedPullRequest>(PullRequestCodes.NoCommitsBetween);
        }

        if (errorText.Contains(GitHubApi.DraftsNotSupported, StringComparison.Ordinal))
        {
            return new HostFailed<OpenedPullRequest>(PullRequestCodes.DraftsUnavailable);
        }

        if (!errorText.Contains(GitHubApi.AlreadyExists, StringComparison.Ordinal))
        {
            return new HostFailed<OpenedPullRequest>(PullRequestCodes.Invalid);
        }

        switch (await FindOpenAsync(repository, branch, token, cancellationToken))
        {
            case HostFailed<OpenedPullRequest?> failed:
                return new HostFailed<OpenedPullRequest>(failed.Code, failed.RetryAt);
            case HostSucceeded<OpenedPullRequest?> { Value: { } found }:
                Log.Opened(logger, found.Number, alreadyOpen: true);
                return new HostSucceeded<OpenedPullRequest>(found);
            default:
                return new HostFailed<OpenedPullRequest>(PullRequestCodes.Invalid);
        }
    }

    private HostSucceeded<OpenedPullRequest> Succeeded(OpenedPullRequest opened)
    {
        Log.Opened(logger, opened.Number, opened.AlreadyOpen);
        return new HostSucceeded<OpenedPullRequest>(opened);
    }

    /// <summary>A pull request GitHub returned, checked: a positive number, a draft flag and a commit id. Null when any is not so.</summary>
    private static OpenedPullRequest? Opened(PullRequestJson value, bool alreadyOpen) =>
        value.Number > 0 && value.Draft is { } draft && GitHubNames.IsCommit(value.Head.Sha)
            ? new OpenedPullRequest(value.Number, draft, value.Head.Sha, alreadyOpen)
            : null;

    private static CheckState RunState(CheckRunJson run) =>
        run.Status != CompletedStatus || run.Conclusion is null ? CheckState.Running
        : FailedConclusions.Contains(run.Conclusion) ? CheckState.Failed
        : PassedConclusions.Contains(run.Conclusion) ? CheckState.Passed
        : CheckState.Running;

    /// <summary>A commit status: <c>success</c> passed, <c>failure</c> or <c>error</c> failed, anything else running (AC-10).</summary>
    private static CheckState StatusState(string state) => state switch
    {
        "success" => CheckState.Passed,
        "failure" or "error" => CheckState.Failed,
        _ => CheckState.Running,
    };

    private static string RepositoryPath(PullRequestRepository repository) => $"repos/{repository.Owner}/{repository.Name}";

    private static string PullsPath(PullRequestRepository repository) => RepositoryPath(repository) + "/pulls";

    private static HostResult<TTo> Carry<TFrom, TTo>(HostResult<TFrom> result) =>
        result is HostFailed<TFrom> failed ? new HostFailed<TTo>(failed.Code, failed.RetryAt) : new HostFailed<TTo>(PullRequestCodes.Failed);

    private GitHubClient Client() => typed.CreateClient(clients.CreateClient(nameof(GitHubClient)));
}
