using System.Net;
using Saffron.Core.PullRequests;
using Saffron.Hosts.GitHub.Tests.Support;
using Shouldly;
using Xunit;

namespace Saffron.Hosts.GitHub.Tests;

/// <summary>Feature 0036, AC-4: every response is checked at the boundary; unknown fields are ignored, a missing or odd one fails closed.</summary>
public sealed class ResponseShapeTests
{
    private static readonly PullRequestDraft Draft = new("feature", "Title", "Body", Draft: false);

    [Theory]
    [InlineData("""{"name":"hello.world"}""")]
    [InlineData("""{"default_branch":null}""")]
    [InlineData("""{"default_branch":""}""")]
    [InlineData("""{"default_branch":7}""")]
    [InlineData("""{"default_branch":"-x"}""")]
    [InlineData("""[]""")]
    [InlineData("""not json""")]
    [InlineData("")]
    public async Task A_repository_without_a_usable_default_branch_is_unexpected(string json)
    {
        using HostFixture fixture = new();
        fixture.Handler.Answer(HttpStatusCode.OK, json);

        HostResult<RepositoryFacts> result = await fixture.Host.ReadRepositoryAsync(HostFixture.Repository, HostFixture.Token, TestContext.Current.CancellationToken);

        result.ShouldBe(new HostFailed<RepositoryFacts>(PullRequestCodes.UnexpectedResponse));
    }

    [Theory]
    [InlineData("""{"number":12,"state":"open","merged":false,"draft":false}""")]
    [InlineData("""{"number":12,"state":"open","merged":false,"draft":false,"head":{}}""")]
    [InlineData("""{"number":12,"state":"open","merged":false,"draft":false,"head":{"sha":"zz"}}""")]
    [InlineData("""{"number":0,"state":"open","merged":false,"draft":false,"head":{"sha":"bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb"}}""")]
    [InlineData("""{"number":-1,"state":"open","merged":false,"draft":false,"head":{"sha":"bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb"}}""")]
    [InlineData("""{"number":12,"state":"reopened","merged":false,"draft":false,"head":{"sha":"bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb"}}""")]
    [InlineData("""{"number":12,"state":"open","draft":false,"head":{"sha":"bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb"}}""")]
    [InlineData("""{"number":12,"state":"open","merged":true,"draft":false,"head":{"sha":"bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb"}}""")]
    [InlineData("""{"number":13,"state":"open","merged":false,"draft":false,"head":{"sha":"bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb"}}""")]
    public async Task A_pull_request_with_a_missing_or_odd_field_is_unexpected(string json)
    {
        using HostFixture fixture = new();
        fixture.Handler.Answer(HttpStatusCode.OK, json);

        HostResult<PullRequestStatus> result = await fixture.Host.ReadPullRequestAsync(HostFixture.Repository, 12, HostFixture.Token, TestContext.Current.CancellationToken);

        result.ShouldBe(new HostFailed<PullRequestStatus>(PullRequestCodes.UnexpectedResponse));
    }

    [Theory]
    [InlineData("""{"number":12,"head":{"sha":"bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb"}}""")]
    [InlineData("""{"number":12,"draft":false}""")]
    [InlineData("""{"draft":false,"head":{"sha":"bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb"}}""")]
    public async Task An_opened_pull_request_with_a_missing_field_is_unexpected(string json)
    {
        using HostFixture fixture = new();
        fixture.Handler.Answer(HttpStatusCode.OK, Json.Repository).Answer(HttpStatusCode.OK, Json.PullRequestList()).Answer(HttpStatusCode.Created, json);

        HostResult<OpenedPullRequest> result = await fixture.Host.OpenAsync(HostFixture.Repository, Draft, HostFixture.Token, TestContext.Current.CancellationToken);

        result.ShouldBe(new HostFailed<OpenedPullRequest>(PullRequestCodes.UnexpectedResponse));
    }

    [Theory]
    [InlineData("""{}""")]
    [InlineData("""[{"number":"x"}]""")]
    [InlineData("""[{"number":12,"draft":false}]""")]
    public async Task An_odd_list_of_open_pull_requests_is_unexpected(string json)
    {
        using HostFixture fixture = new();
        fixture.Handler.Answer(HttpStatusCode.OK, Json.Repository).Answer(HttpStatusCode.OK, json);

        HostResult<OpenedPullRequest> result = await fixture.Host.OpenAsync(HostFixture.Repository, Draft, HostFixture.Token, TestContext.Current.CancellationToken);

        result.ShouldBe(new HostFailed<OpenedPullRequest>(PullRequestCodes.UnexpectedResponse));
        fixture.Handler.Requests.ShouldNotContain(request => request.Method == HttpMethod.Post);
    }

    [Fact]
    public async Task An_opening_answered_200_rather_than_201_is_unexpected()
    {
        using HostFixture fixture = new();
        fixture.Handler.Answer(HttpStatusCode.OK, Json.Repository).Answer(HttpStatusCode.OK, Json.PullRequestList()).Answer(HttpStatusCode.OK, Json.PullRequest());

        HostResult<OpenedPullRequest> result = await fixture.Host.OpenAsync(HostFixture.Repository, Draft, HostFixture.Token, TestContext.Current.CancellationToken);

        result.ShouldBe(new HostFailed<OpenedPullRequest>(PullRequestCodes.UnexpectedResponse));
    }

    [Theory]
    [InlineData("""{"check_runs":[]}""")]
    [InlineData("""{"total_count":1}""")]
    [InlineData("""{"total_count":1,"check_runs":[{"status":"completed","conclusion":"success"}]}""")]
    [InlineData("""{"total_count":1,"check_runs":[{"name":"x","conclusion":"success"}]}""")]
    [InlineData("""{"total_count":-1,"check_runs":[]}""")]
    public async Task Odd_check_runs_are_unexpected(string json)
    {
        using HostFixture fixture = new();
        fixture.Handler.Answer(HttpStatusCode.OK, json).Answer(HttpStatusCode.OK, Json.Status());

        HostResult<ChecksReport> result = await fixture.Host.ReadChecksAsync(HostFixture.Repository, HostFixture.Commit, HostFixture.Token, TestContext.Current.CancellationToken);

        result.ShouldBe(new HostFailed<ChecksReport>(PullRequestCodes.UnexpectedResponse));
    }

    [Theory]
    [InlineData("""{"state":"pending"}""")]
    [InlineData("""{"statuses":[{"state":"success"}]}""")]
    [InlineData("""{"statuses":[{"context":"x"}]}""")]
    [InlineData("""{"statuses":[{"context":"x","state":"weird"}]}""")]
    public async Task An_odd_combined_status_is_unexpected(string json)
    {
        using HostFixture fixture = new();
        fixture.Handler.Answer(HttpStatusCode.OK, Json.CheckRuns(0)).Answer(HttpStatusCode.OK, json);

        HostResult<ChecksReport> result = await fixture.Host.ReadChecksAsync(HostFixture.Repository, HostFixture.Commit, HostFixture.Token, TestContext.Current.CancellationToken);

        result.ShouldBe(new HostFailed<ChecksReport>(PullRequestCodes.UnexpectedResponse));
    }

    [Fact]
    public async Task A_failure_reading_the_status_fails_the_whole_read()
    {
        using HostFixture fixture = new();
        fixture.Handler.Answer(HttpStatusCode.OK, Json.CheckRuns(0)).Answer(HttpStatusCode.NotFound, """{"message":"Not Found"}""");

        HostResult<ChecksReport> result = await fixture.Host.ReadChecksAsync(HostFixture.Repository, HostFixture.Commit, HostFixture.Token, TestContext.Current.CancellationToken);

        result.ShouldBe(new HostFailed<ChecksReport>(PullRequestCodes.NoAccess));
    }

    [Fact]
    public async Task Extra_fields_are_ignored()
    {
        using HostFixture fixture = new();
        fixture.Handler.Answer(HttpStatusCode.OK, """{"default_branch":"trunk","surprise":{"nested":[1,2,3]},"has_downloads":true}""");

        HostResult<RepositoryFacts> result = await fixture.Host.ReadRepositoryAsync(HostFixture.Repository, HostFixture.Token, TestContext.Current.CancellationToken);

        result.ShouldBe(new HostSucceeded<RepositoryFacts>(new RepositoryFacts("trunk")));
    }
}
