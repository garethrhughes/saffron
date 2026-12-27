using Saffron.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Git.Tests;

/// <summary>The tests' own git (<see cref="TestGit"/>): what it did is over when it ends.</summary>
[HostOnly(HostNeed.RealGit)]
public sealed class TestGitTests : IDisposable
{
    private readonly GitSandbox _sandbox = new();

    public void Dispose() => _sandbox.Dispose();

    [Fact]
    public void A_commit_leaves_no_upkeep_running_behind_it()
    {
        string repository = _sandbox.Repository();
        string trace = _sandbox.Combine("trace");

        _sandbox.PlainGitWith(
            new Dictionary<string, string> { ["GIT_TRACE2_EVENT"] = trace }, repository,
            "-c", GitSandbox.Identity, "-c", GitSandbox.Email, "commit", "-q", "--allow-empty", "-m", "second").Exit.ShouldBe(0);

        string[] events = File.ReadAllLines(trace);
        events.ShouldContain(line => line.Contains("\"event\":\"cmd_name\",", StringComparison.Ordinal) && line.Contains("\"name\":\"commit\"", StringComparison.Ordinal));
        events.ShouldNotContain(line => line.Contains("\"event\":\"child_start\"", StringComparison.Ordinal));
    }
}
