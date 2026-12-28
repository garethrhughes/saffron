using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using Saffron.Contracts.Threads;
using Saffron.UI.Selecting;

namespace Saffron.UI.Threads;

/// <summary>
/// A workflow step's header row (feature 0013, section 6; Main.dc.html, "Step 1 · architect · opus · Handed off"): "Step N",
/// the agent, its model, a rule, and the step's outcome, which changes in place as the step ends, fails or runs again.
/// </summary>
public sealed partial class StepHeaderRow(StepHeaderItem item) : TranscriptRow(item.Seq)
{
    internal override bool HasText => true;

    internal override bool IsTextFixed => false;

    internal override RowText TextAt(double width) => DividerTexts.Of(this, width);

    /// <summary>"Step N", or in a loop "Step N · round R" (feature 0016, section 4; WsRounds.dc.html).</summary>
    public string StepText { get; } = WorkflowSentences.Step(item.Number, item.Round);

    /// <summary>The loop round the step ran in; null outside a loop (feature 0016, section 4).</summary>
    public int? Round { get; } = item.Round;

    /// <summary>Which run of its loop the step ran in (<see cref="StepHeaderItem.Loop"/>): a fold of rounds holds one run's.</summary>
    public string? Loop { get; } = item.Loop;

    /// <summary>"Step N" as drawn: in capitals, as the frame's <c>text-transform: uppercase</c> (the backend does not transform text).</summary>
    public string StepLabel => StepText.ToUpperInvariant();

    public string Agent { get; } = item.Agent;

    public string Model { get; } = item.Model;

    public bool HasModel => Model.Length > 0;

    /// <summary>
    /// True for the newest step's header while the thread is Working and the step has no outcome: the frame's "● Working"
    /// (Main.dc.html, the developer's step). A step with no outcome in a thread that is not working shows nothing (section 6).
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsWorking), nameof(AccessibleName))]
    public partial bool IsRunning { get; set; }

    /// <summary>The dot and "Working" are drawn: the step runs and has not ended.</summary>
    public bool ShowsWorking => IsRunning && Outcome == StepOutcome.None;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(OutcomeText), nameof(OutcomeWord), nameof(HasOutcome), nameof(IsFailed), nameof(ShowsWorking), nameof(AccessibleName))]
    public partial StepOutcome Outcome { get; private set; } = item.Outcome;

    /// <summary>Feature 0028, AC-6: why the loop this step's round ended stopped without its condition met; null for none.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(OutcomeText), nameof(LoopEndText), nameof(AccessibleName))]
    public partial LoopEndReason? LoopEnd { get; private set; } = item.LoopEnd;

    /// <summary>"Handed off", "Done" or "Failed"; empty while the step runs. With why its loop stopped, when it did.</summary>
    public string OutcomeText => WorkflowSentences.Outcome(Outcome, LoopEnd);

    /// <summary>The outcome alone, in its colour.</summary>
    public string OutcomeWord => WorkflowSentences.Outcome(Outcome);

    /// <summary>"· loop stopped: no change", drawn after the outcome in <c>text-secondary</c> (LoopsAndStages, DQ-236); empty for none.</summary>
    public string LoopEndText => WorkflowSentences.LoopEnd(LoopEnd) is { } why ? "· " + why : string.Empty;

    public bool HasOutcome => Outcome != StepOutcome.None;

    /// <summary>Failed is drawn in <c>danger</c> after the cross; Handed off and Done in <c>ok</c> after the check.</summary>
    public bool IsFailed => Outcome == StepOutcome.Failed;

    /// <summary>What a screen reader says for the row: "Step 1, architect, opus, Handed off", or "…, Working" while it runs.</summary>
    public string AccessibleName =>
        string.Join(", ", new[] { StepText, Agent, Model, ShowsWorking ? RunSentences.Working : OutcomeText }.Where(part => part.Length > 0));

    /// <summary>What is announced when the step ends: "Step 1, architect, Handed off" (review of 1e03c80, item 4).</summary>
    public string Announcement => string.Join(", ", StepText, Agent, OutcomeText);

    /// <summary>Takes the step's new outcome. True when it changed.</summary>
    public bool Update(StepHeaderItem now)
    {
        ArgumentNullException.ThrowIfNull(now);
        if (now.Outcome == Outcome && now.LoopEnd == LoopEnd)
        {
            return false;
        }

        Outcome = now.Outcome;
        LoopEnd = now.LoopEnd;
        return true;
    }
}

/// <summary>The words of a workflow in the thread and the agent chip (feature 0013, sections 5 and 6).</summary>
public static class WorkflowSentences
{
    /// <summary>The agent chip list's heading over the workflows, under a divider after the agents (DQ-124, WorkflowRows).</summary>
    public const string Workflows = "Workflows";

    /// <summary>The model chip of a chosen workflow: each step runs its own agent's model.</summary>
    public const string PerStep = "per step";

    /// <summary>The "per step" chip's tooltip (DQ-124).</summary>
    public const string PerStepTooltip = "Each step uses its agent's model";

    /// <summary>The arrow between a workflow row's agents, its second line (DQ-124): "architect → developer → reviewer".</summary>
    public const string StepArrow = " → ";

    /// <summary>The most agents a workflow row's second line names before "+K more" (infosec L-2, feature 0015).</summary>
    public const int ShownStepAgents = 6;

    /// <summary>
    /// A workflow row's second line (DQ-124): its steps' agents joined by arrows; past <see cref="ShownStepAgents"/>, the
    /// first of them and "+K more", so a file of hundreds of steps never makes a row of thousands of characters (infosec
    /// L-2). The row's "N steps" keeps the full count.
    /// </summary>
    public static string StepAgents(IReadOnlyList<string> agents)
    {
        ArgumentNullException.ThrowIfNull(agents);
        return agents.Count <= ShownStepAgents
            ? string.Join(StepArrow, agents)
            : string.Join(StepArrow, agents.Take(ShownStepAgents)) + string.Create(CultureInfo.InvariantCulture, $" +{agents.Count - ShownStepAgents} more");
    }

    public const string HandedOff = "Handed off";

    public const string Done = "Done";

    public const string Failed = "Failed";

    /// <summary>The line under the chips when a chosen workflow could not be started, or can no longer be chosen (DQ-151).</summary>
    public static string Refused(string reason) => "The workflow couldn't be started: " + RefusalReason.AfterColon(reason);

    /// <summary>"N steps" at a workflow row's end (DQ-124), "1 step" for one.</summary>
    public static string Steps(int count) => count == 1 ? "1 step" : string.Create(CultureInfo.InvariantCulture, $"{count} steps");

    /// <summary>The line under the chips when the chosen agent or workflow is no longer listed (DQ-152, as built).</summary>
    public static string Gone(string title) => $"{title} is no longer in this list.";

    /// <summary>The event log's arrow between a handoff's two step ids.</summary>
    public const string HandoffArrow = " → ";

    /// <summary>
    /// A loop's earlier rounds folded into one row (WsRounds: "Rounds 1 and 2"): "Round 1", "Rounds 1 and 2", "Rounds 1 to 3".
    /// PLACEHOLDER (DQ-175): the frame follows it with the rounds' own summary, which a workflow does not give.
    /// </summary>
    public static string EarlierRounds(int lastRound) => lastRound switch
    {
        <= 1 => "Round 1",
        2 => "Rounds 1 and 2",
        _ => string.Create(CultureInfo.InvariantCulture, $"Rounds 1 to {lastRound}"),
    };

    /// <summary>The folded row's count at its right (WsRounds: "2 rounds").</summary>
    public static string RoundCount(int rounds) =>
        string.Create(CultureInfo.InvariantCulture, $"{rounds} {(rounds == 1 ? "round" : "rounds")}");

    /// <summary>The folded row's accessible name, which says whether its rounds show.</summary>
    public static string EarlierRoundsName(int lastRound, bool shown) => $"{EarlierRounds(lastRound)}, {(shown ? "shown" : "folded")}";

    public static string Step(int number, int? round = null) => round is int inLoop
        ? string.Create(CultureInfo.InvariantCulture, $"Step {number} · round {inLoop}")
        : string.Create(CultureInfo.InvariantCulture, $"Step {number}");

    public static string Outcome(StepOutcome outcome) => outcome switch
    {
        StepOutcome.HandedOff => HandedOff,
        StepOutcome.Done => Done,
        StepOutcome.Failed => Failed,
        _ => string.Empty,
    };

    /// <summary>
    /// Feature 0028, AC-6: the outcome and, when the step's loop stopped without its condition met, why: "Done · loop
    /// stopped: no change". The words are DQ-236's, as built.
    /// </summary>
    public static string Outcome(StepOutcome outcome, LoopEndReason? loopEnd)
    {
        string text = Outcome(outcome);
        string? why = LoopEnd(loopEnd);
        return why is null ? text : text.Length == 0 ? why : text + " · " + why;
    }

    /// <summary>Why a step's loop stopped without its condition met; null when it did not.</summary>
    public static string? LoopEnd(LoopEndReason? loopEnd) => loopEnd switch
    {
        LoopEndReason.Unchanged => "loop stopped: no change",
        LoopEndReason.Blocked => "loop stopped: blocked",
        LoopEndReason.Rounds => "loop stopped: rounds used",
        _ => null,
    };
}
