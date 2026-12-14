using System.Text.Json;
using Saffron.Contracts.Commits;
using Saffron.Core.Commits;
using Saffron.Core.Git;
using Saffron.Core.Storage;
using Saffron.Core.Threads;
using Shouldly;
using Xunit;

namespace Saffron.Core.Tests.Commits;

/// <summary>
/// Feature 0020, AC-7 (proposal 0003, C; ADR 0058 point 10): which steps ran on the changes a commit takes, a rule's missing reviewer
/// first. Pure: the thread's executions and snapshot rows are written out here.
/// </summary>
public sealed class StepsRanTests
{
    private const string Now = "tree-now";
    private static readonly DateTimeOffset At = DateTimeOffset.FromUnixTimeSeconds(1_800_000_000);

    private static SnapshotRecord Row(int n, long seq, string tree) =>
        new("t1", n, SnapshotKinds.BeforeTurn, "commit-" + n, tree, null, null, seq, Gap: false, SnapshotSkips.None, At);

    private static ReviewerExecution Ran(string agent, string? step, long started, long finished, string outcome = StepOutcomes.Completed) =>
        new("e" + started, agent, step, started, finished, outcome, JsonElement.Parse("{}"), At, Fresh: true);

    private static ReviewCheck Rule(params (string Agent, ReviewerStatus Status)[] reviewers) =>
        new(Met: false, [.. reviewers.Select(reviewer => new ReviewerCheck(reviewer.Agent, "verdict == \"pass\"", reviewer.Status, null))]);

    [Fact]
    public void Each_step_says_how_it_ran_on_these_changes_in_the_order_it_first_ran()
    {
        ReviewHistory history = new(
            [Ran("developer", "build", 2, 3), Ran("checker", "checks", 5, 6, StepOutcomes.Failed), Ran("reviewer", "review", 8, 9)],
            [Row(0, 1, "tree-base"), Row(1, 4, Now), Row(2, 7, Now), Row(3, 10, Now)],
            []);

        StepsRan.Summarise(Rule(), history, Now).ShouldBe(
            [new StepRan("build", StepRanStatus.Ran), new StepRan("checks", StepRanStatus.Failed), new StepRan("review", StepRanStatus.Ran)]);
    }

    [Fact]
    public void A_step_whose_changes_changed_since_says_so()
    {
        ReviewHistory history = new([Ran("reviewer", "review", 2, 3)], [Row(0, 1, "tree-base"), Row(1, 4, "tree-base"), Row(2, 6, Now)], []);

        StepsRan.Summarise(Rule(), history, Now).ShouldBe([new StepRan("review", StepRanStatus.ChangedSince)]);
    }

    [Fact]
    public void A_rules_reviewer_that_never_ran_comes_first()
    {
        ReviewHistory history = new([Ran("developer", "build", 2, 3)], [Row(0, 1, "tree-base"), Row(1, 4, Now)], []);

        StepsRan.Summarise(Rule(("infosec", ReviewerStatus.NotReviewed)), history, Now).ShouldBe(
            [new StepRan("infosec", StepRanStatus.NotRun), new StepRan("build", StepRanStatus.Ran)]);
    }

    [Fact]
    public void A_steps_newest_run_speaks_for_it()
    {
        ReviewHistory history = new(
            [Ran("reviewer", "review", 2, 3, StepOutcomes.Failed), Ran("reviewer", "review", 5, 6)],
            [Row(0, 1, "tree-base"), Row(1, 4, Now), Row(2, 7, Now)],
            []);

        StepsRan.Summarise(Rule(), history, Now).ShouldBe([new StepRan("review", StepRanStatus.Ran)]);
    }

    [Fact]
    public void A_one_agent_thread_names_its_agent()
    {
        ReviewHistory history = new([Ran("developer", null, 2, 3)], [Row(0, 1, "tree-base"), Row(1, 4, Now)], []);

        StepsRan.Summarise(Rule(), history, Now).ShouldBe([new StepRan("developer", StepRanStatus.Ran)]);
    }

    [Fact]
    public void A_step_with_a_snapshot_that_failed_after_it_did_not_run_on_these_changes()
    {
        ReviewHistory history = new([Ran("reviewer", "review", 2, 3)], [Row(0, 1, "tree-base"), Row(1, 4, Now), Row(2, 6, Now)], [5]);

        StepsRan.Summarise(Rule(), history, Now).ShouldBe([new StepRan("review", StepRanStatus.ChangedSince)]);
    }

    [Fact]
    public void A_run_whose_output_was_invalid_is_left_out()
    {
        ReviewHistory history = new(
            [Ran("developer", "build", 2, 3), Ran("reviewer", "review", 5, 6, StepOutcomes.OutputInvalid)],
            [Row(0, 1, "tree-base"), Row(1, 4, Now), Row(2, 7, Now)],
            []);

        StepsRan.Summarise(Rule(), history, Now).ShouldBe([new StepRan("build", StepRanStatus.Ran)]);
    }

    [Fact]
    public void A_step_with_no_snapshot_after_it_has_not_been_seen_to_run_on_these_changes()
    {
        ReviewHistory history = new([Ran("reviewer", "review", 2, 3)], [Row(0, 1, Now)], []);

        StepsRan.Summarise(Rule(), history, Now).ShouldBe([new StepRan("review", StepRanStatus.ChangedSince)]);
    }

    [Fact]
    public void Only_the_steps_after_the_last_commit_are_listed()
    {
        // Decided on record (feature 0020, DQ-223): a second commit lists what ran on its own changes, not the first commit's steps.
        ReviewHistory history = new(
            [Ran("developer", "build", 2, 3), Ran("developer", "fix", 8, 9)],
            [Row(0, 1, "tree-base"), Row(1, 4, "tree-first"), Row(2, 10, Now)],
            []);

        StepsRan.Summarise(Rule(), history, Now, since: 6).ShouldBe([new StepRan("fix", StepRanStatus.Ran)]);
    }
}
