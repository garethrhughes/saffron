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
/// Feature 0020, AC-2 (ADR 0052): a review covers a tree only when the reviewer passed that very tree in a session of its own,
/// and a later change voids it. Pure: the thread's executions and snapshot rows are written out here.
/// </summary>
public sealed class ReviewCoverageTests
{
    private const string Reviewed = "tree-reviewed";
    private const string Changed = "tree-changed";
    private static readonly DateTimeOffset At = DateTimeOffset.FromUnixTimeSeconds(1_800_000_000);
    private static readonly IReadOnlyList<ReviewRequirement> DefaultRule = [new(ReviewRuleView.DefaultAgent, ReviewRuleView.DefaultCondition)];

    private static SnapshotRecord Row(int n, long seq, string tree, string kind = SnapshotKinds.BeforeTurn) =>
        new("t1", n, kind, "commit-" + n, tree, null, null, seq, Gap: false, SnapshotSkips.None, At);

    private static ReviewerExecution Review(long started, long finished, string verdict = "pass", string agent = "reviewer", string? step = "review", bool fresh = true,
        string outcome = StepOutcomes.Completed, string? agentRoot = "saffron", string? workflowRoot = "home") =>
        new("e" + started, agent, step, started, finished, outcome, JsonElement.Parse($$"""{"verdict":"{{verdict}}","summary":"ok"}"""), At, fresh, agentRoot, workflowRoot);

    /// <summary>Baseline at 1, the developer's change at 3, the review from 5 to 8, the turn's end at 9.</summary>
    private static ReviewHistory Workflow(ReviewerExecution review, params SnapshotRecord[] more) =>
        new([review], [Row(0, 1, "tree-base", SnapshotKinds.Baseline), Row(1, 4, Reviewed), Row(2, 9, Reviewed, SnapshotKinds.AfterTurn), .. more], []);

    [Fact]
    public void A_workflow_reviewer_that_passed_the_tree_as_it_is_now_meets_the_default_rule()
    {
        ReviewerExecution review = Review(5, 8);

        (ReviewCheck check, IReadOnlyList<ReviewerExecution> covering) = ReviewCoverage.Check(DefaultRule, Workflow(review), Reviewed);

        check.Met.ShouldBeTrue();
        check.Reviewers.Single().Status.ShouldBe(ReviewerStatus.Passed);
        check.Reviewers.Single().Review.ShouldBe(new ReviewRef("e5", "review", At));
        covering.ShouldBe([review]);
    }

    [Theory]
    [InlineData("reviewer", 8, Reviewed, ReviewerStatus.Passed)]
    [InlineData("reviewer", 8, Changed, ReviewerStatus.ChangedSinceReview)]
    [InlineData("someone", 8, Reviewed, ReviewerStatus.NotReviewed)]
    public void Each_check_says_whether_its_reviewer_is_the_projects_own_agent(string agent, long finished, string tree, ReviewerStatus status)
    {
        ReviewRequirement own = new(agent, ReviewRuleView.DefaultCondition, FromProject: true);

        ReviewerCheck check = ReviewCoverage.Check([own], Workflow(Review(5, finished, agentRoot: "project")), tree).Check.Reviewers.Single();

        (check.Status, check.FromProject).ShouldBe((status, true));
        ReviewCoverage.Check([own with { FromProject = false }], Workflow(Review(5, finished)), tree).Check.Reviewers.Single().FromProject.ShouldBeFalse();
    }

    [Fact]
    public void Pass_with_comments_meets_the_default_rule() =>
        ReviewCoverage.Check(DefaultRule, Workflow(Review(5, 8, "pass_with_comments")), Reviewed).Check.Met.ShouldBeTrue();

    [Fact]
    public void A_block_does_not_pass()
    {
        ReviewCheck check = ReviewCoverage.Check(DefaultRule, Workflow(Review(5, 8, "block")), Reviewed).Check;

        check.Met.ShouldBeFalse();
        check.Reviewers.Single().Status.ShouldBe(ReviewerStatus.DidNotPass);
    }

    [Fact]
    public void A_change_after_the_review_voids_it()
    {
        ReviewCheck check = ReviewCoverage.Check(DefaultRule, Workflow(Review(5, 8), Row(3, 12, Changed)), Changed).Check;

        check.Met.ShouldBeFalse();
        check.Reviewers.Single().Status.ShouldBe(ReviewerStatus.ChangedSinceReview);
    }

    [Fact]
    public void A_change_not_yet_snapshotted_voids_it_by_the_tree_now() =>
        ReviewCoverage.Check(DefaultRule, Workflow(Review(5, 8)), Changed).Check.Reviewers.Single().Status.ShouldBe(ReviewerStatus.ChangedSinceReview);

    [Fact]
    public void A_change_put_back_still_voids_the_review()
    {
        ReviewCheck check = ReviewCoverage.Check(DefaultRule, Workflow(Review(5, 8), Row(3, 12, Changed), Row(4, 15, Reviewed)), Reviewed).Check;

        check.Met.ShouldBeFalse();
    }

    [Fact]
    public void A_snapshot_that_failed_since_the_reviewed_tree_voids_it()
    {
        ReviewHistory history = Workflow(Review(5, 8)) with { FailedSnapshotSeqs = [6] };

        ReviewCoverage.Check(DefaultRule, history, Reviewed).Check.Met.ShouldBeFalse();
    }

    [Fact]
    public void With_no_snapshot_after_the_review_nothing_is_known_and_it_does_not_cover()
    {
        ReviewHistory history = new([Review(5, 8)], [Row(0, 1, "tree-base", SnapshotKinds.Baseline), Row(1, 4, Reviewed)], []);

        ReviewCoverage.Check(DefaultRule, history, Reviewed).Check.Met.ShouldBeFalse();
    }

    /// <summary>The step was sent everything in the execution that ended at 8, and passed when it went on in that session, from 10 to 14.</summary>
    [Theory]
    [InlineData(false, ReviewerStatus.ChangedSinceReview)]
    [InlineData(true, ReviewerStatus.Passed)]
    public void A_review_that_went_on_in_its_session_needs_a_snapshot_after_it_finished_too(bool after, ReviewerStatus status)
    {
        ReviewHistory history = Workflow(Review(10, 14) with { InputSeq = 8 }, after ? [Row(3, 15, Reviewed, SnapshotKinds.AfterTurn)] : []);

        ReviewCoverage.Check(DefaultRule, history, Reviewed).Check.Reviewers.Single().Status.ShouldBe(status);
    }

    [Fact]
    public void A_newer_review_that_did_not_pass_outweighs_an_older_pass()
    {
        ReviewHistory history = new(
            [Review(5, 8), Review(10, 11, "block")],
            [Row(0, 1, "tree-base", SnapshotKinds.Baseline), Row(1, 4, Reviewed), Row(2, 9, Reviewed, SnapshotKinds.AfterTurn), Row(3, 12, Reviewed, SnapshotKinds.AfterTurn)],
            []);

        ReviewCoverage.Check(DefaultRule, history, Reviewed).Check.Reviewers.Single().Status.ShouldBe(ReviewerStatus.DidNotPass);
    }

    /// <summary>ADR 0065, point 4: what the newest review's session was given isn't known, and it speaks for the reviewer all the same.</summary>
    [Fact]
    public void An_older_pass_does_not_count_in_place_of_a_newer_review_that_can_not()
    {
        ReviewHistory history = new(
            [Review(5, 8), Review(10, 11, "block") with { InputSeq = null }],
            [Row(0, 1, "tree-base", SnapshotKinds.Baseline), Row(1, 4, Reviewed), Row(2, 9, Reviewed, SnapshotKinds.AfterTurn), Row(3, 12, Reviewed, SnapshotKinds.AfterTurn)],
            []);

        ReviewCoverage.Check(DefaultRule, history, Reviewed).Check.Reviewers.Single().Status.ShouldBe(ReviewerStatus.NotReviewed);
    }

    [Fact]
    public void A_one_agent_turn_after_the_first_is_not_a_fresh_session()
    {
        ReviewCheck check = ReviewCoverage.Check(DefaultRule, Workflow(Review(5, 8, step: null, fresh: false)), Reviewed).Check;

        check.Reviewers.Single().Status.ShouldBe(ReviewerStatus.NotReviewed);
    }

    [Fact]
    public void A_review_that_failed_or_was_stopped_is_no_review() =>
        ReviewCoverage.Check(DefaultRule, Workflow(Review(5, 8, outcome: StepOutcomes.Interrupted)), Reviewed).Check.Reviewers.Single().Status.ShouldBe(ReviewerStatus.NotReviewed);

    [Fact]
    public void Another_agent_is_not_the_rules_reviewer() =>
        ReviewCoverage.Check(DefaultRule, Workflow(Review(5, 8, agent: "developer")), Reviewed).Check.Met.ShouldBeFalse();

    [Fact]
    public void Every_reviewer_of_the_rule_must_pass()
    {
        IReadOnlyList<ReviewRequirement> rule = [.. DefaultRule, new("security", "verdict == \"pass\"")];

        ReviewCheck check = ReviewCoverage.Check(rule, Workflow(Review(5, 8)), Reviewed).Check;

        check.Met.ShouldBeFalse();
        check.Reviewers.Select(reviewer => reviewer.Status).ShouldBe([ReviewerStatus.Passed, ReviewerStatus.NotReviewed]);
    }

    [Fact]
    public void A_rule_that_cannot_be_read_is_not_met()
    {
        ReviewCheck check = ReviewCoverage.Check(rule: null, Workflow(Review(5, 8)), Reviewed).Check;

        check.Met.ShouldBeFalse();
        check.RuleProblem.ShouldNotBeNull();
    }

    [Theory]
    [InlineData("""verdict in ["pass", "pass_with_comments"]""", true)]
    [InlineData("""verdict == "block" """, false)]
    [InlineData("""summary != "" """, true)]
    public void The_condition_reads_the_reviewers_own_fields(string condition, bool met)
    {
        IReadOnlyList<ReviewRequirement> rule = [new("reviewer", condition)];

        ReviewCoverage.Check(rule, Workflow(Review(5, 8)), Reviewed).Check.Met.ShouldBe(met);
    }

    [Theory]
    [InlineData("home", "home", false, true)]
    [InlineData("saffron", "saffron", false, true)]
    [InlineData("home", null, false, true)]
    [InlineData("project", "home", false, false)]
    [InlineData("home", "project", false, false)]
    [InlineData(null, "home", false, false)]
    [InlineData("elsewhere", "home", false, false)]
    [InlineData("project", "project", true, true)]
    [InlineData("project", null, true, true)]
    [InlineData("home", "home", true, false)]
    public void A_review_is_trusted_only_from_the_home_or_saffron_root_unless_the_rule_names_the_projects_agent(
        string? agentRoot, string? workflowRoot, bool fromProject, bool trusted)
    {
        // ADR 0063, point 11.
        ReviewCoverage.Trusted(new ReviewRequirement("reviewer", "verdict == \"pass\"", fromProject), Review(5, 8, agentRoot: agentRoot, workflowRoot: workflowRoot))
            .ShouldBe(trusted);
    }

    [Fact]
    public void An_untrusted_pass_is_named_not_trusted_and_does_not_meet_the_rule()
    {
        (ReviewCheck check, _) = ReviewCoverage.Check(DefaultRule, Workflow(Review(5, 8, agentRoot: "project")), Reviewed);

        (check.Met, check.Reviewers.Single().Status).ShouldBe((false, ReviewerStatus.NotTrusted));
    }

    [Fact]
    public void A_trusted_pass_counts_though_an_untrusted_one_ran_after_it()
    {
        ReviewHistory history = Workflow(Review(5, 8));
        history = history with { Executions = [.. history.Executions, Review(9, 9, verdict: "block", agentRoot: "project")] };

        ReviewCoverage.Check(DefaultRule, history, Reviewed).Check.Met.ShouldBeTrue();
    }
}
