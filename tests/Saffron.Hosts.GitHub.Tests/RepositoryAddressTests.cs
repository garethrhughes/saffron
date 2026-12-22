using Saffron.Core.PullRequests;
using Saffron.Hosts.GitHub.Tests.Support;
using Shouldly;
using Xunit;

namespace Saffron.Hosts.GitHub.Tests;

/// <summary>Feature 0036, AC-1: the owner and repository from the push address, in its three forms, with strict names.</summary>
public sealed class RepositoryAddressTests
{
    [Theory]
    [InlineData("https://github.com/octo-org/hello.world")]
    [InlineData("https://github.com/octo-org/hello.world.git")]
    [InlineData("https://github.com/octo-org/hello.world/")]
    [InlineData("https://github.com/octo-org/hello.world.git/")]
    [InlineData("https://someone@github.com/octo-org/hello.world.git")]
    [InlineData("ssh://git@github.com/octo-org/hello.world.git")]
    [InlineData("ssh://git@github.com/octo-org/hello.world")]
    [InlineData("git@github.com:octo-org/hello.world.git")]
    [InlineData("git@github.com:octo-org/hello.world")]
    [InlineData("git@github.com:octo-org/hello.world.git/")]
    [InlineData("https://GITHUB.COM/octo-org/hello.world")]
    [InlineData("git@GitHub.com:octo-org/hello.world.git")]
    public void Each_form_names_the_owner_and_repository(string address)
    {
        Recognise(address).ShouldBe(new RepositoryRecognised(HostFixture.Repository));
    }

    [Theory]
    [InlineData("https://github.com.evil.example/octo-org/hello.world")]
    [InlineData("https://githhub.com/octo-org/hello.world")]
    [InlineData("https://xn--gthub-n4a.com/octo-org/hello.world")]
    [InlineData("https://gíthub.com/octo-org/hello.world")]
    [InlineData("https://github.com@evil.example/octo-org/hello.world")]
    [InlineData("git@github.com.evil.example:octo-org/hello.world.git")]
    [InlineData("ssh://git@ssh.github.com:443/octo-org/hello.world.git")]
    [InlineData("https://gitlab.com/octo-org/hello.world")]
    [InlineData("https://www.github.com/octo-org/hello.world")]
    [InlineData("/home/someone/repos/hello.world")]
    [InlineData("file:///home/someone/repos/hello.world")]
    [InlineData("ext::ssh -i key github.com %S octo-org/hello.world")]
    [InlineData("")]
    [InlineData("not a url")]
    public void A_look_alike_or_another_host_is_not_github(string address)
    {
        Recognise(address).ShouldBeOfType<NotThisHost>();
    }

    [Theory]
    [InlineData("https://github.com:8443/octo-org/hello.world")]
    [InlineData("ssh://git@github.com:2222/octo-org/hello.world.git")]
    [InlineData("http://github.com/octo-org/hello.world")]
    [InlineData("git://github.com/octo-org/hello.world.git")]
    [InlineData("https://github.com/octo-org")]
    [InlineData("https://github.com/octo-org/hello.world/pulls")]
    [InlineData("https://github.com/octo-org/hello.world?x=1")]
    [InlineData("https://github.com/octo-org/hello.world#readme")]
    [InlineData("https://github.com/octo-org/../hello.world")]
    [InlineData("https://github.com/octo-org/..")]
    [InlineData("https://github.com/octo-org/.")]
    [InlineData("https://github.com/octo-org/.git")]
    [InlineData("https://github.com/-octo/hello.world")]
    [InlineData("https://github.com/octo_org/hello.world")]
    [InlineData("https://github.com/octo-org-with-a-name-that-is-far-too-long-x/hello.world")]
    [InlineData("https://github.com/octo-org/hello%2Fworld")]
    [InlineData("https://github.com/octo-org/hello world")]
    [InlineData("https://github.com//octo-org/hello.world")]
    [InlineData("git@github.com:octo-org/hello.world/extra.git")]
    [InlineData("git@github.com:/octo-org/hello.world.git")]
    public void A_github_address_that_names_no_accepted_repository_is_no_repository(string address)
    {
        Recognise(address).ShouldBeOfType<NoRepository>();
    }

    [Fact]
    public void A_repository_name_of_a_hundred_characters_is_accepted_and_one_more_is_not()
    {
        string hundred = new('r', 100);

        Recognise($"https://github.com/octo-org/{hundred}").ShouldBe(new RepositoryRecognised(new PullRequestRepository("github.com", "octo-org", hundred)));
        Recognise($"https://github.com/octo-org/{hundred}r").ShouldBeOfType<NoRepository>();
    }

    [Fact]
    public void An_owner_of_thirty_nine_characters_is_accepted()
    {
        string owner = "o" + new string('-', 37) + "o";

        Recognise($"git@github.com:{owner}/r.git").ShouldBe(new RepositoryRecognised(new PullRequestRepository("github.com", owner, "r")));
    }

    [Fact]
    public void The_host_names_itself_and_its_link_prefix()
    {
        using HostFixture fixture = new();

        fixture.Host.Host.ShouldBe("github.com");
        fixture.Host.LinkPrefix.ShouldBe("https://github.com/");
    }

    [Fact]
    public void The_link_is_built_from_checked_parts()
    {
        using HostFixture fixture = new();

        fixture.Host.LinkFor(HostFixture.Repository, 12).ShouldBe(new Uri("https://github.com/octo-org/hello.world/pull/12"));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void A_link_needs_a_positive_number(int number)
    {
        using HostFixture fixture = new();

        Should.Throw<ArgumentException>(() => fixture.Host.LinkFor(HostFixture.Repository, number));
    }

    [Fact]
    public void A_link_for_a_repository_that_breaks_the_name_rules_is_refused()
    {
        using HostFixture fixture = new();

        Should.Throw<ArgumentException>(() => fixture.Host.LinkFor(new PullRequestRepository("github.com", "evil.example/x", "r"), 1));
    }

    private static AddressRecognition Recognise(string address)
    {
        using HostFixture fixture = new();
        return fixture.Host.Recognise(address);
    }
}
