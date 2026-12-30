using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Saffron.Contracts.Threads;
using Saffron.Core.Commands;
using Saffron.Core.Definitions;
using Saffron.Core.Git;
using Saffron.Core.Providers;
using Saffron.Core.Storage;
using Saffron.Core.Workflows;

namespace Saffron.Core.Threads;

/// <summary>
/// The steps Saffron runs itself, with no provider (feature 0016, sections 6 to 8; ADR 0058, points 5, 7 and 8): a
/// <c>run</c> step's command, asked for and run as an agent's command is; a <c>report</c>, written in Saffron's store;
/// and <c>thread.diff</c>, given to an agent step as its turn begins. Nothing of a command, its output, a diff or a report is
/// logged: only kinds, counts and codes.
/// </summary>
internal sealed partial class ThreadEngine
{
    /// <summary>Core's command tool, as an agent's command call names it (feature 0006, section 3.3): a run step is asked for under the same name.</summary>
    private const string CommandTool = "Bash";

    /// <summary>The error event's code when a run step's command is denied (feature 0016, section 6).</summary>
    private const string RunDeniedCode = "run_denied";

    /// <summary>The error event's code when a report could not be written (feature 0016, section 8).</summary>
    private const string ReportRefusedCode = "report_refused";

    /// <summary>The log code when no snapshot of the step's start can be diffed against (its snapshot failed, or the baseline did).</summary>
    private const string StartSnapshotMissing = "start_snapshot_missing";

    /// <summary>What a diff that could not be read is given as, in place of the diff: never "(none)", which says nothing changed.</summary>
    private const string DiffUnreadable = "(The diff could not be read.)";

    /// <summary>The most files whose patch is read for <c>thread.diff</c> (review of stream C): every read holds the thread's snapshot gate.</summary>
    private const int MostDiffFiles = 100;

    /// <summary>Room kept at the end of <c>thread.diff</c> for its cut note and its "more files" line, so the step's message never cuts them off.</summary>
    private const int DiffTrailerRoom = 256;

    /// <summary>What a turn's own before-turn snapshot came to, for <c>thread.diff</c> (feature 0016, section 7).</summary>
    private readonly record struct StepStart(string StepExecutionId, SnapshotResult Snapshot);

    /// <summary>
    /// Owner, 2026-12-08 (DQ-183): at a failed or stopped run or report step a message is refused (no agent would read it), and
    /// the composer says so: RetryOwnStep when failed, RunOwnStepAgain when stopped; None anywhere else. Under the thread's lock.
    /// </summary>
    private static SendBlock OwnStepBlock(ThreadEntry entry) => entry.Workflow is { Current: RunBlock or ReportBlock or PublishBlock, Running: null }
        ? entry.State switch
        {
            ThreadState.Failed => SendBlock.RetryOwnStep,
            ThreadState.Stopped => SendBlock.RunOwnStepAgain,
            _ => SendBlock.None,
        }
        : SendBlock.None;

    /// <summary>A report's outcome for a step passed over (feature 0016, section 8).</summary>
    private const string SkippedOutcome = "skipped";

    /// <summary>A report step's returned field, and its type.</summary>
    private const string ReportPathField = "path";

    /// <summary>The types of what the step at the cursor returned, for its <c>step_finished</c>: an agent's declaration, or a run or report step's fixed fields.</summary>
    private static Dictionary<string, string> ReturnedTypes(ThreadEntry entry) => entry.Workflow?.Current switch
    {
        RunBlock { Baseline: not null } => new Dictionary<string, string>(RunStepOutput.BaselineTypes, StringComparer.Ordinal),
        RunBlock => new Dictionary<string, string>(RunStepOutput.Types, StringComparer.Ordinal),
        ReportBlock => new Dictionary<string, string>(StringComparer.Ordinal) { [ReportPathField] = "path" },
        PublishBlock => new Dictionary<string, string>(PublishOutput.Types, StringComparer.Ordinal),
        _ => ReturnedJson.TypesOf(entry.Agent!.Returns),
    };

    private Task<TurnEnd> RunOwnStepAsync(ThreadEntry entry, ActiveTurn turn, WorkflowBlock step, TurnFolder folder, StepStart start) => step switch
    {
        RunBlock run => RunCommandStepAsync(entry, turn, run, folder, start),
        ReportBlock report => WriteReportStepAsync(entry, turn, report, folder, start.StepExecutionId),
        PublishBlock => RunPublishStepAsync(entry, turn),
        _ => throw new InvalidOperationException("Only a run, report or publish step is run by Saffron."),
    };

    /// <summary>
    /// A <c>run</c> step (section 6): the command from the step, or the project's from the thread's copy, checked and asked
    /// for as an agent's command is (the sandbox, the fixed rules, the git guard, the thread's rules, the user); run in the
    /// working folder with the longest time a command may have. A non-zero exit or a timeout is an outcome. A Stop or Pause
    /// cancels the turn, which kills the command.
    /// </summary>
    private async Task<TurnEnd> RunCommandStepAsync(ThreadEntry entry, ActiveTurn turn, RunBlock run, TurnFolder folder, StepStart start)
    {
        string stepExecutionId = start.StepExecutionId;
        string command;
        RunStepAsk asked;
        Projects.ProjectCommandSet set;
        IReadOnlyList<PartToCheck>? parts;
        lock (entry.Gate)
        {
            set = entry.CommandSet;
            parts = run.ProjectCommand == StartingCheck.Command ? PartsToCheck(set) : null;
        }

        if (parts is not null)
        {
            return await CheckPartsAsync(entry, turn, run, folder, start, set, parts).ConfigureAwait(false);
        }

        // Feature 0051, AC-11 and AC-20: the project's own line, or its only part's. What it doesn't cover is said when there is anything to say.
        bool isCheck = run.ProjectCommand == StartingCheck.Command && CheckCoverage.CountOf(set) > 0;
        Projects.ProjectLook? look = isCheck && set.OwnCheck is null ? await LookForProjectsAsync(folder.WorkingDirectory, set, turn.Token).ConfigureAwait(false) : null;
        lock (entry.Gate)
        {
            // Infosec I-2 (review of streams A and B): a project's command is read only from the copy the thread took at its start.
            ThreadWorkflow workflow = entry.Workflow!;
            command = run.ProjectCommand is string name ? workflow.Commands[name] : run.Command;
            // Infosec L-1 and L-2 (final review): the card names the workflow cleaned of hidden characters, as other shown
            // names are, and where the command came from.
            // Feature 0034, AC-9: and, for the project's command, which source it came from.
            asked = AskOf(
                workflow, run.ProjectCommand,
                run.ProjectCommand is string sourced && entry.CommandSet.Find(sourced) is Projects.ProjectCommand copied ? Projects.ProjectCommandSets.OriginOf(copied.Source) : ProjectCommandOrigin.Repository);
        }

        (SandboxPolicy? policy, SandboxCheck check) = await StepPolicyAsync(entry, turn, folder).ConfigureAwait(false);
        string? unavailable = check.Reason;

        // The command is the request's own: the card shows it cleaned of hidden characters, and an always-allow rule matches
        // the command as it runs, never a project command's name (infosec I-2).
        string callId = NewRunCallId();
        if (unavailable is not null)
        {
            SayInRow(entry, callId, RowWords.Of(unavailable, check.Detail));
        }

        PermissionRequest request = new(
            callId, CommandTool, ToolEffect.Runs, TargetOf(command), CommandInput(command), ToolVerdict.Allowed, command, Reason: null, PermissionFlags.None);
        PermissionDecision decision = await DecideAsync(
            entry, turn, [CommandTool], stepExecutionId, request, turn.Token, check.Message, asked,
            FoldersOf(policy, remembered: null)).ConfigureAwait(false);
        if (decision is PermissionDenied denied)
        {
            return await DeniedStepAsync(entry, turn, stepExecutionId, callId, denied, unavailable).ConfigureAwait(false);
        }

        OutputTail tail = new(OutputTail.RunStepCharacters);
        long started = time.GetTimestamp();
        CommandResult result;
        RunningCommand running = BeginCommand(entry, turn, callId);
        using (LiveOutput live = LiveOutputFor(entry, callId, running))
        {
            result = await commands.RunWatchedAsync(
                policy!, command, policy!.WorkingDirectory, RunStepTimeout,
                new CommandWatch(
                    running.Output,
                    chunk =>
                    {
                        tail.Append(chunk);
                        live.Append(chunk);
                    },
                    folder => CommandBegan(entry, callId, running, folder)),
                turn.Token).ConfigureAwait(false);
        }
        TimeSpan took = time.GetElapsedTime(started);
        if (result.SandboxFailure is string reason)
        {
            return await SandboxFailedAsync(entry, stepExecutionId, callId, result, reason).ConfigureAwait(false);
        }

        KeepResult(entry, turn, callId, result);
        result = await WithToolNoteAsync(policy!, command, running.Folder, result, turn.Token).ConfigureAwait(false);

        // Stopped meanwhile: the step ends as a stopped one does, and its call is closed with the result that was kept.
        turn.Token.ThrowIfCancellationRequested();
        if (result.StatusUnknown)
        {
            return await EndUnknownAsync(entry, stepExecutionId, callId, result).ConfigureAwait(false);
        }

        if (look is not null)
        {
            look = Later(look, await LookForProjectsAsync(folder.WorkingDirectory, set, turn.Token).ConfigureAwait(false));
        }

        // Feature 0051, AC-18: of a project of one part, the changed files only say which member of its workspace may not be covered.
        CheckRound? round = look is { NotKnown.Count: > 0 } ? new CheckRound([], string.Empty, await ThreadChangesAsync(entry, start, [Projects.ProjectPart.Top], turn.Token).ConfigureAwait(false)) : null;
        CheckPart[] ran = [new CheckPart(Projects.ProjectPart.Top, string.Empty, result.TimedOut ? CheckPartEnd.TimedOut : CheckPartEnd.Exited, result.ExitCode)];
        CheckCoverage? told = isCheck ? CheckCoverage.Of(set, ran, look, forAgents: true, round) : null;
        result = result with { Covered = isCheck ? CoveredOf(CheckCoverage.Of(set, ran, look, round: round)) : null };
        lock (entry.Gate)
        {
            // Recorded as it ran, whole, as an agent's command is (feature 0006, section 3.4).
            entry.CommandResults[callId] = result;
        }

        await CloseToolCallAsync(entry, stepExecutionId, new ToolResult(callId, result.IsError ? ToolOutcome.Failed : ToolOutcome.Succeeded, result.ForModel, OmittedBlocks: 0, result.ExitCode))
            .ConfigureAwait(false);
        // Feature 0028, round 2: a cut tail's first line may be a part of one, and its failures are not all known.
        string output = tail.WholeLines();
        RunStepEnded(logger, result.TimedOut ? "timed_out" : "exited", result.ExitCode ?? -1, output.Length);
        // A timeout says the limit it ran into, not the moment the kill was seen.
        string summary = string.Join(' ', [RunStepOutput.Summary(result.ExitCode, result.TimedOut ? RunStepTimeout : took), .. told?.Sentences ?? []]);
        JsonElement returned = RunStepOutput.Of(result.ExitCode, summary, output, tail.WasCut, result.Note);

        // Stopped while its result was written: a stopped step doesn't go on to what comes after it, a gate included.
        turn.Token.ThrowIfCancellationRequested();
        return new Completed(Returned: AgainstBaseline(entry, run, returned, tail.WasCut));
    }

    /// <summary>Feature 0028, AC-3: judged against the baseline step's latest output; one passed over, or not run, is unknown.</summary>
    private static JsonElement AgainstBaseline(ThreadEntry entry, RunBlock run, JsonElement returned, bool wasCut)
    {
        if (run.Baseline is not string baseline)
        {
            return returned;
        }

        JsonElement? before;
        lock (entry.Gate)
        {
            before = entry.Workflow is ThreadWorkflow workflow && !workflow.IsSkipped(baseline) && workflow.Outputs.TryGetValue(baseline, out JsonElement kept) ? kept : null;
        }

        return RunStepOutput.WithBaseline(returned, before, wasCut);
    }

    private string NewRunCallId() => "run-" + Guid.CreateVersion7(time.GetUtcNow()).ToString("N");

    /// <summary>The sandbox's policy for a run step, and whether commands can run under it.</summary>
    private async Task<(SandboxPolicy? Policy, SandboxCheck Check)> StepPolicyAsync(ThreadEntry entry, ActiveTurn turn, TurnFolder folder)
    {
        SandboxPolicy? policy = CommandPolicyFor(entry, folder.WorkingDirectory, folder.Kind, folder.WriteProtected, folder.GitDirectory, folder.GitWorkTree, folder.CommonDirectory, folder.ReferencesElsewhere);
        turn.CommandPolicy = policy;
        SandboxCheck check = policy is null
            ? new SandboxCheck(string.IsNullOrEmpty(homeDirectory) ? SandboxReasons.HomeUnknown : SandboxReasons.StartFailed)
            : await SelfTestFor(policy).WaitAsync(turn.Token).ConfigureAwait(false);
        if (check.Reason is not null)
        {
            notices.SandboxRefused(check.Reason);
        }

        return (policy, check);
    }

    /// <param name="unavailable">Why commands can't run, when that is what denied it.</param>
    private async Task<TurnEnd> DeniedStepAsync(ThreadEntry entry, ActiveTurn turn, string stepExecutionId, string callId, PermissionDenied denied, string? unavailable)
    {
        // A stop while it was asked for stops the step; the call is closed interrupted with the turn's end.
        turn.Token.ThrowIfCancellationRequested();
        await CloseToolCallAsync(entry, stepExecutionId, new ToolResult(callId, ToolOutcome.Denied, denied.Message, OmittedBlocks: 0)).ConfigureAwait(false);
        RunStepEnded(logger, unavailable is null ? "denied" : "unavailable", exitCode: -1, outputChars: 0);
        return unavailable is null
            ? new Failed(RunErrorKind.RunDenied, Retryable: true, RetryAfter: null, RunDeniedCode)
            : new Failed(RunErrorKind.RunFailed, Retryable: true, RetryAfter: null, unavailable);
    }

    private async Task<TurnEnd> SandboxFailedAsync(ThreadEntry entry, string stepExecutionId, string callId, CommandResult result, string reason)
    {
        notices.SandboxRefused(reason);
        SayInRow(entry, callId, RowWords.Of(reason, result.Detail));
        await CloseToolCallAsync(entry, stepExecutionId, new ToolResult(callId, ToolOutcome.Failed, SandboxMessages.For(reason), OmittedBlocks: 0)).ConfigureAwait(false);
        RunStepEnded(logger, "not_started", exitCode: -1, outputChars: 0);
        return new Failed(RunErrorKind.RunFailed, Retryable: true, RetryAfter: null, reason);
    }

    /// <summary>ADR 0079: the step returns nothing, so no condition, baseline or label can read how it ended as anything.</summary>
    private async Task<TurnEnd> EndUnknownAsync(ThreadEntry entry, string stepExecutionId, string callId, CommandResult result)
    {
        lock (entry.Gate)
        {
            entry.CommandResults[callId] = result;
        }

        SayInRow(entry, callId, EndUnknown);
        await CloseToolCallAsync(entry, stepExecutionId, new ToolResult(callId, ToolOutcome.Failed, result.ForModel, OmittedBlocks: 0, result.ExitCode)).ConfigureAwait(false);
        int length = (int)Math.Min(result.TotalCharacters, int.MaxValue);
        RunStepEnded(logger, "status_unknown", exitCode: -1, length);
        return new Failed(RunErrorKind.RunStatusUnknown, Retryable: true, RetryAfter: null, CommandRunner.StatusUnknownCode);
    }

    /// <summary>What the event of the command keeps for its row: the command, all its lines, at most 200 characters. The row shows it on one line.</summary>
    private static string TargetOf(string command)
    {
        const int MostTarget = 200;
        return command.Length <= MostTarget ? command : command[..MostTarget];
    }

    private static string CommandInput(string command)
    {
        using MemoryStream buffer = new();
        using (Utf8JsonWriter writer = new(buffer))
        {
            writer.WriteStartObject();
            writer.WriteString(CommandRuns.CommandField, command);
            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(buffer.ToArray());
    }

    /// <summary>
    /// A <c>report</c> step (section 8): every step execution so far, in order, written as Markdown to
    /// <c>&lt;data&gt;/reports/&lt;thread&gt;/&lt;date&gt;-&lt;id&gt;.md</c>, Saffron's own store (ADR 0063, point 10): never the
    /// working folder, so a report written after the review leaves the reviewed tree as it was. A name taken gets <c>-2</c>, <c>-3</c>.
    /// </summary>
    private async Task<TurnEnd> WriteReportStepAsync(ThreadEntry entry, ActiveTurn turn, ReportBlock report, TurnFolder folder, string stepExecutionId)
    {
        IReadOnlyList<ReportExecution> executions = await ReportExecutionsAsync(entry, stepExecutionId, turn.Token).ConfigureAwait(false);
        WorkflowDefinition definition;
        lock (entry.Gate)
        {
            definition = entry.Workflow!.Definition;
        }

        // Infosec's final review of 4c, M-1: the headline Stages' Done row names, from the same events.
        string? headline = report.Headline is null ? null
            : StagesProjection.Headline(await ReadAllEventsAsync(entry.Id, StagesProjection.Kinds, long.MaxValue, turn.Token).ConfigureAwait(false), definition);
        DateOnly today = DateOnly.FromDateTime(time.GetLocalNow().DateTime);
        byte[] content = Encoding.UTF8.GetBytes(WorkflowReport.Compose(definition.Name, today, executions, headline));
        string fileName = WorkflowReport.FileName(today, entry.Id);
        string? written = await ReportFile.WriteToStoreAsync(paths.ReportDirectory(entry.Id), fileName, content, turn.Token).ConfigureAwait(false);

        if (written is null)
        {
            ReportNotWritten(logger, executions.Count);
            return new Failed(RunErrorKind.ReportRefused, Retryable: true, RetryAfter: null, ReportRefusedCode);
        }

        ValueTask stored;
        using (entry.Enter())
        {
            StoredEvent reported = NewEvent(
                entry, EventKinds.ReportWritten, JsonSerializer.Serialize(new ReportWrittenPayload(Path.GetFileName(written)), EventJson.Default.ReportWrittenPayload), stepExecutionId);
            stored = Queue(new WriteCommand([new AppendEvent(reported)], Flush: true, entry.Id));
        }

        await stored.ConfigureAwait(false);
        ReportWritten(logger, executions.Count, content.Length);
        return new Completed(Returned: JsonSerializer.SerializeToElement(new ReportWrittenPayload(Path.GetFileName(written)), EventJson.Default.ReportWrittenPayload));
    }

    /// <summary>
    /// Every step execution before the report's own, from the thread's events: each start of a step, its end, and each skip.
    /// A reply asked for again (feature 0008) is the same execution; a Retry's run of a step is a new one.
    /// </summary>
    private async Task<IReadOnlyList<ReportExecution>> ReportExecutionsAsync(ThreadEntry entry, string reportExecution, CancellationToken cancellationToken)
    {
        WorkflowDefinition definition;
        lock (entry.Gate)
        {
            definition = entry.Workflow!.Definition;
        }

        string DoerOf(string step) => definition.AllBlocks().FirstOrDefault(block => block.Id == step) switch
        {
            AgentBlock agent => "agent " + agent.Agent,
            WorkflowBlock block => block.Kind,
            null => step,
        };

        List<(string Step, int? Round, string? Execution, string Outcome, JsonElement? Output, string? Note)> found = [];
        Dictionary<string, int> byExecution = new(StringComparer.Ordinal);

        // Feature 0051, AC-15: where each step of Saffron's own last ran to its end, by its execution, to say why it ran there again.
        Dictionary<string, IReadOnlyList<CursorFrame>?> startedAt = new(StringComparer.Ordinal);
        Dictionary<string, IReadOnlyList<CursorFrame>?> completedAt = new(StringComparer.Ordinal);
        long after = 0;
        while (true)
        {
            IReadOnlyList<StoredEvent> page = await store.ReadEventsAfterAsync(
                entry.Id, after, WorkflowEventPage, [EventKinds.StepStarted, EventKinds.StepFinished, EventKinds.Skipped, EventKinds.Condition], cancellationToken).ConfigureAwait(false);
            foreach (StoredEvent stored in page)
            {
                if (stored.StepExecutionId == reportExecution)
                {
                    continue;
                }

                switch (stored.Kind)
                {
                    case EventKinds.StepStarted when ReadPayload(stored.PayloadJson, EventJson.Default.StepStartedPayload) is { Step: string step } started && stored.StepExecutionId is string id:
                        if (started.Attempt is > 1 && found.Count > 0 && found[^1].Step == step)
                        {
                            // Asked again: the same execution goes on under a new id.
                            byExecution[id] = found.Count - 1;
                        }
                        else
                        {
                            byExecution[id] = found.Count;
                            startedAt[id] = started.Frames;
                            bool again = definition.AllBlocks().FirstOrDefault(block => block.Id == step) is WorkflowBlock check && StagesFold.IsCheckAgain(check, completedAt.GetValueOrDefault(step), started.Frames);
                            found.Add((step, started.Round, id, "running", null, again ? StagesFold.CheckAgainNote : null));
                        }

                        break;
                    case EventKinds.StepFinished when stored.StepExecutionId is string id && byExecution.TryGetValue(id, out int at)
                        && ReadPayload(stored.PayloadJson, EventJson.Default.StepFinishedPayload) is { } finished:
                        found[at] = found[at] with
                        {
                            // Feature 0035, AC-3: a publish step with nothing to publish reads as skipped, as Stages draws it.
                            Outcome = finished.Skipped is null ? finished.Outcome : SkippedOutcome,
                            Output = finished.Outcome == StepOutcomes.Completed && finished.Skipped is null ? finished.Output : null,

                            // Feature 0023, AC-9: the check before the change, when it failed, is said at the top as a skip is.
                            Note = found[at].Step == StartingCheck.StepId && finished is { Outcome: StepOutcomes.Completed, Output: JsonElement ran } && StartingCheck.Failed(ran)
                                ? StartingCheck.FailedNote
                                : found[at].Note,
                        };
                        if (finished.Outcome == StepOutcomes.Completed)
                        {
                            completedAt[found[at].Step] = startedAt.GetValueOrDefault(id);
                        }

                        break;
                    case EventKinds.Condition when ReadPayload(stored.PayloadJson, EventJson.Default.ConditionPayload)?.CheckPassedOver is string passed
                        && found.FindLastIndex(execution => execution.Step == passed) is int over and >= 0:
                        found[over] = found[over] with { Note = found[over].Note ?? StagesFold.CheckPassedOverNote };
                        break;
                    case EventKinds.Skipped when ReadPayload(stored.PayloadJson, EventJson.Default.SkippedPayload) is { } skipped:
                        // ADR 0064: a skip no condition made says why, as Stages does.
                        found.Add((skipped.Step, skipped.Path.LastOrDefault(frame => frame.Round is not null)?.Round, null, SkippedOutcome, null,
                            SkipReasons.LineFor(skipped.Reason, definition.AllBlocks().FirstOrDefault(block => block.Id == skipped.Step))));
                        break;
                    default:
                        break;
                }
            }

            if (page.Count < WorkflowEventPage)
            {
                break;
            }

            after = page[^1].Seq;
        }

        return [.. found.Select(execution => new ReportExecution(execution.Step, DoerOf(execution.Step), execution.Round, execution.Outcome, execution.Output, execution.Note) { IsSaidFirst = execution.Note != StagesFold.CheckAgainNote })];
    }

    /// <summary>
    /// What an agent step that is given <c>thread.diff</c> is sent (section 7): <paramref name="text"/> with the diff in its
    /// place, once the step's snapshot is taken. Only a message that is the step's composed one (and what the user added after
    /// it) is changed; a message to a step already begun is sent as it is.
    /// </summary>
    private async Task<string> WithThreadDiffAsync(ThreadEntry entry, ActiveTurn turn, string text, StepStart start)
    {
        ThreadWorkflow? workflow;
        string before;
        lock (entry.Gate)
        {
            turn.GivenDiff = null;
            workflow = entry.Workflow;
            if (workflow?.Running is not AgentBlock running || !WorkflowSupport.GivesDiff(running))
            {
                return text;
            }

            workflow.Diff = null;
            before = workflow.Compose();
        }

        if (!text.StartsWith(before, StringComparison.Ordinal))
        {
            return text;
        }

        string? diff = await ThreadDiffAsync(entry, start, turn.Token).ConfigureAwait(false);
        if (diff is null)
        {
            // Nothing changed, or the thread takes no snapshot: the step is sent "(none)", and DQ-195's line is not shown.
            lock (entry.Gate)
            {
                turn.GivenDiff = new GivenDiff(Characters: null);
            }

            return text;
        }

        lock (entry.Gate)
        {
            try
            {
                workflow.Diff = diff;
                turn.GivenDiff = new GivenDiff(diff.Length);
                return workflow.Compose() + text[before.Length..];
            }
            finally
            {
                workflow.Diff = null;
            }
        }
    }

    /// <summary>
    /// The whole thread's diff (section 7; ADR 0058, point 7): from its first snapshot to the one that is the tree at this
    /// step's start, as unified text. Null when nothing changed, or the thread takes no snapshot (the Scratchpad). Given only
    /// from a snapshot of this step's start (review of stream C, Blocker 1): when that snapshot failed, or the thread's first
    /// snapshot is not its baseline, the step is told the diff could not be read, never "(none)" or an older diff. At most
    /// <see cref="MostDiffFiles"/> files are read; past what a value may hold the text is cut with its note, and the files
    /// left out are counted after it.
    /// </summary>
    private async Task<string?> ThreadDiffAsync(ThreadEntry entry, StepStart start, CancellationToken cancellationToken)
    {
        if (PlaceOf(entry) is not SnapshotPlace place)
        {
            return null;
        }

        await entry.SnapshotGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (PairOf(entry, start) is not (SnapshotRecord first, SnapshotRecord last))
            {
                ThreadDiffNotRead(logger, StartSnapshotMissing);
                return DiffUnreadable;
            }

            if (first.TreeId == last.TreeId)
            {
                // The one row is the baseline, and the tree at this step's start is the same: nothing changed.
                return null;
            }

            ChangeList list = await git.ListChangesAsync(place, first.CommitId, last.CommitId, changes.MostFiles, cancellationToken).ConfigureAwait(false);
            if (list.Entries.Count == 0 && !list.TooLargeToList)
            {
                return null;
            }

            StringBuilder diff = new();
            DiffLimits limits = new(changes.MostBlobBytes, changes.MostLines, changes.MostPatchBytes);
            int room = StepMessage.MaxValueCharacters - DiffTrailerRoom;
            int shown = 0;
            bool cut = false;
            foreach (ChangedEntry changed in list.Entries.Take(MostDiffFiles))
            {
                FilePatch patch = await git.ReadPatchAsync(place, first.CommitId, last.CommitId, changed, limits, cancellationToken).ConfigureAwait(false);
                StringBuilder one = new();
                AppendPatch(one, changed, patch);
                shown++;
                if (diff.Length + one.Length > room)
                {
                    AppendCut(diff, one, room - diff.Length);
                    cut = true;
                    break;
                }

                diff.Append(one);
            }

            if (cut)
            {
                diff.Append(StepMessage.CutNote).Append('\n');
            }

            int more = list.TooLargeToList ? 0 : list.Total - shown;
            if (list.TooLargeToList)
            {
                diff.Append("(Too many files changed to list.)\n");
            }
            else if (more > 0)
            {
                diff.Append('(').Append(more).Append(more == 1 ? " more file changed.)\n" : " more files changed.)\n");
            }

            ThreadDiffGiven(logger, shown, diff.Length);
            return diff.ToString();
        }
        catch (GitOperationException failure)
        {
            ThreadDiffNotRead(logger, failure.Code);
            return DiffUnreadable;
        }
        finally
        {
            entry.SnapshotGate.Release();
        }
    }

    /// <summary>
    /// The thread's first snapshot and the one that is its folder as <paramref name="start"/>'s step begins; null when either is missing. Written: the newest row is this step's own.
    /// Not needed: the newest row is the tree as this step began. A first row that is not the baseline (it failed) misses what changed before it.
    /// </summary>
    private static (SnapshotRecord First, SnapshotRecord Last)? PairOf(ThreadEntry entry, StepStart start)
    {
        if (start.Snapshot is not (SnapshotResult.Written or SnapshotResult.NotNeeded))
        {
            return null;
        }

        lock (entry.Gate)
        {
            SnapshotRecord? first = entry.Snapshots.MinBy(row => row.N);
            SnapshotRecord? last = entry.Snapshots.MaxBy(row => row.N);
            bool fromThisStart = start.Snapshot == SnapshotResult.NotNeeded || last?.StepExecutionId == start.StepExecutionId;
            return first is null || last is null || !fromThisStart || first.Kind != SnapshotKinds.Baseline ? null : (first, last);
        }
    }

    /// <summary>
    /// Feature 0051, AC-14: what the thread has changed as this step begins, from its snapshots alone. Null when that can't be told: no snapshot of either end, one that left something
    /// out or doesn't look into something the folder holds, a list that was cut, or git failed.
    /// </summary>
    /// <param name="projects">Every project's folder, which each file is given to.</param>
    private async Task<CheckChanges?> ThreadChangesAsync(ThreadEntry entry, StepStart start, IEnumerable<string> projects, CancellationToken cancellationToken)
    {
        if (PlaceOf(entry) is not SnapshotPlace place)
        {
            return null;
        }

        await entry.SnapshotGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (PairOf(entry, start) is not (SnapshotRecord first, SnapshotRecord last))
            {
                ChangesNotTold(logger, StartSnapshotMissing);
                return null;
            }

            if (!first.IsWhole || !last.IsWhole)
            {
                ChangesNotTold(logger, "left_out");
                return null;
            }

            ChangeList list = first.TreeId == last.TreeId ? new ChangeList([], 0, TooLargeToList: false)
                : await git.ListChangesAsync(place, first.CommitId, last.CommitId, changes.MostFiles, cancellationToken).ConfigureAwait(false);
            if (list.TooLargeToList || list.Total > list.Entries.Count)
            {
                ChangesNotTold(logger, "cut");
                return null;
            }

            return CheckChanges.Of(list.Entries, place.Scope, projects);
        }
        catch (GitOperationException failure)
        {
            ChangesNotTold(logger, failure.Code);
            return null;
        }
        finally
        {
            entry.SnapshotGate.Release();
        }
    }

    /// <summary>As much of <paramref name="patch"/> as fits in <paramref name="room"/>, never half a surrogate pair, ending its last line.</summary>
    private static void AppendCut(StringBuilder diff, StringBuilder patch, int room)
    {
        int take = Math.Clamp(room, 0, patch.Length);
        if (take > 0 && char.IsHighSurrogate(patch[take - 1]))
        {
            take--;
        }

        diff.Append(patch, 0, take);
        if (diff.Length > 0 && diff[^1] != '\n')
        {
            diff.Append('\n');
        }
    }

    /// <summary>One file's change as unified text: <c>diff --git</c>, its <c>---</c> and <c>+++</c>, then its lines; a binary file says so.</summary>
    private static void AppendPatch(StringBuilder diff, ChangedEntry changed, FilePatch patch)
    {
        string path = Encoding.UTF8.GetString(changed.Path.Span);
        string old = changed.OldPath.IsEmpty ? path : Encoding.UTF8.GetString(changed.OldPath.Span);
        diff.Append("diff --git a/").Append(old).Append(" b/").Append(path).Append('\n');
        if (patch.Binary)
        {
            diff.Append("Binary file changed\n");
            return;
        }

        if (patch.TooLarge)
        {
            diff.Append("File too large to show\n");
            return;
        }

        diff.Append(changed.Change == RawChange.Added ? "--- /dev/null\n" : "--- a/" + old + "\n");
        diff.Append(changed.Change == RawChange.Deleted ? "+++ /dev/null\n" : "+++ b/" + path + "\n");
        foreach (PatchLine line in patch.Lines)
        {
            switch (line.Marker)
            {
                case PatchMarkers.Hunk:
                    diff.Append(line.Text).Append('\n');
                    break;
                case PatchMarkers.Note:
                    diff.Append("\\ ").Append(line.Text).Append('\n');
                    break;
                default:
                    diff.Append(line.Marker).Append(line.Text).Append('\n');
                    break;
            }
        }

        if (patch.TotalLines > patch.Lines.Count)
        {
            diff.Append('(').Append(patch.TotalLines - patch.Lines.Count).Append(patch.TotalIsAtLeast ? " or more" : string.Empty).Append(" more lines)\n");
        }
    }

    // Feature 0016, AC-12: how it ended and sizes only; never the command, its folder or its output.
    [LoggerMessage(EventId = 1120, Level = LogLevel.Information, Message = "A workflow's run step ended: {Ending}, exit code {ExitCode}, {OutputChars} characters kept")]
    private static partial void RunStepEnded(ILogger logger, string ending, int exitCode, int outputChars);

    [LoggerMessage(EventId = 1121, Level = LogLevel.Information, Message = "A workflow's report was written: {Executions} step executions, {Bytes} bytes")]
    private static partial void ReportWritten(ILogger logger, int executions, int bytes);

    [LoggerMessage(EventId = 1122, Level = LogLevel.Warning, Message = "A workflow's report could not be written in Saffron's store ({Executions} step executions)")]
    private static partial void ReportNotWritten(ILogger logger, int executions);

    [LoggerMessage(EventId = 1123, Level = LogLevel.Information, Message = "A workflow step was given the thread's diff: {Files} files, {Characters} characters")]
    private static partial void ThreadDiffGiven(ILogger logger, int files, int characters);

    [LoggerMessage(EventId = 1124, Level = LogLevel.Warning, Message = "A workflow step's thread diff could not be read: {Code}")]
    private static partial void ThreadDiffNotRead(ILogger logger, string code);

    [LoggerMessage(EventId = 1147, Level = LogLevel.Warning, Message = "What the thread changed could not be told for its check: {Code}")]
    private static partial void ChangesNotTold(ILogger logger, string code);
}
