using Saffron.Core.Git;
using Saffron.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Git.Tests;

/// <summary>
/// Feature 0036, AC-1: the look-alike push URLs, read as <see cref="PushUrls.Address"/> reads them before any host adapter sees them (moved
/// here from the GitHub adapter's tests, which test its rules on the <see cref="PushAddress"/> this gives). A user name is dropped, a
/// port is kept, and a host that is not plain ASCII, or is percent-encoded, gives no address at all.
/// </summary>
public sealed class PushAddressLookAlikeTests
{
    [Theory]
    [InlineData("https://github.com@evil.example/octo-org/hello.world", "https", "evil.example", null, "octo-org/hello.world")]
    [InlineData("https://someone@github.com/octo-org/hello.world.git", "https", "github.com", null, "octo-org/hello.world.git")]
    [InlineData("https://x-access-token:secret@github.com/octo-org/hello.world.git", "https", "github.com", null, "octo-org/hello.world.git")]
    [InlineData("https://github.com:443/octo-org/hello.world", "https", "github.com", 443, "octo-org/hello.world")]
    [InlineData("ssh://git@ssh.github.com:443/octo-org/hello.world.git", "ssh", "ssh.github.com", 443, "octo-org/hello.world.git")]
    [InlineData("https://xn--gthub-n4a.com/octo-org/hello.world", "https", "xn--gthub-n4a.com", null, "octo-org/hello.world")]
    [InlineData("https://www.github.com/octo-org/hello.world", "https", "www.github.com", null, "octo-org/hello.world")]
    [InlineData("https://githhub.com/octo-org/hello.world", "https", "githhub.com", null, "octo-org/hello.world")]
    [InlineData("git@github.com.evil.example:octo-org/hello.world.git", "ssh", "github.com.evil.example", null, "octo-org/hello.world.git")]
    [InlineData("http://github.com/octo-org/hello.world", "http", "github.com", null, "octo-org/hello.world")]
    [InlineData("git://github.com/octo-org/hello.world.git", "git", "github.com", null, "octo-org/hello.world.git")]
    [InlineData("https://GitHub.com/octo-org/hello.world", "https", "github.com", null, "octo-org/hello.world")]
    public void A_look_alike_gives_the_host_it_really_names(string url, string scheme, string host, int? port, string path)
    {
        PushUrls.Address(url).ShouldBe(new PushAddress(scheme, host, port, path));
    }

    [Theory]
    [InlineData("https://\uFF47\uFF49\uFF54\uFF48\uFF55\uFF42.com/octo-org/hello.world")]
    [InlineData("git@\uFF47\uFF49\uFF54\uFF48\uFF55\uFF42.com:octo-org/hello.world.git")]
    [InlineData("https://g\u00edthub.com/octo-org/hello.world")]
    [InlineData("https://github%2Ecom/octo-org/hello.world")]
    [InlineData("https://%67ithub.com/octo-org/hello.world")]
    [InlineData("https://github.com /octo-org/hello.world")]
    [InlineData("https://G\u0130THUB.COM/octo-org/hello.world")]
    [InlineData("https://\u212Aey.example/octo-org/hello.world")]
    public void A_host_that_is_not_plain_ascii_or_is_percent_encoded_gives_no_address(string url)
    {
        PushUrls.Address(url).ShouldBeNull();
    }
}

/// <summary>Feature 0036, AC-1, end to end: a remote whose host is written in fullwidth letters leaves the destination with no address.</summary>
[HostOnly(HostNeed.RealGit)]
public sealed class FullwidthPushAddressTests : IDisposable
{
    private readonly GitSandbox _sandbox = new();

    public void Dispose() => _sandbox.Dispose();

    [Fact]
    public async Task A_fullwidth_github_remote_has_no_address()
    {
        string repository = _sandbox.Repository();
        _sandbox.Git(repository, "remote", "add", "origin", "https://\uFF47\uFF49\uFF54\uFF48\uFF55\uFF42.com/octo-org/hello.world.git");
        GitTool tool = await _sandbox.ToolAsync();

        PushDestinationRead read = await tool.ReadPushDestinationAsync(new CommitPlace(repository, Path.Combine(repository, ".git"), Path.Combine(repository, ".git"), null), GitSandbox.Token);

        read.ShouldBeOfType<PushDestinationFound>().Destination.Address.ShouldBeNull();
    }
}
