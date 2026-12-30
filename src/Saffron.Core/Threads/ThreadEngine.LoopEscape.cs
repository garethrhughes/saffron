using Microsoft.Extensions.Logging;
using Saffron.Contracts.Threads;
using Saffron.Core.Changes;
using Saffron.Core.Definitions;
using Saffron.Core.Git;
using Saffron.Core.Workflows;

namespace Saffron.Core.Threads;

/// <summary>
/// Feature 0028 (ADR 0069): a loop that is stuck ends as one whose rounds ran out, through the same question and failure, with
/// its reason. A round is measured just before the walk that ends it: the thread's diff as the round left it, as the id of
/// the tree Saffron captures (the diff from the fixed baseline is a function of that tree), so no diff text is read or kept.
/// </summary>
internal sealed partial class ThreadEngine
{
    /// <summary>The error event's code when a loop that fails ended because a round changed nothing.</summary>
    private const string LoopUnchangedCode = "loop_unchanged";

    /// <summary>The error event's code when a loop that fails ended because an agent said it is blocked.</summary>
    private const string AgentBlockedCode = "agent_blocked";

    /// <summary>The word a <c>condition</c> or <c>request</c> event stores for <paramref name="ended"/>.</summary>
    private static string EndedWord(LoopEndReason ended) => ended switch
    {
        LoopEndReason.Unchanged => "unchanged",
        LoopEndReason.Blocked => "blocked",
        _ => "rounds",
    };

    /// <summary>A stored word read back; null for none or one this build does not know.</summary>
    private static LoopEndReason? EndedOf(string? word) => word switch
    {
        "unchanged" => LoopEndReason.Unchanged,
        "blocked" => LoopEndReason.Blocked,
        "rounds" => LoopEndReason.Rounds,
        _ => null,
    };

    /// <summary>The code a loop that fails is failed with, by why it ended.</summary>
    private static string FailedLoopCode(ThreadWorkflow? workflow) => workflow?.LoopEnd switch
    {
        LoopEndReason.Unchanged => LoopUnchangedCode,
        LoopEndReason.Blocked => AgentBlockedCode,
        _ => RoundsExhaustedCode,
    };

    /// <summary>What the blocked step said, as the rounds card shows it: cut, hidden characters as codes, and its gaps folded, as it stands over the card's own sentence and buttons (DQ-236). Null for no blocked step.</summary>
    private static MarkedText? BlockedText(ThreadWorkflow workflow) =>
        workflow.BlockedBy is string step && workflow.Outputs.TryGetValue(step, out System.Text.Json.JsonElement output) && BlockedField.Of(output) is string said
            ? Text.ServerText.ForCard(said)
            : null;

    /// <summary>
    /// Sets the thread's <see cref="ThreadWorkflow.RoundDiff"/> for the walk <paramref name="dry"/> takes, when that walk ends a
    /// round of a loop whose condition is not met, or whose check may run again before it ends (feature 0051, AC-15): the tree Saffron captures of the thread's folder, <see cref="string.Empty"/>
    /// for a thread with none, or null when the capture failed or ran past its budget (the round is then not judged).
    /// </summary>
    private async Task MeasureRoundAsync(ThreadEntry entry, Func<ThreadWorkflow, Walk?> dry, CancellationToken cancellationToken)
    {
        SnapshotPlace? place;
        lock (entry.Gate)
        {
            if (entry.Workflow is not ThreadWorkflow workflow)
            {
                return;
            }

            workflow.RoundDiff = null;
            workflow.CheckTree = null;
            if (dry(workflow) is not Walk walk || !walk.Events.OfType<ConditionEvaluated>().Any(condition =>
                condition is { Kind: WorkflowWalker.UntilKind, Result: false } or { CheckAgain: true } or { CheckPassedOver: not null }))
            {
                return;
            }

            place = PlaceOf(entry);
            if (place is null)
            {
                // The Scratchpad has no diff; a project folder Saffron cannot snapshot has one it cannot see, so its round is
                // not judged rather than judged unchanged.
                workflow.RoundDiff = entry.Workspace is null or { Kind: WorkspaceKind.Scratchpad } ? string.Empty : null;
                return;
            }
        }

        TreeCapture? taken = await CaptureFolderAsync(entry, place, cancellationToken).ConfigureAwait(false);
        lock (entry.Gate)
        {
            if (entry.Workflow is ThreadWorkflow workflow)
            {
                workflow.RoundDiff = taken?.Tree;
                workflow.CheckTree = WholeTree(taken);
            }
        }
    }

    /// <summary>
    /// ADR 0069, amendment 2: sets <see cref="ThreadWorkflow.BlockedRoundChanged"/> when the agent step at the cursor, in a loop,
    /// returned <c>blocked</c> (<paramref name="returned"/>) and the folder is not as its round started. A thread with no folder,
    /// a round whose start was not seen, and a capture that failed all leave it false: the round then ends at once.
    /// </summary>
    private async Task MeasureBlockedRoundAsync(ThreadEntry entry, System.Text.Json.JsonElement returned, CancellationToken cancellationToken)
    {
        SnapshotPlace place;
        string started;
        lock (entry.Gate)
        {
            if (entry.Workflow is not ThreadWorkflow { Current: AgentBlock } workflow || string.IsNullOrWhiteSpace(BlockedField.Of(returned))
                || workflow.RoundStartTree() is not string tree || PlaceOf(entry) is not SnapshotPlace found)
            {
                return;
            }

            (place, started) = (found, tree);
        }

        string? now = await CaptureRoundAsync(entry, place, cancellationToken).ConfigureAwait(false);
        lock (entry.Gate)
        {
            if (entry.Workflow is ThreadWorkflow workflow)
            {
                workflow.BlockedRoundChanged = now is not null && !string.Equals(now, started, StringComparison.Ordinal);
            }
        }
    }

    /// <summary>The id of the tree of the thread's folder now, or null when it could not be captured within the after-turn budget.</summary>
    private async Task<string?> CaptureRoundAsync(ThreadEntry entry, SnapshotPlace place, CancellationToken cancellationToken) =>
        (await CaptureFolderAsync(entry, place, cancellationToken).ConfigureAwait(false))?.Tree;

    /// <summary>The tree's id as what a check ran on (feature 0051, AC-15): only when nothing is left out of it, as a change of that wouldn't be seen.</summary>
    private static string? WholeTree(TreeCapture? taken) => taken is not null && taken.Skips == SnapshotSkips.None ? taken.Tree : null;

    private async Task<TreeCapture?> CaptureFolderAsync(ThreadEntry entry, SnapshotPlace place, CancellationToken cancellationToken)
    {
        using CancellationTokenSource budget = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        budget.CancelAfter(changes.AfterTurnBudget);
        try
        {
            await entry.SnapshotGate.WaitAsync(budget.Token).ConfigureAwait(false);
            try
            {
                return await git.CaptureTreeAsync(place, budget.Token).ConfigureAwait(false);
            }
            finally
            {
                entry.SnapshotGate.Release();
            }
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            RoundNotMeasured(logger, "timeout");
            return null;
        }
        catch (GitOperationException failure)
        {
            RoundNotMeasured(logger, failure.Code);
            return null;
        }
    }

    /// <summary>Marks the latest step header with why the loop ended, and posts it. Under the thread's lock.</summary>
    private static void MarkLoopEnd(ThreadEntry entry, LoopEndReason? ended)
    {
        if (ended is LoopEndReason reason && entry.Workflow is { Header: StepHeaderItem header } workflow && header.LoopEnd != reason)
        {
            workflow.Header = header with { LoopEnd = reason };
            Post(entry, new ItemReplaced(workflow.Header));
        }
    }

    // Feature 0028: a code only; never a path, a file or a diff.
    [LoggerMessage(EventId = 1132, Level = LogLevel.Warning, Message = "A workflow round was not measured, so it is not judged unchanged: {Code}")]
    private static partial void RoundNotMeasured(ILogger logger, string code);
}
