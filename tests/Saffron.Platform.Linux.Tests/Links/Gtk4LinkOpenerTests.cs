using Saffron.Platform.Linux.Links;
using Shouldly;
using Xunit;

namespace Saffron.Platform.Linux.Tests.Links;

/// <summary>
/// What the link opener hands to GTK's URI launcher (feature 0036, AC-14; ADR 0076, point 9): only a pull request's page on GitHub,
/// as the engine built it. The launcher itself needs a desktop and a browser: it is the owner's manual check.
/// </summary>
public sealed class Gtk4LinkOpenerTests
{
    [Theory]
    [InlineData("https://github.com/octo/orchard/pull/12")]
    [InlineData("https://github.com/o/r/pull/1")]
    public void A_pull_requests_page_on_github_is_opened(string link) => Gtk4LinkOpener.Accepts(new Uri(link)).ShouldBeTrue();

    [Theory]
    [InlineData("http://github.com/octo/orchard/pull/12")]
    [InlineData("https://github.com.evil.example/octo/orchard/pull/12")]
    [InlineData("https://evil.example/github.com/pull/12")]
    [InlineData("https://user:pass@github.com/octo/orchard/pull/12")]
    [InlineData("https://github.com:8443/octo/orchard/pull/12")]
    [InlineData("https://gist.github.com/octo/12")]
    [InlineData("file:///etc/passwd")]
    [InlineData("javascript:alert(1)")]
    [InlineData("https://github.com")]
    // Review of stream C, suggestion: only a pull request's own page, /owner/repo/pull/N, with no query or fragment.
    [InlineData("https://github.com/")]
    [InlineData("https://github.com/octo")]
    [InlineData("https://github.com/octo/orchard")]
    [InlineData("https://github.com/octo/orchard/pull")]
    [InlineData("https://github.com/octo/orchard/pull/")]
    [InlineData("https://github.com/octo/orchard/pull/12/files")]
    [InlineData("https://github.com/octo/orchard/pull/abc")]
    [InlineData("https://github.com/octo/orchard/pull/-1")]
    [InlineData("https://github.com/octo/orchard/issues/12")]
    [InlineData("https://github.com/octo/orchard/pull/12?tab=files")]
    [InlineData("https://github.com/octo/orchard/pull/12#discussion")]
    [InlineData("https://github.com/octo/orchard/pull/12?")]
    [InlineData("https://github.com/login/oauth/authorize")]
    [InlineData("https://github.com/octo/orchard/pull/12/../../../settings")]
    [InlineData("https://github.com//orchard/pull/12")]
    [InlineData("https://github.com/octo/orchard/blob/main/pull/12")]
    public void Any_other_address_is_refused(string link) => Gtk4LinkOpener.Accepts(new Uri(link)).ShouldBeFalse();

    [Fact]
    public void A_relative_address_is_refused() => Gtk4LinkOpener.Accepts(new Uri("/octo/orchard/pull/12", UriKind.Relative)).ShouldBeFalse();
}
