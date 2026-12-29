using System.Globalization;
using Saffron.Contracts.Threads;
using Saffron.UI.Controls;

namespace Saffron.UI.Threads;

/// <summary>The words of the workflow strip and the Stages view (feature 0018; Main, RunView, StagesDetails).</summary>
public static class StageSentences
{
    /// <summary>The strip's first word, drawn in capitals (Main), and the strip's accessible name (StagesDetails: aria-label).</summary>
    public const string Workflow = "Workflow";

    /// <summary>The switch at the strip's right end (DQ-188).</summary>
    public const string Conversation = "Conversation";

    public const string Stages = "Stages";

    /// <summary>The switch group's accessible name (StagesDetails: role group, aria-label "Thread view").</summary>
    public const string ThreadView = "Thread view";

    /// <summary>Beside the switch once a report is written (RunView, DQ-188).</summary>
    public const string OpenReport = "Open report";

    /// <summary>Said after a pill's mark when it is the step the workflow is at.</summary>
    public const string CurrentStep = "current step";

    /// <summary>Said after the opened row's name.</summary>
    public const string Open = "open";

    /// <summary>The list's accessible name (RunView: nav aria-label "Stages").</summary>
    public const string List = "Stages";

    /// <summary>The detail's accessible name (RunView: section aria-label "Stage detail").</summary>
    public const string Detail = "Stage detail";

    /// <summary>The detail's four tabs (RunView), the View segment control as Agents draws it.</summary>
    public const string ResultTab = "Result";

    public const string GivenTab = "What it was given";

    public const string ToolCallsTab = "Tool calls";

    public const string ConversationTab = "Conversation";

    /// <summary>
    /// The Result tab's box beside the fields (review of c90393f, m6): "Returned", as it is the reply laid out with a string's
    /// lines between its quotes, not JSON to copy (feature 0022, AC-8; DQ-226).
    /// </summary>
    public const string ReturnedJson = "Returned";

    public const string MatchesInterface = "matches the agent's interface";

    /// <summary>The condition's card title, drawn in capitals (RunView).</summary>
    public const string WhatHappenedNext = "What happened next";

    /// <summary>DQ-195: one line above what a step was given.</summary>
    public const string GivenRebuilt = "Rebuilt from the workflow and the earlier steps' results, not a copy of what was sent.";

    /// <summary>The Result tab of a finished row that returned nothing and has no label to say why (DQ-197).</summary>
    public const string NothingReturned = "Nothing returned.";

    /// <summary>The Result tab of a row whose step is still running (DQ-197).</summary>
    public const string NothingReturnedYet = "Nothing returned yet.";

    /// <summary>DQ-183's sentence, for a step that is sent no message: a gate, a run step, a report.</summary>
    public const string GivenNothing = "Saffron runs this step itself, so it doesn't take a message.";

    /// <summary>An execution with no tool call or no message (DQ-197): 12.5 px text-secondary where the first row would be.</summary>
    public const string NoToolCalls = "No tool calls.";

    public const string NoMessages = "No messages.";

    /// <summary>The section a report and the Done row sit in, for the detail's title line (RunView: "Finish").</summary>
    public const string Finish = "Finish";

    /// <summary>Between the condition's result and the sentence (StagesDetails, DQ-192).</summary>
    public const string ResultSeparator = " · ";

    /// <summary>A mark's word, for a pill's or a row's accessible name: "done", "working", "not yet" (DQ-191).</summary>
    public static string MarkWord(StageMark mark) => mark switch
    {
        StageMark.Done or StageMark.Against or StageMark.Warned => "done",
        StageMark.Working => "working",
        StageMark.NeedsYou => "needs you",
        StageMark.Failed => "failed",
        StageMark.Stopped => "stopped",
        StageMark.Skipped => "skipped",
        _ => StageLabels.NotYet,
    };

    /// <summary>The shape a mark is drawn with (WsStates; RunView): not yet is the ring, a skip the bar, failed, stopped and against the workflow the cross, a warning the triangle.</summary>
    public static StatusMarkKind MarkKind(StageMark mark) => mark switch
    {
        StageMark.Done => StatusMarkKind.Done,
        StageMark.Working => StatusMarkKind.Working,
        StageMark.NeedsYou => StatusMarkKind.NeedsYou,
        StageMark.Failed or StageMark.Stopped or StageMark.Against => StatusMarkKind.Stopped,
        StageMark.Warned => StatusMarkKind.Caution,
        StageMark.Skipped => StatusMarkKind.Queued,
        _ => StatusMarkKind.Waiting,
    };

    /// <summary>"round 2 of 3", or "round 2" for a loop with no most (Main).</summary>
    public static string Round(StripLoop loop)
    {
        ArgumentNullException.ThrowIfNull(loop);
        return loop.MaxRounds is int most
            ? string.Create(CultureInfo.InvariantCulture, $"round {loop.Round} of {most}")
            : string.Create(CultureInfo.InvariantCulture, $"round {loop.Round}");
    }

    /// <summary>"Reviewer, round 1: changes requested" for a step whose agent ended it with a word, or against its loop without one (DQ-542); null for any other.</summary>
    public static string? PillWord(StripPill pill)
    {
        ArgumentNullException.ThrowIfNull(pill);
        string? word = pill.Word ?? (pill.Mark == StageMark.Against ? $"{MarkWord(pill.Mark)}, {WorkflowSentences.LoopNotMet}" : null);
        return word is null ? null
            : pill.Round is int round ? string.Create(CultureInfo.InvariantCulture, $"{pill.Label}, round {round}: {word}")
            : $"{pill.Label}: {word}";
    }

    /// <summary>"Developer, working, current step": a pill's accessible name.</summary>
    public static string PillName(StripPill pill)
    {
        ArgumentNullException.ThrowIfNull(pill);

        // DQ-209: a skip's own sentence begins with the word.
        string name = pill.Note?.StartsWith("Skipped", StringComparison.Ordinal) == true ? pill.Label : PillWord(pill) ?? $"{pill.Label}, {MarkWord(pill.Mark)}";
        name = pill.IsCurrent ? $"{name}, {CurrentStep}" : name;

        // ADR 0064 (review of 697f054, Major 4): a skip says why.
        return pill.Note is { Length: > 0 } note ? $"{name}. {note}" : name;
    }

    /// <summary>"Reviewer, step 3, round 1, done, changes requested", and ", open" for the opened row.</summary>
    public static string RowName(StageRow row, bool opened)
    {
        ArgumentNullException.ThrowIfNull(row);
        List<string> parts = [row.Name];
        if (row.Number is int number)
        {
            parts.Add(string.Create(CultureInfo.InvariantCulture, $"step {number}"));
        }

        if (row.Round is int round)
        {
            parts.Add(string.Create(CultureInfo.InvariantCulture, $"round {round}"));
        }

        parts.Add(MarkWord(row.Mark));
        if (row.RightLabel is { Length: > 0 } label && label != WorkflowSentences.DoneLabel)
        {
            parts.Add(label);
        }

        if (row.Mark == StageMark.Against && row.RightLabel is WorkflowSentences.HandedOffLabel or WorkflowSentences.DoneLabel)
        {
            // Its agent gave no word for it, and the cross doesn't reach who can't see it.
            parts.Add(WorkflowSentences.LoopNotMet);
        }

        if (row.Note is { Length: > 0 } note)
        {
            parts.Add(note);
        }

        if (opened)
        {
            parts.Add(Open);
        }

        return string.Join(", ", parts);
    }

    /// <summary>"STEP 3 · ROUND 1" over the opened row's name (RunView), "STEP 3" outside a loop, "FINISH" for a report and Done.</summary>
    public static string StepLine(StageRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        string line = row.Number is int number ? WorkflowSentences.Step(number, row.Round) : Finish;
        return line.ToUpperInvariant();
    }

    /// <summary>
    /// A row that returned nothing: a skip's own line when it has one ("No check command; no tests ran.", ADR 0064); its label
    /// as a sentence ("Skipped, branch not taken."); else, while its step runs, <see cref="NothingReturnedYet"/>, and after,
    /// <see cref="NothingReturned"/> (DQ-197).
    /// </summary>
    public static string ResultNote(StageRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        return row is { Kind: StageKind.Skipped, Note: { Length: > 0 } line } ? line
            : row.RightLabel is { Length: > 0 } label and not (WorkflowSentences.HandedOffLabel or WorkflowSentences.DoneLabel) ? string.Concat(label[..1].ToUpperInvariant(), label.AsSpan(1), ".")
            : row.Mark == StageMark.Working ? NothingReturnedYet
            : NothingReturned;
    }
}
