using Saffron.Core.Git;
using Saffron.Core.PullRequests;
using Saffron.Hosts.GitHub.Tests.Support;
using Shouldly;
using Xunit;

namespace Saffron.Hosts.GitHub.Tests;

/// <summary>
/// Feature 0036, AC-1: the owner and repository from the push address as <c>Saffron.Git</c> read it (<see cref="PushAddress"/>: scheme,
/// lower-case host, port, path). The raw URL forms and look-alikes are read by <c>PushUrls.Address</c>, tested in Saffron.Git.Tests;
/// here are the host's own rules on what that gives.
/// </summary>
public sealed class RepositoryAddressTests
{
    [Theory]
    [InlineData("https", "octo-org/hello.world")]
    [InlineData("https", "octo-org/hello.world.git")]
    [InlineData("https", "octo-org/hello.world/")]
    [InlineData("https", "octo-org/hello.world.git/")]
    [InlineData("ssh", "octo-org/hello.world.git")]
    [InlineData("ssh", "octo-org/hello.world")]
    [InlineData("ssh", "octo-org/hello.world.git/")]
    public void An_https_or_ssh_address_on_github_names_the_owner_and_repository(string scheme, string path)
    {
        Recognise(new PushAddress(scheme, "github.com", null, path)).ShouldBe(new RepositoryRecognised(HostFixture.Repository));
    }

    /// <summary>
    /// Only exactly <c>github.com</c>. <c>Saffron.Git</c> hands hosts in lower case and refuses one that is not plain ASCII (so a
    /// fullwidth host never arrives); the comparison is ordinal all the same.
    /// </summary>
    [Theory]
    [InlineData("github.com.evil.example")]
    [InlineData("githhub.com")]
    [InlineData("xn--gthub-n4a.com")]
    [InlineData("\uFF47\uFF49\uFF54\uFF48\uFF55\uFF42.com")]
    [InlineData("ssh.github.com")]
    [InlineData("www.github.com")]
    [InlineData("gitlab.com")]
    [InlineData("GITHUB.COM")]
    [InlineData("github.com.")]
    [InlineData("")]
    public void Another_host_is_not_github(string host)
    {
        Recognise(new PushAddress("https", System.Text.RegularExpressions.Regex.Unescape(host), null, "octo-org/hello.world")).ShouldBeOfType<NotThisHost>();
    }

    [Theory]
    [InlineData("http", null)]
    [InlineData("git", null)]
    [InlineData("ftp", null)]
    [InlineData("https", 443)]
    [InlineData("https", 8443)]
    [InlineData("ssh", 22)]
    [InlineData("ssh", 2222)]
    public void Another_scheme_or_any_port_on_github_is_no_repository(string scheme, int? port)
    {
        Recognise(new PushAddress(scheme, "github.com", port, "octo-org/hello.world.git")).ShouldBeOfType<NoRepository>();
    }

    [Theory]
    [InlineData("")]
    [InlineData("octo-org")]
    [InlineData("/octo-org/hello.world")]
    [InlineData("/octo-org/hello.world.git")]
    [InlineData("octo-org/hello.world/pulls")]
    [InlineData("octo-org/hello.world/extra.git")]
    [InlineData("octo-org/../hello.world")]
    [InlineData("octo-org/..")]
    [InlineData("octo-org/.")]
    [InlineData("octo-org/.git")]
    [InlineData("-octo/hello.world")]
    [InlineData("octo_org/hello.world")]
    [InlineData("octo-org-with-a-name-that-is-far-too-long-x/hello.world")]
    [InlineData("octo-org/hello%2Fworld")]
    [InlineData("octo-org/hello world")]
    [InlineData("octo-org//hello.world")]
    [InlineData("octo-org/hello.world//")]
    public void A_path_that_names_no_accepted_repository_is_no_repository(string path)
    {
        Recognise(new PushAddress("https", "github.com", null, path)).ShouldBeOfType<NoRepository>();
    }

    [Fact]
    public void A_repository_name_of_a_hundred_characters_is_accepted_and_one_more_is_not()
    {
        string hundred = new('r', 100);

        Recognise(new PushAddress("https", "github.com", null, $"octo-org/{hundred}")).ShouldBe(new RepositoryRecognised(new PullRequestRepository("github.com", "octo-org", hundred)));
        Recognise(new PushAddress("https", "github.com", null, $"octo-org/{hundred}r")).ShouldBeOfType<NoRepository>();
    }

    [Fact]
    public void An_owner_of_thirty_nine_characters_is_accepted()
    {
        string owner = "o" + new string('-', 37) + "o";

        Recognise(new PushAddress("ssh", "github.com", null, $"{owner}/r.git")).ShouldBe(new RepositoryRecognised(new PullRequestRepository("github.com", owner, "r")));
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

    private static AddressRecognition Recognise(PushAddress address)
    {
        using HostFixture fixture = new();
        return fixture.Host.Recognise(address);
    }
}
