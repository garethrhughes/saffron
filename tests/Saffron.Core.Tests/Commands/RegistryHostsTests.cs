using Saffron.Core.Commands.Registry;
using Shouldly;
using Xunit;

namespace Saffron.Core.Tests.Commands;

/// <summary>
/// Feature 0025, AC-1 and AC-3: an entry of the registry list is an exact host name or <c>*.</c> and a name (its subdomains
/// only); anything else is refused when saved, with the reason. A request's host is compared lower-cased, after IDNA
/// conversion, with no trailing dot.
/// </summary>
public sealed class RegistryHostsTests
{
    [Fact]
    public void The_defaults_are_the_public_npm_nuget_pypi_and_crates_download_hosts_without_the_publishing_api()
    {
        RegistryHosts.Defaults.ShouldBe(
        [
            "registry.npmjs.org", "api.nuget.org", "globalcdn.nuget.org", "pypi.org", "files.pythonhosted.org", "index.crates.io",
            "static.crates.io",
        ]);
    }

    [Fact]
    public void Every_default_passes_its_own_check()
    {
        RegistryHosts.Defaults.Select(entry => RegistryHosts.Check(entry).Entry).ShouldBe(RegistryHosts.Defaults);
    }

    [Theory]
    [InlineData("registry.npmjs.org", "registry.npmjs.org")]
    [InlineData("  Registry.NPMJS.org ", "registry.npmjs.org")]
    [InlineData("pypi.org.", "pypi.org")]
    [InlineData("*.pythonhosted.org", "*.pythonhosted.org")]
    [InlineData("*.Example.COM", "*.example.com")]
    [InlineData("bücher.example", "xn--bcher-kva.example")]
    public void An_entry_is_kept_lower_cased_after_idna_conversion_without_a_trailing_dot(string typed, string kept)
    {
        RegistryHosts.Check(typed).ShouldBe(new RegistryEntryCheck(kept, null));
    }

    [Theory]
    [InlineData("", RegistryHosts.EmptyRefusal)]
    [InlineData("*", RegistryHosts.AnyHostRefusal)]
    [InlineData("*.", RegistryHosts.AnyHostRefusal)]
    [InlineData("https://registry.npmjs.org", RegistryHosts.SchemeRefusal)]
    [InlineData("registry.npmjs.org/npm", RegistryHosts.PathRefusal)]
    [InlineData("registry.npmjs.org:443", RegistryHosts.PortRefusal)]
    [InlineData("10.0.0.1", RegistryHosts.AddressRefusal)]
    [InlineData("167772161", RegistryHosts.AddressRefusal)]
    [InlineData("::1", RegistryHosts.AddressRefusal)]
    [InlineData("[::1]", RegistryHosts.AddressRefusal)]
    [InlineData("1.2.3.4.5", RegistryHosts.AddressRefusal)]
    [InlineData("reg*.npmjs.org", RegistryHosts.StarRefusal)]
    [InlineData("*.*.npmjs.org", RegistryHosts.StarRefusal)]
    [InlineData("registry", RegistryHosts.SingleLabelRefusal)]
    [InlineData("*.org", RegistryHosts.SingleLabelRefusal)]
    [InlineData("localhost", RegistryHosts.OwnNameRefusal)]
    [InlineData("api.localhost", RegistryHosts.OwnNameRefusal)]
    [InlineData("*.localhost", RegistryHosts.OwnNameRefusal)]
    [InlineData("self-test.invalid", RegistryHosts.OwnNameRefusal)]
    [InlineData("under_score.example.com", RegistryHosts.NotANameRefusal)]
    [InlineData("two words.example.com", RegistryHosts.NotANameRefusal)]
    [InlineData("a..b.example.com", RegistryHosts.NotANameRefusal)]
    [InlineData("-leading.example.com", RegistryHosts.NotANameRefusal)]
    [InlineData("tab\t.example.com", RegistryHosts.NotANameRefusal)]
    public void An_entry_that_is_not_a_host_name_is_refused_with_its_reason(string typed, string reason)
    {
        RegistryHosts.Check(typed).ShouldBe(new RegistryEntryCheck(null, reason));
    }

    // Infosec L-1: a *. entry over a suffix many unrelated sites share would let commands reach any of them.
    [Theory]
    [InlineData("*.co.uk")]
    [InlineData("*.org.uk")]
    [InlineData("*.com.au")]
    [InlineData("*.co.jp")]
    [InlineData("*.ne.jp")]
    [InlineData("*.co.nz")]
    [InlineData("*.github.io")]
    [InlineData("*.GitLab.io")]
    [InlineData("*.s3.amazonaws.com")]
    [InlineData("*.cloudfront.net")]
    [InlineData("*.workers.dev")]
    [InlineData("*.pages.dev")]
    [InlineData("*.vercel.app")]
    [InlineData("*.netlify.app")]
    [InlineData("*.herokuapp.com")]
    [InlineData("*.azurewebsites.net")]
    [InlineData("*.appspot.com")]
    [InlineData("*.web.app")]
    [InlineData("*.firebaseapp.com")]
    [InlineData("*.blob.core.windows.net")]
    [InlineData("*.amazonaws.com")]
    [InlineData("*.s3.eu-west-1.amazonaws.com")]
    [InlineData("*.githubusercontent.com")]
    [InlineData("*.googleapis.com")]
    [InlineData("*.storage.googleapis.com")]
    [InlineData("*.googleusercontent.com")]
    [InlineData("*.azureedge.net")]
    [InlineData("*.azurefd.net")]
    [InlineData("*.fastly.net")]
    [InlineData("*.akamaized.net")]
    [InlineData("*.r2.dev")]
    [InlineData("*.on.aws")]
    [InlineData("*.fly.dev")]
    [InlineData("*.onrender.com")]
    [InlineData("*.ngrok-free.app")]
    [InlineData("*.ngrok.io")]
    [InlineData("*.trycloudflare.com")]
    [InlineData("*.readthedocs.io")]
    [InlineData("*.blogspot.com")]
    [InlineData("*.someone.github.io")]
    [InlineData("*.a.b.vercel.app")]
    public void A_star_entry_over_a_shared_suffix_is_refused_with_its_reason(string typed)
    {
        RegistryHosts.Check(typed).ShouldBe(new RegistryEntryCheck(null, RegistryHosts.SharedSuffixRefusal));
    }

    [Theory]
    [InlineData("example.github.io", "example.github.io")]
    [InlineData("raw.githubusercontent.com", "raw.githubusercontent.com")]
    [InlineData("pkg.s3.eu-west-1.amazonaws.com", "pkg.s3.eu-west-1.amazonaws.com")]
    [InlineData("*.example.co.uk", "*.example.co.uk")]
    [InlineData("*.mirror.example.com", "*.mirror.example.com")]
    public void A_site_under_a_shared_suffix_may_be_listed(string typed, string kept)
    {
        RegistryHosts.Check(typed).ShouldBe(new RegistryEntryCheck(kept, null));
    }

    [Fact]
    public void A_label_longer_than_63_characters_is_refused()
    {
        RegistryHosts.Check(new string('a', 64) + ".example.com").Refusal.ShouldBe(RegistryHosts.NotANameRefusal);
    }

    [Fact]
    public void A_name_longer_than_253_characters_is_refused()
    {
        string name = string.Join('.', Enumerable.Repeat(new string('a', 60), 5)) + ".com";
        RegistryHosts.Check(name).Refusal.ShouldBe(RegistryHosts.NotANameRefusal);
    }

    [Theory]
    [InlineData("registry.npmjs.org", "registry.npmjs.org")]
    [InlineData("REGISTRY.npmjs.ORG", "registry.npmjs.org")]
    [InlineData("registry.npmjs.org.", "registry.npmjs.org")]
    [InlineData("bücher.example", "xn--bcher-kva.example")]
    [InlineData("BÜCHER.example.", "xn--bcher-kva.example")]
    public void A_requested_host_is_compared_lower_cased_after_idna_conversion_with_no_trailing_dot(string requested, string canonical)
    {
        RegistryHosts.Canonical(requested).ShouldBe(canonical);
    }

    [Theory]
    [InlineData("")]
    [InlineData(".")]
    [InlineData("registry.npmjs.org..")]
    [InlineData("10.0.0.1")]
    [InlineData("127.1")]
    [InlineData("0x7f000001")]
    [InlineData("::1")]
    [InlineData("under_score.example.com")]
    [InlineData("a\u0000b.example.com")]
    [InlineData("a%2eb.example.com")]
    public void A_requested_host_that_is_not_a_name_has_no_canonical_form(string requested)
    {
        RegistryHosts.Canonical(requested).ShouldBeNull();
    }

    [Theory]
    [InlineData("registry.npmjs.org", true)]
    [InlineData("npmjs.org", false)]
    [InlineData("evil-registry.npmjs.org", false)]
    [InlineData("registry.npmjs.org.evil.com", false)]
    [InlineData("files.pythonhosted.org", true)]
    [InlineData("a.files.pythonhosted.org", true)]
    [InlineData("a.b.files.pythonhosted.org", true)]
    [InlineData("pythonhosted.org", false)]
    [InlineData("xpythonhosted.org", false)]
    [InlineData("xn--bcher-kva.example", true)]
    public void A_host_matches_an_exact_entry_or_a_subdomain_of_a_star_entry_only(string host, bool allowed)
    {
        RegistryList list = new(["registry.npmjs.org", "*.pythonhosted.org", "files.pythonhosted.org", "bücher.example"]);

        list.Allows(host).ShouldBe(allowed);
    }

    [Fact]
    public void An_entry_that_fails_its_check_is_left_out_of_a_list()
    {
        RegistryList list = new(["*", "10.0.0.1", "pypi.org"]);

        (string.Join(",", list.Entries), list.Allows("10.0.0.1")).ShouldBe(("pypi.org", false));
    }

    [Fact]
    public void A_list_keeps_each_entry_once_in_order()
    {
        new RegistryList(["pypi.org", "PYPI.org.", "crates.io"]).Entries.ShouldBe(["pypi.org", "crates.io"]);
    }

    /// <summary>Feature 0046, AC-6.3, and feature 0056, AC-15: a name of the local network, which the user may list and a command may not name.</summary>
    [Theory]
    [InlineData("nas.local", true)]
    [InlineData("a.b.home.arpa", true)]
    [InlineData("home.arpa", true)]
    [InlineData("example.test", true)]
    [InlineData("local.example.com", false)]
    [InlineData("thelocal.se", false)]
    [InlineData("notlocal", false)]
    public void A_name_of_the_local_network_is_known(string name, bool local) => RegistryHosts.IsLocalName(name).ShouldBe(local);
}
