using Saffron.Contracts.Threads;
using Saffron.UI.Tests.Support;
using Saffron.UI.Threads;
using Shouldly;
using Xunit;

namespace Saffron.UI.Tests;

/// <summary>
/// A loop's earlier rounds fold into one row (feature 0016, section 4; WsRounds: "Rounds 1 and 2", "2 rounds"), which
/// opens to show them as they were and folds again.
/// </summary>
public sealed class RoundsFoldTests : IDisposable
{
    private static readonly ThreadId Id = new("t1");
    private static readonly ComposerState Idle = new(SendBlock.None, []);
    private static readonly ThreadHeader Header = new(Id, "Build", new ThreadLocation(ThreadLocationKind.Scratchpad, "Scratchpad"), ThreadState.Working, ThreadStateReason.None, CanPause: true);

    private readonly Harness _harness = new();

    public void Dispose() => _harness.Dispose();

    /// <summary>A plan outside the loop, then <paramref name="rounds"/> rounds of build and review, the last with its build only.</summary>
    private static List<ThreadItem> Rounds(int rounds)
    {
        List<ThreadItem> items =
        [
            new UserMessageItem(1, "Put every model call behind one interface."),
            new StepHeaderItem(2, 1, "plan", "architect", "opus", StepOutcome.HandedOff),
        ];
        long seq = 10;
        for (int round = 1; round <= rounds; round++)
        {
            items.Add(new StepHeaderItem(seq++, 2, "build", "developer", "sonnet", StepOutcome.HandedOff, round));
            items.Add(new UserMessageItem(seq++, $"Built round {round}"));
            if (round < rounds)
            {
                items.Add(new StepHeaderItem(seq++, 3, "review", "reviewer", "sonnet", StepOutcome.Done, round));
                items.Add(new UserMessageItem(seq++, $"Reviewed round {round}"));
            }
        }

        return items;
    }

    /// <summary>
    /// Three rounds whose round 1 review holds <paramref name="messages"/> messages, so with a page's worth both of round 1's
    /// headers fall outside the newest page (re-review of stream B, R1).
    /// </summary>
    private static List<ThreadItem> LongRounds(int messages)
    {
        List<ThreadItem> items =
        [
            new UserMessageItem(1, "Put every model call behind one interface."),
            new StepHeaderItem(2, 1, "plan", "architect", "opus", StepOutcome.HandedOff),
            new StepHeaderItem(10, 2, "build", "developer", "sonnet", StepOutcome.HandedOff, 1),
            new UserMessageItem(11, "Built round 1"),
            new StepHeaderItem(12, 3, "review", "reviewer", "sonnet", StepOutcome.Done, 1),
        ];
        long seq = 13;
        for (int message = 0; message < messages; message++)
        {
            items.Add(new UserMessageItem(seq++, $"m{message}"));
        }

        items.Add(new StepHeaderItem(seq++, 2, "build", "developer", "sonnet", StepOutcome.HandedOff, 2));
        items.Add(new UserMessageItem(seq++, "Built round 2"));
        items.Add(new StepHeaderItem(seq++, 3, "review", "reviewer", "sonnet", StepOutcome.Done, 2));
        items.Add(new UserMessageItem(seq++, "Reviewed round 2"));
        items.Add(new StepHeaderItem(seq++, 2, "build", "developer", "sonnet", StepOutcome.HandedOff, 3));
        items.Add(new UserMessageItem(seq, "Built round 3"));
        return items;
    }

    private ThreadViewModel Shown(IReadOnlyList<ThreadItem> items, bool hasOlder = false)
    {
        ThreadViewModel thread = new(_harness.Services, Id);
        _harness.Ui.Post(() => thread.Apply(new ThreadDeltaBatch([new ThreadReset(new ThreadSnapshot(Header, items, 1, hasOlder, Idle))])));
        return thread;
    }

    private IReadOnlyList<string> Drawn(ThreadViewModel thread) => _harness.Ui.Run(() => thread.Rows.Rows.Select(row => row switch
    {
        RoundsFoldRow fold => "fold:" + fold.Text,
        StepHeaderRow step => "step:" + step.StepText,
        UserMessageRow user => "user:" + user.Text,
        _ => row.GetType().Name,
    }).ToList());

    [Fact]
    public void Rounds_before_the_newest_fold_into_one_row_with_their_count()
    {
        ThreadViewModel thread = _harness.Ui.Run(() => Shown(Rounds(3)));

        Drawn(thread).ShouldBe(
        [
            "user:Put every model call behind one interface.",
            "step:Step 1",
            "fold:Rounds 1 and 2",
            "step:Step 2 · round 3",
            "user:Built round 3",
        ]);
        _harness.Ui.Run(() => thread.Rows.Rows.OfType<RoundsFoldRow>().Single().CountText).ShouldBe("2 rounds");
    }

    [Fact]
    public void A_single_earlier_round_folds_as_round_1()
    {
        ThreadViewModel thread = _harness.Ui.Run(() => Shown(Rounds(2)));

        Drawn(thread).ShouldContain("fold:Round 1");
        _harness.Ui.Run(() => thread.Rows.Rows.OfType<RoundsFoldRow>().Single().CountText).ShouldBe("1 round");
    }

    [Fact]
    public void A_thread_in_its_first_round_folds_nothing()
    {
        ThreadViewModel thread = _harness.Ui.Run(() => Shown(Rounds(1)));

        _harness.Ui.Run(() => thread.Rows.Rows.OfType<RoundsFoldRow>().Any()).ShouldBeFalse();
    }

    [Fact]
    public void Opening_the_fold_shows_its_rounds_under_it_and_closing_folds_them_again()
    {
        ThreadViewModel thread = _harness.Ui.Run(() => Shown(Rounds(3)));
        RoundsFoldRow fold = _harness.Ui.Run(() => thread.Rows.Rows.OfType<RoundsFoldRow>().Single());

        _harness.Ui.Post(() => fold.ToggleCommand.Execute(null));

        Drawn(thread).Skip(2).Take(10).ShouldBe(
        [
            "fold:Rounds 1 and 2",
            "step:Step 2 · round 1",
            "user:Built round 1",
            "step:Step 3 · round 1",
            "user:Reviewed round 1",
            "step:Step 2 · round 2",
            "user:Built round 2",
            "step:Step 3 · round 2",
            "user:Reviewed round 2",
            "step:Step 2 · round 3",
        ]);
        _harness.Ui.Run(() => fold.AccessibleName).ShouldBe("Rounds 1 and 2, shown");

        _harness.Ui.Post(() => fold.ToggleCommand.Execute(null));

        Drawn(thread).Count.ShouldBe(5);
        _harness.Ui.Run(() => fold.AccessibleName).ShouldBe("Rounds 1 and 2, folded");
    }

    [Fact]
    public void A_new_round_that_starts_folds_the_one_before_into_the_row()
    {
        ThreadViewModel thread = _harness.Ui.Run(() => Shown(Rounds(2)));

        _harness.Ui.Post(() => thread.Apply(new ThreadDeltaBatch(
        [
            new ItemsAppended([new StepHeaderItem(30, 3, "review", "reviewer", "sonnet", StepOutcome.Done, 2), new UserMessageItem(31, "Reviewed round 2")]),
        ])));
        _harness.Ui.Post(() => thread.Apply(new ThreadDeltaBatch([new ItemsAppended([new StepHeaderItem(40, 2, "build", "developer", "sonnet", Round: 3)])])));

        Drawn(thread).ShouldBe(
        [
            "user:Put every model call behind one interface.",
            "step:Step 1",
            "fold:Rounds 1 and 2",
            "step:Step 2 · round 3",
        ]);
        _harness.Ui.Run(() => thread.Rows.Rows.OfType<RoundsFoldRow>().Single().Folded.Count).ShouldBe(8);
    }

    [Fact]
    public void A_thread_opened_with_round_1_outside_its_newest_page_still_folds_the_earlier_rounds()
    {
        List<ThreadItem> items = LongRounds(ThreadViewModel.PageSize);
        ThreadViewModel thread = _harness.Ui.Run(() => Shown([.. items.TakeLast(ThreadViewModel.PageSize)], hasOlder: true));

        Drawn(thread).ShouldBe(["fold:Rounds 1 and 2", "step:Step 2 · round 3", "user:Built round 3"]);
    }

    [Fact]
    public async Task Older_rows_paged_in_above_the_fold_go_into_it()
    {
        List<ThreadItem> items = LongRounds(ThreadViewModel.PageSize);
        _harness.World.Threads.AddThread(Header, items, Idle);
        using ThreadViewModel thread = new(_harness.Services, Id);
        _harness.Ui.Post(() => thread.Activate());
        await _harness.Ui.Until(() => thread.HasOlder);

        await _harness.Ui.RunAsync(() => thread.LoadOlderAsync());
        await _harness.Ui.Until(() => !thread.HasOlder);

        Drawn(thread).ShouldBe(
        [
            "user:Put every model call behind one interface.",
            "step:Step 1",
            "fold:Rounds 1 and 2",
            "step:Step 2 · round 3",
            "user:Built round 3",
        ]);
    }

    [Fact]
    public void A_loop_after_another_folds_only_its_own_earlier_rounds()
    {
        // Re-review of stream B, N2: two loops one after the other; the second's fold stops at the first loop's rows.
        List<ThreadItem> items =
        [
            new UserMessageItem(1, "Two loops"),
            new StepHeaderItem(2, 1, "draft", "architect", "opus", StepOutcome.HandedOff, 1),
            new StepHeaderItem(3, 1, "draft", "architect", "opus", StepOutcome.HandedOff, 2),
            new StepHeaderItem(4, 2, "build", "developer", "sonnet", StepOutcome.HandedOff, 1),
            new StepHeaderItem(5, 2, "build", "developer", "sonnet", StepOutcome.HandedOff, 2),
            new StepHeaderItem(6, 2, "build", "developer", "sonnet", Round: 3),
        ];
        ThreadViewModel thread = _harness.Ui.Run(() => Shown(items));

        _harness.Ui.Run(() => thread.Rows.Rows.OfType<RoundsFoldRow>().Single().Folded.OfType<StepHeaderRow>().Select(header => header.Seq).ToList())
            .ShouldBe([4L, 5L]);
    }

    [Fact]
    public void A_newest_round_that_shows_only_a_later_step_still_folds_the_rounds_before_it()
    {
        // WsRounds: round 3 shows the reviewer (step 3) alone; rounds 1 and 2 began with the developer (step 2).
        List<ThreadItem> items =
        [
            new UserMessageItem(1, "Put every model call behind one interface."),
            new StepHeaderItem(2, 1, "plan", "architect", "opus", StepOutcome.HandedOff),
            new StepHeaderItem(3, 2, "build", "developer", "sonnet", StepOutcome.HandedOff, 1),
            new StepHeaderItem(4, 3, "review", "reviewer", "sonnet", StepOutcome.Done, 1),
            new StepHeaderItem(5, 2, "build", "developer", "sonnet", StepOutcome.HandedOff, 2),
            new StepHeaderItem(6, 3, "review", "reviewer", "sonnet", StepOutcome.Done, 2),
            new StepHeaderItem(7, 3, "review", "reviewer", "sonnet", StepOutcome.Done, 3),
        ];
        ThreadViewModel thread = _harness.Ui.Run(() => Shown(items));

        Drawn(thread).ShouldBe(["user:Put every model call behind one interface.", "step:Step 1", "fold:Rounds 1 and 2", "step:Step 3 · round 3"]);
    }

    [Fact]
    public void A_folded_steps_new_outcome_changes_its_header_and_leaves_the_fold()
    {
        ThreadViewModel thread = _harness.Ui.Run(() => Shown(Rounds(3)));

        _harness.Ui.Post(() => thread.Apply(new ThreadDeltaBatch([new ItemReplaced(new StepHeaderItem(10, 2, "build", "developer", "sonnet", StepOutcome.Failed, 1))])));

        RoundsFoldRow fold = _harness.Ui.Run(() => thread.Rows.Rows.OfType<RoundsFoldRow>().Single());
        _harness.Ui.Run(() => (Drawn(thread)[2], fold.Folded.Count, ((StepHeaderRow)fold.Folded[0]).OutcomeText)).ShouldBe(("fold:Rounds 1 and 2", 8, "Failed"));
    }

    [Fact]
    public void A_folded_message_replaced_is_shown_new_when_the_fold_opens()
    {
        ThreadViewModel thread = _harness.Ui.Run(() => Shown(Rounds(3)));
        _harness.Ui.Post(() => thread.Apply(new ThreadDeltaBatch([new ItemReplaced(new UserMessageItem(11, "Built round 1, again"))])));
        RoundsFoldRow fold = _harness.Ui.Run(() => thread.Rows.Rows.OfType<RoundsFoldRow>().Single());

        _harness.Ui.Post(() => fold.ToggleCommand.Execute(null));

        Drawn(thread).ShouldContain("user:Built round 1, again");
    }

    [Fact]
    public void A_page_that_starts_inside_a_step_before_the_loop_folds_from_round_1_not_from_the_top()
    {
        // Third review of stream B, item 1: the plan's tail is above the window's round-1 header and stays shown.
        List<ThreadItem> items = [new UserMessageItem(1, "Plan it"), new StepHeaderItem(2, 1, "plan", "architect", "opus", StepOutcome.HandedOff)];
        items.AddRange(Enumerable.Range(0, ThreadViewModel.PageSize).Select(index => (ThreadItem)new UserMessageItem(100 + index, $"p{index}")));
        items.AddRange(Rounds(3).Skip(2).Select(item => item with { Seq = item.Seq + 1000 }));
        ThreadViewModel thread = _harness.Ui.Run(() => Shown([.. items.TakeLast(ThreadViewModel.PageSize)], hasOlder: true));

        _harness.Ui.Run(() => thread.Rows.Rows.OfType<RoundsFoldRow>().Single().Folded[0] is StepHeaderRow { Round: 1 }).ShouldBeTrue();
    }

    [Fact]
    public void Replacing_the_first_row_of_an_open_fold_that_is_not_a_header_keeps_the_fold()
    {
        // Third review of stream B, item 2: the fold shares that row's seq.
        List<ThreadItem> window = [.. LongRounds(ThreadViewModel.PageSize).TakeLast(ThreadViewModel.PageSize)];
        ThreadViewModel thread = _harness.Ui.Run(() => Shown(window, hasOlder: true));
        RoundsFoldRow fold = _harness.Ui.Run(() => thread.Rows.Rows.OfType<RoundsFoldRow>().Single());
        _harness.Ui.Post(() => fold.ToggleCommand.Execute(null));

        _harness.Ui.Post(() => thread.Apply(new ThreadDeltaBatch([new ItemReplaced(new UserMessageItem(window[0].Seq, "Changed"))])));

        Drawn(thread).Take(2).ShouldBe(["fold:Rounds 1 and 2", "user:Changed"]);
    }

    [Fact]
    public void A_round_1_step_that_later_rounds_skipped_is_folded_with_its_loop()
    {
        // Third review of stream B, item 3: loop [if … developer (2), reviewer (3)]; rounds 2 and 3 skipped the developer.
        List<ThreadItem> items =
        [
            new StepHeaderItem(1, 1, "plan", "architect", "opus", StepOutcome.HandedOff),
            new StepHeaderItem(2, 2, "build", "developer", "sonnet", StepOutcome.HandedOff, 1, "1"),
            new StepHeaderItem(3, 3, "review", "reviewer", "sonnet", StepOutcome.Done, 1, "1"),
            new StepHeaderItem(4, 3, "review", "reviewer", "sonnet", StepOutcome.Done, 2, "1"),
            new StepHeaderItem(5, 3, "review", "reviewer", "sonnet", Round: 3, Loop: "1"),
        ];
        ThreadViewModel thread = _harness.Ui.Run(() => Shown(items));

        _harness.Ui.Run(() => thread.Rows.Rows.OfType<RoundsFoldRow>().Single().Folded.Select(row => row.Seq).ToList()).ShouldBe([2L, 3L, 4L]);
    }

    [Fact]
    public void A_loop_after_one_that_ran_a_single_round_does_not_fold_that_round()
    {
        // Third review of stream B, item 4: only the loop name tells the first loop's round 1 from the second's.
        List<ThreadItem> items =
        [
            new StepHeaderItem(1, 1, "draft", "architect", "opus", StepOutcome.HandedOff, 1, "0"),
            new StepHeaderItem(2, 2, "build", "developer", "sonnet", StepOutcome.HandedOff, 1, "1"),
            new StepHeaderItem(3, 2, "build", "developer", "sonnet", StepOutcome.HandedOff, 2, "1"),
            new StepHeaderItem(4, 2, "build", "developer", "sonnet", Round: 3, Loop: "1"),
        ];
        ThreadViewModel thread = _harness.Ui.Run(() => Shown(items));

        _harness.Ui.Run(() => thread.Rows.Rows.OfType<RoundsFoldRow>().Single().Folded.Select(row => row.Seq).ToList()).ShouldBe([2L, 3L]);
    }

    /// <summary>
    /// A loop inside a loop (review of streams A and B, Minor 1): outer round 1 runs the developer in inner rounds 1 and 2,
    /// then the reviewer; outer round 2 runs the developer once, then the reviewer. An inner loop's run is named under the
    /// outer round it ran in ("1r1.0", "1r2.0"); the outer loop is "1".
    /// </summary>
    private static List<ThreadItem> NestedRounds() =>
    [
        new StepHeaderItem(1, 1, "plan", "architect", "opus", StepOutcome.HandedOff),
        new StepHeaderItem(10, 2, "build", "developer", "sonnet", StepOutcome.HandedOff, 1, "1r1.0"),
        new StepHeaderItem(11, 2, "build", "developer", "sonnet", StepOutcome.HandedOff, 2, "1r1.0"),
        new StepHeaderItem(12, 3, "review", "reviewer", "sonnet", StepOutcome.Done, 1, "1"),
        new StepHeaderItem(20, 2, "build", "developer", "sonnet", StepOutcome.HandedOff, 1, "1r2.0"),
        new StepHeaderItem(21, 3, "review", "reviewer", "sonnet", Round: 2, Loop: "1"),
    ];

    /// <summary>The rows drawn, then the seqs each fold holds.</summary>
    private List<string> Shape(ThreadViewModel thread) =>
    [
        .. Drawn(thread),
        .. _harness.Ui.Run(() => thread.Rows.Rows.OfType<RoundsFoldRow>().Select(fold => "folded:" + string.Join(',', fold.Folded.Select(row => row.Seq))).ToList()),
    ];

    [Fact]
    public void A_loop_inside_a_loop_folds_the_outer_rounds_when_loaded()
    {
        ThreadViewModel thread = _harness.Ui.Run(() => Shown(NestedRounds()));

        Shape(thread).ShouldBe(["step:Step 1", "fold:Round 1", "step:Step 2 · round 1", "step:Step 3 · round 2", "folded:10,11,12"]);
    }

    /// <summary>
    /// <see cref="NestedRounds"/> with the inner loop run twice in outer round 2 as well: live, that inner round 1 folds
    /// before the outer round 2's reviewer begins.
    /// </summary>
    private static List<ThreadItem> NestedRoundsTwiceInside() =>
    [
        .. NestedRounds().Take(5),
        new StepHeaderItem(22, 2, "build", "developer", "sonnet", StepOutcome.HandedOff, 2, "1r2.0"),
        new StepHeaderItem(23, 3, "review", "reviewer", "sonnet", Round: 2, Loop: "1"),
    ];

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_loop_inside_a_loop_folds_the_same_live_as_loaded(bool twiceInside)
    {
        // Re-review of streams A and B, decided: one fold per loop, as WsRounds draws; an inner fold inside the newest outer
        // round goes back to its rows when that round's own header arrives.
        List<ThreadItem> items = twiceInside ? NestedRoundsTwiceInside() : NestedRounds();
        ThreadViewModel loaded = _harness.Ui.Run(() => Shown(items));
        ThreadViewModel live = _harness.Ui.Run(() => Shown([items[0]]));

        foreach (ThreadItem item in items.Skip(1))
        {
            _harness.Ui.Post(() => live.Apply(new ThreadDeltaBatch([new ItemsAppended([item])])));
        }

        Shape(live).ShouldBe(Shape(loaded));
    }

    [Fact]
    public void An_inner_fold_left_open_goes_back_to_its_rows_when_the_outer_round_header_arrives()
    {
        // Feature 0016, section 5, "Nested loops" (owed from streams A and B): the inner fold the user opened dissolves
        // as a closed one does, and the thread is drawn as it is when loaded, with no row left twice or lost.
        List<ThreadItem> items = NestedRoundsTwiceInside();
        ThreadViewModel loaded = _harness.Ui.Run(() => Shown(items));
        ThreadViewModel live = _harness.Ui.Run(() => Shown([items[0]]));
        foreach (ThreadItem item in items.Skip(1).Take(items.Count - 2))
        {
            _harness.Ui.Post(() => live.Apply(new ThreadDeltaBatch([new ItemsAppended([item])])));
        }

        RoundsFoldRow inner = _harness.Ui.Run(() => live.Rows.Rows.OfType<RoundsFoldRow>().Single(fold => fold.Folded.Any(row => row.Seq == 20)));
        _harness.Ui.Post(() => inner.ToggleCommand.Execute(null));
        _harness.Ui.Run(() => inner.IsExpanded).ShouldBeTrue();

        _harness.Ui.Post(() => live.Apply(new ThreadDeltaBatch([new ItemsAppended([items[^1]])])));

        Shape(live).ShouldBe(Shape(loaded));
    }

    [Fact]
    public void An_inner_loops_second_round_in_the_newest_outer_round_stays_with_that_round()
    {
        // The first scan took a header by its round alone: the inner loop's round 2 began the outer round 2.
        ThreadViewModel thread = _harness.Ui.Run(() => Shown(NestedRoundsTwiceInside()));

        Shape(thread).ShouldBe(["step:Step 1", "fold:Round 1", "step:Step 2 · round 1", "step:Step 2 · round 2", "step:Step 3 · round 2", "folded:10,11,12"]);
    }
}
