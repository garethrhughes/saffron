using Saffron.Contracts.Threads;
using Saffron.UI.Selecting;
using Saffron.UI.Threads;
using Shouldly;
using Xunit;
using static Saffron.UI.Tests.Selecting.SelectionBench;

namespace Saffron.UI.Tests.Selecting;

/// <summary>Feature 0048, AC-3 and AC-4: what a copy is, in the delta's plain form.</summary>
public sealed class PlainTextTests
{
    private static async Task<string?> AllOf(params TranscriptRow[] rows)
    {
        using SelectionBench bench = new(rows);
        await bench.Selection.SelectAllAsync();
        return await bench.CopyAsync();
    }

    [Fact]
    public async Task An_empty_line_is_between_blocks() =>
        (await AllOf(new UserMessageRow(1, "Do it.\nNow."), Paragraph(2, "First."), Paragraph(3, "Second."))).ShouldBe("Do it.\nNow.\n\nFirst.\n\nSecond.");

    [Fact]
    public async Task Items_have_their_marks_and_follow_each_other() =>
        (await AllOf(Paragraph(1, "List:"), Item(2, 1, "one"), Item(2, 2, "deep", depth: 2), Item(2, 3, "two", "2."), Item(2, 4, "done", done: true), Item(2, 5, "not", "3.", done: false), Paragraph(3, "End.")))
            .ShouldBe("List:\n\n- one\n  - deep\n2. two\n☑ done\n3. ☐ not\n\nEnd.");

    /// <summary>DQ-460: "> " before each line of a quote, once for each level, wherever it is.</summary>
    [Fact]
    public async Task A_quote_has_its_mark_before_each_line_once_for_each_level() =>
        (await AllOf(
            Paragraph(1, "They said:"),
            Within(1, 1, "one\ntwo", TextContainer.Quote),
            Within(1, 2, "deeper", TextContainer.Quote, TextContainer.Quote),
            Within(1, 3, "an item", TextContainer.Quote, TextContainer.ListItem),
            Within(1, 4, "a quote in it", TextContainer.Quote, TextContainer.ListItem, TextContainer.Quote),
            Within(1, 5, "in a list", TextContainer.ListItem, TextContainer.Quote),
            Paragraph(2, "End.")))
            .ShouldBe("They said:\n\n> one\n> two\n\n> > deeper\n\n> - an item\n\n>   > a quote in it\n\n  > in a list\n\nEnd.");

    /// <summary>All of a quote by itself is still one; a few words of it are words, as a part of an item is.</summary>
    [Theory]
    [InlineData(0, 7, "> one\n> two")]
    [InlineData(0, 6, "one\ntw")]
    [InlineData(4, 7, "two")]
    public async Task A_quote_by_itself_has_its_mark_when_all_of_it_is_taken(int from, int to, string copied)
    {
        AgentBlockRow quote = Within(1, 0, "one\ntwo", TextContainer.ListItem, TextContainer.Quote);
        using SelectionBench bench = new(quote);

        bench.Selection.Select(At(quote, from), At(quote, to));

        (await bench.CopyAsync()).ShouldBe(copied);
    }

    [Fact]
    public async Task A_call_is_one_line_with_two_spaces_between_its_parts_and_its_lines_in_by_two() =>
        (await AllOf(Paragraph(1, "Look:"), Call(2, "npm test", ToolCallStatus.Failed, "1 failed\nDone"), Call(3, "ls")))
            .ShouldBe("Look:\n\nBash  npm test  failed\n  1 failed\n  Done\nBash  ls  done");

    [Fact]
    public async Task A_tables_row_is_one_line_with_tabs() =>
        (await AllOf(Table(1, ["State", "Means"], ["on", "runs"], ["off", ""]))).ShouldBe("State\tMeans\non\truns\noff\t");

    [Fact]
    public async Task A_part_of_an_item_has_no_mark_and_one_that_the_selection_comes_into_has()
    {
        AgentBlockRow one = Item(1, 0, "one two");
        AgentBlockRow next = Item(1, 1, "three");
        using SelectionBench bench = new(one, next);

        bench.Selection.Select(At(one, 4), At(next, 2));

        (await bench.CopyAsync()).ShouldBe("two\n- th");
    }

    [Fact]
    public async Task Lines_of_an_output_by_themselves_are_not_in_by_two()
    {
        ToolCallRow row = Opened(1, "ls", "a.txt", "", "b.txt");
        using SelectionBench bench = new(row);

        bench.Selection.Select(At(row, 0, row.FirstLinePart), At(row, 5, row.FirstLinePart + 2));

        (await bench.CopyAsync()).ShouldBe("a.txt\n\nb.txt");
    }

    [Fact]
    public async Task A_closed_row_gives_what_it_draws_and_an_opened_one_every_line_it_holds()
    {
        string[] output = [.. Enumerable.Range(1, 3000).Select(line => $"line {line}")];
        ToolCallRow row = Opened(1, "ls", output);

        (await AllOf(row)).ShouldBe("Bash  ls  done\n" + string.Join('\n', output.Select(line => "  " + line)));

        row.ToggleCommand.Execute(null);
        (await AllOf(row)).ShouldBe("Bash  ls  done");
    }

    [Fact]
    public async Task Text_with_emoji_joined_letters_and_right_to_left_words_is_as_it_is()
    {
        const string text = "a 👩‍👩‍👧 é שלום \u2068x\u2069 \u00AD end";

        (await AllOf(Paragraph(1, text))).ShouldBe(text);
    }

    [Fact]
    public async Task What_does_not_fit_a_row_is_copied_as_it_is_drawn()
    {
        ToolCallRow row = Call(1, new string('x', 500));

        string drawn = CallTexts.TargetOf(row, Width);

        drawn.ShouldEndWith("…");
        drawn.Length.ShouldBeLessThan(200);
        (await AllOf(row)).ShouldBe($"Bash  {drawn}  done");
    }

    [Fact]
    public async Task What_is_no_text_is_passed_over()
    {
        AgentBlockRow rule = new(3, 0, new TextBlock(TextBlockKind.Rule, [new TextSpan("---")]));

        (await AllOf(Call(1, "ls"), rule, new WritingRow(3), Call(4, "pwd"))).ShouldBe("Bash  ls  done\n\nBash  pwd  done");
        (await AllOf(new ModelLineRow(2, "Claude", "opus"), Paragraph(2, "Hello."))).ShouldBe("Claude \u00B7 opus\n\nHello.");
    }

    [Fact]
    public void More_than_the_limit_is_no_text_at_all()
    {
        AgentBlockRow row = Paragraph(1, "0123456789");
        SelectedRow[] rows = [new(row.TextAt(Width)!, new RowSelection(TextPlace.Start, TextPlace.End), true)];

        PlainText.Of(rows, most: 10)!.Text.ShouldBe("0123456789");
        PlainText.Of(rows, most: 9).ShouldBeNull();
    }

    [Theory]
    [InlineData("run src/a/b.ts --only=x, then", 6, "src/a/b.ts", true)]
    [InlineData("run src/a/b.ts --only=x, then", 17, "--only=x", true)]
    [InlineData("see https://a.test/b?c now", 8, "https://a.test/b", true)]
    [InlineData("src/a", 1, "src", false)]
    [InlineData("don't stop", 2, "don't", false)]
    [InlineData("'quoted' x", 0, "'", false)]
    [InlineData("a  b", 1, "  ", false)]
    [InlineData("cafe\u0301 x", 1, "cafe\u0301", false)]
    [InlineData("שלום עולם", 1, "שלום", false)]
    [InlineData("end", 3, "end", false)]
    public void A_double_press_takes_a_word(string text, int at, string word, bool literal)
    {
        (int start, int length) = Word(new RowPart(0, text) { IsLiteral = literal }, at);

        text.Substring(start, length).ShouldBe(word);
    }

    [Fact]
    public void Code_in_a_sentence_is_one_word()
    {
        RowPart part = new(0, "Open src/a.ts, then.") { Literals = [new(5, 8)] };

        Word(part, 7).ShouldBe((5, 8));
        Word(part, 2).ShouldBe((0, 4));
    }

    [Theory]
    [InlineData("abcdef", 6, "abcdef")]
    [InlineData("abcdef", 5, "abcd…")]
    [InlineData("日本語", 7, "日本語")]
    [InlineData("日本語", 6, "日本…")]
    [InlineData("abcdef", 0, "abcdef")]
    [InlineData("ab👩‍👩‍👧cd", 5, "ab…")]
    public void A_line_is_cut_between_whole_characters(string text, double cells, string cut) => DrawnCells.CutEnd(text, cells).ShouldBe(cut);

    [Fact]
    public void A_path_too_long_is_cut_at_its_start() => DrawnCells.CutStart("folder/name.ts", 8).ShouldBe("…name.ts");

    private static (int Start, int Length) Word(RowPart part, int at)
    {
        Contracts.Windowing.TextPart word = WordAt.In(part, at);
        return (word.Start, word.Length);
    }
}
