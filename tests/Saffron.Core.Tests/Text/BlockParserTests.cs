using Saffron.Contracts.Threads;
using Saffron.Core.Text;
using Shouldly;
using Xunit;

namespace Saffron.Core.Tests.Text;

public sealed class BlockParserTests
{
    /// <summary>Markers the parser takes out of the text and turns into a kind, a level, a marker or a style.</summary>
    private const string MarkerCharacters = "*`#-+" + BlockParser.Bullet;

    public static TheoryData<string> Messages =>
    [
        "# A *big* plan\n\nSome **strong** and *soft* and `code` text, and ***both***.\n\n- first `item`\n- second\n\n3. third\n\n```sh\nls -la\n```\n\nA table | stays | as source\n> and a quote, and a [link](https://example.test).",
        "Unbalanced **strong and *emphasis and `code",
        "a * b * c and 2 ** 3",
        "```\nno language\n```",
        "``double `tick` code``",
    ];

    [Fact]
    public void A_paragraph_carries_the_three_inline_styles()
    {
        TextBlock block = BlockParser.Parse(TextBlockKind.Paragraph, "plain **strong** *soft* `code` ***both***");

        block.Kind.ShouldBe(TextBlockKind.Paragraph);
        block.Spans.ShouldBe(
        [
            new TextSpan("plain "),
            new TextSpan("strong", SpanStyle.Strong),
            new TextSpan(" "),
            new TextSpan("soft", SpanStyle.Emphasis),
            new TextSpan(" "),
            new TextSpan("code", SpanStyle.Code),
            new TextSpan(" "),
            new TextSpan("both", SpanStyle.Strong | SpanStyle.Emphasis),
        ]);
    }

    [Fact]
    public void A_marker_with_no_partner_stays_as_text()
    {
        BlockParser.Parse(TextBlockKind.Paragraph, "a * b ** c ` d").Spans.ShouldBe([new TextSpan("a * b ** c ` d")]);
    }

    [Fact]
    public void A_heading_has_its_level_and_no_hashes()
    {
        TextBlock block = BlockParser.Parse(TextBlockKind.Heading, "### Third level");

        block.Level.ShouldBe(3);
        block.Spans.ShouldBe([new TextSpan("Third level")]);
    }

    [Theory]
    [InlineData("- item", BlockParser.Bullet)]
    [InlineData("* item", BlockParser.Bullet)]
    [InlineData("12. item", "12.")]
    [InlineData("3) item", "3)")]
    public void A_list_item_has_its_marker(string source, string marker)
    {
        TextBlock block = BlockParser.Parse(TextBlockKind.ListItem, source);

        block.Marker.ShouldBe(marker);
        block.Spans.ShouldBe([new TextSpan("item")]);
    }

    [Fact]
    public void A_code_block_is_one_unstyled_span_without_its_fences()
    {
        TextBlock block = BlockParser.Parse(TextBlockKind.Code, "```csharp\nint x = 1;\n**not strong**\n```");

        block.Spans.ShouldBe([new TextSpan("int x = 1;\n**not strong**")]);
        block.Marker.ShouldBe("csharp");
    }

    [Fact]
    public void A_parsed_block_is_closed_and_a_tail_is_not()
    {
        BlockParser.Parse(TextBlockKind.Paragraph, "text").IsClosed.ShouldBeTrue();
        BlockParser.Tail(TextBlockKind.Paragraph, "te").ShouldSatisfyAllConditions(
            tail => tail.IsClosed.ShouldBeFalse(),
            tail => tail.Spans.ShouldBe([new TextSpan("te")]));
    }

    /// <summary>
    /// The rule (feature brief 0001, section 6.5): the text of a message's spans, with each block's marker put
    /// back in front, is the message once white space and the marker characters are taken out of both.
    /// </summary>
    [Theory]
    [MemberData(nameof(Messages))]
    public void Nothing_in_a_message_is_dropped(string message)
    {
        IReadOnlyList<TextBlock> blocks = BlockParser.ParseMessage(message);

        string shown = string.Concat(blocks.Select(block => (block.Marker ?? string.Empty) + string.Concat(block.Spans.Select(span => span.Text))));

        Bare(shown).ShouldBe(Bare(message));
    }

    private static string Bare(string text) => string.Concat(text.Where(c => !char.IsWhiteSpace(c) && !MarkerCharacters.Contains(c, StringComparison.Ordinal)));
}
