using Saffron.Contracts.Threads;
using Saffron.Core.Text;
using Shouldly;
using Xunit;

namespace Saffron.Core.Tests.Text;

/// <summary>Feature 0041, AC-11 and AC-12: what the dialog says of an address, worked out beside the one rule for it.</summary>
public sealed class LinkFactsTests
{
    [Theory]
    [InlineData("https://example.com/a:81", null, false)]
    [InlineData("https://example.com:443/", null, false)]
    [InlineData("https://example.com:80/", 80, false)]
    [InlineData("https://example.com:8443/", 8443, false)]
    [InlineData("http://example.com/", null, true)]
    [InlineData("http://example.com:443/", 443, true)]
    [InlineData("https://[2001:db8::1]/", null, false)]
    [InlineData("https://[2001:db8::1]:8443/", 8443, false)]
    public void The_port_is_said_when_it_is_not_the_usual_one_and_http_is_said(string written, int? port, bool isHttp)
    {
        TextLink link = Link(written);

        (link.Port, !link.IsEncrypted).ShouldBe((port, isHttp));
    }

    [Theory]
    [InlineData("localhost")]
    [InlineData("app.localhost")]
    [InlineData("nas")]
    [InlineData("printer.local")]
    [InlineData("127.0.0.1")]
    [InlineData("127.9.9.9")]
    [InlineData("0.0.0.0")]
    [InlineData("10.0.0.1")]
    [InlineData("172.16.0.1")]
    [InlineData("172.31.255.255")]
    [InlineData("192.168.1.1")]
    [InlineData("169.254.1.1")]
    [InlineData("[::1]")]
    [InlineData("[::]")]
    [InlineData("[fe80::1]")]
    [InlineData("[fc00::1]")]
    [InlineData("[fd12:3456::1]")]
    [InlineData("[::ffff:192.168.1.1]")]
    [InlineData("[::ffff:127.0.0.1]")]
    public void An_address_on_this_computer_or_the_local_network_is_told_from_its_text(string host) =>
        Link($"http://{host}:3000/").IsLocal.ShouldBeTrue();

    [Theory]
    [InlineData("example.com")]
    [InlineData("localhost.example.com")]
    [InlineData("local.example.com")]
    [InlineData("mylocal.net")]
    [InlineData("126.0.0.1")]
    [InlineData("11.0.0.1")]
    [InlineData("172.15.0.1")]
    [InlineData("172.32.0.1")]
    [InlineData("192.169.0.1")]
    [InlineData("169.253.0.1")]
    [InlineData("[2001:db8::1]")]
    [InlineData("[::ffff:8.8.8.8]")]
    public void Any_other_address_is_not_said_to_be_local(string host) =>
        Link($"http://{host}/").IsLocal.ShouldBeFalse();

    [Theory]
    [InlineData("https://good.example")]
    [InlineData("HTTPS://GOOD.example/login")]
    [InlineData("b (https://good.example/i.svg)")]
    [InlineData("see http://good.example for more")]
    [InlineData("www.good.example is the site")]
    [InlineData("Www.Good.example")]
    [InlineData("good.example")]
    [InlineData("sign in at good.example.")]
    [InlineData("sign in at \u201cgood.example\u201d!")]
    [InlineData("good.example/login page")]
    [InlineData("good.example:8080 page")]
    [InlineData("good.example?a page")]
    [InlineData("good.example\u2215login page")]
    [InlineData("me@good.example")]
    [InlineData("https://good.example@evil.example/")]
    [InlineData("https://evil.example@good.example/")]
    [InlineData("https://good.example\\evil.example")]
    [InlineData("evil.example and https://good.example/x")]
    [InlineData("evil.example/https://good.example")]
    [InlineData("evil.example/a good.example")]
    [InlineData("seehttps://good.example now")]
    [InlineData("www.good..example now")]
    [InlineData("https://evil.example/\u2192www.good.example")]
    [InlineData("\uff47\uff4f\uff4f\uff44\uff0eexample")]
    [InlineData("good\u3002example")]
    [InlineData("\uff48ttps\uff1a\uff0f\uff0fgood.example/a b")]
    [InlineData("b\u00fccher.example")]
    [InlineData("evil.ex\u0430mple")]
    [InlineData("sub.evil.example")]
    [InlineData("www.evil.example")]
    [InlineData("10.0.0.1")]
    [InlineData("http://[::1]/x")]
    [InlineData("https://good.example.")]
    public void A_text_that_names_another_host_is_told(string text) =>
        OtherHost("https://evil.example/a", text).ShouldNotBeNull();

    [Theory]
    [InlineData("")]
    [InlineData("the docs")]
    [InlineData("Node.js is a runtime")]
    [InlineData("wait...what")]
    [InlineData("version 1.2")]
    [InlineData("1.2.3/4")]
    [InlineData("e.g. this")]
    [InlineData("https:// is a scheme")]
    [InlineData("evil.example")]
    [InlineData("EVIL.example/readme.md")]
    [InlineData("https://evil.example")]
    [InlineData("https://evil.example.")]
    [InlineData("(https://evil.example)")]
    [InlineData("[https://evil.example]")]
    [InlineData("https://evil.example\u2026")]
    [InlineData("https://evil.example:8443/x/y.html")]
    [InlineData("\u201chttps://evil.example\u201d, the site")]
    public void A_text_that_names_no_other_host_is_not(string text) =>
        OtherHost("https://evil.example/a", text).ShouldBeNull();

    [Theory]
    [InlineData("https://GOOD.example/x", "good.example")]
    [InlineData("see www.b\u00fccher.example", "www.xn--bcher-kva.example")]
    [InlineData("https://evil.example:good@good.example/", "evil.example:good@good.example")]
    public void The_other_host_is_given_in_ascii_or_as_it_stands_when_it_is_none(string text, string other) =>
        OtherHost("https://evil.example/a", text).ShouldBe(other);

    [Fact]
    public void A_host_in_another_script_is_compared_in_ascii()
    {
        OtherHost("https://xn--bcher-kva.example/", "b\u00fccher.example").ShouldBeNull();
        OtherHost("https://xn--bcher-kva.example/", "xn--bcher-kva.example").ShouldBeNull();
        OtherHost("https://xn--bcher-kva.example/", "bucher.example").ShouldBe("bucher.example");
    }

    /// <summary>An address drawn as itself has nothing to warn of, whatever it carries in its path or query.</summary>
    [Fact]
    public void An_address_that_is_its_own_text_names_no_other_host()
    {
        const string written = "https://archive.example/web/https://caf\u00e9.example/?next=www.other.example";

        OtherHost(written, written).ShouldBeNull();
        OtherHost(written, Link(written).Address).ShouldBeNull();
        OtherHost("https://archive.example/", written).ShouldBe("xn--caf-dma.example");
    }

    /// <summary>The text is what is shown of the link: its styled parts, its code and what an image in it says, as one.</summary>
    [Theory]
    [InlineData("[good.**example**](https://evil.example/)", "good.example")]
    [InlineData("**a [`good.example`](https://evil.example/ \"t\") b**", "good.example")]
    [InlineData("[![b](https://good.example/i.svg)](https://evil.example/)", "good.example")]
    [InlineData("[good\u00ad.example/](https://evil.example/)", "good\ufffd.example")]
    [InlineData("[the docs](https://evil.example/)", null)]
    [InlineData("[](https://evil.example/)", null)]
    [InlineData("https://evil.example/https://good.example", null)]
    [InlineData("<https://evil.example/https://good.example>", null)]
    public void A_parsed_link_says_what_its_text_names_and_all_its_spans_share_it(string message, string? other)
    {
        TextLink[] links = [.. BlockParser.ParseMessage(message).Single().Spans.Select(span => span.Link).OfType<TextLink>()];

        links.ShouldNotBeEmpty();
        links.ShouldAllBe(link => ReferenceEquals(link, links[0]));
        links[0].OtherHost.ShouldBe(other);
        links[0].Host.ShouldBe("evil.example");
    }

    [Fact]
    public void Each_link_of_a_block_has_its_own()
    {
        BlockParser.ParseMessage("[good.example](https://evil.example/) then [good.example](https://good.example/) and x.example").Single().Spans
            .Select(span => (span.Text, span.Link?.OtherHost)).ShouldBe([("good.example", "good.example"), (" then ", null), ("good.example", null), (" and x.example", null)]);
    }

    [Fact]
    public void No_text_makes_it_throw()
    {
        string[] parts = ["https://", "http://", "www.", "good.example", "evil.example", "@", ":", "/", "\\", "?", "[", "]", ".", "..", "xn--", "\U0001F600", "\ufffd", " ", "\uff0f", "\u3002", "1", "a", "-", "\u05d0"];
        Random random = new(12);
        for (int attempt = 0; attempt < 20_000; attempt++)
        {
            NamedHosts.Other(string.Concat(Enumerable.Range(0, random.Next(1, 9)).Select(_ => parts[random.Next(parts.Length)])), "evil.example")?.ShouldNotBe("evil.example");
        }

        NamedHosts.Other(new string('a', 100_000) + ".example", "evil.example").ShouldBeNull("no host is that long");
        NamedHosts.Other("https://" + new string('a', 100_000), "evil.example").ShouldNotBeNull().Length.ShouldBe(NamedHosts.MostShown);
    }

    /// <summary>S-5 (A.8.15): a record in a log or an exception by mistake says what it is and nothing of the reply.</summary>
    [Fact]
    public void What_holds_a_replys_text_or_address_does_not_print_it()
    {
        TextLink link = new("https://canary.example/", "canary.example", "canary", "canary");
        TextSpan span = new("canary", SpanStyle.None, link);
        SplitBlock block = new(TextBlockKind.Code, "canary", [], Marker: "canary");
        object[] records = [link, span, new TextBlock(TextBlockKind.Code, [span], Marker: "canary"), new TableCell([span]), block, new SplitEvent(SplitEventKind.Closed, 0, TextBlockKind.Code, "canary", block)];

        records.ShouldAllBe(record => record.ToString() == record.GetType().Name);
    }

    private static TextLink Link(string written) => LinkAddress.Read(written).ShouldNotBeNull();

    private static string? OtherHost(string written, string text) => LinkAddress.OtherHost(Link(written), text);
}
