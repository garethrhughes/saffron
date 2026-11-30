using Saffron.Contracts.Threads;
using Saffron.Core.Text;
using Shouldly;
using Xunit;

namespace Saffron.Core.Tests.Text;

public sealed class BlockSplitterTests
{
    private const string Mixed = "# Plan\nFirst paragraph\nstill the first.\n\n- one\n- two\n  wrapped\n1. first\n\n```csharp\nint x = 1;\n\n``` not a fence\n```\nAfter the code.\n#hashtag is text\n*emphasis* at the start";

    public static TheoryData<string> Messages =>
    [
        Mixed,
        "one line",
        "",
        "\n\n  \n",
        "```\nnever closed",
        "- a\n\n- b\n\n\npara",
        "1) one\n2) two",
        "text\n```\ncode\n```\ntext",
        "###### deep\n####### too deep",
        "**bold** start\n-not a list\n- a list",
    ];

    [Fact]
    public void Splits_headings_paragraphs_list_items_and_fenced_code()
    {
        Closed(Mixed).ShouldBe(
        [
            (TextBlockKind.Heading, "# Plan"),
            (TextBlockKind.Paragraph, "First paragraph\nstill the first."),
            (TextBlockKind.ListItem, "- one"),
            (TextBlockKind.ListItem, "- two\n  wrapped"),
            (TextBlockKind.ListItem, "1. first"),
            (TextBlockKind.Code, "```csharp\nint x = 1;\n\n``` not a fence\n```"),
            (TextBlockKind.Paragraph, "After the code.\n#hashtag is text\n*emphasis* at the start"),
        ]);
    }

    [Fact]
    public void A_fence_that_never_closes_ends_with_the_message()
    {
        Closed("```\nnever closed").ShouldBe([(TextBlockKind.Code, "```\nnever closed")]);
    }

    [Theory]
    [MemberData(nameof(Messages))]
    public void The_blocks_are_the_same_however_the_text_was_cut_into_deltas(string message)
    {
        List<(TextBlockKind, string)> whole = Closed(message);
        Random random = new(20261130);

        for (int attempt = 0; attempt < 50; attempt++)
        {
            Closed(message, random).ShouldBe(whole);
        }
    }

    [Theory]
    [MemberData(nameof(Messages))]
    public void Nothing_but_white_space_is_left_out_of_the_blocks(string message)
    {
        string kept = string.Concat(Closed(message).Select(block => block.Item2));

        WithoutWhiteSpace(kept).ShouldBe(WithoutWhiteSpace(message));
    }

    [Theory]
    [MemberData(nameof(Messages))]
    public void The_text_streamed_into_a_block_is_the_source_it_closes_with(string message)
    {
        Random random = new(7);
        List<SplitEvent> events = Split(message, random);
        Dictionary<int, string> streamed = [];

        foreach (SplitEvent split in events)
        {
            switch (split.Kind)
            {
                case SplitEventKind.Opened:
                    streamed.ShouldNotContainKey(split.BlockIndex);
                    streamed[split.BlockIndex] = string.Empty;
                    break;
                case SplitEventKind.Text:
                    streamed[split.BlockIndex] += split.Text;
                    break;
                default:
                    streamed[split.BlockIndex].ShouldBe(split.Text);
                    break;
            }
        }
    }

    [Fact]
    public void Block_indexes_count_up_from_zero_and_each_block_opens_before_it_closes()
    {
        List<SplitEvent> events = Split(Mixed, random: null);

        events.Where(split => split.Kind == SplitEventKind.Opened).Select(split => split.BlockIndex).ShouldBe(Enumerable.Range(0, 7));
        events.Where(split => split.Kind == SplitEventKind.Closed).Select(split => split.BlockIndex).ShouldBe(Enumerable.Range(0, 7));
    }

    [Fact]
    public void The_open_block_can_be_read_while_it_streams()
    {
        BlockSplitter splitter = new();
        splitter.Append("# Title\nSome te", []);

        splitter.HasOpenBlock.ShouldBeTrue();
        splitter.OpenKind.ShouldBe(TextBlockKind.Paragraph);
        splitter.OpenText.ShouldBe("Some te");
        splitter.OpenIndex.ShouldBe(1);
    }

    [Fact]
    public void A_line_is_held_only_until_its_kind_is_known()
    {
        BlockSplitter splitter = new();
        List<SplitEvent> events = [];

        splitter.Append("#", events);
        events.ShouldBeEmpty();
        splitter.Append("# ", events);

        events.ShouldBe([new SplitEvent(SplitEventKind.Opened, 0, TextBlockKind.Heading, ""), new SplitEvent(SplitEventKind.Text, 0, TextBlockKind.Heading, "## ")]);
    }

    private static List<(TextBlockKind, string)> Closed(string message, Random? random = null) =>
        [.. Split(message, random).Where(split => split.Kind == SplitEventKind.Closed).Select(split => (split.BlockKind, split.Text))];

    private static List<SplitEvent> Split(string message, Random? random)
    {
        BlockSplitter splitter = new();
        List<SplitEvent> events = [];
        int position = 0;
        while (position < message.Length)
        {
            int length = random is null ? message.Length : Math.Min(message.Length - position, random.Next(1, 6));
            splitter.Append(message.Substring(position, length), events);
            position += length;
        }

        splitter.Complete(events);
        return events;
    }

    private static string WithoutWhiteSpace(string text) => string.Concat(text.Where(c => !char.IsWhiteSpace(c)));
}
