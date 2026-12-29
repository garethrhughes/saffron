using System.Text.Json;
using System.Threading.Channels;
using Microsoft.Extensions.Logging;
using Saffron.Contracts.Threads;
using Saffron.Core.Projects;
using Saffron.Core.Providers;
using Saffron.Core.Storage;

namespace Saffron.Core.Threads;

/// <summary>
/// Feature 0034, AC-7 (ADR 0074 point 7): trust on first use. When a thread's copy holds commands from the project's
/// <c>.saffron/commands.yml</c> or an agent that the user has not accepted, the thread asks once, before its first step (and
/// before the starting check). It waits <c>needs_you</c> (<c>gate</c>) with Saffron's own card, of kind
/// <see cref="GateCardKind.ProjectCommands"/>, answered through <see cref="AnswerGateAsync"/>. Accept stores the content's
/// hash for the project and marks the copy accepted; Not now goes on with it not accepted. Either answer begins the step
/// at the cursor (an agent thread's first turn). Acceptance decides only what is listed and offered Allow for this thread,
/// never whether a command runs; the card does not read the permission rules.
/// </summary>
internal sealed partial class ThreadEngine
{
    /// <summary>The card's id, in place of a gate's step id.</summary>
    private const string CommandsCardStep = "project-commands";

    /// <summary>
    /// Whether a thread starting with <paramref name="set"/> asks first: it has something to ask (<see cref="ProjectCommandSet.ToAsk"/>),
    /// and it is an agent thread (every command it holds is listed to it) or its workflow runs a project command.
    /// </summary>
    private static bool AsksToAccept(ProjectCommandSet set, Definitions.LoadedWorkflow? workflow) =>
        set.ToAsk() is not null && (workflow is null || workflow.Workflow.ProjectCommands().Count > 0);

    /// <summary>
    /// Stream C's entry point, and the start's: the thread's copy becomes <paramref name="set"/>, in memory and in the caller's
    /// command, for a step of Saffron's own that names the project's commands mid-thread (feature 0034, AC-8). Under the
    /// thread's lock.
    /// </summary>
    private static void ReplaceCommandCopy(ThreadEntry entry, ProjectCommandSet set, List<WriteOp> ops)
    {
        entry.CommandSet = set;
        ops.Add(new ReplaceThreadProjectCommands(entry.Id, set.All));
    }

    /// <summary>
    /// Asks the user to accept the copy's commands, when it has something to ask (<see cref="ProjectCommandSet.ToAsk"/>): the
    /// card's <c>request</c>, naming the content asked about and every line it covers, in the caller's command, and the card.
    /// Under the thread's lock. Returns false, writing nothing, when there is nothing to ask: no command to accept, or a copy
    /// that does not hold what a hash would cover (a copy read back from the store holds no agent set), which is the safe way
    /// round, as nothing is then accepted.
    /// </summary>
    /// <remarks>
    /// For stream C (mid-thread): call it in the command that ends the step before the one to hold, with the workflow's cursor
    /// already on that next step and its <c>step_started</c> not written; rest the thread at <see cref="ThreadState.NeedsYou"/>
    /// with <see cref="ThreadStateReason.Gate"/> in the same command, and show the card only once the store holds it (as
    /// <c>FinishAsync</c> does for a gate: <c>QuestionUnsaved</c>, then <c>GateCardChanged</c> and <c>NotifyAsync</c>).
    /// Either answer then begins the step at the cursor, as a gate's Approve begins the step after it.
    /// </remarks>
    /// <param name="askFile">False for a step mid-thread, which asks only about the agent set it named (see <see cref="ProjectCommandSet.ToAsk"/>).</param>
    private bool AskToAcceptCommands(ThreadEntry entry, string? stepExecutionId, List<WriteOp> ops, bool askFile = true)
    {
        if (entry.CommandSet.ToAsk(askFile) is not CommandsAsked asked)
        {
            return false;
        }

        RequestPayload payload = RequestPayload.ForProjectCommands(asked);
        StoredEvent request = NewEvent(entry, EventKinds.Request, JsonSerializer.Serialize(payload, EventJson.Default.RequestPayload), stepExecutionId);
        ops.Add(new AppendEvent(request));
        entry.CommandsAsked = asked;
        entry.GateCard = CommandsCardOf(asked, request.Seq);
        CommandsAskedLog(logger, asked.Lines.Count, asked.FileSha256 is not null, asked.AgentSha256 is not null);
        return true;
    }

    /// <summary>
    /// The card: every line the asked hashes cover, its name and line drawn safe, where it came from, and the source used in
    /// its place when another overrides it (DQ-237).
    /// </summary>
    private static GateCard CommandsCardOf(CommandsAsked asked, long requestSeq) =>
        new(requestSeq, CommandsCardStep, [], [GateAnswers.Accept, GateAnswers.NotNow])
        {
            Kind = GateCardKind.ProjectCommands,
            Commands = [.. asked.Lines.Select(line =>
            {
                string shown = Permissions.CommandRules.ForDisplay(line.Line);
                return new CommandToAccept(Text.HiddenCharacters.Replace(line.Name), shown, ProjectCommandSets.OriginOf(line.Source))
                {
                    MayHoldCodes = shown != line.Line,
                    ShadowedBy = line.ShadowedBy is ProjectCommandSource by ? ProjectCommandSets.OriginOf(by) : null,
                };
            })],
        };

    /// <summary>
    /// A new thread held by the card (AC-7): the user's message, the change to <c>needs_you</c>, the walk to the first step, and
    /// the card's request, in the thread's own command; nothing is sent and no step begins. Before the thread is shared.
    /// </summary>
    private void HoldForCommands(ThreadEntry entry, string text, ThreadWorkflow? workflow, List<WriteOp> ops)
    {
        HoldAtStart(entry, text, workflow, ops);
        AskToAcceptCommands(entry, stepExecutionId: null, ops);
    }

    /// <summary>
    /// What the store is given for a new thread that begins no step yet, for this card or for a slot (feature 0037): the user's
    /// message, the change from draft to the state the entry has, and the walk to the first step.
    /// </summary>
    private void HoldAtStart(ThreadEntry entry, string text, ThreadWorkflow? workflow, List<WriteOp> ops)
    {
        ops.Add(new AppendEvent(NewEvent(entry, EventKinds.Message, JsonSerializer.Serialize(new MessagePayload(MessageRoles.User, text), EventJson.Default.MessagePayload), stepExecutionId: null)));
        ops.Add(new AppendEvent(NewEvent(entry, EventKinds.StateChanged, StateChanged(ThreadState.Draft, entry.State, entry.Reason), stepExecutionId: null)));
        if (workflow?.Start is Workflows.Walk walk)
        {
            AppendWalk(entry, walk, stepExecutionId: null, ops);
        }
    }

    /// <summary>Whether the step at the cursor is one Saffron runs itself, for a thread whose step has not begun.</summary>
    private static bool AtOwnStep(ThreadEntry entry) => entry.Workflow is { Current: Workflows.RunBlock or Workflows.ReportBlock };

    /// <param name="Sent">What the step is sent: an agent thread's own message, a workflow step's composed one, nothing for a step Saffron runs.</param>
    /// <param name="Header">The step's row, for a workflow's agent step.</param>
    private sealed record HeldStep(ActiveTurn Turn, string Sent, string StepExecutionId, RunId RunId, StepHeaderItem? Header);

    /// <summary>
    /// Begins the step at the cursor of a thread held before its first step, or an agent thread's first turn, in the caller's command:
    /// the change to working and <c>step_started</c>. Under the thread's lock; <see cref="CommandsUndo"/> puts memory back.
    /// </summary>
    /// <param name="typed">For an agent thread, the message it was started with, which the start stored.</param>
    private HeldStep BeginHeldStep(ThreadEntry entry, RuntimeApproval? approval, string? typed, List<WriteOp> ops)
    {
        ActiveTurn turn = new(new CancellationTokenSource()) { Approval = approval };
        entry.Turn = turn;
        ThreadState from = entry.State;
        entry.State = ThreadState.Working;
        entry.Reason = ThreadStateReason.None;
        PrepareStep(entry, begins: true, ops);
        ThreadWorkflow? workflow = entry.Workflow;
        string sent = workflow is null ? typed! : workflow.Running is null ? string.Empty : workflow.Compose();
        int? given = workflow?.Running is null ? null : sent.Length;
        (string stepExecutionId, RunId runId, _) = BeginTurn(entry, text: null, from, ops, given: given);
        ops.Add(new UpdateThreadState(entry.Id, ThreadState.Working, ThreadStateReason.None, time.GetUtcNow()));
        return new HeldStep(turn, sent, stepExecutionId, runId, given is null ? null : workflow!.Header);
    }

    /// <summary>
    /// Waits for the command of a held thread's change, or of an answer to a workflow's question. False when it was not written, whatever
    /// was thrown (infosec over feature 0037, L-3; issue #56): memory is put back, and the turn, if one was made, is over.
    /// </summary>
    private async Task<bool> HeldStepWrittenAsync(ThreadEntry entry, ValueTask written, Action undo, ActiveTurn? turn)
    {
        try
        {
            await written.ConfigureAwait(false);
            return true;
        }
#pragma warning disable CA1031 // Nothing awaits what comes next but the thread itself: an exception let through would leave it working, with a slot and no turn.
        catch (Exception failure)
#pragma warning restore CA1031
        {
            PutBackHeldStep(entry, undo, turn, failure);
            return false;
        }
    }

    /// <summary>A held thread's change, or an answer, that was not written: memory as it was, and the turn, if one was made, over.</summary>
    private void PutBackHeldStep(ThreadEntry entry, Action undo, ActiveTurn? turn, Exception failure)
    {
        LogNotWritten(failure);
        using (entry.Enter())
        {
            undo();
            PrepareStep(entry, begins: false, ops: null);
        }

        turn?.MarkDone();
        turn?.Dispose();
    }

    /// <summary>Why a thread's change was not written: the store's code, or the type alone of an exception nobody expected.</summary>
    private void LogNotWritten(Exception failure)
    {
        if (failure is StoreWriteException or InvalidOperationException or ChannelClosedException)
        {
            StoreWriteFailed(logger, (failure as StoreWriteException)?.ResultCode ?? 0);
        }
        else
        {
            HeldStepThrew(logger, failure.GetType().Name);
        }
    }

    /// <summary>Shows a held thread's change, once the store holds it; a turn that began as the app closed is paused like any other.</summary>
    /// <param name="shown">The rows the change added.</param>
    /// <param name="turn">The turn it began; null when the thread failed instead.</param>
    private void ShowHeldStep(ThreadEntry entry, List<ThreadItem> shown, long firstSeq, ActiveTurn? turn)
    {
        using (entry.Enter())
        {
            List<ThreadDelta> changes = [turn is null ? new FailureChanged(entry.Failure) : new GateCardChanged(null), new HeaderChanged(Header(entry)), new ComposerChanged(Composer(entry))];
            foreach (ThreadSubscription subscriber in entry.Subscribers)
            {
                // An observer that subscribed after the seqs were given out read the rows from the store.
                subscriber.Post(shown.Count > 0 && subscriber.Watermark < firstSeq ? [new ItemsAppended(shown), .. changes] : changes);
            }

            if (!lifecycle.IsReady)
            {
                turn?.Stop(StopReason.Quit);
            }
        }
    }

    private void RunHeldStep(ThreadEntry entry, HeldStep begun) =>
        _ = Task.Run(() => RunTurnAsync(entry, begun.Turn, begun.Sent, begun.StepExecutionId, begun.RunId), CancellationToken.None);

    /// <summary>
    /// A thread that waited on the card when the app stopped: the same card again, from its last <c>request</c>, which holds
    /// every line it showed. False when that request is not the card's, or cannot be read, and the thread is recovered as any
    /// other that needed the user.
    /// </summary>
    private async Task<bool> LoadCommandsQuestionAsync(ThreadEntry entry, CancellationToken cancellationToken)
    {
        IReadOnlyList<StoredEvent> asked = await store.ReadEventsAsync(entry.Id, long.MaxValue, 1, [EventKinds.Request], cancellationToken).ConfigureAwait(false);
        if (asked.Count == 0 || ReadPayload(asked[0].PayloadJson, EventJson.Default.RequestPayload)?.AskedCommands() is not CommandsAsked question)
        {
            return false;
        }

        entry.CommandsAsked = question;
        entry.GateCard = CommandsCardOf(question, asked[0].Seq);
        return true;
    }

    /// <summary>
    /// The card's answer: Accept or Not now, shown, logged and acted on only once the store holds it, with the step at the
    /// cursor begun in the same command. A command the store refuses puts memory back and returns <see cref="SendBlock.NotSaved"/>.
    /// </summary>
    private async Task<SendBlock> AnswerCommandsAsync(ThreadEntry entry, long requestSeq, string decision, CancellationToken cancellationToken)
    {
        bool accepts = decision == GateAnswers.Accept;
        if (!accepts && decision != GateAnswers.NotNow)
        {
            return SendBlock.ThreadBusy;
        }

        bool agentThread;
        bool ownStep;
        lock (entry.Gate)
        {
            agentThread = entry.Workflow is null;
            ownStep = AtOwnStep(entry);
        }

        // Review round 2, Minor 6: as ContinueAsync does, a run or report step at the cursor never uses the provider, so only
        // an agent's step checks it; the folder is checked either way, under the lock below.
        (RuntimeApproval? approval, SendBlock block) = ownStep ? (null, SendBlock.None) : await TurnBlockAsync(entry, cancellationToken).ConfigureAwait(false);

        // An agent thread's first turn is sent the message it was started with, which the start stored.
        string? typed = agentThread ? (await LastTypedMessageAsync(entry.Id, cancellationToken).ConfigureAwait(false))?.Said.ToSend() : null;
        HeldStep begun;
        ValueTask written;
        long firstSeq;
        OwedNotification owed;
        CommandsUndo undo;
        int count;
        bool refused;
        using (entry.Enter())
        {
            if (entry.Deleted || entry.Turn is not null || PushRunning(entry)
                || entry is not { QuestionUnsaved: false, State: ThreadState.NeedsYou, Reason: ThreadStateReason.Gate, GateCard: { Kind: GateCardKind.ProjectCommands } card }
                || card.RequestSeq != requestSeq || entry.CommandsAsked is not CommandsAsked asked || (agentThread && typed is null))
            {
                return SendBlock.ThreadBusy;
            }

            if (ownStep)
            {
                block = WorkspaceBlock(entry);
            }

            if (block != SendBlock.None)
            {
                return block;
            }

            undo = new CommandsUndo(entry);
            try
            {
                firstSeq = entry.NextSeq;
                count = card.Commands.Count;
                // Infosec over feature 0034, I-3: an Accept whose hashes or lines are not those of the copy accepts nothing; it
                // takes effect as Not now, and is written and logged as Not now (review of stream E, item 2).
                refused = accepts && !asked.MatchesItsLines(entry.CommandSet);
                accepts &= !refused;
                List<WriteOp> ops = [];
                DecisionPayload answered = new(
                    CallId: null, requestSeq, accepts ? GateAnswers.Accept : GateAnswers.NotNow, Permissions.PermissionBy.User, Rule: null, Scope: null, NoteChars: 0, Note: null,
                    WorkflowDecisions.ProjectCommands);
                ops.Add(new AppendEvent(NewEvent(entry, EventKinds.Decision, JsonSerializer.Serialize(answered, EventJson.Default.DecisionPayload), stepExecutionId: null)));
                if (accepts && entry.ProjectId is string projectId)
                {
                    // ADR 0074 point 7: the content's hash for the project, and this thread's copy marked accepted.
                    if (asked.FileSha256 is string file)
                    {
                        ops.Add(new AcceptProjectCommandsFile(projectId, file));
                    }

                    if (asked.AgentSha256 is string agents)
                    {
                        ops.Add(new AcceptAgentProjectCommands(projectId, agents));
                    }

                    ReplaceCommandCopy(entry, entry.CommandSet.Accepted(asked), ops);
                }

                entry.GateCard = null;
                entry.CommandsAsked = null;
                begun = BeginHeldStep(entry, approval, typed, ops);
                owed = OweNotification(entry);
                written = Queue(new WriteCommand(ops, Flush: true));
            }
#pragma warning disable CA1031 // As in HeldStepWrittenAsync: whatever was thrown, the thread waits as it did (issue #56). Under the lock, so no other answer comes between.
            catch (Exception failure)
#pragma warning restore CA1031
            {
                PutBackHeldStep(entry, undo.Apply, entry.Turn, failure);
                return SendBlock.NotSaved;
            }
        }

        if (!await HeldStepWrittenAsync(entry, written, undo.Apply, begun.Turn).ConfigureAwait(false))
        {
            return SendBlock.NotSaved;
        }

        ShowHeldStep(entry, begun.Header is StepHeaderItem header ? [header] : [], firstSeq, begun.Turn);
        await NotifyAsync(entry, owed).ConfigureAwait(false);
        if (refused)
        {
            CommandsAcceptRefused(logger);
        }

        CommandsAnswered(logger, accepts ? GateAnswers.Accept : GateAnswers.NotNow, count);
        catalog.RowChanged(entry);
        RunHeldStep(entry, begun);
        return SendBlock.None;
    }

    /// <summary>What an answer to the card, or a queued thread's begin, changes, as it was before, to put back when the store refuses it.</summary>
    private sealed class CommandsUndo(ThreadEntry entry)
    {
        private readonly WorkflowMemory? _memory = entry.Workflow is ThreadWorkflow workflow ? new WorkflowMemory(workflow) : null;
        private readonly ThreadState _state = entry.State;
        private readonly ThreadStateReason _reason = entry.Reason;
        private readonly bool _stoppedByUser = entry.StoppedByUser;
        private readonly GateCard? _gate = entry.GateCard;
        private readonly CommandsAsked? _asked = entry.CommandsAsked;
        private readonly ProjectCommandSet _set = entry.CommandSet;
        private readonly string? _notification = entry.Notification;
        private readonly UserWait? _wait = entry.Wait;
        private readonly FailureCard? _failure = entry.Failure;

        public void Apply()
        {
            _memory?.Restore();
            entry.State = _state;
            entry.Reason = _reason;
            entry.StoppedByUser = _stoppedByUser;
            entry.GateCard = _gate;
            entry.CommandsAsked = _asked;
            entry.CommandSet = _set;
            entry.Notification = _notification;
            TakeUpWait(entry, _wait);
            entry.Failure = _failure;
            entry.Turn = null;
        }
    }

    [LoggerMessage(EventId = 1299, Level = LogLevel.Error, Message = "A thread's change was not written: {ExceptionType}")]
    private static partial void HeldStepThrew(ILogger logger, string exceptionType);

    // Feature 0034, AC-12: counts only; never a name, a line or a hash.
    [LoggerMessage(EventId = 1137, Level = LogLevel.Information, Message = "A thread asks to accept its project's commands: {Count} (file: {File}, agent: {Agent})")]
    private static partial void CommandsAskedLog(ILogger logger, int count, bool file, bool agent);

    // Infosec over feature 0034, I-3: by its event id only; never a name, a line or a hash.
    [LoggerMessage(EventId = 1139, Level = LogLevel.Warning, Message = "An Accept of the project's commands accepted nothing: its hashes are not those of the lines shown")]
    private static partial void CommandsAcceptRefused(ILogger logger);

    [LoggerMessage(EventId = 1138, Level = LogLevel.Information, Message = "The project's commands were answered: {Answer} ({Count})")]
    private static partial void CommandsAnswered(ILogger logger, string answer, int count);
}
