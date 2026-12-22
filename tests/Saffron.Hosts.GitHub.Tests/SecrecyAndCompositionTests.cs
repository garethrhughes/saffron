using System.Net;
using System.Reflection;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Saffron.Core.PullRequests;
using Saffron.Hosts.GitHub.Tests.Support;
using Shouldly;
using Xunit;

namespace Saffron.Hosts.GitHub.Tests;

/// <summary>Feature 0036, AC-4 and AC-15: the client's composition, and no token, name or text in a log, exception or result.</summary>
public sealed class SecrecyAndCompositionTests
{
    private static readonly PullRequestDraft Draft = new("secret-branch-name", "A very private title", "A very private body", Draft: false);

    [Fact]
    public void The_primary_handler_never_follows_a_redirect()
    {
        using SocketsHttpHandler handler = GitHubServices.CreatePrimaryHandler();

        handler.AllowAutoRedirect.ShouldBeFalse();
    }

    /// <summary>The handler the factory really builds, walked to the end: the network's handler, with redirects off.</summary>
    [Fact]
    public void The_composed_primary_handler_never_follows_a_redirect()
    {
        ServiceCollection services = new();
        services.AddGitHubPullRequestHost();
        using ServiceProvider provider = services.BuildServiceProvider();

        HttpMessageHandler handler = provider.GetRequiredService<IHttpMessageHandlerFactory>().CreateHandler(nameof(GitHubClient));
        while (handler is DelegatingHandler delegating)
        {
            handler = delegating.InnerHandler!;
        }

        handler.ShouldBeOfType<SocketsHttpHandler>().AllowAutoRedirect.ShouldBeFalse();
    }

    [Fact]
    public async Task A_call_never_puts_the_token_in_the_clients_defaults()
    {
        RecordingHandler handler = new();
        handler.Answer(HttpStatusCode.OK, Json.Repository);
        using HttpClient http = new(handler) { BaseAddress = new Uri("https://api.github.com/") };
        GitHubClient client = new(http, NullLogger<GitHubClient>.Instance, TimeProvider.System);

        await client.GetAsync("repository", "repos/octo-org/hello.world", GitHubJsonContext.Default.RepositoryJson, HostFixture.Token, TestContext.Current.CancellationToken);

        handler.Requests.ShouldHaveSingleItem().Headers["Authorization"].ShouldBe("Bearer " + HostFixture.TokenValue);
        http.DefaultRequestHeaders.Authorization.ShouldBeNull();
        http.DefaultRequestHeaders.SelectMany(header => header.Value).ShouldNotContain(value => value.Contains(HostFixture.TokenValue, StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_successful_call_logs_at_debug_and_a_failure_above_it()
    {
        using HostFixture fixture = new();
        fixture.Handler.Answer(HttpStatusCode.OK, Json.Repository).Answer(HttpStatusCode.NotFound, """{"message":"Not Found"}""");
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;

        await fixture.Host.ReadRepositoryAsync(HostFixture.Repository, HostFixture.Token, cancellationToken);
        (string Category, int EventId, string Message, LogLevel Level)[] succeeded = [.. Own(fixture)];
        await fixture.Host.ReadRepositoryAsync(HostFixture.Repository, HostFixture.Token, cancellationToken);
        (string Category, int EventId, string Message, LogLevel Level)[] failed = [.. Own(fixture).Skip(succeeded.Length)];

        succeeded.ShouldNotBeEmpty();
        succeeded.ShouldAllBe(line => line.Level == LogLevel.Debug);
        failed.ShouldContain(line => line.Level >= LogLevel.Information);
    }

    private static IEnumerable<(string Category, int EventId, string Message, LogLevel Level)> Own(HostFixture fixture) =>
        fixture.Logs.Lines.Where(line => line.Category.StartsWith("Saffron.", StringComparison.Ordinal));

    [Fact]
    public void The_client_has_the_fixed_address_the_limit_and_no_token_in_its_defaults()
    {
        ServiceCollection services = new();
        services.AddGitHubPullRequestHost();
        using ServiceProvider provider = services.BuildServiceProvider();

        HttpClient http = provider.GetRequiredService<IHttpClientFactory>().CreateClient(nameof(GitHubClient));

        http.BaseAddress.ShouldBe(new Uri("https://api.github.com/"));
        http.Timeout.ShouldBe(TimeSpan.FromSeconds(5));
        http.DefaultRequestHeaders.Authorization.ShouldBeNull();
        http.DefaultRequestHeaders.UserAgent.ToString().ShouldBe("Saffron");
    }

    [Fact]
    public async Task A_full_open_wait_and_merge_logs_no_token_address_repository_branch_title_body_or_check_name()
    {
        using HostFixture fixture = new();
        fixture.Handler.Answer(HttpStatusCode.OK, Json.Repository)
            .Answer(HttpStatusCode.OK, Json.PullRequestList())
            .Answer(HttpStatusCode.Created, Json.PullRequest(number: 12, sha: HostFixture.Commit))
            .Answer(HttpStatusCode.OK, Json.CheckRuns(1, ("secret-check-name", "completed", "failure")))
            .Answer(HttpStatusCode.OK, Json.Status(("secret-status-name", "success")))
            .Answer(HttpStatusCode.OK, Json.PullRequest(number: 12, sha: HostFixture.Commit, state: "closed", merged: true));
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;

        await fixture.Host.OpenAsync(HostFixture.Repository, Draft, HostFixture.Token, cancellationToken);
        await fixture.Host.ReadChecksAsync(HostFixture.Repository, HostFixture.Commit, HostFixture.Token, cancellationToken);
        await fixture.Host.ReadPullRequestAsync(HostFixture.Repository, 12, HostFixture.Token, cancellationToken);

        string logs = string.Join("\n", fixture.Logs.Lines.Select(line => $"{line.Category} {line.EventId} {line.Message}"));
        fixture.Logs.Lines.ShouldNotBeEmpty();
        foreach (string secret in (string[])[HostFixture.TokenValue, "api.github.com/", "octo-org", "hello.world", "secret-branch-name", "A very private title", "A very private body", "secret-check-name", "secret-status-name", "evil.example", "Bearer"])
        {
            logs.ShouldNotContain(secret, Case.Insensitive);
        }
    }

    [Fact]
    public async Task The_hosts_own_lines_use_its_event_range_and_the_http_clients_logging_is_gone()
    {
        using HostFixture fixture = new();
        fixture.Handler.Answer(HttpStatusCode.OK, Json.Repository);

        await fixture.Host.ReadRepositoryAsync(HostFixture.Repository, HostFixture.Token, TestContext.Current.CancellationToken);

        (string Category, int EventId, string Message, LogLevel Level)[] own = [.. fixture.Logs.Lines.Where(line => line.Category.StartsWith("Saffron.", StringComparison.Ordinal))];
        own.ShouldNotBeEmpty();
        own.ShouldAllBe(line => line.EventId >= 8000 && line.EventId <= 8019);
        fixture.Logs.Lines.ShouldNotContain(line => line.Category.StartsWith("System.Net.Http", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_refusal_and_a_failure_put_no_token_in_the_result_or_an_exception()
    {
        using HostFixture fixture = new();
        fixture.Handler.Answer(HttpStatusCode.Unauthorized, """{"message":"Bad credentials"}""")
            .Throw(new HttpRequestException(HttpRequestError.NameResolutionError, "No such host"));
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;

        HostResult<HostedRepository> refused = await fixture.Host.ReadRepositoryAsync(HostFixture.Repository, HostFixture.Token, cancellationToken);
        HostResult<PullRequestStatus> failed = await fixture.Host.ReadPullRequestAsync(HostFixture.Repository, 1, HostFixture.Token, cancellationToken);

        refused.ToString().ShouldNotContain(HostFixture.TokenValue);
        failed.ToString().ShouldNotContain(HostFixture.TokenValue);
        string logs = string.Join("\n", fixture.Logs.Lines.Select(line => line.Message));
        logs.ShouldNotContain(HostFixture.TokenValue);
    }

    [Fact]
    public async Task An_argument_refusal_names_no_token()
    {
        using HostFixture fixture = new();

        ArgumentException refusal = await Should.ThrowAsync<ArgumentException>(() => fixture.Host.OpenAsync(HostFixture.Repository, Draft with { Branch = "-x" }, HostFixture.Token, TestContext.Current.CancellationToken));

        refusal.ToString().ShouldNotContain(HostFixture.TokenValue);
        refusal.ToString().ShouldNotContain("-x");
    }

    [Fact]
    public void The_host_keeps_no_token_field()
    {
        Type[] types = [typeof(GitHubPullRequestHost), typeof(GitHubClient)];

        foreach (Type type in types)
        {
            type.GetFields(BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
                .ShouldNotContain(field => field.FieldType == typeof(Saffron.Contracts.Common.SecretText), type.Name);
        }
    }

    [Fact]
    public void The_host_is_registered_once_as_a_pull_request_host()
    {
        ServiceCollection services = new();
        services.AddSingleton<ILoggerFactory, Microsoft.Extensions.Logging.Abstractions.NullLoggerFactory>();
        services.AddGitHubPullRequestHost();
        using ServiceProvider provider = services.BuildServiceProvider();

        provider.GetServices<IPullRequestHost>().ShouldHaveSingleItem().ShouldBeOfType<GitHubPullRequestHost>();
    }
}
