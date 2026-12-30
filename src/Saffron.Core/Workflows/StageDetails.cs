using System.Globalization;
using System.Text;
using System.Text.Json;
using Saffron.Contracts.Threads;
using Saffron.Core.Storage;
using Saffron.Core.Text;
using Saffron.Core.Threads;

namespace Saffron.Core.Workflows;

/// <summary>
/// One opened Stages row (feature 0018, AC-2, AC-3 and AC-6): what it returned, what it was given (rebuilt with the 4a
/// composer over the copy and the outputs that existed when it began), its tool rows and messages, and the condition that
/// followed it. Pure: a function of the thread's events and its copy; nothing is written. The text it returns is the
/// thread's own (confidential): never logged.
/// </summary>
public static class StageDetails
{
    /// <summary>DQ-195: what stands where <c>thread.diff</c> went; the diff itself is not kept. {0} is the size the step's <c>step_finished</c> recorded.</summary>
    public const string DiffLineFormat = "The thread's diff when this step began: {0} characters. The diff itself isn't kept.";

    /// <summary>DQ-195, for a step whose events recorded no size (written before the size was, or still running).</summary>
    public const string DiffLineWithoutSize = "The thread's diff when this step began. The diff itself isn't kept.";

    private static readonly CompositeFormat DiffLineComposite = CompositeFormat.Parse(DiffLineFormat);

    /// <summary>
    /// The row <paramref name="key"/> of the thread whose events, in seq order, are <paramref name="events"/>; null when there
    /// is no such row.
    /// </summary>
    public static StageDetail? Build(IReadOnlyList<StoredEvent> events, WorkflowDefinition definition, string key) => Build(events, definition, key, out _);

    /// <summary>As <see cref="Build(IReadOnlyList{StoredEvent}, WorkflowDefinition, string)"/>, with the step execution ids whose events are the row's own.</summary>
    internal static StageDetail? Build(IReadOnlyList<StoredEvent> events, WorkflowDefinition definition, string key, out IReadOnlySet<string> ownIds)
    {
        ownIds = new HashSet<string>(StringComparer.Ordinal);
        ArgumentNullException.ThrowIfNull(events);
        ArgumentNullException.ThrowIfNull(key);
        StagesFold fold = new(definition);
        foreach (StoredEvent stored in events)
        {
            fold.Apply(stored);
        }

        if (key == StagesFold.DoneKey)
        {
            return fold.View().Finished ? new StageDetail(fold.DoneRow(), Result: null, Given: null, [], [], Next: null) : null;
        }

        if (fold.Executions.FirstOrDefault(candidate => candidate.Key == key) is not StageExecution execution)
        {
            return null;
        }

        StageRow row = fold.RowOf(execution);
        if (execution.IsSkip)
        {
            return new StageDetail(row, Result: null, Given: null, [], [], Next: null);
        }

        ReturnedItem? result = execution.Finished is { Outcome: StepOutcomes.Completed } finished ? EventProjection.ReturnedOf(execution.FinishedSeq, finished) : null;
        string? diffLine = null;
        string? given = null;
        if (execution.Block is AgentBlock step)
        {
            // A step sent "(none)" is shown "(none)", as the composer sent it; DQ-195's line stands only where a diff was sent, or
            // where the log does not say (a log written before the size was, or a step still running).
            diffLine = WorkflowSupport.GivesDiff(step) && execution.Diff is not { Characters: null } ? DiffLine(execution.Diff?.Characters) : null;
            // Infosec's final review of 4c, L-2: the copy drawn, never what the agent was sent, has its hidden characters replaced.
            given = HiddenCharacters.Replace(Given(events, definition, step, execution.StartSeq, diffLine), keepLineBreaksAndTabs: true);
        }

        HashSet<string> ids = new(execution.Ids, StringComparer.Ordinal);
        ownIds = ids;
        List<StoredEvent> own = [.. events.Where(stored => stored.StepExecutionId is string id && ids.Contains(id) && EventKinds.Items.Contains(stored.Kind))];

        // Feature 0044: nothing here says who ran a command, or reads a long one from its blob, so its run is not given half filled.
        List<ThreadItem> items = EventProjection.ToItems(own, [.. events.Where(stored => stored.Kind == EventKinds.ToolResult)]);
        return new StageDetail(
            row, result, given, [.. items.OfType<ToolCallItem>().Select(call => call with { Run = null })], [.. items.Where(item => item is UserMessageItem or AgentMessageItem or AskedAgainItem)],
            Drawn(Next(fold, execution)), diffLine);
    }

    /// <summary>DQ-195's line, with the size of the diff the step was sent when its events recorded one.</summary>
    public static string DiffLine(int? characters) => characters is int size
        ? string.Format(CultureInfo.InvariantCulture, DiffLineComposite, size.ToString("N0", CultureInfo.InvariantCulture))
        : DiffLineWithoutSize;

    /// <summary>
    /// AC-2: the 4a composer's text over the copy's <c>with:</c>, each step reference resolved against the latest completed
    /// output written before <paramref name="startSeq"/>, never a later one, by the composer's own rule (<see cref="GivenValues"/>,
    /// feature 0026): a run's output cut, and a step passed over since given its last fields marked with their round.
    /// </summary>
    public static string Given(IReadOnlyList<StoredEvent> events, WorkflowDefinition definition, AgentBlock step, long startSeq, string? diffLine)
    {
        ArgumentNullException.ThrowIfNull(events);
        ArgumentNullException.ThrowIfNull(definition);
        string task = string.Empty;
        Dictionary<string, JsonElement> outputs = new(StringComparer.Ordinal);
        HashSet<string> skipped = new(StringComparer.Ordinal);
        Dictionary<string, IReadOnlyList<int>> rounds = new(StringComparer.Ordinal);
        Dictionary<string, IReadOnlyList<int>> startedIn = new(StringComparer.Ordinal);
        bool taskSeen = false;
        foreach (StoredEvent stored in events.TakeWhile(stored => stored.Seq < startSeq))
        {
            switch (stored.Kind)
            {
                case EventKinds.Message when !taskSeen:
                    taskSeen = true;
                    task = Read(stored.PayloadJson, EventJson.Default.MessagePayload)?.Text ?? string.Empty;
                    break;
                case EventKinds.StepStarted when Read(stored.PayloadJson, EventJson.Default.StepStartedPayload) is { Step: string started } payload:
                    startedIn[started] = GivenValues.RoundsOf(payload);
                    break;
                case EventKinds.Skipped when Read(stored.PayloadJson, EventJson.Default.SkippedPayload) is { } skip:
                    skipped.Add(skip.Step);
                    break;
                case EventKinds.StepFinished when Read(stored.PayloadJson, EventJson.Default.StepFinishedPayload) is { Outcome: StepOutcomes.Completed, Step: string id, Output: JsonElement output }:
                    outputs[id] = output.Clone();
                    rounds[id] = startedIn.GetValueOrDefault(id) ?? [];
                    skipped.Remove(id);
                    break;
                default:
                    break;
            }
        }

        // The task is the thread's first message, which a step's own start may be written with.
        if (!taskSeen && events.FirstOrDefault(stored => stored.Kind == EventKinds.Message) is { } first)
        {
            task = Read(first.PayloadJson, EventJson.Default.MessagePayload)?.Text ?? string.Empty;
        }

        JsonElement? Resolve(Reference reference)
        {
            switch (reference.Kind)
            {
                case ReferenceKind.Thread when reference.Name == References.Task:
                    return JsonSerializer.SerializeToElement(task, EventJson.Default.String);
                case ReferenceKind.Thread when reference.Name == References.Diff:
                    return diffLine is null ? null : JsonSerializer.SerializeToElement(diffLine, EventJson.Default.String);
                case ReferenceKind.Input:
                    WorkflowInput? input = definition.Inputs.FirstOrDefault(candidate => candidate.Name == reference.Name);
                    string? text = input is { FromTask: true } ? task : input?.Default;
                    return text is null ? null : JsonSerializer.SerializeToElement(text, EventJson.Default.String);
                case ReferenceKind.Step:
                    return GivenValues.ForAgent(
                        definition, reference, outputs.TryGetValue(reference.Name, out JsonElement output) ? output : null, skipped.Contains(reference.Name),
                        rounds.GetValueOrDefault(reference.Name) ?? []);
                default:
                    return null;
            }
        }

        return StepMessage.Compose(task, step, Resolve);
    }

    /// <summary>
    /// AC-3 and DQ-192: the first condition written as this execution ended whose block holds it, or follows it in its list,
    /// and what it decided. Never a value the condition read.
    /// </summary>
    private static StageNext? Next(StagesFold fold, StageExecution execution)
    {
        HashSet<string> ids = new(execution.Ids, StringComparer.Ordinal);
        List<int> at = [.. execution.Frames.Select(frame => frame.I)];
        foreach ((long seq, string? by, ConditionPayload condition) in fold.Conditions)
        {
            List<int> path = [.. condition.Path.Select(frame => frame.I)];
            if (by is null || !ids.Contains(by) || path.Count == 0 || path.Count > at.Count || !path.Take(path.Count - 1).SequenceEqual(at.Take(path.Count - 1)))
            {
                continue;
            }

            WorkflowBlock? block = fold.Walk(condition.Path).ElementAtOrDefault(path.Count - 1);
            return block switch
            {
                LoopBlock loop => Until(fold, loop, condition, seq),
                IfBlock branch => If(fold, branch, condition, seq),
                _ => null,
            };
        }

        return null;
    }

    /// <summary>The condition as written and the sentence, drawn safely (infosec's final review of 4c, L-1): the parser refuses a hidden character in a condition's string.</summary>
    private static StageNext? Drawn(StageNext? next) => next is null ? null : next with
    {
        Condition = HiddenCharacters.Replace(next.Condition),
        Sentence = HiddenCharacters.Replace(next.Sentence),
        Step = next.Step is null ? null : HiddenCharacters.Replace(next.Step),
    };

    private static StageNext Until(StagesFold fold, LoopBlock loop, ConditionPayload condition, long seq)
    {
        StageExecution? next = fold.Executions.FirstOrDefault(candidate => !candidate.IsSkip && candidate.StartSeq > seq);
        string? name = next is not null ? fold.RowOf(next).Name
            // Review of stream A, Minor 7: nothing has started since: the step the handoff named, or the copy's next block.
            : fold.Handoff is { } handoff && handoff.Seq > seq ? StagesFold.NameOf(fold.BlockAt([], handoff.To), handoff.To)
            : fold.NextAfter(condition.Path) is WorkflowBlock following ? StagesFold.NameOf(following, following.Id ?? string.Empty)
            : null;
        if (!condition.Result && condition.Ended is string ended)
        {
            // Feature 0028, AC-6: the loop stopped without its condition met, and why. The words are as built (DQ-236).
            int ran = condition.Round ?? 0;
            string sentence = ended switch
            {
                "unchanged" => string.Create(CultureInfo.InvariantCulture, $"The loop stopped: round {ran} changed nothing."),
                "blocked" => "The loop stopped: an agent said it is blocked.",
                _ => string.Create(CultureInfo.InvariantCulture, $"The loop stopped: its rounds ran out after round {ran}."),
            };
            return new StageNext(loop.UntilText, Result: false, sentence, StageNextKind.LoopStopped, name, ran);
        }

        if (!condition.Result)
        {
            int round = (condition.Round ?? 0) + 1;
            return new StageNext(
                loop.UntilText, Result: false, string.Create(CultureInfo.InvariantCulture, $"The loop went round again: {name ?? loop.Steps.OfType<AgentBlock>().FirstOrDefault()?.Agent}, round {round}."),
                StageNextKind.WentRoundAgain, name, round);
        }

        if (condition.CheckAgain == true)
        {
            // Feature 0051, AC-15: the loop hasn't ended: its check runs once more first.
            return new StageNext(loop.UntilText, Result: true, "The loop is about to end. First its check runs again, for the projects that haven't passed on these files.", StageNextKind.LoopEnded, name);
        }

        if (name is not null)
        {
            return new StageNext(loop.UntilText, Result: true, $"The loop ended. Next: {name}.", StageNextKind.LoopEnded, name);
        }

        // Nothing follows it: the workflow ends, unless an outer loop's condition decides what comes next.
        bool inLoop = fold.Walk(condition.Path).Take(condition.Path.Count - 1).Any(block => block is LoopBlock);
        return inLoop
            ? new StageNext(loop.UntilText, Result: true, "The loop ended.", StageNextKind.LoopEnded)
            : new StageNext(loop.UntilText, Result: true, "The loop ended, and so did the workflow.", StageNextKind.LoopAndWorkflowEnded);
    }

    private static StageNext If(StagesFold fold, IfBlock branch, ConditionPayload condition, long seq)
    {
        if (condition.Result)
        {
            string? first = StagesFold.FirstStep(branch.Steps) is WorkflowBlock step ? (step as AgentBlock)?.Agent ?? step.Id : null;
            return new StageNext(branch.WhenText, Result: true, $"Took this branch: {first}.", StageNextKind.TookBranch, first);
        }

        List<StageExecution> passed = [.. fold.Executions.Where(candidate => candidate.IsSkip && candidate.SkipLine is null && candidate.StartSeq > seq
            && candidate.Frames.Count > condition.Path.Count && candidate.Frames.Take(condition.Path.Count).Select(frame => frame.I).SequenceEqual(condition.Path.Select(frame => frame.I)))];
        string? named = passed.Count == 0 ? null : fold.RowOf(passed[0]).Name;
        string sentence = passed.Count switch
        {
            0 => "Passed this branch over.",
            1 => $"Passed this branch over: {named} was skipped.",
            _ => string.Create(CultureInfo.InvariantCulture, $"Passed this branch over: {named} and {passed.Count - 1} more were skipped."),
        };
        return new StageNext(branch.WhenText, Result: false, sentence, StageNextKind.PassedBranchOver, named, MoreSkipped: Math.Max(0, passed.Count - 1));
    }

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
