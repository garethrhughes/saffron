using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using Saffron.Contracts.Threads;

namespace Saffron.UI.Threads;

/// <summary>
/// A workflow step's header row (feature 0013, section 6; Main.dc.html, "Step 1 · architect · opus · Handed off"): "Step N",
/// the agent, its model, a rule, and the step's outcome, which changes in place as the step ends, fails or runs again.
/// </summary>
public sealed partial class StepHeaderRow(StepHeaderItem item) : TranscriptRow(item.Seq)
{
    public string StepText { get; } = WorkflowSentences.Step(item.Number);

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
    [NotifyPropertyChangedFor(nameof(OutcomeText), nameof(HasOutcome), nameof(IsFailed), nameof(ShowsWorking), nameof(AccessibleName))]
    public partial StepOutcome Outcome { get; private set; } = item.Outcome;

    /// <summary>"Handed off", "Done" or "Failed"; empty while the step runs.</summary>
    public string OutcomeText => WorkflowSentences.Outcome(Outcome);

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
        if (now.Outcome == Outcome)
        {
            return false;
        }

        Outcome = now.Outcome;
        return true;
    }
}

/// <summary>The words of a workflow in the thread and the agent chip (feature 0013, sections 5 and 6).</summary>
public static class WorkflowSentences
{
    /// <summary>The agent chip list's heading over the workflows (section 5; its look is DQ-124's).</summary>
    public const string Workflows = "Workflows";

    /// <summary>The model chip of a chosen workflow: each step runs its own agent's model.</summary>
    public const string PerStep = "per step";

    public const string HandedOff = "Handed off";

    public const string Done = "Done";

    public const string Failed = "Failed";

    /// <summary>
    /// The line under the chips when a chosen workflow could not be started, or can no longer be chosen. Placeholder,
    /// designer question DQ-151.
    /// </summary>
    public static string Refused(string reason) => $"The workflow could not be started: {reason}";

    /// <summary>The line under the chips when the chosen agent or workflow is no longer listed. Placeholder, designer question DQ-152.</summary>
    public static string Gone(string title) => $"{title} is no longer in this list.";

    /// <summary>The event log's arrow between a handoff's two step ids.</summary>
    public const string HandoffArrow = " → ";

    public static string Step(int number) => string.Create(CultureInfo.InvariantCulture, $"Step {number}");

    public static string Outcome(StepOutcome outcome) => outcome switch
    {
        StepOutcome.HandedOff => HandedOff,
        StepOutcome.Done => Done,
        StepOutcome.Failed => Failed,
        _ => string.Empty,
    };
}
