using System.Text;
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

    /// <summary>
    /// Feature 0047, G-S5, G-S6 and G-S9: where a link leads, as the tooltip, the dialog and a screen reader say it. The address decides it: not the
    /// link's text, its title or the host in its own script.
    /// </summary>
    [Theory]
    [InlineData("https://example.com/", "example.com")]
    [InlineData("https://example.com:443/", "example.com")]
    [InlineData("http://example.com:80/", "example.com")]
    [InlineData("https://example.com:8443/", "example.com:8443")]
    [InlineData("https://EXAMPLE.com:08443/a?b#c", "example.com:8443")]
    [InlineData("https://EXAMPLE.com:8443/a?b#c", "example.com:8443")]
    [InlineData("http://[::1]:8080/", "[::1]:8080")]
    [InlineData("https://[2001:db8::1]/", "[2001:db8::1]")]
    [InlineData("https://github.com.evil.example/", "github.com.evil.example")]
    [InlineData("https://g\u0456thub.com/", "xn--gthub-n2e.com")]
    [InlineData("https://m\u00fcnchen.example:8443/", "xn--mnchen-3ya.example:8443")]
    [InlineData("https://github.com@evil.example/", null)]
    [InlineData("https://github.com:x@evil.example/", null)]
    [InlineData("https://github.com\uff20evil.example/", null)]
    [InlineData("https://github.com\uff0fevil.example/", null)]
    [InlineData("https://github.com%2eevil.example/", null)]
    [InlineData("https://github.com%40evil.example/", null)]
    [InlineData("https://github.com\\@evil.example/", null)]
    [InlineData("https://github.com\\evil.example/", null)]
    [InlineData("https://github.com/\u202eelpmaxe.live", null)]
    [InlineData("https://git\u200bhub.com/", null)]
    [InlineData("https://github.com/a\u200d", null)]
    [InlineData("http://127.1/", null)]
    [InlineData("http://0x7f000001/", null)]
    [InlineData("http://2130706433/", null)]
    [InlineData("http://0177.0.0.1/", null)]
    [InlineData("https://example.com./", null)]
    public void A_links_site_is_its_host_and_an_unusual_port(string written, string? site) => (LinkAddress.Read(written)?.Site).ShouldBe(site);

    [Theory]
    [InlineData("https://github.com@evil.example/")]
    [InlineData("https://github.com\uff20evil.example/")]
    [InlineData("https://github.com/\u202eelpmaxe.live")]
    [InlineData("http://0x7f000001/")]
    [InlineData("https://example.com./")]
    public void An_address_that_is_refused_has_no_site_and_shows_itself(string written)
    {
        IReadOnlyList<TextSpan> spans = BlockParser.ParseMessage($"[github.com](<{written}>)").Single().Spans;

        spans.ShouldAllBe(span => span.Link == null);
        string.Concat(spans.Select(span => span.Text)).ShouldBe($"github.com ({written.Replace('\u202e', '\ufffd')})");
    }

    [Fact]
    public void A_text_that_names_a_known_site_changes_nothing_of_the_links_own()
    {
        TextLink link = BlockParser.ParseMessage("[github.com](https://evil.example:8443/ \"github.com\")").Single().Spans[0].Link.ShouldNotBeNull();

        (link.Site, link.OtherHost).ShouldBe(("evil.example:8443", "github.com"));
    }

    /// <summary>
    /// DQ-515, ADR 0084 point 4 as amended: only the words are pressed. An image's address stands after its link, whole, and says that it is the image's; the link's dialog still
    /// compares its site with that address, and warns.
    /// </summary>
    [Theory]
    [InlineData("[![logo](https://good.com/x.png)](https://evil.com)", "logo")]
    [InlineData("[![](https://good.com/x.png)](https://evil.com)", "https://evil.com")]
    public void An_images_address_in_a_link_is_never_pressed_and_still_warns(string message, string pressed)
    {
        TextSpan[] spans = [.. BlockParser.ParseMessage(message).Single().Spans];

        spans.Select(span => (span.Text, span.Link?.Address)).ShouldBe([("Image: ", null), (pressed, "https://evil.com"), (" (image: https://good.com/x.png)", null)]);
        spans[1].Link.ShouldNotBeNull().OtherHost.ShouldBe("good.com");
    }

    /// <summary>G-S1: the word and an image's own address are Saffron's: neither makes the text name another site.</summary>
    [Fact]
    public void The_word_before_an_image_is_no_part_of_its_link()
    {
        TextSpan[] spans = [.. BlockParser.ParseMessage("![Image](https://evil.example/i.png)").Single().Spans];

        spans.Select(span => (span.Text, span.Link is null)).ShouldBe([("Image: ", true), ("Image", false), (" (https://evil.example/i.png)", true)]);
        spans[1].Link.ShouldNotBeNull().OtherHost.ShouldBeNull();
    }

    /// <summary>G-S4.</summary>
    [Fact]
    public void An_image_in_a_link_is_part_of_the_outer_link_and_has_its_site()
    {
        TextLink[] links = [.. BlockParser.ParseMessage("[see ![b](https://img.example/i.svg)](https://outer.example/)").Single().Spans.Select(span => span.Link).OfType<TextLink>()];

        links.ShouldNotBeEmpty();
        links.ShouldAllBe(link => ReferenceEquals(link, links[0]));
        links[0].Site.ShouldBe("outer.example");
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
    [InlineData("Sign in to...good.example")]
    [InlineData("Sign in to..good.example")]
    [InlineData("Sign in to\u2026good.example/a b")]
    [InlineData("https://evil.example/\u2192www.good.example")]
    [InlineData("\uff47\uff4f\uff4f\uff44\uff0eexample")]
    [InlineData("good\u3002example")]
    [InlineData("\uff48ttps\uff1a\uff0f\uff0fgood.example/a b")]
    [InlineData("b\u00fccher.example")]
    [InlineData("evil.ex\u0430mple")]
    [InlineData("sub.evil.example")]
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
    [InlineData("www.evil.example")]
    [InlineData("https://www.evil.example/x")]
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

    /// <summary>Infosec's rule for AC-12: a file's name that the address ends in isn't a site, where it can't be read as one.</summary>
    [Theory]
    [InlineData("Program.cs", "github.com/x/y/blob/main/Program.cs#L3")]
    [InlineData("Program.cs:42", "github.com/x/y/blob/main/Program.cs#L3")]
    [InlineData("Program.cs#L3", "github.com/x/y/blob/main/Program.cs#L3")]
    [InlineData("the file (Program.cs).", "github.com/x/y/blob/main/Program.cs?plain=1")]
    [InlineData("Program.CS", "github.com/x/Program.CS")]
    [InlineData(".eslintrc.js", "github.com/x/.eslintrc.js")]
    [InlineData("caf\u00e9.cs", "github.com/x/caf\u00e9.cs")]
    [InlineData("docs/guide.md:42", "github.com/x/docs/guide.md")]
    [InlineData("docs/guide.md#use", "github.com/x/docs/guide.md#use")]
    [InlineData("README.md", "github.com/x/y/blob/main/README.md")]
    [InlineData("readme.md", "github.com/x/y/blob/main/readme.md")]
    [InlineData("see main.rs", "github.com/x/main.rs")]
    [InlineData("it is in main.rs.", "github.com/x/main.rs")]
    [InlineData("block_parser.rs", "github.com/x/block_parser.rs")]
    [InlineData("__init__.py", "github.com/x/__init__.py")]
    [InlineData("__main__.py", "github.com/x/__main__.py")]
    [InlineData("it is in...Program.cs", "github.com/x/Program.cs")]
    [InlineData("docs/guide.md", "github.com/x/y/blob/main/docs/guide.md")]
    [InlineData("src/install.sh", "github.com/src/install.sh")]
    [InlineData("my%20docs/guide.md", "github.com/x/my%20docs/guide.md")]
    [InlineData("caf\u00e9/guide.md", "github.com/x/caf\u00e9/guide.md")]
    [InlineData("www.example.com", "example.com")]
    [InlineData("example.com", "www.example.com")]
    public void A_file_the_address_ends_in_and_a_leading_www_are_quiet(string text, string leadsTo) =>
        OtherHost("https://" + leadsTo, text).ShouldBeNull();

    [Theory]
    [InlineData("README.md", "evil.example/login")]
    [InlineData("README.md", "evil.example")]
    [InlineData("docs.rs", "evil.example/docs.rs")]
    [InlineData("guide.md", "evil.example/guide.md")]
    [InlineData("good.com", "evil.example/good.com")]
    [InlineData("good.com/docs/guide.md", "evil.example/good.com/docs/guide.md")]
    [InlineData("Program.cs", "evil.example/xProgram.cs")]
    [InlineData("Program.cs", "evil.example/a%2FProgram.cs")]
    [InlineData("Program.cs", "evil.example/Program.cs/")]
    [InlineData("Program.cs", "evil.example/program.cs")]
    [InlineData("Program.cs", "evil.example/?f=/Program.cs")]
    [InlineData("Program.cs", "evil.example/#/Program.cs")]
    [InlineData("Program.cs", "evil.example?f=/Program.cs")]
    [InlineData("a%20b.cs", "evil.example/a%20b.cs")]
    [InlineData("docs/guide.md#good.com", "evil.example/docs/guide.md")]
    [InlineData("docs/guide.md good.com", "evil.example/docs/guide.md")]
    [InlineData("docs/https://good.com", "evil.example/docs/https")]
    [InlineData("docs/https://good", "evil.example/docs/https")]
    [InlineData("my docs/guide.md", "evil.example/my%20docs/guide.md")]
    [InlineData("Program.cs", "evil.example/Program%252Ecs")]
    [InlineData("Program.cs/x y", "evil.example/Program.cs")]
    [InlineData("Program.cs?x y", "evil.example/Program.cs")]
    [InlineData("Program.cs\\x y", "evil.example/Program.cs")]
    [InlineData("Program.cs\u2215x y", "evil.example/Program.cs")]
    [InlineData("Pro\ufffdgram.cs", "evil.example/Pro%EF%BF%BDgram.cs")]
    [InlineData("www.Program.cs", "evil.example/www.Program.cs")]
    [InlineData("https://Program.cs", "evil.example/Program.cs")]
    [InlineData("README.md https://good.com", "evil.example/README.md")]
    [InlineData("README.md good.com", "evil.example/README.md")]
    [InlineData("README.md#good.com", "evil.example/README.md")]
    [InlineData("good_site.github.io", "evil.example/good_site.github.io")]
    [InlineData("_good.com", "evil.example/_good.com")]
    [InlineData("good_.com", "evil.example/good_.com")]
    [InlineData("good.com_x", "evil.example/good.com_x")]
    [InlineData("good.com_x.rs", "evil.example/good.com_x.rs")]
    [InlineData("paypal.com.sign_in.rs", "evil.example/paypal.com.sign_in.rs")]
    [InlineData("docs/guide.md", "evil.example/docs/x/guide.md")]
    [InlineData("docs/guide.md", "evil.example/mydocs/guide.md")]
    [InlineData("docs/guide.md", "evil.example/docs%2Fguide.md")]
    [InlineData("docs/guide.md", "evil.example/?/docs/guide.md")]
    [InlineData("see docs/guide.md", "evil.example/docs/guide.md")]
    [InlineData("/good.com", "evil.example//good.com")]
    [InlineData("docs//good.com", "evil.example/docs//good.com")]
    [InlineData("docs/www.good.com", "evil.example/docs/www.good.com")]
    [InlineData("docs\u2215a/guide.md", "evil.example/docs%E2%88%95a/guide.md")]
    [InlineData("www.com", "com")]
    [InlineData("com.example", "www.www.com.example")]
    [InlineData("www.good.com", "evil.example/www.good.com")]
    public void What_can_be_read_as_a_site_still_warns(string text, string leadsTo) =>
        OtherHost("https://" + leadsTo, text).ShouldNotBeNull();

    /// <summary>The names above are quiet because no site can have them, so none may ever be a top-level domain in use.</summary>
    [Theory]
    [InlineData("md")]
    [InlineData("sh")]
    [InlineData("py")]
    [InlineData("rs")]
    [InlineData("pl")]
    [InlineData("zip")]
    [InlineData("mov")]
    [InlineData("app")]
    [InlineData("pm")]
    [InlineData("so")]
    [InlineData("cc")]
    [InlineData("tf")]
    [InlineData("mk")]
    [InlineData("ml")]
    [InlineData("mm")]
    [InlineData("ps")]
    [InlineData("java")]
    [InlineData("map")]
    [InlineData("pub")]
    [InlineData("properties")]
    [InlineData("data")]
    [InlineData("docs")]
    [InlineData("sc")]
    [InlineData("st")]
    [InlineData("in")]
    [InlineData("com")]
    public void An_extension_that_is_a_top_level_domain_warns(string extension) =>
        OtherHost($"https://evil.example/tool.{extension}", $"tool.{extension}").ShouldBe($"tool.{extension}");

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

    /// <summary>
    /// Putting marks in order costs the square of their run, which no count of steps shows (AC-4; review M-2). So what is bounded is what
    /// is handed over at once, and that cutting it changes nothing.
    /// </summary>
    [Fact]
    public void A_text_is_normalised_in_short_pieces_that_give_what_the_whole_gives()
    {
        string[] parts = ["e", "\u0301", "\u0316", "\uff9e", "\u30ab", "\u1100", "\u1161", "\uff47", "\ufdfa", "\U0001f600", "\U0001d15e", " ", ".", "a"];
        Random random = new(43);
        for (int attempt = 0; attempt < 2_000; attempt++)
        {
            string text = string.Concat(Enumerable.Range(0, random.Next(0, 1_500)).Select(_ => parts[random.Next(parts.Length)]));
            string[] pieces = [.. NamedHosts.Pieces(text)];

            pieces.ShouldAllBe(piece => piece.Length > 0 && piece.Length <= NamedHosts.MostAtOnce);
            string.Concat(pieces).ShouldBe(text);
            string.Concat(pieces.Select(piece => piece.Normalize(NormalizationForm.FormKC))).ShouldBe(text.Normalize(NormalizationForm.FormKC));
        }
    }

    [Theory]
    [InlineData("\u0301\u0316")]
    [InlineData("\uff9e\u0301")]
    [InlineData("\U0001f600")]
    [InlineData("\u0301\U0001f600")]
    public void A_run_with_no_plain_letter_is_cut_too_and_never_inside_a_character(string run)
    {
        string text = "a" + string.Concat(Enumerable.Repeat(run, 50_000));

        string[] pieces = [.. NamedHosts.Pieces(text)];

        string.Concat(pieces).ShouldBe(text);
        pieces.ShouldAllBe(piece => piece.Length <= NamedHosts.MostAtOnce && !char.IsLowSurrogate(piece[0]));
        pieces.Length.ShouldBeLessThan((text.Length / (NamedHosts.MostAtOnce - 1)) + 3);
        OtherHost("https://evil.example/", text + " good.example").ShouldBe("good.example");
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
        string[] parts = ["https://", "http://", "www.", "good.example", "evil.example", "@", ":", "/", "\\", "?", "[", "]", ".", "..", "xn--", "\U0001F600", "\ufffd", " ", "\uff0f", "\u3002", "1", "a", "-", "\u05d0", "docs/", "a.cs", "_"];
        TextLink evil = Link("https://evil.example/docs/a.cs");
        Random random = new(12);
        for (int attempt = 0; attempt < 20_000; attempt++)
        {
            NamedHosts.Other(string.Concat(Enumerable.Range(0, random.Next(1, 9)).Select(_ => parts[random.Next(parts.Length)])), evil)?.ShouldNotBe("evil.example");
        }

        NamedHosts.Other(new string('a', 100_000) + ".example", evil).ShouldBeNull("no host is that long");
        NamedHosts.Other("https://" + new string('\u00e9', 100_000), evil).ShouldNotBeNull().Length.ShouldBe(NamedHosts.MostShown);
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
