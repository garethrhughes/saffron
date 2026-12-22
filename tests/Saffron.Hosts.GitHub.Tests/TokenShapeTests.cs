using System.Net;
using Saffron.Contracts.Common;
using Saffron.Core.PullRequests;
using Saffron.Hosts.GitHub.Tests.Support;
using Shouldly;
using Xunit;

namespace Saffron.Hosts.GitHub.Tests;

/// <summary>
/// Feature 0036, AC-3 and AC-4: a token is checked for shape before any request (1 to 255 printable ASCII characters, no space or control
/// character). One that fails is <see cref="PullRequestCodes.TokenRefused"/>: nothing is sent, nothing is thrown, the value is named
/// nowhere.
/// </summary>
public sealed class TokenShapeTests
{
    private static readonly PullRequestDraft Draft = new("feature", "Title", "Body", Draft: false);

    public static TheoryData<string> BadTokens => new()
    {
        "",
        "ghp_abc\rdef",
        "ghp_abc\ndef",
        "ghp_abc\0def",
        "ghp_abc def",
        "ghp_abc\tdef",
        "ghp_ab\u00e9cdef",
        "ghp_\u2028abcdef",
        "ghp_" + new string('a', 252),
    };

    [Theory]
    [MemberData(nameof(BadTokens))]
    public async Task A_token_of_the_wrong_shape_is_refused_before_anything_is_sent(string token)
    {
        using HostFixture fixture = new();
        SecretText secret = new(token);
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;

        (await fixture.Host.ReadRepositoryAsync(HostFixture.Repository, secret, cancellationToken)).ShouldBe(new HostFailed<HostedRepository>(PullRequestCodes.TokenRefused));
        (await fixture.Host.OpenAsync(HostFixture.Repository, Draft, secret, cancellationToken)).ShouldBe(new HostFailed<OpenedPullRequest>(PullRequestCodes.TokenRefused));
        (await fixture.Host.ReadChecksAsync(HostFixture.Repository, HostFixture.Commit, secret, cancellationToken)).ShouldBe(new HostFailed<ChecksReport>(PullRequestCodes.TokenRefused));
        (await fixture.Host.ReadPullRequestAsync(HostFixture.Repository, 1, secret, cancellationToken)).ShouldBe(new HostFailed<PullRequestStatus>(PullRequestCodes.TokenRefused));

        fixture.Handler.Requests.ShouldBeEmpty();
        if (token.Length > 0)
        {
            string logs = string.Join("\n", fixture.Logs.Lines.Select(line => line.Message));
            logs.ShouldNotContain(token);
        }
    }

    [Fact]
    public async Task A_token_of_255_printable_characters_is_sent()
    {
        using HostFixture fixture = new();
        string token = "ghp_" + new string('~', 251);
        fixture.Handler.Answer(HttpStatusCode.OK, Json.Repository);

        HostResult<HostedRepository> result = await fixture.Host.ReadRepositoryAsync(HostFixture.Repository, new SecretText(token), TestContext.Current.CancellationToken);

        result.ShouldBe(new HostSucceeded<HostedRepository>(new HostedRepository("main")));
        fixture.Handler.Requests.ShouldHaveSingleItem().Headers["Authorization"].ShouldBe("Bearer " + token);
    }
}
