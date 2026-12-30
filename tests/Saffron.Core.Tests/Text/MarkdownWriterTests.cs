using System.Text;
using System.Text.RegularExpressions;
using Saffron.Contracts.Threads;
using Saffron.Core.Text;
using Shouldly;
using Xunit;

namespace Saffron.Core.Tests.Text;

/// <summary>
/// Feature 0048, AC-4c: what is copied as Markdown, read again with Saffron's own parser, has the same drawn text, and no link or image that wasn't there.
/// </summary>
public sealed partial class MarkdownWriterTests
{
    private const int Most = 1_000_000;

    private static readonly MarkdownWriter Writer = new();

    public static TheoryData<string> Forms => [.. ReplyCorpus.Forms];

    /// <summary>Replies written to become something else when they are copied and read again.</summary>
    public static TheoryData<string> Hostile =>
    [
        "\\[a\\](https://evil.test) and \\!\\[b\\](https://evil.test/i.png)",
        "\\![a](https://example.test/p)",
        "[a\\](https://evil.test/) b](https://example.test/p)",
        "[a](https://example.test/p \"t\\\") [b](https://evil.test/ \\\"\")",
        "[a](https://example.test/p_(q)_\\)?x=1&amp;copy;=2 'say \"hi\" \\\\')",
        "![pixel](https://evil.test/i.png \"t\") ![](https://evil.test/j.png) ![no](javascript:alert(1))",
        "[ref][1] and [1]\n\n[1]: https://evil.test/ \"t\"",
        "<!-- a comment --> <img src=https://evil.test/i.png> <b>bold</b> <script>x</script>",
        "&lt;img src=x&gt; &amp;lt; &amp;amp; &#60;b&#62;",
        "`https://evil.test/` and https\\://evil.test/ and www.evil.test and \\<https://evil.test/>",
        "h&#116;tps://evil.test/x",
        "\\# not a heading\n\n1\\. no list\n\n\\- no item\n\n\\> no quote\n\n\\--- | ---",
        "a | b\n\\:-- | ---\n1 | 2",
        "Title\n\\===\n\nTitle\n\\---",
        "&#32;&#32;&#32;&#32;no code\n&#32;&#32;&#32;&#32;either",
        "\\*a\\* \\_b\\_ \\~\\~c\\~\\~ \\`d\\` snake_case __init__ 2 * 3 * 4",
        "**a***b* **\"c\"**d *e **f** g*~~h~~ ***i***",
        "**a:**b and _c_d_ and *`e`*",
        "`` ` `` ``a`b`` ` ` `` `x` `` `a\\` `\\|`",
        "| a \\| b | `c \\| d` | \\\\ |\n|---|:-:|--:|\n| [x\\|y](https://example.test/a\\|b) | **\\|** | \\`e |",
        "```\n```` inside\n~~~\n```` more\n",
        "~~~ not a `language\ncode\n~~~",
        "````md\n```sh\nls\n```\n````",
        "# a # b #\n\n## \\#\n\n# c \\##",
        "> - > a\n>   > b\n>\n>   ```\n>   x\n>\n>     y\n>   ```\n> - c\n\n> d",
        "- a\n\n  b\n- c\n  2. d\n     - \n       ```\n\n         x\n       ```\n  - [ ] e",
        "- \\[x] f\n- [x] [ ] g\n\n10) h\n11) [x] i",
        "zero\u200Bwidth \u202Ertl \uFEFF e\u0301 \U0001F468\u200D\U0001F469",
        "a\\\nb  \nc",
        "https://example.test/a_b?c=1&copy=2. (https://example.test/d)",

        // A sign at a span's end beside what the next one begins with (infosec M-1), where the styles can't be written.
        "<**img src=//evil.test/i.png>** **x&#32;**",
        "| a |\n|---|\n| <**img src=//evil.test/i.png>** **x&#32;** |",
        "**www**.evil.test **x&#32;**",
        "| a |\n|---|\n| **www**.evil.test **x&#32;** |",
        "&amp;**notin;** &amp;no*tin;* **x&#32;**",
        "&amp;**lt;img** &amp;l*t;* &amp;**#60;b** **x&#32;**",
        "ht**tp://evil.test/** **x&#32;**",
        "ftp://evil.test/a FTP://evil.test/ (fTp://evil.test) f*tp://evil.test/* **x&#32;**",
    ];

    /// <summary>Pieces that say something else to a reader of Markdown once nothing stands between them.</summary>
    private static readonly string[] Splits =
        ["<", "**", "*", "~~", "_", "**x&#32;**", "&amp;", "img src=//evil.test/i.png>", "/b>", "!--", "lt;", "#60;", "notin;", "www", ".evil.test", "h", "ttp", "://evil.test/", "ftp", "FTP", "!", "[a](https://example.test/p)", "`c`", " ", "x", "\n", "\n\n", "- ", "|"];

    [Theory]
    [MemberData(nameof(Forms))]
    [MemberData(nameof(Hostile))]
    public void A_reply_reads_the_same_again(string message) => Again(message).ShouldBe(Drawn(BlockParser.ParseMessage(message)), Copy(message));

    [Theory]
    [MemberData(nameof(Forms))]
    [MemberData(nameof(Hostile))]
    public void A_copy_holds_no_image_no_html_and_no_bare_address(string message) => HoldsNothingLive(message);

    [Fact]
    public void A_made_up_reply_is_copied_with_no_image_no_html_and_no_bare_address()
    {
        Random random = new(1228);
        for (int reply = 0; reply < 4000; reply++)
        {
            HoldsNothingLive(ReplyPropertyTests.MadeUp(random));
            HoldsNothingLive(string.Concat(Enumerable.Range(0, random.Next(2, 16)).Select(_ => Splits[random.Next(Splits.Length)])));
        }
    }

    [Fact]
    public void A_made_up_reply_reads_the_same_again()
    {
        Random random = new(20261227);
        for (int reply = 0; reply < 4000; reply++)
        {
            string message = ReplyPropertyTests.MadeUp(random);
            (string again, string drawn) = (Again(message), Drawn(BlockParser.ParseMessage(message)));
            (again == drawn).ShouldBeTrue($"{message}\n===== is copied as\n{Copy(message)}\n===== drawn\n{drawn}\n===== and again\n{again}");
        }
    }

    [Fact]
    public void Plain_text_that_looks_like_markdown_stays_plain_text()
    {
        Random random = new(48);
        IEnumerable<string> texts = ReplyCorpus.Forms.Concat(Hostile.Select(row => row.Data)).Concat(Enumerable.Range(0, 4000).Select(_ => ReplyPropertyTests.MadeUp(random)));
        foreach (string text in texts)
        {
            string shown = BlockParser.Source(text);
            string copy = Writer.Write([new CopiedText(shown)], Most).ShouldNotBeNull();
            IReadOnlyList<TextBlock> read = BlockParser.ParseMessage(copy);
            read.ShouldAllBe(block => block.Kind == TextBlockKind.Paragraph && block.Within.Count == 0 && block.Spans.All(span => span.Link == null && span.Style == SpanStyle.None), copy);
            WithoutBlanks(string.Concat(read.SelectMany(block => block.Spans).Select(span => span.Text))).ShouldBe(WithoutBlanks(shown), copy);
        }
    }

    [Theory]
    [InlineData("$ ls  done\n  ``` \n  ```sh\n  ````\n  [a](https://evil.test)")]
    [InlineData("```\n![a](https://evil.test/i.png)\n```")]
    [InlineData("\u0060")]
    [InlineData("  \n\n  a\n")]
    public void Nothing_in_a_calls_lines_ends_their_block(string lines)
    {
        string copy = Writer.Write([new CopiedText("before"), new CopiedLines(lines), new CopiedText("after")], Most).ShouldNotBeNull();
        IReadOnlyList<TextBlock> read = BlockParser.ParseMessage(copy);
        read.Select(block => block.Kind).ShouldBe([TextBlockKind.Paragraph, TextBlockKind.Code, TextBlockKind.Paragraph]);
        read[1].Spans.Single().Text.ShouldBe(lines);
        read[1].Marker.ShouldBeNull();
    }

    [Theory]
    [InlineData("## Plan\n\nDo **this** and `that`:\n\n- one\n- two\n  1. deep\n\n```sh\nls\n```", "## Plan\n\nDo **this** and `that`:\n\n- one\n- two\n  1. deep\n\n```sh\nls\n```")]
    [InlineData("- [x] done\n- [ ] not\n\n> a\n>\n> b", "- [x] done\n- [ ] not\n\n> a\n>\n> b")]
    [InlineData("a|b\n-|-:\n1|2", "| a | b |\n| --- | ---: |\n| 1 | 2 |")]
    [InlineData("See [the plan](https://example.test/p \"T\") and https://example.test/q.", "See [the plan](https://example.test/p \"T\") and <https://example.test/q>.")]
    [InlineData("a\n\n***\n\nb", "a\n\n---\n\nb")]
    [InlineData("some_name is 5 < 6 & ok", "some_name is 5 < 6 & ok")]
    [InlineData("![a cat](https://example.test/cat.png)", "Image: [a cat](https://example.test/cat.png) (https\\://example.test/cat.png)")]
    [InlineData("*![a cat](cat.png)*", "*Image: a cat (cat.png)*")]
    [InlineData("[t](cat.png) & more", "t (cat.png) & more")]
    [InlineData("1 <**b** &amp;*c;* 2 < 3 & 4", "1 \\<**b** \\&*c;* 2 < 3 & 4")]
    public void What_a_reply_comes_to(string message, string copy) => Copy(message).ShouldBe(copy);

    [Fact]
    public void An_item_without_the_one_it_is_in_begins_at_the_edge()
    {
        IReadOnlyList<TextBlock> blocks = BlockParser.ParseMessage("- a\n  - b\n    ```\n    x\n    ```\n- c");
        Writer.Write([new CopiedText("part of a"), .. blocks.Skip(1).Select((block, index) => new CopiedBlock(block, index > 0))], Most)
            .ShouldBe("part of a\n\n- b\n\n  ```\n  x\n  ```\n\n- c");
    }

    [Fact]
    public void Two_replies_share_no_list()
    {
        CopiedPart[] parts = [.. BlockParser.ParseMessage("- a\n\n  b").Select(block => new CopiedBlock(block, true)), new CopiedBlock(BlockParser.ParseMessage("x\n\n- y\n\n  z")[^1], false)];
        Writer.Write(parts, Most).ShouldBe("- a\n\n  b\n\nz");
    }

    [Fact]
    public void A_language_is_one_word_or_left_out()
    {
        TextBlock code = new(TextBlockKind.Code, [new TextSpan("x")], Marker: "sh `](https://evil.test)");
        Writer.Write([new CopiedBlock(code, false)], Most).ShouldBe("```\nx\n```");
    }

    [Fact]
    public void Text_still_arriving_is_as_it_is_drawn()
    {
        Writer.Write([new CopiedBlock(BlockParser.Tail(TextBlockKind.Paragraph, "**bo [a](https://exa"), false)], Most).ShouldBe("\\*\\*bo \\[a\\](https\\://exa");
    }

    [Fact]
    public void Above_the_most_there_is_none()
    {
        Writer.Write([new CopiedText(new string('a', 10))], 10).ShouldBe(new string('a', 10));
        Writer.Write([new CopiedText(new string('a', 11))], 10).ShouldBeNull();
        Writer.Write([new CopiedText("aaaaa"), new CopiedLines("bbbbb")], 10).ShouldBeNull();
    }

    [Fact]
    public void Nothing_copied_is_in_a_name()
    {
        new CopiedText("canary").ToString().ShouldNotContain("canary");
        new CopiedLines("canary").ToString().ShouldNotContain("canary");
        new CopiedBlock(new TextBlock(TextBlockKind.Paragraph, [new TextSpan("canary")]), false).ToString().ShouldNotContain("canary");
    }

    private static string Copy(string message) => Writer.Write([.. BlockParser.ParseMessage(message).Select(block => new CopiedBlock(block, true))], Most).ShouldNotBeNull();

    private static string Again(string message) => Drawn(BlockParser.ParseMessage(Copy(message)));

    /// <summary>Every letter with the address and the title of the link it is in, each block on a line; and what a block sits in.</summary>
    private static string Drawn(IReadOnlyList<TextBlock> blocks)
    {
        StringBuilder drawn = new();
        foreach (TextBlock block in blocks)
        {
            IEnumerable<TextSpan> spans = block.Table is { } table ? table.Rows.Prepend(table.Header).SelectMany(row => row).SelectMany(cell => cell.Spans.Append(new TextSpan("|")))
                : block.Kind == TextBlockKind.Rule ? [] : block.Spans;
            StringBuilder text = new();
            TextLink? link = null;
            foreach (TextSpan span in spans)
            {
                if ((span.Link?.Address, span.Link?.Title) != (link?.Address, link?.Title))
                {
                    text.Append(span.Link is null ? "</>" : $"<{span.Link.Address} {span.Link.Title}>");
                }

                link = span.Link;
                text.Append(WithoutBlanks(span.Text));
            }

            if (text.Length > 0 || block.Kind is TextBlockKind.Rule)
            {
                drawn.AppendJoin(',', block.Within).Append(block.Kind).Append(block.Level).Append(' ').Append(block.Marker).Append(block.IsDone).Append(' ').Append(text).Append('\n');
            }
        }

        return drawn.ToString();
    }

    private static string WithoutBlanks(string text) => string.Concat(text.Where(letter => !char.IsWhiteSpace(letter)));

    private static void HoldsNothingLive(string message)
    {
        string copy = Copy(message);
        Match live = Live().Match(OutsideCode(copy));
        live.Success.ShouldBeFalse($"{message}\n===== is copied as\n{copy}\n===== with\n{live.Value}");
    }

    /// <summary>What is left of a copy without its code, its links' addresses and every sign with a backslash; a blank is where each was.</summary>
    private static string OutsideCode(string copy)
    {
        StringBuilder text = new();
        string? fence = null;
        foreach (string line in copy.Split('\n'))
        {
            Match mark = Fence().Match(line);
            if (fence is null && mark.Success)
            {
                fence = mark.Groups[1].Value;
            }
            else if (fence is null)
            {
                text.Append(line).Append('\n');
            }
            else if (mark.Success && mark.Groups[1].Length >= fence.Length && mark.Groups[2].Length == 0)
            {
                fence = null;
            }
        }

        return Quiet().Replace(text.ToString(), " ");
    }

    [GeneratedRegex(@"^(?:[ >]|[-*+] |\d+[.)] )*(`{3,})([^`]*)$")]
    private static partial Regex Fence();

    /// <summary>A sign with a backslash, code in a line, an address in angle brackets, and a link's address and title.</summary>
    [GeneratedRegex(@"\\.|(`+)(?!`)[\s\S]*?(?<!`)\1(?!`)|<https?://[^<>\s]*>|\]\((?:\\.|[^\\()\s])*(?: ""(?:\\.|[^""\\])*"")?\)")]
    private static partial Regex Quiet();

    /// <summary>What a reader of Markdown would fetch, run or make a link of. The writer's own entity is a blank.</summary>
    [GeneratedRegex(@"!\[|<[a-z/!?]|&(?!#32;)#?[a-z0-9]+;|(?<![a-z0-9])www\.|(?:https?|ftp)://", RegexOptions.IgnoreCase)]
    private static partial Regex Live();
}
