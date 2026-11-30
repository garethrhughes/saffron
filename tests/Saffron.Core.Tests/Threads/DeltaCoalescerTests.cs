using Saffron.Contracts.Threads;
using Saffron.Core.Threads;
using Saffron.Engine.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Core.Tests.Threads;

/// <summary>AC-23: at most 30 batches a second, at most one tail-text delta for a message in a batch, and all the text.</summary>
public sealed class DeltaCoalescerTests
{
    private const long Seq = 4;

    private readonly ManualTimeProvider _time = new();

    [Fact]
    public void A_thousand_deltas_in_one_second_give_at_most_thirty_batches_in_order_with_all_the_text()
    {
        DeltaCoalescer coalescer = new(_time);
        List<ThreadDeltaBatch> batches = [];
        string[] paragraphs = [.. Enumerable.Range(0, 10).Select(index => $"Paragraph {index} " + new string((char)('a' + index), 96))];
        string sent = string.Join("\n\n", paragraphs);
        List<ThreadDelta> deltas = AsDeltas(paragraphs);
        int perMillisecond = (deltas.Count / 1000) + 1;

        // One second of the clock, a millisecond at a time: what the provider sent in that millisecond, then a look.
        for (int millisecond = 0, next = 0; millisecond < 1000; millisecond++)
        {
            for (int count = 0; count < perMillisecond && next < deltas.Count; count++, next++)
            {
                coalescer.Post(deltas[next]);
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

        deltas.Count.ShouldBeGreaterThan(1000);
        withinTheSecond.ShouldBeInRange(10, DeltaCoalescer.BatchesPerSecond);
        batches.ShouldAllBe(batch => batch.Deltas.OfType<TailTextAppended>().Count() <= 1);
        Shown(batches).ShouldBe(sent);
    }

    [Fact]
    public void Only_the_newest_approval_card_of_a_batch_is_kept()
    {
        DeltaCoalescer coalescer = new(_time);
        ApprovalCard first = new(5, 4, "Bash", ToolKind.Command, "ls", null, "Every command asks first in this thread.", ApprovalOfferKind.Prefix, "ls", 1);
        coalescer.Post(new ApprovalChanged(first));
        coalescer.Post(new ApprovalChanged(null));

        coalescer.TryTake(out ThreadDeltaBatch? batch, out _).ShouldBeTrue();
        batch!.Deltas.ShouldBe([new ApprovalChanged(null)]);
    }

    [Fact]
    public void Nothing_is_taken_before_the_rate_allows_and_the_coalescer_says_when_it_will()
    {
        DeltaCoalescer coalescer = new(_time);
        coalescer.Post(new BlockOpened(Seq, 0, TextBlockKind.Paragraph));
        coalescer.TryTake(out _, out _).ShouldBeTrue();
        coalescer.Post(new TailTextAppended(Seq, 0, "a"));

        coalescer.TryTake(out ThreadDeltaBatch? early, out long readyAt).ShouldBeFalse();
        early.ShouldBeNull();
        _time.Advance(_time.GetElapsedTime(_time.GetTimestamp(), readyAt) - TimeSpan.FromTicks(1));
        coalescer.TryTake(out _, out _).ShouldBeFalse();
        _time.Advance(TimeSpan.FromTicks(1));

        coalescer.TryTake(out ThreadDeltaBatch? onTime, out _).ShouldBeTrue();
        onTime!.Deltas.ShouldBe([new TailTextAppended(Seq, 0, "a")]);
    }

    [Fact]
    public void A_batch_sent_outside_the_coalescer_counts_against_the_rate()
    {
        DeltaCoalescer coalescer = new(_time);
        coalescer.MarkSent();
        coalescer.Post(new MessageClosed(Seq, WasInterrupted: false));

        coalescer.TryTake(out _, out _).ShouldBeFalse();
        _time.Advance(TimeSpan.FromMilliseconds(34));
        coalescer.TryTake(out _, out _).ShouldBeTrue();
    }

    [Fact]
    public void Text_for_a_block_that_closes_in_the_same_batch_is_left_to_the_closed_block()
    {
        DeltaCoalescer coalescer = new(_time);
        TextBlock closed = new(TextBlockKind.Paragraph, [new TextSpan("whole")]);

        coalescer.Post(new TailTextAppended(Seq, 0, "who"));
        coalescer.Post(new TailTextAppended(Seq, 0, "le"));
        coalescer.Post(new BlockClosed(Seq, 0, closed));
        coalescer.Post(new BlockOpened(Seq, 1, TextBlockKind.Paragraph));
        coalescer.Post(new TailTextAppended(Seq, 1, "ne"));
        coalescer.Post(new TailTextAppended(Seq, 1, "xt"));
        coalescer.TryTake(out ThreadDeltaBatch? batch, out _).ShouldBeTrue();

        batch!.Deltas.ShouldBe([new BlockClosed(Seq, 0, closed), new BlockOpened(Seq, 1, TextBlockKind.Paragraph), new TailTextAppended(Seq, 1, "next")]);
    }

    [Fact]
    public void Only_the_newest_header_and_composer_of_a_batch_are_kept()
    {
        DeltaCoalescer coalescer = new(_time);
        ThreadHeader working = new(new ThreadId("t"), "T", new ThreadLocation(ThreadLocationKind.Scratchpad, "Scratchpad"), ThreadState.Working, ThreadStateReason.None, CanPause: true);
        ThreadHeader done = working with { State = ThreadState.Done, CanPause = false };
        ComposerState busy = new(SendBlock.ThreadBusy, []);
        ComposerState free = new(SendBlock.None, []);

        coalescer.Post(new HeaderChanged(working));
        coalescer.Post(new ComposerChanged(busy));
        coalescer.Post(new HeaderChanged(done));
        coalescer.Post(new ComposerChanged(free));
        coalescer.TryTake(out ThreadDeltaBatch? batch, out _).ShouldBeTrue();

        batch!.Deltas.ShouldBe([new HeaderChanged(done), new ComposerChanged(free)]);
    }

    /// <summary>What a message's stream looks like to the coalescer: each paragraph opens, arrives a few characters at a time, and closes.</summary>
    private static List<ThreadDelta> AsDeltas(string[] paragraphs)
    {
        List<ThreadDelta> deltas = [];
        for (int index = 0; index < paragraphs.Length; index++)
        {
            deltas.Add(new BlockOpened(Seq, index, TextBlockKind.Paragraph));
            foreach (char[] piece in paragraphs[index].Chunk(1))
            {
                deltas.Add(new TailTextAppended(Seq, index, new string(piece)));
            }

            deltas.Add(new BlockClosed(Seq, index, new TextBlock(TextBlockKind.Paragraph, [new TextSpan(paragraphs[index])])));
        }

        return deltas;
    }

    /// <summary>The message as a view model would show it after applying every batch: closed blocks by their spans, the tail by its text.</summary>
    private static string Shown(List<ThreadDeltaBatch> batches)
    {
        List<string> blocks = [];
        foreach (ThreadDelta delta in batches.SelectMany(batch => batch.Deltas))
        {
            switch (delta)
            {
                case BlockOpened opened:
                    opened.BlockIndex.ShouldBe(blocks.Count);
                    blocks.Add(string.Empty);
                    break;
                case TailTextAppended text:
                    blocks[text.BlockIndex] += text.Text;
                    break;
                case BlockClosed closed:
                    closed.Block.Spans[0].Text.ShouldStartWith(blocks[closed.BlockIndex]);
                    blocks[closed.BlockIndex] = closed.Block.Spans[0].Text;
                    break;
                default:
                    break;
            }
        }

        return string.Join("\n\n", blocks);
    }
}
