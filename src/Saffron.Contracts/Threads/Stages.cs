namespace Saffron.Contracts.Threads;

/// <summary>
/// A step execution's mark in the strip and in Stages (feature 0018, AC-1 and AC-4), as <c>WsStates</c> draws them.
/// <see cref="NotYet"/> is a pill whose step has not run.
/// </summary>
/// <remarks>
/// Feature 0050, AC-7: an agent's step that finished is <see cref="Against"/> when what it returned goes against the workflow, and <see cref="Warned"/> when the agent says that it is
/// blocked or that it failed. Both are finished steps: they change how a step is drawn, and nothing else.
/// </remarks>
public enum StageMark { NotYet, Done, Working, NeedsYou, Failed, Stopped, Skipped, Against, Warned }

/// <summary>Words of the strip and Stages that the engine and the UI both write (DQ-191).</summary>
public static class StageLabels
{
    /// <summary>A step that has not run: a pill's mark in words, and Stages' label for one (DQ-191).</summary>
    public const string NotYet = "not yet";
}

/// <summary>What a Stages row stands for: a step execution of each kind, a step passed over, or the workflow's end.</summary>
/// <remarks>Feature 0035, AC-1: <see cref="Publish"/> is a workflow's <c>publish</c> step, which holds the thread for the Commit panel.</remarks>
public enum StageKind { Agent, Gate, Run, Report, Skipped, Done, Publish }

/// <summary>
/// What a Stages section holds (feature 0018, AC-1): the steps outside every loop and <c>if</c> (no title), a loop's round,
/// an <c>if</c>'s steps, its <c>else</c>'s steps, or the report and the Done row.
/// </summary>
public enum StageSectionKind { Steps, LoopRound, If, Else, Finish }

/// <summary>One row of Stages: a step execution, a skip, or the Done row (feature 0018, AC-1).</summary>
/// <param name="Key">The row's identity: what <see cref="IThreadStages.ReadStageDetailAsync"/> takes. Stable across a restart.</param>
/// <param name="Step">The step's id in the workflow file; empty for the Done row.</param>
/// <param name="Name">What the row is called: the agent's name for an agent step, the step's id otherwise, "Done" for the end.</param>
/// <param name="Number">"STEP n": the step's place among the agent, gate and run steps in file order, as the strip counts; null for a report and the Done row.</param>
/// <param name="Round">The round of the innermost loop the execution ran in; null outside a loop.</param>
/// <param name="RightLabel">
/// The label at the row's right (DQ-191): "working", "needs you"; once done, the word on an agent step's header ("changes requested", "handed off", "done"; DQ-484), a gate's
/// decision, a run's "exit n" or "timed out", "written"; "skipped, branch not taken";
/// "ready to commit"; null for none (a failed or stopped row).
/// </param>
/// <param name="Note">
/// A line under the row's name: the Done row's headline, such as "Security review: approved" (infosec's final review of 4c,
/// M-1; review of 3206997, Major 2). Null for none, and for every other row.
/// </param>
/// <param name="NoteWarns">The <paramref name="Note"/> says the review ended against the change (DQ-207): the warn triangle, and the primary ink. The row keeps its tick.</param>
public sealed record StageRow(
    string Key, StageKind Kind, string Step, string Name, int? Number, int? Round, StageMark Mark, string? RightLabel,
    string? Note = null, bool NoteWarns = false);

/// <summary>A run of consecutive rows in the same block (feature 0018, AC-1).</summary>
/// <param name="Title">
/// The header as the <c>RunView</c> frame writes it, before its upper-casing: "Loop · round 2"; a level per block, outer
/// first, "Loop · round 1 › Loop · round 2" (DQ-190); "If · &lt;condition as written&gt;", "Else · &lt;condition as
/// written&gt;" after the loops it is in; "Finish"; null for the steps outside every block.
/// </param>
/// <param name="Rounds">The rounds of the loops the rows ran in, outermost first; empty outside every loop.</param>
/// <param name="Condition">For an <c>if</c> or an <c>else</c>: the condition as written in the file.</param>
/// <param name="Depth">How many levels the header is nested below the first (DQ-190: 12 px more per level); 0 for one level or none.</param>
public sealed record StageSection(StageSectionKind Kind, string? Title, IReadOnlyList<int> Rounds, string? Condition, IReadOnlyList<StageRow> Rows, int Depth = 0);

/// <summary>One pill of the workflow strip (feature 0018, AC-4): an agent, gate or run step, in file order.</summary>
/// <param name="Label">The agent's name for an agent step; the step's id otherwise.</param>
/// <param name="Mark">Its latest execution's mark; <see cref="StageMark.NotYet"/> before it has run, and again once a later round of its loop has begun (DQ-542).</param>
/// <param name="IsCurrent">The step the workflow is at: the accent pill.</param>
/// <param name="LatestKey">The row of its latest execution, which a click opens Stages at; null before it has run.</param>
/// <param name="Note">
/// Why its latest execution was skipped, such as "Skipped: no check command, so no tests ran." (ADR 0064) or "Skipped: its branch wasn't taken." (DQ-209): its
/// tooltip and part of its name. Null for a step that was not skipped.
/// </param>
/// <param name="Word">The agent's own word that its latest execution ended with, as Stages has it; null for none, and while the mark is another round's.</param>
/// <param name="Round">The round of that execution; null outside a loop.</param>
public sealed record StripPill(
    string Step, StageKind Kind, string Label, StageMark Mark, bool IsCurrent, string? LatestKey, string? Note = null, string? Word = null, int? Round = null);

/// <summary>The innermost loop the workflow is in (feature 0018, AC-4): its sentence and "round n of m".</summary>
/// <param name="Agents">The loop's agents, each once, in file order.</param>
/// <param name="Until">Its <c>until</c> as written in the file.</param>
/// <param name="MaxRounds">Its <c>max_rounds</c>; null for none ("round n").</param>
/// <param name="Sentence">"&lt;Agent&gt; and &lt;Agent&gt; loop until &lt;condition&gt;" (names as the file writes them).</param>
public sealed record StripLoop(IReadOnlyList<string> Agents, string Until, int Round, int? MaxRounds, string Sentence);

/// <summary>
/// A workflow thread's Stages and strip (feature 0018, sections 1 and 2): a projection of its event log and its copy, never
/// stored. <see cref="IsWorkflow"/> is false for a one-agent thread, which has no strip.
/// </summary>
/// <param name="CurrentKey">The row of the step the workflow is at, which Stages opens at; null when it is at none.</param>
/// <param name="Finished">The workflow reached its end: the last row is Done, "ready to commit".</param>
/// <param name="ReportPath">The newest report's path, relative to the working folder, once one is written (Open report); null before.</param>
public sealed record StagesView(
    bool IsWorkflow, IReadOnlyList<StripPill> Pills, StripLoop? Loop, IReadOnlyList<StageSection> Sections, string? CurrentKey, bool Finished, string? ReportPath)
{
    /// <summary>A thread that runs no workflow.</summary>
    public static StagesView None { get; } = new(IsWorkflow: false, [], Loop: null, [], CurrentKey: null, Finished: false, ReportPath: null);
}

/// <summary>What a condition that followed a step decided (feature 0018, AC-3; DQ-192).</summary>
public enum StageNextKind { WentRoundAgain, LoopEnded, LoopAndWorkflowEnded, TookBranch, PassedBranchOver, LoopStopped }

/// <summary>"What happened next" (feature 0018, AC-3): the condition that followed an execution in its block.</summary>
/// <param name="Condition">The condition as written in the file.</param>
/// <param name="Result">Its result, never a value it read.</param>
/// <param name="Sentence">What ran next, in DQ-192's words.</param>
/// <param name="Step">The step the sentence names: the next round's agent, the step after the loop, the branch's first step, or the first step passed over; null for none.</param>
/// <param name="Round">For <see cref="StageNextKind.WentRoundAgain"/>: the round that began.</param>
/// <param name="MoreSkipped">For <see cref="StageNextKind.PassedBranchOver"/>: how many more steps were skipped than the one named.</param>
public sealed record StageNext(string Condition, bool Result, string Sentence, StageNextKind Kind, string? Step = null, int? Round = null, int MoreSkipped = 0);

/// <summary>One opened Stages row (feature 0018, AC-6).</summary>
/// <param name="Result">What it returned, as the returned block draws it: an agent's fields, a gate's decision and feedback, a run's exit code, summary and output; null for none.</param>
/// <param name="Given">
/// "What it was given", rebuilt from the copy and the outputs that existed when it began (AC-2); null for a step that is sent
/// nothing. A <c>thread.diff</c> value is the line in <see cref="DiffLine"/>, never the diff. DQ-195's note above it is the UI's.
/// </param>
/// <param name="ToolCalls">The execution's tool rows, as the transcript draws them.</param>
/// <param name="Conversation">The execution's messages, as the transcript draws them.</param>
/// <param name="Next">The condition that followed it in its block; null for none.</param>
/// <param name="DiffLine">When the step was given <c>thread.diff</c>: DQ-195's line that stands in its place in <paramref name="Given"/>, for the UI to draw it as a secondary line.</param>
public sealed record StageDetail(
    StageRow Row, ReturnedItem? Result, string? Given, IReadOnlyList<ToolCallItem> ToolCalls, IReadOnlyList<ThreadItem> Conversation, StageNext? Next, string? DiffLine = null);

/// <summary>A workflow thread's strip and Stages view (feature 0018, sections 1 to 3), read through the engine.</summary>
public interface IThreadStages
{
    /// <summary>
    /// The thread's Stages, then again each time its workflow events change, until cancelled or the thread is removed.
    /// Each value is whole: the view replaces what it shows. A thread that runs no workflow gives <see cref="StagesView.None"/>
    /// once.
    /// </summary>
    IAsyncEnumerable<StagesView> ObserveStagesAsync(ThreadId thread, CancellationToken cancellationToken);

    /// <summary>The row <paramref name="key"/> opened; null when the thread or the row is not there. Writes nothing.</summary>
    Task<StageDetail?> ReadStageDetailAsync(ThreadId thread, string key, CancellationToken cancellationToken);

    /// <summary>
    /// The row <paramref name="key"/> opened, live (AC-6): first as the log stands, then again each time an event of its own,
    /// or one Stages reads, is written. Null while the thread or the row is not there; a thread that runs no workflow gives
    /// null once. Writes nothing.
    /// </summary>
    IAsyncEnumerable<StageDetail?> ObserveStageDetailAsync(ThreadId thread, string key, CancellationToken cancellationToken);
}
