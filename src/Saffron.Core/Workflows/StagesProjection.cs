using System.Globalization;
using System.Text.Json;
using Saffron.Contracts.Threads;
using Saffron.Core.Storage;
using Saffron.Core.Text;
using Saffron.Core.Threads;

namespace Saffron.Core.Workflows;

/// <summary>
/// A workflow thread's Stages and strip (feature 0018, section 1; ADR 0061, points 1 and 3): a pure function of its events
/// and its copy, never stored. The same log gives the same view after a restart.
/// </summary>
public static class StagesProjection
{
    /// <summary>The view of <paramref name="events"/>, in seq order, over the thread's copy <paramref name="definition"/>.</summary>
    public static StagesView Build(IEnumerable<StoredEvent> events, WorkflowDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(events);
        StagesFold fold = new(definition);
        foreach (StoredEvent stored in events)
        {
            fold.Apply(stored);
        }

        return fold.View();
    }

    /// <summary>The headline the workflow's report names (infosec's final review of 4c, M-1); null when its report has none.</summary>
    public static string? Headline(IEnumerable<StoredEvent> events, WorkflowDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(events);
        StagesFold fold = new(definition);
        foreach (StoredEvent stored in events)
        {
            fold.Apply(stored);
        }

        return fold.Headline();
    }

    /// <summary>The event kinds the view is built from: anything else leaves it as it is.</summary>
    public static IReadOnlyList<string> Kinds { get; } =
    [
        EventKinds.StepStarted, EventKinds.StepFinished, EventKinds.Skipped, EventKinds.Condition, EventKinds.Handoff, EventKinds.ReportWritten,
        EventKinds.StateChanged,
    ];
}

/// <summary>One row of Stages as the fold keeps it: a step execution, or a skip.</summary>
internal sealed class StageExecution(string key, string step, WorkflowBlock? block, IReadOnlyList<CursorFrame> frames, long startSeq)
{
    public string Key { get; } = key;

    public string Step { get; } = step;

    /// <summary>The block in the copy; null when the log names a step the copy does not have.</summary>
    public WorkflowBlock? Block { get; } = block;

    public IReadOnlyList<CursorFrame> Frames { get; } = frames;

    /// <summary>The seq of its first <c>step_started</c>, or of its <c>skipped</c>.</summary>
    public long StartSeq { get; } = startSeq;

    /// <summary>Its step execution ids: a reply asked for again, a retry and a resume go on under new ones.</summary>
    public List<string> Ids { get; } = [];

    /// <summary>The agent the log names, for a step the copy does not have.</summary>
    public string? Agent { get; init; }

    /// <summary>The <c>given</c> of its first <c>step_started</c>: the size of what it was sent.</summary>
    public int? Given { get; init; }

    /// <remarks>Feature 0035, AC-3: set too when a step Saffron began ends passed over (its <c>step_finished</c> says why).</remarks>
    public bool IsSkip { get; set; }

    /// <summary>A skip's line when no condition made it (ADR 0064): "No check ran, so no tests ran."; null otherwise.</summary>
    public string? SkipLine { get; set; }

    /// <summary>A skip's reason as a code (<see cref="SkipReasons"/>); null for a branch not taken.</summary>
    public string? SkipReason { get; set; }

    /// <summary>Feature 0051, AC-15: a line of a check's row: why it ran a second time in its round, or that its loop ended without it; null for none.</summary>
    public string? CheckNote { get; set; }

    /// <summary>The seq of its newest <c>step_started</c> (or of its <c>skipped</c>): the row the thread is at now has the largest.</summary>
    public long LastSeq { get; set; } = startSeq;

    /// <summary>How it ended last; cleared when it goes on again (a retry, a resume, a reply).</summary>
    public StepFinishedPayload? Finished { get; set; }

    public long FinishedSeq { get; set; }

    /// <summary>The word its header has (<see cref="StepWords"/>), once it ended; its meaning gives the mark (feature 0050, AC-7). Null for none.</summary>
    public StepWord? Word { get; set; }

    /// <summary>It handed off to the next step, so its header says so in place of "Done".</summary>
    public bool HandedOff { get; set; }

    /// <summary>
    /// What it was sent for <c>thread.diff</c>, from the first <c>step_finished</c> that recorded it: the diff's characters, or
    /// null for "(none)". Null itself when no end recorded it (a log written before this was, or a step still running).
    /// </summary>
    public GivenDiff? Diff { get; set; }
}

/// <summary>
/// The fold behind <see cref="StagesProjection"/>: events go in one at a time, in seq order, so a view kept open costs one step
/// per event. Not thread-safe: its owner serialises calls.
/// </summary>
public sealed class StagesFold
{
    /// <summary>
    /// The right label of a step of a branch not taken: never that a condition was false, as an <c>else</c> is passed over because it was true (infosec of round E of
    /// feature 0047), and RunView and StagesDetails say the same (DQ-480).
    /// </summary>
    public const string BranchNotTakenLabel = "skipped, branch not taken";

    /// <summary>Feature 0051, AC-15: under the check's second row in a round. For the designer.</summary>
    public const string CheckAgainNote = "Run again before the loop ended, for the projects that hadn't passed on these files.";

    /// <summary>Feature 0051, AC-15: under a check that the loop's last round passed over. For the designer.</summary>
    public const string CheckPassedOverNote = "The loop ended in a round that passed this check over, so not every project was checked.";

    /// <summary>A skip's right label for a reason this build does not know.</summary>
    public const string SkippedLabel = "skipped";

    /// <summary>The right label of an optional step skipped for want of its command (ADR 0064); its row's note says the rest.</summary>
    public const string NoCommandLabel = "skipped, no command";

    /// <summary>The right label of a publish step with nothing to commit or push (feature 0035, AC-3; DQ-243 placeholder).</summary>
    public const string NothingToPublishLabel = "skipped, nothing to publish";

    /// <summary>A publish step's right labels once it completed (feature 0035, AC-1; DQ-243 placeholders).</summary>
    public const string CommittedAndPushedLabel = "committed and pushed";

    public const string CommittedLabel = "committed";

    public const string PushedLabel = "pushed";

    public const string NotPublishedLabel = "not published";

    /// <summary>After a publish step's label when the commit or the push left the hooks out (ADR 0075, amendment 8).</summary>
    public const string WithoutHooksLabel = ", without hooks";

    /// <summary>Feature 0036 (DQ-259, provisional): a publish step that opened a pull request, "opened #12", after what it published.</summary>
    public const string OpenedLabel = "opened #";

    public const string CommittedPushedAndLabel = "committed, pushed and ";

    public const string PushedAndLabel = "pushed and ";

    /// <summary>A report's right label (DQ-191 placeholder).</summary>
    public const string WrittenLabel = "written";

    /// <summary>The Done row's name and its right label (RunView).</summary>
    public const string DoneName = "Done";

    public const string ReadyToCommit = "ready to commit";

    /// <summary>A headline's outcome when its step was last passed over (infosec's final review of 4c, M-1).</summary>
    public const string HeadlineSkipped = "skipped";

    /// <summary>A headline's outcome when its step has not run.</summary>
    public const string HeadlineNotRun = "didn't run";

    /// <summary>A headline's outcome when its step completed without the field (feature 0047, DQ-478; infosec H-S23).</summary>
    public const string HeadlineNoAnswer = "ran, and gave no answer";

    /// <summary>A headline's outcome when its step failed or was interrupted, or the field is neither a text nor a boolean: Saffron can't say that it gave no answer.</summary>
    public const string HeadlineNoValue = "no value";

    /// <summary>
    /// After a headline's value when the loop holding its step ended at its limit with that field's own clause false, and
    /// <c>on_exhausted: ask</c>: the user went on (Accept as it is).
    /// </summary>
    public const string AcceptedAtRoundLimit = ", accepted at the round limit";

    /// <summary>As <see cref="AcceptedAtRoundLimit"/>, with <c>on_exhausted: continue</c>: nobody accepted anything (review of 3206997, Major 1).</summary>
    public const string RoundsRanOut = ", rounds ran out";

    /// <summary>A boolean headline value, as its JSON says it.</summary>
    private const string JsonTrue = "true";

    private const string JsonFalse = "false";

    private const string HeadlineSeparator = ": ";

    /// <summary>The Done row's key.</summary>
    public const string DoneKey = "done";

    /// <summary>What a skip's key starts with; its seq follows.</summary>
    public const string SkipKeyPrefix = "skipped:";

    /// <summary>A running row's right label (DQ-191).</summary>
    public const string WorkingLabel = "working";

    /// <summary>A finished agent row's right label when its agent gave no word that the workflow reads: the header's two (DQ-484).</summary>
    public const string HandedOffLabel = "handed off";

    public const string DoneLabel = "done";

    /// <summary>A waiting row's right label (DQ-191).</summary>
    public const string NeedsYouLabel = "needs you";

    /// <summary>A pill's label for a step that has not run (DQ-191); Stages draws no row for one.</summary>
    public const string NotYetLabel = StageLabels.NotYet;

    private const string Separator = " · ";
    private const string LevelSeparator = " › ";
    private const string FinishTitle = "Finish";
    private const string ExitLabel = "exit ";
    private const string TimedOutLabel = "timed out";
    private const string DecisionField = "decision";
    private const string ExitCodeField = "exit_code";

    private readonly WorkflowDefinition _definition;
    private readonly Dictionary<string, WorkflowBlock> _byId = new(StringComparer.Ordinal);
    private readonly Dictionary<WorkflowBlock, int> _numbers = new(ReferenceEqualityComparer.Instance);
    private readonly List<StageExecution> _executions = [];
    private readonly Dictionary<string, StageExecution> _byExecutionId = new(StringComparer.Ordinal);

    // Review of stream A, suggestion: the newest row, and each step's newest row (with and without skips), kept as events
    // come, so a view costs one pass over the rows.
    private readonly Dictionary<string, StageExecution> _lastByStep = new(StringComparer.Ordinal);
    private readonly Dictionary<string, StageExecution> _lastRunByStep = new(StringComparer.Ordinal);
    private StageExecution? _latest;
    private readonly List<(long Seq, string? Execution, ConditionPayload Payload)> _conditions = [];
    private string? _state;
    private (long Seq, string From, string To)? _handoff;
    private string? _reportPath;

    public StagesFold(WorkflowDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(definition);
        _definition = definition;
        foreach (WorkflowBlock block in definition.AllBlocks())
        {
            if (block.Id is string id)
            {
                _byId.TryAdd(id, block);
            }

            if (IsPill(block))
            {
                _numbers[block] = _numbers.Count + 1;
            }
        }
    }

    internal IReadOnlyList<StageExecution> Executions => _executions;

    internal IReadOnlyList<(long Seq, string? Execution, ConditionPayload Payload)> Conditions => _conditions;

    internal WorkflowDefinition Definition => _definition;

    /// <summary>The newest handoff: its seq and the step it named.</summary>
    internal (long Seq, string To)? Handoff => _handoff is { } handoff ? (handoff.Seq, handoff.To) : null;

    /// <summary>Whether the workflow reached its end.</summary>
    internal bool Ended => _state == ThreadStateNames.Of(ThreadState.Done);

    /// <summary>
    /// A step the strip draws a pill for and "STEP n" counts: an agent, gate or run step (ADR 0061, point 3); never Saffron's
    /// own check before the change (feature 0023, AC-8).
    /// </summary>
    /// <remarks>Feature 0035, AC-1: and a <c>publish</c> step, which holds the thread for the user.</remarks>
    public static bool IsPill(WorkflowBlock block) => block is AgentBlock or GateBlock or RunBlock or PublishBlock && !block.Own;

    /// <summary>
    /// The step <paramref name="step"/> as the strip has it: its place among the pills, from 1, and its name. Null for one the strip
    /// does not count.
    /// </summary>
    internal static (int Number, string Name)? PillOf(WorkflowDefinition definition, string step)
    {
        int number = 0;
        foreach (WorkflowBlock pill in definition.AllBlocks().Where(IsPill))
        {
            number++;
            if (pill.Id == step)
            {
                return (number, NameOf(pill, step));
            }
        }

        return null;
    }

    /// <summary>Takes one event. A kind outside <see cref="StagesProjection.Kinds"/>, or a payload that cannot be read, changes nothing.</summary>
    public void Apply(StoredEvent stored)
    {
        ArgumentNullException.ThrowIfNull(stored);
        switch (stored.Kind)
        {
            case EventKinds.StepStarted when Read(stored.PayloadJson, EventJson.Default.StepStartedPayload) is { Step: string step } started && stored.StepExecutionId is string id:
                Started(stored.Seq, id, step, started);
                break;
            case EventKinds.StepFinished when stored.StepExecutionId is string id && _byExecutionId.TryGetValue(id, out StageExecution? execution)
                && Read(stored.PayloadJson, EventJson.Default.StepFinishedPayload) is { } finished:
                execution.Finished = finished;
                execution.FinishedSeq = stored.Seq;
                execution.Word = finished.Outcome == StepOutcomes.Completed && execution.Block is AgentBlock { Own: false }
                    ? StepWords.Of(_definition, execution.Step, finished.Output, finished.Types)
                    : null;
                if (finished.Skipped is string passedOver)
                {
                    // Feature 0035, AC-3: a publish step with nothing to publish is drawn as other skips are.
                    execution.IsSkip = true;
                    execution.SkipReason = passedOver;
                    execution.SkipLine = SkipReasons.LineFor(passedOver, execution.Block);
                }

                execution.Diff ??= finished.Diff is int characters ? new GivenDiff(characters) : finished.DiffNone == true ? new GivenDiff(Characters: null) : null;
                break;
            case EventKinds.Skipped when Read(stored.PayloadJson, EventJson.Default.SkippedPayload) is { } skipped:
                WorkflowBlock? skippedBlock = BlockAt(skipped.Path, skipped.Step);
                StageExecution skip = new(SkipKeyPrefix + stored.Seq.ToString(CultureInfo.InvariantCulture), skipped.Step, skippedBlock, skipped.Path, stored.Seq)
                {
                    IsSkip = true,
                    SkipReason = skipped.Reason,
                    SkipLine = SkipReasons.LineFor(skipped.Reason, skippedBlock),
                };
                _executions.Add(skip);
                _lastByStep[skipped.Step] = skip;
                break;
            case EventKinds.Condition when Read(stored.PayloadJson, EventJson.Default.ConditionPayload) is { } condition:
                _conditions.Add((stored.Seq, stored.StepExecutionId, condition));
                if (condition.CheckPassedOver is string check && _lastByStep.GetValueOrDefault(check) is StageExecution notRun)
                {
                    notRun.CheckNote = CheckPassedOverNote;
                }

                break;
            case EventKinds.Handoff when Read(stored.PayloadJson, EventJson.Default.HandoffPayload) is { } handoff:
                _handoff = (stored.Seq, handoff.From, handoff.To);
                if (_lastRunByStep.GetValueOrDefault(handoff.From) is { } from)
                {
                    from.HandedOff = true;
                }

                break;
            case EventKinds.ReportWritten when Read(stored.PayloadJson, EventJson.Default.ReportWrittenPayload) is { } report:
                // A path from an older event (save_to, before ADR 0063 point 10) is drawn safely (infosec over 4c, L-A).
                _reportPath = HiddenCharacters.Replace(report.Path);
                break;
            case EventKinds.StateChanged when Read(stored.PayloadJson, EventJson.Default.StateChangedPayload) is { } state:
                _state = state.To;
                break;
            default:
                break;
        }
    }

    /// <summary>The view as the events so far leave it.</summary>
    public StagesView View()
    {
        bool finished = Ended;
        StageExecution? latest = _latest;
        bool pending = !finished && _handoff is { } handoff && (latest is null || handoff.Seq > latest.LastSeq);
        string? currentStep = finished ? null : pending ? _handoff!.Value.To : latest?.Step;
        string? currentKey = finished || pending ? null : latest?.Key;

        List<StripPill> pills = [];
        foreach (WorkflowBlock block in _definition.AllBlocks().Where(IsPill))
        {
            StageExecution? last = _lastByStep.GetValueOrDefault(block.Id!);

            // DQ-542: what a step did in an earlier round says nothing of this one, so it has the ring until it runs again.
            bool isThisRound = last is not null && !HasLaterRound(last, latest);
            pills.Add(new StripPill(block.Id!, KindOf(block, agent: null), NameOf(block, block.Id!, agent: null), isThisRound ? MarkOf(last!) : StageMark.NotYet,
                block.Id == currentStep, last?.Key, isThisRound && last!.IsSkip ? SkipReasons.PillLine(last.SkipReason, block) : null,
                isThisRound ? WordOf(last!) : null, isThisRound ? RoundOf(last!.Frames) : null));
        }

        return new StagesView(IsWorkflow: true, pills, finished ? null : LoopNow(latest, pending), Sections(finished), currentKey, finished, _reportPath);
    }

    /// <summary>Whether a loop that <paramref name="execution"/> ran in has begun a later round, which <paramref name="latest"/> runs in.</summary>
    private static bool HasLaterRound(StageExecution execution, StageExecution? latest)
    {
        foreach ((CursorFrame mine, CursorFrame now) in execution.Frames.Zip(latest?.Frames ?? []))
        {
            if (mine.I != now.I)
            {
                return false;
            }

            if (mine.Round != now.Round)
            {
                return mine.Round < now.Round;
            }
        }

        return false;
    }

    /// <summary>The row <paramref name="execution"/> draws.</summary>
    internal StageRow RowOf(StageExecution execution)
    {
        StageKind kind = execution.IsSkip ? StageKind.Skipped : KindOf(execution.Block, execution.Agent);
        int? number = execution.Block is WorkflowBlock block && _numbers.TryGetValue(block, out int found) ? found : null;
        StageMark mark = MarkOf(execution);
        return new StageRow(execution.Key, kind, execution.Step, NameOf(execution.Block, execution.Step, execution.Agent), number, RoundOf(execution.Frames), mark,
            RightLabel(execution, kind, mark), Note: execution.SkipLine ?? OwnNote(execution) ?? execution.CheckNote);
    }

    /// <summary>
    /// Feature 0023, AC-9: the check before the change, when it failed, says so under its name. Feature 0034, AC-8:
    /// command-finder, when it found no check, says why.
    /// </summary>
    private static string? OwnNote(StageExecution execution) => (execution.Block, execution.Finished) switch
    {
        (RunBlock { Own: true }, { Outcome: StepOutcomes.Completed, Output: JsonElement output }) when StartingCheck.Failed(output) => StartingCheck.FailedNote,
        (AgentBlock { Own: true }, { Outcome: StepOutcomes.Completed, Output: JsonElement output }) => Projects.CommandFinder.NoteFor(output),
        _ => null,
    };

    /// <summary>
    /// The Done row (RunView): the workflow reached its end, "ready to commit". When its report has a headline, it is the row's
    /// note, a line under its name (infosec's final review of 4c, M-1; review of 3206997, Major 2), so a security review
    /// accepted at the round limit is never hidden and the right label stays short.
    /// </summary>
    internal StageRow DoneRow() => new(
        DoneKey, StageKind.Done, string.Empty, DoneName, Number: null, Round: null, StageMark.Done, ReadyToCommit, Note: Headline(), NoteWarns: HeadlineWarns());

    /// <summary>
    /// "&lt;title&gt;: &lt;outcome&gt;" for the workflow's report's headline (infosec's final review of 4c, M-1): the last value
    /// its field returned, with underscores as spaces, followed by <see cref="AcceptedAtRoundLimit"/> or
    /// <see cref="RoundsRanOut"/> when the loop holding the step ended at its limit with the field's own clause false; or
    /// skipped, didn't run, no answer, or no value. Null when no report has a headline.
    /// </summary>
    internal string? Headline()
    {
        if (LastHeadline() is not { } headline)
        {
            return null;
        }

        StageExecution? last = _lastByStep.GetValueOrDefault(headline.Field.Name);
        string outcome = last switch
        {
            null => HeadlineNotRun,
            { IsSkip: true } => HeadlineSkipped,
            { Finished: { Outcome: StepOutcomes.Completed, Output: { ValueKind: JsonValueKind.Object } output } }
                when Said(StepMessage.Field(output, headline.Field.Fields)) is { } value
                => value + RoundLimitSuffix(last, headline.Field, output),
            { Finished.Outcome: StepOutcomes.Completed } when FieldOf(last, headline) is null => HeadlineNoAnswer,
            _ => HeadlineNoValue,
        };
        return HiddenCharacters.Replace(headline.Title + HeadlineSeparator + outcome + NoCommandSuffix());
    }

    private ReportHeadline? LastHeadline() => _definition.AllBlocks().OfType<ReportBlock>().LastOrDefault(report => report.Headline is not null)?.Headline;

    /// <summary>
    /// Whether the headline has the triangle (DQ-207, DQ-478; infosec H-S23 and H-S24): its value is against the change ("requires_changes", or one the returned block draws in
    /// danger), says that the step is blocked or needs the user, stands beside a reason why the step is blocked, or is one with which its loop ended at its limit; or there is no value, whatever the reason. A headline
    /// without it is not an approval: Saffron knows of nothing against it, and no more.
    /// </summary>
    private bool HeadlineWarns()
    {
        if (LastHeadline() is not { } headline)
        {
            return false;
        }

        return _lastByStep.GetValueOrDefault(headline.Field.Name) is not { IsSkip: false, Finished: { Outcome: StepOutcomes.Completed, Output: { ValueKind: JsonValueKind.Object } output } } last
            || FieldOf(last, headline) is not { } value
            || Said(value) is null
            || (value.ValueKind == JsonValueKind.String && IsAgainst(value.GetString()!))
            || Definitions.BlockedField.Of(output) is not null
            || RoundLimitSuffix(last, headline.Field, output).Length > 0;

        static bool IsAgainst(string word) =>
            word is StepWords.RequiresChanges or Definitions.BlockedField.Name || EventProjection.MeaningOf(word) is ReturnedMeaning.Danger or ReturnedMeaning.NeedsYou;
    }

    // What the headline's field was returned as, also a JSON null; null when it wasn't.
    private static JsonElement? FieldOf(StageExecution execution, ReportHeadline headline) =>
        execution.Finished?.Output is { ValueKind: JsonValueKind.Object } output ? StepMessage.Field(output, headline.Field.Fields) : null;

    /// <summary>
    /// ", no tests ran" for a check, ", no &lt;name&gt; command" for any other, for each optional command skipped for want of
    /// it, in the order first skipped (infosec of 697f054, L-1): the headline never reads as though the tests passed.
    /// </summary>
    private string NoCommandSuffix() => string.Concat(_executions
        .Where(execution => execution.SkipLine is not null)
        .Select(execution => (execution.Block as RunBlock)?.ProjectCommand)
        .OfType<string>()
        .Distinct(StringComparer.Ordinal)
        .Select(SkipReasons.HeadlineSuffix));

    /// <summary>
    /// A headline field's value as said: a one_of value with underscores as spaces, a boolean as its JSON (<c>true</c>,
    /// <c>false</c>; re-review of 20175f1); null for anything else.
    /// </summary>
    private static string? Said(JsonElement? value) => value?.ValueKind switch
    {
        JsonValueKind.String => Spaced(value.Value.GetString()!),
        JsonValueKind.True => JsonTrue,
        JsonValueKind.False => JsonFalse,
        _ => null,
    };

    /// <summary>
    /// The suffix the headline's value takes (review of 3206997, Major 1): only when the innermost loop holding the step's last
    /// run ended after it with its <c>until</c> false, and the clauses of that <c>until</c> that read the field's step are false
    /// for the value it returned, so the loop ran out on this field and not on another step's. ", accepted at the round
    /// limit" when the loop asks, ", rounds ran out" when it goes on by itself; none otherwise.
    /// </summary>
    private string RoundLimitSuffix(StageExecution execution, Reference field, JsonElement output)
    {
        List<WorkflowBlock> blocks = Walk(execution.Frames);
        for (int depth = Math.Min(execution.Frames.Count - 2, blocks.Count - 1); depth >= 0; depth--)
        {
            if (blocks[depth] is not LoopBlock loop)
            {
                continue;
            }

            // The loop's place: each frame's index and branch, as a condition's path names it.
            List<(int I, string? Branch)> place = [.. execution.Frames.Take(depth + 1).Select(frame => (frame.I, frame.Branch))];
            (long Seq, string? Execution, ConditionPayload Payload) until = _conditions.LastOrDefault(condition => condition.Seq > execution.LastSeq
                && condition.Payload.Kind == WorkflowWalker.UntilKind && condition.Payload.Path.Select(frame => (frame.I, frame.Branch)).SequenceEqual(place));
            if (until.Payload is not { Result: false })
            {
                return string.Empty;
            }

            List<Condition> own = [.. Clauses(loop.Until).Where(clause => ReadsStep(clause, field.Name))];
            if (own.Count == 0 || own.Any(clause => ConditionEvaluator.Evaluate(clause, new OneStepValues(field.Name, output))))
            {
                return string.Empty;
            }

            return loop.OnExhausted == OnExhausted.Ask ? AcceptedAtRoundLimit : RoundsRanOut;
        }

        return string.Empty;
    }

    private static IEnumerable<Condition> Clauses(Condition condition) => condition switch
    {
        AllCondition all => all.Conditions.SelectMany(Clauses),
        AnyCondition any => any.Conditions.SelectMany(Clauses),
        _ => [condition],
    };

    private static bool ReadsStep(Condition clause, string step) => clause switch
    {
        CompareCondition compare => compare.Reference is { Kind: ReferenceKind.Step } reference && reference.Name == step,
        InCondition within => within.Reference is { Kind: ReferenceKind.Step } reference && reference.Name == step,
        SkippedCondition skipped => skipped.StepId == step,
        _ => false,
    };

    /// <summary>The block a frame path points at, by the path, or by the step's id when the path does not resolve against the copy.</summary>
    internal WorkflowBlock? BlockAt(IReadOnlyList<CursorFrame> frames, string? step)
    {
        WorkflowBlock? found = Walk(frames).LastOrDefault();
        return found is not null && found.Id == step ? found : step is not null ? _byId.GetValueOrDefault(step) : null;
    }

    /// <summary>
    /// The block the workflow goes to once the block at <paramref name="path"/> ends, from the copy: the first step after it in
    /// its list, or after the <c>if</c> holding it. Null at the workflow's end, or inside a loop with nothing after it (whose
    /// condition decides what comes next).
    /// </summary>
    internal WorkflowBlock? NextAfter(IReadOnlyList<CursorFrame> path)
    {
        List<WorkflowBlock> blocks = Walk(path);
        for (int depth = Math.Min(path.Count, blocks.Count) - 1; depth >= 0; depth--)
        {
            IReadOnlyList<WorkflowBlock> list = depth == 0 ? _definition.Steps : blocks[depth - 1] switch
            {
                LoopBlock loop => loop.Steps,
                IfBlock branch => path[depth - 1].Branch == "else" ? branch.Else : branch.Steps,
                _ => [],
            };
            if (FirstStep(list.Skip(path[depth].I + 1)) is WorkflowBlock found)
            {
                return found;
            }

            if (depth > 0 && blocks[depth - 1] is LoopBlock)
            {
                return null;
            }
        }

        return null;
    }

    /// <summary>The first step block of <paramref name="blocks"/>, looking inside loops and ifs.</summary>
    internal static WorkflowBlock? FirstStep(IEnumerable<WorkflowBlock> blocks)
    {
        foreach (WorkflowBlock block in blocks)
        {
            WorkflowBlock? found = block switch
            {
                LoopBlock loop => FirstStep(loop.Steps),
                IfBlock inner => FirstStep(inner.Steps) ?? FirstStep(inner.Else),
                _ => block,
            };
            if (found is not null)
            {
                return found;
            }
        }

        return null;
    }

    /// <summary>The blocks each frame of <paramref name="frames"/> points at, outermost first, as far as they resolve.</summary>
    internal List<WorkflowBlock> Walk(IReadOnlyList<CursorFrame> frames)
    {
        List<WorkflowBlock> blocks = [];
        IReadOnlyList<WorkflowBlock> list = _definition.Steps;
        foreach (CursorFrame frame in frames)
        {
            if (frame.I < 0 || frame.I >= list.Count)
            {
                break;
            }

            WorkflowBlock block = list[frame.I];
            blocks.Add(block);
            list = block switch
            {
                LoopBlock loop => loop.Steps,
                IfBlock branch => frame.Branch == "else" ? branch.Else : branch.Steps,
                _ => [],
            };
        }

        return blocks;
    }

    private void Started(long seq, string id, string step, StepStartedPayload started)
    {
        IReadOnlyList<CursorFrame> frames = started.Frames ?? [.. (started.Path ?? []).Select(index => new CursorFrame(index))];
        StageExecution? last = _latest;
        StageExecution? same = _lastRunByStep.GetValueOrDefault(step);
        bool agentStep = !string.IsNullOrEmpty(started.Agent);
        StageExecution? goesOn = started.Begins == true ? null
            // An agent step's retry, resume or reply asked for again is the same execution (feature 0013, section 4.2).
            : agentStep ? same
            // A run or report step run again after a failure or a stop, at the same place, is too.
            : last is not null && ReferenceEquals(last, same) && last.Finished?.Outcome != StepOutcomes.Completed && last.Frames.SequenceEqual(frames) ? last
            : null;
        if (goesOn is null)
        {
            goesOn = new StageExecution(id, step, BlockAt(frames, step), frames, seq)
            {
                Agent = agentStep ? started.Agent : null,
                Given = started.Given,
                CheckNote = same is { Finished.Outcome: StepOutcomes.Completed, Block: WorkflowBlock check } && IsCheckAgain(check, same.Frames, frames) ? CheckAgainNote : null,
            };
            _executions.Add(goesOn);
        }
        else
        {
            // Review of stream A, Major 2: it goes on, so how it ended before no longer holds; it is the row the thread is at.
            goesOn.Finished = null;
            goesOn.FinishedSeq = 0;
            goesOn.Word = null;
            goesOn.HandedOff = false;
            goesOn.LastSeq = seq;
        }

        goesOn.Ids.Add(id);
        _byExecutionId[id] = goesOn;
        _lastByStep[step] = goesOn;
        _lastRunByStep[step] = goesOn;
        _latest = goesOn;
    }

    /// <summary>
    /// Feature 0051, AC-15: a check that starts where it had already run to its end does so only as its loop is about to end. (After a failure or a stop it is the same execution that
    /// goes on.)
    /// </summary>
    /// <param name="ranAt">Where it last ran to its end.</param>
    internal static bool IsCheckAgain(WorkflowBlock step, IReadOnlyList<CursorFrame>? ranAt, IReadOnlyList<CursorFrame>? startsAt) =>
        WorkflowWalker.IsCheck(step) && ranAt is not null && startsAt is not null && startsAt.Any(frame => frame.Round is not null) && ranAt.SequenceEqual(startsAt);

    private StageMark MarkOf(StageExecution execution)
    {
        if (execution.IsSkip)
        {
            return StageMark.Skipped;
        }

        switch (execution.Finished?.Outcome)
        {
            // Feature 0023, AC-12: a run step that exited non-zero, or ran past its time, failed; never the tick.
            case StepOutcomes.Completed when execution.Block is RunBlock && execution.Finished.Output is JsonElement output && StartingCheck.Failed(output):
                return StageMark.Failed;
            case StepOutcomes.Completed:
                return execution.Word?.Meaning switch
                {
                    StepWordMeaning.Danger => StageMark.Against,
                    StepWordMeaning.Blocked or StepWordMeaning.SaysFailed => StageMark.Warned,
                    _ => StageMark.Done,
                };
            case StepOutcomes.Failed:
                return StageMark.Failed;
            case StepOutcomes.Interrupted:
                return StageMark.Stopped;
            default:
                break;
        }

        if (execution.Block is GateBlock)
        {
            return StageMark.NeedsYou;
        }

        if (!ReferenceEquals(execution, _latest))
        {
            return StageMark.Stopped;
        }

        return _state switch
        {
            "needs_you" => StageMark.NeedsYou,
            "failed" => StageMark.Failed,
            "stopped" => StageMark.Stopped,
            _ => StageMark.Working,
        };
    }

    /// <summary>DQ-191 placeholders.</summary>
    private static string? RightLabel(StageExecution execution, StageKind kind, StageMark mark)
    {
        if (kind == StageKind.Skipped)
        {
            return execution.SkipReason switch
            {
                SkipReasons.NothingToPublish => NothingToPublishLabel,
                null => BranchNotTakenLabel,
                _ => execution.SkipLine is null ? SkippedLabel : NoCommandLabel,
            };
        }

        switch (mark)
        {
            case StageMark.Working:
                return WorkingLabel;
            case StageMark.NeedsYou:
                return NeedsYouLabel;
            default:
                break;
        }

        if (execution is { Block: AgentBlock { Own: false }, Finished.Outcome: StepOutcomes.Completed })
        {
            // DQ-484: the header's own words.
            return WordOf(execution) ?? (execution.HandedOff ? HandedOffLabel : DoneLabel);
        }

        // Feature 0023, AC-12: a run that completed with a failing exit keeps its "exit N" or "timed out" beside the cross.
        bool failedRun = mark == StageMark.Failed && kind == StageKind.Run && execution.Finished?.Outcome == StepOutcomes.Completed;
        if ((mark != StageMark.Done && !failedRun) || execution.Finished?.Output is not { ValueKind: JsonValueKind.Object } output)
        {
            return null;
        }

        return kind switch
        {
            StageKind.Report => WrittenLabel,
            StageKind.Publish => PublishLabel(output) + (IsTrue(output, PublishOutput.WithoutHooks) ? WithoutHooksLabel : string.Empty),
            StageKind.Gate => output.TryGetProperty(DecisionField, out JsonElement decision) && decision.ValueKind == JsonValueKind.String ? Spaced(decision.GetString()!) : null,
            StageKind.Run => output.TryGetProperty(ExitCodeField, out JsonElement code) && code.ValueKind == JsonValueKind.Number ? ExitLabel + code.GetRawText() : TimedOutLabel,
            _ => null,
        };
    }

    /// <summary>
    /// What a completed publish step did (feature 0035): committed, pushed, both, or neither; since feature 0036 (DQ-259, provisional)
    /// with the pull request it opened or took: "committed, pushed and opened #12", "pushed and opened #12", "opened #12".
    /// </summary>
    private static string PublishLabel(JsonElement output)
    {
        bool committed = IsTrue(output, PublishOutput.Committed);
        bool pushed = IsTrue(output, PublishOutput.Pushed);
        if (OpenedNumber(output) is { } number)
        {
            string opened = OpenedLabel + number.ToString(CultureInfo.InvariantCulture);
            return committed && pushed ? CommittedPushedAndLabel + opened
                : pushed ? PushedAndLabel + opened
                : opened;
        }

        return (committed, pushed) switch
        {
            (true, true) => CommittedAndPushedLabel,
            (true, false) => CommittedLabel,
            (false, true) => PushedLabel,
            _ => NotPublishedLabel,
        };
    }

    private static bool IsTrue(JsonElement output, string field) => output.TryGetProperty(field, out JsonElement value) && value.ValueKind == JsonValueKind.True;

    // The pull request's number when the step opened or took one; null otherwise.
    private static long? OpenedNumber(JsonElement output) =>
        IsTrue(output, PublishOutput.Opened)
        && output.TryGetProperty(PublishOutput.PullRequest, out JsonElement pullRequest) && pullRequest.ValueKind == JsonValueKind.Object
        && pullRequest.TryGetProperty("number", out JsonElement number) && number.TryGetInt64(out long value)
            ? value
            : null;

    /// <summary>The word of the step's header, as a label writes it: no capital first. Null for none.</summary>
    private static string? WordOf(StageExecution execution) =>
        execution.Word is { Text.Length: > 0 } word ? char.ToLower(word.Text[0], CultureInfo.InvariantCulture) + word.Text[1..] : null;

    // A value an agent returned: an older log may hold one the declaration now refuses (infosec's final review of 4c, L-1).
    private static string Spaced(string value) => HiddenCharacters.Replace(value.Replace('_', ' '));

    private static StageKind KindOf(WorkflowBlock? block, string? agent) => block switch
    {
        AgentBlock => StageKind.Agent,
        GateBlock => StageKind.Gate,
        RunBlock => StageKind.Run,
        ReportBlock => StageKind.Report,
        PublishBlock => StageKind.Publish,
        _ => agent is null ? StageKind.Run : StageKind.Agent,
    };

    internal static string NameOf(WorkflowBlock? block, string step, string? agent = null) => block switch
    {
        // Feature 0034, AC-8: Saffron's own command-finder, by what it does.
        AgentBlock { Own: true } => Projects.CommandFinder.RowName,
        AgentBlock agentStep => agentStep.Agent,

        // Feature 0023, AC-8 and AC-9: Saffron's own steps, by what they do.
        RunBlock { Own: true } => StartingCheck.RowName,
        GateBlock { Own: true } => StartingCheck.GateTitle,
        null => HiddenCharacters.Replace(agent ?? step),
        _ => step,
    };

    /// <summary>The round of the innermost loop a step ran in, from its frames; null outside a loop.</summary>
    private static int? RoundOf(IReadOnlyList<CursorFrame> frames)
    {
        for (int depth = frames.Count - 2; depth >= 0; depth--)
        {
            if (frames[depth].Round is int round)
            {
                return round;
            }
        }

        return null;
    }

    /// <summary>Rows in sections (AC-1): consecutive rows in the same block share one; a report and the Done row are Finish.</summary>
    private List<StageSection> Sections(bool finished)
    {
        List<StageSection> sections = [];
        List<StageRow> rows = [];
        string? openKey = null;
        StageSection? open = null;
        foreach (StageExecution execution in _executions)
        {
            bool finish = execution.Block is ReportBlock;
            string key = finish ? FinishTitle : string.Join('/', execution.Frames.Take(execution.Frames.Count - 1).Select(frame => $"{frame.I}r{frame.Round}{frame.Branch}"));
            if (open is null || key != openKey)
            {
                Close();
                open = finish ? Finish() : SectionOf(execution.Frames);
                openKey = key;
            }

            rows.Add(RowOf(execution));
        }

        if (finished)
        {
            if (openKey != FinishTitle)
            {
                Close();
                open = Finish();
                openKey = FinishTitle;
            }

            rows.Add(DoneRow());
        }

        Close();
        return sections;

        void Close()
        {
            if (open is not null && rows.Count > 0)
            {
                sections.Add(open with { Rows = [.. rows] });
            }

            rows.Clear();
        }
    }

    private static StageSection Finish() => new(StageSectionKind.Finish, FinishTitle, [], Condition: null, []);

    /// <summary>
    /// The section of a step at <paramref name="frames"/> (DQ-190): a level for every block it is in, outer first, "Loop ·
    /// round n" for a loop and "If · condition" or "Else · condition" for an <c>if</c>, so a loop inside an <c>if</c> keeps the
    /// <c>if</c> (review of stream A, Minor 8). Its kind and condition are the innermost level's.
    /// </summary>
    private StageSection SectionOf(IReadOnlyList<CursorFrame> frames)
    {
        List<CursorFrame> containers = [.. frames.Take(frames.Count - 1)];
        List<WorkflowBlock> blocks = Walk(containers);
        List<string> levels = [];
        StageSectionKind kind = StageSectionKind.Steps;
        string? condition = null;
        for (int depth = 0; depth < blocks.Count; depth++)
        {
            switch (blocks[depth])
            {
                case { Own: true }:
                    // Feature 0023: Saffron's own if around its question has no condition a user wrote.
                    break;
                case LoopBlock when containers[depth].Round is int round:
                    levels.Add("Loop" + Separator + "round " + round.ToString(CultureInfo.InvariantCulture));
                    (kind, condition) = (StageSectionKind.LoopRound, null);
                    break;
                case IfBlock branch:
                    bool otherwise = containers[depth].Branch == "else";
                    // The parser refuses a hidden character in a condition's string; the copy is drawn safely anyway (L-1).
                    string when = HiddenCharacters.Replace(branch.WhenText);
                    levels.Add((otherwise ? "Else" : "If") + Separator + when);
                    (kind, condition) = (otherwise ? StageSectionKind.Else : StageSectionKind.If, when);
                    break;
                default:
                    break;
            }
        }

        List<int> rounds = [.. containers.Select(frame => frame.Round).OfType<int>()];
        return levels.Count == 0
            ? new StageSection(StageSectionKind.Steps, Title: null, [], Condition: null, [])
            : new StageSection(kind, string.Join(LevelSeparator, levels), rounds, condition, [], levels.Count - 1);
    }

    /// <summary>
    /// The innermost loop the workflow is in now (AC-4): around the step that runs or ran last, or around the step a handoff
    /// named that has not begun, whose round is the next when the handoff went round again.
    /// </summary>
    private StripLoop? LoopNow(StageExecution? latest, bool pending)
    {
        if (!pending)
        {
            return latest is null ? null : LoopIn(latest.Frames);
        }

        (_, string from, string to) = _handoff!.Value;
        if (!_byId.TryGetValue(to, out WorkflowBlock? target) || InnermostLoop(target) is not (LoopBlock loop, List<int> path))
        {
            return null;
        }

        StageExecution? ran = _lastRunByStep.GetValueOrDefault(from);
        int round = 1;
        if (ran is not null && ran.Frames.Count > path.Count && ran.Frames.Take(path.Count).Select(frame => frame.I).SequenceEqual(path)
            && ran.Frames[path.Count - 1].Round is int at)
        {
            round = at;
            bool again = _conditions.Any(condition => condition.Seq > ran.LastSeq && condition.Payload is { Kind: WorkflowWalker.UntilKind, Result: false }
                && condition.Payload.Path.Select(frame => frame.I).SequenceEqual(path));
            round += again ? 1 : 0;
        }

        return Sentence(loop, round);
    }

    private StripLoop? LoopIn(IReadOnlyList<CursorFrame> frames)
    {
        List<WorkflowBlock> blocks = Walk(frames);
        for (int depth = Math.Min(frames.Count - 2, blocks.Count - 1); depth >= 0; depth--)
        {
            if (blocks[depth] is LoopBlock loop && frames[depth].Round is int round)
            {
                return Sentence(loop, round);
            }
        }

        return null;
    }

    /// <summary>The innermost loop holding <paramref name="target"/>, with the indexes of the path to the loop.</summary>
    private (LoopBlock Loop, List<int> Path)? InnermostLoop(WorkflowBlock target)
    {
        (LoopBlock, List<int>)? found = null;
        Search(_definition.Steps, []);
        return found;

        bool Search(IReadOnlyList<WorkflowBlock> list, List<int> path)
        {
            for (int index = 0; index < list.Count; index++)
            {
                WorkflowBlock block = list[index];
                if (ReferenceEquals(block, target))
                {
                    return true;
                }

                List<int> inner = [.. path, index];
                bool inside = block switch
                {
                    LoopBlock loop => Search(loop.Steps, inner),
                    IfBlock branch => Search(branch.Steps, inner) || Search(branch.Else, inner),
                    _ => false,
                };
                if (inside)
                {
                    if (block is LoopBlock holder && found is null)
                    {
                        found = (holder, inner);
                    }

                    return true;
                }
            }

            return false;
        }
    }

    /// <summary>"&lt;Agent&gt; and &lt;Agent&gt; loop until &lt;condition&gt;" (Main), the names as the file writes them.</summary>
    private static StripLoop Sentence(LoopBlock loop, int round)
    {
        List<string> agents = [.. Inner(loop.Steps).OfType<AgentBlock>().Select(step => step.Agent).Distinct(StringComparer.Ordinal)];
        string who = agents.Count switch
        {
            0 => "The loop runs",
            1 => agents[0] + " loops",
            _ => string.Join(", ", agents.Take(agents.Count - 1)) + " and " + agents[^1] + " loop",
        };
        string until = HiddenCharacters.Replace(loop.UntilText);
        return new StripLoop(agents, until, round, loop.MaxRounds, who + " until " + until);
    }

    private static IEnumerable<WorkflowBlock> Inner(IReadOnlyList<WorkflowBlock> blocks) =>
        blocks.SelectMany(block => block switch
        {
            LoopBlock loop => Inner(loop.Steps),
            IfBlock branch => Inner(branch.Steps).Concat(Inner(branch.Else)),
            _ => [block],
        });

    private static T? Read<T>(string json, System.Text.Json.Serialization.Metadata.JsonTypeInfo<T> type)
        where T : class
    {
        try
        {
            return JsonSerializer.Deserialize(json, type);
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
