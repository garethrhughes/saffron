using Saffron.Core.Definitions.Import;
using Shouldly;
using Xunit;

namespace Saffron.Core.Tests.Definitions;

/// <summary>Feature 0012, section 3 and AC-3: only a public https address reaches git.</summary>
public sealed class GitAddressTests
{
    [Theory]
    [InlineData("https://github.com/owner/repo", "https://github.com/owner/repo")]
    [InlineData("https://github.com/owner/repo.git", "https://github.com/owner/repo.git")]
    [InlineData("  https://gitlab.example.org:8443/group/sub/repo  ", "https://gitlab.example.org:8443/group/sub/repo")]
    public void An_https_address_is_accepted(string typed, string address)
    {
        GitAddress.Check(typed).ShouldBe(address);
    }

    [Theory]
    [InlineData("git@github.com:owner/repo.git")]
    [InlineData("ssh://git@github.com/owner/repo")]
    [InlineData("http://github.com/owner/repo")]
    [InlineData("file:///home/someone/repo")]
    [InlineData("ext::sh -c touch% /tmp/x")]
    [InlineData("/home/someone/repo")]
    [InlineData("../repo")]
    [InlineData("git://github.com/owner/repo")]
    [InlineData("https://github.com/owner/repo extra")]
    [InlineData("https://user:secret@github.com/owner/repo")]
    [InlineData("https://token@github.com/owner/repo")]
    [InlineData("https://github.com/owner/repo?x=1")]
    [InlineData("https://github.com/owner/repo#main")]
    [InlineData("https:///owner/repo")]
    [InlineData("https://github.com/owner/re‮po")]
    [InlineData("https://github.com/owner/re\npo")]
    [InlineData("-uhttps://github.com/owner/repo")]
    [InlineData("https://github.com/owner/%2e%2e/x")]
    [InlineData("https://github.com/owner/../repo")]
    [InlineData("https://github.com/owner/./repo")]
    [InlineData("https://github.com/owner/repo/..")]
    [InlineData("")]
    public void Anything_else_is_refused(string typed)
    {
        GitAddress.Check(typed).ShouldBeNull();
    }

    [Fact]
    public void An_address_longer_than_2048_characters_is_refused()
    {
        GitAddress.Check("https://github.com/" + new string('a', 2048)).ShouldBeNull();
    }

    [Fact]
    public void The_shown_address_drops_the_scheme()
    {
        GitAddress.Shown("https://github.com/owner/repo").ShouldBe("github.com/owner/repo");
    }
}
