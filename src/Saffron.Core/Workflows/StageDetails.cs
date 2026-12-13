using System.Globalization;
using System.Text;
using System.Text.Json;
using Saffron.Contracts.Threads;
using Saffron.Core.Storage;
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
    /// <summary>DQ-195: what stands where <c>thread.diff</c> went; the diff itself is not kept. {0} is the size <c>step_started</c> recorded.</summary>
    public const string DiffLineFormat = "The thread's diff when this step began: {0} characters. The diff itself isn't kept.";

    private static readonly CompositeFormat DiffLineComposite = CompositeFormat.Parse(DiffLineFormat);

    /// <summary>
    /// The row <paramref name="key"/> of the thread whose events, in seq order, are <paramref name="events"/>; null when there
    /// is no such row.
    /// </summary>
    public static StageDetail? Build(IReadOnlyList<StoredEvent> events, WorkflowDefinition definition, string key)
    {
        ArgumentNullException.ThrowIfNull(events);
        ArgumentNullException.ThrowIfNull(key);
        StagesFold fold = new(definition);
        foreach (StoredEvent stored in events)
        {
            fold.Apply(stored);
        }

        if (key == StagesFold.DoneKey)
        {
            return fold.View().Finished ? new StageDetail(StagesFold.DoneRow(), Result: null, Given: null, [], [], Next: null) : null;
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
            diffLine = WorkflowSupport.GivesDiff(step) ? DiffLine(execution.Given) : null;
            given = Given(events, definition, step, execution.StartSeq, diffLine);
        }

        HashSet<string> ids = new(execution.Ids, StringComparer.Ordinal);
        List<StoredEvent> own = [.. events.Where(stored => stored.StepExecutionId is string id && ids.Contains(id) && EventKinds.Items.Contains(stored.Kind))];
        List<ThreadItem> items = EventProjection.ToItems(own, [.. events.Where(stored => stored.Kind == EventKinds.ToolResult)]);
        return new StageDetail(
            row, result, given, [.. items.OfType<ToolCallItem>()], [.. items.Where(item => item is UserMessageItem or AgentMessageItem or AskedAgainItem)],
            Next(fold, execution), diffLine);
    }

    /// <summary>DQ-195's line, with the size the step's start recorded.</summary>
    public static string DiffLine(int? characters) =>
        string.Format(CultureInfo.InvariantCulture, DiffLineComposite, (characters ?? 0).ToString("N0", CultureInfo.InvariantCulture));

    /// <summary>
    /// AC-2: the 4a composer's text over the copy's <c>with:</c>, each step reference resolved against the latest completed
    /// output written before <paramref name="startSeq"/> (a skip after it reads as none), never a later one.
    /// </summary>
    public static string Given(IReadOnlyList<StoredEvent> events, WorkflowDefinition definition, AgentBlock step, long startSeq, string? diffLine)
    {
        ArgumentNullException.ThrowIfNull(events);
        ArgumentNullException.ThrowIfNull(definition);
        string task = string.Empty;
        Dictionary<string, JsonElement> outputs = new(StringComparer.Ordinal);
        HashSet<string> skipped = new(StringComparer.Ordinal);
        bool taskSeen = false;
        foreach (StoredEvent stored in events.TakeWhile(stored => stored.Seq < startSeq))
        {
            switch (stored.Kind)
            {
                case EventKinds.Message when !taskSeen:
                    taskSeen = true;
                    task = Read(stored.PayloadJson, EventJson.Default.MessagePayload)?.Text ?? string.Empty;
                    break;
                case EventKinds.Skipped when Read(stored.PayloadJson, EventJson.Default.SkippedPayload) is { } skip:
                    outputs.Remove(skip.Step);
                    skipped.Add(skip.Step);
                    break;
                case EventKinds.StepFinished when Read(stored.PayloadJson, EventJson.Default.StepFinishedPayload) is { Outcome: StepOutcomes.Completed, Step: string id, Output: JsonElement output }:
                    outputs[id] = output.Clone();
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
                case ReferenceKind.Step when !skipped.Contains(reference.Name) && outputs.TryGetValue(reference.Name, out JsonElement output):
                    return StepMessage.Field(output, reference.Fields);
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

    private static StageNext Until(StagesFold fold, LoopBlock loop, ConditionPayload condition, long seq)
    {
        StageExecution? next = fold.Executions.FirstOrDefault(candidate => !candidate.IsSkip && candidate.StartSeq > seq);
        string? name = next is null ? null : fold.RowOf(next).Name;
        if (!condition.Result)
        {
            int round = (condition.Round ?? 0) + 1;
            return new StageNext(
                loop.UntilText, Result: false, string.Create(CultureInfo.InvariantCulture, $"The loop went round again: {name ?? loop.Steps.OfType<AgentBlock>().FirstOrDefault()?.Agent}, round {round}."),
                StageNextKind.WentRoundAgain, name, round);
        }

        return name is null && fold.View().Finished
            ? new StageNext(loop.UntilText, Result: true, "The loop ended, and so did the workflow.", StageNextKind.LoopAndWorkflowEnded)
            : new StageNext(loop.UntilText, Result: true, $"The loop ended. Next: {name}.", StageNextKind.LoopEnded, name);
    }

    private static StageNext If(StagesFold fold, IfBlock branch, ConditionPayload condition, long seq)
    {
        if (condition.Result)
        {
            string? first = FirstStep(branch.Steps) is WorkflowBlock step ? (step as AgentBlock)?.Agent ?? step.Id : null;
            return new StageNext(branch.WhenText, Result: true, $"Took this branch: {first}.", StageNextKind.TookBranch, first);
        }

        List<StageExecution> passed = [.. fold.Executions.Where(candidate => candidate.IsSkip && candidate.StartSeq > seq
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

    private static WorkflowBlock? FirstStep(IReadOnlyList<WorkflowBlock> blocks)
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
