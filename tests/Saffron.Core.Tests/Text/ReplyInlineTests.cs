using Saffron.Contracts.Threads;
using Saffron.Core.Text;
using Shouldly;
using Xunit;

namespace Saffron.Core.Tests.Text;

/// <summary>Feature 0041, AC-1, AC-3, AC-3a, AC-6 and AC-7: styles, links and characters in a block's text.</summary>
public sealed class ReplyInlineTests
{
    private const string A = "https://example.test/a";

    [Theory]
    [InlineData("snake_case_name and _soft_ and __init__", "snake_case_name and <soft:I> and <init:B>")]
    [InlineData("2 * 3 * 4", "2 * 3 * 4")]
    [InlineData("**a *b* c**", "<a :B><b:BI>< c:B>")]
    [InlineData("*a **b** c*", "<a :I><b:BI>< c:I>")]
    [InlineData("***a** b*", "<a:BI>< b:I>")]
    [InlineData("**a*", "*<a:I>")]
    [InlineData("*a *a *a", "*a *a *a")]
    [InlineData("~~gone~~ ~5 to ~6 ~~~x~~~", "<gone:S> ~5 to ~6 ~~~x~~~")]
    [InlineData("**~~a~~**", "<a:BS>")]
    [InlineData("**`a*b`**", "<a*b:BC>")]
    [InlineData("`` a`b `` and `c", "<a`b:C> and `c")]
    [InlineData("\\`a and \\\\`b`", "`a and \\<b:C>")]
    [InlineData("\\*a\\* \\a C:\\x", "*a* \\a C:\\x")]
    [InlineData("a  \nb\\\nc", "a\nb\nc")]
    [InlineData("`a\nb`", "<a b:C>")]
    [InlineData("x `c`\ny", "x <c:C>\ny")]
    [InlineData("x `c` \ny", "x <c:C>\ny")]
    [InlineData("&lt;b&gt; &amp;amp; &#42;a&#x2A; &nope; &", "<b> &amp; *a* &nope; &")]
    public void Styles_escapes_and_entities(string text, string spans) =>
        ReplyText.Spans(text).ShouldBe(spans);

    [Theory]
    [InlineData("[t](https://example.test/a)", "<t:→https://example.test/a>")]
    [InlineData("[t](<https://example.test/a> 'T')", "<t:→https://example.test/a 'T'>")]
    [InlineData("[t]( https://example.test/a (T &amp; \\\"U\\\") )", "<t:→https://example.test/a 'T & \"U\"'>")]
    [InlineData("[a **b** `c]`](https://example.test/a)", "<a :→https://example.test/a><b:B→https://example.test/a>< :→https://example.test/a><c]:C→https://example.test/a>")]
    [InlineData("[t](https://example.test/w_(x)_y)", "<t:→https://example.test/w_(x)_y>")]
    [InlineData("[t](https://example.test/?a=1&amp;b=\\*)", "<t:→https://example.test/?a=1&b=*>")]
    [InlineData("[[t]](https://example.test/a)", "<[t]:→https://example.test/a>")]
    [InlineData("*[a*](https://example.test/a)", "*<a*:→https://example.test/a>")]
    [InlineData("[](https://example.test/a) [ ](https://example.test/a)", "<https://example.test/a:→https://example.test/a> < https://example.test/a:→https://example.test/a>")]
    [InlineData("<https://example.test/a>.", "<https://example.test/a:→https://example.test/a>.")]
    [InlineData("[a [b](https://example.test/a) c](https://example.test/b)", "[a <b:→https://example.test/a> c](<https://example.test/b:→https://example.test/b>)")]
    public void Links_carry_their_address_apart_from_their_text(string text, string spans) => ReplyText.Spans(text).ShouldBe(spans);

    [Theory]
    [InlineData("See https://example.test/a.", "See ", ".")]
    [InlineData("(https://example.test/a)", "(", ")")]
    [InlineData("https://example.test/a, then", "", ", then")]
    [InlineData("\"https://example.test/a\"", "\"", "\"")]
    [InlineData("https://example.test/a?!", "", "?!")]
    [InlineData("https://example.test/a\u3002", "", "\u3002")]
    public void A_bare_address_leaves_the_sign_after_it(string text, string before, string after) =>
        ReplyText.Spans(text).ShouldBe($"{before}<{A}:→{A}>{after}");

    [Theory]
    [InlineData("https://en.wikipedia.org/wiki/A_(b)")]
    [InlineData("https://example.test/snake_case_*x")]
    [InlineData("http://[::1]:8080/a")]
    public void A_bare_address_keeps_its_own_brackets_and_marks(string address) => ReplyText.Spans($"({address})").ShouldBe($"(<{address}:→{address}>)");

    [Fact]
    public void A_bare_address_in_bold_and_in_a_link()
    {
        ReplyText.Spans($"**{A}** x{A}").ShouldBe($"<{A}:B→{A}> x{A}");
        ReplyText.Spans($"[see {A}](https://other.test/)").ShouldBe($"<see {A}:→https://other.test/>");
    }

    [Theory]
    [InlineData("![a cat](https://example.test/a)", "Image: <a cat:→https://example.test/a>< (https://example.test/a):C>")]
    [InlineData("![a cat](https://example.test/a \"T\")", "Image: <a cat:→https://example.test/a 'T'>< (https://example.test/a):C>")]
    [InlineData("![](https://example.test/a)", "Image: <https://example.test/a:→https://example.test/a>")]
    [InlineData("![a cat](cat.png)", "Image: a cat< (cat.png):C>")]
    [InlineData("![](cat.png)", "Image: cat.png")]
    [InlineData("![a cat](javascript:x)", "Image: a cat< (javascript:x):C>")]
    [InlineData("a ![b](https://example.test/a) c", "a Image: <b:→https://example.test/a>< (https://example.test/a):C> c")]
    [InlineData("**![b](https://example.test/a)**", "<Image: :B><b:B→https://example.test/a>< (https://example.test/a):BC>")]
    [InlineData("[![b](https://example.test/i.svg)](https://example.test/a)", "Image: <b:→https://example.test/a>< (image: https://example.test/i.svg):C>")]
    [InlineData("[![b](https://example.test/i.svg \"T\")](https://example.test/a)", "Image: <b:→https://example.test/a>< (image: https://example.test/i.svg \"T\"):C>")]
    [InlineData("[see ![b](i.svg) here](https://example.test/a) x", "Image: <see b here:→https://example.test/a>< (image: i.svg):C> x")]
    [InlineData("[![](https://example.test/i.svg)](https://example.test/a)", "Image: <https://example.test/a:→https://example.test/a>< (image: https://example.test/i.svg):C>")]
    [InlineData("[![b](https://example.test/i.svg)![c](https://example.test/j.svg)](https://example.test/a)", "Image: <bc:→https://example.test/a>< (image: https://example.test/i.svg) (image: https://example.test/j.svg):C>")]
    [InlineData("[![b](https://example.test/i.svg)](javascript:x)", "Image: b (javascript:x)< (image: https://example.test/i.svg):C>")]
    public void An_image_is_its_text_and_address(string text, string spans) => ReplyText.Spans(text).ShouldBe(spans);

    /// <summary>Feature 0047, G-S1 and DQ-368: what Core puts beside the reply's own words is drawn quieter than they are.</summary>
    [Theory]
    [InlineData("![a cat](https://example.test/a)", "Image: | (https://example.test/a)")]
    [InlineData("![](https://example.test/a)", "Image: ")]
    [InlineData("![a cat](cat.png)", "Image: | (cat.png)")]
    [InlineData("![](cat.png)", "Image: ")]
    [InlineData("[t](javascript:x \"T\")", " (javascript:x \"T\")")]
    [InlineData("[t](https://example.test/a \"T\")", "")]
    [InlineData("[](javascript:x)", "")]
    [InlineData("[![b](https://example.test/i.svg)](https://example.test/a)", "Image: | (image: https://example.test/i.svg)")]
    [InlineData("[![b](i.svg)](https://example.test/a)", "Image: | (image: i.svg)")]
    public void The_words_beside_the_replys_own_are_quiet(string text, string quiet) => QuietIn(text).ShouldBe(quiet);

    /// <summary>G-S2: an agent can write the word itself. That says nothing of what follows it, and is drawn as the text it is.</summary>
    [Fact]
    public void The_word_Image_that_a_reply_has_itself_is_text()
    {
        QuietIn("Image: [a cat](https://example.test/a)").ShouldBeEmpty();
        ReplyText.Spans("Image: [a cat](https://example.test/a)").ShouldBe("Image: <a cat:→https://example.test/a>");
    }

    private static string QuietIn(string message) =>
        string.Join('|', BlockParser.ParseMessage(message).Single().Spans.Where(span => span.Style.HasFlag(SpanStyle.Quiet)).Select(span => span.Text));

    [Theory]
    [InlineData("[t](src/a.cs#L3 \"T\")", "t (src/a.cs#L3 \"T\")")]
    [InlineData("[src/a.cs](src/a.cs)", "src/a.cs")]
    [InlineData("[](src/a.cs)", "src/a.cs")]
    [InlineData("[**t**](javascript:x)", "<t:B> (javascript:x)")]
    [InlineData("[t](https://good.com\\\\@evil.com)", "t (https://good.com\\@evil.com)")]
    [InlineData("[t](https://good.com&#64;evil.com)", "t (https://good.com@evil.com)")]
    [InlineData("[t](https://good.com&#92;@evil.com)", "t (https://good.com\\@evil.com)")]
    [InlineData("<https://u@evil.com>", "<https://u@evil.com>")]
    [InlineData("https://u@evil.com", "https://u@evil.com")]
    [InlineData("<ftp://example.test>", "<ftp://example.test>")]
    [InlineData("[t]()", "[t]()")]
    [InlineData("[t](a b)", "[t](a b)")]
    [InlineData("[t] (a)", "[t] (a)")]
    [InlineData("[t](a \"b)", "[t](a \"b)")]
    [InlineData("[t](a\n)", "[t](a\n)")]
    public void A_link_that_may_not_be_opened_is_text_with_its_address(string text, string shown)
    {
        ReplyText.Spans(text).ShouldBe(shown);
        BlockParser.ParseMessage(text).Single().Spans.ShouldAllBe(span => span.Link == null);
    }

    [Fact]
    public void Hidden_characters_are_replaced_where_text_must_be_exact()
    {
        const string joiner = "\u200D";
        ReplyText.Spans($"`a{joiner}b`").ShouldBe("<a\uFFFDb:C>");
        BlockParser.ParseMessage($"```x{joiner}\na{joiner}\tb\n```").Single().ShouldSatisfyAllConditions(
            code => code.Marker.ShouldBeNull(),
            code => code.Spans.Single().Text.ShouldBe("x\uFFFD\na\uFFFD\tb"));
        ReplyText.Spans($"[a{joiner}b]({A} \"c{joiner}d\")").ShouldBe($"<a\uFFFDb:→{A} 'c\uFFFDd'>");
        ReplyText.Spans($"[a](x{joiner}y)").ShouldBe("a (x\uFFFDy)");
        ReplyText.Spans($"[a](https://example.test/{joiner})").ShouldBe("a (https://example.test/\uFFFD)");
    }

    [Fact]
    public void Prose_keeps_its_joiners_and_loses_what_can_mislead()
    {
        string family = "\U0001F468\u200D\U0001F469 \u263A\uFE0F \u0645\u200C\u0646";
        string misleading = $"{(char)0}\u202E\u2066\u200E\u061C{(char)0x1B}{char.ConvertFromUtf32(0xE0041)}{(char)0xD83D}";

        ReplyText.Spans(family).ShouldBe(family);
        ReplyText.Spans("a" + misleading + "b").ShouldBe("a" + new string('\uFFFD', 8) + "b");
        ReplyText.Lines("a\u202E\n---\n\n- b\u202E\n\n| c\u202E |\n|---|").ShouldBe(["Heading2: a\uFFFD", "I ListItem •: b\uFFFD", "Table: None c\uFFFD"]);
    }

    /// <summary>S-4: these draw as nothing or as a line's end, and no script needs them. A soft hyphen stays: it is where a word may break.</summary>
    [Fact]
    public void Prose_loses_what_draws_as_nothing_and_keeps_a_soft_hyphen()
    {
        int[] hidden = [0x200B, 0x2028, 0x2029, 0x2060, 0x2061, 0x2064, 0x206A, 0x206F, 0xFEFF, 0xFFF9, 0xFFFB, 0xE0100, 0xE01EF];
        foreach (int character in hidden)
        {
            ReplyText.Spans($"a{char.ConvertFromUtf32(character)}b").ShouldBe("a\uFFFDb", $"U+{character:X4}");
        }

        ReplyText.Spans("a\u00ADb").ShouldBe("a\u00ADb");
    }

    [Fact]
    public void An_entity_that_would_give_a_hidden_character_stays_its_source() =>
        ReplyText.Spans("&#x202E; &#8205; &#0; &#10; &#xD800; &#xE0041;").ShouldBe("&#x202E; &#8205; &#0; &#10; &#xD800; &#xE0041;");

    /// <summary>Review of 6aa39be7, m-2.</summary>
    [Theory]
    [InlineData("a_b_ c", "a_b_ c")]
    [InlineData("_a_b c", "_a_b c")]
    [InlineData("*a**b*", "<a**b:I>")]
    [InlineData("****x a**b* c**", "*<x a**b:BI>< c:B>")]
    [InlineData("[a [b](https://e.test/x) c] [d](https://e.test/y)", "[a <b:\u2192https://e.test/x> c] <d:\u2192https://e.test/y>")]
    public void A_marker_at_its_edge(string text, string spans) => ReplyText.Spans(text).ShouldBe(spans);

    [Fact]
    public void Bare_addresses_count_as_links()
    {
        string most = string.Concat(Enumerable.Repeat("https://e.test/a ", InlineBudget.MostLinks));

        BlockParser.ParseMessage(most).Single().Spans.Count(span => span.Link is not null).ShouldBe(InlineBudget.MostLinks);
        BlockParser.ParseMessage(most + "https://e.test/a").Single().Spans.ShouldHaveSingleItem().Link.ShouldBeNull();
    }

    [Fact]
    public void A_block_with_too_many_links_or_spans_is_its_source_and_still_has_no_hidden_character()
    {
        string links = string.Concat(Enumerable.Repeat("[a](https://example.test/) ", InlineBudget.MostLinks));
        BlockParser.ParseMessage(links).Single().Spans.Count(span => span.Link is not null).ShouldBe(InlineBudget.MostLinks);
        string more = links + "[a](b)\u202E";
        BlockParser.ParseMessage(more).Single().Spans.ShouldBe([new TextSpan(more.Replace('\u202E', '\uFFFD'))]);

        string spans = string.Concat(Enumerable.Repeat("*a* ", InlineBudget.MostSpans / 2)).TrimEnd();
        BlockParser.ParseMessage(spans).Single().Spans.Count.ShouldBe(InlineBudget.MostSpans - 1);
        BlockParser.ParseMessage("- [x] " + spans + " *b* *c*").Single().ShouldSatisfyAllConditions(
            item => item.Spans.ShouldBe([new TextSpan("[x] " + spans + " *b* *c*")]),
            item => item.IsDone.ShouldBeNull("its source says it"));
    }
}
