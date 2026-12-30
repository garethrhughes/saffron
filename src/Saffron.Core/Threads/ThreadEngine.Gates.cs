using System.Text.Json;
using Microsoft.Extensions.Logging;
using Saffron.Contracts.Threads;
using Saffron.Contracts.Workspace;
using Saffron.Core.Definitions;
using Saffron.Core.Providers;
using Saffron.Core.Storage;
using Saffron.Core.Workflows;

namespace Saffron.Core.Threads;

/// <summary>
/// Feature 0016, section 5: a workflow's <c>gate</c>. The thread waits <c>needs_you</c> (<c>gate</c>) with a <c>request</c> and
/// the sign-off card; each answer is a <c>decision</c>, the gate's output <c>{ decision, feedback }</c> on its
/// <c>step_finished</c>, and the cursor's advance, in one command. Also the cards and the notification of a workflow's own
/// questions (the gate and a loop's rounds, section 4).
/// </summary>
internal sealed partial class ThreadEngine
{
    /// <summary>A start refused because the first step its walk reaches is a gate (feature 0016, as built: no step has run to sign off).</summary>
    private const string GateAtTheBeginning = "It begins with a sign-off. Put an agent step first.";

    /// <summary>As <see cref="GateAtTheBeginning"/>, where a condition on the task led to the gate.</summary>
    private const string GateFirst = "This workflow asks for your sign-off before any step has run.";

    /// <summary>The declared types of a gate's output, for its returned block.</summary>
    private static readonly IReadOnlyDictionary<string, string> GateOutputTypes =
        new Dictionary<string, string>(StringComparer.Ordinal) { ["decision"] = "one_of", ["feedback"] = "text" };

    public Task<SendBlock> AnswerGateAsync(ThreadId thread, long requestSeq, GateAnswer answer, CancellationToken cancellationToken)
    {
        lifecycle.EnsureReady();
        ArgumentNullException.ThrowIfNull(answer);
        ArgumentException.ThrowIfNullOrWhiteSpace(answer.Decision);
        if (answer.Decision == GateAnswers.Revise && string.IsNullOrWhiteSpace(answer.Feedback))
        {
            throw new ArgumentException("Request changes needs the user's feedback.", nameof(answer));
        }

        ThreadEntry? entry = catalog.Find(thread);
        return entry is null
            ? Task.FromResult(SendBlock.ThreadBusy)
            : Task.Run(() => AnswerGateCoreAsync(entry, requestSeq, answer, cancellationToken), cancellationToken);
    }

    /// <summary>
    /// The answer to the gate that waits (section 5): shown, logged and run only once the store holds its command; a command
    /// the store refuses puts memory back as it was and returns <see cref="SendBlock.NotSaved"/>, as a rounds answer does.
    /// </summary>
    private async Task<SendBlock> AnswerGateCoreAsync(ThreadEntry entry, long requestSeq, GateAnswer answer, CancellationToken cancellationToken)
    {
        bool commandsCard;
        lock (entry.Gate)
        {
            commandsCard = entry.GateCard is { Kind: GateCardKind.ProjectCommands };
        }

        if (commandsCard)
        {
            // Feature 0034, AC-7: Saffron's own question about the project's commands takes Accept or Not now.
            return await AnswerCommandsAsync(entry, requestSeq, answer.Decision, cancellationToken).ConfigureAwait(false);
        }

        bool stops = answer.Decision == GateAnswers.Stop;

        // Stop runs nothing, so the provider is not checked for it.
        (RuntimeApproval? approval, SendBlock block) = stops ? (null, SendBlock.None) : await TurnBlockAsync(entry, cancellationToken).ConfigureAwait(false);
        string? feedback = string.IsNullOrWhiteSpace(answer.Feedback) ? null : answer.Feedback;
        if (!stops)
        {
            // Feature 0028, AC-1: a gate that ends a round of a loop is judged with the diff the round left.
            await MeasureRoundAsync(entry, workflow => workflow.Gate is null ? null : workflow.AfterGate(GateOutput(answer.Decision, feedback)), cancellationToken).ConfigureAwait(false);
        }

        ActiveTurn? turn = null;
        string sent = string.Empty;
        string stepExecutionId = string.Empty;
        RunId runId = default;
        ValueTask written;
        RoundsUndo undo;
        long firstSeq;
        OwedNotification owed;
        StepHeaderItem? loopStopped = null;
        List<ThreadItem> shown = [];
        using (entry.Enter())
        {
            if (entry.Deleted || entry.Turn is not null || PushRunning(entry)
                || entry is not { QuestionUnsaved: false, State: ThreadState.NeedsYou, Reason: ThreadStateReason.Gate, GateCard: GateCard card }
                || card.RequestSeq != requestSeq || entry.Workflow is not { Gate: GateBlock gate } workflow
                || !(stops || gate.Answers.Contains(answer.Decision, StringComparer.Ordinal)))
            {
                return SendBlock.ThreadBusy;
            }

            JsonElement output = GateOutput(answer.Decision, feedback);
            Walk? walk = stops ? null : workflow.AfterGate(output);
            if (walk is { Stop: WalkStop.Step } && block != SendBlock.None)
            {
                return block;
            }

            ThreadState from = entry.State;
            undo = new RoundsUndo(entry, workflow);
            try
            {
                firstSeq = entry.NextSeq;
                string? gateExecution = entry.GateExecution;
                List<WriteOp> ops = [];
                DecisionPayload decision = new(
                    CallId: null, requestSeq, answer.Decision, Permissions.PermissionBy.User, Rule: null, Scope: null, NoteChars: feedback?.Length ?? 0, Note: null, WorkflowDecisions.Gate);
                ops.Add(new AppendEvent(NewEvent(entry, EventKinds.Decision, JsonSerializer.Serialize(decision, EventJson.Default.DecisionPayload), gateExecution)));
                StepFinishedPayload finished = new(StepOutcomes.Completed, output, GateOutputTypes, Step: gate.StepId);
                StoredEvent gateEnd = NewEvent(entry, EventKinds.StepFinished, JsonSerializer.Serialize(finished, EventJson.Default.StepFinishedPayload), gateExecution);
                ops.Add(new AppendEvent(gateEnd));
                if (EventProjection.ReturnedOf(gateEnd.Seq, finished) is ReturnedItem returned)
                {
                    shown.Add(returned);
                }

                // The card goes only once the store holds the answer (below).
                entry.GateCard = null;
                entry.GateExecution = null;
                workflow.ApplyGate(walk, output);

                // Feature 0028, review round 2: a loop that ended after the gate says why on the last step's header, shown once
                // the store holds the answer (below), as the end of a step marks it.
                if (walk?.Ended is LoopEndReason ended && workflow.Header is StepHeaderItem last && last.LoopEnd != ended)
                {
                    loopStopped = workflow.Header = last with { LoopEnd = ended };
                }

                if (walk is null)
                {
                    // Stop: the gate's output is written and the thread stops at the gate; a later message goes to the step
                    // that ran last, and the gate asks again when its turn ends (as built).
                    SetRestingState(entry, from, ThreadState.Stopped, ThreadStateReason.None, ops);
                    entry.StoppedByUser = true;
                }
                else if (walk.Stop == WalkStop.Step)
                {
                    turn = new ActiveTurn(new CancellationTokenSource()) { Approval = approval };
                    entry.Turn = turn;
                    entry.State = ThreadState.Working;
                    entry.Reason = ThreadStateReason.None;
                    PrepareStep(entry, begins: true, ops);
                    ops.Add(new SetWorkflowCursor(entry.Id, workflow.CursorJson()));

                    // Feature 0023, AC-9: after Carry on the next step may be a run or report step, which is sent nothing.
                    sent = workflow.ToSend();
                    (stepExecutionId, runId, _) = BeginTurn(entry, text: null, from, ops, given: workflow.Running is null ? null : sent.Length, walked: walk);
                    ops.Add(new UpdateThreadState(entry.Id, ThreadState.Working, ThreadStateReason.None, time.GetUtcNow()));
                    if (workflow.Running is not null)
                    {
                        // A run or report step has no header; the last agent step's is shown already.
                        shown.Add(workflow.Header!);
                    }
                }
                else
                {
                    AppendWalk(entry, walk, gateExecution, ops);
                    ops.Add(new SetWorkflowCursor(entry.Id, workflow.CursorJson()));
                    (ThreadState to, ThreadStateReason reason) = RestAfterWalk(entry, workflow, walk, gateExecution, ops, shown);
                    SetRestingState(entry, from, to, reason, ops);
                }

                owed = OweNotification(entry);
                written = Queue(new WriteCommand(ops, Flush: true));
            }
#pragma warning disable CA1031 // As in HeldStepWrittenAsync: whatever was thrown, the thread waits as it did (issue #56). Under the lock, so no other answer comes between.
            catch (Exception failure)
#pragma warning restore CA1031
            {
                PutBackHeldStep(entry, undo.Apply, turn, failure);
                return SendBlock.NotSaved;
            }
        }

        if (!await MoveWrittenAsync(entry, written, undo, turn).ConfigureAwait(false))
        {
            return SendBlock.NotSaved;
        }

        ShowAnswered(entry, undo, shown, firstSeq, turn);
        if (loopStopped is not null)
        {
            using (entry.Enter())
            {
                Post(entry, new ItemReplaced(loopStopped));
            }
        }

        await NotifyAsync(entry, owed).ConfigureAwait(false);

        // Feature 0016, AC-12: which kind of answer only; never the word a workflow file gave, nor the feedback.
        GateAnswered(logger, answer.Decision is GateAnswers.Accept or GateAnswers.Revise or GateAnswers.Stop ? answer.Decision : "other");
        catalog.RowChanged(entry);
        if (turn is not null)
        {
            ActiveTurn running = turn;
            _ = Task.Run(() => RunTurnAsync(entry, running, sent, stepExecutionId, runId), CancellationToken.None);
        }

        return SendBlock.None;
    }

    /// <summary>
    /// As <see cref="HeldStepWrittenAsync"/>, for a move from a workflow's question or to one: when the store refused it, a view that was
    /// opened meanwhile is shown the thread as it was again (issue #76).
    /// </summary>
    private async Task<bool> MoveWrittenAsync(ThreadEntry entry, ValueTask written, RoundsUndo undo, ActiveTurn? turn)
    {
        if (await HeldStepWrittenAsync(entry, written, undo.Apply, turn).ConfigureAwait(false))
        {
            return true;
        }

        using (entry.Enter())
        {
            Post(entry, new FailureChanged(entry.Failure));
            Post(entry, new RoundsCardChanged(RoundsCardOf(entry)));
            Post(entry, new GateCardChanged(entry.GateCard));
            Post(entry, new HeaderChanged(Header(entry)));
            Post(entry, new ComposerChanged(Composer(entry)));
        }

        return false;
    }

    /// <summary>
    /// Shows a stored answer to a workflow's question, in one batch: the rows it wrote, the cards, the header and the composer.
    /// An observer that subscribed after the seqs were given out read the rows from the store.
    /// </summary>
    private void ShowAnswered(ThreadEntry entry, RoundsUndo undo, List<ThreadItem> shown, long firstSeq, ActiveTurn? turn)
    {
        using (entry.Enter())
        {
            entry.QuestionUnsaved = false;
            List<ThreadDelta> changes = [];
            if (undo.HadFailure || entry.Failure is not null)
            {
                changes.Add(new FailureChanged(entry.Failure));
            }

            changes.Add(new RoundsCardChanged(RoundsCardOf(entry)));
            changes.Add(new GateCardChanged(entry.GateCard));
            changes.Add(new HeaderChanged(Header(entry)));
            changes.Add(new ComposerChanged(Composer(entry)));
            foreach (ThreadSubscription subscriber in entry.Subscribers)
            {
                subscriber.Post(shown.Count > 0 && subscriber.Watermark < firstSeq ? [new ItemsAppended(shown), .. changes] : changes);
            }

            if (turn is not null && !lifecycle.IsReady)
            {
                turn.Stop(StopReason.Quit);
            }
        }
    }

    /// <summary>
    /// Where a walk that stopped anywhere but at a step leaves the thread, and the writes that go with it (feature 0016): a
    /// loop that fails, one that asks, a gate that asks, or the end. Under the thread's lock.
    /// </summary>
    private (ThreadState State, ThreadStateReason Reason) RestAfterWalk(
        ThreadEntry entry, ThreadWorkflow workflow, Walk walk, string? stepExecutionId, List<WriteOp> ops, List<ThreadItem> shown)
    {
        switch (walk.Stop)
        {
            case WalkStop.Fail:
                shown.Add(FailRoundsExhausted(entry, stepExecutionId, ops));
                return (ThreadState.Failed, ThreadStateReason.None);
            case WalkStop.Ask or WalkStop.Held:
                AskRounds(entry, stepExecutionId, ops);
                return (ThreadState.NeedsYou, ThreadStateReason.RoundsExhausted);
            case WalkStop.Gate:
                EnterGate(entry, workflow, ops);
                return (ThreadState.NeedsYou, ThreadStateReason.Gate);
            default:
                return (ThreadState.Done, ThreadStateReason.None);
        }
    }

    /// <summary>
    /// The gate at the cursor begins (section 5): its <c>step_started</c> (step, path, round, number; no agent or model) and
    /// its <c>request { kind: gate, step }</c>, and its card. The caller sets the state, and once the store holds the request
    /// clears <see cref="ThreadEntry.QuestionUnsaved"/>. Under the thread's lock.
    /// </summary>
    private void EnterGate(ThreadEntry entry, ThreadWorkflow workflow, List<WriteOp> ops)
    {
        GateBlock gate = workflow.Gate ?? throw new InvalidOperationException("No gate is at the cursor.");
        WorkflowPlace place = workflow.Place;
        string execution = Guid.CreateVersion7(time.GetUtcNow()).ToString("N");
        string run = Guid.CreateVersion7(time.GetUtcNow()).ToString("N");
        StepStartedPayload started = new(
            Agent: string.Empty, Model: string.Empty, run, Step: gate.StepId, Path: [.. workflow.Frames.Select(frame => frame.Index)], Round: place.Round, Number: place.Number,
            Frames: ThreadWorkflow.Stored(workflow.Frames));
        ops.Add(new AppendEvent(NewEvent(entry, EventKinds.StepStarted, JsonSerializer.Serialize(started, EventJson.Default.StepStartedPayload), execution)));
        StoredEvent request = NewEvent(entry, EventKinds.Request, JsonSerializer.Serialize(RequestPayload.ForGate(gate.StepId), EventJson.Default.RequestPayload), execution);
        ops.Add(new AppendEvent(request));
        entry.GateExecution = execution;
        entry.QuestionUnsaved = true;
        entry.GateCard = GateCardOf(workflow, gate, request.Seq, ChecksOf(entry));
    }

    /// <summary>
    /// A thread that waited at a gate when the app stopped (section 5): its card again, from its last <c>request</c>. False when
    /// there is none, and the thread is recovered as any other thread that needed the user.
    /// </summary>
    private async Task<bool> LoadGateAsync(ThreadEntry entry, CancellationToken cancellationToken)
    {
        if (entry.Workflow is not { Gate: GateBlock gate } workflow)
        {
            return false;
        }

        IReadOnlyList<StoredEvent> asked = await store.ReadEventsAsync(entry.Id, long.MaxValue, 1, [EventKinds.Request], cancellationToken).ConfigureAwait(false);
        if (asked.Count == 0 || ReadPayload(asked[0].PayloadJson, EventJson.Default.RequestPayload) is not { Kind: WorkflowDecisions.Gate } request || request.Step != gate.StepId)
        {
            return false;
        }

        entry.GateExecution = asked[0].StepExecutionId;
        entry.GateCard = GateCardOf(workflow, gate, asked[0].Seq, ChecksOf(entry));
        return true;
    }

    /// <summary>Feature 0034, AC-9: the thread's starting check, in its own copy; feature 0051: or each project's. Under the thread's lock or before it is shared.</summary>
    private static IReadOnlyList<Projects.ProjectCommand> ChecksOf(ThreadEntry entry) => [.. entry.CommandSet.ChecksHere];

    /// <summary>The sign-off card (section 5; DQ-10): each shown field as the returned block draws it, read from the outputs now.</summary>
    /// <remarks>Its hint names the agent Request changes goes to, and the loop's round and cap (ThreadCards).</remarks>
    /// <param name="checks">For Saffron's own gate: the check it ran, or each project's, for its line and where that came from (feature 0034, AC-9; DQ-229).</param>
    private static GateCard GateCardOf(ThreadWorkflow workflow, GateBlock gate, long requestSeq, IReadOnlyList<Projects.ProjectCommand> checks)
    {
        if (gate.Own)
        {
            // Feature 0023, AC-9: the check's last lines, Carry on and Stop; feature 0034, AC-9: and where the check came from.
            bool hasRun = workflow.Outputs.TryGetValue(StartingCheck.StepId, out JsonElement ran);
            string output = hasRun ? SaffronPreamble.CheckLinesOf(ran) : string.Empty;
            JsonElement lines = JsonSerializer.SerializeToElement(SaffronPreamble.LastLines(output), EventJson.Default.String);
            return new GateCard(requestSeq, gate.StepId, [EventProjection.ShownField(RunStepOutput.OutputField, "text", lines) with { MayHoldCodes = true }], gate.Answers)
            {
                Kind = GateCardKind.CheckFailsBefore,
                CheckOrigin = checks.Select(check => check.Source).Distinct().Count() > 1 ? null : checks.Count == 0 ? ProjectCommandOrigin.Repository : Projects.ProjectCommandSets.OriginOf(checks[0].Source),
                CheckLine = checks is [var only] ? Permissions.CommandRules.ForDisplay(only.Line) : null,

                // Feature 0051, AC-22.
                CheckFailsIn = hasRun ? CheckOutput.FailedProjects(ran) : null,

                // Feature 0051, AC-28.
                CheckNote = hasRun ? StartingCheck.NoteOf(ran) : null,
            };
        }

        LoopBlock? loop = workflow.Walker.LoopAround(workflow.Frames);
        return new(
            requestSeq,
            gate.StepId,
            [.. gate.Show.Select(shown => EventProjection.ShownField(shown.ToString(), TypeOf(workflow, shown), workflow.Resolve(shown)))],
            gate.Answers,
            loop is null ? null : FeedbackAgent(loop, gate),
            workflow.Place.Round,
            loop?.MaxRounds);
    }

    /// <summary>
    /// Re-review of stream B, Minor 1: the agent of the loop's step given <c>&lt;gate&gt;.feedback</c>, which Request changes
    /// is sent to; with none given it, the loop's first agent step, where the next round begins. Null when the loop runs no agent.
    /// </summary>
    private static string? FeedbackAgent(LoopBlock loop, GateBlock gate)
    {
        List<AgentBlock> steps = [.. AgentSteps(loop.Steps)];
        AgentBlock? given = steps.FirstOrDefault(step => step.With.Any(entry => Mentions(entry.Value, gate.StepId)));
        return (given ?? steps.FirstOrDefault())?.Agent;
    }

    private static IEnumerable<AgentBlock> AgentSteps(IReadOnlyList<WorkflowBlock> blocks)
    {
        foreach (WorkflowBlock block in blocks)
        {
            switch (block)
            {
                case AgentBlock agent:
                    yield return agent;
                    break;
                case IfBlock branch:
                    foreach (AgentBlock inner in AgentSteps([.. branch.Steps, .. branch.Else]))
                    {
                        yield return inner;
                    }

                    break;
                case LoopBlock inner:
                    foreach (AgentBlock step in AgentSteps(inner.Steps))
                    {
                        yield return step;
                    }

                    break;
                default:
                    break;
            }
        }
    }

    private static bool Mentions(WithValue value, string gate) => value switch
    {
        WithReference { Reference: { Name: var name, Fields: ["feedback", ..] } } => string.Equals(name, gate, StringComparison.Ordinal),
        WithList list => list.Items.Any(item => Mentions(item, gate)),
        _ => false,
    };

    /// <summary>The declared type of the field <paramref name="reference"/> names: from its agent's <c>returns:</c>, or a gate's own.</summary>
    private static string? TypeOf(ThreadWorkflow workflow, Reference reference) =>
        workflow.Definition.AllBlocks().FirstOrDefault(block => block.Id == reference.Name) switch
        {
            AgentBlock step when workflow.Agents.TryGetValue(step.Agent, out ThreadAgent? agent) =>
                ReturnedJson.TypesOf(agent.Returns).GetValueOrDefault(string.Join('.', reference.Fields)),
            GateBlock => GateOutputTypes.GetValueOrDefault(string.Join('.', reference.Fields)),
            PublishBlock => PublishOutput.Types.GetValueOrDefault(string.Join('.', reference.Fields)),
            _ => null,
        };

    /// <summary>A gate's output: <c>{ "decision": word, "feedback": text or null }</c>. Confidential: never logged.</summary>
    private static JsonElement GateOutput(string decision, string? feedback)
    {
        using MemoryStream buffer = new();
        using (Utf8JsonWriter writer = new(buffer))
        {
            writer.WriteStartObject();
            writer.WriteString("decision", decision);
            if (feedback is null)
            {
                writer.WriteNull("feedback");
            }
            else
            {
                writer.WriteString("feedback", feedback);
            }

            writer.WriteEndObject();
        }

        using JsonDocument document = JsonDocument.Parse(buffer.ToArray());
        return document.RootElement.Clone();
    }

    /// <summary>The rounds card while the thread waits for a loop's answer (section 4; WsRounds), or null; it names its request.</summary>
    private static RoundsCard? RoundsCardOf(ThreadEntry entry) =>
        entry is { QuestionUnsaved: false, State: ThreadState.NeedsYou, Reason: ThreadStateReason.RoundsExhausted, Workflow: { AwaitsRounds: true } workflow, RoundsRequestSeq: long asked }
            ? new RoundsCard(
                asked,
                workflow.Held ? 0 : workflow.Place.Round ?? 0,
                workflow.LoopEnd == LoopEndReason.Blocked && !workflow.Held ? workflow.BlockedAgent() : workflow.ExhaustedLoopAgent())
            {
                // Feature 0028, AC-6: why the loop ended, and a blocked agent's own words, as data.
                Reason = workflow.LoopEnd ?? LoopEndReason.Rounds,
                Blocked = BlockedText(workflow),
                OutsideLoop = workflow.Held,
                RoundRan = workflow.LoopEnd == LoopEndReason.Blocked && workflow.BlockedRoundRan,
                Met = workflow.LoopEnd == LoopEndReason.Blocked && workflow.BlockedRoundMet,
                Checks = workflow.ExhaustedLoopChecks(),
                Gate = workflow.LoopEnd == LoopEndReason.Blocked ? null : workflow.ExhaustedLoopGate(),
            }
            : null;

    /// <summary>
    /// A loop whose rounds ran out asks the user (section 4; infosec L-1 of streams A and B): its <c>request { kind:
    /// rounds_exhausted }</c>, in the caller's command, which an answer must name. The caller sets the state, and once the store
    /// holds the request clears <see cref="ThreadEntry.QuestionUnsaved"/>. Under the thread's lock.
    /// </summary>
    private void AskRounds(ThreadEntry entry, string? stepExecutionId, List<WriteOp> ops)
    {
        // Feature 0028: why the loop ended and the blocked step, so the question is the same after a restart.
        ThreadWorkflow? workflow = entry.Workflow;
        RequestPayload asked = RequestPayload.ForRoundsExhausted(
            workflow?.LoopEnd is LoopEndReason ended and not LoopEndReason.Rounds ? EndedWord(ended) : null, workflow?.BlockedBy) with
        {
            Held = workflow?.Held == true ? true : null,
            RoundRan = workflow?.BlockedRoundRan == true ? true : null,
            Met = workflow?.BlockedRoundMet == true ? true : null,
        };
        StoredEvent request = NewEvent(entry, EventKinds.Request, JsonSerializer.Serialize(asked, EventJson.Default.RequestPayload), stepExecutionId);
        ops.Add(new AppendEvent(request));
        entry.QuestionUnsaved = true;
        entry.RoundsRequestSeq = request.Seq;
    }

    /// <summary>
    /// A thread whose loop asked when the app stopped (section 4): the question again, from its last <c>request</c>, as a
    /// gate's is. False when that is not a loop's, and the thread is recovered as any other thread that needed the user.
    /// </summary>
    private async Task<bool> LoadRoundsAsync(ThreadEntry entry, CancellationToken cancellationToken)
    {
        if (await LastRoundsRequestAsync(entry.Id, cancellationToken).ConfigureAwait(false) is not (long seq, RequestPayload request))
        {
            return false;
        }

        entry.RoundsRequestSeq = seq;
        if (entry.Workflow is ThreadWorkflow workflow)
        {
            TakeLoopEnd(workflow, request);
        }

        return true;
    }

    /// <summary>The thread's last <c>request</c> when it is a loop's; null otherwise.</summary>
    private async Task<(long Seq, RequestPayload Request)?> LastRoundsRequestAsync(string threadId, CancellationToken cancellationToken)
    {
        IReadOnlyList<StoredEvent> asked = await store.ReadEventsAsync(threadId, long.MaxValue, 1, [EventKinds.Request], cancellationToken).ConfigureAwait(false);
        return asked.Count > 0 && ReadPayload(asked[0].PayloadJson, EventJson.Default.RequestPayload) is { Kind: WorkflowDecisions.RoundsExhausted } request
            ? (asked[0].Seq, request)
            : null;
    }

    /// <summary>Why the loop ended, as its stored <paramref name="request"/> says.</summary>
    private static void TakeLoopEnd(ThreadWorkflow workflow, RequestPayload request)
    {
        workflow.LoopEnd = EndedOf(request.Ended) ?? LoopEndReason.Rounds;
        workflow.BlockedBy = workflow.LoopEnd == LoopEndReason.Blocked ? request.Step : null;
        workflow.BlockedRoundRan = workflow.LoopEnd == LoopEndReason.Blocked && request.RoundRan == true;
        workflow.BlockedRoundMet = workflow.BlockedRoundRan && request.Met == true;
    }

    // Feature 0016, AC-12: accept, revise, stop or other; never a gate's own word, the feedback, a step id or a value.
    [LoggerMessage(EventId = 1107, Level = LogLevel.Information, Message = "A workflow gate was answered: {Answer}")]
    private static partial void GateAnswered(ILogger logger, string answer);
}
