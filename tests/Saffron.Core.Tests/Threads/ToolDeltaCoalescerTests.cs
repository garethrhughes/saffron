using Saffron.Contracts.Threads;
using Saffron.Core.Threads;
using Saffron.Engine.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Core.Tests.Threads;

/// <summary>AC-22: while tool calls start and finish, still at most 30 batches a second; two replacements of one row in a batch arrive as one (feature 0002, section 4.5).</summary>
public sealed class ToolDeltaCoalescerTests
{
    private readonly ManualTimeProvider _time = new();

    [Fact]
    public void Tool_calls_starting_and_finishing_for_a_second_give_at_most_thirty_batches_and_every_final_status()
    {
        DeltaCoalescer coalescer = new(_time);
        List<ThreadDeltaBatch> batches = [];

        // Two hundred calls in one second, each appended and then replaced twice (running, then its outcome).
        for (int millisecond = 0; millisecond < 1000; millisecond++)
        {
            if (millisecond % 5 == 0)
            {
                long seq = 10 + millisecond;
                coalescer.Post(new ItemsAppended([Call(seq, ToolCallStatus.Running)]));
                coalescer.Post(new ItemReplaced(Call(seq, ToolCallStatus.Running)));
                coalescer.Post(new ItemReplaced(Call(seq, ToolCallStatus.Succeeded)));
            }

            if (coalescer.TryTake(out ThreadDeltaBatch? batch, out _))
            {
                batches.Add(batch!);
            }

            _time.Advance(TimeSpan.FromMilliseconds(1));
        }

        int withinTheSecond = batches.Count;
        _time.Advance(TimeSpan.FromSeconds(1));
        if (coalescer.TryTake(out ThreadDeltaBatch? last, out _))
        {
            batches.Add(last!);
        }

        withinTheSecond.ShouldBeInRange(10, DeltaCoalescer.BatchesPerSecond);
        Dictionary<long, ToolCallItem> shown = Apply(batches);
        shown.Count.ShouldBe(200);
        shown.Values.ShouldAllBe(item => item.Status == ToolCallStatus.Succeeded);
    }

    [Fact]
    public void Two_replacements_of_one_row_in_a_batch_arrive_as_the_last()
    {
        DeltaCoalescer coalescer = new(_time);
        coalescer.MarkSent();
        coalescer.Post(new ItemReplaced(Call(5, ToolCallStatus.Running)));
        coalescer.Post(new ItemReplaced(Call(6, ToolCallStatus.Running)));
        coalescer.Post(new ItemReplaced(Call(5, ToolCallStatus.Denied)));
        _time.Advance(TimeSpan.FromSeconds(1));

        coalescer.TryTake(out ThreadDeltaBatch? batch, out _).ShouldBeTrue();

        batch!.Deltas.ShouldBe([new ItemReplaced(Call(6, ToolCallStatus.Running)), new ItemReplaced(Call(5, ToolCallStatus.Denied))]);
    }

    [Fact]
    public void A_replacement_of_a_row_appended_in_the_same_batch_changes_the_appended_row()
    {
        DeltaCoalescer coalescer = new(_time);
        coalescer.MarkSent();
        coalescer.Post(new ItemsAppended([Call(5, ToolCallStatus.Running), Call(6, ToolCallStatus.Running)]));
        coalescer.Post(new ItemReplaced(Call(5, ToolCallStatus.Succeeded)));
        _time.Advance(TimeSpan.FromSeconds(1));

        coalescer.TryTake(out ThreadDeltaBatch? batch, out _).ShouldBeTrue();

        batch!.Deltas.ShouldBe([new ItemsAppended([Call(5, ToolCallStatus.Succeeded), Call(6, ToolCallStatus.Running)])], new DeltaComparer());
    }

    [Fact]
    public void A_replacement_of_a_streaming_message_with_its_blocks_still_pending_is_kept_after_them()
    {
        DeltaCoalescer coalescer = new(_time);
        coalescer.MarkSent();
        AgentMessageItem streaming = new(5, [], IsStreaming: true, WasInterrupted: false);
        AgentMessageItem final = new(5, [new TextBlock(TextBlockKind.Paragraph, [new TextSpan("Final")])], IsStreaming: false, WasInterrupted: false);
        coalescer.Post(new ItemsAppended([streaming]));
        coalescer.Post(new BlockOpened(5, 0, TextBlockKind.Paragraph));
        coalescer.Post(new ItemReplaced(final));
        _time.Advance(TimeSpan.FromSeconds(1));

        coalescer.TryTake(out ThreadDeltaBatch? batch, out _).ShouldBeTrue();

        batch!.Deltas[^1].ShouldBe(new ItemReplaced(final));
        batch.Deltas.Count.ShouldBe(3);
    }

    /// <summary>Feature 0041, S-1: a reply that can no longer be split is replaced by its text and goes on, all in one batch.</summary>
    [Fact]
    public void Text_after_a_replacement_stays_after_it_and_the_replacement_stays_before_the_next()
    {
        DeltaCoalescer coalescer = new(_time);
        coalescer.MarkSent();
        AgentMessageItem streaming = new(5, [new TextBlock(TextBlockKind.Paragraph, [new TextSpan("ab")], IsClosed: false)], IsStreaming: true, WasInterrupted: false);
        AgentMessageItem final = new(5, [new TextBlock(TextBlockKind.Paragraph, [new TextSpan("abcd")])], IsStreaming: false, WasInterrupted: false);
        coalescer.Post(new TailTextAppended(5, 0, "a"));
        coalescer.Post(new ItemReplaced(streaming));
        coalescer.Post(new TailTextAppended(5, 0, "c"));
        coalescer.Post(new TailTextAppended(5, 0, "d"));
        coalescer.Post(new ItemReplaced(final));
        _time.Advance(TimeSpan.FromSeconds(1));

        coalescer.TryTake(out ThreadDeltaBatch? batch, out _).ShouldBeTrue();

        batch!.Deltas.ShouldBe([new TailTextAppended(5, 0, "a"), new ItemReplaced(streaming), new TailTextAppended(5, 0, "cd"), new ItemReplaced(final)]);
    }

    [Fact]
    public void Only_the_last_failure_card_change_in_a_batch_is_sent()
    {
        DeltaCoalescer coalescer = new(_time);
        coalescer.MarkSent();
        coalescer.Post(new FailureChanged(new FailureCard(RunErrorKind.ProcessExited, CanRetry: true, RetryAfter: null, 2)));
        coalescer.Post(new FailureChanged(null));
        _time.Advance(TimeSpan.FromSeconds(1));

        coalescer.TryTake(out ThreadDeltaBatch? batch, out _).ShouldBeTrue();

        batch!.Deltas.ShouldBe([new FailureChanged(null)]);
    }

    private static ToolCallItem Call(long seq, ToolCallStatus status) => new(seq, "Write", ToolKind.File, "notes.md", status, Tail: null);

    private static Dictionary<long, ToolCallItem> Apply(List<ThreadDeltaBatch> batches)
    {
        Dictionary<long, ToolCallItem> shown = [];
        foreach (ThreadDelta delta in batches.SelectMany(batch => batch.Deltas))
        {
            switch (delta)
            {
                case ItemsAppended appended:
                    foreach (ToolCallItem item in appended.Items.Cast<ToolCallItem>())
                    {
                        shown.Add(item.Seq, item);
                    }

                    break;
                case ItemReplaced { Item: ToolCallItem item }:
                    shown.ContainsKey(item.Seq).ShouldBeTrue();
                    shown[item.Seq] = item;
                    break;
                default:
                    break;
            }
        }

        return shown;
    }

    /// <summary>Records compare their lists by reference; this compares the items in an ItemsAppended.</summary>
    private sealed class DeltaComparer : IEqualityComparer<ThreadDelta>
    {
        public bool Equals(ThreadDelta? x, ThreadDelta? y) => (x, y) switch
        {
            (ItemsAppended left, ItemsAppended right) => left.Items.SequenceEqual(right.Items),
            _ => object.Equals(x, y),
        };

        public int GetHashCode(ThreadDelta obj) => 0;
    }
}
