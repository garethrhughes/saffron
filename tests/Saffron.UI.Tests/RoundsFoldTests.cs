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

    private ThreadViewModel Shown(IReadOnlyList<ThreadItem> items)
    {
        ThreadViewModel thread = new(_harness.Services, Id);
        _harness.Ui.Post(() => thread.Apply(new ThreadDeltaBatch([new ThreadReset(new ThreadSnapshot(Header, items, 1, HasOlder: false, Idle))])));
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
}
