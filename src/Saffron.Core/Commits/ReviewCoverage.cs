using System.Text.Json;
using Saffron.Contracts.Commits;
using Saffron.Core.Storage;

namespace Saffron.Core.Commits;

/// <summary>One reviewer execution in a thread, from its <c>step_started</c> and <c>step_finished</c>.</summary>
/// <param name="Fresh">
/// A workflow step, whose <see cref="InputSeq"/> says what its session had; a one-agent thread's turn only when it is the thread's first (a
/// reply asked for again is the same turn).
/// </param>
/// <param name="AgentRoot">The root its agent was copied from (<c>project</c>, <c>home</c>, <c>saffron</c>); null when not known.</param>
/// <param name="WorkflowRoot">The root its workflow was copied from; null for a one-agent thread.</param>
internal sealed record ReviewerExecution(
    string Id, string Agent, string? Step, long StartedSeq, long FinishedSeq, string Outcome, JsonElement? Output, DateTimeOffset At, bool Fresh,
    string? AgentRoot = null, string? WorkflowRoot = null)
{
    /// <summary>
    /// ADR 0065, point 4: the end of the execution in which its session was last sent all the step is given: its own, or for one that went
    /// on in its session with only words, an earlier one's. Null when that is not known.
    /// </summary>
    public long? InputSeq { get; init; } = FinishedSeq;
}

/// <summary>The thread's history, as far as a review's coverage needs it.</summary>
/// <param name="Rows">The written snapshots, in order.</param>
/// <param name="FailedSnapshotSeqs">The seq of each <c>snapshot</c> event that failed: what the folder was then is not known.</param>
internal sealed record ReviewHistory(IReadOnlyList<ReviewerExecution> Executions, IReadOnlyList<SnapshotRecord> Rows, IReadOnlyList<long> FailedSnapshotSeqs);

/// <summary>
/// Whether a project's review rule is met for a tree (feature 0020, AC-2; ADR 0052). Pure. A reviewer's newest execution in the
/// thread speaks for it: it covers the tree when it completed, what it returned meets its condition, and the tree its session was given
/// everything on is the tree now, with no snapshot since that shows anything else. Anything not known (a snapshot that failed, no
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
        List<ReviewerExecution> reviews = [.. history.Executions
            .Where(execution => execution.Agent == requirement.Agent && execution.Fresh && execution.Outcome == Threads.StepOutcomes.Completed)];
        ReviewerExecution? newest = reviews.Where(execution => Trusted(requirement, execution)).MaxBy(execution => execution.FinishedSeq);
        if (newest is null)
        {
            // A review from a root the rule does not trust is named, so the panel can say why it does not count.
            return reviews.MaxBy(execution => execution.FinishedSeq) is { } untrusted
                ? (new ReviewerCheck(requirement.Agent, requirement.Condition, ReviewerStatus.NotTrusted, new ReviewRef(untrusted.Id, untrusted.Step, untrusted.At)), null)
                : (new ReviewerCheck(requirement.Agent, requirement.Condition, ReviewerStatus.NotReviewed, Review: null), null);
        }

        if (newest.InputSeq is null)
        {
            // It speaks for the reviewer all the same: an older pass doesn't count in its place.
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
    /// Whether <paramref name="execution"/> may speak for <paramref name="requirement"/> (ADR 0063, point 11): its agent and its
    /// workflow both from the home folder or Saffron's own root, so a repository cannot ship a reviewer that always passes, nor a
    /// workflow that feeds the user's reviewer what to say. Only a rule the user wrote naming the project's agent counts that one,
    /// in any workflow. A root not known (an event written before roots were recorded) is not trusted.
    /// </summary>
    internal static bool Trusted(ReviewRequirement requirement, ReviewerExecution execution) =>
        requirement.FromProject
            ? execution.AgentRoot == Threads.ThreadEngine.RootProject
            : IsTrustedRoot(execution.AgentRoot) && (execution.WorkflowRoot is null || IsTrustedRoot(execution.WorkflowRoot));

    private static bool IsTrustedRoot(string? root) => root is Threads.ThreadEngine.RootHome or Threads.ThreadEngine.RootSaffron;

    /// <summary>
    /// The tree the execution reviewed, when it is still the thread's: the newest snapshot written before it finished (its own
    /// step's, or the one before when the folder had not changed), every snapshot written since holding the same tree, one at
    /// least after it finished, and none failing since. For one that went on in its session, from the execution that had the step's whole
    /// input (<see cref="ReviewerExecution.InputSeq"/>). Null otherwise.
    /// </summary>
    internal static string? ReviewedTree(ReviewerExecution execution, ReviewHistory history)
    {
        SnapshotRecord? before = history.Rows.Where(row => row.EventSeq < execution.InputSeq).MaxBy(row => row.EventSeq);
        if (before is null)
        {
            return null;
        }

        SnapshotRecord[] after = [.. history.Rows.Where(row => row.EventSeq > before.EventSeq)];
        if (!after.Any(row => row.EventSeq > execution.FinishedSeq) || after.Any(row => row.TreeId != before.TreeId))
        {
            return null;
        }

        return history.FailedSnapshotSeqs.Any(seq => seq > before.EventSeq) ? null : before.TreeId;
    }
}
