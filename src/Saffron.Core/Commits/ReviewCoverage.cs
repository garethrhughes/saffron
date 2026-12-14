using System.Text.Json;
using Saffron.Contracts.Commits;
using Saffron.Core.Storage;

namespace Saffron.Core.Commits;

/// <summary>One reviewer execution in a thread, from its <c>step_started</c> and <c>step_finished</c>.</summary>
/// <param name="Fresh">
/// It ran in a session of its own (ADR 0052): a workflow step always does; a one-agent thread's turn only when it is the thread's
/// first (a reply asked for again is the same turn).
/// </param>
internal sealed record ReviewerExecution(
    string Id, string Agent, string? Step, long StartedSeq, long FinishedSeq, string Outcome, JsonElement? Output, DateTimeOffset At, bool Fresh);

/// <summary>The thread's history, as far as a review's coverage needs it.</summary>
/// <param name="Rows">The written snapshots, in order.</param>
/// <param name="FailedSnapshotSeqs">The seq of each <c>snapshot</c> event that failed: what the folder was then is not known.</param>
internal sealed record ReviewHistory(IReadOnlyList<ReviewerExecution> Executions, IReadOnlyList<SnapshotRecord> Rows, IReadOnlyList<long> FailedSnapshotSeqs);

/// <summary>
/// Whether a project's review rule is met for a tree (feature 0020, AC-2; ADR 0052). Pure. A reviewer's newest execution in the
/// thread speaks for it: it covers the tree when it completed, ran fresh, what it returned meets its condition, and the tree it
/// reviewed is the tree now, with no snapshot since that shows anything else. Anything not known (a snapshot that failed, no
/// snapshot after the review) is not covered: a false "not met" is safe, a false "met" is not.
/// </summary>
internal static class ReviewCoverage
{
    /// <summary>The rule checked for <paramref name="tree"/>. A null rule is one that could not be read: it is not met.</summary>
    public static (ReviewCheck Check, IReadOnlyList<ReviewerExecution> Covering) Check(IReadOnlyList<ReviewRequirement>? rule, ReviewHistory history, string tree)
    {
        ArgumentNullException.ThrowIfNull(history);
        ArgumentNullException.ThrowIfNull(tree);
        if (rule is null)
        {
            return (new ReviewCheck(Met: false, [], "This project's review rule can't be read, so no commit meets it."), []);
        }

        List<ReviewerCheck> checks = [];
        List<ReviewerExecution> covering = [];
        foreach (ReviewRequirement requirement in rule)
        {
            (ReviewerCheck check, ReviewerExecution? by) = CheckOne(requirement, history, tree);
            checks.Add(check);
            if (by is not null)
            {
                covering.Add(by);
            }
        }

        bool met = checks.Count > 0 && checks.TrueForAll(check => check.Status == ReviewerStatus.Passed);
        return (new ReviewCheck(met, checks), met ? covering : []);
    }

    private static (ReviewerCheck Check, ReviewerExecution? By) CheckOne(ReviewRequirement requirement, ReviewHistory history, string tree)
    {
        ReviewerExecution? newest = history.Executions
            .Where(execution => execution.Agent == requirement.Agent && execution.Fresh && execution.Outcome == Threads.StepOutcomes.Completed)
            .MaxBy(execution => execution.FinishedSeq);
        if (newest is null)
        {
            return (new ReviewerCheck(requirement.Agent, requirement.Condition, ReviewerStatus.NotReviewed, Review: null), null);
        }

        ReviewRef review = new(newest.Id, newest.Step, newest.At);
        if (ReviewedTree(newest, history) != tree)
        {
            return (new ReviewerCheck(requirement.Agent, requirement.Condition, ReviewerStatus.ChangedSinceReview, review), null);
        }

        bool meets = ReviewRequirements.Parse(requirement, out _) is { } condition && ReviewRequirements.Meets(condition, newest.Output);
        return meets
            ? (new ReviewerCheck(requirement.Agent, requirement.Condition, ReviewerStatus.Passed, review), newest)
            : (new ReviewerCheck(requirement.Agent, requirement.Condition, ReviewerStatus.DidNotPass, review), null);
    }

    /// <summary>
    /// The tree the execution reviewed, when it is still the thread's: the newest snapshot written before it finished (its own
    /// step's, or the one before when the folder had not changed), every snapshot written since holding the same tree, one at
    /// least, and none failing since. Null otherwise.
    /// </summary>
    internal static string? ReviewedTree(ReviewerExecution execution, ReviewHistory history)
    {
        SnapshotRecord? before = history.Rows.Where(row => row.EventSeq < execution.FinishedSeq).MaxBy(row => row.EventSeq);
        if (before is null)
        {
            return null;
        }

        SnapshotRecord[] after = [.. history.Rows.Where(row => row.EventSeq > execution.FinishedSeq)];
        if (after.Length == 0 || after.Any(row => row.TreeId != before.TreeId))
        {
            return null;
        }

        return history.FailedSnapshotSeqs.Any(seq => seq > before.EventSeq) ? null : before.TreeId;
    }
}
