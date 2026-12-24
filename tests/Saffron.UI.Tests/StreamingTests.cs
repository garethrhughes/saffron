using Microsoft.Maui.Controls;
using Saffron.Contracts.Threads;
using Saffron.UI.Design;
using Saffron.UI.Tests.Support;
using Saffron.UI.Threads;
using Shouldly;
using Xunit;

namespace Saffron.UI.Tests;

/// <summary>
/// DQ-17 (ThreadSingle): the model line above a reply's first block, Thinking then Working in the thread header, the
/// three dots under the tail block, and Interrupted with a small square.
/// </summary>
public sealed class StreamingTests : IDisposable
{
    private static readonly ThreadId Id = new("t1");
    private static readonly ComposerState Busy = new(SendBlock.ThreadBusy, []);

    private readonly Harness _harness = new();

    public void Dispose() => _harness.Dispose();

    private static ThreadHeader Header(ThreadState state) =>
        new(Id, "Compare embedding models", new ThreadLocation(ThreadLocationKind.Scratchpad, "Scratchpad"), state, ThreadStateReason.None, CanPause: state == ThreadState.Working);

    private static ThreadDeltaBatch Batch(params ThreadDelta[] deltas) => new(deltas);

    private static ThreadDeltaBatch Reset(ThreadState state, params ThreadItem[] items) =>
        Batch(new ThreadReset(new ThreadSnapshot(Header(state), items, items.Length == 0 ? 0 : items[0].Seq, HasOlder: false, Busy)));

    private static TextBlock Paragraph(string text) => new(TextBlockKind.Paragraph, [new TextSpan(text)]);

    /// <summary>A thread whose provider card names its models as an adapter would (DQ-17).</summary>
    private ThreadViewModel Create()
    {
        _harness.Providers.Apply([new Saffron.Contracts.Providers.ProviderCard(
            new Saffron.Contracts.Providers.ProviderId("p"), "Anthropic", IsDefault: true, Saffron.Contracts.Providers.ProviderConnection.Connected,
            Saffron.Contracts.Common.SecretStoreProblem.None, new Saffron.Contracts.Providers.CredentialCard("k", "Claude token", string.Empty, IsStored: true),
            Runtime: null, Models: [], ModelFamily: "Claude")]);
        return new(_harness.Services, Id);
    }

    private static View Bound(TranscriptRow row)
    {
        View view = TranscriptRowTemplate.Instance.Create(TranscriptRowTemplate.Instance.KeyOf(row));
        view.BindingContext = row;
        return view;
    }

    private static IEnumerable<Element> Tree(View view) => ((IVisualTreeElement)view).GetVisualTreeDescendants().OfType<Element>();

    [Fact]
    public void A_reply_with_a_model_starts_with_the_model_line()
    {
        ThreadViewModel thread = Create();

        thread.Apply(Reset(ThreadState.Done, new UserMessageItem(1, "Compare three models"), new AgentMessageItem(2, [Paragraph("I'll start.")], IsStreaming: false, WasInterrupted: false, Model: "sonnet")));

        ModelLineRow line = thread.Rows[1].ShouldBeOfType<ModelLineRow>();
        (line.Family, line.Model).ShouldBe(("Claude", "· sonnet"));
        line.AccessibleName.ShouldBe("Claude, sonnet");
        thread.Rows[2].ShouldBeOfType<AgentBlockRow>();
    }

    [Fact]
    public void A_later_message_of_the_same_reply_has_no_model_line()
    {
        ThreadViewModel thread = Create();

        thread.Apply(Reset(ThreadState.Done, new AgentMessageItem(2, [Paragraph("More.")], IsStreaming: false, WasInterrupted: false)));

        thread.Rows.Rows.OfType<ModelLineRow>().ShouldBeEmpty();
    }

    [Fact]
    public void A_replaced_message_keeps_its_model_line_and_its_unchanged_blocks()
    {
        ThreadViewModel thread = Create();
        TextBlock kept = Paragraph("kept");
        thread.Apply(Reset(ThreadState.Done, new AgentMessageItem(2, [kept, Paragraph("old")], IsStreaming: false, WasInterrupted: false, Model: "sonnet")));
        TranscriptRow line = thread.Rows[0];
        TranscriptRow first = thread.Rows[1];

        thread.Apply(Batch(new ItemReplaced(new AgentMessageItem(2, [kept, Paragraph("new")], IsStreaming: false, WasInterrupted: false, Model: "sonnet"))));

        thread.Rows[0].ShouldBeSameAs(line);
        thread.Rows[1].ShouldBeSameAs(first);
    }

    [Fact]
    public void Before_the_first_text_the_header_says_thinking_then_working_once_text_arrives()
    {
        ThreadViewModel thread = Create();
        thread.Apply(Reset(ThreadState.Working, new UserMessageItem(1, "Compare three models")));

        (thread.HasActivity, thread.ActivityText).ShouldBe((true, "Thinking"));

        thread.Apply(Batch(new ItemsAppended([new AgentMessageItem(2, [], IsStreaming: true, WasInterrupted: false, Model: "sonnet")])));
        thread.ActivityText.ShouldBe("Thinking");

        thread.Apply(Batch(new BlockOpened(2, 0, TextBlockKind.Paragraph), new TailTextAppended(2, 0, "I'll")));
        thread.ActivityText.ShouldBe("Working");
    }

    [Fact]
    public void A_tool_call_counts_as_work()
    {
        ThreadViewModel thread = Create();

        thread.Apply(Reset(ThreadState.Working, new UserMessageItem(1, "Go"), new ToolCallItem(2, "Read", ToolKind.File, "a.txt", ToolCallStatus.Running, null)));

        thread.ActivityText.ShouldBe("Working");
    }

    [Theory]
    [InlineData(ThreadState.Done)]
    [InlineData(ThreadState.NeedsYou)]
    [InlineData(ThreadState.Failed)]
    public void Only_a_working_thread_shows_the_status(ThreadState state)
    {
        ThreadViewModel thread = Create();

        thread.Apply(Reset(state, new UserMessageItem(1, "Go")));

        thread.HasActivity.ShouldBeFalse();
    }

    [Fact]
    public void A_retry_starts_thinking_again()
    {
        ThreadViewModel thread = Create();

        thread.Apply(Reset(ThreadState.Working, new UserMessageItem(1, "Go"), new AgentMessageItem(2, [Paragraph("Partly.")], IsStreaming: false, WasInterrupted: true), new UserMessageItem(3, string.Empty, IsRetry: true)));

        thread.ActivityText.ShouldBe("Thinking");
    }

    private ThreadViewModel Streaming()
    {
        ThreadViewModel thread = Create();
        thread.Apply(Reset(ThreadState.Working, new UserMessageItem(1, "Compare three models")));
        thread.Apply(Batch(new ItemsAppended([new AgentMessageItem(2, [], IsStreaming: true, WasInterrupted: false)])));
        return thread;
    }

    [Fact]
    public void No_dots_show_before_the_first_text()
    {
        ThreadViewModel thread = Streaming();

        thread.Rows.Rows.OfType<WritingRow>().ShouldBeEmpty();
    }

    [Fact]
    public void The_dots_are_a_row_of_their_own_under_the_tail_block()
    {
        ThreadViewModel thread = Streaming();

        thread.Apply(Batch(new BlockOpened(2, 0, TextBlockKind.Paragraph), new TailTextAppended(2, 0, "I'll")));

        thread.Rows[^1].ShouldBeOfType<WritingRow>();
        thread.Rows[^2].ShouldBeOfType<AgentBlockRow>().BlockIndex.ShouldBe(0);
    }

    [Fact]
    public void A_block_closing_leaves_the_dots_where_they_are()
    {
        ThreadViewModel thread = Streaming();
        thread.Apply(Batch(new BlockOpened(2, 0, TextBlockKind.Paragraph), new TailTextAppended(2, 0, "I'll")));
        WritingRow dots = thread.Rows.Rows.OfType<WritingRow>().Single();

        thread.Apply(Batch(new BlockClosed(2, 0, Paragraph("I'll start."))));

        thread.Rows[^1].ShouldBeSameAs(dots);
    }

    [Fact]
    public void The_next_block_goes_above_the_dots()
    {
        ThreadViewModel thread = Streaming();
        thread.Apply(Batch(new BlockOpened(2, 0, TextBlockKind.Paragraph), new TailTextAppended(2, 0, "I'll"), new BlockClosed(2, 0, Paragraph("I'll start."))));
        WritingRow dots = thread.Rows.Rows.OfType<WritingRow>().Single();

        thread.Apply(Batch(new BlockOpened(2, 1, TextBlockKind.ListItem)));

        thread.Rows[^2].ShouldBeOfType<AgentBlockRow>().BlockIndex.ShouldBe(1);
        thread.Rows[^1].ShouldBeSameAs(dots);
    }

    [Fact]
    public void The_dots_go_when_the_message_closes()
    {
        ThreadViewModel thread = Streaming();
        thread.Apply(Batch(new BlockOpened(2, 0, TextBlockKind.Paragraph), new TailTextAppended(2, 0, "I'll"), new BlockClosed(2, 0, Paragraph("I'll start."))));

        thread.Apply(Batch(new MessageClosed(2, WasInterrupted: true)));

        thread.Rows.Rows.OfType<WritingRow>().ShouldBeEmpty();
        thread.Rows[^1].ShouldBeOfType<InterruptedRow>();
        thread.Rows[^2].ShouldBeOfType<AgentBlockRow>();
    }

    [Fact]
    public void The_dots_go_when_the_final_text_replaces_the_message()
    {
        ThreadViewModel thread = Streaming();
        thread.Apply(Batch(new BlockOpened(2, 0, TextBlockKind.Paragraph), new TailTextAppended(2, 0, "I'll")));

        thread.Apply(Batch(new ItemReplaced(new AgentMessageItem(2, [Paragraph("Final.")], IsStreaming: false, WasInterrupted: false))));

        thread.Rows.Rows.OfType<WritingRow>().ShouldBeEmpty();
    }

    /// <summary>Feature 0041, S-1: a reply that can no longer be cut into blocks becomes one plain paragraph and goes on streaming.</summary>
    [Fact]
    public void A_reply_replaced_while_it_streams_goes_on_and_can_be_interrupted()
    {
        ThreadViewModel thread = Streaming();
        thread.Apply(Batch(new BlockOpened(2, 0, TextBlockKind.Paragraph), new TailTextAppended(2, 0, "One."), new BlockClosed(2, 0, Paragraph("One.")), new BlockOpened(2, 1, TextBlockKind.Code)));

        TextBlock open = new(TextBlockKind.Paragraph, [new TextSpan("One.\n\nTw")], IsClosed: false);
        thread.Apply(Batch(new ItemReplaced(new AgentMessageItem(2, [open], IsStreaming: true, WasInterrupted: false)), new TailTextAppended(2, 0, "o")));

        AgentBlockRow row = thread.Rows.Rows.OfType<AgentBlockRow>().ShouldHaveSingleItem();
        row.TailText.ShouldBe("One.\n\nTwo");
        thread.Rows[^1].ShouldBeOfType<WritingRow>();

        thread.Apply(Batch(new ItemReplaced(new AgentMessageItem(2, [Paragraph("One."), Paragraph("Two")], IsStreaming: false, WasInterrupted: true))));

        thread.Rows.Rows.OfType<WritingRow>().ShouldBeEmpty();
        thread.Rows.Rows.OfType<AgentBlockRow>().Count().ShouldBe(2);
        thread.Rows[^1].ShouldBeOfType<InterruptedRow>();
    }

    /// <summary>Every message after a tool call has no model line, so it has no row until its first block opens.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_message_with_no_row_yet_shows_the_text_it_completes_with(bool interrupted)
    {
        ThreadViewModel thread = Streaming();

        thread.Apply(Batch(
            new ItemsAppended([new ToolCallItem(3, "Read", ToolKind.File, "a.txt", ToolCallStatus.Running, null)]),
            new ItemReplaced(new AgentMessageItem(2, [Paragraph("All"), Paragraph("of it")], IsStreaming: false, interrupted))));

        thread.Rows.Rows.Select(row => row.GetType()).ShouldBe(
            [typeof(UserMessageRow), typeof(AgentBlockRow), typeof(AgentBlockRow), .. interrupted ? [typeof(InterruptedRow)] : Type.EmptyTypes, typeof(ToolCallRow)]);
    }

    [Fact]
    public void A_message_with_no_row_yet_that_is_replaced_while_it_streams_goes_on()
    {
        ThreadViewModel thread = Streaming();
        TextBlock open = new(TextBlockKind.Paragraph, [new TextSpan("Hel")], IsClosed: false);

        thread.Apply(Batch(new ItemReplaced(new AgentMessageItem(2, [open], IsStreaming: true, WasInterrupted: false))));
        thread.Apply(Batch(new TailTextAppended(2, 0, "lo")));

        thread.Rows.Rows.OfType<AgentBlockRow>().ShouldHaveSingleItem().TailText.ShouldBe("Hello");
        thread.Rows[^1].ShouldBeOfType<WritingRow>();

        thread.Apply(Batch(new ItemReplaced(new AgentMessageItem(2, [Paragraph("Hello")], IsStreaming: false, WasInterrupted: false))));

        thread.Rows.Rows.Select(row => row.GetType()).ShouldBe([typeof(UserMessageRow), typeof(AgentBlockRow)]);
    }

    [Fact]
    public void A_message_of_a_page_that_is_not_loaded_is_not_shown_when_it_is_replaced()
    {
        ThreadViewModel thread = Create();
        thread.Apply(Batch(new ThreadReset(new ThreadSnapshot(Header(ThreadState.Done), [new UserMessageItem(10, "Go")], 10, HasOlder: true, Busy))));

        thread.Apply(Batch(new ItemReplaced(new AgentMessageItem(4, [Paragraph("Old")], IsStreaming: false, WasInterrupted: false))));

        thread.Rows.Rows.ShouldHaveSingleItem().ShouldBeOfType<UserMessageRow>();
    }

    [Fact]
    public void A_block_that_closes_as_another_kind_takes_its_rows_place_and_the_dots_follow_its_gap()
    {
        ThreadViewModel thread = Streaming();
        thread.Apply(Batch(new BlockOpened(2, 0, TextBlockKind.ListItem), new TailTextAppended(2, 0, "- ")));
        List<string> changes = [];
        thread.Rows.Inserted += (_, _) => changes.Add("inserted");
        thread.Rows.Removed += (_, _) => changes.Add("removed");
        thread.Rows.Replaced += index => changes.Add("replaced " + index);

        thread.Apply(Batch(new BlockClosed(2, 0, Paragraph("- "))));

        changes.ShouldBe(["replaced 1"]);
        thread.Rows[1].ShouldBeOfType<AgentBlockRow>().Kind.ShouldBe(TextBlockKind.Paragraph);
        thread.Rows[2].ShouldBeOfType<WritingRow>().GapAbove.ShouldBe(TranscriptRowTemplate.GapUnder(TextBlockKind.Paragraph));
    }

    [Fact]
    public void The_dots_sit_twelve_pixels_under_the_text_of_the_block_above()
    {
        WritingRow dots = new(2) { GapAbove = Metrics.Transcript.ListItemGap };

        View view = Bound(dots);

        view.TranslationY.ShouldBe(Metrics.Streaming.DotsTop - Metrics.Transcript.ListItemGap);
    }

    [Fact]
    public void The_dots_row_draws_three_pulsing_dots_named_writing()
    {
        View view = Bound(new WritingRow(2));
        View dots = Tree(view).OfType<View>().Single(element => DesignId.GetId(element) == TranscriptRowTemplate.WritingDotsId);

        dots.IsVisible.ShouldBeTrue();
        Tree(dots).OfType<BoxView>().Count().ShouldBe(3);
        Tree(dots).OfType<BoxView>().ShouldAllBe(dot => dot.WidthRequest == 6 && dot.HeightRequest == 6);
        SemanticProperties.GetDescription(dots).ShouldBe("Writing");
    }

    [Fact]
    public void A_block_row_never_draws_dots_so_closing_it_cannot_change_its_height()
    {
        View view = Bound(new AgentBlockRow(2, 0, TextBlockKind.Paragraph));

        Tree(view).OfType<View>().ShouldNotContain(element => DesignId.GetId(element) == TranscriptRowTemplate.WritingDotsId);
    }

    [Fact]
    public void Interrupted_is_a_twelve_pixel_line_after_a_small_square()
    {
        View view = Bound(new InterruptedRow(2));

        Tree(view).OfType<Label>().Single().Text.ShouldBe("Interrupted");
        Microsoft.Maui.Controls.Shapes.Path square = Tree(view).OfType<Microsoft.Maui.Controls.Shapes.Path>().Single();
        (square.WidthRequest, square.HeightRequest).ShouldBe((11d, 11d));
    }
}
