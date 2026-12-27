using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;
using Saffron.Contracts.Threads;
using Saffron.UI.Controls;
using Saffron.UI.Tests.Support;
using Saffron.UI.Threads;
using Shouldly;
using Xunit;

namespace Saffron.UI.Tests;

/// <summary>
/// Consecutive calls are one box (docs/design/DELTA-2026-12-27-tool-rows.md): the thread's own rows in a real list, however they came. The list measures a row
/// as it is told of it, so a row told of before it had its place in the box kept the height of a box of its own, and nothing was drawn in what was over.
/// </summary>
public sealed class ToolRunTests : IDisposable
{
    private static readonly ThreadId Id = new("t1");
    private static readonly ComposerState Free = new(SendBlock.None, []);
    private readonly Harness _harness = new();
    private readonly ThreadViewModel _thread;
    private readonly VirtualList _list;

    static ToolRunTests() => PopoverHeightTests.Prepare();

    public ToolRunTests()
    {
        _thread = new ThreadViewModel(_harness.Services, Id);
        _list = new VirtualList { RowTemplate = new LaidOutRows(), Post = static action => action(), Overscan = 0, Source = _thread.Rows };
        LaidOut.Attach(_list);
    }

    public void Dispose()
    {
        _thread.Dispose();
        _harness.Dispose();
    }

    [Fact]
    public void Calls_that_were_there_when_the_thread_opened_are_one_box()
    {
        // Another thread's rows were shown: the list has its size, and measures what it is told of at once.
        Load(User(1));

        Load(User(1), Call(2), Call(3), Call(4), Call(5));

        ShouldBeBoxes(4);
    }

    [Fact]
    public void Calls_that_come_together_go_on_with_the_box()
    {
        Load(User(1), Call(2), Call(3));

        Apply(new ItemsAppended([Call(4), Call(5), Call(6)]));

        ShouldBeBoxes(5);
    }

    [Fact]
    public void Each_call_that_comes_goes_on_with_the_box()
    {
        Load(User(1), Call(2));

        for (long seq = 3; seq < 8; seq++)
        {
            Apply(new ItemsAppended([Call(seq)]));
            ShouldBeBoxes((int)seq - 1);
        }
    }

    [Fact]
    public void An_older_page_goes_on_with_the_box_it_ends_in()
    {
        Load(Call(5), Call(6));

        Do(() => _thread.Rows.InsertRange(0, [.. new[] { Call(2), Call(3), Call(4) }.Select(call => new ToolCallRow(call, GroupPosition.Only))]));

        ShouldBeBoxes(5);
    }

    [Fact]
    public void The_calls_of_a_step_opened_in_Stages_are_one_box()
    {
        StageRow run = new("a1", StageKind.Agent, "developer", "Developer", 2, null, StageMark.Working, null);
        StageDetailViewModel detail = new(new StageDetail(run, null, null, [Call(1), Call(2)], [], null), item => [new ToolCallRow((ToolCallItem)item, GroupPosition.Only)]);

        Do(() => _list.Source = detail.ToolRows);
        ShouldBeBoxes(detail.ToolRows, 2);

        Do(() => detail.Update(new StageDetail(run, null, null, [Call(1), Call(2), Call(3), Call(4)], [], null)));
        ShouldBeBoxes(detail.ToolRows, 4);
    }

    /// <summary>The blocks an agent sends between two calls when it says nothing, a bar between them.</summary>
    public static TheoryData<string> Wordless => ["none", "", "\n ", " |\n\n"];

    [Theory]
    [MemberData(nameof(Wordless))]
    public void A_reply_with_no_words_between_two_calls_takes_no_room_when_the_thread_is_loaded(string said)
    {
        string[] blocks = said == "none" ? [] : said.Split('|');
        Load(User(1), Call(2), Said(3, blocks), Call(4), Said(5, blocks), Said(6, blocks), Call(7));

        ShouldBeBoxes(3);
    }

    [Theory]
    [MemberData(nameof(Wordless))]
    public void A_reply_with_no_words_between_two_calls_takes_no_room_while_it_comes(string said)
    {
        string[] blocks = said == "none" ? [] : said.Split('|');
        Load(User(1), Call(2), Call(3));
        double before = _list.Extent;

        Apply(new ItemsAppended([Said(4) with { IsStreaming = true, Model = "sonnet" }]));
        _list.Extent.ShouldBe(before);
        for (int index = 0; index < blocks.Length; index++)
        {
            Apply(new BlockOpened(4, index, TextBlockKind.Paragraph));
            _list.Extent.ShouldBe(before);
            Apply(new TailTextAppended(4, index, blocks[index]));
            _list.Extent.ShouldBe(before);
            Apply(new BlockClosed(4, index, Block(blocks[index])));
            _list.Extent.ShouldBe(before);
        }

        Apply(new MessageClosed(4, WasInterrupted: false));
        _list.Extent.ShouldBe(before);
        Apply(new ItemReplaced(Said(4, blocks)));
        _list.Extent.ShouldBe(before);
        ShouldBeBoxes(2);

        Apply(new ItemsAppended([Call(5)]));
        ShouldBeBoxes(3);
    }

    /// <summary>The box ends there, with the first word.</summary>
    [Fact]
    public void A_reply_that_gets_its_first_word_ends_the_box_and_the_call_after_it_starts_another()
    {
        NotShown();
        Load(User(1), Call(2), Call(3), Said(4) with { IsStreaming = true, Model = "sonnet" });
        Apply(new BlockOpened(4, 0, TextBlockKind.Paragraph), new TailTextAppended(4, 0, " "));
        _thread.Rows.Rows.Skip(3).ShouldAllBe(row => row.DrawsNothing);

        Apply(new TailTextAppended(4, 0, "So"));

        _thread.Rows.Rows.ShouldAllBe(row => !row.DrawsNothing);
        _thread.Rows.Rows.Select(row => row.GetType()).ShouldBe([typeof(UserMessageRow), typeof(ToolCallRow), typeof(ToolCallRow), typeof(ModelLineRow), typeof(AgentBlockRow), typeof(WritingRow)]);

        Apply(new MessageClosed(4, WasInterrupted: false));
        Do(() => _list.Source = _thread.Rows);
        Apply(new ItemsAppended([Call(5), Call(6)]));
        ShouldBeBoxes(2, 2);
    }

    [Fact]
    public void A_reply_cut_off_before_its_first_word_ends_the_box_as_it_says_so()
    {
        Load(User(1), Call(2), Said(3) with { IsStreaming = true });

        Apply(new BlockOpened(3, 0, TextBlockKind.Paragraph), new MessageClosed(3, WasInterrupted: true));
        Apply(new ItemsAppended([Call(4)]));

        ShouldBeBoxes(1, 1);
    }

    /// <summary>The agent is at work: a reply that follows no call has its model line and its dots from the start, as before.</summary>
    [Fact]
    public void A_reply_that_follows_no_call_shows_that_it_is_written()
    {
        NotShown();
        Load(User(1), Said(2) with { IsStreaming = true, Model = "sonnet" });

        Apply(new BlockOpened(2, 0, TextBlockKind.Paragraph));

        _thread.Rows.Rows.ShouldAllBe(row => !row.DrawsNothing);
    }

    [Theory]
    [InlineData(TextBlockKind.Code)]
    [InlineData(TextBlockKind.Rule)]
    public void What_is_drawn_without_words_ends_a_box(TextBlockKind kind)
    {
        Load(User(1), Call(2), new AgentMessageItem(3, [new TextBlock(kind, [])], IsStreaming: false, WasInterrupted: false), Call(4));

        ShouldBeBoxes(1, 1);
    }

    /// <summary>What can stand between two calls or after them, each with a reply of no words on both sides of it: it is drawn, and the box ends there.</summary>
    public static TheoryData<string> Drawn => ["step", "error"];

    [Theory]
    [MemberData(nameof(Drawn))]
    public void What_is_drawn_between_two_calls_ends_the_box_whatever_wordless_replies_are_beside_it(string what)
    {
        ThreadItem between = what == "step"
            ? new StepHeaderItem(4, 1, "review", "reviewer", "sonnet")
            : new RunErrorItem(4, RunErrorKind.TimedOut, Retryable: true, RetryAfter: null);

        Load(User(1), Call(2), Said(3, " "), between, Said(5, " "), Call(6), Call(7));

        ShouldBeBoxes(1, 2);
        ShouldBeDrawn(4);
    }

    [Theory]
    [MemberData(nameof(Drawn))]
    public void What_is_drawn_after_a_call_ends_the_box_as_it_comes(string what)
    {
        Load(User(1), Call(2), Call(3), Said(4, " "));

        Apply(new ItemsAppended([what == "step"
            ? new StepHeaderItem(5, 1, "review", "reviewer", "sonnet")
            : new RunErrorItem(5, RunErrorKind.TimedOut, Retryable: true, RetryAfter: null)]));
        Apply(new ItemsAppended([Said(6, " "), Call(7)]));

        ShouldBeBoxes(2, 1);
        ShouldBeDrawn(5);
    }

    [Fact]
    public void An_approval_card_after_a_call_is_drawn_and_the_call_that_follows_its_answer_goes_on_with_the_box()
    {
        Load(User(1), Call(2), Said(3, " "), Call(4) with { Status = ToolCallStatus.Running }, Said(5, " "));

        Apply(new ApprovalChanged(new ApprovalCard(6, 4, "Read", ToolKind.File, "notes.md", null, "Every command asks first in this thread.", ApprovalOfferKind.None, OfferLabel: null, 0)));

        ApprovalCardRow card = _thread.Rows.Rows.OfType<ApprovalCardRow>().ShouldHaveSingleItem();
        ShouldBeBoxes(2);
        ShouldBeDrawn(card.Seq);

        Apply(new ApprovalChanged(null), new ItemReplaced(Call(4)), new ItemsAppended([Call(7)]));
        ShouldBeBoxes(3);
    }

    /// <summary>A character that was hidden, and one that draws nothing by itself, are something the agent said: only white space is nothing.</summary>
    [Theory]
    [InlineData("\uFFFD")]
    [InlineData("\u200D\u200C")]
    [InlineData("\u2060")]
    public void A_reply_of_characters_that_cannot_be_seen_has_words(string said)
    {
        Load(User(1), Call(2), Said(3, said), Call(4));

        ShouldBeBoxes(1, 1);
        ShouldBeDrawn(3);
    }

    [Fact]
    public void A_refused_and_a_failed_call_in_a_box_keep_what_they_say()
    {
        Load(User(1), Call(2), Call(3) with { Status = ToolCallStatus.Denied, Tail = "Not allowed here." }, Said(4, " "), Call(5) with { Status = ToolCallStatus.Running }, Call(6));

        Apply(new ItemReplaced(Call(5) with { Status = ToolCallStatus.Failed, Tail = "No such file." }));

        ShouldBeBoxes(4);
        _thread.Rows.Rows.OfType<ToolCallRow>().Select(row => (row.Position, row.Status, row.Tail)).ShouldBe(
        [
            (GroupPosition.First, ToolCallStatus.Succeeded, null),
            (GroupPosition.Middle, ToolCallStatus.Denied, "Not allowed here."),
            (GroupPosition.Middle, ToolCallStatus.Failed, "No such file."),
            (GroupPosition.Last, ToolCallStatus.Succeeded, null),
        ]);
    }

    /// <summary>A row of no height at the very top is above the first row of the view's range: it still gets a view when it is to be drawn.</summary>
    [Fact]
    public void A_model_line_at_the_top_is_drawn_once_the_call_above_it_has_gone()
    {
        Load(Call(1), Said(2, " ") with { Model = "sonnet" }, User(3));
        _thread.Rows.Rows.Select(row => row.DrawsNothing).ShouldBe([false, true, true, false]);

        Do(() => _thread.Rows.RemoveRange(0, 1));

        _thread.Rows.Rows.Select(row => row.DrawsNothing).ShouldBe([false, true, false]);
        ShouldBeDrawn(2, 0);
    }

    [Fact]
    public void A_blank_block_after_words_of_the_same_reply_is_not_a_reply_without_words()
    {
        NotShown();
        Load(User(1), Call(2), Said(3) with { IsStreaming = true });
        Apply(new BlockOpened(3, 0, TextBlockKind.Paragraph), new TailTextAppended(3, 0, "So"), new BlockClosed(3, 0, Block("So")));
        Apply(new BlockOpened(3, 1, TextBlockKind.Paragraph), new BlockClosed(3, 1, Block(" ")));

        Apply(new MessageClosed(3, WasInterrupted: false));

        _thread.Rows.Rows.ShouldAllBe(row => !row.DrawsNothing);
    }

    [Fact]
    public void A_whole_reply_of_white_space_that_follows_no_call_takes_no_room()
    {
        Load(User(1));
        double before = _list.Extent;

        Apply(new ItemsAppended([Said(2, " ")]));

        _list.Extent.ShouldBe(before);
        _list.RealisedViewAt(1).ShouldBeNull();
    }

    [Fact]
    public void A_table_and_a_bullet_with_no_words_end_a_box()
    {
        TextTable table = new([ColumnAlignment.None], [new TableCell([])], []);
        Load(
            User(1), Call(2), new AgentMessageItem(3, [new TextBlock(TextBlockKind.Table, []) { Table = table }], IsStreaming: false, WasInterrupted: false),
            Call(4), new AgentMessageItem(5, [new TextBlock(TextBlockKind.ListItem, [], Marker: "•")], IsStreaming: false, WasInterrupted: false), Call(6));

        ShouldBeBoxes(1, 1, 1);
        ShouldBeDrawn(3);
        ShouldBeDrawn(5);
    }

    [Fact]
    public void A_reply_without_words_takes_no_room_in_a_steps_conversation_in_Stages()
    {
        StageRow run = new("a1", StageKind.Agent, "developer", "Developer", 2, null, StageMark.Done, null);
        StageDetailViewModel detail = new(
            new StageDetail(run, null, null, [], [User(1), Said(2, " "), Said(3, "Done.")], null),
            item => item is AgentMessageItem said ? [new AgentBlockRow(said.Seq, 0, said.Blocks[0])] : [new UserMessageRow(item.Seq, "Go on.")]);

        Do(() => _list.Source = detail.ConversationRows);

        detail.ConversationRows.Rows.Select(row => row.DrawsNothing).ShouldBe([false, true, false]);
        _list.RealisedViewAt(1).ShouldBeNull();
        _list.RealisedViewAt(2)!.Frame.Top.ShouldBe(_list.RealisedViewAt(0)!.Frame.Bottom);
    }

    /// <summary>The list would else hold room for it until it is in view, and the scroll bar would be wrong.</summary>
    [Fact]
    public void A_row_that_draws_nothing_is_guessed_to_have_no_height()
    {
        Load(User(1), Call(2), Said(3, " "));

        _thread.Rows.Rows.Select(TranscriptRowTemplate.Instance.GuessHeight).ShouldBe([null, null, 0]);
    }

    // The dots' pulse needs a platform.
    private void NotShown() => _harness.Ui.Run(() => _list.Source = null);

    private static TextBlock Block(string text) => new(TextBlockKind.Paragraph, [new TextSpan(text)]);

    private static AgentMessageItem Said(long seq, params string[] blocks) => new(seq, [.. blocks.Select(Block)], IsStreaming: false, WasInterrupted: false);

    private static UserMessageItem User(long seq) => new(seq, "Look again.");

    private static ToolCallItem Call(long seq) => new(seq, "Read", ToolKind.File, "notes.md", ToolCallStatus.Succeeded, null);

    private void Load(params ThreadItem[] items) => Apply(new ThreadReset(new ThreadSnapshot(
        new ThreadHeader(Id, "Notes", new ThreadLocation(ThreadLocationKind.Scratchpad, "Scratchpad"), ThreadState.Working, ThreadStateReason.None, CanPause: true),
        items, items[0].Seq, HasOlder: false, Free)));

    private void Apply(params ThreadDelta[] deltas) => Do(() => _thread.Apply(new ThreadDeltaBatch(deltas)));

    private void Do(Action change) => _harness.Ui.Run(() =>
    {
        change();
        ((IView)_list).Arrange(new Rect(0, 0, 600, 2_000));
        ((IView)_list.Content).Arrange(new Rect(0, 0, 600, _list.Extent));
        return true;
    });

    private void ShouldBeDrawn(long seq, params int[] at)
    {
        int[] rows = at.Length > 0 ? at : [.. Enumerable.Range(0, _thread.Rows.Count).Where(index => _thread.Rows[index].Seq == seq)];
        rows.ShouldNotBeEmpty();
        rows.ShouldAllBe(index => !_thread.Rows[index].DrawsNothing && _list.RealisedViewAt(index)!.Frame.Height > 0);
    }

    /// <summary>The rows of each box, counted where one begins under the end of the one before: a row's frame is what is drawn of it.</summary>
    private void ShouldBeBoxes(params int[] rows) => ShouldBeBoxes(_thread.Rows, rows);

    private void ShouldBeBoxes(VirtualRows<TranscriptRow> source, params int[] rows)
    {
        List<int> boxes = [];
        double end = double.NaN;
        for (int index = 0; index < source.Count; index++)
        {
            if (source[index] is not ToolCallRow row)
            {
                continue;
            }

            Rect frame = _list.RealisedViewAt(index)!.Frame;
            if (frame.Top == end && row.Position is GroupPosition.Middle or GroupPosition.Last)
            {
                boxes[^1]++;
            }
            else
            {
                boxes.Add(1);
            }

            end = frame.Bottom;
        }

        boxes.ToArray().ShouldBe(rows, string.Join("; ", Enumerable.Range(0, source.Count).Select(index => _list.RealisedViewAt(index)?.Frame)));
    }
}
