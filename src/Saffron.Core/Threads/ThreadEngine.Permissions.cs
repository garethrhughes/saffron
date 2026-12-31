using System.Text.Json;
using Microsoft.Extensions.Logging;
using Saffron.Contracts.Connections;
using Saffron.Contracts.Threads;
using Saffron.Contracts.Workspace;
using Saffron.Core.Bridge;
using Saffron.Core.Connections;
using Saffron.Core.Definitions;
using Saffron.Core.Diagnostics;
using Saffron.Core.Git;
using Saffron.Core.Permissions;
using Saffron.Core.Providers;
using Saffron.Core.Storage;
using Saffron.Core.Workflows;

namespace Saffron.Core.Threads;

/// <summary>
/// Slice 2b (feature 0003, sections 4 to 7 and 9): every call the runtime asks about is decided here, before it runs,
/// from the fixed rules, then the thread's rules, then the user. The call's <c>tool_call</c> and its <c>decision</c>
/// are committed before the answer is returned (section 5.1; R-025). While the user is asked the thread is
/// <c>needs_you</c> with the approval card, and no timer runs.
/// </summary>
internal sealed partial class ThreadEngine
{
    internal const string Allow = "allow";
    internal const string Deny = "deny";
    private const string ScopeOnce = "once";
    private const string ScopeAlways = "always";

    /// <summary>Feature 0031, AC-7: the user's allow that gave the thread an allowance.</summary>
    private const string ScopeThread = "thread";

    /// <summary>Feature 0031, round 2 (infosec L-6): a withdrawal's write is tried this many times before the user is told.</summary>
    private const int WithdrawalAttempts = 2;

    private Permissions.SystemPrograms? _programs;

    /// <summary>
    /// Feature 0031, round 2 (infosec L-3): where the sandbox's search path finds a reading program; by default the user's
    /// toolchain folders as they are listed now, ahead of the system's own.
    /// </summary>
    public Permissions.SystemPrograms? Programs { get; init; }

    private Permissions.SystemPrograms ProgramLookup => _programs ??= Programs ?? new Permissions.SystemPrograms(() => Toolchains?.Current ?? [], commands.Platform);

    /// <summary>Feature 0055, AC-8: whether the git a command runs can be told to read no user's settings.</summary>
    private bool PinsGitSettings => git.Availability is { PinsUserSettings: true } found && ProgramLookup.Holds(found.FoundPath, "git") && ProgramLookup.Resolves("git");

    /// <summary>The <c>request</c>'s reason, as the state's: the thread needs the user's approval.</summary>
    private const string ApprovalReason = "approval";

    /// <summary>
    /// Answers the waiting request <paramref name="requestSeq"/> (section 6.2). The decision, any rule and the change back
    /// to working are committed before the agent is given the answer.
    /// </summary>
    public async Task<AnswerResult> AnswerAsync(ThreadId thread, long requestSeq, ApprovalAnswer answer, string? note, CancellationToken cancellationToken)
    {
        lifecycle.EnsureReady();
        if (catalog.Find(thread) is not ThreadEntry entry)
        {
            return AnswerResult.NotPending;
        }

        // An allow is for the card as it is now; a Deny to the card it was before (PendingApproval.AskAnew) stands.
        bool IsAsked(PendingApproval waiting) => waiting.Card.RequestSeq == requestSeq || (answer == ApprovalAnswer.Deny && waiting.RequestSeq == requestSeq);
        PendingApproval? pending;
        lock (entry.Gate)
        {
            pending = entry.Pending.Find(IsAsked);
        }

        if (pending is null || !await pending.Saved.Task.WaitAsync(cancellationToken).ConfigureAwait(false))
        {
            // Issue #55: a request the store refused is nobody's to answer; the user can have been quicker than the store.
            return AnswerResult.NotPending;
        }

        // Feature 0051, AC-13: an allow counts only for the folders and lines the request's event holds, as the card shows them.
        bool changed = answer != ApprovalAnswer.Deny && pending.Lines is { } asked && !await LinesStandAsync(entry, pending, asked, cancellationToken).ConfigureAwait(false);
        PermissionDecision decision;
        string? notification;
        ThreadRow? row = null;
        ValueTask written;
        List<CommandRule> added = [];
        ThreadAllowance? given;
        PendingConnection? allowedTool;
        KeptConnectionDefinition? accepted;
        long[] told = [];
        string scope;
        IReadOnlyList<string> keys = pending.CommandKey is string only ? [only] : pending.LineKeys ?? [];
        bool isNo;
        long answered;
        using (entry.Enter())
        {
            if (entry.Deleted || !IsAsked(pending) || !entry.Pending.Remove(pending))
            {
                return AnswerResult.NotPending;
            }

            bool allowed = answer != ApprovalAnswer.Deny && !changed;
            string? kept = allowed || string.IsNullOrWhiteSpace(note) ? null : note;
            if (!allowed)
            {
                // Nothing is kept with a no.
            }
            else if (answer == ApprovalAnswer.AlwaysAllow && pending.Offer.Kind == ApprovalOfferKind.Exact && pending.Command is string exact)
            {
                // Section 4.3 (second review round): Always allow stores the exact command, never a prefix.
                added.Add(CommandRule.Exact(Guid.CreateVersion7(time.GetUtcNow()).ToString("N"), pending.Card.Tool, exact));
            }
            else if (answer == ApprovalAnswer.AlwaysAllow && pending.Offer.Kind == ApprovalOfferKind.ForThread
                && pending.Card.Source?.ProjectCommand is string name && pending.Command is string text)
            {
                // Feature 0023, AC-11: the project's command by name and exact text, for this thread only; feature 0051, AC-13: and by its folder.
                added.Add(CommandRule.Exact(Guid.CreateVersion7(time.GetUtcNow()).ToString("N"), CommandRules.ProjectCommandTool(name), text) with { Folder = pending.ProjectFolder });
            }
            else if (answer == ApprovalAnswer.AlwaysAllow && pending.Offer.Kind == ApprovalOfferKind.ForThread && pending.Lines is { } pairs && pending.Card.Source?.ProjectCommand is string check)
            {
                // Feature 0051, AC-13: one rule for each folder and line they were asked about, all in the one write below.
                added.AddRange(pairs.Where(line => !line.Allowed)
                    .Select(line => CommandRule.Exact(Guid.CreateVersion7(time.GetUtcNow()).ToString("N"), CommandRules.ProjectCommandTool(check), line.Line) with { Folder = line.Folder }));
            }

            // Feature 0031, AC-4: "Allow for this thread" on a card that offers an allowance gives it to the thread; on any other
            // card it is Allow once.
            given = answer == ApprovalAnswer.AllowForThread && added.Count == 0 ? pending.Offer.Allowance : null;

            // Feature 0039, AC-8 and AC-10: only what the card offered; any other allow on it is for this call alone.
            allowedTool = answer == ApprovalAnswer.AllowForThread && pending.Connection is { OffersThread: true } offered ? offered : null;
            accepted = answer == ApprovalAnswer.AlwaysAllow ? pending.Connection?.Accepts : null;
            scope = !allowed ? string.Empty : added.Count > 0 || accepted is not null ? ScopeAlways : given is not null || allowedTool is not null ? ScopeThread : ScopeOnce;

            // Feature 0024, AC-3: only "Allow with network" on a card that offers it gives that one run the network; any other
            // allow on it runs without (nothing is kept: no rule is made for a network card above). The decision says which.
            bool asksNetwork = pending.Offer.Kind == ApprovalOfferKind.Network;
            bool network = asksNetwork && answer == ApprovalAnswer.AllowWithNetwork;
            List<WriteOp> ops = [];
            StoredEvent decided = NewEvent(
                entry, EventKinds.Decision,
                Decision(
                    pending.CallId, pending.RequestSeq, allowed ? Allow : Deny, changed ? PermissionBy.Fixed : PermissionBy.User, changed ? PermissionRules.LinesChanged : added.Count > 0 ? string.Join(' ', added.Select(rule => rule.Id)) : (given is ThreadAllowance named ? PermissionRules.Allowance(named) : allowedTool is not null ? PermissionRules.ConnectionAllowance : accepted is not null ? PermissionRules.ConnectionAllowed : null),
                    allowed ? scope : null, kept, asksNetwork ? network : null, isCommand: !changed && (pending is { Command: not null, Connection: null } || pending.Lines is not null), pending.CommandKey, pending.LineKeys, isStep: pending.Card.Workflow is not null),
                stepExecutionId: null, refSeq: pending.CallSeq);
            ops.Add(new AppendEvent(decided));
            // Infosec N3: a rule joins the thread's set only once its write has succeeded (below).
            ops.AddRange(added.Select(rule => new AddPermissionRule(new PermissionRuleRecord(entry.Id, rule, time.GetUtcNow(), decided.Seq))));

            if (given is ThreadAllowance giving)
            {
                // Feature 0031, AC-7: the event names the allowance only; it joins the thread's set once written (below).
                ops.Add(new AppendEvent(NewEvent(entry, EventKinds.AllowanceGiven, AllowanceEvent(giving), stepExecutionId: null)));
                ops.Add(new GiveThreadAllowance(entry.Id, giving, time.GetUtcNow(), decided.Seq));
            }

            if (allowedTool is not null)
            {
                ops.Add(new AppendEvent(NewEvent(entry, EventKinds.AllowanceGiven, AllowanceEvent(allowedTool.Key), stepExecutionId: null)));
                ops.Add(new GiveConnectionAllowance(entry.Id, allowedTool.Key, allowedTool.Definition, time.GetUtcNow(), decided.Seq));
            }

            if (allowed && pending.Connection is { AfterCutOff: true } repeated)
            {
                // Feature 0039, AC-18: the card told the user that the earlier call may have taken effect, and they went on.
                told = [.. entry.CutOffConnectionCalls.Where(cut => cut.Value == repeated.Key).Select(cut => cut.Key)];
                ops.AddRange(told.Select(seq => new ForgetConnectionCall(entry.Id, seq)));
            }

            isNo = (!allowed && !changed) || (asksNetwork && !network);
            answered = decided.Seq;
            if (isNo)
            {
                // The checker's answer to another request, on its way now, was given without this no.
                entry.UserDenials++;
                DenialInMemory denial = new(answered, UnaskedHistory.ProgramsOf(pending.Command is string one ? [one] : pending.Lines?.Select(line => line.Line).ToList()));
                foreach (string key in keys)
                {
                    entry.Denials[key] = denial;
                }
            }

            decision = allowed ? new PermissionAllowed { Network = network } : new PermissionDenied(changed ? PermissionMessages.NotRecorded : PermissionMessages.UserDenied(kept));
            if (network)
            {
                entry.Networked.Add(pending.CallId);
            }

            if (!allowed)
            {
                entry.DeniedTails[pending.CallId] = changed ? PermissionMessages.NotRecorded : kept is null ? "Denied by you" : "Denied: " + Commands.OutputText.Plain(kept.Split('\n', 2)[0].TrimEnd('\r'));
            }

            ToolCallDecision decidedBy = changed ? ToolCallDecision.None : !allowed ? ToolCallDecision.DeniedByYou
                : added.Count > 0 ? (pending.Offer.Kind == ApprovalOfferKind.ForThread ? ToolCallDecision.AllowedForThread : ToolCallDecision.AlwaysAllowed)
                : accepted is not null ? ToolCallDecision.AlwaysAllowed
                : given is not null || allowedTool is not null ? ToolCallDecision.AllowedByThreadAllowance
                : ToolCallDecision.AllowedOnce;
            entry.Decisions[pending.CallId] = decidedBy;
            PostWaitingRow(entry, pending.CallSeq, allowed ? ToolCallStatus.Running : ToolCallStatus.Denied, allowed ? null : entry.DeniedTails[pending.CallId], decidedBy, network);
            row = BackToWorkingIfNoneWait(entry, ops);
            notification = TakeNotificationIfNoneWait(entry);
            PostCard(entry);
            written = QueueOrFail(new WriteCommand(ops, Flush: true, entry.Id));
        }

        if (row is not null)
        {
            catalog.RowChanged(entry);
        }

        try
        {
            await written.ConfigureAwait(false);
        }
        catch
        {
            // Review fixes B (reviewer 5, F6): the request is already off the thread, so nothing else would ever answer it.
            // An answer that is not durable is not given: the call is denied, and the failure goes back to the caller.
            Withdraw(entry, notification);
            pending.Answer.TrySetResult(new PermissionDenied(PermissionMessages.NotRecorded));
            throw;
        }

        if (!isNo && !changed)
        {
            using (entry.Enter())
            {
                foreach (string key in keys.Where(key => entry.Denials.TryGetValue(key, out DenialInMemory? no) && no.Seq < answered))
                {
                    entry.Denials.Remove(key);
                }
            }
        }

        if (added.Count > 0)
        {
            using (entry.Enter())
            {
                (entry.Rules ??= []).AddRange(added);
            }
        }

        if (given is ThreadAllowance held)
        {
            using (entry.Enter())
            {
                bool wasNotSaved = entry.AllowancesNotSaved.Remove(held);
                if (entry.Allowances.Add(held) || wasNotSaved)
                {
                    Post(entry, new ComposerChanged(Composer(entry)));
                }
            }

            AllowanceGiven(logger, held);
        }

        if (allowedTool is not null || told.Length > 0)
        {
            using (entry.Enter())
            {
                Array.ForEach(told, seq => entry.CutOffConnectionCalls.Remove(seq));
                if (allowedTool is not null)
                {
                    entry.ConnectionAllowances[allowedTool.Key] = allowedTool.Definition;
                    entry.ConnectionAllowancesNotSaved.Remove(allowedTool.Key);
                    Post(entry, new ComposerChanged(Composer(entry)));
                }
            }
        }

        if (accepted is not null)
        {
            // Not in the write above: whether it still counts is decided there, on the file as it is now (feature 0040, AC-29).
            try
            {
                await _seenTools.AcceptedAsync(accepted, token => ConnectionDefinitions!.ReadAsync(accepted.Key.Connection.ProjectId, token)).ConfigureAwait(false);
            }
            catch
            {
                // The answer is stored and the request is off the thread, so nothing else would ever answer the call.
                Withdraw(entry, notification);
                pending.Answer.TrySetResult(decision);
                throw;
            }
        }

        Withdraw(entry, notification);
        long waited = (long)time.GetElapsedTime(pending.AskedAt).TotalMilliseconds;
        bool noted = !string.IsNullOrWhiteSpace(note) && answer == ApprovalAnswer.Deny;
        PermissionAnswered(logger, decision is PermissionAllowed ? Allow : Deny, changed ? PermissionBy.Fixed : PermissionBy.User, scope, waited, noted);
        foreach (CommandRule rule in added)
        {
            RuleAdded(logger, rule.Kind == CommandMatchKind.Prefix ? "prefix" : "exact", rule.Words?.Count ?? 0);
        }

        pending.Answer.TrySetResult(decision);
        if (given is not null || allowedTool is not null)
        {
            await SettleAsync(entry, waiting => CoveredBy(entry, waiting)).ConfigureAwait(false);
        }

        return AnswerResult.Accepted;
    }

    /// <summary>
    /// Feature 0031, round 2 (reviewer R6): once an allowance is given, the thread's other waiting commands it now covers are
    /// decided by it, as they would have been had they come after it: each was offered an allowance, so every rule before
    /// the allowances had already let it through. So are those that run unasked, once the user turns the approving agent on (feature 0056, AC-13). Nothing is given to an agent before its decision is written. A request whose own
    /// write is still on its way is left: it settles itself here once it is saved, and is never decided if the store refuses it (issue #55).
    /// Nothing is settled for a turn that is stopping: its end decides what still waits.
    /// </summary>
    /// <param name="settles">What lets a waiting request through now, or null; called under the thread's lock.</param>
    private async Task SettleAsync(ThreadEntry entry, Func<PendingApproval, SettledBy?> settles)
    {
        List<(PendingApproval Waiting, SettledBy By)> settled;
        ThreadRow? row;
        string? notification;
        ValueTask written;
        using (entry.Enter())
        {
            settled = entry.Deleted || entry.Turn is not { Reason: StopReason.None } ? [] : [.. entry.Pending.Where(waiting => waiting.IsSaved).Select(waiting => (waiting, settles(waiting)!)).Where(let => let.Item2 is not null)];
            if (settled.Count == 0)
            {
                return;
            }

            List<WriteOp> ops = [];
            foreach ((PendingApproval waiting, SettledBy by) in settled)
            {
                entry.Pending.Remove(waiting);
                ops.Add(new AppendEvent(NewEvent(
                    entry, EventKinds.Decision, Decision(waiting.CallId, waiting.RequestSeq, Allow, by.By, by.Rule, null, null), stepExecutionId: null, refSeq: waiting.CallSeq)));
                entry.Decisions[waiting.CallId] = by.Shown;
                PostWaitingRow(entry, waiting.CallSeq, ToolCallStatus.Running, tail: null, by.Shown);
            }

            row = BackToWorkingIfNoneWait(entry, ops);
            notification = TakeNotificationIfNoneWait(entry);
            PostCard(entry);
            written = QueueOrFail(new WriteCommand(ops, Flush: true, entry.Id));
        }

        if (row is not null)
        {
            catalog.RowChanged(entry);
        }

        PermissionDecision answer = new PermissionAllowed();
        try
        {
            await written.ConfigureAwait(false);
        }
#pragma warning disable CA1031 // The requests are off the thread, so nothing else would ever answer them: whatever was thrown, they are denied.
        catch (Exception failure)
#pragma warning restore CA1031
        {
            LogNotWritten(failure);
            answer = new PermissionDenied(PermissionMessages.NotRecorded);
        }

        Withdraw(entry, notification);
        foreach ((PendingApproval waiting, SettledBy by) in settled)
        {
            string loggedTool = ToolNames.ForLog(waiting.Card.Tool, provider.KnownToolNames);
            PermissionDecidedByRule(logger, loggedTool, waiting.Effect, by.Rule, answer is PermissionAllowed ? Allow : Deny);

            waiting.Answer.TrySetResult(answer);
        }
    }

    /// <summary>What let a request through while it waited for the user.</summary>
    /// <param name="By">One of <see cref="PermissionBy"/>.</param>
    private sealed record SettledBy(string By, string Rule, ToolCallDecision Shown);

    /// <summary>The thread's allowance that covers a waiting request now; null for none. Called under the thread's lock.</summary>
    private static SettledBy? CoveredBy(ThreadEntry entry, PendingApproval waiting) =>
        AllowanceOver(entry, waiting) is string rule ? new SettledBy(PermissionBy.ThreadAllowance, rule, ToolCallDecision.AllowedByThreadAllowance) : null;

    private static string? AllowanceOver(ThreadEntry entry, PendingApproval waiting) =>
        waiting.Offer.Allowance is ThreadAllowance needed && CommandAllowances.Covers(entry.Allowances, needed) ? PermissionRules.Allowance(needed)
        : waiting.Connection is { OffersThread: true, AfterCutOff: false } asked && IsAllowedInThread(entry, asked.Key, asked.Definition) ? PermissionRules.ConnectionAllowance
        : null;

    /// <summary>
    /// Feature 0031, AC-6 and AC-7: withdraws a thread allowance. It is taken from the thread's set at once, so the next command
    /// is decided without it; the event naming it and the store's row follow in one write. Round 2 (infosec L-6): a write that
    /// fails is tried again at once; if it still fails, the allowance stays withdrawn in memory, the thread's composer state
    /// lists it as not saved, and false is returned; withdrawing it again tries the write again.
    /// </summary>
    public async Task<bool> WithdrawAllowanceAsync(ThreadId thread, ThreadAllowance allowance, CancellationToken cancellationToken)
    {
        lifecycle.EnsureReady();
        if (catalog.Find(thread) is not ThreadEntry entry)
        {
            return false;
        }

        using (entry.Enter())
        {
            if (entry.Deleted || (!entry.Allowances.Remove(allowance) && !entry.AllowancesNotSaved.Contains(allowance)))
            {
                return false;
            }

            Post(entry, new ComposerChanged(Composer(entry)));
        }

        for (int attempt = 0; attempt < WithdrawalAttempts; attempt++)
        {
            if (await WriteWithdrawalAsync(entry, AllowanceEvent(allowance), new WithdrawThreadAllowance(entry.Id, allowance)).ConfigureAwait(false))
            {
                using (entry.Enter())
                {
                    if (entry.AllowancesNotSaved.Remove(allowance))
                    {
                        Post(entry, new ComposerChanged(Composer(entry)));
                    }
                }

                AllowanceWithdrawn(logger, allowance);
                return true;
            }
        }

        using (entry.Enter())
        {
            if (!entry.Allowances.Contains(allowance) && entry.AllowancesNotSaved.Add(allowance))
            {
                Post(entry, new ComposerChanged(Composer(entry)));
            }
        }

        AllowanceWithdrawalNotSaved(logger, allowance);
        return false;
    }

    /// <summary>One try at writing a withdrawal: its event and the row's removal. False when the store did not take it.</summary>
    private async Task<bool> WriteWithdrawalAsync(ThreadEntry entry, string withdrawn, WriteOp row)
    {
        ValueTask written;
        using (entry.Enter())
        {
            if (entry.Deleted)
            {
                // The thread's rows go with it.
                return true;
            }

            written = Queue(new WriteCommand(
                [new AppendEvent(NewEvent(entry, EventKinds.AllowanceWithdrawn, withdrawn, stepExecutionId: null)), row],
                Flush: true, entry.Id));
        }

        try
        {
            await written.ConfigureAwait(false);
            return true;
        }
        catch (Exception failure) when (failure is StoreWriteException or InvalidOperationException or System.Threading.Channels.ChannelClosedException)
        {
            StoreWriteFailed(logger, (failure as StoreWriteException)?.ResultCode ?? 0);
            return false;
        }
    }

    /// <summary>
    /// Feature 0031, round 2 (infosec L-4): the folder a command starts in, for its card, when an earlier <c>cd</c> left it
    /// somewhere other than the working folder: relative to the working folder when inside it, drawn safe; null otherwise.
    /// </summary>
    private static string? StartFolderOf(CommandFolders? folders)
    {
        if (folders is null || string.Equals(folders.Start, folders.Working, StringComparison.Ordinal))
        {
            return null;
        }

        return CommandRules.FolderForDisplay(folders.Below ?? folders.Start);
    }

    private static string AllowanceEvent(ConnectionToolKey key) =>
        JsonSerializer.Serialize(new AllowancePayload(PermissionRules.ConnectionAllowanceName) { Connection = key.Connection.Id, Scope = ConnectionScope.OfEvent(key.Connection) }, EventJson.Default.AllowancePayload);

    private static string AllowanceEvent(ThreadAllowance allowance) =>
        JsonSerializer.Serialize(new AllowancePayload(PermissionRules.AllowanceName(allowance)), EventJson.Default.AllowancePayload);

    /// <summary>Section 5.1: the call's row is found or made, the call decided by rule or the user asked, and the answer returned once durable.</summary>
    /// <param name="runStep">For a workflow's <c>run</c> step (feature 0016, section 6): what its card names; null for an agent's call.</param>
    private async ValueTask<PermissionDecision> DecideAsync(
        ThreadEntry entry, ActiveTurn turn, IReadOnlyList<string> granted, string stepExecutionId, PermissionRequest request, CancellationToken cancellationToken, string? commandsUnavailable = null,
        RunStepAsk? runStep = null, CommandFolders? folders = null)
    {
        ArgumentNullException.ThrowIfNull(request);
        string loggedTool = ToolNames.ForLog(request.Tool, provider.KnownToolNames);
        bool known;
        lock (entry.Gate)
        {
            known = entry.OpenCalls.ContainsKey(request.CallId);
        }

        // A large input goes to a blob before the event that names it is queued (feature 0002, section 4.3).
        BlobWrite? blob = known ? null : WriteBlob(entry, request.InputJson);

        Checking? checking = null;
        string? outcome = null;
        PendingApproval? pending = null;
        PermissionEvaluation evaluation;
        IReadOnlyList<CheckLinePayload>? lines = null;
        OwedNotification owed = default;
        ThreadRow? row = null;
        bool moved = false;
        Asked inHand = new(request, granted, commandsUnavailable, runStep, folders);
        Look look;
        ThreadCheckerRecord? switchedAs;
        try
        {
        Again:
            // Feature 0056, AC-12: looked at again from the start when what let it run unasked, or what was read for that, no longer holds: it then goes to the approving agent, or to
            // the user.
            lock (entry.Gate)
            {
                switchedAs = entry.Checker;
            }

            look = await LookAsync(entry, inHand, cancellationToken).ConfigureAwait(false);
            bool ranUnasked = false;
            checking = await CheckFirstAsync(
                entry, turn, stepExecutionId, request, runStep, folders,
                ops =>
                {
                    PermissionEvaluation first = Rules();
                    ranUnasked = first.By == PermissionBy.Unasked;
                    if (first.Outcome == PermissionOutcome.Ask)
                    {
                        Opened(ops);
                    }

                    return first;
                },
                cancellationToken).ConfigureAwait(false);
            if (ranUnasked && Signals.BeforeUnasked is { } before)
            {
                await before().ConfigureAwait(false);
            }

            if (checking is not null)
            {
                // What the last commit lists may have changed while it decided. What it was asked about is its to answer, so nothing of that runs unasked any more.
                try
                {
                    look = new Look(await ProjectLineOfAsync(entry, request, runStep, folders, cancellationToken).ConfigureAwait(false), null);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested && !turn.Token.IsCancellationRequested)
                {
                    // The runtime gave up after the answer: as when it does before it (CheckFirstAsync).
                    outcome = CheckerOutcomes.GaveUp;
                    await ExpireCheckAsync(entry, turn, stepExecutionId, request.CallId).ConfigureAwait(false);
                    throw;
                }
            }

            PermissionEvaluation Rules()
            {
                (PermissionEvaluation ruled, lines) = RulesOf(entry, inHand, look);
                return ruled;
            }

            OpenToolCall Opened(List<WriteOp> ops)
            {
                (Projects.ProjectCommand? named, _, bool committed) = look.Line;

                // Feature 0034, AC-9: a run step's row says where its project command came from; review round 2, suggestion 8: so does
                // an agent's call of a listed line that is the project's command, as its card does.
                ProjectCommandOrigin? origin = runStep is not null
                    ? runStep is { HasOneOrigin: true, Source: { ProjectCommand: not null } from } ? from.Origin : null
                    : committed ? Projects.ProjectCommandSets.OriginOf(named!.Source) : null;
                string? commandName = origin is null ? null : runStep is not null ? runStep.Source?.ProjectCommand : Text.HiddenCharacters.Replace(named!.Name);
                OpenToolCall call = entry.OpenCalls.TryGetValue(request.CallId, out OpenToolCall? open) ? open : OpenCallFromRequest(entry, stepExecutionId, request, blob, ops, origin, commandName);
                if (origin is not null && call.Origin is null)
                {
                    // An agent's call was opened as the provider reported it, before Saffron knew whose line it runs; its result keeps it.
                    call = call with { Origin = origin, CommandName = commandName };
                    entry.OpenCalls[request.CallId] = call;
                }

                return call;
            }

            ValueTask written;
            using (entry.Enter())
            {
                if (entry.Turn != turn || turn.Token.IsCancellationRequested || entry.Deleted)
                {
                    // The turn is over or ending: nothing is decided for it, and nothing runs.
                    outcome = CheckerOutcomes.Stopped;
                    return new PermissionDenied(PermissionMessages.Stopped);
                }

                evaluation = Rules();
                if (checking is null && evaluation.Outcome == PermissionOutcome.Ask && (ranUnasked || IsOutOfDate(entry, look.Unasked)))
                {
                    goto Again;
                }

                List<WriteOp> ops = [];
                OpenToolCall call = Opened(ops);
                (Projects.ProjectCommand? named, LastCommit? lastCommit, bool committed) = look.Line;

                // Feature 0026, AC-4 (round 2): an agent's call of a listed line is the project's command, as a run step's is; round 3:
                // only while the last commit lists it, or it is asked as an ordinary command (a run step's, every time).
                RunCommandSource? source = runStep?.Source
                    ?? (committed ? new RunCommandSource(Text.HiddenCharacters.Replace(named!.Name), AgentOrigin.Project) { Origin = Projects.ProjectCommandSets.OriginOf(named.Source) } : null);
                outcome = checking is null ? null : Settled(entry, checking, evaluation);
                if (outcome is CheckerOutcomes.Allowed or CheckerOutcomes.Refused)
                {
                    DecideByChecker(entry, request, call, evaluation, checking!, outcome == CheckerOutcomes.Allowed, stepExecutionId, ops);
                }
                else if (evaluation.Outcome == PermissionOutcome.Ask)
                {
                    entry.CheckerNotes.Remove(request.CallId);
                    (IReadOnlyList<string>? sites, string? noSites) = SitesAskedFor(request, evaluation);
                    CheckerCardNote? note = CardNoteOf(entry, outcome, checking);
                    StoredEvent asked = NewEvent(
                        entry, EventKinds.Request,
                        JsonSerializer.Serialize(
                            new RequestPayload(request.CallId, request.Tool, ApprovalReason, evaluation.Rule, Snake(evaluation.Offer!.Kind.ToString()), evaluation.Offer.Words)
                            {
                                Allowance = evaluation.Offer.Allowance is ThreadAllowance offered ? PermissionRules.AllowanceName(offered) : null,
                                Checker = outcome ?? NotLookedTo(entry, runStep),
                                CheckerReason = note?.Reason,
                                CheckerModel = IsAnswered(outcome) ? checking!.AnsweredBy : CommandRules.ReasonForDisplay(note?.Model),
                                Sites = sites,
                                NoSites = noSites,
                                Lines = lines,
                            },
                            EventJson.Default.RequestPayload),
                        stepExecutionId, refSeq: call.Seq);
                    string input = request.Command is string asks ? CommandRules.ForDisplay(asks) : Text.ServerText.OnOneLine(request.Target);
                    ApprovalCard card = new(
                        asked.Seq, call.Seq, request.Tool, call.Kind, input, CommandRules.ReasonForDisplay(request.Reason),
                        CardSentence(evaluation, listedLine: runStep is null && committed, IsShownAltered(named), lastCommit),
                        evaluation.Offer!.Kind, OfferLabel: null, MoreWaiting: 0, runStep?.Workflow, source, evaluation.Offer.Allowance, StartFolderOf(folders))
                    {
                        Checker = note,
                        Sites = sites ?? (noSites is null ? null : []),

                        // Drawn letter for letter, what looks like a code in it is the command's own.
                        InputMayHoldCodes = input != (request.Command ?? request.Target),
                        Lines = lines is null ? [] : ShownLines(runStep!.Parts, lines, allowed: false),
                        LinesAllowedBefore = lines is null ? [] : ShownLines(runStep!.Parts, lines, allowed: true),
                        ReachesAbstractSockets = evaluation.Rule == PermissionRules.Network && !commands.NetworkRunsScopeAbstractSockets,
                    };
                    pending = new PendingApproval(asked.Seq, call.Seq, request.CallId, card, evaluation.Offer, request.Command, time.GetTimestamp(), request.Effect, folders is null || lines is not null ? null : KeyOf(request, folders))
                    {
                        Lines = lines,
                        LineKeys = lines is null ? null : KeysOf(lines, folders),
                        ProjectFolder = committed ? named!.Folder : Projects.ProjectPart.Top,
                        CheckedAs = outcome ?? NotLookedTo(entry, runStep),
                        LookAgain = request.Effect != ToolEffect.Runs ? null : async () =>
                        {
                            Look later = await LookAsync(entry, inHand, turn.Token).ConfigureAwait(false);
                            return () => (RulesOf(entry, inHand, later).Evaluation, IsOutOfDate(entry, later.Unasked));
                        },
                    };
                    (row, owed, moved) = AskUser(entry, pending, asked, ops);
                }
                else
                {
                    bool allowed = evaluation.Outcome == PermissionOutcome.Allow;
                    if (entry.CheckerNotes.Remove(request.CallId))
                    {
                        RepostOpenRow(entry, request.CallId);
                    }

                    ops.Add(new AppendEvent(NewEvent(entry, EventKinds.Decision, Decision(request.CallId, null, allowed ? Allow : Deny, evaluation.By!, evaluation.Rule, null, null), stepExecutionId, refSeq: call.Seq)));
                    if (!allowed)
                    {
                        // DQ-58: every no that is not the user's is a fixed rule's, and its row says refused.
                        entry.DeniedTails[request.CallId] = evaluation.Message!;
                        if (evaluation.Rule != PermissionRules.SandboxUnavailable)
                        {
                            // Its own lines, over any the sandbox's check left: that is not what refused it.
                            _ = entry.SaffronSays.Remove(request.CallId);
                            if (Commands.RefusalLines.ForRule(evaluation.Rule, evaluation.GitCause) is WhyLines why)
                            {
                                entry.SaffronSays[request.CallId] = new RowWords(evaluation.Message!, why, new WhyOpened(evaluation.Message!, Commands.RefusalLines.ApartForRule(evaluation.Rule)));
                            }
                        }

                        entry.Refused.Add(request.CallId);
                    }
                    else if (evaluation.By == PermissionBy.Unasked)
                    {
                        // Feature 0056, AC-11: its row says that nobody was asked.
                        entry.Decisions[request.CallId] = ToolCallDecision.RanUnasked;
                    }
                    else if (evaluation.By == PermissionBy.ThreadAllowance)
                    {
                        // Feature 0031, AC-4: its row reads "allowed for this thread".
                        entry.Decisions[request.CallId] = ToolCallDecision.AllowedByThreadAllowance;
                    }
                    else if (evaluation.By == PermissionBy.ThreadRule)
                    {
                        // DQ-41: a rule the user made with Always allow; feature 0023, AC-11: or with Allow for this thread.
                        entry.Decisions[request.CallId] = source?.ProjectCommand is not null ? ToolCallDecision.AllowedForThread : ToolCallDecision.AlwaysAllowed;
                    }
                }

                written = Queue(new WriteCommand(ops, Flush: true, entry.Id));
            }

            if (row is not null)
            {
                catalog.RowChanged(entry);
            }

            await written.ConfigureAwait(false);
        }
        catch when (pending is not null)
        {
            // From the moment the request waits: whatever stops its write, handed over or on its way, nobody is left waiting for it.
            await TakeBackRequestAsync(entry, turn, pending, owed, moved).ConfigureAwait(false);
            throw;
        }
        catch when (outcome is CheckerOutcomes.Allowed or CheckerOutcomes.Refused)
        {
            // AC-12: an answer that isn't stored lets nothing run, and its row doesn't say that it did.
            TakeBackAnswer(entry, turn, request.CallId);
            throw;
        }
        finally
        {
            if (checking is not null)
            {
                // The next request is looked at once this one's decision, or its request to the user, is in the database.
                checking.Leave();
                LogCheck(entry, checking, outcome ?? CheckerOutcomes.Failed);
            }
        }

        if (pending is not null && !pending.Saved.TrySetResult(true))
        {
            await WriteClosedAsync(entry, pending, stepExecutionId).ConfigureAwait(false);
        }

        if (outcome is CheckerOutcomes.Allowed)
        {
            return new PermissionAllowed { NamedHosts = checking!.Hosts.Count > 0 ? checking.Hosts : null };
        }

        if (outcome is CheckerOutcomes.Refused)
        {
            return new PermissionDenied(PermissionMessages.CheckerRefused(checking!.Reason!));
        }

        if (pending is null)
        {
            bool allowed = evaluation.Outcome == PermissionOutcome.Allow;
            PermissionDecidedByRule(logger, loggedTool, request.Effect, evaluation.By == PermissionBy.ThreadRule ? PermissionBy.ThreadRule : evaluation.Rule, allowed ? Allow : Deny);
            return allowed ? new PermissionAllowed() : new PermissionDenied(evaluation.Message!);
        }

        PermissionRequested(logger, loggedTool, evaluation.Rule, pending.Offer.Kind);
        if (pending.Offer.Allowance is not null)
        {
            // An allowance given while this request was being saved passed it over.
            await SettleAsync(entry, waiting => CoveredBy(entry, waiting)).ConfigureAwait(false);
        }

        bool turnedOn;
        lock (entry.Gate)
        {
            turnedOn = entry.Checker is not null && !ReferenceEquals(entry.Checker, switchedAs);
        }

        if (turnedOn)
        {
            // Feature 0056, AC-13: so did the user's yes to the approving agent.
            await SettleUnaskedAsync(entry).ConfigureAwait(false);
        }

        await NotifyAsync(entry, owed).ConfigureAwait(false);
        return await WaitForAnswerAsync(entry, turn, pending, stepExecutionId, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>The project's command that a request runs, and whether it is offered the thread's rule: what the card, the row and the rules go by.</summary>
    private readonly record struct ProjectLine(Projects.ProjectCommand? Named, LastCommit? Commit, bool Committed);

    private async Task<ProjectLine> ProjectLineOfAsync(ThreadEntry entry, PermissionRequest request, RunStepAsk? runStep, CommandFolders? folders, CancellationToken cancellationToken)
    {
        // Feature 0034, AC-6: only a listed project command can earn a thread rule; feature 0026, round 3 (infosec R2-1): one
        // from the project's file only while the last commit lists it too.
        // Review round 2, Minor 5: of the listed commands whose line an agent's call runs, the first that can be offered the
        // thread rule, or else the first.
        if (runStep is { Parts.Count: > 0 })
        {
            // Feature 0051, AC-13: each of its lines is decided on its own (EvaluateLines).
            return default;
        }

        IReadOnlyList<Projects.ProjectCommand> candidates = runStep is null
            ? ListedCommandsOf(entry, request, folders)
            : ListedByName(entry, runStep.Source.ProjectCommand, runStep.Folder) is Projects.ProjectCommand byName ? [byName] : [];
        Projects.ProjectCommand? named = candidates.Count > 0 ? candidates[0] : null;
        LastCommit? lastCommit = null;
        bool committed = false;
        foreach (Projects.ProjectCommand candidate in candidates)
        {
            LastCommit? candidateCommit = candidate.Source == Projects.ProjectCommandSource.Repository && request.Command is string line
                ? await LastCommitOfAsync(entry, candidate.Name, line, cancellationToken).ConfigureAwait(false)
                : null;
            if (OffersThreadRule(candidate, candidateCommit))
            {
                (named, lastCommit, committed) = (candidate, candidateCommit, true);
                break;
            }

            if (ReferenceEquals(candidate, named))
            {
                lastCommit = candidateCommit;
            }
        }

        return new ProjectLine(named, lastCommit, committed);
    }

    /// <summary>
    /// <paramref name="pending"/> waits for the user from here on: its request event, the thread's state, the notification, the row and the card.
    /// Called under the thread's lock; what it adds to <paramref name="ops"/> is written in one command.
    /// </summary>
    /// <returns>The thread's row when its state changed, the notification owed, and whether this request is what moved the thread.</returns>
    private (ThreadRow? Row, OwedNotification Owed, bool Moved) AskUser(ThreadEntry entry, PendingApproval pending, StoredEvent asked, List<WriteOp> ops)
    {
        ThreadRow? row = null;
        ops.Add(new AppendEvent(asked));
        entry.Pending.Add(pending);
        if (entry.State != ThreadState.NeedsYou)
        {
            ops.Add(new AppendEvent(NewEvent(entry, EventKinds.StateChanged, StateChanged(entry.State, ThreadState.NeedsYou, ThreadStateReason.Approval), stepExecutionId: null)));
            ops.Add(new UpdateThreadState(entry.Id, ThreadState.NeedsYou, ThreadStateReason.Approval, time.GetUtcNow()));
            entry.State = ThreadState.NeedsYou;
            entry.Reason = ThreadStateReason.Approval;
            Post(entry, new HeaderChanged(Header(entry)));
            Post(entry, new ComposerChanged(Composer(entry)));
            row = entry.Row;
        }

        OwedNotification owed = OweNotification(entry);
        PostWaitingRow(entry, pending.CallSeq, ToolCallStatus.WaitingForYou, tail: null);
        PostCard(entry);
        return (row, owed, Moved: row is not null);
    }

    /// <summary>The command's row reads denied, and says that Saffron couldn't save its request. Under the thread's lock.</summary>
    private static void SayNotSaved(ThreadEntry entry, string callId, long callSeq)
    {
        WhyLines lines = Commands.RefusalLines.RequestNotSaved;
        RowWords words = new(PermissionMessages.RequestNotSaved, lines, new WhyOpened(PermissionMessages.RequestNotSaved, lines.Second));
        entry.SaffronSays[callId] = words;
        PostWaitingRow(entry, callSeq, ToolCallStatus.Denied, words.Whole, says: words);
    }

    /// <summary>
    /// Issue #55: a request the store refused waits for nobody. The caller's exception ends the agent's call, so nothing runs; here
    /// its card goes, its row reads denied, and the thread works on unless another request still waits. No decision is written for it, as
    /// the log holds no request.
    /// </summary>
    /// <param name="moved">This request is what moved the thread to <c>needs_you</c>: the store refused that change with it, so nothing is written to undo it.</param>
    private async Task TakeBackRequestAsync(ThreadEntry entry, ActiveTurn turn, PendingApproval refused, OwedNotification owed, bool moved)
    {
        ThreadRow? row = null;
        ValueTask written = ValueTask.CompletedTask;
        using (entry.Enter())
        {
            entry.Pending.Remove(refused);

            // Once its turn is over the thread's state and rows are the end's, or the next turn's: a gate can be asking by now.
            if (entry.Turn == turn)
            {
                SayNotSaved(entry, refused.CallId, refused.CallSeq);
                List<WriteOp> ops = [];
                row = BackToWorkingIfNoneWait(entry, ops);
                PostCard(entry);
                if (row is not null && !moved)
                {
                    written = Queue(new WriteCommand(ops, Flush: true, entry.Id));
                }
            }

            owed = PutBackNotification(entry, owed);
        }

        refused.Saved.TrySetResult(false);
        Signals.RequestTakenBack?.Invoke();
        DropNotification(entry, owed);
        if (row is not null)
        {
            catalog.RowChanged(entry);
        }

        try
        {
            await written.ConfigureAwait(false);
        }
        catch (Exception failure) when (failure is StoreWriteException or InvalidOperationException or System.Threading.Channels.ChannelClosedException)
        {
            // The caller is already told of the write before it.
            StoreWriteFailed(logger, (failure as StoreWriteException)?.ResultCode ?? 0);
        }
    }

    /// <summary>
    /// The turn ended while the request was being saved, so its end wrote no decision for it (<see cref="CloseWaitingRequests"/>): the store
    /// has the request now, and is given the decision after it. The agent's answer was given at the end.
    /// </summary>
    private async Task WriteClosedAsync(ThreadEntry entry, PendingApproval closed, string stepExecutionId)
    {
#pragma warning disable CA1031 // The turn is over and its call answered: a decision that cannot be written is logged, and nothing waits on it.
        try
        {
            ValueTask written;
            using (entry.Enter())
            {
                written = entry.Deleted || closed.ClosedBy is not string by
                    ? ValueTask.CompletedTask
                    : Queue(new WriteCommand(
                        [new AppendEvent(NewEvent(entry, EventKinds.Decision, Decision(closed.CallId, closed.RequestSeq, Deny, by, null, null, null), stepExecutionId, refSeq: closed.CallSeq))], Flush: true, entry.Id));
            }

            await written.ConfigureAwait(false);
        }
        catch (Exception failure)
        {
            LogNotWritten(failure);
        }
#pragma warning restore CA1031
    }

    /// <summary>
    /// Feature 0026, AC-4 (round 2, extending ADR 0067 point 6): the thread's listed project commands whose line an agent's
    /// run tool call runs byte for byte, in the copy's order (feature 0034: more than one name can hold a line). The line is
    /// the thread's copy, not the agent's. None when none matches; when the call is not the run tool's (no <paramref name="folders"/>) or starts anywhere but in the folder of
    /// that command's part, resolved (round 3, infosec R2-2; feature 0051, AC-13); and when its input is not plainly the run tool's (<see cref="IsPlainRunInput"/>).
    /// </summary>
    private static IReadOnlyList<Projects.ProjectCommand> ListedCommandsOf(ThreadEntry entry, PermissionRequest request, CommandFolders? folders)
    {
        if (request.Effect != ToolEffect.Runs || request.Command is not string command || folders is null || request.Flags.HasFlag(PermissionFlags.Network)
            || folders.Below is not string folder || !IsPlainRunInput(request.InputJson))
        {
            return [];
        }

        // Feature 0034, AC-6: only a listed command's line (ADR 0074 point 7), whatever its source, in the copy's order.
        lock (entry.Gate)
        {
            return [.. entry.CommandSet.All.Where(listed => Projects.ProjectCommandSet.IsListed(listed) && string.Equals(listed.Folder, folder, StringComparison.Ordinal) && string.Equals(listed.Line, command, StringComparison.Ordinal))];
        }
    }

    /// <summary>
    /// Whether a run tool call's input is one object with no key given twice at any depth (reviewer Minor 2: which of two
    /// values counts is a reader's choice, so neither is trusted) and no network asked for (feature 0024's <c>network</c>,
    /// anything but <c>false</c>). Unreadable input is not.
    /// </summary>
    private static bool IsPlainRunInput(string inputJson)
    {
        try
        {
            using JsonDocument input = JsonDocument.Parse(inputJson);
            JsonElement root = input.RootElement;
            return root.ValueKind == JsonValueKind.Object && !HasKeyTwice(root)
                && (!root.TryGetProperty(NetworkField, out JsonElement network) || network.ValueKind == JsonValueKind.False);
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static bool HasKeyTwice(JsonElement element)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                HashSet<string> keys = new(StringComparer.Ordinal);
                foreach (JsonProperty property in element.EnumerateObject())
                {
                    if (!keys.Add(property.Name) || HasKeyTwice(property.Value))
                    {
                        return true;
                    }
                }

                return false;
            case JsonValueKind.Array:
                return element.EnumerateArray().Any(HasKeyTwice);
            default:
                return false;
        }
    }

    /// <summary>
    /// Feature 0026, rounds 3 and 4 (infosec R2-1): whether the last commit of the thread's work tree lists
    /// <paramref name="name"/> as exactly <paramref name="line"/> in its <c>.saffron/commands.yml</c>, read through git.
    /// Neither the file nor the line is logged.
    /// </summary>
    private async Task<LastCommit> LastCommitOfAsync(ThreadEntry entry, string name, string line, CancellationToken cancellationToken)
    {
        SnapshotPlace? place;
        lock (entry.Gate)
        {
            place = PlaceOf(entry);
        }

        if (place is null)
        {
            return LastCommit.None;
        }

        CommittedFile file = await git.ReadCommittedFileAsync(place, CommandsFile.ProjectCommandsPath(place), CommandsFile.MaxBytes, cancellationToken).ConfigureAwait(false);
        if (file.Bytes is not byte[] bytes)
        {
            return file.HeadRead ? LastCommit.DoesNotList : LastCommit.None;
        }

        try
        {
            return CommandsFile.Parse(yaml, DefinitionStore.Decode(bytes)).TryGetValue(name, out string? held) && string.Equals(held, line, StringComparison.Ordinal)
                ? LastCommit.Lists
                : LastCommit.DoesNotList;
        }
        catch (DefinitionFormatException)
        {
            return LastCommit.DoesNotList;
        }
    }

    /// <summary>What the last commit says of a project command's line (feature 0026, rounds 3 and 4).</summary>
    internal enum LastCommit
    {
        /// <summary>It lists the same name with the same line.</summary>
        Lists,

        /// <summary>It was read and does not (no file, another line, or a file that does not parse).</summary>
        DoesNotList,

        /// <summary>There is no repository or commit, or it could not be read.</summary>
        None,
    }

    /// <summary>
    /// Whether a project command's line can be offered Allow for this thread (feature 0026, round 4): only when the last commit
    /// lists it and its name is clean, as the card and the stored rule name it (a hidden character would part them).
    /// </summary>
    internal static bool OffersThreadRule(string? named, LastCommit lastCommit) =>
        lastCommit == LastCommit.Lists && named is not null && string.Equals(Text.HiddenCharacters.Replace(named), named, StringComparison.Ordinal);

    /// <summary>
    /// Feature 0034, AC-6: whether a listed project command can be offered Allow for this thread: one from the project's file
    /// only while the last commit lists it (feature 0026); a detected, the user's or an agent's by its clean name alone.
    /// </summary>
    internal static bool OffersThreadRule(Projects.ProjectCommand command, LastCommit? lastCommit)
    {
        ArgumentNullException.ThrowIfNull(command);

        // Defence in depth (review round 2, Minor 5): every caller passes a listed command already.
        return Projects.ProjectCommandSet.IsListed(command)
            && CommandRules.ShowsWhole(command.Folder)
            && OffersThreadRule(command.Name, command.Source == Projects.ProjectCommandSource.Repository ? lastCommit ?? LastCommit.None : LastCommit.Lists);
    }

    /// <summary>A project's line whose folder is shown with codes: no rule or allowance is offered for it (feature 0051, AC-13).</summary>
    private static bool IsShownAltered(Projects.ProjectCommand? named) => named is not null && !CommandRules.ShowsWhole(named.Folder);

    /// <summary>The card's rule line: an agent's listed line's own (infosec R2-3), and the note when the last commit does not list it.</summary>
    /// <param name="shownAltered">It offers nothing for its folder, not for the command: that is not said to be the command's doing.</param>
    private static string CardSentence(PermissionEvaluation evaluation, bool listedLine, bool shownAltered, LastCommit? lastCommit)
    {
        string sentence = listedLine && evaluation.Rule == PermissionRules.ProjectCommand
            ? PermissionRules.ListedLineSentence
            : shownAltered && evaluation.Rule == PermissionRules.EveryCommand ? PermissionRules.EveryCommandSentence
            : PermissionRules.SentenceFor(evaluation.Rule, evaluation.Offer!.Kind);
        string? note = lastCommit switch
        {
            LastCommit.DoesNotList => PermissionRules.NotInLastCommitNote,
            LastCommit.None => PermissionRules.NoCommitNote,
            _ => null,
        };
        return string.Join(' ', new[] { sentence, note }.Where(part => !string.IsNullOrEmpty(part)));
    }

    /// <summary>The run tool's field that asks for the network (feature 0024, AC-1).</summary>
    private const string NetworkField = "network";

    /// <summary>
    /// What a workflow's <c>run</c> step's card names (feature 0016, section 6): the workflow, cleaned of hidden characters
    /// (infosec L-2, final review), and where the command came from (L-1).
    /// </summary>
    private sealed record RunStepAsk(string Workflow, RunCommandSource Source, WorkflowOwner Owner)
    {
        /// <summary>The folder of the project whose command it is (feature 0051); empty for the top folder's.</summary>
        public string Folder { get; init; } = Projects.ProjectPart.Top;

        /// <summary>For a check of several projects, each of them; the request then has no command of its own.</summary>
        public IReadOnlyList<PartToCheck> Parts { get; init; } = [];

        /// <summary>The approving agent is never asked: for a check of several projects, however many of them are left (infosec N-1), as an agent can delete a folder.</summary>
        public bool IsAlwaysTheUsers { get; init; }

        /// <summary>Its lines have one source, which the row can name.</summary>
        public bool HasOneOrigin => Parts.Select(part => part.Command.Source).Distinct().Count() < 2;
    }

    /// <summary>No timeout (AC-5): only the user, the runtime giving up, or the turn stopping ends the wait.</summary>
    private async Task<PermissionDecision> WaitForAnswerAsync(ThreadEntry entry, ActiveTurn turn, PendingApproval pending, string stepExecutionId, CancellationToken cancellationToken)
    {
        using CancellationTokenSource either = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, turn.Token);
        try
        {
            return await pending.Answer.Task.WaitAsync(either.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (either.IsCancellationRequested)
        {
        }

        bool stopping = turn.Token.IsCancellationRequested;
        ThreadRow? row = null;
        string? notification;
        ValueTask written = ValueTask.CompletedTask;
        bool taken;
        using (entry.Enter())
        {
            taken = !entry.Pending.Remove(pending);
            if (taken)
            {
                // Answered as it was cancelled: awaited below, outside the lock, which the answer may need before it is given.
            }
            else if (stopping)
            {
                // Section 7.2: answered deny at once, so the runtime is not left waiting while it is asked to stop. The
                // decision is written with the turn's end, in its transaction (section 9).
                turn.StoppedRequests.Add(pending);
                PostCard(entry);
            }
            else
            {
                // Section 5.4: the runtime gave up waiting. Recorded and shown; the turn carries on.
                List<WriteOp> ops = [new AppendEvent(NewEvent(entry, EventKinds.Decision, Decision(pending.CallId, pending.RequestSeq, Deny, PermissionBy.Expired, null, null, null), stepExecutionId, refSeq: pending.CallSeq))];
                entry.DeniedTails[pending.CallId] = PermissionMessages.Expired;
                PostWaitingRow(entry, pending.CallSeq, ToolCallStatus.Denied, PermissionMessages.Expired);
                row = BackToWorkingIfNoneWait(entry, ops);
                PostCard(entry);
                written = Queue(new WriteCommand(ops, Flush: true, entry.Id));
            }

            notification = taken ? null : TakeNotificationIfNoneWait(entry);
        }

        if (taken)
        {
            // The answer stands, and is committed before it is given.
            await new Hosting.SignalledAwait(pending.Answer.Task, Signals.TakenAnswerAwaited);
            return await pending.Answer.Task.ConfigureAwait(false);
        }

        Withdraw(entry, notification);

        if (row is not null)
        {
            catalog.RowChanged(entry);
        }

        await written.ConfigureAwait(false);
        long waited = (long)time.GetElapsedTime(pending.AskedAt).TotalMilliseconds;
        if (stopping)
        {
            PermissionAnswered(logger, Deny, turn.Reason == StopReason.Quit ? PermissionBy.AppClosed : PermissionBy.Stopped, string.Empty, waited, false);
            return new PermissionDenied(PermissionMessages.Stopped);
        }

        RequestExpired(logger, waited);
        throw new OperationCanceledException(cancellationToken);
    }

    /// <summary>
    /// The turn's end (section 9): every request that was waiting when it stopped, or still waits, is decided
    /// <c>stopped</c> (or <c>app_closed</c> when the app is quitting), in the end's own transaction. One whose own write is
    /// still on its way is closed to answers here, and decided only once the store has it (<see cref="WriteClosedAsync"/>; issue #55).
    /// Called under the thread's lock.
    /// </summary>
    /// <returns>Whether any request was waiting when the app quit: the thread then ends Failed with Retry.</returns>
    private bool CloseWaitingRequests(ThreadEntry entry, ActiveTurn turn, string stepExecutionId, List<WriteOp> ops)
    {
        List<PendingApproval> closing = [.. turn.StoppedRequests, .. entry.Pending];
        turn.StoppedRequests.Clear();
        if (entry.Pending.Count > 0)
        {
            entry.Pending.Clear();
            PostCard(entry);
        }

        string by = turn.Reason == StopReason.Quit ? PermissionBy.AppClosed : PermissionBy.Stopped;
        foreach (PendingApproval pending in closing.OrderBy(waiting => waiting.RequestSeq))
        {
            pending.ClosedBy = by;
            if (!pending.Saved.TrySetResult(false))
            {
                ops.Add(new AppendEvent(NewEvent(entry, EventKinds.Decision, Decision(pending.CallId, pending.RequestSeq, Deny, by, null, null, null), stepExecutionId, refSeq: pending.CallSeq)));
            }

            pending.Answer.TrySetResult(new PermissionDenied(PermissionMessages.Stopped));
        }

        if (closing.Count > 0)
        {
            Withdraw(entry, TakeNotification(entry));
        }

        return closing.Count > 0 && turn.Reason == StopReason.Quit;
    }

    /// <summary>A <c>tool_call</c> made from the request, when the stream's line has not arrived (section 5.1, step 1). Called under the thread's lock.</summary>
    /// <param name="connection">For a call of a connection's tool, the user's name for the connection.</param>
    private OpenToolCall OpenCallFromRequest(
        ThreadEntry entry, string stepExecutionId, PermissionRequest request, BlobWrite? blob, List<WriteOp> ops, ProjectCommandOrigin? origin = null, string? commandName = null, ConnectionRef? connection = null)
    {
        string effect = Snake(request.Effect.ToString());
        ToolCallPayload payload = new(
            request.CallId, request.Tool, effect, request.Target, Snake(request.Verdict.ToString()), request.InputJson.Length, blob is null ? request.InputJson : null, blob?.Truncated ?? false,
            origin is ProjectCommandOrigin said ? Projects.ProjectCommandSets.OriginName(said) : null)
        {
            Connection = connection?.Id,
            Scope = connection is null ? null : ConnectionScope.OfEvent(connection),
            Name = commandName,
            FilterAt = request.Filter?.At,
            FilterAdded = request.Filter is { Added: > 0 } filter ? filter.Added : null,
        };
        ToolKind kind = EventProjection.KindOf(payload);
        StoredEvent stored = NewEvent(entry, EventKinds.ToolCall, JsonSerializer.Serialize(payload, EventJson.Default.ToolCallPayload), stepExecutionId, blob?.Hash);
        OpenToolCall call = new(request.CallId, stored.Seq, request.Tool, kind, request.Target, time.GetTimestamp(), origin, AskedRun(entry, kind, request.InputJson, request.Target)) { CommandName = commandName, Search = EventProjection.SearchOf(payload) };
        PostOpenRow(entry, call, call.Row(ToolCallStatus.Running));
        ops.Add(new AppendEvent(stored));
        string loggedTool = ToolNames.ForLog(request.Tool, provider.KnownToolNames);
        ToolCalled(logger, loggedTool, request.Effect, request.Verdict, request.InputJson.Length, blob is not null);
        return entry.OpenCalls[request.CallId];
    }

    /// <summary>When no request waits any more, the thread goes back to working. Called under the thread's lock; returns the row when it changed.</summary>
    private ThreadRow? BackToWorkingIfNoneWait(ThreadEntry entry, List<WriteOp> ops)
    {
        if (entry.Pending.Count > 0 || entry.State != ThreadState.NeedsYou)
        {
            return null;
        }

        ops.Add(new AppendEvent(NewEvent(entry, EventKinds.StateChanged, StateChanged(ThreadState.NeedsYou, ThreadState.Working), stepExecutionId: null)));
        ops.Add(new UpdateThreadState(entry.Id, ThreadState.Working, ThreadStateReason.None, time.GetUtcNow()));
        entry.State = ThreadState.Working;
        entry.Reason = ThreadStateReason.None;
        Post(entry, new HeaderChanged(Header(entry)));
        Post(entry, new ComposerChanged(Composer(entry)));
        return entry.Row;
    }

    /// <summary>The card of the oldest waiting request, or none. Called under the thread's lock.</summary>
    private static ApprovalCard? CardOf(ThreadEntry entry) => entry.Pending.Count == 0 ? null : entry.Pending[0].Card with { MoreWaiting = entry.Pending.Count - 1 };

    /// <summary>Shows the card, and has All threads look at what the oldest request asks for: it can change while the thread's state does not.</summary>
    private void PostCard(ThreadEntry entry)
    {
        Post(entry, new ApprovalChanged(CardOf(entry)));
        catalog.AllRowsChanged.Publish(entry);
    }

    /// <summary>The row of a waiting (or just answered) call. Called under the thread's lock.</summary>
    private static void PostWaitingRow(ThreadEntry entry, long callSeq, ToolCallStatus status, string? tail, ToolCallDecision decision = ToolCallDecision.None, bool network = false, RowWords? says = null)
    {
        if (entry.OpenCalls.Values.FirstOrDefault(call => call.Seq == callSeq) is OpenToolCall open)
        {
            PostOpenRow(entry, open, open.Row(status, tail, decision, network) with { Why = says?.Lines, Opened = says?.Opened });
        }
    }

    /// <param name="commandKey">With <paramref name="isCommand"/>, what the command is known by again.</param>
    /// <param name="isCommand">For the user's own answer to a command's card (feature 0046, AC-15).</param>
    /// <param name="isStep">With <paramref name="isCommand"/>, that the card was one of a workflow's own step.</param>
    /// <param name="network">For the user's answer to a network card (feature 0024, AC-6): whether they granted it; null otherwise.</param>
    private static string Decision(string callId, long? requestSeq, string outcome, string by, string? rule, string? scope, string? note, bool? network = null, bool isCommand = false, string? commandKey = null, IReadOnlyList<string>? commandKeys = null, bool isStep = false) =>
        JsonSerializer.Serialize(new DecisionPayload(callId, requestSeq, outcome, by, rule, scope, note?.Length ?? 0, note, Network: network) { Command = isCommand ? true : null, CommandKey = isCommand ? commandKey : null, CommandKeys = isCommand ? commandKeys : null, Step = isCommand && isStep ? true : null }, EventJson.Default.DecisionPayload);

    /// <summary>The turn's run on the hub (section 2.4); a hub that refuses throws, and the adapter fails the turn closed.</summary>
    private BridgeRun OpenBridge(RunId run, IBridgeHandler handler, IReadOnlyList<OfferedTool>? tools = null) => hub.Open(run, handler, tools);

    private ValueTask NoteProcessAsync(ThreadEntry entry, ProcessMark mark)
    {
        ArgumentNullException.ThrowIfNull(mark);
        LiveProcessRecord record = new(mark.Run.Value, entry.Id, mark.Pid, mark.SessionId, mark.StartTicks, mark.BootId, time.GetUtcNow());
        return store.WriteAsync(new WriteCommand([new NoteLiveProcess(record)], Flush: true, entry.Id), CancellationToken.None);
    }

    private ValueTask ForgetProcessAsync(ThreadEntry entry, RunId run) =>
        store.WriteAsync(new WriteCommand([new ForgetLiveProcess(run.Value)], Flush: true, entry.Id), CancellationToken.None);

    /// <summary>
    /// At start, before recovery (section 7.4): each recorded tree from this boot is killed by session, then every row
    /// goes; a row from another boot goes unread. Rows and kills are counted in the log (1059).
    /// </summary>
    public async Task SweepProcessesAsync(CancellationToken cancellationToken)
    {
        IReadOnlyList<LiveProcessRecord> rows = await store.ReadLiveProcessesAsync(cancellationToken).ConfigureAwait(false);
        if (rows.Count == 0)
        {
            return;
        }

        int killed = rows.Sum(KillRecordedTree);
        await store.WriteAsync(new WriteCommand([.. rows.Select(row => new ForgetLiveProcess(row.RunId))], Flush: true), cancellationToken).ConfigureAwait(false);
        ProcessesSwept(logger, rows.Count, killed);
    }

    /// <summary>
    /// Kills what is left of a recorded tree through the sweep's rule (<see cref="ProcessSweep"/>, X2b-A7): every process of
    /// this user in its session that started no earlier than its leader, unless the session id now names a newer leader
    /// (the pid was reused). Only for a row from this boot. Returns the count.
    /// </summary>
    private int KillRecordedTree(LiveProcessRecord row)
    {
        if (!processes.IsSupported || processes.Read(Environment.ProcessId) is not ProcessFacts self)
        {
            return 0;
        }

        ProcessMark mark = new(new RunId(row.RunId), row.Pid, row.SessionId, row.StartTicks, row.BootId);
        return ProcessSweep.Run([mark], processes, self.UserId).Killed;
    }

    /// <summary>Deletion, row 0 (section 5.3): a recorded tree of the thread is killed and forgotten before its folders go.</summary>
    private async Task<List<WriteOp>> KillThreadTreesAsync(string threadId)
    {
        IReadOnlyList<LiveProcessRecord> rows = await store.ReadLiveProcessesAsync(CancellationToken.None).ConfigureAwait(false);
        List<WriteOp> ops = [];
        foreach (LiveProcessRecord row in rows.Where(row => row.ThreadId == threadId))
        {
            KillRecordedTree(row);
            ops.Add(new ForgetLiveProcess(row.RunId));
        }

        return ops;
    }

    /// <summary>
    /// What Core does for one running turn (feature 0003, section 8.2), bound to its thread: the turn's adapter asks
    /// through it, so every request lands on the thread it belongs to.
    /// </summary>
    private sealed class TurnHost(ThreadEngine engine, ThreadEntry entry, ActiveTurn turn, IReadOnlyList<string> granted, ConnectionToolTable connections, string stepExecutionId) : ITurnHost
    {
        public ValueTask<Secrets.SecretReadResult> ReadCredentialAsync(CredentialKind kind, CancellationToken cancellationToken) => engine.ReadCredentialAsync(kind, cancellationToken);

        public ValueTask<PermissionDecision> RequestPermissionAsync(PermissionRequest request, CancellationToken cancellationToken) =>
            engine.DecideAsync(entry, turn, granted, stepExecutionId, request, cancellationToken);

        public BridgeRun OpenBridge(RunId run, IBridgeHandler handler) => engine.OpenBridge(run, handler, connections.Offered);

        public ValueTask NoteProcessAsync(ProcessMark mark, CancellationToken cancellationToken) => engine.NoteProcessAsync(entry, mark);

        public ValueTask ForgetProcessAsync(RunId run, CancellationToken cancellationToken) => engine.ForgetProcessAsync(entry, run);

        public ValueTask<CommandReply> RunCommandAsync(PermissionRequest request, double? timeout, CancellationToken cancellationToken) =>
            engine.RunCommandAsync(entry, turn, granted, stepExecutionId, request, timeout, cancellationToken);

        public ValueTask<CommandReply> CheckFileAsync(PermissionRequest request, string path, CancellationToken cancellationToken) =>
            engine.CheckFileAsync(entry, turn, granted, stepExecutionId, request, path, cancellationToken);

        public ValueTask<CommandReply> CallConnectionToolAsync(PermissionRequest request, CancellationToken cancellationToken) =>
            engine.CallConnectionToolAsync(entry, turn, stepExecutionId, connections, request, cancellationToken);

        public ValueTask DropConnectionToolsAsync(IReadOnlyCollection<string> names, CancellationToken cancellationToken) =>
            engine.DropConnectionToolsAsync(entry, connections, names, stepExecutionId, cancellationToken);

        public void NoteRuntimeStubs(IReadOnlyList<string> paths)
        {
            ArgumentNullException.ThrowIfNull(paths);
            lock (entry.Gate)
            {
                turn.RuntimeStubs = [.. paths];
            }
        }
    }

    // Section 10: names, codes, kinds, counts and times only. Never a command, a note, an input, a rule's words or text.
    [LoggerMessage(EventId = 1046, Level = LogLevel.Information, Message = "Permission decided by rule: {Tool}, effect {Effect}, rule {Rule}, {Outcome}")]
    private static partial void PermissionDecidedByRule(ILogger logger, string tool, ToolEffect effect, string rule, string outcome);

    [LoggerMessage(EventId = 1047, Level = LogLevel.Information, Message = "Permission requested of the user: {Tool}, rule {Rule}, offer {Offer}")]
    private static partial void PermissionRequested(ILogger logger, string tool, string rule, ApprovalOfferKind offer);

    [LoggerMessage(EventId = 1048, Level = LogLevel.Information, Message = "Permission answered: {Outcome} by {By}, scope {Scope}, waited {Milliseconds} ms, note {NotePresent}")]
    private static partial void PermissionAnswered(ILogger logger, string outcome, string by, string scope, long milliseconds, bool notePresent);

    [LoggerMessage(EventId = 1049, Level = LogLevel.Information, Message = "Thread rule added: {MatchKind}, {WordCount} words")]
    private static partial void RuleAdded(ILogger logger, string matchKind, int wordCount);

    [LoggerMessage(EventId = 1250, Level = LogLevel.Information, Message = "Thread allowance given: {Allowance}")]
    private static partial void AllowanceGiven(ILogger logger, ThreadAllowance allowance);

    [LoggerMessage(EventId = 1252, Level = LogLevel.Warning, Message = "Thread allowance withdrawal not saved: {Allowance}")]
    private static partial void AllowanceWithdrawalNotSaved(ILogger logger, ThreadAllowance allowance);

    [LoggerMessage(EventId = 1251, Level = LogLevel.Information, Message = "Thread allowance withdrawn: {Allowance}")]
    private static partial void AllowanceWithdrawn(ILogger logger, ThreadAllowance allowance);

    [LoggerMessage(EventId = 1054, Level = LogLevel.Warning, Message = "Permission request expired by the runtime after {Milliseconds} ms")]
    private static partial void RequestExpired(ILogger logger, long milliseconds);

    [LoggerMessage(EventId = 1059, Level = LogLevel.Information, Message = "Start-up process sweep: {Rows} recorded trees, {Killed} processes killed")]
    private static partial void ProcessesSwept(ILogger logger, int rows, int killed);
}
