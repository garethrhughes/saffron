using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Saffron.Contracts.Common;
using Saffron.Core.PullRequests;
using Saffron.Engine.Testing;

namespace Saffron.Hosts.GitHub.Tests.Support;

/// <summary>The host as the heads compose it, with the fake handler in place of the network and a clock moved by hand.</summary>
public sealed class HostFixture : IDisposable
{
    public const string TokenValue = "github_pat_CANARY0123456789abcdefTOKEN";

    public static readonly PullRequestRepository Repository = new("github.com", "octo-org", "hello.world");

    public static readonly string Commit = new('a', 40);

    private readonly ServiceProvider _services;

    public HostFixture()
    {
        ServiceCollection services = new();
        services.AddSingleton<TimeProvider>(Time);
        services.AddLogging(logging => logging.SetMinimumLevel(LogLevel.Trace).AddProvider(Logs));
        services.AddGitHubPullRequestHost().ConfigurePrimaryHttpMessageHandler(() => Handler);
        _services = services.BuildServiceProvider();
        Host = _services.GetRequiredService<IPullRequestHost>();
    }

    public RecordingHandler Handler { get; } = new();

    public CapturingLoggerProvider Logs { get; } = new();

    public ManualTimeProvider Time { get; } = new();

    public IPullRequestHost Host { get; }

    public static SecretText Token => new(TokenValue);

    public void Dispose() => _services.Dispose();
}
