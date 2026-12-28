using Saffron.Contracts.Fakes;
using Saffron.Contracts.Threads;
using Saffron.UI.Tests.Support;
using Saffron.UI.Threads;
using Shouldly;
using Xunit;

namespace Saffron.UI.Tests;

public sealed class ThreadViewModelTests : IDisposable
{
    private static readonly ThreadId Id = new("t1");
    private static readonly ThreadLocation Scratchpad = new(ThreadLocationKind.Scratchpad, "Scratchpad");
    private static readonly ComposerState Free = new(SendBlock.None, []);

    private readonly Harness _harness = new();

    public void Dispose() => _harness.Dispose();

    private static ThreadHeader Header(ThreadState state = ThreadState.Working, bool canPause = true) =>
        new(Id, "Compare embedding models", Scratchpad, state, ThreadStateReason.None, canPause);

    private static TextBlock Paragraph(string text) => new(TextBlockKind.Paragraph, [new TextSpan(text)]);

    private static ThreadDeltaBatch Batch(params ThreadDelta[] deltas) => new(deltas);

    private static ThreadDeltaBatch Reset(params ThreadItem[] items) =>
        Batch(new ThreadReset(new ThreadSnapshot(Header(), items, items.Length == 0 ? 0 : items[0].Seq, HasOlder: false, Free)));

    private ThreadViewModel Create() => new(_harness.Services, Id);

    private ThreadViewModel Streaming(out AgentBlockRow tail)
    {
        ThreadViewModel thread = _harness.Ui.Run(() => Create());
        _harness.Ui.Post(() => thread.Apply(Reset(new UserMessageItem(1, "hello"))));
        _harness.Ui.Post(() => thread.Apply(Batch(new ItemsAppended([new AgentMessageItem(2, [], IsStreaming: true, WasInterrupted: false)]), new BlockOpened(2, 0, TextBlockKind.Paragraph))));
        tail = _harness.Ui.Run(() => (AgentBlockRow)thread.Rows[1]);
        return thread;
    }

    [Fact]
    public void A_reset_shows_the_header_and_one_row_per_user_message_block_and_error()
    {
        ThreadViewModel thread = _harness.Ui.Run(() => Create());

        _harness.Ui.Post(() => thread.Apply(Reset(
            new UserMessageItem(1, "hello"),
            new AgentMessageItem(2, [Paragraph("one"), Paragraph("two")], IsStreaming: false, WasInterrupted: false),
            new RunErrorItem(3, RunErrorKind.TimedOut, Retryable: true, RetryAfter: null))));

        _harness.Ui.Run(() => thread.Title).ShouldBe("Compare embedding models");
        _harness.Ui.Run(() => thread.LocationLabel).ShouldBe("Scratchpad");
        _harness.Ui.Run(() => thread.CanPause).ShouldBeTrue();
        _harness.Ui.Run(() => thread.Rows.Rows.Select(row => row.GetType()).ToList()).ShouldBe([typeof(UserMessageRow), typeof(AgentBlockRow), typeof(AgentBlockRow), typeof(RunErrorRow)]);
        _harness.Ui.Run(() => ((RunErrorRow)thread.Rows[3]).Sentence).ShouldBe("The run stopped responding.");
    }

    [Fact]
    public void Streamed_text_lands_on_the_tail_block_in_the_order_it_arrived()
    {
        ThreadViewModel thread = Streaming(out AgentBlockRow tail);

        _harness.Ui.Post(() => thread.Apply(Batch(new TailTextAppended(2, 0, "Both "))));
        _harness.Ui.Post(() => thread.Apply(Batch(new TailTextAppended(2, 0, "findings "))));
        _harness.Ui.Post(() => thread.Apply(Batch(new TailTextAppended(2, 0, "stand."))));

        _harness.Ui.Run(() => tail.TailText).ShouldBe("Both findings stand.");
        _harness.Ui.Run(() => tail.IsClosed).ShouldBeFalse();
    }

    [Fact]
    public void Deltas_in_one_batch_are_applied_in_order()
    {
        ThreadViewModel thread = Streaming(out AgentBlockRow first);
        TextBlock closed = Paragraph("First.");

        _harness.Ui.Post(() => thread.Apply(Batch(new TailTextAppended(2, 0, "First."), new BlockClosed(2, 0, closed), new BlockOpened(2, 1, TextBlockKind.Paragraph), new TailTextAppended(2, 1, "Second"))));

        _harness.Ui.Run(() => first.Block).ShouldBeSameAs(closed);
        _harness.Ui.Run(() => ((AgentBlockRow)thread.Rows[2]).TailText).ShouldBe("Second");
    }

    /// <summary>Feature 0041: a paragraph can close as a table. Its row's view is made for one kind, so it gets a new row.</summary>
    [Fact]
    public void A_block_that_closes_as_another_kind_gets_a_row_of_that_kind_in_its_place()
    {
        ThreadViewModel thread = Streaming(out AgentBlockRow first);
        TextBlock table = new(TextBlockKind.Table, [new TextSpan("| a |\n|---|")]) { Table = new TextTable([ColumnAlignment.None], [new TableCell([new TextSpan("a")])], []) };
        int rows = _harness.Ui.Run(() => thread.Rows.Count);

        _harness.Ui.Post(() => thread.Apply(Batch(new BlockClosed(2, 0, table), new BlockOpened(2, 1, TextBlockKind.Paragraph))));

        AgentBlockRow row = _harness.Ui.Run(() => thread.Rows[1]).ShouldBeOfType<AgentBlockRow>();
        row.ShouldNotBeSameAs(first);
        (row.Kind, row.BlockIndex, row.Block).ShouldBe((TextBlockKind.Table, 0, table));
        _harness.Ui.Run(() => thread.Rows.Count).ShouldBe(rows + 1, "only the second block's row is added");
        _harness.Ui.Post(() => thread.Apply(Batch(new BlockClosed(2, 0, Paragraph("a second close")))));
        _harness.Ui.Run(() => thread.Rows[1]).ShouldBeSameAs(row);
    }

    /// <summary>Feature 0041: a quote of two blocks is one quote, as it streams and when the thread is opened again.</summary>
    [Fact]
    public void A_row_knows_what_the_next_block_of_its_message_shares_with_it()
    {
        TextBlock outer = Paragraph("a") with { Within = [TextContainer.Quote] };
        TextBlock inner = Paragraph("b") with { Within = [TextContainer.Quote, TextContainer.ListItem] };
        TextBlock after = Paragraph("c") with { Within = [TextContainer.ListItem] };
        ThreadViewModel thread = Streaming(out _);

        _harness.Ui.Post(() => thread.Apply(Batch(new BlockClosed(2, 0, outer), new BlockOpened(2, 1, TextBlockKind.Paragraph))));
        Joins().ShouldBe([0, 0], "the next block isn't known yet");
        _harness.Ui.Post(() => thread.Apply(Batch(new BlockClosed(2, 1, inner), new BlockOpened(2, 2, TextBlockKind.Paragraph), new BlockClosed(2, 2, after), new MessageClosed(2, WasInterrupted: false))));
        Joins().ShouldBe([1, 0, 0]);

        ThreadViewModel opened = _harness.Ui.Run(() => Create());
        _harness.Ui.Post(() => opened.Apply(Reset(new AgentMessageItem(2, [outer, inner, inner, after], IsStreaming: false, WasInterrupted: false))));
        _harness.Ui.Run(() => opened.Rows.Rows.OfType<AgentBlockRow>().Select(row => row.JoinsNext).ToArray()).ShouldBe([1, 2, 0, 0]);

        int[] Joins() => _harness.Ui.Run(() => thread.Rows.Rows.OfType<AgentBlockRow>().Select(row => row.JoinsNext).ToArray());
    }

    /// <summary>A message shown again (its answer rebuilt) keeps the rows that are the same, and they learn what the new ones share with them.</summary>
    [Fact]
    public void A_row_kept_as_its_message_is_replaced_learns_what_the_next_shares()
    {
        TextBlock quote = Paragraph("a") with { Within = [TextContainer.Quote] };
        ThreadViewModel thread = _harness.Ui.Run(() => Create());
        _harness.Ui.Post(() => thread.Apply(Reset(new AgentMessageItem(2, [quote, Paragraph("b")], IsStreaming: false, WasInterrupted: false))));
        AgentBlockRow first = _harness.Ui.Run(() => thread.Rows.Rows.OfType<AgentBlockRow>().First());
        first.JoinsNext.ShouldBe(0);

        _harness.Ui.Post(() => thread.Apply(Batch(new ItemReplaced(new AgentMessageItem(2, [quote, quote with { Spans = [new TextSpan("c")] }], IsStreaming: false, WasInterrupted: false)))));

        _harness.Ui.Run(() => thread.Rows.Rows.OfType<AgentBlockRow>().First()).ShouldBeSameAs(first);
        first.JoinsNext.ShouldBe(1);
    }

    /// <summary>Feature 0041: what comes after a list keeps the ordinary gap from it, the same while it streams, closed, and when the thread is opened again.</summary>
    [Fact]
    public void The_block_after_a_list_knows_that_the_list_ended()
    {
        const TextContainer Item = TextContainer.ListItem;
        const TextContainer Quote = TextContainer.Quote;
        TextBlock[] blocks =
        [
            Block(TextBlockKind.ListItem, Item),
            Block(TextBlockKind.ListItem, Item),
            Block(TextBlockKind.Paragraph, Item),
            Block(TextBlockKind.ListItem, Item, Item),
            Block(TextBlockKind.Paragraph, Item),
            Block(TextBlockKind.ListItem, Item),
            Block(TextBlockKind.Paragraph),
            Block(TextBlockKind.ListItem, Quote, Item),
            Block(TextBlockKind.Paragraph, Quote),
        ];
        bool[] ends = [false, false, false, false, false, false, true, false, true];
        ThreadViewModel thread = Streaming(out _);
        _harness.Ui.Post(() => thread.Apply(Batch(new MessageClosed(2, WasInterrupted: false), new ItemsAppended([new AgentMessageItem(3, [], IsStreaming: true, WasInterrupted: false)]))));

        for (int index = 0; index < blocks.Length; index++)
        {
            int at = index;
            _harness.Ui.Post(() => thread.Apply(Batch(new BlockOpened(3, at, blocks[at].Kind))));
            Ends(thread, 3)[at].ShouldBe(at > 0 && blocks[at - 1].Kind == TextBlockKind.ListItem && blocks[at].Kind != TextBlockKind.ListItem, "an open block isn't known to be in the item");
            _harness.Ui.Post(() => thread.Apply(Batch(new BlockClosed(3, at, blocks[at]))));
        }

        Ends(thread, 3).ShouldBe(ends);
        ThreadViewModel opened = _harness.Ui.Run(() => Create());
        _harness.Ui.Post(() => opened.Apply(Reset(new AgentMessageItem(2, blocks, IsStreaming: false, WasInterrupted: false))));
        Ends(opened, 2).ShouldBe(ends);

        static TextBlock Block(TextBlockKind kind, params TextContainer[] within) => new(kind, [new TextSpan("x")], Marker: "•") { Within = within };

        bool[] Ends(ThreadViewModel of, long seq) => _harness.Ui.Run(() => of.Rows.Rows.OfType<AgentBlockRow>().Where(row => row.Seq == seq).Select(row => row.EndsList).ToArray());
    }

    /// <summary>What followed the list was read as a paragraph until its second line made it a table: the row that takes its place keeps the gap.</summary>
    [Fact]
    public void A_table_that_began_as_a_paragraph_keeps_the_gap_from_the_list_before_it()
    {
        ThreadViewModel thread = Streaming(out _);
        TextBlock item = new(TextBlockKind.ListItem, [new TextSpan("x")], Marker: "\u2022") { Within = [TextContainer.ListItem] };
        _harness.Ui.Post(() => thread.Apply(Batch(new BlockOpened(2, 1, TextBlockKind.ListItem), new BlockClosed(2, 1, item), new BlockOpened(2, 2, TextBlockKind.Paragraph))));

        _harness.Ui.Post(() => thread.Apply(Batch(new BlockClosed(2, 2, new TextBlock(TextBlockKind.Table, [new TextSpan("| a |")])))));

        AgentBlockRow table = _harness.Ui.Run(() => thread.Rows.Rows.OfType<AgentBlockRow>().Last());
        (table.Kind, table.EndsList).ShouldBe((TextBlockKind.Table, true));
    }

    [Fact]
    public void A_reply_after_one_that_ended_in_a_list_is_not_what_ended_it()
    {
        ThreadViewModel thread = Streaming(out _);
        TextBlock item = new(TextBlockKind.ListItem, [new TextSpan("x")], Marker: "\u2022") { Within = [TextContainer.ListItem] };
        TextBlock words = new(TextBlockKind.Paragraph, [new TextSpan("y")]);
        _harness.Ui.Post(() => thread.Apply(Batch(new BlockOpened(2, 1, TextBlockKind.ListItem), new BlockClosed(2, 1, item), new MessageClosed(2, WasInterrupted: false))));

        _harness.Ui.Post(() => thread.Apply(Batch(new ItemsAppended([new AgentMessageItem(3, [], IsStreaming: true, WasInterrupted: false)]), new BlockOpened(3, 0, TextBlockKind.Paragraph))));
        bool open = _harness.Ui.Run(() => thread.Rows.Rows.OfType<AgentBlockRow>().Last().EndsList);
        _harness.Ui.Post(() => thread.Apply(Batch(new BlockClosed(3, 0, words))));

        AgentBlockRow last = _harness.Ui.Run(() => thread.Rows.Rows.OfType<AgentBlockRow>().Last());
        (last.Seq, open, last.EndsList).ShouldBe((3, false, false));
    }

    /// <summary>D-31: a heading's level is known as it closes. One drawn larger gets a row of its own, and so a view made in that size, as when it is loaded.</summary>
    [Theory]
    [InlineData(1, true)]
    [InlineData(2, true)]
    [InlineData(3, false)]
    [InlineData(6, false)]
    public void A_heading_that_closes_larger_than_it_streamed_gets_another_view(int level, bool isAnother)
    {
        ThreadViewModel thread = Streaming(out _);
        _harness.Ui.Post(() => thread.Apply(Batch(new BlockOpened(2, 1, TextBlockKind.Heading), new TailTextAppended(2, 1, "Title"))));
        object streamed = _harness.Ui.Run(() => thread.Rows[2]);
        TextBlock heading = new(TextBlockKind.Heading, [new TextSpan("Title")], Level: level);

        _harness.Ui.Post(() => thread.Apply(Batch(new BlockClosed(2, 1, heading))));

        AgentBlockRow closed = _harness.Ui.Run(() => (AgentBlockRow)thread.Rows[2]);
        ReferenceEquals(closed, streamed).ShouldBe(!isAnother);
        closed.Block.ShouldBeSameAs(heading);
        TranscriptRowTemplate.Instance.KeyOf(closed).ShouldBe(TranscriptRowTemplate.Instance.KeyOf(new AgentBlockRow(5, 0, heading)));
    }

    /// <summary>Feature 0041: Ctrl+C on a table reaches the clipboard from a row that streamed, one that took its place, and one opened with the thread.</summary>
    [Fact]
    public void Every_blocks_row_can_copy()
    {
        ThreadViewModel thread = Streaming(out _);
        _harness.Ui.Post(() => thread.Apply(Batch(new BlockClosed(2, 0, new TextBlock(TextBlockKind.Table, [new TextSpan("| a |")])), new BlockOpened(2, 1, TextBlockKind.Table), new MessageClosed(2, WasInterrupted: false))));
        _harness.Ui.Post(() => thread.Apply(Batch(new ItemsAppended([new AgentMessageItem(3, [Paragraph("c")], IsStreaming: false, WasInterrupted: false)]))));

        _harness.Ui.Post(() =>
        {
            foreach (AgentBlockRow row in thread.Rows.Rows.OfType<AgentBlockRow>())
            {
                row.CopyTable!(row, row.Seq + "." + row.BlockIndex);
            }
        });

        _harness.Ui.Run(() => _harness.Copied.ToArray()).ShouldBe(["2.0", "2.1", "3.0"]);
    }

    /// <summary>
    /// Feature 0041, AC-11 and AC-13b: a link of any block's row opens its dialog, and the address is the one that was pressed, whatever the reply streams after.
    /// </summary>
    [Fact]
    public void Every_blocks_row_opens_its_links_through_the_dialog()
    {
        TextLink link = new("https://one.example/a", "one.example") { IsEncrypted = true };
        ThreadViewModel thread = Streaming(out _);
        _harness.Ui.Post(() => thread.Apply(Batch(new BlockClosed(2, 0, new TextBlock(TextBlockKind.Paragraph, [new TextSpan("a", Link: link)])), new BlockOpened(2, 1, TextBlockKind.Table))));
        _harness.Ui.Post(() => thread.Apply(Batch(new ItemsAppended([new AgentMessageItem(3, [Paragraph("c")], IsStreaming: false, WasInterrupted: false)]))));

        AgentBlockRow[] rows = _harness.Ui.Run(() => thread.Rows.Rows.OfType<AgentBlockRow>().ToArray());
        rows.Length.ShouldBe(3);
        rows.ShouldAllBe(row => row.OpenLink != null);
        foreach (AgentBlockRow row in rows)
        {
            _harness.Ui.Post(() => row.OpenLink!(link, "a"));
            _harness.Ui.Post(() => thread.Apply(Batch(new TailTextAppended(2, 1, "[a](https://other.example/)"))));
            _harness.Ui.Run(() => _harness.Dialogs.Current)!.Link!.Address.ShouldBe(link.Address);
            _harness.Ui.Post(() => _harness.Dialogs.Choose(0));
        }

        _harness.Links.Opened.ShouldBeEmpty();
    }

    /// <summary>A head that opens no link shows them as text with their address.</summary>
    [Fact]
    public void Without_a_browser_no_link_can_be_pressed()
    {
        ThreadViewModel thread = _harness.Ui.Run(() => new ThreadViewModel(_harness.Services with { LinkOpener = null }, Fixtures.ScriptedThread));

        _harness.Ui.Post(() => thread.Apply(Batch(new ItemsAppended([new AgentMessageItem(3, [Paragraph("c")], IsStreaming: false, WasInterrupted: false)]))));

        _harness.Ui.Run(() => thread.Rows.Rows.OfType<AgentBlockRow>().Single().OpenLink).ShouldBeNull();
    }

    [Fact]
    public void A_closed_block_is_the_same_object_and_unchanged_after_later_batches()
    {
        ThreadViewModel thread = Streaming(out AgentBlockRow first);
        TextBlock closed = Paragraph("First.");
        _harness.Ui.Post(() => thread.Apply(Batch(new BlockClosed(2, 0, closed), new BlockOpened(2, 1, TextBlockKind.Paragraph))));

        _harness.Ui.Post(() => thread.Apply(Batch(new TailTextAppended(2, 1, "more"))));
        _harness.Ui.Post(() => thread.Apply(Batch(new TailTextAppended(2, 0, "late text for a closed block"))));
        _harness.Ui.Post(() => thread.Apply(Batch(new BlockClosed(2, 0, Paragraph("a second close")))));
        _harness.Ui.Post(() => thread.Apply(Batch(new BlockClosed(2, 1, Paragraph("more")), new MessageClosed(2, WasInterrupted: false))));

        _harness.Ui.Run(() => thread.Rows[1]).ShouldBeSameAs(first);
        _harness.Ui.Run(() => first.Block).ShouldBeSameAs(closed);
        _harness.Ui.Run(() => first.TailText).ShouldBe(string.Empty);
    }

    [Fact]
    public void Only_the_row_that_changed_is_marked_for_measuring()
    {
        ThreadViewModel thread = Streaming(out _);
        _harness.Ui.Post(() => thread.Apply(Batch(new BlockClosed(2, 0, Paragraph("First.")), new BlockOpened(2, 1, TextBlockKind.Paragraph))));
        List<int> invalidated = [];
        _harness.Ui.Post(() => thread.Rows.Invalidated += invalidated.Add);

        _harness.Ui.Post(() => thread.Apply(Batch(new TailTextAppended(2, 1, "a"))));
        _harness.Ui.Post(() => thread.Apply(Batch(new TailTextAppended(2, 1, "b"))));

        invalidated.ShouldBe([2, 2]);
    }

    [Fact]
    public void An_interrupted_message_keeps_its_text_and_gains_a_marker_row()
    {
        ThreadViewModel thread = Streaming(out AgentBlockRow tail);
        _harness.Ui.Post(() => thread.Apply(Batch(new TailTextAppended(2, 0, "partial"))));

        _harness.Ui.Post(() => thread.Apply(Batch(new MessageClosed(2, WasInterrupted: true))));

        _harness.Ui.Run(() => tail.TailText).ShouldBe("partial");
        _harness.Ui.Run(() => thread.Rows[2]).ShouldBeOfType<InterruptedRow>();
    }

    [Fact]
    public void A_replaced_item_keeps_the_rows_of_blocks_that_did_not_change()
    {
        ThreadViewModel thread = _harness.Ui.Run(() => Create());
        TextBlock kept = Paragraph("kept");
        _harness.Ui.Post(() => thread.Apply(Reset(new UserMessageItem(1, "hello"), new AgentMessageItem(2, [kept, Paragraph("old")], IsStreaming: false, WasInterrupted: false))));
        TranscriptRow before = _harness.Ui.Run(() => thread.Rows[1]);

        _harness.Ui.Post(() => thread.Apply(Batch(new ItemReplaced(new AgentMessageItem(2, [kept, Paragraph("new"), Paragraph("extra")], IsStreaming: false, WasInterrupted: false)))));

        _harness.Ui.Run(() => thread.Rows.Count).ShouldBe(4);
        _harness.Ui.Run(() => thread.Rows[1]).ShouldBeSameAs(before);
        _harness.Ui.Run(() => ((AgentBlockRow)thread.Rows[2]).Block!.Spans[0].Text).ShouldBe("new");
    }

    [Fact]
    public void A_header_change_updates_the_title_and_whether_pause_is_offered()
    {
        ThreadViewModel thread = _harness.Ui.Run(() => Create());
        _harness.Ui.Post(() => thread.Apply(Reset()));

        _harness.Ui.Post(() => thread.Apply(Batch(new HeaderChanged(Header(ThreadState.Stopped, canPause: false) with { Title = "Renamed" }))));

        _harness.Ui.Run(() => thread.Title).ShouldBe("Renamed");
        _harness.Ui.Run(() => thread.State).ShouldBe(ThreadState.Stopped);
        _harness.Ui.Run(() => thread.CanPause).ShouldBeFalse();
    }

    [Fact]
    public void A_delta_of_an_unknown_kind_is_ignored()
    {
        ThreadViewModel thread = _harness.Ui.Run(() => Create());
        _harness.Ui.Post(() => thread.Apply(Reset(new UserMessageItem(1, "hello"))));

        _harness.Ui.Post(() => thread.Apply(Batch(new FutureDelta(), new ItemsAppended([new UserMessageItem(2, "again")]))));

        _harness.Ui.Run(() => thread.Rows.Count).ShouldBe(2);
    }

    [Fact]
    public void The_usage_limit_row_carries_the_reset_time()
    {
        ThreadViewModel thread = _harness.Ui.Run(() => Create());

        _harness.Ui.Post(() => thread.Apply(Reset(new RunErrorItem(1, RunErrorKind.UsageLimit, Retryable: true, new DateTimeOffset(2026, 11, 30, 12, 30, 0, TimeSpan.Zero)))));

        _harness.Ui.Run(() => ((RunErrorRow)thread.Rows[0]).Sentence).ShouldBe("You've reached your plan's usage limit. It resets at 12:30.");
    }

    [Fact]
    public void A_rejected_credential_row_names_the_provider_from_its_card_and_offers_providers()
    {
        using Harness harness = new(Fixtures.Create(Fixtures.TokenRejected)!);
        ThreadViewModel thread = new(harness.Services, Fixtures.ScriptedThread);

        harness.Ui.Post(() => thread.Apply(Batch(new ThreadReset(new ThreadSnapshot(Header(), [new RunErrorItem(1, RunErrorKind.CredentialRejected, false, null)], 1, false, Free)))));
        RunErrorRow row = harness.Ui.Run(() => (RunErrorRow)thread.Rows[0]);
        harness.Ui.Post(() => row.OpenProvidersCommand!.Execute(null));

        harness.Ui.Run(() => row.Sentence).ShouldBe("Anthropic didn't accept your Claude token.");
        harness.ProvidersOpened.ShouldBe(1);
    }

    [Fact]
    public void An_error_row_written_before_the_provider_list_arrived_takes_the_providers_names_when_it_does()
    {
        using Harness harness = new();
        ThreadViewModel thread = new(harness.Services, Id);
        harness.Ui.Post(() => thread.Apply(Reset(new RunErrorItem(1, RunErrorKind.CredentialRejected, Retryable: false, RetryAfter: null))));
        RunErrorRow row = harness.Ui.Run(() => (RunErrorRow)thread.Rows[0]);
        harness.Ui.Run(() => row.Sentence).ShouldBe("Your provider didn't accept your token.");
        List<int> invalidated = [];
        harness.Ui.Post(() => thread.Rows.Invalidated += invalidated.Add);

        harness.Providers.Apply(Fixtures.Create(Fixtures.Providers)!.Providers.Cards);

        harness.Ui.Run(() => thread.Rows[0]).ShouldBeSameAs(row);
        harness.Ui.Run(() => row.Sentence).ShouldBe("Anthropic didn't accept your Claude token.");
        invalidated.ShouldBe([0]);
    }

    [Fact]
    public void A_stream_that_opens_and_closes_a_block_in_one_batch_shows_the_closed_block()
    {
        ThreadViewModel thread = _harness.Ui.Run(() => Create());
        _harness.Ui.Post(() => thread.Apply(Reset(new UserMessageItem(1, "hello"))));
        TextBlock heading = new(TextBlockKind.Heading, [new TextSpan("Title")], Level: 2);

        _harness.Ui.Post(() => thread.Apply(Batch(new ItemsAppended([new AgentMessageItem(2, [], IsStreaming: true, WasInterrupted: false)]), new BlockOpened(2, 0, TextBlockKind.Heading), new BlockClosed(2, 0, heading))));

        _harness.Ui.Run(() => ((AgentBlockRow)thread.Rows[1]).Block).ShouldBeSameAs(heading);
    }

    [Fact]
    public void A_message_replaced_while_it_streams_shows_only_the_final_text()
    {
        ThreadViewModel thread = Streaming(out _);
        _harness.Ui.Post(() => thread.Apply(Batch(new TailTextAppended(2, 0, "draft that will not survive"))));

        _harness.Ui.Post(() => thread.Apply(Batch(new ItemReplaced(new AgentMessageItem(2, [Paragraph("Final text.")], IsStreaming: false, WasInterrupted: false)))));

        _harness.Ui.Run(() => thread.Rows.Count).ShouldBe(2);
        AgentBlockRow final = _harness.Ui.Run(() => (AgentBlockRow)thread.Rows[1]);
        _harness.Ui.Run(() => final.IsClosed).ShouldBeTrue();
        _harness.Ui.Run(() => final.Block!.Spans[0].Text).ShouldBe("Final text.");
    }

    [Fact]
    public async Task Each_batch_from_the_service_is_one_post_to_the_ui_thread()
    {
        // Activation reads three streams, and each posts its first value: the thread's own, its shells', then, here, its strip's (issue #32).
        _harness.World.Threads.AddThread(Header(), [new UserMessageItem(1, "hello")], Free);
        TaskCompletionSource strip = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _harness.World.Stages.HoldFirstView = strip;
        using ThreadViewModel thread = Create();
        _harness.Ui.Post(() => thread.Activate());
        await _harness.Ui.Until(() => thread.Rows.Count == 1 && thread.Terminal.Shells.HasArrived);
        _harness.Ui.Run(() => thread.Strip.HasArrived).ShouldBeFalse();
        strip.SetResult();
        await _harness.Ui.Until(() => thread.Strip.HasArrived);
        int posts = _harness.Ui.Posts;

        _harness.World.Threads.Publish(Id, new ItemsAppended([new AgentMessageItem(2, [], true, false)]), new BlockOpened(2, 0, TextBlockKind.Paragraph), new TailTextAppended(2, 0, "x"));
        await _harness.Ui.Until(() => thread.Rows.Rows.OfType<AgentBlockRow>().Any());

        (_harness.Ui.Posts - posts).ShouldBe(1);
    }

    [Fact]
    public async Task Sending_hands_the_text_to_the_service_and_clears_the_composer_once_accepted()
    {
        _harness.World.Threads.AddThread(Header(ThreadState.Done, canPause: false), [new UserMessageItem(1, "hello")], Free);
        using ThreadViewModel thread = Create();
        _harness.Ui.Post(() => thread.Activate());
        await _harness.Ui.Until(() => thread.Rows.Count == 1);
        _harness.Ui.Post(() => thread.Composer.Text = "continue");

        await _harness.Ui.RunAsync(() => thread.Composer.SubmitAsync());
        await _harness.Ui.Until(() => thread.Composer.Text.Length == 0 && thread.Rows.Count == 2);

        _harness.World.Threads.Sends.ShouldBe([new SendCall(Id, "continue")]);
        _harness.Ui.Run(() => thread.Composer.Block).ShouldBe(SendBlock.ThreadBusy);
    }

    [Fact]
    public async Task A_refused_send_keeps_the_text_and_blocks_the_composer()
    {
        _harness.World.Threads.AddThread(Header(), [], new ComposerState(SendBlock.None, []));
        using ThreadViewModel thread = Create();
        _harness.Ui.Post(() => thread.Apply(Reset()));
        _harness.World.Threads.Publish(Id, new ComposerChanged(new ComposerState(SendBlock.ThreadBusy, [])));
        _harness.Ui.Post(() => thread.Composer.Text = "too soon");

        await _harness.Ui.RunAsync(() => thread.Composer.SubmitAsync());
        await _harness.Ui.Until(() => thread.Composer.Block == SendBlock.ThreadBusy);

        _harness.Ui.Run(() => thread.Composer.Text).ShouldBe("too soon");
        _harness.Ui.Run(() => thread.Composer.CanSubmit).ShouldBeFalse();
    }

    [Fact]
    public async Task Pause_asks_the_service_and_the_stopped_state_arrives_as_a_batch()
    {
        _harness.World.Threads.AddThread(Header(), [new UserMessageItem(1, "hello"), new AgentMessageItem(2, [new TextBlock(TextBlockKind.Paragraph, [new TextSpan("par")], IsClosed: false)], true, false)], new ComposerState(SendBlock.ThreadBusy, []));
        using ThreadViewModel thread = Create();
        _harness.Ui.Post(() => thread.Activate());
        await _harness.Ui.Until(() => thread.CanPause);

        await _harness.Ui.RunAsync(() => thread.PauseAsync());
        await _harness.Ui.Until(() => thread.State == ThreadState.Stopped);

        _harness.World.Threads.Pauses.ShouldBe([Id]);
        _harness.Ui.Run(() => thread.Rows.Rows[^1]).ShouldBeOfType<InterruptedRow>();
        _harness.Ui.Run(() => thread.Composer.Block).ShouldBe(SendBlock.None);
    }

    [Fact]
    public async Task Deleting_asks_first_and_then_reports_the_thread_removed()
    {
        _harness.World.Threads.AddThread(Header(ThreadState.Done, false), [], Free);
        using ThreadViewModel thread = Create();
        bool removed = false;
        _harness.Ui.Post(() => thread.Removed += () => removed = true);
        _harness.Ui.Post(() => thread.Activate());
        await _harness.Ui.Until(() => thread.Title.Length > 0);

        Task asked = _harness.Ui.Run(() => thread.RequestDeleteAsync());
        await _harness.Ui.Until(() => _harness.Dialogs.Current is not null);
        _harness.World.Threads.Deletes.ShouldBeEmpty();
        _harness.Ui.Post(() => _harness.Dialogs.Choose(1));
        await asked;
        await _harness.Ui.Until(() => removed);

        _harness.World.Threads.Deletes.ShouldBe([Id]);
    }

    [Fact]
    public async Task Older_items_are_paged_in_above_the_ones_shown_and_the_latest_has_older_is_kept()
    {
        ThreadItem[] items = [.. Enumerable.Range(1, 450).Select(seq => (ThreadItem)new UserMessageItem(seq, $"m{seq}"))];
        _harness.World.Threads.AddThread(Header(ThreadState.Done, false), items, Free);
        using ThreadViewModel thread = Create();
        _harness.Ui.Post(() => thread.Activate());
        await _harness.Ui.Until(() => thread.Rows.Count == ThreadViewModel.PageSize);
        _harness.Ui.Run(() => thread.HasOlder).ShouldBeTrue();
        _harness.Ui.Run(() => thread.Rows[0].Seq).ShouldBe(251);

        await _harness.Ui.RunAsync(() => thread.LoadOlderAsync());
        await _harness.Ui.Until(() => thread.Rows.Count == 400);
        _harness.Ui.Run(() => thread.Rows[0].Seq).ShouldBe(51);
        _harness.Ui.Run(() => thread.HasOlder).ShouldBeTrue();

        await _harness.Ui.RunAsync(() => thread.LoadOlderAsync());
        await _harness.Ui.Until(() => thread.Rows.Count == 450);
        _harness.Ui.Run(() => thread.HasOlder).ShouldBeFalse();
    }

    [Fact]
    public async Task A_page_of_older_items_cancelled_as_saffron_closes_is_not_an_error()
    {
        ThreadItem[] items = [.. Enumerable.Range(1, 250).Select(seq => (ThreadItem)new UserMessageItem(seq, $"m{seq}"))];
        _harness.World.Threads.AddThread(Header(ThreadState.Done, false), items, Free);
        using ThreadViewModel thread = Create();
        _harness.Ui.Post(() => thread.Activate());
        await _harness.Ui.Until(() => thread.Rows.Count == ThreadViewModel.PageSize);
        _harness.World.Threads.IsClosing = true;

        await _harness.Ui.RunAsync(() => thread.LoadOlderAsync());

        _harness.Ui.Run(() => (thread.Rows.Count, thread.HasOlder)).ShouldBe((ThreadViewModel.PageSize, true));
    }

    private sealed record FutureDelta : ThreadDelta;
}
