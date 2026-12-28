using Saffron.Contracts.Threads;
using Saffron.UI.Selecting;
using Saffron.UI.Threads;
using Shouldly;
using Xunit;
using static Saffron.UI.Tests.Selecting.SelectionBench;

namespace Saffron.UI.Tests.Selecting;

/// <summary>Feature 0048, AC-4c and AC-4e: what of a selection is given to the one who writes the Markdown, and the one way to the clipboard.</summary>
public sealed class MarkdownPartsTests
{
    private static readonly MarkdownDouble Markdown = new();

    [Fact]
    public async Task Whole_blocks_go_as_blocks_a_part_of_one_as_text_and_calls_as_lines()
    {
        AgentBlockRow heading = Paragraph(1, "first words");
        AgentBlockRow rule = new(1, 1, new TextBlock(TextBlockKind.Rule, [new TextSpan("***")]));
        AgentBlockRow item = Item(1, 2, "an item");
        ToolCallRow call = Opened(2, "npm test", "one", "two");
        ToolCallRow next = Call(3, "ls");
        UserMessageRow message = new(4, "mine");
        AgentBlockRow last = Item(5, 0, "last item");
        using SelectionBench bench = new(heading, rule, item, call, next, message, last);
        bench.Selection.Select(At(heading, 6), At(last, 4));

        (await CopyAsync(bench)).ShouldBe("text:words|block:Rule:***|+block:ListItem:an item|lines:Bash  npm test  done\n  one\n  two\nBash  ls  done|text:mine|text:last");

        bench.Selection.Select(At(heading, 0), At(last, 9));
        (await CopyAsync(bench)).ShouldBe("block:Paragraph:first words|+block:Rule:***|+block:ListItem:an item|lines:Bash  npm test  done\n  one\n  two\nBash  ls  done|text:mine|block:ListItem:last item");
    }

    [Fact]
    public async Task Two_replies_are_two_and_text_still_arriving_is_text()
    {
        AgentBlockRow one = Paragraph(1, "one");
        AgentBlockRow two = Paragraph(2, "two");
        AgentBlockRow arriving = new(2, 1, TextBlockKind.Paragraph);
        arriving.Append("**bo");
        using SelectionBench bench = new(one, two, arriving);
        bench.Selection.Select(StartOf(one), EndOf(arriving));

        (await CopyAsync(bench)).ShouldBe("block:Paragraph:one|block:Paragraph:two|text:**bo");
    }

    [Fact]
    public async Task Markdown_has_the_same_most_and_says_the_same()
    {
        AgentBlockRow row = Paragraph(1, "abcd");
        using SelectionBench bench = new(most: 20, row);
        bench.Selection.Select(StartOf(row), EndOf(row));

        (await CopyAsync(bench, isMore: true)).ShouldBe("block:Paragraph:abcd");
        bench.Selection.Notice.ShouldBe("Copied 1 line, more than the screen shows.");

        AgentBlockRow longer = Paragraph(2, "abcdefgh");
        bench.Rows.Add(longer);
        bench.Selection.Select(StartOf(longer), EndOf(longer));
        (await CopyAsync(bench)).ShouldBeNull();
        bench.Selection.Notice.ShouldBe("Not copied: that is more than 10 million characters. Select less of it.");
    }

    [Fact]
    public void A_boxs_text_goes_the_same_way()
    {
        using SelectionBench bench = new(most: 5, Paragraph(1, "a"));

        bench.Ui.Run(() => { bench.Selection.CopyInstead("abcdef"); return true; });
        (bench.Copied.Count, bench.Selection.Notice).ShouldBe((0, "Not copied: that is more than 10 million characters. Select less of it."));

        bench.Clipboard.Throws = true;
        bench.Ui.Run(() => { bench.Selection.CopyInstead("abc"); return true; });
        bench.Selection.Notice.ShouldBe("Couldn't copy. The clipboard is unchanged.");
        bench.Failures.ShouldBe([nameof(InvalidOperationException)]);

        bench.Clipboard.Throws = false;
        bench.Ui.Run(() => { bench.Selection.CopyInstead("abc"); return true; });
        bench.Copied.ShouldBe(["abc"]);
        (bench.Said[^1], bench.Selection.Notice).ShouldBe(("Copied", string.Empty));
    }

    private static async Task<string?> CopyAsync(SelectionBench bench, bool isMore = false)
    {
        int before = bench.Copied.Count;
        await bench.Selection.CopyAsync(isMore, Markdown);
        return bench.Copied.Count > before ? bench.Copied[^1] : null;
    }
}
