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

/// <summary>
/// A workflow thread as it runs (feature 0013, section 4.1): parsed from the thread's copy, never from the files on disk.
/// 4a runs agent steps only, so the cursor is an index into the top-level steps. Its fields change only under the thread's lock.
/// </summary>
internal sealed class ThreadWorkflow(WorkflowDefinition definition, IReadOnlyDictionary<string, ThreadAgent> agents, string task)
{
    public WorkflowDefinition Definition { get; } = definition;

    /// <summary>The thread's copy of each agent the workflow names, by name.</summary>
    public IReadOnlyDictionary<string, ThreadAgent> Agents { get; } = agents;

    /// <summary><c>thread.task</c>: the thread's first message. Confidential: never logged.</summary>
    public string Task { get; } = task;

    /// <summary>The steps in order; a copy with any other block is never a <see cref="ThreadWorkflow"/> in 4a.</summary>
    public IReadOnlyList<AgentBlock> Steps { get; } = [.. definition.Steps.Cast<AgentBlock>()];

    /// <summary>The index of the step to run next or that is running; <see cref="Steps"/>' count once the workflow has ended.</summary>
    public int Cursor { get; set; }

    /// <summary>The latest completed execution's returned JSON, by step id (AC-6). Confidential: never logged.</summary>
    public Dictionary<string, JsonElement> Outputs { get; } = new(StringComparer.Ordinal);

    /// <summary>The provider's session of each step that has one, by step id (AC-7), as <c>thread_step_session</c> holds them.</summary>
    public Dictionary<string, string> Sessions { get; } = new(StringComparer.Ordinal);

    /// <summary>The header row of the step that runs now, or ran last, to draw its outcome in place (section 6).</summary>
    public StepHeaderItem? Header { get; set; }

    /// <summary>The step the next turn runs; null once the workflow has ended.</summary>
    public AgentBlock? Running => Cursor < Steps.Count ? Steps[Cursor] : null;

    /// <summary>Whose agent and session a turn uses: the running step, or after the end the last step (AC-10).</summary>
    public AgentBlock Owner => Running ?? Steps[^1];

    public bool HasNext => Cursor + 1 < Steps.Count;

    /// <summary>
    /// The running step has begun: its header is the latest. False for a step handed off to while the thread stopped, which
    /// the next turn begins (review of 4a, item 6); true after the end.
    /// </summary>
    public bool RunningBegun => Running is not AgentBlock running || Header?.Step == running.StepId;

    /// <summary>The cursor as stored (section 4.1): <c>{"path":[i]}</c>, and once ended the last step that ran.</summary>
    public string CursorJson() => JsonSerializer.Serialize(
        new WorkflowCursor([Cursor], Running is null ? [Steps.Count - 1] : null), EventJson.Default.WorkflowCursor);

    /// <summary>What the running step is sent (section 4.3).</summary>
    public string Compose() => StepMessage.Compose(Task, Running ?? throw new InvalidOperationException("The workflow has ended."), Resolve);

    /// <summary>A reference's value (AC-6): a field of the step's latest completed execution, the task, or an input; null for none.</summary>
    public JsonElement? Resolve(Reference reference)
    {
        ArgumentNullException.ThrowIfNull(reference);
        switch (reference.Kind)
        {
            case ReferenceKind.Thread when reference.Name == References.Task:
                return JsonSerializer.SerializeToElement(Task, EventJson.Default.String);
            case ReferenceKind.Input:
                WorkflowInput? input = Definition.Inputs.FirstOrDefault(candidate => candidate.Name == reference.Name);
                string? text = input is { FromTask: true } ? Task : input?.Default;
                return text is null ? null : JsonSerializer.SerializeToElement(text, EventJson.Default.String);
            case ReferenceKind.Step when Outputs.TryGetValue(reference.Name, out JsonElement output):
                return StepMessage.Field(output, reference.Fields);
            default:
                return null;
        }
    }
}

/// <summary>Feature 0013, sections 3 and 4: starting a workflow thread, its copy, and running its agent steps one after another.</summary>
internal sealed partial class ThreadEngine
{
    private const string WorkflowCopyUnreadableCode = "workflow_copy_unreadable";

    /// <summary>A start refused for no reason the store gave (DQ-149).</summary>
    private const string WorkflowNotLoaded = "The workflow couldn't be loaded.";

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
        ThreadSource source, string text, Placement? placement, string file, AgentOrigin? from, CancellationToken cancellationToken)
    {
        List<DefinitionRoot> roots = Roots(source);
        IReadOnlyList<DefinitionRoot> searched = from == AgentOrigin.EveryProject ? [.. roots.Where(root => root.Kind == DefinitionRootKind.Home)] : roots;
        WorkflowLoad load = await Definitions.LoadWorkflowAsync(searched, file, cancellationToken).ConfigureAwait(false);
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
            (ScratchpadSource, WorkspaceKind.Scratchpad or null) => await StartCoreAsync(source, text, agent: null, cancellationToken, load.Workflow).ConfigureAwait(false),
            (ProjectSource project, WorkspaceKind.Worktree or WorkspaceKind.Checkout or null) =>
                await StartProjectOrCancelAsync(project, text, placement, agent: null, cancellationToken, load.Workflow).ConfigureAwait(false),
            _ => throw new ArgumentException("A Scratchpad thread runs in the Scratchpad, and a project thread in a worktree or the project folder.", nameof(placement)),
        };
    }

    /// <summary>Why the copy of <paramref name="loaded"/> could not run, or null: the thread runs from its copy, so it is read as it will be.</summary>
    private string? CopyProblem(LoadedWorkflow loaded, string text)
    {
        if (WorkflowCopyOf(string.Empty, loaded) is not WorkflowCopyRecord copy)
        {
            // DQ-148: the skill is named where it is known; it always is here, but a copy refused for any other reason is not.
            return SkillNamedTwice(loaded) is string skill
                ? $"Two of the workflow's agents carry different skills named {skill}."
                : "Two of the workflow's agents carry different skills of the same name.";
        }

        return WorkflowFrom(copy, text) is null ? WorkflowNotLoaded : null;
    }

    /// <summary>The first skill name two of the workflow's agents carry as different skills, or null (DQ-148).</summary>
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
            JsonSerializer.Serialize(new WorkflowCursor([0]), EventJson.Default.WorkflowCursor));
    }

    /// <summary>
    /// The thread's workflow from its copy (sections 3 and 4.5), or null when any part of it is missing or no longer parses,
    /// it uses a block this build does not run, or its cursor is damaged. The caller fails the thread closed. Anything else
    /// the copy throws as it is read is null too (review of 4a's re-review): one thread's copy fails that thread closed, and
    /// never the load of every other.
    /// </summary>
    private ThreadWorkflow? WorkflowFrom(WorkflowCopyRecord copy, string task, IReadOnlyDictionary<string, string>? sessions = null)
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

            if (definition.AgentNames().Any(name => !agents.ContainsKey(name))
                || ReadPayload(copy.CursorJson, EventJson.Default.WorkflowCursor) is not { Path: [int cursor] }
                || cursor < 0 || cursor > definition.Steps.Count)
            {
                return null;
            }

            ThreadWorkflow workflow = new(definition, agents, task) { Cursor = cursor };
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
    /// A workflow thread at load (section 4.5): from its copy, cursor and step sessions, its task, and each step's latest
    /// output from its <c>step_finished</c> events. A copy that cannot be read leaves the thread marked: it is never the
    /// assistant, gets no tools, and every turn fails before the provider starts (section 3, "What 4a must keep").
    /// </summary>
    private async Task ApplyWorkflowAsync(ThreadEntry entry, WorkflowThreadRecord stored, CancellationToken cancellationToken)
    {
        IReadOnlyList<StoredEvent> first = await store.ReadEventsAfterAsync(entry.Id, 0, 1, [EventKinds.Message], cancellationToken).ConfigureAwait(false);
        string task = first.Count == 1 ? ReadPayload(first[0].PayloadJson, EventJson.Default.MessagePayload)?.Text ?? string.Empty : string.Empty;
        if (WorkflowFrom(stored.Copy, task, stored.Sessions) is not ThreadWorkflow workflow)
        {
            entry.Agent = null;
            entry.UnreadableWorkflow = stored.Copy;
            WorkflowCopyUnreadable(logger, entry.Id);
            return;
        }

        long after = 0;
        StoredEvent? lastHeader = null;
        while (true)
        {
            IReadOnlyList<StoredEvent> page = await store.ReadEventsAfterAsync(entry.Id, after, WorkflowEventPage, [EventKinds.StepFinished, EventKinds.StepStarted], cancellationToken).ConfigureAwait(false);
            foreach (StoredEvent stored2 in page)
            {
                if (stored2.Kind == EventKinds.StepStarted)
                {
                    lastHeader = ReadPayload(stored2.PayloadJson, EventJson.Default.StepStartedPayload) is { Begins: true } ? stored2 : lastHeader;
                }
                else if (ReadPayload(stored2.PayloadJson, EventJson.Default.StepFinishedPayload) is { Outcome: StepOutcomes.Completed, Step: string step, Output: JsonElement output })
                {
                    workflow.Outputs[step] = output.Clone();
                }
            }

            if (page.Count < WorkflowEventPage)
            {
                break;
            }

            after = page[^1].Seq;
        }

        entry.Workflow = workflow;
        workflow.Header = lastHeader is null ? null : await HeaderAsync(entry.Id, lastHeader, cancellationToken).ConfigureAwait(false);
        PrepareStep(entry, begins: false, ops: null);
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
    /// What a turn sends when the user sends <paramref name="text"/> (section 4.4): a workflow step with no session yet is sent
    /// what it is given, then the words; anything else, the words alone. Under the thread's lock.
    /// </summary>
    private static string? StepText(ThreadEntry entry, string? text)
    {
        if (entry.Workflow is not { Running: AgentBlock } workflow || entry.Session is not null)
        {
            return null;
        }

        string composed = workflow.Compose();
        return string.IsNullOrEmpty(text) ? composed : composed + "\n\n" + text;
    }

    /// <summary>A <c>step_started</c>'s payload: the workflow step's id and place when one runs, and on its first start the size it was sent.</summary>
    private static string StepStartedJson(ThreadEntry entry, RunId runId, int? attempt = null, int? given = null)
    {
        ThreadWorkflow? workflow = entry.Workflow is { Running: not null } running ? running : null;
        AgentBlock? step = workflow?.Running;
        StepStartedPayload payload = new(
            AgentNameOf(entry), entry.ModelAlias, runId.Value, entry.Agent?.Hash ?? entry.UnreadableCopy?.AgentFile.Hash, attempt, step?.StepId,
            workflow is null ? null : [workflow.Cursor], step is not null && given is not null ? true : null, step is null ? null : given);
        return JsonSerializer.Serialize(payload, EventJson.Default.StepStartedPayload);
    }

    /// <summary>The <c>step_finished</c> of the step that ran, with its id when it is a workflow step.</summary>
    private static StepFinishedPayload WithStep(ThreadEntry entry, StepFinishedPayload payload) =>
        entry.Workflow?.Running is AgentBlock step ? payload with { Step = step.StepId } : payload;

    /// <summary>A started step's header row (section 6), when <paramref name="stored"/> begins a workflow step.</summary>
    private static StepHeaderItem? NewHeader(StoredEvent stored) =>
        ReadPayload(stored.PayloadJson, EventJson.Default.StepStartedPayload) is { Begins: true, Step: string step, Path: [int at, ..] } started
            ? new StepHeaderItem(stored.Seq, at + 1, step, started.Agent, started.Model)
            : null;

    /// <summary>Draws the running step's outcome on its header row (section 6). Under the thread's lock.</summary>
    private static void MarkHeader(ThreadEntry entry, StepOutcome outcome)
    {
        if (entry.Workflow is { Header: StepHeaderItem header } workflow && header.Outcome != outcome)
        {
            workflow.Header = header with { Outcome = outcome };
            Post(entry, new ItemReplaced(workflow.Header));
        }
    }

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

        string? last = null;
        bool handedOff = false;
        bool another = false;
        long after = started.Seq;
        while (!another)
        {
            IReadOnlyList<StoredEvent> page = await store.ReadEventsAfterAsync(
                threadId, after, WorkflowEventPage, [EventKinds.StepStarted, EventKinds.StepFinished, EventKinds.Handoff], cancellationToken).ConfigureAwait(false);
            foreach (StoredEvent stored in page)
            {
                if (stored.Kind == EventKinds.StepStarted)
                {
                    StepStartedPayload? payload = ReadPayload(stored.PayloadJson, EventJson.Default.StepStartedPayload);
                    if (payload?.Begins == true)
                    {
                        another = true;
                        break;
                    }

                    if (payload?.Step == header.Step)
                    {
                        (last, handedOff) = (null, false);
                    }
                }
                else if (stored.Kind == EventKinds.Handoff)
                {
                    handedOff = last == StepOutcomes.Completed && ReadPayload(stored.PayloadJson, EventJson.Default.HandoffPayload)?.From == header.Step;
                }
                else if (ReadPayload(stored.PayloadJson, EventJson.Default.StepFinishedPayload) is { } finished && finished.Step == header.Step)
                {
                    (last, handedOff) = (finished.Outcome, false);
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

        List<ThreadItem> headers = [];
        foreach (StoredEvent stored in started.OrderBy(stored => stored.Seq))
        {
            if (await HeaderAsync(threadId, stored, cancellationToken).ConfigureAwait(false) is StepHeaderItem header)
            {
                headers.Add(header);
            }
        }

        return headers;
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
    private async Task<AfterStep> HandOffAsync(ThreadEntry entry, ActiveTurn turn, string stepExecutionId, JsonElement returned, RuntimeApproval approval, SendBlock block)
    {
        string nextStep = Guid.CreateVersion7(time.GetUtcNow()).ToString("N");
        RunId runId = new(Guid.CreateVersion7(time.GetUtcNow()).ToString("N"));
        Completed completed = new(Returned: returned);
        string text;
        ValueTask written;
        HandOffUndo undo;
        List<WriteOp> closes = [];
        List<ThreadItem> shown = [];
        StepHeaderItem? handedOff;
        long firstSeq;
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
            if (entry.Live is not null)
            {
                closes.Add(CloseLive(entry, stepExecutionId, finalText: null, interrupted: false));
            }

            CloseOpenCalls(entry, stepExecutionId, closes);
            List<WriteOp> ops = [.. closes];
            undo = new HandOffUndo(workflow, entry, turn);
            StepFinishedPayload finished = WithStep(entry, new StepFinishedPayload(StepOutcomes.Completed, returned, ReturnedJson.TypesOf(entry.Agent!.Returns)));
            StoredEvent stepEnd = NewEvent(entry, EventKinds.StepFinished, JsonSerializer.Serialize(finished, EventJson.Default.StepFinishedPayload), stepExecutionId);
            ops.Add(new AppendEvent(stepEnd));
            firstSeq = stepEnd.Seq;
            if (EventProjection.ReturnedOf(stepEnd.Seq, finished) is ReturnedItem returnedItem)
            {
                shown.Add(returnedItem);
            }

            WriteHandOff(entry, workflow, returned, stepExecutionId, ops, out handedOff);
            turn.Approval = approval;
            entry.FinishedCalls = 0;
            entry.ReplyStarted = false;
            entry.CommandDirectory = null;
            entry.CommandResults.Clear();
            entry.DeniedTails.Clear();
            text = workflow.Compose();
            StoredEvent started = NewEvent(entry, EventKinds.StepStarted, StepStartedJson(entry, runId, given: text.Length), nextStep);
            ops.Add(new AppendEvent(started));
            workflow.Header = NewHeader(started);
            shown.Add(workflow.Header!);
            written = Queue(new WriteCommand(ops, Flush: true));
        }

        try
        {
            await written.ConfigureAwait(false);
        }
        catch (Exception failure) when (failure is StoreWriteException or InvalidOperationException or ChannelClosedException)
        {
            // Review of 4a, item 5: nothing of the handoff is stored, so memory goes back to the finishing step, which fails
            // there and is run again by Retry. No view was shown the next step. The step's message and calls, closed in
            // memory, are written with its failure (infosec N-5).
            StoreWriteFailed(logger, (failure as StoreWriteException)?.ResultCode ?? 0);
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

            HandedOff(logger, entry.Workflow!.Cursor + 1, entry.Workflow.Steps.Count);
        }

        return new NextStepBegun(nextStep, runId, text);
    }

    /// <summary>
    /// The handoff from the running step, which completed with <paramref name="returned"/>, to the next (section 4.2): its
    /// output kept, its header handed off, the <c>handoff</c> event and the cursor, and the thread pointed at the next step,
    /// whose context is applied as it begins. Under the thread's lock.
    /// </summary>
    /// <param name="handedOff">
    /// The finishing step's header, handed off, which the caller must post; null when it has none. It is not posted here, so
    /// each caller posts it as its own path posts rows: the next step's handoff once the write is stored (a refused write
    /// must never have shown it handed off; re-review of 4a's second round, N-1), a stopping handoff with the rest of its end
    /// (third re-review of 4a, Major). An out parameter, so that no caller can drop it without naming it.
    /// </param>
    private void WriteHandOff(ThreadEntry entry, ThreadWorkflow workflow, JsonElement returned, string stepExecutionId, List<WriteOp> ops, out StepHeaderItem? handedOff)
    {
        AgentBlock from = workflow.Running!;
        workflow.Outputs[from.StepId] = returned.Clone();
        handedOff = workflow.Header is StepHeaderItem header ? header with { Outcome = StepOutcome.HandedOff } : null;
        workflow.Header = handedOff;
        workflow.Cursor++;
        AgentBlock to = workflow.Running!;
        ops.Add(new AppendEvent(NewEvent(entry, EventKinds.Handoff, JsonSerializer.Serialize(new HandoffPayload(from.StepId, to.StepId), EventJson.Default.HandoffPayload), stepExecutionId)));
        ops.Add(new SetWorkflowCursor(entry.Id, workflow.CursorJson()));
        PrepareStep(entry, begins: true, ops);
    }

    /// <summary>What a handoff changes in memory, as it was before, to put back when the store refuses it (review of 4a, item 5).</summary>
    /// <remarks>
    /// The seqs the refused handoff numbered (its events and the next step's start) are not given back: the next event takes
    /// the seq after them, and the gap is intended. Nothing reads seq as contiguous; every reader orders by it and pages from
    /// a seq it was given (infosec, re-review of 4a's second round).
    /// </remarks>
    private sealed class HandOffUndo
    {
        private readonly ThreadWorkflow _workflow;
        private readonly ThreadEntry _entry;
        private readonly ActiveTurn _turn;
        private readonly RuntimeApproval? _approval;
        private readonly int _cursor;
        private readonly StepHeaderItem? _header;
        private readonly int _finishedCalls;
        private readonly string _step;
        private readonly JsonElement? _output;
        private readonly string _nextStep;
        private readonly string? _nextSession;

        public HandOffUndo(ThreadWorkflow workflow, ThreadEntry entry, ActiveTurn turn)
        {
            _workflow = workflow;
            _entry = entry;
            _turn = turn;
            _approval = turn.Approval;
            _cursor = workflow.Cursor;
            _header = workflow.Header;
            _finishedCalls = entry.FinishedCalls;
            _step = workflow.Running!.StepId;
            _output = workflow.Outputs.TryGetValue(_step, out JsonElement output) ? output : null;
            _nextStep = workflow.Steps[workflow.Cursor + 1].StepId;
            _nextSession = workflow.Sessions.GetValueOrDefault(_nextStep);
        }

        public void Apply()
        {
            _workflow.Cursor = _cursor;
            _workflow.Header = _header;
            _entry.FinishedCalls = _finishedCalls;

            // Not observable today: a refused handoff ends the turn as storage_failed, whose end reads no approval (only a
            // completed or credential-rejected end does). Put back so memory never holds the next step's check for this one.
            _turn.Approval = _approval;
            if (_output is JsonElement output)
            {
                _workflow.Outputs[_step] = output;
            }
            else
            {
                _workflow.Outputs.Remove(_step);
            }

            if (_nextSession is string handle)
            {
                _workflow.Sessions[_nextStep] = handle;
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
