using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;
using Microsoft.Extensions.Logging;
using Saffron.Contracts.Threads;
using Saffron.Contracts.Workspace;
using Saffron.Core.Definitions;
using Saffron.Core.Providers;
using Saffron.Core.Storage;
using Saffron.Core.Workflows;

namespace Saffron.Core.Threads;

/// <summary>Issue #36: one of the user's messages a workflow's next agent step is sent: its event's seq, and what is sent of it (confidential).</summary>
internal sealed record RoundNote(long Seq, string Text)
{
    /// <summary>Its name alone: a log or an exception must never hold the text.</summary>
    public override string ToString() => nameof(RoundNote);
}

/// <summary>
/// A workflow thread as it runs (feature 0013, section 4.1; feature 0016, section 2): parsed from the thread's copy, never
/// from the files on disk. The cursor is a path of frames the <see cref="WorkflowWalker"/> moves. Its fields change only
/// under the thread's lock.
/// </summary>
internal sealed class ThreadWorkflow(WorkflowDefinition definition, IReadOnlyDictionary<string, ThreadAgent> agents, string task) : IWorkflowValues
{
    public WorkflowDefinition Definition { get; } = definition;

    /// <summary>The walker over the definition and <see cref="Commands"/>, which it skips an optional step against (ADR 0064).</summary>
    public WorkflowWalker Walker { get; private set; } = new(definition);

    /// <summary>The thread's copy of each agent the workflow names, by name.</summary>
    public IReadOnlyDictionary<string, ThreadAgent> Agents { get; } = agents;

    /// <summary><c>thread.task</c>: the thread's first message. Confidential: never logged.</summary>
    public string Task { get; } = task;

    /// <summary>Whether a value was read from <see cref="Task"/>, so that what came of it may differ for another task.</summary>
    public bool TaskRead { get; private set; }

    /// <summary>Where the workflow is: the step to run next or that is running, past the end, or at a loop whose rounds ran out.</summary>
    public IReadOnlyList<Frame> Frames { get; set; } = [new Frame(0)];

    /// <summary>The cursor of the step that ran last; null until one has. Owns a message while no step is at the cursor (AC-10).</summary>
    public IReadOnlyList<Frame>? LastRan { get; set; }

    /// <summary>For a thread being started: the walk from the first block, whose events are written with the thread (feature 0016, section 3).</summary>
    public Walk? Start { get; set; }

    /// <summary>The cursor the step whose header is the latest began at: a step begun again in a later round is a new execution.</summary>
    public IReadOnlyList<Frame>? BegunAt { get; set; }

    /// <summary>
    /// The latest completed execution's returned JSON, by step id (AC-6), kept when a later round passes the step over: a
    /// condition reads such a step as null, and only <c>with:</c> is given its fields, marked (feature 0026). Confidential:
    /// never logged.
    /// </summary>
    public Dictionary<string, JsonElement> Outputs { get; } = new(StringComparer.Ordinal);

    /// <summary>
    /// The rounds each step's <see cref="Outputs"/> entry is from, innermost first; empty outside a loop (feature 0026; feature
    /// 0034, AC-11: every loop's round, so a loop inside a loop says which round of each).
    /// </summary>
    public Dictionary<string, IReadOnlyList<int>> OutputRounds { get; } = new(StringComparer.Ordinal);

    /// <summary>The steps whose latest execution is a skip (ADR 0058, point 2).</summary>
    public HashSet<string> Skipped { get; } = new(StringComparer.Ordinal);

    /// <summary>The provider's session of each step that has one, by step id (AC-7), as <c>thread_step_session</c> holds them.</summary>
    public Dictionary<string, string> Sessions { get; } = new(StringComparer.Ordinal);

    /// <summary>The header row of the step that runs now, or ran last, to draw its outcome in place (section 6).</summary>
    public StepHeaderItem? Header { get; set; }

    /// <summary>
    /// Issue #36 (ADR 0069, amendment 5): the user's messages that began a loop's next round, oldest first, for the next agent step
    /// to run: that round's first, or a later one when the round's steps so far ran no agent. Kept until that step completes, so a
    /// step begun again in a new session is sent them again. When the workflow ends with no agent step after them, they go ahead of
    /// the next message to the step that ran last (<see cref="AheadOfMessage"/>). Confidential: never logged.
    /// </summary>
    public IReadOnlyList<RoundNote> Notes { get; set; } = [];

    /// <summary>The session of the step at the cursor holds <see cref="Notes"/>: they are not sent to it again.</summary>
    public bool NotesGiven { get; set; }

    /// <summary>What the cursor points at; the copy is refused at load when it points at nothing.</summary>
    public WorkflowPlace Place => Walker.Place(Frames) ?? throw new InvalidOperationException("The cursor does not resolve.");

    /// <summary>The agent step the next turn runs; null once the workflow has ended, while a loop's rounds have run out, and at a run or report step.</summary>
    /// <remarks>Feature 0028, AC-5: null too while <see cref="Held"/>: the step at the cursor ran and said it is blocked.</remarks>
    public AgentBlock? Running => Current as AgentBlock;

    /// <summary>
    /// The step at the cursor, of any kind a turn runs: an agent step, or a <c>run</c> or <c>report</c> step, which Saffron
    /// runs itself with no provider (feature 0016, sections 6 and 8). Null where <see cref="Running"/> is, a gate included.
    /// </summary>
    public WorkflowBlock? Current => Held ? null : Walker.StepAt(Frames);

    /// <summary>
    /// Feature 0028, AC-5: the agent step at the cursor, outside any loop, ran and returned <c>blocked</c>; the thread asks as
    /// at a loop whose rounds ran out, and the step runs again only on One more round.
    /// </summary>
    public bool Held { get; set; }

    /// <summary>Feature 0028: why the loop the cursor waits at ended, or that the step it is held at is blocked; null for none.</summary>
    public LoopEndReason? LoopEnd { get; set; }

    /// <summary>Feature 0028, AC-5: the step whose <c>blocked</c> ended the loop or holds the thread; null for none.</summary>
    public string? BlockedBy { get; set; }

    /// <summary>ADR 0069, amendment 2: the blocked agent's round changed the folder, so its checks and review ran before the loop ended.</summary>
    public bool BlockedRoundRan { get; set; }

    /// <summary>ADR 0069, amendment 2: that round met the loop's condition; the loop asks all the same.</summary>
    public bool BlockedRoundMet { get; set; }

    /// <summary>
    /// Feature 0028, AC-1: the thread's diff as the round that ends now left it, as the id of the tree Saffron captured (a hash,
    /// never a file's contents); <see cref="string.Empty"/> for a thread with no folder; null when not measured, which leaves
    /// the round unjudged. Set just before the walk that ends a round, and cleared by the walk taken.
    /// </summary>
    public string? RoundDiff { get; set; }

    /// <summary>
    /// ADR 0069, amendment 2: the step that just ran said it is blocked and its round has changed the thread's folder so far.
    /// Set just before the walk after that step, and cleared by the walk taken.
    /// </summary>
    public bool BlockedRoundChanged { get; set; }

    /// <summary>
    /// ADR 0069, amendment 2: by <see cref="WorkflowWalker.RoundKey"/>, each loop round whose start Saffron saw, and the id of
    /// the folder's tree as the first snapshot in it had it (a hash, never a file's contents). Each loop around a step has its
    /// own entry, so an outer round starts before its inner loop. Held in memory only: after a restart a round's start is not
    /// known, and a blocked agent then ends its round at once, as before the amendment.
    /// </summary>
    private readonly Dictionary<string, string> _roundStarts = new(StringComparer.Ordinal);

    /// <summary>
    /// Notes <paramref name="tree"/>, the folder as the step at the cursor begins, as the start of the round of each loop around
    /// it that no step of that round has noted one for.
    /// </summary>
    public void NoteRoundStart(string tree)
    {
        foreach (string round in Walker.RoundKeys(Frames))
        {
            _roundStarts.TryAdd(round, tree);
        }
    }

    /// <summary>The tree the round of the innermost loop at the cursor started with, or null when its start was not seen.</summary>
    public string? RoundStartTree() =>
        Walker.RoundKey(Frames) is string round && _roundStarts.TryGetValue(round, out string? tree) ? tree : null;

    /// <summary>The round of the innermost loop the step's latest execution ran in; null for none, or outside every loop.</summary>
    public int? RoundOf(string stepId) => OutputRounds.GetValueOrDefault(stepId) is [int innermost, ..] ? innermost : null;

    /// <summary>The round of every loop around <paramref name="at"/>, innermost first; empty when it does not resolve or is outside every loop.</summary>
    private IReadOnlyList<int> RoundsAt(IReadOnlyList<Frame> at) => Walker.Place(at) is null ? [] : WorkflowWalker.RoundsOf(at);

    /// <summary>Feature 0028, AC-1: the last round each loop recorded, by <see cref="RoundFingerprint.Key"/>, from its <c>condition</c> events.</summary>
    public Dictionary<string, RoundMark> Rounds { get; } = new(StringComparer.Ordinal);

    public RoundMark? LastRound(string loopKey) => Rounds.GetValueOrDefault(loopKey);

    /// <summary>Feature 0051, AC-14 and AC-15: how each project's check ended, over every run of them so far; from the same results as <see cref="Outputs"/>.</summary>
    public CheckHistory Checks { get; private set; } = CheckHistory.None;

    /// <summary>The folders a run of the project's check is over, as the thread's commands are now; none when it is one line's.</summary>
    public Func<IReadOnlyList<string>> CheckFolders { get; set; } = () => [];

    /// <summary>
    /// Feature 0051, AC-15: the files as the round that ends now left them, as the id of the tree Saffron captured; null when they weren't read, or something in the folder is in no
    /// snapshot, so a change of it wouldn't be seen. Set and cleared with <see cref="RoundDiff"/>, which a file that is left out doesn't make unknown.
    /// </summary>
    public string? CheckTree { get; set; }

    /// <summary>Feature 0051, AC-15: the check at the cursor runs again before its loop ends, for the projects that haven't passed on the files as they are; stored with the cursor.</summary>
    public bool CheckAgain { get; set; }

    public bool IsCheckOwed => Checks.IsOwed(CheckFolders(), CheckTree);

    public int CheckOrder(string stepId) => Checks.OrderOf(stepId);

    /// <summary>Takes <paramref name="output"/> as the result of the check step <paramref name="step"/>, which ran at <paramref name="at"/>; anything else is no check's.</summary>
    public void TakeCheck(string step, JsonElement output, IReadOnlyList<Frame> at) => Checks = WithCheck(step, output, at);

    private CheckHistory WithCheck(string step, JsonElement output, IReadOnlyList<Frame> at) =>
        Definition.AllBlocks().Any(block => block.Id == step && WorkflowWalker.IsCheck(block)) ? Checks.With(step, output, at) : Checks;

    public void PutBack(CheckHistory checks) => Checks = checks;

    /// <summary>The thread waits for the user's answer to a loop that ended, or at a held step (feature 0028).</summary>
    public bool AwaitsRounds => Held || Exhausted;

    /// <summary>Whose workflow file the thread's copy was taken from: the project's, the home folder's or Saffron's own (infosec L-1).</summary>
    public AgentOrigin From { get; init; } = AgentOrigin.Project;

    /// <summary>
    /// The project's commands as the thread's copy holds them (feature 0016, section 6); empty when it holds none. Never logged.
    /// Set again only once <c>command-finder</c> named some (feature 0034, AC-8), under the thread's lock.
    /// </summary>
    public IReadOnlyDictionary<string, string> Commands
    {
        get;
        set
        {
            field = value;
            Walker = new WorkflowWalker(Definition, value);
        }
    } = new Dictionary<string, string>(StringComparer.Ordinal);

    /// <summary>
    /// <c>thread.diff</c> while the running step's message is composed once its snapshot is taken (feature 0016, section 7);
    /// null otherwise, which reads as none. Confidential: never logged.
    /// </summary>
    public string? Diff { get; set; }

    /// <summary>A loop's rounds ran out and the cursor waits at its end (feature 0016, section 4).</summary>
    public bool Exhausted => Place.Kind == PlaceKind.Exhausted;

    /// <summary>The gate the cursor is at, which waits for the user's answer (feature 0016, section 5); null anywhere else.</summary>
    public GateBlock? Gate => Walker.GateAt(Frames);

    /// <summary>
    /// The step a turn runs again while the cursor waits at a gate (a message after the gate's Stop, feature 0016, section 5):
    /// the step that ran last. Its output replaces the one the gate shows. Null anywhere else.
    /// </summary>
    public AgentBlock? AtGateAgain => Running is null && Gate is not null && LastRan is not null ? Walker.StepAt(LastRan) as AgentBlock : null;

    /// <summary>Records <paramref name="output"/> as <paramref name="step"/>'s latest completed execution (AC-6).</summary>
    public void TakeOutput(AgentBlock step, JsonElement output)
    {
        ArgumentNullException.ThrowIfNull(step);
        Outputs[step.StepId] = output.Clone();
        OutputRounds[step.StepId] = RoundsAt(LastRan ?? Frames);
        Skipped.Remove(step.StepId);
    }

    /// <summary>Whose agent and session a turn uses: the running step, or while none is, the step that ran last (AC-10).</summary>
    /// <remarks>
    /// Feature 0016, as built: at a run or report step, or before any agent step ran (a workflow that starts with one), the
    /// agent step that ran last, else the first agent step in file order. No provider runs for such a step; the agent only
    /// gives the thread a model and a session for a message sent after it.
    /// </remarks>
    public AgentBlock Owner => Running
        ?? (LastRan is null ? null : Walker.StepAt(LastRan) as AgentBlock)
        ?? Definition.AllBlocks().OfType<AgentBlock>().FirstOrDefault()
        ?? throw new InvalidOperationException("The workflow has no agent step.");

    /// <summary>
    /// The running step has begun: its header is the latest, begun at this cursor. False for a step handed off to while the
    /// thread stopped, which the next turn begins (review of 4a, item 6); true while no step is at the cursor.
    /// </summary>
    public bool RunningBegun => Running is null || (BegunAt is not null && BegunAt.SequenceEqual(Frames));

    /// <summary>Whether <see cref="Definition"/> starts with Saffron's check before the change and its question (feature 0023, AC-8).</summary>
    public bool HasBaseline { get; init; }

    /// <summary>Whether <see cref="Definition"/> starts with Saffron's <c>command-finder</c> step (feature 0034, AC-8).</summary>
    public bool FindsCommands { get; init; }

    /// <summary>The cursor as stored (feature 0016, section 2): its frames, and while no step is at them the step that ran last.</summary>
    public string CursorJson() => JsonSerializer.Serialize(
        new WorkflowCursor(
            Frames: Stored(Frames), LastRan: Running is null && LastRan is not null ? Stored(LastRan) : null, Baseline: HasBaseline ? true : null, Held: Held ? true : null,
            Finder: FindsCommands ? true : null, Notes: Notes.Count > 0 ? [.. Notes.Select(note => note.Seq)] : null, NotesGiven: NotesGiven ? true : null,
            CheckAgain: CheckAgain ? true : null),
        EventJson.Default.WorkflowCursor);

    /// <summary>
    /// The failed check's output before the change (feature 0023, AC-9): once the user carried on past it, every later step
    /// is told. Null when the workflow has no check before the change, it has not run, or it passed. Confidential: never logged.
    /// </summary>
    public string? CheckFailedBefore() =>
        HasBaseline && Outputs.TryGetValue(StartingCheck.StepId, out JsonElement output) && StartingCheck.Failed(output) ? SaffronPreamble.CheckLinesOf(output) : null;

    /// <summary>
    /// Where the turn's step is, for Saffron's preamble (feature 0016, AC-14): the running step, null when none runs,
    /// its number and the workflow's count, and whether any gate shows one of its fields.
    /// </summary>
    public PreambleStep? PreambleStep()
    {
        // Only a running step is named; a message after the workflow ended, or between steps, is a one-agent turn
        // (review of stream D, s1). Feature 0034, AC-8: Saffron's own command-finder is no step of the workflow's.
        if (Running is not AgentBlock { Own: false } step)
        {
            return null;
        }

        bool shown = Definition.AllBlocks().OfType<GateBlock>()
            .Any(gate => gate.Show.Any(reference => reference.Kind == ReferenceKind.Step && reference.Name == step.StepId));
        return new PreambleStep(Walker.Number(step), Walker.StepCount, shown);
    }

    /// <summary>What the running step is sent (section 4.3), a step's fields as <see cref="GivenValues"/> gives them (feature 0026).</summary>
    /// <remarks>Feature 0034, AC-8: <c>command-finder</c> is sent its own task, never the thread's.</remarks>
    public string Compose() => Running switch
    {
        null => throw new InvalidOperationException("No step is running."),
        { Own: true } => Projects.CommandFinder.Task,
        AgentBlock step => StepMessage.Compose(Task, step, ResolveForAgent),
    };

    /// <summary>
    /// What a turn that begins the step at the cursor sends: <see cref="Compose"/>, then <see cref="Notes"/> as the user's own words;
    /// empty for a run or report step, which Saffron runs itself.
    /// </summary>
    public string ToSend() => Running is null ? string.Empty : string.Join("\n\n", [Compose(), .. Notes.Select(note => note.Text)]);

    /// <summary>
    /// Notes wait and the workflow has ended, so no agent step will run for them: a message to the last agent takes them. Not at a
    /// gate, stopped or not: the workflow can go on from it, and they are for the agent step after it.
    /// </summary>
    public bool NotesWaitForMessage => Place.Kind == PlaceKind.Ended && Notes.Count > 0 && !NotesGiven;

    /// <summary>The turn that runs was sent <see cref="Notes"/>, and no session has recorded that it has them.</summary>
    public bool SendsNotes => NotesWaitForMessage || (Running is not null && Notes.Count > 0 && !NotesGiven);

    /// <summary><see cref="Notes"/>, then <paramref name="text"/>: what a message to the agent that ran last sends while they wait.</summary>
    public string AheadOfMessage(string? text) => string.Join("\n\n", [.. Notes.Select(note => note.Text), .. string.IsNullOrEmpty(text) ? (string[])[] : [text]]);

    /// <summary>The session has begun with <see cref="Notes"/>: a running step keeps them until it completes; past the end they are done with.</summary>
    public void GaveNotes() => (Notes, NotesGiven) = Running is null ? ([], false) : (Notes, true);

    /// <summary>A reference's value as an agent step is given it: <see cref="GivenValues.ForAgent"/> for a step's, else <see cref="Resolve"/>.</summary>
    private JsonElement? ResolveForAgent(Reference reference) => reference.Kind == ReferenceKind.Step
        ? GivenValues.ForAgent(
            Definition, reference, Outputs.TryGetValue(reference.Name, out JsonElement output) ? output : null, Skipped.Contains(reference.Name),
            OutputRounds.GetValueOrDefault(reference.Name) ?? [])
        : Resolve(reference);

    /// <summary>Where the walk goes after the running step completed with <paramref name="returned"/>. Changes nothing.</summary>
    /// <remarks>Feature 0034, AC-8: a <c>blocked</c> from <c>command-finder</c> holds nothing; the workflow carries on with no check.</remarks>
    /// <remarks>Feature 0051, AC-15: a check that ran again before its loop ended goes to that loop's end, never to the steps after the check.</remarks>
    public Walk AfterStep(JsonElement returned)
    {
        Completing values = new(this, (Current ?? throw new InvalidOperationException("No step is running.")).Id!, returned);
        return CheckAgain ? Walker.AfterCheckAgain(Frames, values) : Walker.Advance(Frames, values, heedBlocked: Current is not AgentBlock { Own: true });
    }

    /// <summary>Where the walk goes after the gate at the cursor was answered with <paramref name="output"/>. Changes nothing.</summary>
    public Walk AfterGate(JsonElement output) =>
        Walker.Advance(Frames, new Completing(this, (Gate ?? throw new InvalidOperationException("No gate waits.")).StepId, output));

    /// <summary>
    /// Takes the answer of the gate at the cursor: its output, and with <paramref name="walk"/> the steps it passed over and its
    /// cursor. With no walk (Stop) the cursor stays at the gate.
    /// </summary>
    public void ApplyGate(Walk? walk, JsonElement output)
    {
        string gate = (Gate ?? throw new InvalidOperationException("No gate waits.")).StepId;
        Outputs[gate] = output.Clone();
        OutputRounds[gate] = RoundsAt(Frames);
        Skipped.Remove(gate);
        if (walk is not null)
        {
            Apply(walk, returned: null);
        }
    }

    /// <summary>
    /// The agent the rounds card names (feature 0016, section 4; DQ-166): the agent of the first step the exhausted loop's
    /// <c>until</c> names, or null when that is no agent step.
    /// </summary>
    public string? ExhaustedLoopAgent()
    {
        if (Held)
        {
            return (Walker.StepAt(Frames) as AgentBlock)?.Agent;
        }

        return Definition.AllBlocks().OfType<AgentBlock>().FirstOrDefault(block => block.StepId == UnmetStep())?.Agent;
    }

    /// <summary>
    /// Feature 0028, round 3 (infosec item 7): the agent of the step whose <c>blocked</c> ended its loop; the rest of that
    /// round did not run, so no part of the loop's condition is named.
    /// </summary>
    public string? BlockedAgent() =>
        BlockedBy is string step ? Definition.AllBlocks().OfType<AgentBlock>().FirstOrDefault(block => block.StepId == step)?.Agent : null;

    /// <summary>Feature 0028, round 2 (infosec I-1): the gate whose answer is the part of the exhausted loop's condition not met.</summary>
    public string? ExhaustedLoopGate() =>
        Held ? null : Definition.AllBlocks().OfType<GateBlock>().FirstOrDefault(block => block.StepId == UnmetStep())?.StepId;

    /// <summary>Feature 0028, round 2: the exhausted loop runs a <c>run</c> step.</summary>
    public bool ExhaustedLoopChecks() =>
        !Held && Walker.ExhaustedLoop(Frames) is LoopBlock loop
        && new WorkflowDefinition(string.Empty, string.Empty, null, [], loop.Steps).AllBlocks().Any(block => block is RunBlock);

    /// <summary>The step whose part of the exhausted loop's condition is not met; the one it names first when all are met.</summary>
    private string? UnmetStep() =>
        Walker.ExhaustedLoop(Frames) is LoopBlock loop ? LoopUnmet.StepOf(loop.Until, this) ?? FirstStep(loop.Until) : null;

    private static string? FirstStep(Condition condition) => condition switch
    {
        CompareCondition compare when compare.Reference.Kind == ReferenceKind.Step => compare.Reference.Name,
        InCondition contains when contains.Reference.Kind == ReferenceKind.Step => contains.Reference.Name,
        SkippedCondition skipped => skipped.StepId,
        AllCondition all => all.Conditions.Select(FirstStep).FirstOrDefault(found => found is not null),
        AnyCondition any => any.Conditions.Select(FirstStep).FirstOrDefault(found => found is not null),
        _ => null,
    };

    /// <summary>
    /// Takes <paramref name="walk"/>: the running step's output when it completed with <paramref name="returned"/>, the
    /// steps it passed over, and its cursor.
    /// </summary>
    public void Apply(Walk walk, JsonElement? returned)
    {
        ArgumentNullException.ThrowIfNull(walk);
        if (returned is JsonElement output && Current is WorkflowBlock ran)
        {
            Outputs[ran.Id!] = output.Clone();
            TakeCheck(ran.Id!, output, Frames);
            OutputRounds[ran.Id!] = RoundsAt(Frames);
            Skipped.Remove(ran.Id!);
            if (ran is AgentBlock)
            {
                // Feature 0016, as built: the step whose agent owns a message after the end is the last agent step.
                LastRan = Frames;
                (Notes, NotesGiven) = ([], false);
            }
        }

        // Feature 0026: a step passed over keeps the fields of the round it last ran in, for with: only; a condition reads null.
        foreach (StepSkipped skip in walk.Events.OfType<StepSkipped>())
        {
            Skipped.Add(skip.Step);
        }

        Frames = walk.Frames;
        Held = walk.Stop == WalkStop.Held;
        CheckAgain = walk.CheckAgain;
        RoundDiff = null;
        CheckTree = null;
        BlockedRoundChanged = false;
        foreach (ConditionEvaluated condition in walk.Events.OfType<ConditionEvaluated>())
        {
            if (condition is { Fingerprint: string fingerprint, Round: int round })
            {
                Rounds[RoundFingerprint.Key(condition.Path)] = new RoundMark(round, fingerprint);
            }
        }

        if (walk.Ended is LoopEndReason ended)
        {
            LoopEnd = ended;
            ConditionEvaluated? ending = walk.Events.OfType<ConditionEvaluated>().LastOrDefault(condition => condition.Ended is not null);
            BlockedBy = ended != LoopEndReason.Blocked ? null : ending?.BlockedStep ?? BlockedStep(walk);
            BlockedRoundRan = ended == LoopEndReason.Blocked && ending?.BlockedStep is not null;
            BlockedRoundMet = BlockedRoundRan && ending!.Met;
        }
        else
        {
            (LoopEnd, BlockedBy, BlockedRoundRan, BlockedRoundMet) = (null, null, false, false);
        }
    }

    /// <summary>The agent step whose <c>blocked</c> ended the walk: the one the cursor is held at, or the one that ran last.</summary>
    private string? BlockedStep(Walk walk) =>
        ((walk.Stop == WalkStop.Held ? Walker.StepAt(walk.Frames) : LastRan is null ? null : Walker.StepAt(LastRan)) as AgentBlock)?.StepId;

    /// <summary>
    /// A reference's value as a condition reads it (AC-6): a field of the step's latest completed execution, the task, or an
    /// input; null for none, and for a step whose latest execution is a skip (feature 0026, round 2: a stale pass never ends a loop).
    /// </summary>
    public JsonElement? Resolve(Reference reference)
    {
        ArgumentNullException.ThrowIfNull(reference);
        switch (reference.Kind)
        {
            case ReferenceKind.Thread when reference.Name == References.Task:
                TaskRead = true;
                return JsonSerializer.SerializeToElement(Task, EventJson.Default.String);
            case ReferenceKind.Thread when reference.Name == References.Diff:
                return Diff is null ? null : JsonSerializer.SerializeToElement(Diff, EventJson.Default.String);
            case ReferenceKind.Input:
                WorkflowInput? input = Definition.Inputs.FirstOrDefault(candidate => candidate.Name == reference.Name);
                TaskRead |= input is { FromTask: true };
                string? text = input is { FromTask: true } ? Task : input?.Default;
                return text is null ? null : JsonSerializer.SerializeToElement(text, EventJson.Default.String);
            case ReferenceKind.Step when !Skipped.Contains(reference.Name) && Outputs.TryGetValue(reference.Name, out JsonElement output):
                return StepMessage.Field(output, reference.Fields);
            default:
                return null;
        }
    }

    public bool IsSkipped(string stepId) => Skipped.Contains(stepId);

    /// <summary>A cursor's frames as stored.</summary>
    public static IReadOnlyList<CursorFrame> Stored(IReadOnlyList<Frame> frames) =>
        [.. frames.Select(frame => new CursorFrame(frame.Index, frame.Round, frame.Branch switch { Branch.Then => "then", Branch.Else => "else", _ => null }))];

    /// <summary>A stored cursor's frames; null when a branch is not <c>then</c> or <c>else</c>.</summary>
    public static IReadOnlyList<Frame>? Read(IReadOnlyList<CursorFrame>? stored)
    {
        if (stored is null)
        {
            return null;
        }

        List<Frame> frames = [];
        foreach (CursorFrame frame in stored)
        {
            if (frame.Branch is not (null or "then" or "else"))
            {
                return null;
            }

            frames.Add(new Frame(frame.I, frame.Round, frame.Branch switch { "then" => Branch.Then, "else" => Branch.Else, _ => null }));
        }

        return frames;
    }

    /// <summary>The thread's values with the running step's new output in place of its last, for a walk that is not yet taken.</summary>
    private sealed class Completing(ThreadWorkflow workflow, string step, JsonElement returned) : IWorkflowValues
    {
        public JsonElement? Resolve(Reference reference) =>
            reference.Kind == ReferenceKind.Step && reference.Name == step ? StepMessage.Field(returned, reference.Fields) : workflow.Resolve(reference);

        public bool IsSkipped(string stepId) => stepId != step && workflow.IsSkipped(stepId);

        public string? RoundDiff => workflow.RoundDiff;

        public RoundMark? LastRound(string loopKey) => workflow.LastRound(loopKey);

        public bool BlockedRoundChanged => workflow.BlockedRoundChanged;

        // The step that completes ran in the round at the cursor; its output is not yet the workflow's.
        public int? RoundOf(string stepId) => stepId == step ? workflow.Walker.Place(workflow.Frames)?.Round : workflow.RoundOf(stepId);

        private readonly CheckHistory _checks = workflow.WithCheck(step, returned, workflow.Frames);

        public bool IsCheckOwed => _checks.IsOwed(workflow.CheckFolders(), workflow.CheckTree);

        public int CheckOrder(string stepId) => _checks.OrderOf(stepId);
    }
}

/// <summary>Feature 0013, sections 3 and 4: starting a workflow thread, its copy, and running its agent steps one after another.</summary>
internal sealed partial class ThreadEngine
{
    private const string WorkflowCopyUnreadableCode = "workflow_copy_unreadable";

    /// <summary>A start refused for no reason the store gave (DQ-149).</summary>
    private const string WorkflowNotLoaded = "The workflow couldn't be loaded.";

    /// <summary>A start refused for a workflow with no agent step (feature 0016, as built): a thread's messages need an agent. The words are DQ-284's.</summary>
    private const string NoAgentStep = "It has no agent step, so there is nothing to start with.";

    private const string SkillOfOneName = "Its agents carry two different skills of one name.";

    /// <summary>As <see cref="NothingRuns"/>, whatever the task is. PLACEHOLDER, DQ-481.</summary>
    private const string NothingEverRuns = "None of its steps would run, whatever the task.";

    /// <summary>A start refused because every step would be passed over for this task (feature 0016, as built).</summary>
    private const string NothingRuns = "Nothing in this workflow runs for this task.";

    /// <summary>The error event's code when a loop's rounds ran out with <c>on_exhausted: fail</c> (feature 0016, section 4).</summary>
    private const string RoundsExhaustedCode = "rounds_exhausted";

    /// <summary>The error event's code when the store refused a write a run depends on (section 3.3).</summary>
    private const string StoreWriteFailedCode = "store_write_failed";

    /// <summary>The most events read in one page while a workflow thread is rebuilt or a header's outcome found.</summary>
    private const int WorkflowEventPage = 200;

    /// <summary>
    /// Section 3: the workflow, then each agent it names, loaded with the same roots; a home workflow only with home agents.
    /// The folder the user chose it in is kept to (as an agent's, review 0001, 3a m-2). Any problem refuses the start with
    /// nothing created, a block 4b runs included.
    /// </summary>
    private async Task<StartThreadResult> StartWorkflowAsync(
        ThreadSource source, string text, Placement? placement, string file, AgentOrigin? from, CheckerChoice? checker, CancellationToken cancellationToken)
    {
        // Feature 0034, AC-2: the project's commands are detected again first if its marker files changed, so the load reads them.
        await RefreshProjectCommandsAsync(source, cancellationToken).ConfigureAwait(false);
        List<DefinitionRoot> roots = Roots(source);
        // Feature 0016, section 6: a home workflow is read from home only, and a project command from the project's own root;
        // section 9: a shipped one from Saffron's own root only.
        WorkflowLoad load = from is AgentOrigin.EveryProject or AgentOrigin.Saffron
            ? await Definitions.LoadWorkflowAsync(roots, file, KindOf(from.Value), cancellationToken).ConfigureAwait(false)
            : await Definitions.LoadWorkflowAsync(roots, file, cancellationToken).ConfigureAwait(false);
        string? refusal = load.Workflow switch
        {
            null => load.Problem?.ToString() ?? WorkflowNotLoaded,
            { Root: not DefinitionRootKind.Project } when from == AgentOrigin.Project => new DefinitionProblem(file, null, "No workflow of this name.").ToString(),
            LoadedWorkflow loaded => CopyProblem(loaded, text),
        };
        if (refusal is not null)
        {
            WorkflowRefusedLog(logger);
            return new AgentRefused(refusal);
        }

        return (source, placement?.Kind) switch
        {
            (ScratchpadSource, WorkspaceKind.Scratchpad or null) => await StartCoreAsync(source, text, agent: null, cancellationToken, load.Workflow, checker).ConfigureAwait(false),
            (ProjectSource project, WorkspaceKind.Worktree or WorkspaceKind.Checkout or null) =>
                await StartProjectOrCancelAsync(project, text, placement, agent: null, cancellationToken, load.Workflow, checker).ConfigureAwait(false),
            _ => throw new ArgumentException("A Scratchpad thread runs in the Scratchpad, and a project thread in a worktree or the project folder.", nameof(placement)),
        };
    }

    /// <summary>The project's commands a workflow being started runs (feature 0034, AC-3): the effective set it was loaded with; none when it names none.</summary>
    private static IReadOnlyDictionary<string, string> WorkflowCommands(LoadedWorkflow loaded) =>
        loaded.ProjectCommands?.Lines ?? new Dictionary<string, string>(StringComparer.Ordinal);

    /// <summary>Why the copy of <paramref name="loaded"/> could not run, or null: the thread runs from its copy, so it is read as it will be.</summary>
    private string? CopyProblem(LoadedWorkflow loaded, string text) => StartProblem(loaded, text)?.Reason;

    /// <summary>
    /// The start's refusal of <paramref name="loaded"/> that no task would change, as an agent may be told it, or null (feature 0038,
    /// AC-5 and AC-8). One that a condition on the task led to is none.
    /// </summary>
    private string? NotStartedForAnyTask(LoadedWorkflow loaded) => StartProblem(loaded, string.Empty)?.Told;

    /// <summary>As <see cref="NotStartedForAnyTask"/>, as the user is told it in the menu (DQ-284): by the start's own rule, so that the two can't disagree.</summary>
    private string? NeverStarts(LoadedWorkflow loaded) => StartProblem(loaded, string.Empty) is { Told: not null } problem ? problem.Reason : null;

    /// <summary>Why the start refuses, and what of it an agent may be told: null when it is only so for this task.</summary>
    private (string Reason, string? Told)? StartProblem(LoadedWorkflow loaded, string text)
    {
        if (WorkflowCopyOf(string.Empty, loaded) is not WorkflowCopyRecord copy)
        {
            // DQ-148: the skill is named where it is known; it always is here, but a copy refused for any other reason is not.
            // An agent is not told the name: one of the two is always from outside the project, and its skills are its file's to say.
            return (SkillNamedTwice(loaded) is string skill ? $"Its agents carry two different skills named {skill}." : SkillOfOneName, SkillOfOneName);
        }

        if (!loaded.Workflow.AllBlocks().OfType<AgentBlock>().Any())
        {
            return (NoAgentStep, NoAgentStep);
        }

        ThreadWorkflow? started = WorkflowFrom(copy, text, WorkflowCommands(loaded), starting: true, findCommands: loaded.FindsCommands);
        bool forThisTask = started is { TaskRead: true };
        string? reason = started switch
        {
            null => WorkflowNotLoaded,
            { Start.Stop: WalkStop.Gate } => forThisTask ? GateFirst : GateAtTheBeginning,
            { Start.Stop: not WalkStop.Step } => forThisTask ? NothingRuns : NothingEverRuns,
            _ => null,
        };
        return reason is null ? null : (reason, forThisTask ? null : reason);
    }

    /// <summary>The first skill name two of its agents carry as different skills, or null (DQ-148).</summary>
    private static string? SkillNamedTwice(LoadedWorkflow workflow)
    {
        Dictionary<string, string> seen = new(StringComparer.Ordinal);
        foreach (LoadedSkill skill in workflow.Agents.SelectMany(agent => agent.Skills))
        {
            if (!seen.TryAdd(skill.Skill.Name, skill.ManifestHash) && seen[skill.Skill.Name] != skill.ManifestHash)
            {
                return skill.Skill.Name;
            }
        }

        return null;
    }

    /// <summary>
    /// The copy written with a workflow thread (section 3): the workflow file, each agent once, each skill once. Null when two
    /// agents carry different skills of one name: a thread's copy holds one skill per name.
    /// </summary>
    private static WorkflowCopyRecord? WorkflowCopyOf(string threadId, LoadedWorkflow workflow)
    {
        Dictionary<string, SkillCopyRecord> skills = new(StringComparer.Ordinal);
        foreach (LoadedSkill skill in workflow.Agents.SelectMany(agent => agent.Skills))
        {
            SkillCopyRecord copy = new(skill.Skill.Name, RootName(skill.Root), skill.ManifestHash, [.. skill.Files.Select(file => new DefinitionFileCopy(file.Path, file.Hash, file.Bytes))]);
            if (!skills.TryAdd(skill.Skill.Name, copy) && skills[skill.Skill.Name].ManifestHash != copy.ManifestHash)
            {
                return null;
            }
        }

        return new WorkflowCopyRecord(
            threadId, workflow.Workflow.File, RootName(workflow.Root), new DefinitionFileCopy(workflow.Workflow.File + WorkflowParser.Extension, workflow.Hash, workflow.Bytes),
            [.. workflow.Agents.Select(agent => new AgentCopyRecord(agent.Agent.Name, RootName(agent.Root), new DefinitionFileCopy(agent.Agent.Name + ".md", agent.Hash, agent.Bytes)))],
            [.. skills.Values],
            JsonSerializer.Serialize(new WorkflowCursor(Frames: [new CursorFrame(0)]), EventJson.Default.WorkflowCursor))
        {
            // Feature 0016, section 6 (infosec I-2 of streams A and B): a run step reads the project's commands only from this copy.
            Commands = workflow.Commands is LoadedCommands commands ? new DefinitionFileCopy(CommandsFile.FileName, commands.Hash, commands.Bytes) : null,
        };
    }

    /// <summary>
    /// The thread's workflow from its copy (sections 3 and 4.5), or null when any part of it is missing or no longer parses,
    /// it uses a block this build does not run, or its cursor does not resolve against it (feature 0016, section 2). The
    /// caller fails the thread closed. Anything else the copy throws as it is read is null too (review of 4a's re-review):
    /// one thread's copy fails that thread closed, and never the load of every other.
    /// </summary>
    /// <param name="starting">
    /// For a thread being started: the stored cursor is not read; the walk from the first block is taken and kept as
    /// <see cref="ThreadWorkflow.Start"/>. A start whose walk stops anywhere but at a step is returned for the caller to refuse.
    /// </param>
    /// <param name="commands">
    /// The project's commands by name as the thread takes them (feature 0034, AC-3 and AC-4): the effective set, never the
    /// project's store or file as they are now.
    /// </param>
    /// <param name="findCommands">
    /// For a thread being started (feature 0034, AC-8): the workflow needs the project's check, which it lacks, and
    /// <c>command-finder</c> may run (<see cref="LoadedWorkflow.FindsCommands"/>): its step is put first. A loaded thread reads
    /// this from its cursor.
    /// </param>
    private ThreadWorkflow? WorkflowFrom(
        WorkflowCopyRecord copy, string task, IReadOnlyDictionary<string, string> commands, IReadOnlyDictionary<string, string>? sessions = null, bool starting = false,
        bool findCommands = false)
    {
        if (copy.FileMissing)
        {
            return null;
        }

        try
        {
            WorkflowDefinition definition = WorkflowParser.Parse(yaml, copy.File.Path, Encoding.UTF8.GetString(copy.File.Bytes));
            if (WorkflowSupport.FirstNotRun(definition) is not null)
            {
                return null;
            }

            Dictionary<string, ThreadAgent> agents = new(StringComparer.Ordinal);
            foreach (AgentCopyRecord agent in copy.Agents)
            {
                AgentDefinition parsed = AgentParser.Parse(yaml, agent.File.Path, Encoding.UTF8.GetString(agent.File.Bytes));
                List<SkillCopyRecord> skills = [];
                foreach (string name in parsed.Skills)
                {
                    if (copy.Skills.FirstOrDefault(skill => skill.Name == name) is not SkillCopyRecord skill)
                    {
                        return null;
                    }

                    skills.Add(skill);
                }

                if (ParseAgent(new ThreadCopyRecord(copy.ThreadId, agent.Name, agent.Root, agent.File, skills)) is not ThreadAgent loaded || loaded.Name != agent.Name)
                {
                    return null;
                }

                agents[agent.Name] = loaded;
            }

            if (definition.AgentNames().Any(name => !agents.ContainsKey(name)))
            {
                return null;
            }

            // Feature 0016, section 6: a copied commands file that no longer parses fails the thread closed. Feature 0034, AC-3: every
            // project command a step needs is in the thread's set, or the thread fails closed; an optional step's that is not is
            // skipped (ADR 0064, point 1).
            if (copy.Commands is DefinitionFileCopy file)
            {
                _ = CommandsFile.Parse(yaml, Encoding.UTF8.GetString(file.Bytes));
            }

            // Feature 0034, AC-8: while command-finder has yet to name the check, a workflow that needs it is not refused for it.
            WorkflowCursor? stored = starting ? null : ReadPayload(copy.CursorJson, EventJson.Default.WorkflowCursor);
            bool finding = starting ? findCommands : stored is { Finder: true, Frames: [{ I: 0 }] };
            if (definition.RequiredProjectCommands().Any(name => !commands.ContainsKey(name) && !(finding && name == StartingCheck.Command)))
            {
                return null;
            }

            ThreadWorkflow workflow = new(definition, agents, task) { Commands = commands, From = OriginOfCopy(copy.Root) };
            if (starting)
            {
                workflow.Start = workflow.Walker.Start(workflow);
                workflow.Apply(workflow.Start, returned: null);
                if (workflow.Start.Stop != WalkStop.Step)
                {
                    // Refused as the workflow is written (a gate first, nothing runs), before any check is put in front of it.
                    return workflow;
                }

                if (findCommands)
                {
                    // Feature 0034, AC-8: command-finder first, then the check before the change it may make possible.
                    workflow = WithCommandFinder(copy.ThreadId, definition, agents, task, commands, workflow.From, Projects.CommandFinder.StartingCheckWouldApply(definition, commands));
                    workflow.Start = workflow.Walker.Start(workflow);
                    workflow.Apply(workflow.Start, returned: null);
                }
                else if (StartingCheck.Applies(definition, commands))
                {
                    // Feature 0023, AC-8: the check runs on the starting tree first.
                    workflow = new(StartingCheck.Before(definition), agents, task) { Commands = commands, From = workflow.From, HasBaseline = true };
                    workflow.Start = workflow.Walker.Start(workflow);
                    workflow.Apply(workflow.Start, returned: null);
                }
            }
            else
            {
                if (stored?.Finder == true)
                {
                    // Feature 0034, AC-8: the same blocks it started with; command-finder runs again only if the cursor is still at it.
                    workflow = WithCommandFinder(copy.ThreadId, definition, agents, task, commands, workflow.From, stored.Baseline == true);
                }
                else if (stored?.Baseline == true)
                {
                    // AC-10: a thread started with the check reads its cursor against the same blocks, and never runs it again.
                    workflow = new(StartingCheck.Before(definition), agents, task) { Commands = commands, From = workflow.From, HasBaseline = true };
                }

                if (!PlaceCursor(workflow, stored))
                {
                    return null;
                }
            }

            foreach ((string step, string handle) in sessions ?? new Dictionary<string, string>())
            {
                workflow.Sessions[step] = handle;
            }

            // What PrepareStep reads, read here: a copy it would throw on is refused with the rest.
            _ = workflow.Agents[workflow.Owner.Agent];
            return workflow;
        }
        catch (Exception failure) when (failure is not OperationCanceledException)
        {
            return null;
        }
    }

    /// <summary>
    /// Puts the stored cursor in <paramref name="workflow"/> (feature 0016, section 2): 4b's frames, or 4a's one index read as
    /// one frame. False when it does not resolve: a step at the cursor that a turn does not run, or no step at it and a step
    /// named as the one that ran last that is no agent step of the workflow.
    /// </summary>
    /// <remarks>
    /// Issue #76: a cursor that names none is one of a workflow no agent step of which has begun yet; <see cref="ApplyWorkflowAsync"/>
    /// holds that against the thread's events.
    /// </remarks>
    private static bool PlaceCursor(ThreadWorkflow workflow, WorkflowCursor? stored)
    {
        (IReadOnlyList<Frame>? frames, IReadOnlyList<Frame>? last) = stored switch
        {
            { Frames: not null } => (ThreadWorkflow.Read(stored.Frames), ThreadWorkflow.Read(stored.LastRan)),
            { Path: [int index] } => ([new Frame(index)], stored.Last is [int ran] ? [new Frame(ran)] : null),
            _ => (null, null),
        };
        if (frames is null || workflow.Walker.Place(frames) is not WorkflowPlace place)
        {
            return false;
        }

        workflow.Frames = frames;
        workflow.LastRan = last;

        // Feature 0028, AC-5: a step held after it said it is blocked is an agent step.
        workflow.Held = stored?.Held == true && place.Kind == PlaceKind.Step;

        // Feature 0051, AC-15: only a loop's check can be run again before it ends.
        workflow.CheckAgain = stored?.CheckAgain == true;
        if (workflow.CheckAgain && (workflow.Held || !workflow.Walker.IsCheckInLoop(frames)))
        {
            return false;
        }

        return place.Kind == PlaceKind.Step
            ? workflow.Held ? workflow.Walker.StepAt(frames) is AgentBlock && last is not null : workflow.Current is not null

            // A step that is named must be read, and be an agent step: only a cursor that names none has none.
            : last is null ? stored is { LastRan: null, Last: null } : workflow.Walker.StepAt(last) is AgentBlock;
    }

    /// <summary>
    /// A workflow thread at load (section 4.5): from its copy, cursor and step sessions, its task, and each step's latest
    /// output from its <c>step_finished</c> events. A copy that cannot be read leaves the thread marked: it is never the
    /// assistant, gets no tools, and every turn fails before the provider starts (section 3, "What 4a must keep").
    /// </summary>
    private async Task ApplyWorkflowAsync(ThreadEntry entry, WorkflowThreadRecord stored, CancellationToken cancellationToken)
    {
        IReadOnlyList<StoredEvent> first = await store.ReadEventsAfterAsync(entry.Id, 0, 1, [EventKinds.Message], cancellationToken).ConfigureAwait(false);
        string task = first.Count == 1 ? ReadPayload(first[0].PayloadJson, EventJson.Default.MessagePayload)?.Text ?? string.Empty : string.Empty;
        if (WorkflowFrom(stored.Copy, task, entry.CommandSet.Lines, stored.Sessions) is not ThreadWorkflow workflow)
        {
            CannotRead();
            return;
        }

        long after = 0;
        StoredEvent? lastHeader = null;
        StepStartedPayload? begun = null;

        // Feature 0026: the rounds each step last started in, which its next step_finished's output is from.
        Dictionary<string, IReadOnlyList<int>> startedIn = new(StringComparer.Ordinal);
        Dictionary<string, IReadOnlyList<Frame>> startedAt = new(StringComparer.Ordinal);
        while (true)
        {
            IReadOnlyList<StoredEvent> page = await store.ReadEventsAfterAsync(
                entry.Id, after, WorkflowEventPage, [EventKinds.StepFinished, EventKinds.StepStarted, EventKinds.Skipped, EventKinds.Condition], cancellationToken).ConfigureAwait(false);
            foreach (StoredEvent stored2 in page)
            {
                if (stored2.Kind == EventKinds.Condition)
                {
                    // Feature 0028, AC-1: each loop's last judged round, which the next is compared with.
                    if (ReadPayload(stored2.PayloadJson, EventJson.Default.ConditionPayload) is { Fingerprint: string fingerprint, Round: int round } condition
                        && ThreadWorkflow.Read(condition.Path) is IReadOnlyList<Frame> path)
                    {
                        workflow.Rounds[RoundFingerprint.Key(path)] = new RoundMark(round, fingerprint);
                    }
                }
                else if (stored2.Kind == EventKinds.StepStarted)
                {
                    StepStartedPayload? started = ReadPayload(stored2.PayloadJson, EventJson.Default.StepStartedPayload);
                    if (started is { Step: string startedStep })
                    {
                        startedIn[startedStep] = GivenValues.RoundsOf(started);
                        startedAt[startedStep] = ThreadWorkflow.Read(started.Frames) ?? [];
                    }

                    if (started is { Begins: true })
                    {
                        (lastHeader, begun) = (stored2, started);
                    }
                }
                else if (stored2.Kind == EventKinds.Skipped)
                {
                    // Feature 0016, section 1: a skip is the step's latest execution. Feature 0026: its fields are kept for
                    // with:, marked with the round they are from; a condition reads them as null.
                    if (ReadPayload(stored2.PayloadJson, EventJson.Default.SkippedPayload) is { Step: string skipped })
                    {
                        workflow.Skipped.Add(skipped);
                    }
                }
                else if (ReadPayload(stored2.PayloadJson, EventJson.Default.StepFinishedPayload) is { Outcome: StepOutcomes.Completed, Step: string step, Output: JsonElement output })
                {
                    workflow.Outputs[step] = output.Clone();
                    workflow.TakeCheck(step, output, startedAt.GetValueOrDefault(step) ?? []);
                    workflow.OutputRounds[step] = startedIn.GetValueOrDefault(step) ?? [];
                    workflow.Skipped.Remove(step);
                }
            }

            if (page.Count < WorkflowEventPage)
            {
                break;
            }

            after = page[^1].Seq;
        }

        if (workflow is { Current: null, LastRan: null } && begun is not null)
        {
            // Issue #76: the walk leaves an agent step only once it completed, and the cursor then names it. An agent step has begun
            // and none is named, so the cursor is damaged.
            CannotRead();
            return;
        }

        entry.Workflow = workflow;
        WorkflowCursor? cursor = ReadPayload(stored.Copy.CursorJson, EventJson.Default.WorkflowCursor);
        workflow.Notes = await NotesFromStoreAsync(entry.Id, cursor?.Notes ?? [], cancellationToken).ConfigureAwait(false);
        workflow.NotesGiven = workflow.Notes.Count > 0 && cursor?.NotesGiven == true;
        workflow.Header = lastHeader is null ? null : await HeaderAsync(entry.Id, lastHeader, cancellationToken).ConfigureAwait(false);
        workflow.BegunAt = begun switch
        {
            { Frames: not null } => ThreadWorkflow.Read(begun.Frames),
            { Path: [int index] } => [new Frame(index)],
            _ => null,
        };
        PrepareStep(entry, begins: false, ops: null);

        void CannotRead()
        {
            entry.Agent = null;
            entry.UnreadableWorkflow = stored.Copy;
            WorkflowCopyUnreadable(logger, entry.Id);
        }
    }

    /// <summary>The messages the stored cursor names as its notes (issue #36), in its order; a seq that is no message of the user's is passed over.</summary>
    private async Task<IReadOnlyList<RoundNote>> NotesFromStoreAsync(string threadId, IReadOnlyList<long> seqs, CancellationToken cancellationToken)
    {
        List<RoundNote> notes = [];
        foreach (long seq in seqs)
        {
            IReadOnlyList<StoredEvent> found = await store.ReadEventsAfterAsync(threadId, seq - 1, 1, [EventKinds.Message], cancellationToken).ConfigureAwait(false);
            if (found is [StoredEvent message] && message.Seq == seq && ReadPayload(message.PayloadJson, EventJson.Default.MessagePayload) is { Role: MessageRoles.User } payload)
            {
                notes.Add(new RoundNote(seq, payload.Said().ToSend()));
            }
        }

        return notes;
    }

    /// <summary>
    /// Points the thread at the step its next turn runs (section 4.2), under the thread's lock: its agent, model and session.
    /// After the end, the last step's (AC-10). A step that begins with <c>context: fresh</c> forgets its earlier session (AC-7).
    /// </summary>
    private void PrepareStep(ThreadEntry entry, bool begins, List<WriteOp>? ops)
    {
        if (entry.Workflow is not ThreadWorkflow workflow)
        {
            return;
        }

        AgentBlock owner = workflow.Owner;
        if (begins && workflow.Running is AgentBlock running && running.Context == StepContext.Fresh && workflow.Sessions.Remove(running.StepId))
        {
            ops?.Add(new SetStepSession(entry.Id, running.StepId, null));
        }

        ThreadAgent agent = workflow.Agents[owner.Agent];
        entry.Agent = agent;
        entry.ModelAlias = agent.Model ?? settings.DefaultModelAlias;
        entry.Session = workflow.Sessions.GetValueOrDefault(owner.StepId);
    }

    /// <summary>The write that records <paramref name="handle"/> as the thread's session: a workflow step's, or the thread's own. Under the thread's lock.</summary>
    private WriteOp SessionOp(ThreadEntry entry, string? handle)
    {
        if (entry.Workflow is not ThreadWorkflow workflow)
        {
            return new SetThreadSession(entry.Id, handle, time.GetUtcNow());
        }

        string step = workflow.Owner.StepId;
        if (handle is null)
        {
            workflow.Sessions.Remove(step);
        }
        else
        {
            workflow.Sessions[step] = handle;
        }

        return new SetStepSession(entry.Id, step, handle);
    }

    /// <summary>
    /// What a turn sends when the user sends <paramref name="text"/> (section 4.4): a workflow step with no session yet, or that
    /// has not begun (its session is an earlier round's), is sent what it is given, then the words; anything else, the words alone. Under the thread's lock.
    /// </summary>
    /// <remarks>
    /// Issue #36: a step whose session does not hold the user's notes for its round yet is sent all of it too; past the
    /// workflow's end, notes that still wait go ahead of the words to the step that ran last.
    /// </remarks>
    /// <param name="givenNeverHad">Issue #80: the session is there, and never had what the running step is given.</param>
    private static string? StepText(ThreadEntry entry, string? text, bool givenNeverHad = false)
    {
        if (entry.Workflow is { NotesWaitForMessage: true } waiting)
        {
            return waiting.AheadOfMessage(text);
        }

        if (entry.Workflow is not { Running: AgentBlock } workflow || (entry.Session is not null && workflow.RunningBegun && !givenNeverHad && (workflow.Notes.Count == 0 || workflow.NotesGiven)))
        {
            return null;
        }

        string given = workflow.ToSend();
        return string.IsNullOrEmpty(text) ? given : given + "\n\n" + text;
    }

    /// <summary>A <c>step_started</c>'s payload: the workflow step's id and place when one runs, and on its first start the size it was sent.</summary>
    /// <remarks>Feature 0016: with the step's round, its number in file order, and the cursor it runs at.</remarks>
    /// <remarks>
    /// Feature 0016, as built: a run or report step's start is written as a gate's is: no agent or model (Saffron runs it), no
    /// <c>begins</c> and so no header row; its command's row, or the report's event, is what the thread shows of it.
    /// </remarks>
    private static string StepStartedJson(ThreadEntry entry, RunId runId, int? attempt = null, int? given = null, bool? resumed = null)
    {
        ThreadWorkflow? workflow = entry.Workflow is { Current: not null } current ? current : null;
        WorkflowBlock? step = workflow?.Current;
        AgentBlock? agentStep = step as AgentBlock;
        WorkflowPlace? place = workflow?.Place;
        bool ownStep = step is not null && agentStep is null;
        StepStartedPayload payload = new(
            ownStep ? string.Empty : AgentNameOf(entry), ownStep ? string.Empty : entry.ModelAlias, runId.Value,
            ownStep ? null : entry.Agent?.Hash ?? entry.UnreadableCopy?.AgentFile.Hash, attempt, step?.Id,
            workflow is null ? null : [.. workflow.Frames.Select(frame => frame.Index)], agentStep is not null && given is not null ? true : null, agentStep is null ? null : given,
            place?.Round, place?.Number, workflow is null ? null : ThreadWorkflow.Stored(workflow.Frames),
            AgentRoot: ownStep ? null : entry.Agent?.Copy.AgentRoot ?? entry.UnreadableCopy?.AgentRoot,
            WorkflowRoot: ownStep || entry.Workflow is null ? null : RootNameOf(entry.Workflow.From),
            Resumed: agentStep is null ? null : resumed);
        return JsonSerializer.Serialize(payload, EventJson.Default.StepStartedPayload);
    }

    /// <summary>The <c>step_finished</c> of the step that ran, with its id when it is a workflow step.</summary>
    private static StepFinishedPayload WithStep(ThreadEntry entry, StepFinishedPayload payload) =>
        (entry.Workflow?.Current ?? entry.Workflow?.AtGateAgain) is WorkflowBlock step ? payload with { Step = step.Id, Found = step.Id == Projects.CommandFinder.StepId ? entry.Workflow?.Header?.Search?.Found : null } : payload;

    /// <summary>A started step's header row (section 6), when <paramref name="stored"/> begins a workflow step.</summary>
    private static StepHeaderItem? NewHeader(StoredEvent stored) =>
        ReadPayload(stored.PayloadJson, EventJson.Default.StepStartedPayload) is { Begins: true, Step: string step, Path: [int at, ..] } started
            ? new StepHeaderItem(stored.Seq, started.Number ?? at + 1, step, started.Agent, started.Model, Round: started.Round, Loop: LoopName(started.Frames))
            {
                Search = step == Projects.CommandFinder.StepId ? new CommandSearch(Found: null) : null,
            }
            : null;

    /// <summary>
    /// Which run of the innermost loop a step ran in (third review of stream B, item 3): its frames up to that loop's, each
    /// written with its index and, but for that loop's own, its round and branch; null outside a loop. So every round of one
    /// run reads the same, and another loop, or the same loop in another round of a loop around it, reads differently.
    /// </summary>
    private static string? LoopName(IReadOnlyList<CursorFrame>? frames)
    {
        int innermost = frames is null ? -1 : frames.Count - 1;
        while (innermost >= 0 && frames![innermost].Round is null)
        {
            innermost--;
        }

        if (innermost < 0)
        {
            return null;
        }

        return string.Join('.', frames!.Take(innermost + 1).Select((frame, index) => index == innermost
            ? frame.I.ToString(CultureInfo.InvariantCulture)
            : string.Create(CultureInfo.InvariantCulture, $"{frame.I}{(frame.Round is int round ? $"r{round}" : string.Empty)}{frame.Branch}")));
    }

    /// <summary>Draws the running step's outcome on its header row (section 6), with its agent's own word (feature 0047, DQ-484). Under the thread's lock.</summary>
    private static void MarkHeader(ThreadEntry entry, StepOutcome outcome, StepWord? word = null)
    {
        if (entry.Workflow is { Header: StepHeaderItem header } workflow && (header.Outcome != outcome || header.Word != word))
        {
            workflow.Header = header with { Outcome = outcome, Word = word };
            Post(entry, new ItemReplaced(workflow.Header));
        }
    }

    /// <summary>The word the running step's agent ends it with, from what it returned; null for a step of Saffron's own. Under the thread's lock.</summary>
    private static StepWord? WordOf(ThreadEntry entry, JsonElement? returned) =>
        entry.Workflow is { Current: AgentBlock { Own: false } step } workflow ? StepWords.Of(workflow.Definition, step.StepId, returned, ReturnedTypes(entry)) : null;

    /// <summary>
    /// A step header with its outcome, read from the events after it up to the next step's header (section 6): the step's
    /// last end decides; a run of it started after that end shows nothing. A completed end is Handed off when a
    /// <c>handoff</c> from the step follows it, whether or not the next step has begun (a pause, a quit or a block can stop
    /// the thread between the two), and Done when none does.
    /// </summary>
    private async Task<StepHeaderItem?> HeaderAsync(string threadId, StoredEvent started, CancellationToken cancellationToken)
    {
        if (NewHeader(started) is not StepHeaderItem header)
        {
            return null;
        }

        WorkflowDefinition? definition = header.Search is null && catalog.Find(new ThreadId(threadId)) is ThreadEntry entry ? DefinitionOf(entry) : null;
        string? last = null;
        StepWord? word = null;
        bool handedOff = false;
        bool another = false;
        LoopEndReason? loopEnd = null;
        int? found = null;
        long after = started.Seq;
        while (!another)
        {
            IReadOnlyList<StoredEvent> page = await store.ReadEventsAfterAsync(
                threadId, after, WorkflowEventPage, [EventKinds.StepStarted, EventKinds.StepFinished, EventKinds.Handoff, EventKinds.Condition, EventKinds.Request], cancellationToken)
                .ConfigureAwait(false);
            foreach (StoredEvent stored in page)
            {
                if (stored.Kind == EventKinds.Condition)
                {
                    // Feature 0028, AC-6: a loop that ended after this step says why on its header.
                    loopEnd = EndedOf(ReadPayload(stored.PayloadJson, EventJson.Default.ConditionPayload)?.Ended) ?? loopEnd;
                }
                else if (stored.Kind == EventKinds.Request)
                {
                    if (ReadPayload(stored.PayloadJson, EventJson.Default.RequestPayload) is { Kind: WorkflowDecisions.RoundsExhausted, Held: true })
                    {
                        loopEnd = LoopEndReason.Blocked;
                    }
                }
                else if (stored.Kind == EventKinds.StepStarted)
                {
                    StepStartedPayload? payload = ReadPayload(stored.PayloadJson, EventJson.Default.StepStartedPayload);
                    if (payload?.Begins == true)
                    {
                        another = true;
                        break;
                    }

                    if (payload?.Step == header.Step)
                    {
                        (last, handedOff, loopEnd, word) = (null, false, null, null);
                    }
                }
                else if (stored.Kind == EventKinds.Handoff)
                {
                    handedOff = last == StepOutcomes.Completed && ReadPayload(stored.PayloadJson, EventJson.Default.HandoffPayload)?.From == header.Step;
                }
                else if (ReadPayload(stored.PayloadJson, EventJson.Default.StepFinishedPayload) is { } finished && finished.Step == header.Step)
                {
                    (last, handedOff, found) = (finished.Outcome, false, finished.Found);
                    word = last == StepOutcomes.Completed && definition is not null ? StepWords.Of(definition, header.Step, finished.Output, finished.Types) : null;
                }
            }

            if (page.Count < WorkflowEventPage)
            {
                break;
            }

            after = page[^1].Seq;
        }

        return header with
        {
            LoopEnd = loopEnd,
            Word = word,
            Search = header.Search is null ? null : new CommandSearch(found),
            Outcome = last switch
            {
                StepOutcomes.Completed => handedOff ? StepOutcome.HandedOff : StepOutcome.Done,
                StepOutcomes.Failed => StepOutcome.Failed,
                _ => StepOutcome.None,
            },
        };
    }

    /// <summary>The header rows of the steps that began between <paramref name="firstSeq"/> and <paramref name="lastSeq"/>, both included.</summary>
    private async Task<List<ThreadItem>> HeadersAsync(string threadId, long firstSeq, long lastSeq, CancellationToken cancellationToken)
    {
        List<ThreadItem> headers = [];
        foreach (StoredEvent stored in (await StepStartsAsync(threadId, firstSeq, lastSeq, cancellationToken).ConfigureAwait(false)).OrderBy(stored => stored.Seq))
        {
            if (await HeaderAsync(threadId, stored, cancellationToken).ConfigureAwait(false) is StepHeaderItem header)
            {
                headers.Add(header);
            }
        }

        return headers;
    }

    /// <summary>The <c>step_started</c> events between <paramref name="firstSeq"/> and <paramref name="lastSeq"/>, both included, in no order.</summary>
    private async Task<List<StoredEvent>> StepStartsAsync(string threadId, long firstSeq, long lastSeq, CancellationToken cancellationToken)
    {
        List<StoredEvent> started = [];
        long before = lastSeq + 1;
        while (true)
        {
            IReadOnlyList<StoredEvent> page = await store.ReadEventsAsync(threadId, before, WorkflowEventPage, [EventKinds.StepStarted], cancellationToken).ConfigureAwait(false);
            started.AddRange(page.Where(stored => stored.Seq >= firstSeq));
            if (page.Count < WorkflowEventPage || page[0].Seq < firstSeq)
            {
                break;
            }

            before = page[0].Seq;
        }

        return started;
    }

    /// <summary>What follows a workflow step that completed with another after it.</summary>
    private abstract record AfterStep;

    /// <summary>The next step began: its ids and what it is sent.</summary>
    private sealed record NextStepBegun(string StepExecutionId, RunId RunId, string Text) : AfterStep;

    /// <summary>The turn ends with <paramref name="End"/>; with <paramref name="Between"/>, stopped between the steps after the handoff.</summary>
    /// <param name="Carried">
    /// Writes a refused handoff had made and the turn's end must still make (infosec N-5): the step's message and its open
    /// calls, closed in memory by the handoff. Null for none.
    /// </param>
    private sealed record EndOfTurn(TurnEnd End, ThreadStateReason? Between, IReadOnlyList<WriteOp>? Carried = null) : AfterStep;

    /// <summary>
    /// The step that ran completed with its declared output and the workflow has another (section 4.2): in one command, the
    /// step's end, the handoff, the cursor and the next step's start. The thread stays Working, with no <c>state_changed</c>.
    /// The next step begins only when it would be sent now: a turn stopped as the step ended (a pause or a quit), or a block
    /// found by <paramref name="block"/>'s check, stops the thread between the steps instead (review of 4a, item 6; infosec
    /// I-3). A thread being deleted, or one whose store refused a write, ends as it is. The step's returned block and the
    /// next step's header are shown, and the handoff logged, only once the store holds them (infosec N-1, N-3).
    /// </summary>
    /// <param name="approval">The check made for the next step: it runs on this approval.</param>
    /// <param name="skipped">Feature 0035, AC-3: the step that ends was passed over once begun, with this reason; null when it ran.</param>
    private async Task<AfterStep> HandOffAsync(
        ThreadEntry entry, ActiveTurn turn, string stepExecutionId, JsonElement returned, RuntimeApproval approval, SendBlock block, string? skipped = null)
    {
        string nextStep = Guid.CreateVersion7(time.GetUtcNow()).ToString("N");
        RunId runId = new(Guid.CreateVersion7(time.GetUtcNow()).ToString("N"));
        Completed completed = new(Returned: returned) { Skipped = skipped };
        string text;
        ValueTask written;
        HandOffUndo? undo = null;
        List<WriteOp> closes = [];
        List<ThreadItem> shown = [];
        StepHeaderItem? handedOff;
        long firstSeq;
        Dictionary<string, KeptCommand> openCommands = KeepOpenCommands(entry);
        try
        {
            using (entry.Enter())
            {
                if (entry.Deleted || turn.Reason == StopReason.StorageFailed)
                {
                    return new EndOfTurn(completed, Between: null);
                }

                if (turn.Token.IsCancellationRequested || block != SendBlock.None)
                {
                    return new EndOfTurn(completed, turn.Token.IsCancellationRequested ? ThreadStateReason.Paused : ThreadStateReason.None);
                }

                ThreadWorkflow workflow = entry.Workflow!;
                Walk walk = workflow.AfterStep(returned);
                if (walk.Stop != WalkStop.Step)
                {
                    // Not reached: the caller hands off only to a step. The turn's end takes the walk.
                    return new EndOfTurn(completed, Between: null);
                }

                if (entry.Live is not null)
                {
                    closes.Add(CloseLive(entry, stepExecutionId, finalText: null, interrupted: false));
                }

                CloseOpenCalls(entry, stepExecutionId, closes, openCommands);
                List<WriteOp> ops = [.. closes];
                undo = new HandOffUndo(workflow, entry, turn);
                StepFinishedPayload finished = WithStep(entry, new StepFinishedPayload(StepOutcomes.Completed, returned, ReturnedTypes(entry), Skipped: skipped).WithDiff(turn.TakeGivenDiff()));
                StoredEvent stepEnd = NewEvent(entry, EventKinds.StepFinished, JsonSerializer.Serialize(finished, EventJson.Default.StepFinishedPayload), stepExecutionId);
                ops.Add(new AppendEvent(stepEnd));
                firstSeq = stepEnd.Seq;
                if (EventProjection.ReturnedOf(stepEnd.Seq, finished) is ReturnedItem returnedItem)
                {
                    shown.Add(returnedItem);
                }

                WriteHandOff(entry, workflow, walk, returned, stepExecutionId, ops, out handedOff);
                turn.Approval = approval;
                entry.FinishedCalls = 0;
                entry.ReplyStarted = false;
                entry.CommandDirectory = null;
                entry.CommandResults.Clear();
                entry.DeniedTails.Clear();
                entry.SaffronSays.Clear();
                // Feature 0016: a run or report step is sent nothing; Saffron runs it as the turn goes on.
                text = workflow.ToSend();
                StoredEvent started = NewEvent(entry, EventKinds.StepStarted, StepStartedJson(entry, runId, given: workflow.Running is null ? null : text.Length), nextStep);
                ops.Add(new AppendEvent(started));
                if (workflow.Running is not null)
                {
                    workflow.Header = NewHeader(started);
                    workflow.BegunAt = workflow.Frames;
                    shown.Add(workflow.Header!);
                }

                written = Queue(new WriteCommand(ops, Flush: true));
            }

            await written.ConfigureAwait(false);
        }
#pragma warning disable CA1031 // As in HeldStepWrittenAsync: any other exception would leave the thread working with no turn (issue #56).
        catch (Exception failure) when (undo is not null)
#pragma warning restore CA1031
        {
            // Review of 4a, item 5: nothing of the handoff is stored, so memory goes back to the finishing step, which fails
            // there and is run again by Retry. No view was shown the next step. The step's message and calls, closed in
            // memory, are written with its failure (infosec N-5).
            LogNotWritten(failure);
            using (entry.Enter())
            {
                undo.Apply();
                PrepareStep(entry, begins: false, ops: null);
            }

            return new EndOfTurn(new Failed(RunErrorKind.StorageFailed, Retryable: true, RetryAfter: null, StoreWriteFailedCode), Between: null, closes);
        }

        using (entry.Enter())
        {
            // One change, one batch (re-review of 4a's second round, suggestion 1): the step's returned block, the next
            // step's header, the finishing step's header handed off, and the composer. An observer that subscribed after the
            // handoff's seqs were given out read the rows from the store: it is told of the composer only, never twice.
            ComposerChanged composer = new(Composer(entry));
            List<ThreadDelta> rows = [new ItemsAppended(shown)];
            if (handedOff is not null)
            {
                rows.Add(new ItemReplaced(handedOff));
            }

            rows.Add(composer);
            foreach (ThreadSubscription subscriber in entry.Subscribers)
            {
                subscriber.Post(subscriber.Watermark < firstSeq ? rows : [composer]);
            }

            HandedOff(logger, entry.Workflow!.Place.Number ?? 0, entry.Workflow.Walker.StepCount);
        }

        // Feature 0037, AC-11: the thread works on, so nothing else says that it is at another step.
        catalog.AllRowsChanged.Publish(entry);

        return new NextStepBegun(nextStep, runId, text);
    }

    /// <summary>
    /// The handoff from the running step, which completed with <paramref name="returned"/>, to the next (section 4.2): its
    /// output kept, its header handed off, the events of <paramref name="walk"/> (feature 0016: conditions and skips), the
    /// <c>handoff</c> event and the cursor, and the thread pointed at the next step, whose context is applied as it begins.
    /// Under the thread's lock.
    /// </summary>
    /// <param name="walk">Where the running step's end goes: to a step.</param>
    /// <param name="handedOff">
    /// The finishing step's header, handed off, which the caller must post; null when it has none. It is not posted here, so
    /// each caller posts it as its own path posts rows: the next step's handoff once the write is stored (a refused write
    /// must never have shown it handed off; re-review of 4a's second round, N-1), a stopping handoff with the rest of its end
    /// (third re-review of 4a, Major). An out parameter, so that no caller can drop it without naming it.
    /// </param>
    private void WriteHandOff(ThreadEntry entry, ThreadWorkflow workflow, Walk walk, JsonElement returned, string stepExecutionId, List<WriteOp> ops, out StepHeaderItem? handedOff)
    {
        WorkflowBlock from = workflow.Current!;
        StepWord? word = WordOf(entry, returned);
        workflow.Apply(walk, returned);

        // Feature 0016: only an agent step has a header to hand off; a run or report step leaves the last one as it is.
        handedOff = from is AgentBlock && workflow.Header is StepHeaderItem header ? header with { Outcome = StepOutcome.HandedOff, Word = word } : null;

        // Feature 0028, AC-6: a loop that ended and goes on (on_exhausted: continue) says why on the latest header.
        if (walk.Ended is LoopEndReason ended && (handedOff ?? workflow.Header) is StepHeaderItem marked && marked.LoopEnd != ended)
        {
            handedOff = marked with { LoopEnd = ended };
        }

        if (from is AgentBlock || handedOff is not null)
        {
            workflow.Header = handedOff;
        }

        WorkflowBlock to = workflow.Current!;
        AppendWalk(entry, walk, stepExecutionId, ops);
        ops.Add(new AppendEvent(NewEvent(entry, EventKinds.Handoff, JsonSerializer.Serialize(new HandoffPayload(from.Id!, to.Id!), EventJson.Default.HandoffPayload), stepExecutionId)));
        ops.Add(new SetWorkflowCursor(entry.Id, workflow.CursorJson()));
        PrepareStep(entry, begins: true, ops);
    }

    /// <summary>The <c>condition</c> and <c>skipped</c> events of <paramref name="walk"/>, in its order (feature 0016, sections 3 and 4). Never a value.</summary>
    private void AppendWalk(ThreadEntry entry, Walk walk, string? stepExecutionId, List<WriteOp> ops)
    {
        foreach (WalkEvent walked in walk.Events)
        {
            (string kind, string payload) = walked switch
            {
                ConditionEvaluated condition => (EventKinds.Condition, JsonSerializer.Serialize(
                    new ConditionPayload(ThreadWorkflow.Stored(condition.Path), condition.Kind, condition.Result, condition.Round)
                    {
                        Fingerprint = condition.Fingerprint,
                        Ended = condition.Ended is LoopEndReason ended ? EndedWord(ended) : null,
                        CheckAgain = condition.CheckAgain ? true : null,
                        CheckPassedOver = condition.CheckPassedOver,
                    },
                    EventJson.Default.ConditionPayload)),
                StepSkipped skipped => (EventKinds.Skipped, JsonSerializer.Serialize(new SkippedPayload(skipped.Step, ThreadWorkflow.Stored(skipped.Path), skipped.Reason), EventJson.Default.SkippedPayload)),
                _ => throw new InvalidOperationException("A walk event of a kind this build does not know."),
            };
            ops.Add(new AppendEvent(NewEvent(entry, kind, payload, stepExecutionId)));
        }
    }

    /// <summary>What a handoff changes in memory, as it was before, to put back when the store refuses it (review of 4a, item 5).</summary>
    /// <remarks>
    /// The seqs the refused handoff numbered (its events and the next step's start) are not given back: the next event takes
    /// the seq after them, and the gap is intended. Nothing reads seq as contiguous; every reader orders by it and pages from
    /// a seq it was given (infosec, re-review of 4a's second round).
    /// </remarks>
    private sealed class HandOffUndo(ThreadWorkflow workflow, ThreadEntry entry, ActiveTurn turn)
    {
        private readonly WorkflowMemory _memory = new(workflow);
        private readonly RuntimeApproval? _approval = turn.Approval;
        private readonly int _finishedCalls = entry.FinishedCalls;

        public void Apply()
        {
            _memory.Restore();
            entry.FinishedCalls = _finishedCalls;

            // Not observable today: a refused handoff ends the turn as storage_failed, whose end reads no approval (only a
            // completed or credential-rejected end does). Put back so memory never holds the next step's check for this one.
            turn.Approval = _approval;
        }
    }

    /// <summary>
    /// What a move of the cursor changes in a workflow's memory, as it was before, to put back when the store refuses the
    /// command that moves it (review of 4a, item 5; review of feature 0016's stream A, Major 1): the cursor, the step that ran
    /// last, the latest header and where it began, the outputs and their rounds, the skips, the sessions, why a loop ended, and the
    /// user's notes for its next round. Not <see cref="ThreadWorkflow.CheckTree"/>: the files may have changed by the next walk, which with none has the check run (feature 0051, AC-15).
    /// </summary>
    private sealed class WorkflowMemory(ThreadWorkflow workflow)
    {
        private readonly IReadOnlyList<Frame> _frames = workflow.Frames;
        private readonly IReadOnlyList<Frame>? _lastRan = workflow.LastRan;
        private readonly IReadOnlyList<Frame>? _begunAt = workflow.BegunAt;
        private readonly StepHeaderItem? _header = workflow.Header;
        private readonly Dictionary<string, JsonElement> _outputs = new(workflow.Outputs, StringComparer.Ordinal);
        private readonly HashSet<string> _skipped = new(workflow.Skipped, StringComparer.Ordinal);
        private readonly Dictionary<string, string> _sessions = new(workflow.Sessions, StringComparer.Ordinal);
        private readonly Dictionary<string, RoundMark> _rounds = new(workflow.Rounds, StringComparer.Ordinal);
        private readonly bool _held = workflow.Held;
        private readonly (IReadOnlyList<RoundNote>, bool) _notes = (workflow.Notes, workflow.NotesGiven);
        private readonly LoopEndReason? _loopEnd = workflow.LoopEnd;
        private readonly string? _blockedBy = workflow.BlockedBy;
        private readonly string? _roundDiff = workflow.RoundDiff;
        private readonly Dictionary<string, IReadOnlyList<int>> _outputRounds = new(workflow.OutputRounds, StringComparer.Ordinal);
        private readonly CheckHistory _checks = workflow.Checks;
        private readonly bool _checkAgain = workflow.CheckAgain;
        private readonly bool _blockedRoundRan = workflow.BlockedRoundRan;
        private readonly bool _blockedRoundMet = workflow.BlockedRoundMet;
        private readonly bool _blockedRoundChanged = workflow.BlockedRoundChanged;

        public void Restore()
        {
            Put(workflow.Rounds, _rounds);
            workflow.Held = _held;
            (workflow.Notes, workflow.NotesGiven) = _notes;
            workflow.LoopEnd = _loopEnd;
            workflow.BlockedBy = _blockedBy;
            workflow.RoundDiff = _roundDiff;
            workflow.PutBack(_checks);
            workflow.CheckAgain = _checkAgain;
            Put(workflow.OutputRounds, _outputRounds);
            workflow.BlockedRoundRan = _blockedRoundRan;
            workflow.BlockedRoundMet = _blockedRoundMet;
            workflow.BlockedRoundChanged = _blockedRoundChanged;
            workflow.Frames = _frames;
            workflow.LastRan = _lastRan;
            workflow.BegunAt = _begunAt;
            workflow.Header = _header;
            Put(workflow.Outputs, _outputs);
            workflow.Skipped.Clear();
            workflow.Skipped.UnionWith(_skipped);
            Put(workflow.Sessions, _sessions);
        }

        private static void Put<T>(Dictionary<string, T> into, Dictionary<string, T> from)
        {
            into.Clear();
            foreach ((string key, T value) in from)
            {
                into[key] = value;
            }
        }
    }

    [LoggerMessage(EventId = 1103, Level = LogLevel.Warning, Message = "Thread {ThreadId}: its copy of its workflow can no longer be read; its turns fail and it is given no tools")]
    private static partial void WorkflowCopyUnreadable(ILogger logger, string threadId);

    // Feature 0013, AC-11: positions only; never a step id, a file's text, a value or a message.
    [LoggerMessage(EventId = 1104, Level = LogLevel.Information, Message = "A workflow step handed off: step {Position} of {Steps} begins")]
    private static partial void HandedOff(ILogger logger, int position, int steps);

    [LoggerMessage(EventId = 1105, Level = LogLevel.Information, Message = "A thread was not started: its workflow could not be loaded")]
    private static partial void WorkflowRefusedLog(ILogger logger);
}
