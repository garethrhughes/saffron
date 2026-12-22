using Saffron.Core.Git;
using Saffron.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Git.Tests;

/// <summary>
/// Feature 0036, AC-1: the one effective push URL's scheme, host, port and path, handed to Core in memory only, for a host adapter to
/// read the repository from. The parse on its own, then read from real repositories' configuration (no network).
/// </summary>
public sealed class PushAddressTests
{
    [Theory]
    [InlineData("https://github.com/octo/widgets.git", "https", "github.com", null, "octo/widgets.git")]
    [InlineData("https://github.com/octo/widgets", "https", "github.com", null, "octo/widgets")]
    [InlineData("https://github.com/octo/widgets/", "https", "github.com", null, "octo/widgets/")]
    [InlineData("https://GITHUB.COM/Octo/Widgets.git", "https", "github.com", null, "Octo/Widgets.git")]
    [InlineData("https://someone:hunter2@github.com/octo/widgets.git", "https", "github.com", null, "octo/widgets.git")]
    [InlineData("https://github.com:8443/octo/widgets.git", "https", "github.com", 8443, "octo/widgets.git")]
    [InlineData("ssh://git@github.com/octo/widgets.git", "ssh", "github.com", null, "octo/widgets.git")]
    [InlineData("ssh://git@github.com:2222/octo/widgets.git", "ssh", "github.com", 2222, "octo/widgets.git")]
    [InlineData("git@github.com:octo/widgets.git", "ssh", "github.com", null, "octo/widgets.git")]
    [InlineData("github.com:octo/widgets.git", "ssh", "github.com", null, "octo/widgets.git")]
    [InlineData("git@github.com:/octo/widgets.git", "ssh", "github.com", null, "/octo/widgets.git")]
    [InlineData("https://github.com.evil.example/octo/widgets.git", "https", "github.com.evil.example", null, "octo/widgets.git")]
    [InlineData("https://github.com", "https", "github.com", null, "")]
    public void A_push_url_gives_its_scheme_host_port_and_path(string url, string scheme, string host, int? port, string path)
    {
        PushUrls.Address(url).ShouldBe(new PushAddress(scheme, host, port, path));
    }

    [Theory]
    [InlineData("/home/someone/backup.git")]
    [InlineData("../backup.git")]
    [InlineData("file:///home/someone/backup.git")]
    [InlineData("ext::sh -c touch% /tmp/x")]
    [InlineData("elsewhere://github.com/octo/widgets.git")]
    // Git asks for a program git-remote-HTTPS (2.53.0, 2.56.1).
    [InlineData("HTTPS://github.com/octo/widgets.git")]
    [InlineData("https::https://github.com/octo/widgets.git")]
    [InlineData("https://github.com/octo/widgets.git?access_token=abc")]
    [InlineData("https://github.com/octo/widgets.git#main")]
    [InlineData("https://github.com:notaport/octo/widgets.git")]
    [InlineData("https://github.com:99999/octo/widgets.git")]
    [InlineData("https:///octo/widgets.git")]
    [InlineData("https://gith\u00fcb.com/octo/widgets.git")]
    [InlineData("")]
    public void A_push_url_that_is_no_plain_address_gives_none(string url)
    {
        PushUrls.Address(url).ShouldBeNull();
    }

    /// <summary>
    /// Review of stream A1, Minor 5: an authority with more than one <c>@</c> is read differently by different URL parsers (git's own,
    /// curl's, ssh's), so it names no host Saffron trusts: neither an address nor, for 5b's caption, a host.
    /// </summary>
    [Theory]
    [InlineData("https://a@evil.example@github.com/octo/widgets.git")]
    [InlineData("ssh://a@evil.example@github.com/octo/widgets.git")]
    [InlineData("a@evil.example@github.com:octo/widgets.git")]
    public void An_authority_with_more_than_one_at_sign_names_no_host(string url)
    {
        PushUrls.Address(url).ShouldBeNull();
        PushUrls.Where(url).ShouldBe(new PushWhere(null, false));
    }

    /// <summary>
    /// Review of stream A1, Minor 6 (a 5b bug): git's <c>is_url</c> takes <c>://</c> as a scheme's end only when everything before it is a
    /// scheme name (a letter, then letters, digits, <c>+</c>, <c>-</c> or <c>.</c>). Anything else with a slash before its first colon is a
    /// local path to git's URL rules, and Saffron reads it as one: the stricter reading, which the in-tree folder check then covers.
    /// </summary>
    [Theory]
    [InlineData("tools/r://x")]
    [InlineData("./r://x")]
    public void A_double_slash_after_something_that_is_no_scheme_name_is_a_local_path(string url)
    {
        PushUrls.LocalPath(url).ShouldBe(url);
        PushUrls.Where(url).ShouldBe(new PushWhere(null, true));
        PushUrls.Address(url).ShouldBeNull();
    }

    /// <summary>With no slash before its first colon, git's rules make it the scp-like <c>host:path</c> form, not a URL with a scheme.</summary>
    [Theory]
    [InlineData("a_b://x", "a_b")]
    [InlineData("1abc://x/y", "1abc")]
    public void A_double_slash_after_something_that_is_no_scheme_name_and_has_no_slash_is_the_scp_form(string url, string host)
    {
        PushUrls.LocalPath(url).ShouldBeNull();
        PushUrls.Address(url).ShouldNotBeNull().ShouldBe(new PushAddress("ssh", host, null, url[(url.IndexOf(':', StringComparison.Ordinal) + 1)..]));
    }

    [Theory]
    [InlineData("git+ssh://github.com/octo/widgets.git", "git+ssh")]
    // A scheme all the same, though not git's own: neither a folder nor the scp form, whose host would be its name.
    [InlineData("svn.x-y://github.com/octo/widgets.git", null)]
    public void A_scheme_name_may_hold_a_plus_a_dot_and_a_dash(string url, string? scheme)
    {
        PushUrls.LocalPath(url).ShouldBeNull();
        (PushUrls.Address(url)?.Scheme, PushUrls.Where(url)).ShouldBe((scheme, new PushWhere(scheme is null ? null : "github.com", false)));
    }

    [Fact]
    public void The_address_prints_no_path()
    {
        new PushAddress("https", "github.com", null, "octo/widgets.git").ToString().ShouldNotContain("widgets");
    }
}

/// <summary>Feature 0036, AC-1: <see cref="PushDestination.Address"/> as <see cref="GitTool.ReadPushDestinationAsync"/> reads it.</summary>
[HostOnly(HostNeed.RealGit)]
public sealed class PushDestinationAddressTests : IDisposable
{
    private readonly GitSandbox _sandbox = new();

    public void Dispose() => _sandbox.Dispose();

    private static CommitPlace Checkout(string repository) => new(repository, Path.Combine(repository, ".git"), Path.Combine(repository, ".git"), null);

    private async Task<PushAddress?> AddressAsync(string repository)
    {
        GitTool tool = await _sandbox.ToolAsync();
        return (await tool.ReadPushDestinationAsync(Checkout(repository), GitSandbox.Token)).ShouldBeOfType<PushDestinationFound>().Destination.Address;
    }

    [Fact]
    public async Task One_https_push_url_is_the_address()
    {
        string repository = _sandbox.Repository();
        _sandbox.Git(repository, "remote", "add", "origin", "https://github.com/octo/widgets.git");

        (await AddressAsync(repository)).ShouldBe(new PushAddress("https", "github.com", null, "octo/widgets.git"));
    }

    [Fact]
    public async Task Two_push_urls_on_one_host_are_said_to_be_several_and_give_no_address()
    {
        // Review of stream B, AC-1: the host joined is one name when both URLs are on it, so the count is its own fact.
        string repository = _sandbox.Repository();
        _sandbox.Git(repository, "remote", "add", "origin", "https://github.com/octo/widgets.git");
        _sandbox.Git(repository, "remote", "set-url", "--add", "--push", "origin", "https://github.com/octo/widgets.git");
        _sandbox.Git(repository, "remote", "set-url", "--add", "--push", "origin", "https://github.com/octo/other.git");
        GitTool tool = await _sandbox.ToolAsync();

        PushDestination destination = (await tool.ReadPushDestinationAsync(Checkout(repository), GitSandbox.Token)).ShouldBeOfType<PushDestinationFound>().Destination;

        (destination.SeveralPushUrls, destination.Host, destination.Address).ShouldBe((true, "github.com", (PushAddress?)null));
    }

    [Fact]
    public async Task The_address_is_where_git_really_pushes_after_insteadof()
    {
        string repository = _sandbox.Repository();
        _sandbox.Git(repository, "remote", "add", "origin", "gh:octo/widgets.git");
        _sandbox.Git(repository, "config", "url.git@github.com:.insteadOf", "gh:");

        (await AddressAsync(repository)).ShouldBe(new PushAddress("ssh", "github.com", null, "octo/widgets.git"));
    }

    [Fact]
    public async Task A_pushurl_is_the_address_over_the_url()
    {
        string repository = _sandbox.Repository();
        _sandbox.Git(repository, "remote", "add", "origin", "https://example.org/octo/widgets.git");
        _sandbox.Git(repository, "config", "remote.origin.pushurl", "https://github.com/octo/fork.git");

        (await AddressAsync(repository)).ShouldBe(new PushAddress("https", "github.com", null, "octo/fork.git"));
    }

    [Fact]
    public async Task Several_push_urls_have_no_address()
    {
        string repository = _sandbox.Repository();
        _sandbox.Git(repository, "remote", "add", "origin", "https://github.com/octo/widgets.git");
        _sandbox.Git(repository, "config", "--add", "remote.origin.pushurl", "https://github.com/octo/widgets.git");
        _sandbox.Git(repository, "config", "--add", "remote.origin.pushurl", "https://gitlab.com/octo/widgets.git");

        (await AddressAsync(repository)).ShouldBeNull();
    }

    [Fact]
    public async Task A_folder_on_this_computer_has_no_address()
    {
        string repository = _sandbox.Repository();
        string bare = _sandbox.Combine("origin.git");
        _sandbox.Git(_sandbox.Root, "init", "-q", "--bare", bare);
        _sandbox.Git(repository, "remote", "add", "origin", bare);

        (await AddressAsync(repository)).ShouldBeNull();
    }
}
