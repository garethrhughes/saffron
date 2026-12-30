using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using Saffron.Contracts.Threads;
using Saffron.UI.Controls;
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

    /// <summary>"Step N", or in a loop "Step N · round R" (feature 0016, section 4; WsRounds.dc.html); "Saffron" for its own search for the project's commands.</summary>
    public string StepText { get; } = item.Search is null ? WorkflowSentences.Step(item.Number, item.Round) : WorkflowSentences.Saffron;

    /// <summary>The loop round the step ran in; null outside a loop (feature 0016, section 4).</summary>
    public int? Round { get; } = item.Round;

    /// <summary>Which run of its loop the step ran in (<see cref="StepHeaderItem.Loop"/>): a fold of rounds holds one run's.</summary>
    public string? Loop { get; } = item.Loop;

    /// <summary>"Step N" as drawn: in capitals, as the frame's <c>text-transform: uppercase</c> (the backend does not transform text).</summary>
    public string StepLabel => StepText.ToUpperInvariant();

    public string Agent { get; } = item.Search is null ? item.Agent : WorkflowSentences.FindCommands;

    public string Model { get; } = item.Search is null ? item.Model : string.Empty;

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
    [NotifyPropertyChangedFor(nameof(OutcomeText), nameof(OutcomeWord), nameof(HasOutcome), nameof(IsFailed), nameof(ShowsWorking), nameof(AccessibleName), nameof(Note), nameof(OutcomeColourRole), nameof(Mark))]
    public partial StepOutcome Outcome { get; private set; } = item.Outcome;

    /// <summary>Feature 0028, AC-6: why the loop this step's round ended stopped without its condition met; null for none.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(OutcomeText), nameof(LoopEndText), nameof(AccessibleName))]
    public partial LoopEndReason? LoopEnd { get; private set; } = item.LoopEnd;

    /// <summary>The agent's own word for how its step ended (feature 0047, DQ-484), in place of "Handed off" and "Done"; null when it gave none that the workflow reads.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(OutcomeText), nameof(OutcomeWord), nameof(AccessibleName), nameof(OutcomeColourRole), nameof(Mark))]
    private partial StepWord? Word { get; set; } = item.Word;

    // "Failed" is Saffron's alone, and a step that runs again has ended with nothing yet.
    private StepWord? Said => Outcome is StepOutcome.HandedOff or StepOutcome.Done ? Word : null;

    /// <summary>How many of the project's commands Saffron's own search found, once it ended with an answer (CommandRows, DQ-239); null otherwise, and for any other step.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(OutcomeText), nameof(OutcomeWord), nameof(AccessibleName), nameof(Note), nameof(OutcomeColourRole), nameof(Mark))]
    private partial int? Found { get; set; } = item.Search?.Found;

    /// <summary>"Handed off", "Done" or "Failed"; empty while the step runs. With why its loop stopped, when it did.</summary>
    public string OutcomeText => Found is not null ? OutcomeWord : WorkflowSentences.WithLoopEnd(OutcomeWord, LoopEnd);

    /// <summary>The outcome alone, in its colour.</summary>
    public string OutcomeWord => Found is int found && HasOutcome ? FoundNoCheck ? WorkflowSentences.FoundNoCheck(found) : WorkflowSentences.FoundCommands(found) : Said is { Text.Length: > 0 } said ? said.Text : WorkflowSentences.Outcome(Outcome);

    /// <summary>
    /// The outcome's colour role: a search that found nothing is quiet, unless the workflow can't go on (DQ-239). An agent's word is in <c>ok</c> only when what it returned met
    /// its loop's condition (infosec H-S26): one that Saffron doesn't know is quiet, not an approval.
    /// </summary>
    public string OutcomeColourRole => FoundNoCheck ? "Color.Warn" : IsFailed ? "Color.Danger" : Said?.Meaning switch
    {
        null => Found == 0 ? "Color.TextSecondary" : "Color.Ok",
        StepWordMeaning.Danger => "Color.Danger",
        StepWordMeaning.Blocked or StepWordMeaning.SaysFailed => "Color.Warn",
        StepWordMeaning.Met => "Color.Ok",
        _ => "Color.TextSecondary",
    };

    // It found commands, and not the check that the workflow can't go on without (DQ-511).
    private bool FoundNoCheck => IsFailed && Found > 0;

    /// <summary>
    /// The mark before the outcome, which goes with its colour (DQ-536): the check before <c>ok</c>, the cross before <c>danger</c>, the triangle before <c>warn</c>, none before
    /// <c>text-secondary</c>. What a search for commands found is a word alone.
    /// </summary>
    public StatusMarkKind Mark => !HasOutcome || Found is not null ? StatusMarkKind.None : OutcomeColourRole switch
    {
        "Color.Ok" => StatusMarkKind.Done,
        "Color.Danger" => StatusMarkKind.Stopped,
        "Color.Warn" => StatusMarkKind.Caution,
        _ => StatusMarkKind.None,
    };

    /// <summary>Under the line: what it means that the search found no command, or no check for a workflow that needs one; empty otherwise.</summary>
    public string Note => Found is not int count || !HasOutcome ? string.Empty
        : IsFailed ? WorkflowSentences.CheckMissing
        : count == 0 ? WorkflowSentences.NoCommandFound : string.Empty;

    /// <summary>"· loop stopped: no change", drawn after the outcome in <c>text-secondary</c> (LoopsAndStages, DQ-236); empty for none.</summary>
    public string LoopEndText => WorkflowSentences.LoopEnd(LoopEnd) is { } why ? "· " + why : string.Empty;

    public bool HasOutcome => Outcome != StepOutcome.None;

    /// <summary>Failed is drawn in <c>danger</c> after the cross; Handed off and Done in <c>ok</c> after the check.</summary>
    public bool IsFailed => Outcome == StepOutcome.Failed;

    /// <summary>What a screen reader says for the row: "Step 1, architect, opus, Handed off", or "…, Working" while it runs.</summary>
    public string AccessibleName =>
        string.Join(", ", new[] { StepText, Agent, Model, ShowsWorking ? RunSentences.Working : HeardOutcome, Note }.Where(part => part.Length > 0));

    /// <summary>What is announced when the step ends: "Step 1, architect, Handed off" (review of 1e03c80, item 4).</summary>
    public string Announcement => string.Join(", ", StepText, Agent, HeardOutcome);

    // The colour doesn't reach who can't see it: whose word it is does (infosec H-S25).
    private string HeardOutcome => Said switch
    {
        null => OutcomeText,
        { Meaning: StepWordMeaning.SaysFailed } => WorkflowSentences.WithLoopEnd(WorkflowSentences.AgentSaysItFailed, LoopEnd),
        { Text: "" } => WorkflowSentences.WithLoopEnd($"{OutcomeWord}, {WorkflowSentences.LoopNotMet}", LoopEnd),
        { Text: var text } => WorkflowSentences.WithLoopEnd(WorkflowSentences.AgentSaid(text), LoopEnd),
    };

    /// <summary>Takes the step's new outcome. True when it changed.</summary>
    public bool Update(StepHeaderItem now)
    {
        ArgumentNullException.ThrowIfNull(now);
        if (now.Outcome == Outcome && now.LoopEnd == LoopEnd && now.Search?.Found == Found && now.Word == Word)
        {
            return false;
        }

        Found = now.Search?.Found;
        Word = now.Word;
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

    /// <summary>Whose step the search for the project's commands is, in the place of a step's number (CommandRows, DQ-239).</summary>
    public const string Saffron = "Saffron";

    /// <summary>That step's name.</summary>
    public const string FindCommands = "Find this project's commands";

    /// <summary>What it found.</summary>
    public static string FoundCommands(int count) => count == 0 ? "Nothing found" : string.Create(CultureInfo.InvariantCulture, $"Found {count}");

    /// <summary>It found commands, and none is the check that the workflow needs (DQ-511).</summary>
    public static string FoundNoCheck(int count) => FoundCommands(count) + ", no check";

    /// <summary>It found none, and the workflow needs none.</summary>
    public const string NoCommandFound = "No build or test command was found. The workflow goes on without a check.";

    /// <summary>The workflow needs the project's check, and it found none.</summary>
    public const string CheckMissing = "This workflow needs a check, and none was found. Add one in Settings › Projects, then start a new thread.";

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
    public static string WithLoopEnd(string text, LoopEndReason? loopEnd)
    {
        string? why = LoopEnd(loopEnd);
        return why is null ? text : text.Length == 0 ? why : text + " · " + why;
    }

    /// <summary>For a screen reader: the word a step ended with is its agent's, not Saffron's.</summary>
    public static string AgentSaid(string word) => $"the agent said {word}";

    /// <summary>As heard for "Says it failed" (DQ-537).</summary>
    public const string AgentSaysItFailed = "the agent says it failed";

    /// <summary>For a screen reader: a step ended against its loop, and its agent gave no word for it (feature 0050, AC-9).</summary>
    public const string LoopNotMet = "its loop's condition isn't met";

    /// <summary>"Handed off" and "Done" as Stages has them.</summary>
    public const string HandedOffLabel = "handed off";

    public const string DoneLabel = "done";

    /// <summary>Why a step's loop stopped without its condition met; null when it did not.</summary>
    public static string? LoopEnd(LoopEndReason? loopEnd) => loopEnd switch
    {
        LoopEndReason.Unchanged => "loop stopped: no change",
        LoopEndReason.Blocked => "loop stopped: blocked",
        LoopEndReason.Rounds => "loop stopped: rounds used",
        _ => null,
    };
}
