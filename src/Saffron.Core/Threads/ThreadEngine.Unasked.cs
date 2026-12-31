using Microsoft.Extensions.Logging;
using Saffron.Contracts.Threads;
using Saffron.Core.Permissions;
using Saffron.Core.Providers;
using Saffron.Core.Storage;

namespace Saffron.Core.Threads;

/// <summary>
/// Feature 0056, AC-6 to AC-13 (ADR 0092): while the approving agent is on, reading, known builds and tests, and the project's accepted commands run without it or the user being asked.
/// It only takes a request that today's rules would ask about, after every one of them, and never gives the user a request the approving agent would have had. None of it is an
/// allowance of the thread's: those are the user's, and are shown.
/// </summary>
internal sealed partial class ThreadEngine
{
    /// <summary>What was read for one request before the thread's lock is taken: the project's line it runs, and what is known of running it unasked.</summary>
    /// <param name="Unasked">Null when nothing may run unasked: the switch is off, or it was turned on under words that didn't say so.</param>
    private sealed record Look(ProjectLine Line, UnaskedLook? Unasked);

    /// <param name="Listed">Whether the project's line it runs counts as accepted now, the last commit included: one for each line of a check of several projects, otherwise one.</param>
    private sealed record UnaskedLook(UnaskedHistory History, IReadOnlyList<bool> Listed);

    /// <summary>One request as it is decided, whenever that is: when it is made, and again while it waits for the user.</summary>
    private sealed record Asked(PermissionRequest Request, IReadOnlyList<string> Granted, string? CommandsUnavailable, RunStepAsk? RunStep, CommandFolders? Folders)
    {
        /// <summary>Its name alone: a log or an exception must never hold a command or a path.</summary>
        public override string ToString() => nameof(Asked);
    }

    /// <summary>What today's rules, and then the approving agent's, say of a request.</summary>
    /// <param name="Lines">For a check of several projects, each folder and line, and whether the thread's own rules let it run.</param>
    private readonly record struct Ruling(PermissionEvaluation Evaluation, IReadOnlyList<CheckLinePayload>? Lines = null);

    private async Task<Look> LookAsync(ThreadEntry entry, Asked asked, CancellationToken cancellationToken)
    {
        ProjectLine line = await ProjectLineOfAsync(entry, asked.Request, asked.RunStep, asked.Folders, cancellationToken).ConfigureAwait(false);
        bool isOn;
        lock (entry.Gate)
        {
            isOn = entry.Checker is { Explanation: >= CheckerExplanations.RunsUnasked };
        }

        if (!isOn || asked.Folders is not CommandFolders folders || asked.Request.Effect != ToolEffect.Runs)
        {
            return new Look(line, null);
        }

        if (CheckerModels is not null)
        {
            await CheckerModels.RefreshAsync(cancellationToken).ConfigureAwait(false);
        }

        UnaskedHistory history = await UnaskedHistoryOfAsync(entry, cancellationToken).ConfigureAwait(false);
        List<bool> listed = [];
        if (asked.RunStep is { Parts: { Count: > 0 } parts })
        {
            foreach (PartToCheck part in parts)
            {
                listed.Add(await ListedLineOfAsync(entry, part.Line, StartOf(folders, part.Folder)!, cancellationToken).ConfigureAwait(false) == ListedLine.Accepted);
            }
        }
        else if (asked.RunStep is not null)
        {
            listed.Add(await ListedLineOfAsync(entry, asked.Request.Command!, folders, cancellationToken).ConfigureAwait(false) == ListedLine.Accepted);
        }
        else
        {
            listed.Add(line.Committed);
        }

        return new Look(line, new UnaskedLook(history, listed));
    }

    /// <summary>The thread's rules for the request, and then whether it runs unasked. Under the thread's lock.</summary>
    private Ruling RulesOf(ThreadEntry entry, Asked asked, Look look)
    {
        (PermissionRequest request, IReadOnlyList<string> granted, string? commandsUnavailable, RunStepAsk? runStep, CommandFolders? folders) = asked;
        if (runStep is { Parts: { Count: > 0 } parts })
        {
            LinesEvaluation evaluated = EvaluateLines(entry, request, granted, parts, commandsUnavailable, folders);
            return new Ruling(AllRunUnasked(entry, runStep, folders, parts, evaluated, look.Unasked) ? UnaskedAs(UnaskedKind.ProjectCommand) : evaluated.Whole, evaluated.Lines);
        }

        (Projects.ProjectCommand? named, _, bool committed) = look.Line;
        PermissionEvaluation evaluation = PermissionEngine.Evaluate(
            request, granted, entry.Rules ?? [], commandsUnavailable, AskFolders(entry), workflowRun: runStep is not null, folders, committed ? named!.Name : null,
            allowances: [.. entry.Allowances], systemProgram: ProgramLookup.Resolves, projectFolder: committed ? named!.Folder : Projects.ProjectPart.Top, keepsNothing: IsShownAltered(named),
            gitSettingsPinned: PinsGitSettings);
        return new Ruling(KindOf(entry, evaluation, request.Command, runStep, folders, look.Unasked) is UnaskedKind kind ? UnaskedAs(kind) : evaluation);
    }

    /// <summary>How a stored call says that it runs a command.</summary>
    private static readonly string RunsEffect = Snake(nameof(ToolEffect.Runs));

    private static PermissionEvaluation UnaskedAs(UnaskedKind kind) => PermissionEvaluation.Allow(PermissionBy.Unasked, PermissionRules.Unasked(kind));

    /// <summary>
    /// What one command runs unasked as; null when it doesn't: never what is the user's by itself (AC-9). Only what the rules
    /// would ask about for being a command at all: never one that asks for the network, or for a skill's scripts. Under the thread's lock.
    /// </summary>
    private UnaskedKind? KindOf(ThreadEntry entry, PermissionEvaluation evaluation, string? command, RunStepAsk? runStep, CommandFolders? folders, UnaskedLook? look)
    {
        if (look is null || folders?.Below is null || command is null || !IsAskedForBeingACommand(evaluation)
            || ApprovalRouting.ReasonInItself(command, IsShownAltered(folders), NamesAskingSkill(entry, command)) is not null || !MayRunUnasked(entry, look))
        {
            return null;
        }

        string key = CheckerHistory.KeyOf(command, folders.Start);
        UnaskedKind? kind = look.Listed[0] ? UnaskedKind.ProjectCommand
            : runStep is not null ? null
            : evaluation.Offer?.Allowance switch
            {
                ThreadAllowance.Reading => UnaskedKind.Reading,
                ThreadAllowance.BuildsAndTests => UnaskedKind.BuildsAndTests,
                _ => null,
            };
        return kind is UnaskedKind one && !entry.Denials.ContainsKey(key) && MayAStep(runStep, look.History, key) && look.History.LetsRun(command, key, one) ? one : null;
    }

    /// <summary>AC-8: a check of several projects does only when every line would by itself, in its own folder. One the thread's own rules let run does. Under the thread's lock.</summary>
    private bool AllRunUnasked(ThreadEntry entry, RunStepAsk runStep, CommandFolders? folders, IReadOnlyList<PartToCheck> parts, LinesEvaluation evaluated, UnaskedLook? look) =>
        look is not null && evaluated.Whole.Outcome == PermissionOutcome.Ask
        && parts.Select((part, index) => (part, index)).All(each =>
            evaluated.Each[each.index].Outcome == PermissionOutcome.Allow
            || KindOf(entry, evaluated.Each[each.index], each.part.Line, runStep, StartOf(folders, each.part.Folder), look with { Listed = [look.Listed[each.index]] }) is not null);

    private static bool IsAskedForBeingACommand(PermissionEvaluation evaluation) =>
        evaluation is { Outcome: PermissionOutcome.Ask, Rule: PermissionRules.EveryCommand or PermissionRules.ProjectCommand or PermissionRules.WorkflowRun };

    /// <summary>AC-8: whoever wrote the repository wrote a project's workflow, so the user sees each line of it once in the thread first (R-067).</summary>
    private static bool MayAStep(RunStepAsk? runStep, UnaskedHistory history, string key) => runStep is not { Owner: WorkflowOwner.Project } || history.AllowedAsAStep(key);

    /// <summary>
    /// Whether anything may run unasked in the thread now: the switch is on, under words that said so, for the model there is now, and what was read of the user's and the approving
    /// agent's answers holds. The one place for what a thread's own state says of it. Under the thread's lock.
    /// </summary>
    private bool MayRunUnasked(ThreadEntry entry, UnaskedLook look) =>
        entry.Checker is { Explanation: >= CheckerExplanations.RunsUnasked } checker && entry.ProviderId == provider.Id.Value
        && CheckerModels?.Current is CheckerModel model && IsAgreed(entry, checker, model) && !IsOutOfDate(entry, look);

    /// <summary>The user, or the approving agent, has answered something since it was read. Under the thread's lock.</summary>
    private static bool IsOutOfDate(ThreadEntry entry, UnaskedLook? look) => look is not null && entry.LastAnswerSeq > look.History.UpTo;

    /// <summary>
    /// What the thread's stored answers say. It reads the database only when one was stored since it was last asked, and then only what is new: a plain read after a plain read costs
    /// nothing here.
    /// </summary>
    private async Task<UnaskedHistory> UnaskedHistoryOfAsync(ThreadEntry entry, CancellationToken cancellationToken)
    {
        UnaskedHistory known;
        long upTo;
        lock (entry.Gate)
        {
            (known, upTo) = (entry.Unasked, entry.LastEventSeq);
            if (entry.LastAnswerSeq <= known.UpTo)
            {
                return known;
            }
        }

        // Every event up to here was given to the store under the lock, so after this they are all in the database.
        await store.FlushAsync(cancellationToken).ConfigureAwait(false);
        IReadOnlyList<StoredEvent> events = await store.ReadEventsAfterAsync(entry.Id, known.UpTo, int.MaxValue, UnaskedHistory.Kinds, cancellationToken).ConfigureAwait(false);
        UnaskedHistory next = await known.AfterAsync(
            [.. events.Where(stored => stored.Seq <= upTo)], upTo, call => CommandsOfAsync(entry.Id, call, cancellationToken), ProgramLookup.Resolves).ConfigureAwait(false);
        lock (entry.Gate)
        {
            entry.Unasked = next.UpTo > entry.Unasked.UpTo ? next : entry.Unasked;
        }

        return next;
    }

    /// <summary>What a stored call was to run, each line of a check of several projects; none when it was no command's, and null when that isn't in its event, as for a very long one.</summary>
    private async Task<IReadOnlyList<string>?> CommandsOfAsync(string threadId, long callSeq, CancellationToken cancellationToken)
    {
        IReadOnlyList<StoredEvent> found = await store.ReadEventsAsync(threadId, callSeq + 1, 1, [EventKinds.ToolCall], cancellationToken).ConfigureAwait(false);
        ToolCallPayload? called = found is [var call] && call.Seq == callSeq ? ReadPayload(call.PayloadJson, EventJson.Default.ToolCallPayload) : null;
        return called is null ? null
            : called.Effect != RunsEffect ? []
            : called is not { Input: string input, InputTruncated: false } ? null
            : CommandRuns.CommandIn(input) is string one ? [one]
            : LinesIn(input);
    }

    /// <summary>
    /// AC-13: the user turned the switch on, or said yes to the model, so the commands that wait for them and would run unasked now do. Everything is looked at again for each, the last
    /// commit and every no included. One that the model refused or left to the user, or that they denied before, stays theirs. Never called for a model that can be used again by itself.
    /// </summary>
    private async Task SettleUnaskedAsync(ThreadEntry entry)
    {
        bool again;
        do
        {
            List<PendingApproval> waiting;
            lock (entry.Gate)
            {
                waiting = [.. entry.Pending.Where(pending => pending is { IsSaved: true, LookAgain: not null } && !IsAnsweredForGood(pending.CheckedAs))];
            }

            Dictionary<PendingApproval, Func<(PermissionEvaluation Evaluation, bool OutOfDate)>> looked = [];
#pragma warning disable CA1031 // The user turned the switch on, which is stored: a card that can't be looked at again stays, and is theirs as it was.
            try
            {
                foreach (PendingApproval pending in waiting)
                {
                    looked[pending] = await pending.LookAgain!().ConfigureAwait(false);
                }
            }
            catch (Exception failure)
            {
                NotLookedAtAgain(logger, failure.GetType().Name);
            }
#pragma warning restore CA1031

            bool outOfDate = false;
            await SettleAsync(entry, pending =>
            {
                if (!looked.TryGetValue(pending, out Func<(PermissionEvaluation Evaluation, bool OutOfDate)>? rules))
                {
                    return null;
                }

                (PermissionEvaluation evaluation, bool isOld) = rules();
                outOfDate |= isOld;
                return evaluation is { Outcome: PermissionOutcome.Allow, By: PermissionBy.Unasked } ? new SettledBy(PermissionBy.Unasked, evaluation.Rule, ToolCallDecision.RanUnasked) : null;
            }).ConfigureAwait(false);
            again = outOfDate;
        }
        while (again);
    }

    /// <summary>What a request's event says that keeps it the user's whatever they turn on.</summary>
    private static bool IsAnsweredForGood(string? outcome) =>
        outcome is CheckerOutcomes.LeftToUser or CheckerOutcomes.RefusedStep or CheckerOutcomes.RefusedBefore or CheckerOutcomes.DeniedByUser or CheckerOutcomes.NetworkDeniedByUser;

    [LoggerMessage(EventId = 1318, Level = LogLevel.Warning, Message = "What waits for the user couldn't be looked at again as the approving agent was turned on: {Reason}.")]
    private static partial void NotLookedAtAgain(ILogger logger, string reason);
}
