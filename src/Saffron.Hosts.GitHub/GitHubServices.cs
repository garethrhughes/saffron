using System.Net.Http.Headers;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Saffron.Core.PullRequests;

namespace Saffron.Hosts.GitHub;

/// <summary>Registers the GitHub.com host and its one typed HTTP client (feature 0036, AC-4; the dotnet overlay's IHttpClientFactory).</summary>
public static class GitHubServices
{
    /// <summary>
    /// Adds <see cref="GitHubClient"/> through <c>IHttpClientFactory</c> (base address <c>https://api.github.com/</c>, a 5 s limit, the
    /// fixed headers, redirects off, the HTTP client's own logging removed) and <see cref="GitHubPullRequestHost"/> as an
    /// <see cref="IPullRequestHost"/>. A <see cref="TimeProvider"/> already registered is used; otherwise the system clock.
    /// </summary>
    /// <returns>The client's builder, so a test can put a fake primary handler in place of the network.</returns>
    public static IHttpClientBuilder AddGitHubPullRequestHost(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton<IPullRequestHost, GitHubPullRequestHost>();
        return services.AddHttpClient<GitHubClient>(Configure)
            .ConfigurePrimaryHttpMessageHandler(CreatePrimaryHandler)
            // The default logging would write each request's URL, which names the owner and repository (ADR 0076, point 4).
            .RemoveAllLoggers();
    }

    /// <summary>
    /// The handler that reaches the network. Redirects are never followed: a 301 is reported as the repository moved, and the token
    /// cannot be carried anywhere else. Certificate checks are the system's, and the user's proxy settings apply.
    /// </summary>
    internal static SocketsHttpHandler CreatePrimaryHandler() => new() { AllowAutoRedirect = false };

    private static void Configure(HttpClient client)
    {
        client.BaseAddress = GitHubApi.BaseAddress;
        client.Timeout = GitHubApi.Timeout;
        client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue(GitHubApi.MediaType));
        client.DefaultRequestHeaders.Add(GitHubApi.ApiVersionHeader, GitHubApi.ApiVersion);
        client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue(GitHubApi.UserAgent, null));
    }
}
