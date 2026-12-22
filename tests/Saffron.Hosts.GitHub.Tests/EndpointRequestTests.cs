using System.Net;
using System.Text.Json;
using Saffron.Core.PullRequests;
using Saffron.Hosts.GitHub.Tests.Support;
using Shouldly;
using Xunit;

namespace Saffron.Hosts.GitHub.Tests;

/// <summary>Feature 0036, AC-4 and AC-8: each endpoint's request (method, path, query, headers, body) and what is read back.</summary>
public sealed class EndpointRequestTests
{
    private static readonly PullRequestDraft Draft = new("saffron/fix-the-thing-a1b2c3", "Fix the thing", "Body line one\n\nand two", Draft: false);

    [Fact]
    public async Task Reading_the_repository_gets_its_default_branch()
    {
        using HostFixture fixture = new();
        fixture.Handler.Answer(HttpStatusCode.OK, Json.Repository);

        HostResult<HostedRepository> result = await fixture.Host.ReadRepositoryAsync(HostFixture.Repository, HostFixture.Token, TestContext.Current.CancellationToken);

        result.ShouldBe(new HostSucceeded<HostedRepository>(new HostedRepository("main")));
        RecordedRequest request = fixture.Handler.Requests.ShouldHaveSingleItem();
        request.Method.ShouldBe(HttpMethod.Get);
        request.Uri.ShouldBe(new Uri("https://api.github.com/repos/octo-org/hello.world"));
    }

    [Fact]
    public async Task Every_request_carries_the_fixed_headers_and_the_token_in_its_own_header()
    {
        using HostFixture fixture = new();
        fixture.Handler.Answer(HttpStatusCode.OK, Json.Repository);

        await fixture.Host.ReadRepositoryAsync(HostFixture.Repository, HostFixture.Token, TestContext.Current.CancellationToken);

        IReadOnlyDictionary<string, string> headers = fixture.Handler.Requests.ShouldHaveSingleItem().Headers;
        headers["Accept"].ShouldBe("application/vnd.github+json");
        headers["X-GitHub-Api-Version"].ShouldBe("2026-03-10");
        headers["User-Agent"].ShouldBe("Saffron");
        headers["Authorization"].ShouldBe("Bearer " + HostFixture.TokenValue);
    }

    [Fact]
    public async Task Opening_reads_the_default_branch_looks_for_one_open_then_posts_exactly_the_draft()
    {
        using HostFixture fixture = new();
        fixture.Handler.Answer(HttpStatusCode.OK, Json.Repository)
            .Answer(HttpStatusCode.OK, Json.PullRequestList())
            .Answer(HttpStatusCode.Created, Json.PullRequest(number: 12, draft: false, sha: HostFixture.Commit));

        HostResult<OpenedPullRequest> result = await fixture.Host.OpenAsync(HostFixture.Repository, Draft, HostFixture.Token, TestContext.Current.CancellationToken);

        result.ShouldBe(new HostSucceeded<OpenedPullRequest>(new OpenedPullRequest(12, Draft: false, HostFixture.Commit, AlreadyOpen: false)));
        IReadOnlyList<RecordedRequest> requests = fixture.Handler.Requests;
        requests.Count.ShouldBe(3);
        requests[1].Method.ShouldBe(HttpMethod.Get);
        requests[1].Uri.ShouldBe(new Uri("https://api.github.com/repos/octo-org/hello.world/pulls?head=octo-org%3Asaffron%2Ffix-the-thing-a1b2c3&state=open"));
        requests[2].Method.ShouldBe(HttpMethod.Post);
        requests[2].Uri.ShouldBe(new Uri("https://api.github.com/repos/octo-org/hello.world/pulls"));
        requests[2].Headers["Content-Type"].ShouldStartWith("application/json");
        using JsonDocument body = JsonDocument.Parse(requests[2].Body!);
        body.RootElement.EnumerateObject().Select(property => property.Name).Order(StringComparer.Ordinal).ShouldBe(["base", "body", "draft", "head", "title"]);
        body.RootElement.GetProperty("title").GetString().ShouldBe("Fix the thing");
        body.RootElement.GetProperty("body").GetString().ShouldBe("Body line one\n\nand two");
        body.RootElement.GetProperty("head").GetString().ShouldBe("saffron/fix-the-thing-a1b2c3");
        body.RootElement.GetProperty("base").GetString().ShouldBe("main");
        body.RootElement.GetProperty("draft").GetBoolean().ShouldBeFalse();
    }

    [Fact]
    public async Task A_draft_is_sent_as_a_draft()
    {
        using HostFixture fixture = new();
        fixture.Handler.Answer(HttpStatusCode.OK, Json.Repository)
            .Answer(HttpStatusCode.OK, Json.PullRequestList())
            .Answer(HttpStatusCode.Created, Json.PullRequest(number: 13, draft: true, sha: HostFixture.Commit));

        HostResult<OpenedPullRequest> result = await fixture.Host.OpenAsync(HostFixture.Repository, Draft with { Draft = true }, HostFixture.Token, TestContext.Current.CancellationToken);

        result.ShouldBe(new HostSucceeded<OpenedPullRequest>(new OpenedPullRequest(13, Draft: true, HostFixture.Commit, AlreadyOpen: false)));
        using JsonDocument body = JsonDocument.Parse(fixture.Handler.Requests[2].Body!);
        body.RootElement.GetProperty("draft").GetBoolean().ShouldBeTrue();
    }

    [Fact]
    public async Task One_already_open_with_that_head_is_returned_and_nothing_is_posted()
    {
        using HostFixture fixture = new();
        fixture.Handler.Answer(HttpStatusCode.OK, Json.Repository)
            .Answer(HttpStatusCode.OK, Json.PullRequestList(Json.ListedPullRequest(number: 7, draft: true, sha: HostFixture.Commit)));

        HostResult<OpenedPullRequest> result = await fixture.Host.OpenAsync(HostFixture.Repository, Draft, HostFixture.Token, TestContext.Current.CancellationToken);

        result.ShouldBe(new HostSucceeded<OpenedPullRequest>(new OpenedPullRequest(7, Draft: true, HostFixture.Commit, AlreadyOpen: true)));
        fixture.Handler.Requests.ShouldNotContain(request => request.Method == HttpMethod.Post);
    }

    [Fact]
    public async Task The_default_branch_as_the_head_is_refused_before_anything_is_posted()
    {
        using HostFixture fixture = new();
        fixture.Handler.Answer(HttpStatusCode.OK, Json.Repository);

        HostResult<OpenedPullRequest> result = await fixture.Host.OpenAsync(HostFixture.Repository, Draft with { Branch = "main" }, HostFixture.Token, TestContext.Current.CancellationToken);

        result.ShouldBe(new HostFailed<OpenedPullRequest>(PullRequestCodes.BaseIsHead));
        fixture.Handler.Requests.Count.ShouldBe(1);
    }

    [Fact]
    public async Task Reading_checks_reads_the_check_runs_and_the_combined_status_of_the_commit()
    {
        using HostFixture fixture = new();
        fixture.Handler.Answer(HttpStatusCode.OK, Json.CheckRuns(2, ("build", "completed", "success"), ("lint", "in_progress", null)))
            .Answer(HttpStatusCode.OK, Json.Status(("ci/legacy", "failure")));

        HostResult<ChecksReport> result = await fixture.Host.ReadChecksAsync(HostFixture.Repository, HostFixture.Commit, HostFixture.Token, TestContext.Current.CancellationToken);

        ChecksReport report = result.ShouldBeOfType<HostSucceeded<ChecksReport>>().Value;
        report.Checks.ShouldBe([new CheckResult("build", CheckState.Passed), new CheckResult("lint", CheckState.Running), new CheckResult("ci/legacy", CheckState.Failed)]);
        report.MoreThanRead.ShouldBeFalse();
        fixture.Handler.Requests.Select(request => request.Uri).ShouldBe(
        [
            new Uri($"https://api.github.com/repos/octo-org/hello.world/commits/{HostFixture.Commit}/check-runs?per_page=100&page=1"),
            new Uri($"https://api.github.com/repos/octo-org/hello.world/commits/{HostFixture.Commit}/status?per_page=100"),
        ]);
        fixture.Handler.Requests.ShouldAllBe(request => request.Method == HttpMethod.Get);
    }

    [Theory]
    [InlineData("completed", "success", CheckState.Passed)]
    [InlineData("completed", "neutral", CheckState.Passed)]
    [InlineData("completed", "skipped", CheckState.Passed)]
    [InlineData("completed", "failure", CheckState.Failed)]
    [InlineData("completed", "timed_out", CheckState.Failed)]
    [InlineData("completed", "cancelled", CheckState.Failed)]
    [InlineData("completed", "action_required", CheckState.Failed)]
    [InlineData("completed", "startup_failure", CheckState.Failed)]
    [InlineData("completed", "stale", CheckState.Running)]
    [InlineData("completed", null, CheckState.Running)]
    [InlineData("queued", null, CheckState.Running)]
    [InlineData("in_progress", null, CheckState.Running)]
    [InlineData("waiting", null, CheckState.Running)]
    public async Task A_check_run_counts_as_its_conclusion_says(string status, string? conclusion, CheckState expected)
    {
        using HostFixture fixture = new();
        fixture.Handler.Answer(HttpStatusCode.OK, Json.CheckRuns(1, ("c", status, conclusion))).Answer(HttpStatusCode.OK, Json.Status());

        HostResult<ChecksReport> result = await fixture.Host.ReadChecksAsync(HostFixture.Repository, HostFixture.Commit, HostFixture.Token, TestContext.Current.CancellationToken);

        result.ShouldBeOfType<HostSucceeded<ChecksReport>>().Value.Checks.ShouldBe([new CheckResult("c", expected)]);
    }

    [Theory]
    [InlineData("success", CheckState.Passed)]
    [InlineData("failure", CheckState.Failed)]
    [InlineData("error", CheckState.Failed)]
    [InlineData("pending", CheckState.Running)]
    [InlineData("weird", CheckState.Running)]
    public async Task A_commit_status_counts_as_its_state_says(string state, CheckState expected)
    {
        using HostFixture fixture = new();
        fixture.Handler.Answer(HttpStatusCode.OK, Json.CheckRuns(0)).Answer(HttpStatusCode.OK, Json.Status(("s", state)));

        HostResult<ChecksReport> result = await fixture.Host.ReadChecksAsync(HostFixture.Repository, HostFixture.Commit, HostFixture.Token, TestContext.Current.CancellationToken);

        result.ShouldBeOfType<HostSucceeded<ChecksReport>>().Value.Checks.ShouldBe([new CheckResult("s", expected)]);
    }

    [Fact]
    public async Task Check_runs_are_read_in_pages_of_a_hundred_and_at_most_three()
    {
        using HostFixture fixture = new();
        (string, string, string?)[] page = [.. Enumerable.Range(0, 100).Select(index => ($"c{index}", "completed", (string?)"success"))];
        fixture.Handler.Answer(HttpStatusCode.OK, Json.CheckRuns(450, page))
            .Answer(HttpStatusCode.OK, Json.CheckRuns(450, page))
            .Answer(HttpStatusCode.OK, Json.CheckRuns(450, page))
            .Answer(HttpStatusCode.OK, Json.Status());

        HostResult<ChecksReport> result = await fixture.Host.ReadChecksAsync(HostFixture.Repository, HostFixture.Commit, HostFixture.Token, TestContext.Current.CancellationToken);

        ChecksReport report = result.ShouldBeOfType<HostSucceeded<ChecksReport>>().Value;
        report.Checks.Count.ShouldBe(300);
        report.MoreThanRead.ShouldBeTrue();
        fixture.Handler.Requests.Take(3).Select(request => request.Uri.Query).ShouldBe(["?per_page=100&page=1", "?per_page=100&page=2", "?per_page=100&page=3"]);
    }

    [Fact]
    public async Task A_short_page_is_the_last_one_read()
    {
        using HostFixture fixture = new();
        (string, string, string?)[] page = [.. Enumerable.Range(0, 100).Select(index => ($"c{index}", "completed", (string?)"success"))];
        fixture.Handler.Answer(HttpStatusCode.OK, Json.CheckRuns(101, page))
            .Answer(HttpStatusCode.OK, Json.CheckRuns(101, ("last", "completed", "failure")))
            .Answer(HttpStatusCode.OK, Json.Status());

        HostResult<ChecksReport> result = await fixture.Host.ReadChecksAsync(HostFixture.Repository, HostFixture.Commit, HostFixture.Token, TestContext.Current.CancellationToken);

        ChecksReport report = result.ShouldBeOfType<HostSucceeded<ChecksReport>>().Value;
        report.Checks.Count.ShouldBe(101);
        report.MoreThanRead.ShouldBeFalse();
        fixture.Handler.Requests.Count.ShouldBe(3);
    }

    [Theory]
    [InlineData("open", false, PullRequestState.Open)]
    [InlineData("closed", false, PullRequestState.Closed)]
    [InlineData("closed", true, PullRequestState.Merged)]
    public async Task Reading_the_pull_request_gives_its_state(string state, bool merged, PullRequestState expected)
    {
        using HostFixture fixture = new();
        fixture.Handler.Answer(HttpStatusCode.OK, Json.PullRequest(number: 12, sha: HostFixture.Commit, state: state, merged: merged));

        HostResult<PullRequestStatus> result = await fixture.Host.ReadPullRequestAsync(HostFixture.Repository, 12, HostFixture.Token, TestContext.Current.CancellationToken);

        result.ShouldBe(new HostSucceeded<PullRequestStatus>(new PullRequestStatus(12, expected, HostFixture.Commit)));
        RecordedRequest request = fixture.Handler.Requests.ShouldHaveSingleItem();
        request.Method.ShouldBe(HttpMethod.Get);
        request.Uri.ShouldBe(new Uri("https://api.github.com/repos/octo-org/hello.world/pulls/12"));
    }

    [Fact]
    public async Task Every_request_of_a_full_open_wait_and_merge_goes_to_api_github_com_over_https()
    {
        using HostFixture fixture = new();
        fixture.Handler.Answer(HttpStatusCode.OK, Json.Repository)
            .Answer(HttpStatusCode.OK, Json.PullRequestList())
            .Answer(HttpStatusCode.Created, Json.PullRequest(sha: HostFixture.Commit))
            .Answer(HttpStatusCode.OK, Json.CheckRuns(1, ("build", "completed", "success")))
            .Answer(HttpStatusCode.OK, Json.Status())
            .Answer(HttpStatusCode.OK, Json.PullRequest(sha: HostFixture.Commit, state: "closed", merged: true));
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;

        await fixture.Host.OpenAsync(HostFixture.Repository, Draft, HostFixture.Token, cancellationToken);
        await fixture.Host.ReadChecksAsync(HostFixture.Repository, HostFixture.Commit, HostFixture.Token, cancellationToken);
        await fixture.Host.ReadPullRequestAsync(HostFixture.Repository, 12, HostFixture.Token, cancellationToken);

        fixture.Handler.Requests.Count.ShouldBe(6);
        fixture.Handler.Requests.ShouldAllBe(request => request.Uri.Scheme == "https" && request.Uri.Host == "api.github.com" && request.Uri.IsDefaultPort);
    }

    [Theory]
    [InlineData("-x")]
    [InlineData("+main")]
    [InlineData("a b")]
    [InlineData("a:b")]
    [InlineData("a..b")]
    [InlineData("")]
    public async Task A_branch_that_breaks_the_push_name_rules_is_never_sent(string branch)
    {
        using HostFixture fixture = new();

        await Should.ThrowAsync<ArgumentException>(() => fixture.Host.OpenAsync(HostFixture.Repository, Draft with { Branch = branch }, HostFixture.Token, TestContext.Current.CancellationToken));

        fixture.Handler.Requests.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("abc")]
    [InlineData("AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA")]
    [InlineData("aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa/")]
    [InlineData("aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa")]
    public async Task A_commit_that_is_not_40_or_64_hex_is_never_sent(string commit)
    {
        using HostFixture fixture = new();

        await Should.ThrowAsync<ArgumentException>(() => fixture.Host.ReadChecksAsync(HostFixture.Repository, commit, HostFixture.Token, TestContext.Current.CancellationToken));

        fixture.Handler.Requests.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_sha256_commit_is_accepted()
    {
        using HostFixture fixture = new();
        string commit = new('c', 64);
        fixture.Handler.Answer(HttpStatusCode.OK, Json.CheckRuns(0)).Answer(HttpStatusCode.OK, Json.Status());

        HostResult<ChecksReport> result = await fixture.Host.ReadChecksAsync(HostFixture.Repository, commit, HostFixture.Token, TestContext.Current.CancellationToken);

        result.ShouldBeOfType<HostSucceeded<ChecksReport>>();
        fixture.Handler.Requests[0].Uri.AbsolutePath.ShouldContain(commit);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-3)]
    public async Task A_pull_request_number_must_be_positive(int number)
    {
        using HostFixture fixture = new();

        await Should.ThrowAsync<ArgumentException>(() => fixture.Host.ReadPullRequestAsync(HostFixture.Repository, number, HostFixture.Token, TestContext.Current.CancellationToken));

        fixture.Handler.Requests.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("gitlab.com", "octo-org", "hello.world")]
    [InlineData("github.com", "octo-org/x", "hello.world")]
    [InlineData("github.com", "octo-org", "..")]
    [InlineData("github.com", "octo-org", "a?b")]
    public async Task A_repository_that_breaks_the_rules_is_never_sent(string host, string owner, string name)
    {
        using HostFixture fixture = new();

        await Should.ThrowAsync<ArgumentException>(() => fixture.Host.ReadRepositoryAsync(new PullRequestRepository(host, owner, name), HostFixture.Token, TestContext.Current.CancellationToken));

        fixture.Handler.Requests.ShouldBeEmpty();
    }
}
