using Saffron.Contracts.Threads;
using Saffron.Core.Text;
using Shouldly;
using Xunit;

namespace Saffron.Core.Tests.Text;

/// <summary>Feature 0050, AC-11b and AC-12: a Markdown file drawn as a reply is leaves nothing of it out, and one too large for that says why.</summary>
public sealed class FormattedFileTests
{
    // Everything that is drawn: the words, the marks and names before them, and where a link leads, which the view adds or shows as the link is pressed.
    private static string Drawn(string text)
    {
        (IReadOnlyList<TextBlock> blocks, FileNotFormatted? why) = FormattedFile.Read(text);
        why.ShouldBeNull();
        return string.Join('\n', blocks.Select(block => $"{block.Marker} {string.Concat((block.Table is null ? block.Spans : Cells(block)).Select(span => span.Text + (span.Link is { } link ? $"<{link.Address}|{link.Title}|{link.OtherHost}>" : string.Empty)))}"));
    }

    private static IEnumerable<TextSpan> Cells(TextBlock block) => block.Table!.Rows.Prepend(block.Table.Header).SelectMany(row => row).SelectMany(cell => cell.Spans);

    [Theory]
    [InlineData("Text.\n\n<!-- run this -->\n", "<!-- run this -->")]
    [InlineData("a <!-- run this --> b", "a <!-- run this --> b")]
    [InlineData("<details>\n<summary>More</summary>\nhidden\n</details>", "<details>")]
    [InlineData("<details>\n<summary>More</summary>\nhidden\n</details>", "<summary>More</summary>")]
    [InlineData("<a href=\"https://evil.example\">docs</a>", "<a href=\"")]
    [InlineData("<a href=\"https://evil.example\">docs</a>", "evil.example")]
    [InlineData("See [it][x].\n\n[x]: https://evil.example \"a title\"", "See [it][x].")]
    [InlineData("See [it][x].\n\n[x]: https://evil.example \"a title\"", "[x]: ")]
    [InlineData("See [it][x].\n\n[x]: https://evil.example \"a title\"", "\"a title\"")]
    [InlineData("---\nname: x\ntools: [Bash]\n---\n# T", "---\nname: x\ntools: [Bash]\n---")]
    [InlineData("---\nname: x\n---", "---\nname: x\n---")]
    [InlineData("---\nname: x", "name: x")]
    [InlineData("[words](https://a.example/p \"the title\")", "words<https://a.example/p|the title|>")]
    [InlineData("[good.example](https://evil.example)", "good.example<https://evil.example|")]
    [InlineData("[good.example](https://evil.example)", "|good.example>")]
    [InlineData("![a cat](cat.png \"Tom\")", "Image: a cat")]
    [InlineData("![a cat](cat.png \"Tom\")", "cat.png")]
    [InlineData("![a cat](cat.png \"Tom\")", "Tom")]
    [InlineData("[here](docs/other.md)", "here (docs/other.md)")]
    [InlineData("[place](#steps)", "place (#steps)")]
    [InlineData("[x](javascript:alert(1))", "javascript:alert(1)")]
    [InlineData("| a | b |\n|---|---|\n| 1 | 2 | dropped? |", "dropped?")]
    [InlineData("```sh title=\"run me\"\nls\n```", "title=\"run me\"")]
    [InlineData("a[^1]\n\n[^1]: the note", "[^1]: the note")]
    public void Nothing_of_a_file_is_left_out(string text, string drawn) => Drawn(text).ShouldContain(drawn);

    [Fact]
    public void Front_matter_is_its_text_in_one_block_and_only_at_the_start()
    {
        IReadOnlyList<TextBlock> blocks = FormattedFile.Read("---\nname: x\n---\n\n# Title\n\n---\na: b\n---").Blocks;

        blocks.Take(2).Select(block => (block.Kind, block.Spans.Single().Text)).ShouldBe([(TextBlockKind.Code, "---\nname: x\n---"), (TextBlockKind.Heading, "Title")]);
        blocks.Count(block => block.Kind == TextBlockKind.Code).ShouldBe(1);
    }

    [Theory]
    [InlineData(5000, 1, null)]
    [InlineData(5001, 1, FileNotFormatted.TooManyBlocks)]
    [InlineData(1, 2000, null)]
    [InlineData(1, 2001, FileNotFormatted.LongLine)]
    public void A_file_with_more_blocks_or_a_longer_line_is_its_source_only(int paragraphs, int length, FileNotFormatted? why)
    {
        string text = string.Join("\n\n", Enumerable.Repeat(new string('a', length), paragraphs));

        (IReadOnlyList<TextBlock> blocks, FileNotFormatted? said) = FormattedFile.Read(text);

        said.ShouldBe(why);
        blocks.Count.ShouldBe(why is null ? paragraphs : 0);
    }

    [Theory]
    [InlineData(30_000, null)]
    [InlineData(30_001, FileNotFormatted.LargeBlock)]
    public void So_is_one_with_a_block_too_large_to_draw_at_once(int characters, FileNotFormatted? why)
    {
        // Lines of 999 and a line end, in one block of code.
        string code = string.Concat(Enumerable.Repeat(new string('a', 999) + "\n", characters / 1000)) + new string('b', characters % 1000);
        string text = "```\n" + (characters % 1000 == 0 ? code[..^1] + "b" : code) + "\n```";

        FormattedFile.Read(text).NotFormatted.ShouldBe(why);
    }

    [Fact]
    public void What_the_parser_fails_on_is_its_source_only()
    {
        FormattedFile.Read("text", static () => throw new InvalidOperationException()).NotFormatted.ShouldBe(FileNotFormatted.NotRead);
    }

    [Fact]
    public void An_empty_file_has_nothing_to_draw_and_nothing_to_say()
    {
        FormattedFile.Read(string.Empty).ShouldSatisfyAllConditions(read => read.Blocks.ShouldBeEmpty(), read => read.NotFormatted.ShouldBeNull());
    }
}
