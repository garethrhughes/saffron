using System.Net;
using System.Net.Sockets;
using System.Text;
using Saffron.Core.PullRequests;
using Saffron.Hosts.GitHub.Tests.Support;
using Shouldly;
using Xunit;

namespace Saffron.Hosts.GitHub.Tests;

/// <summary>Feature 0036, AC-4: one GET retry and no POST retry, the 5 s limit, the 1 MiB cap, and the look-again after a timed-out opening.</summary>
public sealed class RetryAndLimitTests
{
    private static readonly PullRequestDraft Draft = new("feature", "Title", "Body", Draft: false);

    private static HttpRequestException Reset() =>
        new(HttpRequestError.ConnectionError, "reset", new IOException("reset", new SocketException((int)SocketError.ConnectionReset)));

    [Fact]
    public async Task A_get_is_retried_once_after_a_server_error()
    {
        using HostFixture fixture = new();
        fixture.Handler.Answer(HttpStatusCode.InternalServerError, "").Answer(HttpStatusCode.OK, Json.Repository);

        HostResult<RepositoryFacts> result = await fixture.Host.ReadRepositoryAsync(HostFixture.Repository, HostFixture.Token, TestContext.Current.CancellationToken);

        result.ShouldBe(new HostSucceeded<RepositoryFacts>(new RepositoryFacts("main")));
        fixture.Handler.Requests.Count.ShouldBe(2);
    }

    [Fact]
    public async Task A_get_is_retried_once_after_a_connection_reset()
    {
        using HostFixture fixture = new();
        fixture.Handler.Throw(Reset()).Answer(HttpStatusCode.OK, Json.Repository);

        HostResult<RepositoryFacts> result = await fixture.Host.ReadRepositoryAsync(HostFixture.Repository, HostFixture.Token, TestContext.Current.CancellationToken);

        result.ShouldBe(new HostSucceeded<RepositoryFacts>(new RepositoryFacts("main")));
        fixture.Handler.Requests.Count.ShouldBe(2);
    }

    [Fact]
    public async Task A_get_is_retried_only_once()
    {
        using HostFixture fixture = new();
        fixture.Handler.Throw(Reset()).Throw(Reset());

        HostResult<RepositoryFacts> result = await fixture.Host.ReadRepositoryAsync(HostFixture.Repository, HostFixture.Token, TestContext.Current.CancellationToken);

        result.ShouldBe(new HostFailed<RepositoryFacts>(PullRequestCodes.Unreachable));
        fixture.Handler.Requests.Count.ShouldBe(2);
    }

    [Theory]
    [InlineData(HttpStatusCode.NotFound)]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.Forbidden)]
    public async Task A_get_is_not_retried_after_a_client_error(HttpStatusCode status)
    {
        using HostFixture fixture = new();
        fixture.Handler.Answer(status, """{"message":"x"}""");

        await fixture.Host.ReadRepositoryAsync(HostFixture.Repository, HostFixture.Token, TestContext.Current.CancellationToken);

        fixture.Handler.Requests.ShouldHaveSingleItem();
    }

    [Fact]
    public async Task The_opening_post_is_never_retried_after_a_server_error()
    {
        using HostFixture fixture = new();
        fixture.Handler.Answer(HttpStatusCode.OK, Json.Repository)
            .Answer(HttpStatusCode.OK, Json.PullRequestList())
            .Answer(HttpStatusCode.BadGateway, "");

        HostResult<OpenedPullRequest> result = await fixture.Host.OpenAsync(HostFixture.Repository, Draft, HostFixture.Token, TestContext.Current.CancellationToken);

        result.ShouldBe(new HostFailed<OpenedPullRequest>(PullRequestCodes.Unreachable));
        fixture.Handler.Requests.Count(request => request.Method == HttpMethod.Post).ShouldBe(1);
        fixture.Handler.Requests.Count.ShouldBe(3);
    }

    [Fact]
    public async Task The_opening_post_is_never_retried_after_a_connection_reset()
    {
        using HostFixture fixture = new();
        fixture.Handler.Answer(HttpStatusCode.OK, Json.Repository)
            .Answer(HttpStatusCode.OK, Json.PullRequestList())
            .Throw(Reset());

        HostResult<OpenedPullRequest> result = await fixture.Host.OpenAsync(HostFixture.Repository, Draft, HostFixture.Token, TestContext.Current.CancellationToken);

        result.ShouldBe(new HostFailed<OpenedPullRequest>(PullRequestCodes.Unreachable));
        fixture.Handler.Requests.Count.ShouldBe(3);
    }

    [Fact]
    public async Task A_call_that_runs_past_five_seconds_is_timed_out()
    {
        using HostFixture fixture = new();
        fixture.Handler.Hang();

        Task<HostResult<RepositoryFacts>> reading = fixture.Host.ReadRepositoryAsync(HostFixture.Repository, HostFixture.Token, TestContext.Current.CancellationToken);
        await PassFiveSecondsOnceItWaitsAsync(fixture, reading);

        (await reading).ShouldBe(new HostFailed<RepositoryFacts>(PullRequestCodes.TimedOut));
        fixture.Handler.Requests.ShouldHaveSingleItem();
    }

    [Fact]
    public async Task A_timed_out_opening_looks_once_more_and_finds_it()
    {
        using HostFixture fixture = new();
        fixture.Handler.Answer(HttpStatusCode.OK, Json.Repository)
            .Answer(HttpStatusCode.OK, Json.PullRequestList())
            .Hang()
            .Answer(HttpStatusCode.OK, Json.PullRequestList(Json.ListedPullRequest(number: 30, sha: HostFixture.Commit)));

        Task<HostResult<OpenedPullRequest>> opening = fixture.Host.OpenAsync(HostFixture.Repository, Draft, HostFixture.Token, TestContext.Current.CancellationToken);
        await PassFiveSecondsOnceItWaitsAsync(fixture, opening);

        (await opening).ShouldBe(new HostSucceeded<OpenedPullRequest>(new OpenedPullRequest(30, Draft: false, HostFixture.Commit, AlreadyOpen: false)));
        fixture.Handler.Requests.Select(request => request.Method).ShouldBe([HttpMethod.Get, HttpMethod.Get, HttpMethod.Post, HttpMethod.Get]);
    }

    [Fact]
    public async Task A_timed_out_opening_that_finds_none_is_timed_out()
    {
        using HostFixture fixture = new();
        fixture.Handler.Answer(HttpStatusCode.OK, Json.Repository)
            .Answer(HttpStatusCode.OK, Json.PullRequestList())
            .Hang()
            .Answer(HttpStatusCode.OK, Json.PullRequestList());

        Task<HostResult<OpenedPullRequest>> opening = fixture.Host.OpenAsync(HostFixture.Repository, Draft, HostFixture.Token, TestContext.Current.CancellationToken);
        await PassFiveSecondsOnceItWaitsAsync(fixture, opening);

        (await opening).ShouldBe(new HostFailed<OpenedPullRequest>(PullRequestCodes.TimedOut));
        fixture.Handler.Requests.Count.ShouldBe(4);
    }

    [Fact]
    public async Task The_callers_cancel_is_cancelled_not_timed_out()
    {
        using HostFixture fixture = new();
        using CancellationTokenSource cancel = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        fixture.Handler.Hang();

        Task<HostResult<RepositoryFacts>> reading = fixture.Host.ReadRepositoryAsync(HostFixture.Repository, HostFixture.Token, cancel.Token);
        if (await Task.WhenAny(reading, fixture.Handler.Waiting.Task) != reading)
        {
            await cancel.CancelAsync();
        }


        (await reading).ShouldBe(new HostFailed<RepositoryFacts>(PullRequestCodes.Cancelled));
    }

    [Fact]
    public async Task A_body_over_one_mebibyte_is_too_large()
    {
        using HostFixture fixture = new();
        string padding = new('x', 1024 * 1024);
        fixture.Handler.Answer(HttpStatusCode.OK, $$"""{"default_branch":"main","pad":"{{padding}}"}""");

        HostResult<RepositoryFacts> result = await fixture.Host.ReadRepositoryAsync(HostFixture.Repository, HostFixture.Token, TestContext.Current.CancellationToken);

        result.ShouldBe(new HostFailed<RepositoryFacts>(PullRequestCodes.ResponseTooLarge));
    }

    [Fact]
    public async Task A_body_over_the_cap_with_no_length_given_is_too_large()
    {
        using HostFixture fixture = new();
        byte[] bytes = Encoding.UTF8.GetBytes($$"""{"default_branch":"main","pad":"{{new string('x', 1024 * 1024)}}"}""");
        fixture.Handler.Answer((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(new UnknownLengthStream(bytes)) }));

        HostResult<RepositoryFacts> result = await fixture.Host.ReadRepositoryAsync(HostFixture.Repository, HostFixture.Token, TestContext.Current.CancellationToken);

        result.ShouldBe(new HostFailed<RepositoryFacts>(PullRequestCodes.ResponseTooLarge));
    }

    [Fact]
    public async Task A_body_just_under_the_cap_is_read()
    {
        using HostFixture fixture = new();
        string head = "{\"default_branch\":\"main\",\"pad\":\"";
        string json = head + new string('x', (1024 * 1024) - head.Length - 2) + "\"}";
        Encoding.UTF8.GetByteCount(json).ShouldBe(1024 * 1024);
        fixture.Handler.Answer(HttpStatusCode.OK, json);

        HostResult<RepositoryFacts> result = await fixture.Host.ReadRepositoryAsync(HostFixture.Repository, HostFixture.Token, TestContext.Current.CancellationToken);

        result.ShouldBe(new HostSucceeded<RepositoryFacts>(new RepositoryFacts("main")));
    }

    /// <summary>
    /// Once the call is waiting on its answer (a definite signal from the handler) and its limit's timer is armed, moves the clock
    /// past five seconds. A call that ends first is left to its assertion.
    /// </summary>
    private static async Task PassFiveSecondsOnceItWaitsAsync(HostFixture fixture, Task call)
    {
        if (await Task.WhenAny(call, fixture.Handler.Waiting.Task) == call)
        {
            return;
        }

        await fixture.Time.ArmedAtAsync(TimeSpan.FromSeconds(5).Ticks, TestContext.Current.CancellationToken);
        fixture.Time.Advance(TimeSpan.FromSeconds(5));
    }

    /// <summary>A stream that cannot say its length, so the response has no Content-Length.</summary>
    private sealed class UnknownLengthStream(byte[] bytes) : MemoryStream(bytes)
    {
        public override bool CanSeek => false;

        public override long Length => throw new NotSupportedException();
    }
}
