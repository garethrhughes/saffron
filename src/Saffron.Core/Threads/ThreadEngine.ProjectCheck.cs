using System.Globalization;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Saffron.Contracts.Threads;
using Saffron.Core.Commands;
using Saffron.Core.Git;
using Saffron.Core.Permissions;
using Saffron.Core.Projects;
using Saffron.Core.Providers;
using Saffron.Core.Storage;
using Saffron.Core.Workflows;

namespace Saffron.Core.Threads;

/// <summary>
/// Feature 0051, AC-12, AC-13, AC-16 and AC-20 (ADR 0089): a run of <c>project.commands.check</c> in a repository with projects of its own runs each one's check, in its folder.
/// It is one step, one call and one question to the user. A folder is only where a command starts: it is never put into a line, and nothing of either is logged.
/// </summary>
internal sealed partial class ThreadEngine
{
    /// <summary>What looks for a repository's projects, for what a check doesn't cover and for whether a part can start; null for an engine with none.</summary>
    public IProjectCommandDetector? CommandDetector { get; init; }

    /// <summary>See <see cref="Hosting.EngineOptions.CheckLookTimeout"/>.</summary>
    public TimeSpan CheckLookTimeout { get; init; } = ProjectService.StartLimit;

    /// <summary>The call's input for a check of several projects: each folder with its line, never one text of them all.</summary>
    private const string LinesField = "commands";

    /// <summary>One project's check, as a run asks for it.</summary>
    private sealed record PartToCheck(ProjectCommand Command, string Kind)
    {
        public string Folder => Command.Folder;

        public string Line => Command.Line;

        public override string ToString() => $"{nameof(PartToCheck)} {Kind}";
    }

    /// <summary>
    /// The project's checks when a run of it is over its parts: not where the project has its own that stands for all (AC-11), nor for a project of one part in its own folder, nor for
    /// a thread from before the parts, whose one line runs as it always did (AC-18). Under the thread's lock.
    /// </summary>
    private static IReadOnlyList<PartToCheck>? PartsToCheck(ProjectCommandSet set)
    {
        if (!HasPartsToCheck(set))
        {
            return null;
        }

        Dictionary<string, string> kinds = set.Parts.Parts.DistinctBy(part => part.Folder, StringComparer.Ordinal).ToDictionary(part => part.Folder, part => part.Kind, StringComparer.Ordinal);
        return [.. set.ChecksHere.Select(check => new PartToCheck(check, kinds.GetValueOrDefault(check.Folder, string.Empty)))];
    }

    /// <summary>Feature 0051, AC-15: the folders with a check in a repository of several projects, though that is one; none for one project, whose check never runs again before a loop ends.</summary>
    internal static IReadOnlyList<string> FoldersToCheck(ProjectCommandSet set) => HasPartsToCheck(set) && CheckCoverage.CountOf(set) > 1 ? [.. set.ChecksHere.Select(check => check.Folder)] : [];

    private static bool HasPartsToCheck(ProjectCommandSet set) =>
        set.OwnCheck is null && CheckCoverage.CountOf(set) is int found and > 0 && !(found == 1 && set.Parts.Parts[0].Folder == ProjectPart.Top);

    /// <summary>
    /// AC-14 and AC-15: outside a loop every project's check runs; in a loop's round those of the projects the thread changed and of those that didn't pass last; and before the loop
    /// ends, those that haven't passed on the files as they are, with the others' passes on these very files in the result beside them.
    /// </summary>
    private async Task<TurnEnd> CheckPartsAsync(ThreadEntry entry, ActiveTurn turn, RunBlock run, TurnFolder folder, StepStart start, ProjectCommandSet set, IReadOnlyList<PartToCheck> parts)
    {
        string stepExecutionId = start.StepExecutionId;
        List<string> folders = [.. parts.Select(part => part.Folder)];
        ProjectLook? look = await LookForProjectsAsync(folder.WorkingDirectory, set, turn.Token).ConfigureAwait(false);
        CheckChanges? changed = await ThreadChangesAsync(entry, start, [.. set.Parts.Parts.Select(part => part.Folder), .. folders, .. look?.Parts.Select(part => part.Folder) ?? []], turn.Token)
            .ConfigureAwait(false);
        CheckHistory history;
        bool again;
        bool inLoop;
        string lastWhole;
        SnapshotPlace? place;
        lock (entry.Gate)
        {
            ThreadWorkflow workflow = entry.Workflow!;
            (history, again, inLoop) = (workflow.Checks, workflow.CheckAgain, workflow.Walker.IsCheckInLoop(workflow.Frames));
            lastWhole = history.LastWhole(folders, workflow.Frames);
            place = CheckCoverage.CountOf(set) > 1 ? PlaceOf(entry) : null;
        }

        for (bool mayCarry = again; ; mayCarry = false)
        {
            string? tree = mayCarry ? await TreeAsync().ConfigureAwait(false) : null;
            string[] passed = tree is null ? [] : [.. folders.Where(each => history.HasPassedOn(each, tree))];

            // The files are as they were when all had passed: they run all the same, since a check that runs nothing is no pass.
            CheckPart[] carried = passed.Length == folders.Count ? [] : [.. parts.Where(part => passed.Contains(part.Folder)).Select(part => new CheckPart(part.Folder, part.Kind, CheckPartEnd.Exited, 0) { Earlier = true, Tree = tree })];
            IReadOnlyList<string> chosen = again ? [.. folders.Where(each => !carried.Any(part => part.Folder == each))] : inLoop ? CheckChanges.ToRun(folders, changed, history) : folders;
            List<PartToCheck> toRun = [.. parts.Where(part => chosen.Contains(part.Folder))];
            CheckRound round = new(again ? [] : [.. folders.Except(chosen)], lastWhole, changed);
            IReadOnlyList<CheckPart> Whole(IEnumerable<CheckPart> ended) => [.. ended.Concat(carried).OrderBy(part => folders.IndexOf(part.Folder))];

            List<PartToCheck> here = [];
            foreach (PartToCheck part in toRun)
            {
                // Infosec L-4: one that can't start now is lost, and nobody is asked about it.
                if (await CanStartAsync(folder.WorkingDirectory, part, turn.Token).ConfigureAwait(false))
                {
                    here.Add(part);
                }
            }

            if (here.Count == 0)
            {
                // None of them is in this thread's folder, or none is any more: there is nothing to ask about, and no pass either.
                return CheckReturned(entry, turn, run, set, look, Whole(toRun.Select(LostPart)), round, out _);
            }

            (SandboxPolicy? policy, SandboxCheck check) = await StepPolicyAsync(entry, turn, folder).ConfigureAwait(false);
            string callId = NewRunCallId();
            if (check.Reason is not null)
            {
                SayInRow(entry, callId, RowWords.Of(check.Reason, check.Detail));
            }

            RunStepAsk asked = AskOf(entry, run, here) with { IsAlwaysTheUsers = set.Checks.Count > 1 };
            PermissionRequest request = here is [var only]
                ? new(callId, CommandTool, ToolEffect.Runs, TargetOf(only.Line), CommandInput(only.Line), ToolVerdict.Allowed, only.Line, Reason: null, PermissionFlags.None)
                : new(callId, CommandTool, ToolEffect.Runs, string.Create(CultureInfo.InvariantCulture, $"check in {here.Count} projects"), LinesInput(here), ToolVerdict.Allowed, Command: null, Reason: null, PermissionFlags.None);
            PermissionDecision decision = await DecideAsync(
                entry, turn, [CommandTool], stepExecutionId, request, turn.Token, check.Message, asked, StartOf(policy, here is [var alone] ? alone.Folder : ProjectPart.Top)).ConfigureAwait(false);
            if (decision is PermissionDenied denied)
            {
                return await DeniedStepAsync(entry, turn, stepExecutionId, callId, denied, check.Reason).ConfigureAwait(false);
            }

            string? before = await TreeAsync().ConfigureAwait(false);
            if (carried.Length > 0 && !string.Equals(before, tree, StringComparison.Ordinal))
            {
                // What had passed did so on other files than these. An answer counts only for what it was asked about, so the rest is asked about too.
                SayInRow(entry, callId, new RowWords(FilesChangedFirst, new WhyLines(FilesChangedFirst), Opened: null));
                await CloseToolCallAsync(entry, stepExecutionId, new ToolResult(callId, ToolOutcome.Failed, string.Empty, OmittedBlocks: 0)).ConfigureAwait(false);
                continue;
            }

            (IReadOnlyList<CheckPart> ended, string? after, TurnEnd? failed) = await RunPartsAsync(entry, turn, stepExecutionId, callId, folder, policy!, toRun, here, place, before).ConfigureAwait(false);
            if (failed is not null)
            {
                return failed;
            }

            look = Later(look, await LookForProjectsAsync(folder.WorkingDirectory, set, turn.Token).ConfigureAwait(false));
            round = round with { FilesChanged = !again ? false : before is null || after is null ? null : !string.Equals(before, after, StringComparison.Ordinal) };
            return await CloseCheckAsync(entry, turn, run, stepExecutionId, callId, set, look, Whole(ended), round).ConfigureAwait(false);
        }

        async Task<string?> TreeAsync() => place is null ? null : WholeTree(await CaptureFolderAsync(entry, place, turn.Token).ConfigureAwait(false));
    }

    /// <summary>The row of a check that was asked about, or allowed, and then not run (AC-15): another call asks for all of them.</summary>
    private const string FilesChangedFirst = "Files changed before this could start, so every project's check runs.";

    /// <summary>
    /// AC-12: each part's line in its own folder, in their order; one that fails doesn't stop the next. Stop and Pause end the one that runs, and no other starts. One whose end nothing says, or that the
    /// sandbox refused, fails the step at once (ADR 0079): none after it would change that.
    /// </summary>
    /// <param name="here">Those the user was asked about; the others of <paramref name="parts"/> were lost before that.</param>
    /// <param name="place">What each part's tree is read from; null for a check that is never of more than one.</param>
    /// <param name="tree">The files as they are before the first.</param>
    /// <returns>With how each ended, the files as they are after the last; null when they couldn't be read.</returns>
    private async Task<(IReadOnlyList<CheckPart> Ended, string? Tree, TurnEnd? Failed)> RunPartsAsync(
        ThreadEntry entry, ActiveTurn turn, string stepExecutionId, string callId, TurnFolder folder, SandboxPolicy policy, IReadOnlyList<PartToCheck> parts, IReadOnlyList<PartToCheck> here,
        SnapshotPlace? place, string? tree)
    {
        List<CheckPart> ended = [];
        List<Commands.Registry.RegistryTally> registries = [];
        RunningCommand running = BeginCommand(entry, turn, callId, isOfSeveral: here.Count > 1);
        using LiveOutput live = LiveOutputFor(entry, callId, running);
        bool endsInALine = true;
        void Show(string text)
        {
            if (text.Length > 0)
            {
                running.Output.Append(text);
                live.Append(text);
                endsInALine = text[^1] == '\n';
            }
        }

        foreach (PartToCheck part in parts)
        {
            turn.Token.ThrowIfCancellationRequested();
            if (!here.Contains(part) || !await CanStartAsync(folder.WorkingDirectory, part, turn.Token).ConfigureAwait(false))
            {
                ended.Add(LostPart(part));
                continue;
            }

            OutputTail tail = new(OutputTail.RunStepCharacters);
            HeadingGuard guard = new();
            CommandResult result = await commands.RunInFolderAsync(
                policy, part.Line, part.Folder, RunStepTimeout,
                new CommandWatch(
                    new CommandOutput(),
                    chunk =>
                    {
                        tail.Append(chunk);
                        Show(here.Count == 1 ? chunk : guard.Append(chunk));
                    },
                    _ =>
                    {
                        if (!running.Began)
                        {
                            CommandBegan(entry, callId, running, here.Count == 1 ? part.Folder : ProjectPart.Top);
                        }

                        if (here.Count > 1)
                        {
                            Show((endsInALine ? string.Empty : "\n") + CheckOutput.HeadingOf(part.Folder, part.Kind));
                        }
                    }),
                turn.Token).ConfigureAwait(false);
            Show(guard.Flush());
            if (result.FolderGone)
            {
                ended.Add(LostPart(part));
                continue;
            }

            if (result.SandboxFailure is string reason)
            {
                return ([], null, await (running.Began
                    ? LaterPartFailedAsync(entry, stepExecutionId, callId, part, AsJoined(result), reason)
                    : SandboxFailedAsync(entry, stepExecutionId, callId, result, reason)).ConfigureAwait(false));
            }

            if (result.StatusUnknown)
            {
                return ([], null, await EndUnknownAsync(entry, stepExecutionId, callId, AsJoined(result)).ConfigureAwait(false));
            }

            if (result.Registry is not null)
            {
                registries.Add(result.Registry);
            }

            if (part == here[^1])
            {
                // Infosec L-3: the last has ended, so a Stop from here on finds how the check did. Stopped before that, it was stopped. Those after it were lost before the question (N-2).
                KeepCheck(
                [
                    .. ended, new CheckPart(part.Folder, part.Kind, result.TimedOut ? CheckPartEnd.TimedOut : CheckPartEnd.Exited, result.ExitCode),
                    .. parts.SkipWhile(each => each != part).Skip(1).Select(LostPart),
                ]);
            }

            result = await WithToolNoteAsync(policy, part.Line, part.Folder, result, turn.Token).ConfigureAwait(false);
            string? now = place is null ? null : WholeTree(await CaptureFolderAsync(entry, place, turn.Token).ConfigureAwait(false));
            ended.Add(new CheckPart(part.Folder, part.Kind, result.TimedOut ? CheckPartEnd.TimedOut : CheckPartEnd.Exited, result.ExitCode)
            {
                Output = tail.WholeLines(),
                Cut = tail.WasCut,
                Note = result.Note,
                Limit = RunStepTimeout,
                Tree = now is not null && string.Equals(now, tree, StringComparison.Ordinal) ? now : null,
            });
            tree = now;
        }

        KeepCheck(ended);
        return (ended, tree, null);

        CommandResult AsJoined(CommandResult last) =>
            last with { Kept = running.Output.Kept(), KeptTruncated = running.Output.Truncated, TotalCharacters = running.Output.TotalCharacters };

        void KeepCheck(IReadOnlyList<CheckPart> parts)
        {
            int? code = CheckOutput.CodeOf(parts);
            KeepResult(entry, turn, callId, new CommandResult(
                string.Empty, running.Output.Kept(), running.Output.Truncated, running.Began ? code : null, TimedOut: running.Began && code is null, Directory: null)
            {
                TotalCharacters = running.Output.TotalCharacters,
                Registry = Commands.Registry.RegistryTally.Joined(registries),
                FolderGone = !running.Began,
            });
        }
    }

    /// <summary>
    /// A project's sandbox couldn't start once others before it had run: the step fails as any whose sandbox couldn't, and the row keeps what those printed. How the check ended isn't
    /// known, so it never counts as passed.
    /// </summary>
    private async Task<TurnEnd> LaterPartFailedAsync(ThreadEntry entry, string stepExecutionId, string callId, PartToCheck part, CommandResult printed, string reason)
    {
        notices.SandboxRefused(reason);
        lock (entry.Gate)
        {
            entry.CommandResults[callId] = printed with { SandboxFailure = null, Detail = null, ExitCode = null };
        }

        WhyLines why = RefusalLines.For(reason, printed.Detail);
        string which = $"The check of {CheckCoverage.ProjectName(part.Folder)} couldn't start. Others ran before it.";
        SayInRow(entry, callId, new RowWords(string.Join(' ', [which, why.First, .. why.Second is string more ? [more] : Array.Empty<string>()]), new WhyLines(which, why.First), Opened: null));
        await CloseToolCallAsync(entry, stepExecutionId, new ToolResult(callId, ToolOutcome.Failed, string.Empty, OmittedBlocks: 0)).ConfigureAwait(false);
        RunStepEnded(logger, "not_started", exitCode: -1, outputChars: 0);
        return new Failed(RunErrorKind.RunFailed, Retryable: true, RetryAfter: null, reason);
    }

    private static CheckPart LostPart(PartToCheck part) => new(part.Folder, part.Kind, CheckPartEnd.Lost, ExitCode: null);

    /// <summary>What two looks at the folder tell together (infosec L-2): the one after the check, or, when that couldn't be made whole, the one before it with what became of the other.</summary>
    private static ProjectLook? Later(ProjectLook? before, ProjectLook? after) =>
        before is { State: PartsLookState.Whole } && after is { State: not PartsLookState.Whole } ? before with { State = after.State } : after;

    /// <summary>The step's result, and with it the end of its call: one code for all of them, and what it covered for the row.</summary>
    private async Task<TurnEnd> CloseCheckAsync(
        ThreadEntry entry, ActiveTurn turn, RunBlock run, string stepExecutionId, string callId, ProjectCommandSet set, ProjectLook? look, IReadOnlyList<CheckPart> ended, CheckRound round)
    {
        TurnEnd returned = CheckReturned(entry, turn, run, set, look, ended, round, out CheckCoverage? named);
        int? code = CheckOutput.CodeOf(ended);
        lock (entry.Gate)
        {
            CommandResult kept = entry.CommandResults[callId];
            entry.CommandResults[callId] = kept with
            {
                Note = CheckOutput.NoteOf(ended),
                Covered = CoveredOf(named),
            };
        }

        await CloseToolCallAsync(entry, stepExecutionId, new ToolResult(callId, code == 0 ? ToolOutcome.Succeeded : ToolOutcome.Failed, string.Empty, OmittedBlocks: 0, code)).ConfigureAwait(false);

        // Stopped while its result was written: a stopped step doesn't go on to what comes after it, a gate included.
        turn.Token.ThrowIfCancellationRequested();
        return returned;
    }

    /// <param name="named">For the user's row: what the step's own result, which later steps' agents are given, only counts is named here (infosec M-3).</param>
    private Completed CheckReturned(
        ThreadEntry entry, ActiveTurn turn, RunBlock run, ProjectCommandSet set, ProjectLook? look, IReadOnlyList<CheckPart> ended, CheckRound round, out CheckCoverage? named)
    {
        turn.Token.ThrowIfCancellationRequested();
        named = CheckCoverage.Of(set, ended, look, round: round);
        CheckCoverage told = CheckCoverage.Of(set, ended, look, forAgents: true, round) ?? CheckCoverage.None;
        (int passed, int lost, int code) = (ended.Count(part => part.Passed), ended.Count(part => part.End == CheckPartEnd.Lost), CheckOutput.CodeOf(ended) ?? -1);
        CheckEnded(logger, ended.Count, code, passed, lost);
        return new Completed(Returned: AgainstBaseline(entry, run, CheckOutput.Of(ended, CheckCoverage.CountOf(set), told), wasCut: false));
    }

    private static CheckCovered? CoveredOf(CheckCoverage? coverage) => coverage is null ? null : new CheckCovered(coverage.Covered, coverage.NotCovered);

    /// <summary>
    /// AC-16: whether the part is still there to run: its folder, and for a detected line the project files it came from. A look that can't be made says yes: the runner's own check of
    /// the folder comes after it, and lets nothing run anywhere else.
    /// </summary>
    private async Task<bool> CanStartAsync(string folder, PartToCheck part, CancellationToken cancellationToken)
    {
        if (CommandDetector is null)
        {
            return true;
        }

        try
        {
            return await CommandDetector.IsThereAsync(folder, part.Command, cancellationToken).WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            LookFailed(logger, "part", failure.GetType().Name);
            return true;
        }
    }

    /// <summary>AC-20: the projects in the thread's folder now. One that fails, or takes too long, is said and never used in part. The look before the question can delay it by its limit at most; the one after the last part never holds up or fails the result by more than that.</summary>
    private async Task<ProjectLook?> LookForProjectsAsync(string folder, ProjectCommandSet kept, CancellationToken cancellationToken)
    {
        if (CommandDetector is null)
        {
            return null;
        }

        using CancellationTokenSource limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        try
        {
            return await CommandDetector.LookAsync(folder, kept, limit.Token).WaitAsync(CheckLookTimeout, time, cancellationToken).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            await limit.CancelAsync().ConfigureAwait(false);
            LookFailed(logger, "limit", nameof(TimeoutException));
            return new ProjectLook(PartsLookState.Late);
        }
#pragma warning disable CA1031 // It only says what isn't covered: whatever ended it, the check runs, and says that it couldn't look.
        catch (Exception failure) when (!cancellationToken.IsCancellationRequested)
#pragma warning restore CA1031
        {
            LookFailed(logger, "look", failure.GetType().Name);
            return new ProjectLook(PartsLookState.Failed);
        }
    }

    /// <summary>The folders a thread doesn't have as it starts, of those whose check would run: they are not covered, and never lost (AC-16).</summary>
    private async Task<ProjectCommandSet> WithAbsentAsync(ProjectCommandSet set, string workingDirectory, CancellationToken cancellationToken)
    {
        if (CommandDetector is null || PartsToCheck(set) is not { Count: > 0 } parts)
        {
            return set;
        }

        List<string> absent = [];
        foreach (PartToCheck part in parts.Where(part => part.Folder != ProjectPart.Top))
        {
            if (!await CanStartAsync(workingDirectory, part, cancellationToken).ConfigureAwait(false))
            {
                absent.Add(part.Folder);
            }
        }

        return absent.Count == 0 ? set : set.WithAbsent(absent);
    }

    /// <summary>What the card and the row say of the lines: the workflow, and where they are from.</summary>
    private static RunStepAsk AskOf(ThreadEntry entry, RunBlock run, IReadOnlyList<PartToCheck> parts)
    {
        lock (entry.Gate)
        {
            ThreadWorkflow workflow = entry.Workflow!;
            return AskOf(workflow, run.ProjectCommand, ProjectCommandSets.OriginOf(parts[0].Command.Source)) with
            {
                Folder = parts is [var only] ? only.Folder : ProjectPart.Top,
                Parts = parts.Count > 1 ? parts : [],
            };
        }
    }

    private static RunStepAsk AskOf(ThreadWorkflow workflow, string? projectCommand, ProjectCommandOrigin origin) => new(
        Text.HiddenCharacters.Replace(workflow.Definition.Name),
        new RunCommandSource(projectCommand is string named ? Text.HiddenCharacters.Replace(named) : null, workflow.From) { Origin = origin },
        workflow.From is AgentOrigin.EveryProject or AgentOrigin.BuiltIn or AgentOrigin.Saffron ? WorkflowOwner.UserOrSaffron : WorkflowOwner.Project);

    private static string LinesInput(IReadOnlyList<PartToCheck> parts)
    {
        using MemoryStream buffer = new();
        using (Utf8JsonWriter writer = new(buffer))
        {
            writer.WriteStartObject();
            writer.WriteStartArray(LinesField);
            foreach (PartToCheck part in parts)
            {
                writer.WriteStartObject();
                writer.WriteString("folder", part.Folder);
                writer.WriteString(CommandRuns.CommandField, part.Line);
                writer.WriteEndObject();
            }

            writer.WriteEndArray();
            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(buffer.ToArray());
    }

    // --- AC-13: the question

    /// <summary>What today's rules say of each folder and its line, and of all of them together.</summary>
    /// <param name="Lines">Each, in the parts' order, and whether the thread's rules let it run already: what the request's event keeps.</param>
    /// <param name="Each">What the rules say of each on its own.</param>
    private sealed record LinesEvaluation(PermissionEvaluation Whole, IReadOnlyList<CheckLinePayload> Lines, IReadOnlyList<PermissionEvaluation> Each);

    /// <summary>
    /// Each folder and line is decided by the rules a command of its own would be, with that folder as its start. One that is refused refuses them all. Only when every one is allowed is
    /// nobody asked; a rule can be kept only when each one asked about can keep its own.
    /// </summary>
    private LinesEvaluation EvaluateLines(ThreadEntry entry, PermissionRequest request, IReadOnlyList<string> granted, IReadOnlyList<PartToCheck> parts, string? commandsUnavailable, CommandFolders? folders)
    {
        List<PermissionEvaluation> each = [.. parts.Select(part =>
        {
            bool keeps = OffersThreadRule(part.Command, lastCommit: null);
            return PermissionEngine.Evaluate(
                request with { Command = part.Line }, granted, entry.Rules ?? [], commandsUnavailable, AskFolders(entry), workflowRun: true, StartOf(folders, part.Folder),
                keeps ? part.Command.Name : null, projectFolder: keeps ? part.Folder : ProjectPart.Top, gitSettingsPinned: PinsGitSettings);
        })];
        IReadOnlyList<CheckLinePayload> lines = [.. parts.Select((part, index) => new CheckLinePayload(part.Folder, part.Kind, part.Line, each[index].Outcome == PermissionOutcome.Allow))];
        PermissionEvaluation whole = each.Find(one => one.Outcome == PermissionOutcome.Deny)
            ?? each.Find(one => one is { Outcome: PermissionOutcome.Ask, Offer.Kind: not ApprovalOfferKind.ForThread })
            ?? each.Find(one => one.Outcome == PermissionOutcome.Ask)
            ?? PermissionEvaluation.Allow(PermissionBy.ThreadRule, string.Join(' ', each.Select(one => one.Rule).Distinct(StringComparer.Ordinal)));
        return new LinesEvaluation(whole, lines, each);
    }

    /// <summary>The folder a part's line starts in, resolved as an agent's is.</summary>
    private static CommandFolders? StartOf(SandboxPolicy? policy, string folder) =>
        FoldersOf(policy, policy is null || folder.Length == 0 ? null : Path.Combine(policy.WorkingDirectory, folder));

    private static CommandFolders? StartOf(CommandFolders? folders, string folder)
    {
        if (folders is null || folder.Length == 0)
        {
            return folders;
        }

        string start = Path.Combine(folders.Working, folder);
        return folders with { Start = Diagnostics.FolderPaths.Resolved(start) ?? start };
    }

    /// <summary>Each line of a stored call's input (<see cref="LinesInput"/>); null when it isn't one, or can't be read.</summary>
    private static IReadOnlyList<string>? LinesIn(string input)
    {
        try
        {
            using JsonDocument parsed = JsonDocument.Parse(input);
            return parsed.RootElement.ValueKind == JsonValueKind.Object && parsed.RootElement.TryGetProperty(LinesField, out JsonElement lines) && lines.ValueKind == JsonValueKind.Array
                ? [.. lines.EnumerateArray().Select(line => line.GetProperty(CommandRuns.CommandField).GetString()!)]
                : null;
        }
        catch (Exception unreadable) when (unreadable is JsonException or InvalidOperationException or KeyNotFoundException)
        {
            return null;
        }
    }

    /// <summary>What names each folder and line that is asked about, for the approving agent's history.</summary>
    private static IReadOnlyList<string> KeysOf(IReadOnlyList<CheckLinePayload> lines, CommandFolders? folders) =>
        folders is null ? [] : [.. lines.Where(line => !line.Allowed).Select(line => CheckerHistory.KeyOf(line.Line, StartOf(folders, line.Folder)!.Start))];

    private static IReadOnlyList<CheckLine> ShownLines(IReadOnlyList<PartToCheck> parts, IReadOnlyList<CheckLinePayload> lines, bool allowed) =>
        [.. parts.Where((_, index) => lines[index].Allowed == allowed).Select(part =>
        {
            string folder = Text.ServerText.OnOneLine(part.Folder);
            string line = CommandRules.ForDisplay(part.Line);
            return new CheckLine(folder, PartKinds.Shown(part.Kind), line, ProjectCommandSets.OriginOf(part.Command.Source)) { MayHoldCodes = folder != part.Folder || line != part.Line };
        })];

    /// <summary>Whether the request in the thread's record still holds the folders and lines its card shows: an allow counts for those and no others.</summary>
    private async Task<bool> LinesStandAsync(ThreadEntry entry, PendingApproval pending, IReadOnlyList<CheckLinePayload> lines, CancellationToken cancellationToken)
    {
        IReadOnlyList<StoredEvent> stored = await store.ReadEventsAsync(entry.Id, pending.RequestSeq + 1, 1, [EventKinds.Request], cancellationToken).ConfigureAwait(false);
        return stored is [{ } asked] && asked.Seq == pending.RequestSeq && ReadPayload(asked.PayloadJson, EventJson.Default.RequestPayload)?.Lines is { } kept && kept.SequenceEqual(lines);
    }

    [LoggerMessage(EventId = 1145, Level = LogLevel.Information, Message = "A check of {Parts} projects ended with {ExitCode}: {Passed} passed, {Lost} lost.")]
    private static partial void CheckEnded(ILogger logger, int parts, int exitCode, int passed, int lost);

    [LoggerMessage(EventId = 1146, Level = LogLevel.Warning, Message = "A check couldn't look at the thread's folder ({Step}): {Reason}.")]
    private static partial void LookFailed(ILogger logger, string step, string reason);
}
