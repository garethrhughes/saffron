using Saffron.Contracts.Threads;
using Saffron.Core.Text;
using Shouldly;
using Xunit;

namespace Saffron.Core.Tests.Text;

/// <summary>Feature 0041, AC-1, AC-3, AC-4 and AC-7: what kind of block each form is, and what it sits in.</summary>
public sealed class ReplyBlocksTests
{
    [Fact]
    public void A_table_has_columns_a_header_and_rows() =>
        ReplyText.Lines("| Name | N | M | K |\n|:-----|--:|:-:|---|\n| **a** | 1 | `x` | https://example.test/ |\n| b |").ShouldBe(
            ["Table: Left,Right,Center,None Name | N | M | K / <a:B> | 1 | <x:C> | <https://example.test/:→https://example.test/> / b |  |  | "]);

    [Theory]
    [InlineData("a | b\n--- | ---\n1 | 2")]
    [InlineData("| a | b\n|---|---\n| 1 | 2")]
    [InlineData("  | a | b |  \n  |-|-|\n |1|2|")]
    public void A_table_needs_no_pipes_at_its_edges(string message) => ReplyText.Lines(message).ShouldBe(["Table: None,None a | b / 1 | 2"]);

    [Theory]
    [InlineData("| a |\n|---|\n| `x \\| y` |", "<x | y:C>")]
    [InlineData("| a |\n|---|\n| `x | y` |", "<x | y:C>")]
    [InlineData("| a |\n|---|\n| x \\| y |", "x | y")]
    [InlineData("| a |\n|---|\n| c:\\\\ |", "c:\\")]
    public void A_pipe_in_a_cell_is_text_when_it_is_escaped_or_in_code(string message, string cell) => ReplyText.Lines(message).ShouldBe(["Table: None a / " + cell]);

    [Fact]
    public void Lone_backticks_in_two_cells_are_no_code_span() =>
        ReplyText.Lines("| a | b |\n|---|---|\n| ` | ` |").ShouldBe(["Table: None,None a | b / ` | `"]);

    [Theory]
    [InlineData("| a | b |\n|---|---|\n| 1 | 2 | 3 |")]
    [InlineData("| a | b |\n|---|---|\n| 1 | 2 |\n| ` | 2 | 3 |")]
    public void A_row_with_more_cells_than_the_header_makes_the_table_source(string message) => ReplyText.Lines(message).ShouldBe(["Code: " + message]);

    [Theory]
    [InlineData("| a | b |\n|---|")]
    [InlineData("| a | b |\n|---|x|")]
    [InlineData("| a | b |\n| - - | - |")]
    [InlineData("| a |\n|:|")]
    [InlineData("| a |\n||")]
    public void Without_a_delimiter_row_that_fits_the_header_there_is_no_table(string message) => ReplyText.Lines(message).ShouldBe(["Paragraph: " + message]);

    [Fact]
    public void Lines_above_a_header_stay_a_paragraph_and_a_table_ends_at_a_blank_line_or_another_block() =>
        ReplyText.Lines("one\ntwo\n| a |\n|---|\n| 1 |\n- item\n\n| a |\n|---|\n\nafter").ShouldBe(
            ["Paragraph: one\ntwo", "Table: None a / 1", "I ListItem •: item", "Table: None a", "Paragraph: after"]);

    [Fact]
    public void A_table_can_be_in_a_quote_and_in_an_item_and_on_its_first_line() =>
        ReplyText.Lines("> | a |\n> |---|\n> | 1 |\n\n- text\n  | b |\n  |---|\n- | c |\n  |---|").ShouldBe(
            ["Q Table: None a / 1", "I ListItem •: text", "I Table: None b", "I ListItem •: ", "I Table: None c"]);

    /// <summary>AC-9a: the line above the code is drawn as a label, so it is one language's name or it isn't there.</summary>
    [Theory]
    [InlineData("sh")]
    [InlineData("c++")]
    [InlineData("c#")]
    [InlineData("objective-c")]
    [InlineData("x86_64.asm")]
    [InlineData("abcdefghijklmnopqrst")]
    public void A_language_after_a_fence_is_said(string language)
    {
        TextBlock block = BlockParser.ParseMessage("```" + language + " \nls\n```").ShouldHaveSingleItem();

        (block.Marker, block.Spans.ShouldHaveSingleItem().Text).ShouldBe((language, "ls"));
    }

    [Theory]
    [InlineData("Saffron ran this in the sandbox · exit code 0")]
    [InlineData("sh title=\"Saffron\"")]
    [InlineData("abcdefghijklmnopqrstu")]
    [InlineData("Größe")]
    [InlineData("a:b")]
    public void Anything_else_after_a_fence_is_the_codes_first_line(string words)
    {
        TextBlock block = BlockParser.ParseMessage("```" + words + "\nls\n\nll\n```").ShouldHaveSingleItem();
        TextBlock empty = BlockParser.ParseMessage("~~~ " + words + "\n~~~").ShouldHaveSingleItem();

        (block.Marker, block.Spans.ShouldHaveSingleItem().Text).ShouldBe((null, words + "\nls\n\nll"));
        (empty.Marker, empty.Spans.ShouldHaveSingleItem().Text).ShouldBe((null, words));
    }

    [Fact]
    public void A_table_is_source_beyond_its_limits()
    {
        Kind(rows: 200, columns: 1).ShouldBe(TextBlockKind.Table);
        Kind(rows: 201, columns: 1).ShouldBe(TextBlockKind.Code);
        Kind(rows: 49, columns: 20).ShouldBe(TextBlockKind.Table);
        Kind(rows: 50, columns: 20).ShouldBe(TextBlockKind.Code);
        Kind(rows: 1, columns: 21).ShouldBe(TextBlockKind.Code);

        static TextBlockKind Kind(int rows, int columns)
        {
            string message = Row("h", columns) + "\n" + Row("---", columns) + string.Concat(Enumerable.Repeat("\n" + Row("c", columns), rows));
            TextBlock block = BlockParser.ParseMessage(message).ShouldHaveSingleItem();
            block.Spans.ShouldBe([new TextSpan(message)], "its source is there either way");
            return block.Kind;
        }

        static string Row(string cell, int columns) => "|" + string.Concat(Enumerable.Repeat(cell + "|", columns));
    }

    /// <summary>AC-7: what a table costs to measure is its text. Bars, the white space round a cell and the line of dashes don't count.</summary>
    [Fact]
    public void A_table_is_source_beyond_30000_characters_in_its_cells()
    {
        Kind(new string('x', 29_998)).ShouldBe(TextBlockKind.Table);
        Kind(new string('x', 29_999)).ShouldBe(TextBlockKind.Code);

        static TextBlockKind Kind(string cell) => BlockParser.ParseMessage($"|  h  |\n| {new string('-', 100)} |\n| {cell} |\n|  i  |").ShouldHaveSingleItem().Kind;
    }

    [Fact]
    public void Links_and_spans_in_a_table_are_counted_over_all_its_cells()
    {
        string row = "\n|" + string.Concat(Enumerable.Repeat("[a](https://example.test) |", 10));
        string message = "|" + string.Concat(Enumerable.Repeat("h|", 10)) + "\n|" + string.Concat(Enumerable.Repeat("-|", 10));

        BlockParser.ParseMessage(message + string.Concat(Enumerable.Repeat(row, 20))).Single().Kind.ShouldBe(TextBlockKind.Table);
        BlockParser.ParseMessage(message + string.Concat(Enumerable.Repeat(row, 21))).Single().Kind.ShouldBe(TextBlockKind.Code);
    }

    [Fact]
    public void Lists_nest_and_hold_paragraphs_and_code() =>
        ReplyText.Lines("- one\n  - two\n    1. three\n\n       more\n\n  ```sh\n  ls\n    -l\n  ```\n- four\n\nafter").ShouldBe(
        [
            "I ListItem •: one", "II ListItem •: two", "III ListItem 1.: three", "III Paragraph: more", "I Code sh: ls\n  -l", "I ListItem •: four", "Paragraph: after",
        ]);

    [Theory]
    [InlineData("1. a\n  - b\n2. c")]
    [InlineData("1. a\n   - b\n2. c")]
    [InlineData("1. a\n    - b\n2. c")]
    [InlineData("1. a\n\t- b\n2. c")]
    public void A_bullet_under_a_number_nests_from_two_spaces_on(string message) =>
        ReplyText.Lines(message).ShouldBe(["I ListItem 1.: a", "II ListItem •: b", "I ListItem 2.: c"]);

    [Fact]
    public void A_number_at_two_spaces_is_the_next_item_not_an_inner_one() =>
        ReplyText.Lines("1. a\n  2. b").ShouldBe(["I ListItem 1.: a", "I ListItem 2.: b"]);

    [Fact]
    public void A_list_item_can_begin_with_another_block() =>
        ReplyText.Lines("- ```\n  x\n  ```\n- > q\n- # h\n- - in").ShouldBe(
            ["I ListItem •: ", "I Code: x", "I ListItem •: ", "IQ Paragraph: q", "I ListItem •: ", "I Heading1: h", "I ListItem •: ", "II ListItem •: in"]);

    [Fact]
    public void Only_a_bullet_with_text_or_the_number_one_interrupts_a_paragraph() =>
        ReplyText.Lines("It was in\n2026. Then\n-\n1. one").ShouldBe(["Paragraph: It was in\n2026. Then\n-", "I ListItem 1.: one"]);

    [Fact]
    public void Tasks_say_whether_they_are_done() =>
        ReplyText.Lines("- [ ] a\n- [x] b\n1. [X] **c**\n- [y] d\n- [ ]\n- [x](y)").ShouldBe(
            ["I ListItem • [ ]: a", "I ListItem • [x]: b", "I ListItem 1. [x]: <c:B>", "I ListItem •: [y] d", "I ListItem •: [ ]", "I ListItem •: x (y)"]);

    [Fact]
    public void Quotes_nest_and_hold_other_blocks() =>
        ReplyText.Lines("> a\nlazy\n> > b\n>\n> # c\n> - d\n>   > e\n> ```\n> f\n\ng").ShouldBe(
            ["Q Paragraph: a\nlazy", "QQ Paragraph: b", "Q Heading1: c", "QI ListItem •: d", "QIQ Paragraph: e", "Q Code: f", "Paragraph: g"]);

    [Theory]
    [InlineData("---")]
    [InlineData("***")]
    [InlineData("___")]
    [InlineData("- - -")]
    [InlineData(" *  *  * ")]
    [InlineData("_____")]
    public void A_rule_is_three_marks(string line)
    {
        ReplyText.Lines(line).ShouldBe(["Rule: " + line.TrimStart()]);
        ReplyText.Lines("a\nb\n" + line + "\nc").ShouldBe(["Paragraph: a\nb", "Rule: " + line.TrimStart(), "Paragraph: c"]);
    }

    [Theory]
    [InlineData("--")]
    [InlineData("--*")]
    [InlineData("-- - x")]
    [InlineData("+++")]
    public void Fewer_or_mixed_marks_are_text(string line) => ReplyText.Lines(line).ShouldBe(["Paragraph: " + line]);

    [Fact]
    public void Headings_have_hashes_or_an_underline() =>
        ReplyText.Lines("###### six ##\n####### seven\n\n# C#\n#tag\n\nOne\n=====\nTwo **b**\n---\nx\n--\n").ShouldBe(
            ["Heading6: six", "Paragraph: ####### seven", "Heading1: C#", "Paragraph: #tag", "Heading1: One", "Heading2: Two <b:B>", "Paragraph: x\n--"]);

    [Fact]
    public void Code_has_fences_of_either_mark_and_any_length_and_keeps_its_info_word_whole() =>
        ReplyText.Lines("````md title=\"a b\"\n```\nx\n```\n````\n~~~ a`b\n```\n~~~~\n``` a`b").ShouldBe(
            ["Code: md title=\"a b\"\n```\nx\n```", "Code: a`b\n```", "Paragraph: ``` a`b"]);

    [Fact]
    public void A_block_indented_by_four_is_code_outside_a_list_only() =>
        ReplyText.Lines("    a\n\n      b\n\nc\n    d\n\n- e\n\n      f\n\n>     g").ShouldBe(
            ["Code: a\n\n  b", "Paragraph: c\nd", "I ListItem •: e", "I Paragraph: f", "Q Code: g"]);

    [Fact]
    public void Tabs_are_kept_in_code_and_count_as_indents() =>
        ReplyText.Lines("```go\n\tx\n```\n\tindented\n- a\n\n\t```\n\t\ty\n\t```").ShouldBe(
            ["Code go: \tx", "Code: indented", "I ListItem •: a", "I Code: \ty"]);

    [Fact]
    public void Html_is_text() => ReplyText.Lines("<b>a</b><br><!-- c -->\n\n<div>\n").ShouldBe(["Paragraph: <b>a</b><br><!-- c -->", "Paragraph: <div>"]);

    [Fact]
    public void Nesting_deeper_than_eight_is_drawn_at_eight()
    {
        ReplyText.Lines(">>>>>>>>>> a\n>>>>>>>>>> b").ShouldBe(["QQQQQQQQ Paragraph: a\nb"]);
        string[] items = ReplyText.Lines(string.Concat(Enumerable.Range(0, 11).Select(depth => new string(' ', depth * 2) + $"- {depth}\n")) + "- end");
        items.Select(line => line.IndexOf(' ', StringComparison.Ordinal)).ShouldBe([1, 2, 3, 4, 5, 6, 7, 8, 8, 8, 8, 1]);
    }

    /// <summary>Review of 6aa39be7, m-2.</summary>
    [Theory]
    [InlineData("| `a|b` | c |\n|---|---|", "Table: None,None <a|b:C> | c")]
    [InlineData("|x\\\\|y|\n|---|---|", "Table: None,None x\\ | y")]
    [InlineData("```\na\n    ```\nb\n```", "Code: a\n    ```\nb")]
    [InlineData(">\t\tx", "Q Code:   x")]
    [InlineData("-      x\n\n  1. y", "I ListItem •: x", "II ListItem 1.: y")]
    public void A_form_at_its_edge(string message, params string[] lines) => ReplyText.Lines(message).ShouldBe(lines);

    /// <summary>A lone carriage return ends a line; with a line feed after it they are one end, also cut between two deltas.</summary>
    [Fact]
    public void A_carriage_return_ends_a_line_once()
    {
        ReplyText.Lines("10%\r50%").ShouldBe(["Paragraph: 10%\n50%"]);
        ReplyText.Lines("a\r\nb\r\r\nc").ShouldBe(["Paragraph: a\nb", "Paragraph: c"]);
        ReplyText.Lines("```\rx\r\n\r```").ShouldBe(["Code: x\n"]);
    }

    /// <summary>Review of 6aa39be7, s-1: a message made to be many blocks doesn't make many rows.</summary>
    [Theory]
    [InlineData("- ")]
    [InlineData("- a\n")]
    [InlineData("a\n\n")]
    [InlineData("***\n")]
    [InlineData("> # a\n")]
    [InlineData("```\n```\n")]
    public void Beyond_the_most_blocks_the_rest_is_one_paragraph_of_source(string repeated)
    {
        string message = string.Concat(Enumerable.Repeat(repeated, BlockSplitter.MostBlocks * 2)) + "**z**\u202E\n\n# end\n";
        IReadOnlyList<TextBlock> blocks = BlockParser.ParseMessage(message);

        blocks.Count.ShouldBeInRange(BlockSplitter.MostBlocks, BlockSplitter.MostBlocks + 1);
        blocks[^1].Kind.ShouldBe(TextBlockKind.Paragraph);
        blocks[^1].Within.ShouldBeEmpty();
        string text = blocks[^1].Spans.ShouldHaveSingleItem().Text;
        text.ShouldEndWith(repeated == "- " ? "# end" : repeated + "**z**\uFFFD\n\n# end");

        BlockSplitter splitter = new();
        List<SplitEvent> events = [];
        foreach (char c in message)
        {
            splitter.Append(c.ToString(), events);
        }

        splitter.Complete(events);
        events.Where(split => split.Block is not null).Select(split => ReplyText.Line(BlockParser.Parse(split.Block!))).ShouldBe(blocks.Select(ReplyText.Line));
    }

    [Fact]
    public void A_message_of_exactly_the_most_blocks_is_all_read()
    {
        IReadOnlyList<TextBlock> blocks = BlockParser.ParseMessage(string.Concat(Enumerable.Repeat("- **a**\n", BlockSplitter.MostBlocks)) + "\n\n");

        blocks.Count.ShouldBe(BlockSplitter.MostBlocks);
        blocks[^1].Kind.ShouldBe(TextBlockKind.ListItem);
    }

    /// <summary>The one guard for a stored reply (AC-4).</summary>
    [Fact]
    public void A_message_that_cannot_be_cut_into_blocks_is_its_source()
    {
        List<Exception> failed = [];

        IReadOnlyList<TextBlock> blocks = BlockParser.ParseMessage("**a**\r\n# b\u202E", () => throw new InvalidOperationException(), failed.Add);

        blocks.Select(ReplyText.Line).ShouldBe(["Paragraph: **a**\n# b\uFFFD"]);
        failed.ShouldHaveSingleItem().ShouldBeOfType<InvalidOperationException>();
    }

    [Fact]
    public void A_block_that_cannot_be_read_is_its_source()
    {
        SplitBlock block = new(TextBlockKind.ListItem, "a **b**", [TextContainer.ListItem], Marker: "1.");

        ReplyText.Line(BlockParser.ParseOrSource(block, _ => throw new InvalidOperationException("a **b**"))).ShouldBe("I ListItem 1.: a **b**");
        ReplyText.Line(BlockParser.ParseOrSource(block with { Marker = "x\u200Dy" }, _ => throw new InvalidOperationException())).ShouldBe("I ListItem x\uFFFDy: a **b**");
        ReplyText.Line(BlockParser.ParseOrSource(block with { Kind = TextBlockKind.Table, Marker = null }, _ => throw new InvalidOperationException())).ShouldBe("I Code: a **b**");
    }
}
