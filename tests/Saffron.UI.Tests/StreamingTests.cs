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

    [Fact]
    public void The_tail_block_draws_three_dots_under_it_until_it_closes()
    {
        AgentBlockRow tail = new(2, 0, TextBlockKind.Paragraph);
        View view = Bound(tail);
        View dots = Tree(view).OfType<View>().Single(element => DesignId.GetId(element) == TranscriptRowTemplate.WritingDotsId);

        dots.IsVisible.ShouldBeTrue();
        Tree(dots).OfType<BoxView>().Count().ShouldBe(3);
        Tree(dots).OfType<BoxView>().ShouldAllBe(dot => dot.WidthRequest == 6 && dot.HeightRequest == 6);
        SemanticProperties.GetDescription(dots).ShouldBe("Writing");

        tail.Close(Paragraph("Done."));

        dots.IsVisible.ShouldBeFalse();
    }

    [Fact]
    public void A_closed_block_draws_no_dots()
    {
        View view = Bound(new AgentBlockRow(2, 0, Paragraph("Done.")));

        Tree(view).OfType<View>().Single(element => DesignId.GetId(element) == TranscriptRowTemplate.WritingDotsId).IsVisible.ShouldBeFalse();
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
