using System.Net;
using Saffron.Core.PullRequests;
using Saffron.Hosts.GitHub.Tests.Support;
using Shouldly;
using Xunit;

namespace Saffron.Hosts.GitHub.Tests;

/// <summary>Feature 0036, AC-4 and AC-8: each HTTP status maps to one code.</summary>
public sealed class StatusMappingTests
{
    private static readonly PullRequestDraft Draft = new("feature", "Title", "Body", Draft: false);

    [Theory]
    [InlineData(HttpStatusCode.MovedPermanently, PullRequestCodes.RepositoryMoved)]
    [InlineData(HttpStatusCode.Found, PullRequestCodes.UnexpectedResponse)]
    [InlineData(HttpStatusCode.TemporaryRedirect, PullRequestCodes.UnexpectedResponse)]
    [InlineData(HttpStatusCode.PermanentRedirect, PullRequestCodes.UnexpectedResponse)]
    [InlineData(HttpStatusCode.NotModified, PullRequestCodes.UnexpectedResponse)]
    [InlineData(HttpStatusCode.Unauthorized, PullRequestCodes.TokenRefused)]
    [InlineData(HttpStatusCode.Forbidden, PullRequestCodes.NoAccess)]
    [InlineData(HttpStatusCode.NotFound, PullRequestCodes.NoAccess)]
    [InlineData(HttpStatusCode.Gone, PullRequestCodes.UnexpectedResponse)]
    [InlineData(HttpStatusCode.UnprocessableEntity, PullRequestCodes.Invalid)]
    [InlineData(HttpStatusCode.NoContent, PullRequestCodes.UnexpectedResponse)]
    [InlineData(HttpStatusCode.Accepted, PullRequestCodes.UnexpectedResponse)]
    [InlineData(HttpStatusCode.BadRequest, PullRequestCodes.UnexpectedResponse)]
    public async Task Each_status_reading_the_repository_maps_to_its_code(HttpStatusCode status, string code)
    {
        using HostFixture fixture = new();
        fixture.Handler.Answer(status, status == HttpStatusCode.NoContent ? null : """{"message":"x"}""", response =>
        {
            if ((int)status is >= 300 and < 400)
            {
                response.Headers.Location = new Uri("https://api.github.com/repositories/1");
            }
        });

        HostResult<HostedRepository> result = await fixture.Host.ReadRepositoryAsync(HostFixture.Repository, HostFixture.Token, TestContext.Current.CancellationToken);

        result.ShouldBe(new HostFailed<HostedRepository>(code));
    }

    [Fact]
    public async Task A_redirect_is_never_followed()
    {
        using HostFixture fixture = new();
        fixture.Handler.Answer(HttpStatusCode.MovedPermanently, null, response => response.Headers.Location = new Uri("https://api.github.com/repositories/1"));

        await fixture.Host.ReadPullRequestAsync(HostFixture.Repository, 3, HostFixture.Token, TestContext.Current.CancellationToken);

        fixture.Handler.Requests.ShouldHaveSingleItem();
    }

    [Theory]
    [InlineData(HttpStatusCode.Forbidden)]
    [InlineData(HttpStatusCode.TooManyRequests)]
    public async Task A_rate_limit_names_the_reset_time(HttpStatusCode status)
    {
        using HostFixture fixture = new();
        DateTimeOffset reset = fixture.Time.GetUtcNow().AddMinutes(7);
        fixture.Handler.Answer(status, """{"message":"API rate limit exceeded"}""", response =>
        {
            response.Headers.Add("x-ratelimit-remaining", "0");
            response.Headers.Add("x-ratelimit-reset", reset.ToUnixTimeSeconds().ToString(System.Globalization.CultureInfo.InvariantCulture));
        });

        HostResult<PullRequestStatus> result = await fixture.Host.ReadPullRequestAsync(HostFixture.Repository, 3, HostFixture.Token, TestContext.Current.CancellationToken);

        result.ShouldBe(new HostFailed<PullRequestStatus>(PullRequestCodes.RateLimited, DateTimeOffset.FromUnixTimeSeconds(reset.ToUnixTimeSeconds())));
    }

    [Fact]
    public async Task A_secondary_rate_limit_waits_the_seconds_it_names()
    {
        using HostFixture fixture = new();
        fixture.Handler.Answer(HttpStatusCode.Forbidden, """{"message":"You have exceeded a secondary rate limit"}""", response => response.Headers.Add("retry-after", "60"));

        HostResult<PullRequestStatus> result = await fixture.Host.ReadPullRequestAsync(HostFixture.Repository, 3, HostFixture.Token, TestContext.Current.CancellationToken);

        result.ShouldBe(new HostFailed<PullRequestStatus>(PullRequestCodes.RateLimited, fixture.Time.GetUtcNow().AddSeconds(60)));
    }

    [Fact]
    public async Task A_secondary_rate_limit_named_only_in_the_body_waits_at_least_a_minute()
    {
        // Infosec over feature 0036, L-2: GitHub can send a secondary limit as a 403 with neither header.
        using HostFixture fixture = new();
        fixture.Handler.Answer(HttpStatusCode.Forbidden, """{"message":"You have exceeded a secondary rate limit. Please wait a few minutes before you try again."}""");

        HostResult<PullRequestStatus> result = await fixture.Host.ReadPullRequestAsync(HostFixture.Repository, 3, HostFixture.Token, TestContext.Current.CancellationToken);

        result.ShouldBe(new HostFailed<PullRequestStatus>(PullRequestCodes.RateLimited, fixture.Time.GetUtcNow().AddSeconds(60)));
    }

    [Fact]
    public async Task A_secondary_rate_limit_that_names_a_shorter_wait_still_waits_a_minute()
    {
        using HostFixture fixture = new();
        fixture.Handler.Answer(HttpStatusCode.Forbidden, """{"message":"You have exceeded a secondary rate limit"}""", response => response.Headers.Add("retry-after", "5"));

        HostResult<PullRequestStatus> result = await fixture.Host.ReadPullRequestAsync(HostFixture.Repository, 3, HostFixture.Token, TestContext.Current.CancellationToken);

        result.ShouldBe(new HostFailed<PullRequestStatus>(PullRequestCodes.RateLimited, fixture.Time.GetUtcNow().AddSeconds(60)));
    }

    [Fact]
    public async Task A_forbidden_with_requests_left_is_no_access()
    {
        using HostFixture fixture = new();
        fixture.Handler.Answer(HttpStatusCode.Forbidden, """{"message":"Resource not accessible by personal access token"}""", response => response.Headers.Add("x-ratelimit-remaining", "4999"));

        HostResult<PullRequestStatus> result = await fixture.Host.ReadPullRequestAsync(HostFixture.Repository, 3, HostFixture.Token, TestContext.Current.CancellationToken);

        result.ShouldBe(new HostFailed<PullRequestStatus>(PullRequestCodes.NoAccess));
    }

    [Theory]
    [InlineData("No commits between main and feature", PullRequestCodes.NoCommitsBetween)]
    [InlineData("Draft pull requests are not supported in this repository.", PullRequestCodes.DraftsUnavailable)]
    [InlineData("Base does not exist", PullRequestCodes.Invalid)]
    public async Task A_named_refusal_of_the_opening_maps_to_its_code(string message, string code)
    {
        using HostFixture fixture = new();
        fixture.Handler.Answer(HttpStatusCode.OK, Json.Repository)
            .Answer(HttpStatusCode.OK, Json.PullRequestList())
            .Answer(HttpStatusCode.UnprocessableEntity, Json.Error("Validation Failed", message));

        HostResult<OpenedPullRequest> result = await fixture.Host.OpenAsync(HostFixture.Repository, Draft, HostFixture.Token, TestContext.Current.CancellationToken);

        result.ShouldBe(new HostFailed<OpenedPullRequest>(code));
    }

    [Fact]
    public async Task A_refusal_named_in_the_top_message_maps_too()
    {
        using HostFixture fixture = new();
        fixture.Handler.Answer(HttpStatusCode.OK, Json.Repository)
            .Answer(HttpStatusCode.OK, Json.PullRequestList())
            .Answer(HttpStatusCode.UnprocessableEntity, """{"message":"Draft pull requests are not supported in this repository."}""");

        HostResult<OpenedPullRequest> result = await fixture.Host.OpenAsync(HostFixture.Repository, Draft with { Draft = true }, HostFixture.Token, TestContext.Current.CancellationToken);

        result.ShouldBe(new HostFailed<OpenedPullRequest>(PullRequestCodes.DraftsUnavailable));
    }

    [Fact]
    public async Task One_opened_meanwhile_by_another_is_found_and_returned()
    {
        using HostFixture fixture = new();
        fixture.Handler.Answer(HttpStatusCode.OK, Json.Repository)
            .Answer(HttpStatusCode.OK, Json.PullRequestList())
            .Answer(HttpStatusCode.UnprocessableEntity, Json.Error("Validation Failed", "A pull request already exists for octo-org:feature."))
            .Answer(HttpStatusCode.OK, Json.PullRequestList(Json.ListedPullRequest(number: 21, sha: HostFixture.Commit)));

        HostResult<OpenedPullRequest> result = await fixture.Host.OpenAsync(HostFixture.Repository, Draft, HostFixture.Token, TestContext.Current.CancellationToken);

        result.ShouldBe(new HostSucceeded<OpenedPullRequest>(new OpenedPullRequest(21, Draft: false, HostFixture.Commit, AlreadyOpen: true)));
    }

    [Fact]
    public async Task An_already_exists_refusal_whose_lookup_fails_gives_the_lookups_code()
    {
        using HostFixture fixture = new();
        DateTimeOffset reset = fixture.Time.GetUtcNow().AddMinutes(3);
        fixture.Handler.Answer(HttpStatusCode.OK, Json.Repository)
            .Answer(HttpStatusCode.OK, Json.PullRequestList())
            .Answer(HttpStatusCode.UnprocessableEntity, Json.Error("Validation Failed", "A pull request already exists for octo-org:feature."))
            .Answer(HttpStatusCode.Forbidden, """{"message":"API rate limit exceeded"}""", response =>
            {
                response.Headers.Add("x-ratelimit-remaining", "0");
                response.Headers.Add("x-ratelimit-reset", reset.ToUnixTimeSeconds().ToString(System.Globalization.CultureInfo.InvariantCulture));
            });

        HostResult<OpenedPullRequest> result = await fixture.Host.OpenAsync(HostFixture.Repository, Draft, HostFixture.Token, TestContext.Current.CancellationToken);

        result.ShouldBe(new HostFailed<OpenedPullRequest>(PullRequestCodes.RateLimited, DateTimeOffset.FromUnixTimeSeconds(reset.ToUnixTimeSeconds())));
    }

    [Fact]
    public async Task An_already_exists_refusal_whose_lookup_finds_none_is_invalid()
    {
        using HostFixture fixture = new();
        fixture.Handler.Answer(HttpStatusCode.OK, Json.Repository)
            .Answer(HttpStatusCode.OK, Json.PullRequestList())
            .Answer(HttpStatusCode.UnprocessableEntity, Json.Error("Validation Failed", "A pull request already exists for octo-org:feature."))
            .Answer(HttpStatusCode.OK, Json.PullRequestList());

        HostResult<OpenedPullRequest> result = await fixture.Host.OpenAsync(HostFixture.Repository, Draft, HostFixture.Token, TestContext.Current.CancellationToken);

        result.ShouldBe(new HostFailed<OpenedPullRequest>(PullRequestCodes.Invalid));
    }

    [Fact]
    public async Task A_failure_before_the_opening_stops_it()
    {
        using HostFixture fixture = new();
        fixture.Handler.Answer(HttpStatusCode.NotFound, """{"message":"Not Found"}""");

        HostResult<OpenedPullRequest> result = await fixture.Host.OpenAsync(HostFixture.Repository, Draft, HostFixture.Token, TestContext.Current.CancellationToken);

        result.ShouldBe(new HostFailed<OpenedPullRequest>(PullRequestCodes.NoAccess));
        fixture.Handler.Requests.ShouldHaveSingleItem();
    }

    [Fact]
    public async Task A_server_error_after_the_retry_is_unreachable()
    {
        using HostFixture fixture = new();
        fixture.Handler.Answer(HttpStatusCode.BadGateway, "").Answer(HttpStatusCode.ServiceUnavailable, "");

        HostResult<HostedRepository> result = await fixture.Host.ReadRepositoryAsync(HostFixture.Repository, HostFixture.Token, TestContext.Current.CancellationToken);

        result.ShouldBe(new HostFailed<HostedRepository>(PullRequestCodes.Unreachable));
    }

    [Fact]
    public async Task A_failed_connection_is_unreachable()
    {
        using HostFixture fixture = new();
        fixture.Handler.Throw(new HttpRequestException(HttpRequestError.NameResolutionError, "No such host"));

        HostResult<HostedRepository> result = await fixture.Host.ReadRepositoryAsync(HostFixture.Repository, HostFixture.Token, TestContext.Current.CancellationToken);

        result.ShouldBe(new HostFailed<HostedRepository>(PullRequestCodes.Unreachable));
        fixture.Handler.Requests.ShouldHaveSingleItem();
    }
}
