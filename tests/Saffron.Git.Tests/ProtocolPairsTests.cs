using Microsoft.Extensions.Logging.Abstractions;
using Saffron.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Git.Tests;

/// <summary>
/// Infosec over feature 0035, R-087: git takes a user's <c>protocol.&lt;name&gt;.allow</c> over <c>protocol.allow</c>, so a global
/// <c>protocol.https.allow=always</c> (or <c>file</c>) beat Saffron's <c>protocol.allow=never</c> on every call but the push. Each
/// protocol is now named never on every call but the push, against a user configuration in an isolated home that allows them.
/// </summary>
[HostOnly(HostNeed.RealGit)]
public sealed class ProtocolPairsTests : IDisposable
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(30);

    private readonly GitSandbox _sandbox = new();

    public ProtocolPairsTests() =>
        File.WriteAllText(Path.Combine(_sandbox.Home, ".gitconfig"), "[protocol \"https\"]\n\tallow = always\n[protocol \"file\"]\n\tallow = always\n[protocol]\n\tallow = always\n");

    public void Dispose() => _sandbox.Dispose();

    private static CancellationToken Token => GitSandbox.Token;

    private GitRunner Runner() => new(new GitOptions { PassThroughEnvironment = new Dictionary<string, string> { ["PATH"] = _sandbox.PathValue, ["HOME"] = _sandbox.Home } }, NullLogger.Instance);

    private static string Git => File.Exists("/usr/bin/git") ? "/usr/bin/git" : "git";

    [Theory]
    [InlineData("https")]
    [InlineData("file")]
    public async Task Under_saffrons_environment_the_users_allowed_protocol_reads_as_never(string protocol)
    {
        GitRun read = await Runner().RunAsync(Git, "test", ["--no-pager", "config", "--get", "protocol." + protocol + ".allow"], readOnly: true, [], Patience, Token);

        read.Text.Trim().ShouldBe("never");
    }

    [Fact]
    public async Task A_fetch_from_a_file_remote_the_user_allows_is_refused()
    {
        string repository = _sandbox.Repository();
        string other = _sandbox.Repository("other");

        GitRun fetched = await Runner().RunAsync(Git, "test", ["--no-pager", "-C", repository, "fetch", "-q", "file://" + other, "main"], readOnly: false, [], Patience, Token);

        fetched.ExitCode.ShouldNotBe(0);
        fetched.ErrorText.ShouldContain("transport 'file' not allowed");
        _sandbox.PlainGit(repository, "fetch", "-q", "file://" + other, "main").Exit.ShouldBe(0);
    }
}
