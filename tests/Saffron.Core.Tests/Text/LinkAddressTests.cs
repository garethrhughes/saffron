using Saffron.Contracts.Threads;
using Saffron.Core.Text;
using Shouldly;
using Xunit;

namespace Saffron.Core.Tests.Text;

/// <summary>Feature 0041, AC-6: the one rule for an address that may be opened, and its one form.</summary>
public sealed class LinkAddressTests
{
    [Theory]
    [InlineData("https://example.com", "https://example.com", "example.com")]
    [InlineData("HTTPS://Example.COM/Path", "https://example.com/Path", "example.com")]
    [InlineData("http://example.com:80/a", "http://example.com/a", "example.com")]
    [InlineData("https://example.com:0443", "https://example.com", "example.com")]
    [InlineData("https://example.com:8443/a", "https://example.com:8443/a", "example.com")]
    [InlineData("https://example.com?q=1#top", "https://example.com/?q=1#top", "example.com")]
    [InlineData("https://example.com/a/./b/../c/%2E%2e/d", "https://example.com/a/d", "example.com")]
    [InlineData("https://example.com/../..", "https://example.com/", "example.com")]
    [InlineData("https://example.com/caf\u00e9?q=\u00fc", "https://example.com/caf%C3%A9?q=%C3%BC", "example.com")]
    [InlineData("https://example.com/%E2%80%AE100%", "https://example.com/%E2%80%AE100%25", "example.com")]
    [InlineData("https://example.com/\"<>`{}|^'[]", "https://example.com/%22%3C%3E%60%7B%7D%7C%5E%27%5B%5D", "example.com")]
    [InlineData("https://example.com/#a#b", "https://example.com/#a%23b", "example.com")]
    [InlineData("https://example.com/user@host?m=a@b", "https://example.com/user@host?m=a@b", "example.com")]
    [InlineData("https://en.wikipedia.org/wiki/Foo_(bar)", "https://en.wikipedia.org/wiki/Foo_(bar)", "en.wikipedia.org")]
    [InlineData("http://localhost:3000/", "http://localhost:3000/", "localhost")]
    [InlineData("http://127.0.0.1:5173", "http://127.0.0.1:5173", "127.0.0.1")]
    [InlineData("http://[::1]:80/", "http://[::1]/", "[::1]")]
    [InlineData("http://[0:0:0:0:0:0:0:1]/", "http://[::1]/", "[::1]")]
    [InlineData("https://r3---sn-abc.example.com/", "https://r3---sn-abc.example.com/", "r3---sn-abc.example.com")]
    [InlineData("https://my_name.example.com/", "https://my_name.example.com/", "my_name.example.com")]
    public void An_address_that_may_be_opened_has_one_form(string written, string address, string host)
    {
        TextLink link = LinkAddress.Read(written).ShouldNotBeNull();

        (link.Address, link.Host, link.ReadableHost, link.Title, link.OtherHost).ShouldBe((address, host, null, null, null));
        LinkAddress.Read(link.Address).ShouldBe(link, "the opener reads it again and compares");
    }

    [Theory]
    [InlineData("https://b\u00fccher.example/x", "xn--bcher-kva.example", "b\u00fccher.example")]
    [InlineData("https://XN--BCHER-KVA.example/x", "xn--bcher-kva.example", "b\u00fccher.example")]
    [InlineData("https://\u0430pple.com/x", "xn--pple-43d.com", "\u0430pple.com")]
    public void A_host_in_another_script_is_given_both_ways(string written, string host, string readable)
    {
        TextLink link = LinkAddress.Read(written).ShouldNotBeNull();

        (link.Host, link.ReadableHost, link.Address).ShouldBe((host, readable, $"https://{host}/x"));
        LinkAddress.Read(link.Address).ShouldBe(link);
    }

    [Theory]
    [InlineData("https://\uff27\uff4f\uff4f\uff44.com/", "good.com")]
    [InlineData("https://good\u3002com/", "good.com")]
    [InlineData("http://\uff11\uff12\uff17.0.0.1/", "127.0.0.1")]
    public void A_full_width_host_is_the_plain_one_it_is_read_as(string written, string host) =>
        LinkAddress.Read(written).ShouldNotBeNull().ShouldSatisfyAllConditions(link => link.Host.ShouldBe(host), link => link.ReadableHost.ShouldBeNull());

    [Theory]
    [InlineData("")]
    [InlineData("example.com")]
    [InlineData("//example.com")]
    [InlineData("ftp://example.com")]
    [InlineData("file:///etc/passwd")]
    [InlineData("javascript:alert(1)")]
    [InlineData("data:text/html,x")]
    [InlineData("mailto:a@example.com")]
    [InlineData("https:example.com")]
    [InlineData("https:/example.com")]
    [InlineData("https://")]
    [InlineData("https:///example.com")]
    [InlineData("https://?q")]
    [InlineData("https://#x")]
    [InlineData("https://:443/")]
    [InlineData(" https://example.com")]
    [InlineData("https://example.com/a b")]
    [InlineData("https://example.com/a\tb")]
    [InlineData("https://example.com/a\nb")]
    [InlineData("https://example.com/a\u00a0b")]
    [InlineData("https://example.com/a\u3000b")]
    [InlineData("https://good.com\\@evil.com")]
    [InlineData("https://good.com\\.evil.com")]
    [InlineData("https://example.com/a\\b")]
    [InlineData("https://good.com@evil.com")]
    [InlineData("https://user:word@evil.com")]
    [InlineData("https://@evil.com")]
    [InlineData("https://:@evil.com")]
    [InlineData("https://good.com%2F@evil.com")]
    [InlineData("https://good.com%2eevil.com")]
    [InlineData("https://good.com\uff0fevil.com")]
    [InlineData("https://good.com\uff20evil.com")]
    [InlineData("https://good.com\uff05evil.com")]
    [InlineData("https://good.com\uff1f.evil.com")]
    [InlineData("https://good.com\u2100.evil.com")]
    [InlineData("https://example.com.")]
    [InlineData("https://example.com./a")]
    [InlineData("https://example.com\u3002/a")]
    [InlineData("https://.example.com")]
    [InlineData("https://example..com")]
    [InlineData("https://exa'mple.com")]
    [InlineData("https://exa;mple.com")]
    [InlineData("https://xn--/")]
    [InlineData("https://xn--a.example/")]
    [InlineData("https://xn--example-/")]
    [InlineData("https://example.com:")]
    [InlineData("https://example.com:0")]
    [InlineData("https://example.com:65536")]
    [InlineData("https://example.com:+80")]
    [InlineData("https://example.com:80:80")]
    [InlineData("https://example.com:\uff18\uff10")]
    [InlineData("http://2130706433")]
    [InlineData("http://0x7f000001")]
    [InlineData("http://0x7f.1")]
    [InlineData("http://127.1")]
    [InlineData("http://0177.0.0.1")]
    [InlineData("http://127.0.0.256")]
    [InlineData("http://1.2.3.4.5")]
    [InlineData("http://example.0x")]
    [InlineData("http://\uff11\uff12\uff17.1")]
    [InlineData("http://[::1")]
    [InlineData("http://[]")]
    [InlineData("http://[::1]x")]
    [InlineData("http://[::1]:x")]
    [InlineData("http://[fe80::1%25eth0]/")]
    [InlineData("http://[127.0.0.1]/")]
    public void An_address_that_programs_could_read_differently_may_not_be_opened(string written) => LinkAddress.Read(written).ShouldBeNull();

    [Theory]
    [InlineData(0x0000)]
    [InlineData(0x007F)]
    [InlineData(0x0085)]
    [InlineData(0x00AD)]
    [InlineData(0x061C)]
    [InlineData(0x200B)]
    [InlineData(0x200D)]
    [InlineData(0x202E)]
    [InlineData(0x2028)]
    [InlineData(0x2066)]
    [InlineData(0x3164)]
    [InlineData(0xFE0F)]
    [InlineData(0xFEFF)]
    [InlineData(0xE0041)]
    public void An_address_with_a_character_that_cannot_be_seen_may_not_be_opened(int hidden)
    {
        string character = char.ConvertFromUtf32(hidden);

        LinkAddress.Read($"https://example.com/a{character}b").ShouldBeNull();
        LinkAddress.Read($"https://exa{character}mple.com/").ShouldBeNull();
        LinkAddress.Read($"https://example.com/\u263a{character}").ShouldBeNull();
    }

    /// <summary>S-3: each label is looked at by itself, so one that can be read doesn't let through one that can't.</summary>
    [Theory]
    [InlineData("xn--a")]
    [InlineData("xn--example-")]
    public void A_label_that_cannot_be_read_is_refused_beside_one_that_can(string unreadable)
    {
        LinkAddress.Read($"https://{unreadable}.xn--bcher-kva.example/").ShouldBeNull();
        LinkAddress.Read($"https://xn--bcher-kva.{unreadable}.example/").ShouldBeNull();
    }

    /// <summary>
    /// The name is plain ASCII as written, so only the look at the readable host finds the joiner (U+200C, U+200D). The first is
    /// <c>ab</c> with one between; in the others it stands where the scripts' own rules allow it.
    /// </summary>
    [Theory]
    [InlineData("xn--ab-m1t", "ab")]
    [InlineData("xn--11b2ezcw70k", "xn--11b2ezc")]
    [InlineData("xn--11b2ezcs70k", "xn--11b2ezc")]
    [InlineData("xn--mgba3gch31f060k", "xn--mgba3gch31f")]
    public void An_ascii_name_that_reads_as_one_with_a_joiner_may_not_be_opened(string joined, string plain)
    {
        LinkAddress.Read($"https://{joined}.example/").ShouldBeNull();
        LinkAddress.Read($"https://{plain}.example/").ShouldNotBeNull();
    }

    [Fact]
    public void Half_a_character_is_no_address()
    {
        LinkAddress.Read("https://example.com/" + (char)0xD83D).ShouldBeNull();
        LinkAddress.Read("https://example.com/\ufffd").ShouldBeNull();
    }

    [Fact]
    public void The_length_is_limited_as_written_and_as_canonical()
    {
        const string start = "https://example.com/";
        LinkAddress.Read(start + new string('a', LinkAddress.MostLength - start.Length)).ShouldNotBeNull();
        LinkAddress.Read(start + new string('a', LinkAddress.MostLength - start.Length + 1)).ShouldBeNull();
        LinkAddress.Read(start + string.Concat(Enumerable.Repeat("./", LinkAddress.MostLength / 2))).ShouldBeNull("its canonical form is short, but what was written is not");
        LinkAddress.Read(start + new string('\u00e9', 338)).ShouldNotBeNull().Address.Length.ShouldBe(LinkAddress.MostLength);
        LinkAddress.Read(start + new string('\u00e9', 339)).ShouldBeNull();
    }

    /// <summary>A name over 253 characters is refused as it is written, before the mapping has work with it (infosec N-1), though it would be mapped to a shorter one.</summary>
    [Fact]
    public void A_name_over_the_longest_host_is_refused_before_it_is_mapped()
    {
        string label = string.Concat(Enumerable.Repeat("e\u0301", 40));

        LinkAddress.Read($"https://{label}.{label}.{label}.example.eu").ShouldNotBeNull("253 characters");
        LinkAddress.Read($"https://{label}.{label}.{label}.examples.eu").ShouldBeNull("254, as written");
    }

    /// <summary>Whatever is accepted is ASCII, has one form, and .NET reads the same host from it.</summary>
    [Fact]
    public void Any_accepted_address_is_canonical()
    {
        string[] parts = ["https://", "http://", "good.com", "evil.com", "@", ":", "/", "\\", "?", "#", "%", "%2f", "%2e", ".", "..", "[", "]", "::1", "80", "xn--", "0x7f", "1", "\uff0f", "\u3002", "\u00e9", "\u202e", " ", "a", "-", "_"];
        Random random = new(41);
        int accepted = 0;
        for (int attempt = 0; attempt < 50_000; attempt++)
        {
            string written = (random.Next(2) == 0 ? "https://" : "http://") + string.Concat(Enumerable.Range(0, random.Next(1, 7)).Select(_ => parts[random.Next(parts.Length)]));
            if (LinkAddress.Read(written) is not { } link)
            {
                continue;
            }

            accepted++;
            link.Address.ShouldAllBe(c => c > ' ' && c < (char)0x7F && c != '\\');
            LinkAddress.Read(link.Address).ShouldBe(link, written);
            new Uri(link.Address).IdnHost.ShouldBe(link.Host.Trim('[', ']'), written);
        }

        accepted.ShouldBeGreaterThan(1000);
    }
}
