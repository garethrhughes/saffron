using Saffron.Contracts.Commits;
using Saffron.Core.Threads;

namespace Saffron.Core.Commits;

/// <summary>
/// The steps-ran summary (feature 0020, AC-7; proposal 0003, C; ADR 0058 point 10): which steps ran on the changes a commit takes, and
/// how. A reviewer the rule names that never ran comes first; then each step, by its workflow step id or, in a one-agent thread, its
/// agent's name, in the order it first ran, its newest run speaking for it. Only what started after the thread's last commit
/// (<c>since</c>, that commit's event) is listed: a second commit's changes are not the first's (decided on record, DQ-223). Pure.
/// Names only: never a step's output.
/// </summary>
internal static class StepsRan
{
    public static IReadOnlyList<StepRan> Summarise(ReviewCheck check, ReviewHistory history, string tree, long since = 0)
    {
        ArgumentNullException.ThrowIfNull(check);
        ArgumentNullException.ThrowIfNull(history);
        List<StepRan> steps = [];
        ReviewerExecution[] sinceCommit = [.. history.Executions.Where(execution => execution.StartedSeq > since)];
        HashSet<string> ranAgents = [.. sinceCommit.Select(execution => execution.Agent)];
        foreach (ReviewerCheck reviewer in check.Reviewers)
        {
            if (reviewer.Status == ReviewerStatus.NotReviewed && !ranAgents.Contains(reviewer.Agent))
            {
                steps.Add(new StepRan(reviewer.Agent, StepRanStatus.NotRun));
            }
        }

        IEnumerable<IGrouping<string, ReviewerExecution>> byStep = sinceCommit
            .Where(execution => execution.Outcome != StepOutcomes.OutputInvalid)
            .OrderBy(execution => execution.StartedSeq)
            .GroupBy(execution => execution.Step ?? execution.Agent, StringComparer.Ordinal);
        foreach (IGrouping<string, ReviewerExecution> step in byStep)
        {
            ReviewerExecution newest = step.MaxBy(execution => execution.FinishedSeq)!;
            StepRanStatus status = newest.Outcome != StepOutcomes.Completed ? StepRanStatus.Failed
                : OnTree(newest, history, tree) ? StepRanStatus.Ran
                : StepRanStatus.ChangedSince;
            steps.Add(new StepRan(step.Key, status));
        }

        return steps;
    }

    /// <summary>
    /// The folder was <paramref name="tree"/> when the step finished and has been since: every snapshot written after it holds that tree,
    /// one at least, and none failed since. A step that changed the files (a developer) is judged on what it left; one that only read
    /// them (a reviewer) on what it read.
    /// </summary>
    private static bool OnTree(ReviewerExecution execution, ReviewHistory history, string tree)
    {
        string[] trees = [.. history.Rows.Where(row => row.EventSeq > execution.FinishedSeq).Select(row => row.TreeId)];
        return trees.Length > 0 && trees.All(after => string.Equals(after, tree, StringComparison.Ordinal))
            && !history.FailedSnapshotSeqs.Any(seq => seq > execution.FinishedSeq);
    }
}
