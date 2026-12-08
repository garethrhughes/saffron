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
/// <c>run</c> step's command, asked for and run as an agent's command is; a <c>report</c>, written into the working folder;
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

    /// <summary>What a diff that could not be read is given as, in place of the diff: never "(none)", which says nothing changed.</summary>
    private const string DiffUnreadable = "(The diff could not be read.)";

    /// <summary>A report step's returned field, and its type.</summary>
    private const string ReportPathField = "path";

    /// <summary>The types of what the step at the cursor returned, for its <c>step_finished</c>: an agent's declaration, or a run or report step's fixed fields.</summary>
    private static Dictionary<string, string> ReturnedTypes(ThreadEntry entry) => entry.Workflow?.Current switch
    {
        RunBlock => new Dictionary<string, string>(RunStepOutput.Types, StringComparer.Ordinal),
        ReportBlock => new Dictionary<string, string>(StringComparer.Ordinal) { [ReportPathField] = "path" },
        _ => ReturnedJson.TypesOf(entry.Agent!.Returns),
    };

    private Task<TurnEnd> RunOwnStepAsync(ThreadEntry entry, ActiveTurn turn, WorkflowBlock step, TurnFolder folder, string stepExecutionId) => step switch
    {
        RunBlock run => RunCommandStepAsync(entry, turn, run, folder, stepExecutionId),
        ReportBlock report => WriteReportStepAsync(entry, turn, report, folder, stepExecutionId),
        _ => throw new InvalidOperationException("Only a run or report step is run by Saffron."),
    };

    /// <summary>
    /// A <c>run</c> step (section 6): the command from the step, or the project's from the thread's copy, checked and asked
    /// for as an agent's command is (the sandbox, the fixed rules, the git guard, the thread's rules, the user); run in the
    /// working folder with the longest time a command may have. A non-zero exit or a timeout is an outcome. A Stop or Pause
    /// cancels the turn, which kills the command.
    /// </summary>
    private async Task<TurnEnd> RunCommandStepAsync(ThreadEntry entry, ActiveTurn turn, RunBlock run, TurnFolder folder, string stepExecutionId)
    {
        string command;
        string workflowName;
        lock (entry.Gate)
        {
            // Infosec I-2 (review of streams A and B): a project's command is read only from the copy the thread took at its start.
            ThreadWorkflow workflow = entry.Workflow!;
            command = run.ProjectCommand is string name ? workflow.Commands[name] : run.Command;
            workflowName = workflow.Definition.Name;
        }

        SandboxPolicy? policy = CommandPolicyFor(folder.WorkingDirectory, folder.Kind, folder.WriteProtected, folder.GitDirectory, folder.GitWorkTree, folder.CommonDirectory);
        turn.CommandPolicy = policy;
        string? unavailable = policy is null
            ? (string.IsNullOrEmpty(homeDirectory) ? SandboxReasons.HomeUnknown : SandboxReasons.StartFailed)
            : await commands.CheckAsync(() => (SelfTestPolicy(), SelfTestHidden())).WaitAsync(turn.Token).ConfigureAwait(false);
        if (unavailable is not null)
        {
            notices.SandboxRefused(unavailable);
        }

        // The command is the request's own: the card shows it cleaned of hidden characters, and an always-allow rule matches
        // the command as it runs, never a project command's name (infosec I-2).
        string callId = "run-" + Guid.CreateVersion7(time.GetUtcNow()).ToString("N");
        PermissionRequest request = new(
            callId, CommandTool, ToolEffect.Runs, TargetOf(command), CommandInput(command), ToolVerdict.Allowed, command, Reason: null, PermissionFlags.None);
        PermissionDecision decision = await DecideAsync(
            entry, turn, [CommandTool], stepExecutionId, request, turn.Token, unavailable is null ? null : SandboxMessages.For(unavailable), workflowName).ConfigureAwait(false);
        if (decision is PermissionDenied denied)
        {
            // A stop while it was asked for stops the step; the call is closed interrupted with the turn's end.
            turn.Token.ThrowIfCancellationRequested();
            await CloseToolCallAsync(entry, stepExecutionId, new ToolResult(callId, ToolOutcome.Denied, denied.Message, OmittedBlocks: 0)).ConfigureAwait(false);
            RunStepEnded(logger, unavailable is null ? "denied" : "unavailable", exitCode: -1, outputChars: 0);
            return unavailable is null
                ? new Failed(RunErrorKind.RunDenied, Retryable: true, RetryAfter: null, RunDeniedCode)
                : new Failed(RunErrorKind.RunFailed, Retryable: true, RetryAfter: null, unavailable);
        }

        OutputTail tail = new(OutputTail.RunStepCharacters);
        long started = time.GetTimestamp();
        CommandResult result = await commands.RunAsync(policy!, command, policy!.WorkingDirectory, CommandRunner.LongestTimeout, chunk => tail.Append(chunk), turn.Token)
            .ConfigureAwait(false);
        TimeSpan took = time.GetElapsedTime(started);
        if (result.SandboxFailure is string reason)
        {
            notices.SandboxRefused(reason);
            await CloseToolCallAsync(entry, stepExecutionId, new ToolResult(callId, ToolOutcome.Failed, SandboxMessages.For(reason), OmittedBlocks: 0)).ConfigureAwait(false);
            RunStepEnded(logger, "not_started", exitCode: -1, outputChars: 0);
            return new Failed(RunErrorKind.RunFailed, Retryable: true, RetryAfter: null, reason);
        }

        lock (entry.Gate)
        {
            // Recorded as it ran, whole, as an agent's command is (feature 0006, section 3.4).
            entry.CommandResults[callId] = result;
        }

        await CloseToolCallAsync(entry, stepExecutionId, new ToolResult(callId, result.IsError ? ToolOutcome.Failed : ToolOutcome.Succeeded, result.ForModel, OmittedBlocks: 0, result.ExitCode))
            .ConfigureAwait(false);
        string output = tail.ToString();
        RunStepEnded(logger, result.TimedOut ? "timed_out" : "exited", result.ExitCode ?? -1, output.Length);
        return new Completed(Returned: RunStepOutput.Of(result.ExitCode, RunStepOutput.Summary(result.ExitCode, took), output));
    }

    /// <summary>What the command's row shows: its first line, at most 200 characters, as an agent's command call's target is.</summary>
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
            writer.WriteString("command", command);
            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(buffer.ToArray());
    }

    /// <summary>
    /// A <c>report</c> step (section 8): every step execution so far, in order, written as Markdown to
    /// <c>&lt;save_to&gt;/&lt;date&gt;-&lt;id&gt;.md</c> in the working folder, folder by folder with no link followed, and never
    /// into a git folder. A name taken gets <c>-2</c>, <c>-3</c>. While it writes, no command runs in the folder.
    /// </summary>
    private async Task<TurnEnd> WriteReportStepAsync(ThreadEntry entry, ActiveTurn turn, ReportBlock report, TurnFolder folder, string stepExecutionId)
    {
        IReadOnlyList<ReportExecution> executions = await ReportExecutionsAsync(entry, stepExecutionId, turn.Token).ConfigureAwait(false);
        string name;
        lock (entry.Gate)
        {
            name = entry.Workflow!.Definition.Name;
        }

        DateOnly today = DateOnly.FromDateTime(time.GetLocalNow().DateTime);
        byte[] content = Encoding.UTF8.GetBytes(WorkflowReport.Compose(name, today, executions));
        string? written;
        using (await commands.HoldFolderAsync(folder.WorkingDirectory, turn.Token).ConfigureAwait(false))
        {
            written = await ReportFile.WriteAsync(folder.WorkingDirectory, report.SaveTo, WorkflowReport.FileName(today, entry.Id), content, folder.WriteProtected, turn.Token)
                .ConfigureAwait(false);
        }

        if (written is null)
        {
            ReportNotWritten(logger, executions.Count);
            return new Failed(RunErrorKind.ReportRefused, Retryable: true, RetryAfter: null, ReportRefusedCode);
        }

        ValueTask stored;
        using (entry.Enter())
        {
            StoredEvent reported = NewEvent(
                entry, EventKinds.ReportWritten, JsonSerializer.Serialize(new ReportWrittenPayload(written), EventJson.Default.ReportWrittenPayload), stepExecutionId);
            stored = Queue(new WriteCommand([new AppendEvent(reported)], Flush: true, entry.Id));
        }

        await stored.ConfigureAwait(false);
        ReportWritten(logger, executions.Count, content.Length);
        return new Completed(Returned: JsonSerializer.SerializeToElement(new ReportWrittenPayload(written), EventJson.Default.ReportWrittenPayload));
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

        List<(string Step, int? Round, string? Execution, string Outcome, JsonElement? Output)> found = [];
        Dictionary<string, int> byExecution = new(StringComparer.Ordinal);
        long after = 0;
        while (true)
        {
            IReadOnlyList<StoredEvent> page = await store.ReadEventsAfterAsync(
                entry.Id, after, WorkflowEventPage, [EventKinds.StepStarted, EventKinds.StepFinished, EventKinds.Skipped], cancellationToken).ConfigureAwait(false);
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
                            found.Add((step, started.Round, id, "running", null));
                        }

                        break;
                    case EventKinds.StepFinished when stored.StepExecutionId is string id && byExecution.TryGetValue(id, out int at)
                        && ReadPayload(stored.PayloadJson, EventJson.Default.StepFinishedPayload) is { } finished:
                        found[at] = found[at] with { Outcome = finished.Outcome, Output = finished.Outcome == StepOutcomes.Completed ? finished.Output : null };
                        break;
                    case EventKinds.Skipped when ReadPayload(stored.PayloadJson, EventJson.Default.SkippedPayload) is { } skipped:
                        found.Add((skipped.Step, skipped.Path.LastOrDefault(frame => frame.Round is not null)?.Round, null, "skipped", null));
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

        return [.. found.Select(execution => new ReportExecution(execution.Step, DoerOf(execution.Step), execution.Round, execution.Outcome, execution.Output))];
    }

    /// <summary>
    /// What an agent step that is given <c>thread.diff</c> is sent (section 7): <paramref name="text"/> with the diff in its
    /// place, once the step's snapshot is taken. Only a message that is the step's composed one (and what the user added after
    /// it) is changed; a message to a step already begun is sent as it is.
    /// </summary>
    private async Task<string> WithThreadDiffAsync(ThreadEntry entry, ActiveTurn turn, string text)
    {
        ThreadWorkflow? workflow;
        string before;
        lock (entry.Gate)
        {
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

        string? diff = await ThreadDiffAsync(entry, turn.Token).ConfigureAwait(false);
        if (diff is null)
        {
            return text;
        }

        lock (entry.Gate)
        {
            try
            {
                workflow.Diff = diff;
                return workflow.Compose() + text[before.Length..];
            }
            finally
            {
                workflow.Diff = null;
            }
        }
    }

    /// <summary>
    /// The whole thread's diff (section 7; ADR 0058, point 7): from its first snapshot to its newest, which is the tree at this
    /// step's start, as unified text. Null when nothing changed, or the thread takes no snapshot (the Scratchpad). Building
    /// stops past what a value may hold; the message cuts it with its note.
    /// </summary>
    private async Task<string?> ThreadDiffAsync(ThreadEntry entry, CancellationToken cancellationToken)
    {
        if (PlaceOf(entry) is not SnapshotPlace place)
        {
            return null;
        }

        await entry.SnapshotGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            SnapshotRecord first;
            SnapshotRecord last;
            lock (entry.Gate)
            {
                if (entry.Snapshots.Count < 2)
                {
                    return null;
                }

                first = entry.Snapshots.MinBy(row => row.N)!;
                last = entry.Snapshots.MaxBy(row => row.N)!;
            }

            if (first.TreeId == last.TreeId)
            {
                return null;
            }

            ChangeList list = await git.ListChangesAsync(place, first.CommitId, last.CommitId, changes.MostFiles, cancellationToken).ConfigureAwait(false);
            if (list.Entries.Count == 0 && !list.TooLargeToList)
            {
                return null;
            }

            StringBuilder diff = new();
            DiffLimits limits = new(changes.MostBlobBytes, changes.MostLines, changes.MostPatchBytes);
            int shown = 0;
            foreach (ChangedEntry changed in list.Entries)
            {
                if (diff.Length > StepMessage.MaxValueCharacters)
                {
                    break;
                }

                FilePatch patch = await git.ReadPatchAsync(place, first.CommitId, last.CommitId, changed, limits, cancellationToken).ConfigureAwait(false);
                AppendPatch(diff, changed, patch);
                shown++;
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

    [LoggerMessage(EventId = 1122, Level = LogLevel.Warning, Message = "A workflow's report could not be written in the working folder ({Executions} step executions)")]
    private static partial void ReportNotWritten(ILogger logger, int executions);

    [LoggerMessage(EventId = 1123, Level = LogLevel.Information, Message = "A workflow step was given the thread's diff: {Files} files, {Characters} characters")]
    private static partial void ThreadDiffGiven(ILogger logger, int files, int characters);

    [LoggerMessage(EventId = 1124, Level = LogLevel.Warning, Message = "A workflow step's thread diff could not be read: {Code}")]
    private static partial void ThreadDiffNotRead(ILogger logger, string code);
}
