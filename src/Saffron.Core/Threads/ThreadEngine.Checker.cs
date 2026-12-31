using System.Text.Json;
using Microsoft.Extensions.Logging;
using Saffron.Contracts.Providers;
using Saffron.Contracts.Threads;
using Saffron.Core.Commands;
using Saffron.Core.Diagnostics;
using Saffron.Core.Permissions;
using Saffron.Core.Providers;
using Saffron.Core.Storage;

namespace Saffron.Core.Threads;

/// <summary>
/// Feature 0046 (ADR 0086): in a thread where the user turned it on, a model answers a command's approval before the user is asked. It is asked only of what would have been a
/// card. Its answer counts for that one run, only while everything it was given for still holds, and only once it is stored. Anything else is the user's card, as ever.
/// Nothing of a command, a message or an answer is logged.
/// </summary>
internal sealed partial class ThreadEngine
{
    /// <summary>The longest it may take before the user is asked (AC-10).</summary>
    public static readonly TimeSpan CheckerPatience = TimeSpan.FromSeconds(20);

    /// <summary>The model that answers approvals; null where nothing offers it.</summary>
    public CheckerModels? CheckerModels { get; init; }

    public async Task<CheckerSwitchResult> SetCheckerAsync(ThreadId thread, CheckerChoice? choice, CancellationToken cancellationToken)
    {
        lifecycle.EnsureReady();
        if (catalog.Find(thread) is not ThreadEntry entry)
        {
            return CheckerSwitchResult.NotOffered;
        }

        if (choice is null)
        {
            return await TurnCheckerOffAsync(entry).ConfigureAwait(false);
        }

        int offs;
        using (entry.Enter())
        {
            offs = entry.CheckerOffs;
        }

        CheckerSwitchResult result;
        try
        {
            await entry.CheckerSwitching.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                await (CheckerModels?.RefreshAsync(cancellationToken) ?? Task.CompletedTask).ConfigureAwait(false);
                result = await TurnCheckerOnAsync(entry, choice, offs, cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                entry.CheckerSwitching.Release();
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return CheckerSwitchResult.TurnedOff;
        }

        if (result == CheckerSwitchResult.Done)
        {
            await SettleUnaskedAsync(entry).ConfigureAwait(false);
        }

        return result;
    }

    /// <summary>What the thread's checker was turned on with; null when it is off.</summary>
    internal ThreadCheckerRecord? CheckerIn(ThreadId thread) => catalog.Find(thread)?.Checker;

    /// <summary>For tests: what is known now of the answers that keep a command from running unasked.</summary>
    internal Task<UnaskedHistory> UnaskedHistoryAsync(ThreadId thread, CancellationToken cancellationToken) => UnaskedHistoryOfAsync(catalog.Find(thread)!, cancellationToken);

    /// <summary>With the words it was turned on under, which its event keeps (feature 0056, AC-14); one that doesn't say, or can't be read, is of the first.</summary>
    private async Task<ThreadCheckerRecord?> CheckerAtLoadAsync(string threadId, CancellationToken cancellationToken)
    {
        if (await store.ReadCheckerAsync(threadId, cancellationToken).ConfigureAwait(false) is not ThreadCheckerRecord checker)
        {
            return null;
        }

        IReadOnlyList<StoredEvent> newest = await store.ReadEventsAsync(threadId, long.MaxValue, 1, [EventKinds.CheckerSwitched], cancellationToken).ConfigureAwait(false);
        return newest is [var switched] && ReadPayload(switched.PayloadJson, EventJson.Default.CheckerSwitchedPayload) is { On: true, Explanation: int explanation }
            ? checker with { Explanation = explanation }
            : checker;
    }

    /// <summary>The model a yes given now is for: the one a reply named, when it isn't the one that was expected. Under the thread's lock, for one there is.</summary>
    private CheckerModelCard? CheckerNow(ThreadEntry? entry)
    {
        if (CheckerModels?.Current is not CheckerModel model || (entry is not null && entry.ProviderId != provider.Id.Value))
        {
            return null;
        }

        return CheckerModels.CardOf(model.Alias, (entry is null ? null : ReportedIn(entry, model)) ?? model.Model);
    }

    /// <summary>The exact model a reply in the thread named for what is set now; null when none did, or something else is set since. Under the thread's lock.</summary>
    private string? ReportedIn(ThreadEntry entry, CheckerModel now) =>
        now.Standing != CheckerStanding.Failed && entry.CheckerReported is ReportedModel told && told.Set == now && told.Choices == CheckerModels!.Choices ? told.Model : null;

    /// <summary>
    /// Whether the user's yes covers the model as it is known now, so that it may be asked: the one answer to what the switch shows and to what the engine does. A model that failed
    /// Saffron's test is covered by none. Under the thread's lock.
    /// </summary>
    private bool IsAgreed(ThreadEntry entry, ThreadCheckerRecord checker, CheckerModel now) =>
        now.Standing != CheckerStanding.Failed && IsConfirmed(checker, now) && ((ReportedIn(entry, now) ?? now.Model) is not string name || IsConfirmedName(checker, now, name));

    /// <summary>The switch as the thread shows it, or as a new one does before it starts; null where the provider can't answer approvals. Under the thread's lock.</summary>
    private CheckerSwitch? CheckerSwitchOf(ThreadEntry? entry)
    {
        if (provider.Checker is null || CheckerModels is null || (entry is not null && entry.ProviderId != provider.Id.Value))
        {
            return null;
        }

        CheckerModelCard? now = CheckerNow(entry);
        ThreadCheckerRecord? on = entry?.Checker;
        return new CheckerSwitch(provider.DisplayName, now)
        {
            IsOn = on is not null,
            IsUntested = on is { Untested: true },
            NeedsYes = on is not null && (CheckerModels.Current is not CheckerModel model || !IsAgreed(entry!, on, model)),
            LooksAtEverything = on is { Explanation: < CheckerExplanations.RunsUnasked },
            Registries = Registries is { Current.Count: > 0 },
            OffNotSaved = entry is { Checker: null, CheckerOffNotSaved: true },
        };
    }

    /// <summary>What becomes of a yes to the model now, and what is kept of it when it counts.</summary>
    private (CheckerSwitchResult Result, ThreadCheckerRecord? Checker) Agreed(ThreadEntry? entry, CheckerChoice choice)
    {
        if (CheckerNow(entry) is not CheckerModelCard now)
        {
            return (CheckerSwitchResult.NotOffered, null);
        }

        if (now.Standing == CheckerStanding.Failed)
        {
            return (CheckerSwitchResult.ModelFailed, null);
        }

        if (now.Name != choice.Model)
        {
            return (CheckerSwitchResult.ModelChanged, null);
        }

        bool untested = now.Standing != CheckerStanding.Passed || CheckerModels!.Current?.Standing != CheckerStanding.Passed;
        return untested && !choice.Warned ? (CheckerSwitchResult.NeedsWarning, null) : (CheckerSwitchResult.Done, new ThreadCheckerRecord(now.Alias, now.Model, untested)
        {
            Explanation = Math.Clamp(choice.Explanation, CheckerExplanations.AnswersForYou, CheckerExplanations.Current),
        });
    }

    private WriteOp[] TurnOnOps(ThreadEntry entry, ThreadCheckerRecord checker) =>
    [
        new AppendEvent(Switched(entry, new CheckerSwitchedPayload(On: true, checker.Model ?? checker.Alias, checker.Untested) { Explanation = checker.Explanation > CheckerExplanations.AnswersForYou ? checker.Explanation : null })),
        new TurnCheckerOn(entry.Id, checker, time.GetUtcNow()),
    ];

    /// <param name="offs">How often it had been turned off as this yes came: one more, and the yes was taken back.</param>
    /// <param name="takenBack">Cancelled by the user's no, which can reach the engine after it, or before this yes.</param>
    private async Task<CheckerSwitchResult> TurnCheckerOnAsync(ThreadEntry entry, CheckerChoice choice, int offs, CancellationToken takenBack)
    {
        CheckerSwitchResult result;
        ThreadCheckerRecord? checker;
        Task written;
        using (entry.Enter())
        {
            if (takenBack.IsCancellationRequested || entry.CheckerOffs != offs)
            {
                return CheckerSwitchResult.TurnedOff;
            }

            (result, checker) = entry.Deleted ? (CheckerSwitchResult.NotOffered, null) : Agreed(entry, choice);
            if (checker is null)
            {
                return result;
            }

            written = Queue(new WriteCommand(TurnOnOps(entry, checker), Flush: true, entry.Id)).AsTask();
        }

        if (!await IsWrittenAsync(written).ConfigureAwait(false))
        {
            return CheckerSwitchResult.NotSaved;
        }

        Task off;
        using (entry.Enter())
        {
            if (entry.CheckerOffs != offs)
            {
                // The no has its own write behind this one's.
                return CheckerSwitchResult.TurnedOff;
            }

            if (!takenBack.IsCancellationRequested)
            {
                entry.Checker = checker;
                entry.CheckerOffNotSaved = false;
                Post(entry, new ComposerChanged(Composer(entry)));
                return CheckerSwitchResult.Done;
            }

            off = QueueCheckerOff(entry);
        }

        // It is stored, and the no hasn't come yet, or never will as Saffron closes.
        await SayWhetherOffAsync(entry, off).ConfigureAwait(false);
        return CheckerSwitchResult.TurnedOff;
    }

    /// <summary>Off in memory at once, the call under way told to stop, whose request then finds the switch gone, and a yes still on its way of no use. It waits for none: its write is behind theirs.</summary>
    private async Task<CheckerSwitchResult> TurnCheckerOffAsync(ThreadEntry entry)
    {
        Task cancelling;
        Task written;
        using (entry.Enter())
        {
            entry.CheckerOffs++;

            // Off, stored so, and no yes is being saved, which would hold the place. One that is about to be sees the count.
            if (entry.Checker is null && entry.CheckerOffWrite.IsCompletedSuccessfully && entry.CheckerSwitching.CurrentCount > 0)
            {
                return CheckerSwitchResult.Done;
            }

            entry.Checker = null;
            entry.CheckerReported = null;
            Post(entry, new ComposerChanged(Composer(entry)));
            cancelling = entry.Check is { Ended: false } call ? call.Stop.CancelAsync() : Task.CompletedTask;
            written = entry.Deleted ? Task.CompletedTask : QueueCheckerOff(entry);
        }

        await cancelling.ConfigureAwait(false);
        if (await IsWrittenAsync(written).ConfigureAwait(false))
        {
            SayOffNotSaved(entry, notSaved: false);
            return CheckerSwitchResult.Done;
        }

        // Once more, and not over a later yes.
        await entry.CheckerSwitching.WaitAsync(CancellationToken.None).ConfigureAwait(false);
        try
        {
            using (entry.Enter())
            {
                if (entry.Deleted || entry.Checker is not null)
                {
                    return CheckerSwitchResult.Done;
                }

                written = QueueCheckerOff(entry);
            }

            return await SayWhetherOffAsync(entry, written).ConfigureAwait(false);
        }
        finally
        {
            entry.CheckerSwitching.Release();
        }
    }

    /// <summary>Under the thread's lock.</summary>
    private Task QueueCheckerOff(ThreadEntry entry) => entry.CheckerOffWrite =
        Queue(new WriteCommand([new AppendEvent(Switched(entry, new CheckerSwitchedPayload(On: false))), new TurnCheckerOff(entry.Id)], Flush: true, entry.Id)).AsTask();

    private async Task<CheckerSwitchResult> SayWhetherOffAsync(ThreadEntry entry, Task written)
    {
        bool saved = await IsWrittenAsync(written).ConfigureAwait(false);
        SayOffNotSaved(entry, !saved);
        return saved ? CheckerSwitchResult.Done : CheckerSwitchResult.NotSaved;
    }

    private void SayOffNotSaved(ThreadEntry entry, bool notSaved)
    {
        using (entry.Enter())
        {
            entry.CheckerOffNotSaved = notSaved;
            Post(entry, new ComposerChanged(Composer(entry)));
        }
    }

    private StoredEvent Switched(ThreadEntry entry, CheckerSwitchedPayload payload) =>
        NewEvent(entry, EventKinds.CheckerSwitched, JsonSerializer.Serialize(payload, EventJson.Default.CheckerSwitchedPayload), stepExecutionId: null);

    private async Task<bool> IsWrittenAsync(Task written)
    {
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

    /// <summary>Stops the thread's check, if it has one, and waits until its process and its folders are gone (AC-12b).</summary>
    private static async Task StopCheckingAsync(ThreadEntry entry)
    {
        Task done;
        Task cancelling;
        using (entry.Enter())
        {
            if (entry.Check is not CheckCall call)
            {
                return;
            }

            done = call.Done;
            cancelling = call.Ended ? Task.CompletedTask : call.Stop.CancelAsync();
        }

        await cancelling.ConfigureAwait(false);
        await done.ConfigureAwait(false);
    }

    /// <summary>One request in a thread where the checker answers, from the moment its call is open until it is decided or given to the user. It holds the thread's one place for a check until then.</summary>
    private sealed class Checking(ThreadCheckerRecord checker, long started, Task before)
    {
        private readonly TaskCompletionSource _over = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _left;

        public ThreadCheckerRecord Checker { get; } = checker;

        public long Started { get; } = started;

        /// <summary>The place of the request before this one is free.</summary>
        public Task Before { get; } = before;

        /// <summary>This one's place is free: it is decided, the one before it is over, and its own call's process and folders are gone.</summary>
        public Task Over => _over.Task;

        /// <summary>One of <see cref="CheckerOutcomes"/>.</summary>
        public string Outcome { get; set; } = CheckerOutcomes.Stopped;

        /// <summary>The model's words, cleaned; null when it gave none.</summary>
        public string? Reason { get; set; }

        public IReadOnlyList<CheckerRefusal> Refused { get; set; } = [];

        /// <summary>For a network request its answer may let through, the only hosts it reaches; empty for any other.</summary>
        public IReadOnlyList<string> Hosts { get; set; } = [];

        public CheckerModel? Model { get; set; }

        /// <summary><see cref="Providers.CheckerModels.Choices"/> before <see cref="Model"/> was read.</summary>
        public int Choices { get; set; }

        /// <summary>The exact model whose answer doesn't count, as it failed Saffron's test.</summary>
        public string? Failed { get; set; }

        /// <summary>The exact model that gave <see cref="Reason"/>, as <see cref="CheckedPayload.Model"/>; null while none has answered.</summary>
        public string? AnsweredBy { get; set; }

        /// <summary>The rule it was asked under.</summary>
        public string? Rule { get; set; }

        /// <summary><see cref="ThreadEntry.UserDenials"/> before the counts were read.</summary>
        public int Denials { get; set; }

        /// <summary>The command and its folder, by which a refusal is known again.</summary>
        public string Key { get; set; } = string.Empty;

        public Task CallDone { get; set; } = Task.CompletedTask;

        public void Leave()
        {
            if (Interlocked.Exchange(ref _left, 1) == 0)
            {
                _ = LeaveAsync();
            }
        }

        private async Task LeaveAsync()
        {
            await Before.ConfigureAwait(false);
            await CallDone.ConfigureAwait(false);
            _over.SetResult();
        }
    }

    /// <summary>Whether the request is one the checker is looked to for at all: a command, in a thread where the user turned it on. Under the thread's lock.</summary>
    private static bool IsForChecker(ThreadEntry entry, PermissionRequest request, CommandFolders? folders) =>
        entry.Checker is not null && request is { Effect: ToolEffect.Runs, Command: not null } && folders is not null;

    /// <summary>
    /// AC-12, step 1: when the rules would ask the user, the command's call is stored as asked for and its row says that the checker decides; then the checker is asked, one request at a time in the
    /// thread. Null when it isn't looked to: the request goes on as ever.
    /// </summary>
    /// <param name="evaluate">The rules' answer for the request, as <see cref="DecideAsync"/> works it out, with its call opened when that is to ask; called under the thread's lock.</param>
    private async Task<Checking?> CheckFirstAsync(
        ThreadEntry entry, ActiveTurn turn, string stepExecutionId, PermissionRequest request, RunStepAsk? runStep, CommandFolders? folders,
        Func<List<WriteOp>, PermissionEvaluation> evaluate, CancellationToken cancellationToken)
    {
        Checking checking;
        PermissionEvaluation asked;
        ValueTask written;
        using (entry.Enter())
        {
            if (entry.Turn != turn || turn.Token.IsCancellationRequested || entry.Deleted || runStep is { IsAlwaysTheUsers: true } || !IsForChecker(entry, request, folders))
            {
                return null;
            }

            List<WriteOp> ops = [];
            asked = evaluate(ops);
            if (asked.Outcome != PermissionOutcome.Ask)
            {
                return null;
            }

            entry.CheckerNotes[request.CallId] = null;
            RepostOpenRow(entry, request.CallId);
            checking = new Checking(entry.Checker!, time.GetTimestamp(), entry.LastChecking);
            entry.LastChecking = checking.Over;
            written = Queue(new WriteCommand(ops, Flush: true, entry.Id));
        }

        using CancellationTokenSource either = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, turn.Token);
        try
        {
            await written.ConfigureAwait(false);
            if (!checking.Before.IsCompleted)
            {
                Signals.CheckQueued?.Invoke();
            }

            await checking.Before.WaitAsync(either.Token).ConfigureAwait(false);
            await AskCheckerAsync(entry, turn, request, runStep, folders!, asked, checking, either.Token).ConfigureAwait(false);
            return checking;
        }
        catch (OperationCanceledException) when (turn.Token.IsCancellationRequested)
        {
            // AC-18: nothing is decided. The turn's end closes the call as interrupted.
            checking.Outcome = CheckerOutcomes.Stopped;
            return checking;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            checking.Leave();
            await ExpireCheckAsync(entry, turn, stepExecutionId, request.CallId).ConfigureAwait(false);
            LogCheck(entry, checking, CheckerOutcomes.GaveUp);
            throw;
        }
        catch
        {
            checking.Leave();
            using (entry.Enter())
            {
                entry.CheckerNotes.Remove(request.CallId);
            }

            LogCheck(entry, checking, CheckerOutcomes.Failed);
            throw;
        }
    }

    /// <summary>The runtime stopped waiting for the call while the checker decided: as for a request that waits for the user, it is recorded and shown, and nothing runs.</summary>
    private async Task ExpireCheckAsync(ThreadEntry entry, ActiveTurn turn, string stepExecutionId, string callId)
    {
        ValueTask written = ValueTask.CompletedTask;
        using (entry.Enter())
        {
            entry.CheckerNotes.Remove(callId);
            if (entry.Turn == turn && !entry.Deleted && entry.OpenCalls.TryGetValue(callId, out OpenToolCall? open))
            {
                entry.DeniedTails[callId] = PermissionMessages.Expired;
                PostWaitingRow(entry, open.Seq, ToolCallStatus.Denied, PermissionMessages.Expired);
                written = Queue(new WriteCommand([new AppendEvent(NewEvent(entry, EventKinds.Decision, Decision(callId, null, Deny, PermissionBy.Expired, null, null, null), stepExecutionId, refSeq: open.Seq))], Flush: true, entry.Id));
            }
        }

        await IsWrittenAsync(written.AsTask()).ConfigureAwait(false);
    }

    /// <summary>Whose the request is, and the checker's answer when it is asked. Leaves <paramref name="checking"/> with an outcome.</summary>
    private async Task AskCheckerAsync(
        ThreadEntry entry, ActiveTurn turn, PermissionRequest request, RunStepAsk? runStep, CommandFolders folders, PermissionEvaluation asked, Checking checking, CancellationToken cancellationToken)
    {
        checking.Rule = asked.Rule;
        lock (entry.Gate)
        {
            checking.Denials = entry.UserDenials;
        }

        // Every decision up to here is in the database: the counts are read from it, so a restart changes nothing.
        await store.FlushAsync(cancellationToken).ConfigureAwait(false);
        CheckerHistory history = CheckerHistory.Of(await store.ReadEventsAsync(entry.Id, long.MaxValue, int.MaxValue, CheckerHistory.Kinds, cancellationToken).ConfigureAwait(false));
        UnaskedHistory answers = await UnaskedHistoryOfAsync(entry, cancellationToken).ConfigureAwait(false);
        bool network = AsksForNetwork(request, asked);
        checking.Refused = history.Refused;
        checking.Key = KeyOf(request, folders);
        CheckerFacts facts = FactsOf(entry, runStep, await HasAgentWrittenAsync(entry, history, request.Command!, folders, cancellationToken).ConfigureAwait(false));
        string? start = StartOf(folders);
        CheckerQuestion question = CheckerQuestion.Of(history.Messages, facts, request.Command!, start ?? ".", request.Reason);
        ApprovalRoute route = await RouteOfAsync(entry, request, runStep, folders, asked, history, question.MessageCut, cancellationToken).ConfigureAwait(false);
        if (route.AsksUser is UserAskReason reason)
        {
            checking.Outcome = CheckerOutcomes.Of(reason);
            return;
        }

        checking.Hosts = route.Hosts;
        if (CheckerModels is not null)
        {
            await CheckerModels.RefreshAsync(cancellationToken).ConfigureAwait(false);
        }

        checking.Choices = CheckerModels?.Choices ?? 0;
        CheckerModel? model = checking.Model = CheckerModels?.Current;
        bool isOn;
        bool isAgreed;
        bool isDenied;
        using (entry.Enter())
        {
            // Feature 0056, AC-10: what the user said no to is looked up in one place for this and for what runs unasked, with a no from before it kept a key, and one the store lost.
            isDenied = answers.IsDenied(request.Command!, checking.Key, entry.Denials);
            isOn = ReferenceEquals(entry.Checker, checking.Checker);
            isAgreed = model is not null && IsAgreed(entry, checking.Checker, model);
            if (isOn && !isAgreed)
            {
                // What is known of the model can have changed with nothing told of it.
                Post(entry, new ComposerChanged(Composer(entry)));
            }
        }

        checking.Failed = model is { Standing: CheckerStanding.Failed } ? model.Model : null;
        string? users = !isOn ? CheckerOutcomes.SwitchedOff
            : model is null || entry.ProviderId != provider.Id.Value ? CheckerOutcomes.NoModel
            : model.Standing == CheckerStanding.Failed ? CheckerOutcomes.FailedModel
            : !isAgreed ? CheckerOutcomes.ConfirmModel
            : isDenied ? CheckerOutcomes.DeniedByUser
            : history.UsersTurn(checking.Key, network)
                ?? (network && !await CanReachAsync(turn, route.Hosts, cancellationToken).ConfigureAwait(false) ? CheckerOutcomes.NoProxy : null);
        if (users is not null)
        {
            checking.Outcome = users;
            return;
        }

        if (network)
        {
            question = CheckerQuestion.Of(history.Messages, facts with { NetworkHosts = route.Hosts }, request.Command!, start!, request.Reason);
        }

        await CallCheckerAsync(entry, turn, question, model!, checking, isStep: runStep is not null, cancellationToken).ConfigureAwait(false);
        if (checking.Outcome is CheckerOutcomes.Allowed or CheckerOutcomes.Refused or CheckerOutcomes.RefusedStep
            && await RouteOfAsync(entry, request, runStep, folders, asked, history, question.MessageCut, cancellationToken).ConfigureAwait(false) is var now
            && !(now.ToChecker && now.Hosts.SequenceEqual(route.Hosts, StringComparer.Ordinal)))
        {
            // What the last commit lists changed while it decided.
            checking.Outcome = CheckerOutcomes.Changed;
        }
    }

    private static string KeyOf(PermissionRequest request, CommandFolders folders) => CheckerHistory.KeyOf(request.Command!, folders.Start);

    private static bool AsksForNetwork(PermissionRequest request, PermissionEvaluation asked) => request.Flags.HasFlag(PermissionFlags.Network) || asked.Rule == PermissionRules.Network;

    /// <summary>The user's yes was for this model: one that passed, or the one they were warned of.</summary>
    private static bool IsConfirmed(ThreadCheckerRecord checker, CheckerModel now) => checker.Untested ? checker.Alias == now.Alias : now.Standing == CheckerStanding.Passed;

    /// <summary>Whether that yes was for this exact model. One given while nobody knew a name is for the name there is now, or for any while there is none.</summary>
    private static bool IsConfirmedName(ThreadCheckerRecord checker, CheckerModel now, string name) => (checker.Model ?? now.Model ?? name) == name;

    /// <summary>Where the command starts, relative to the working folder; null when that is outside it. Never an absolute path.</summary>
    private static string? StartOf(CommandFolders folders)
    {
        string? below = folders.Below;
        return below?.Length == 0 ? "." : below;
    }

    private async Task<ApprovalRoute> RouteOfAsync(
        ThreadEntry entry, PermissionRequest request, RunStepAsk? runStep, CommandFolders folders, PermissionEvaluation asked, CheckerHistory history, bool messageCut, CancellationToken cancellationToken)
    {
        if (StartOf(folders) is null)
        {
            return new ApprovalRoute(UserAskReason.StartsElsewhere, []);
        }

        string command = request.Command!;
        ListedLine line = await ListedLineOfAsync(entry, command, folders, cancellationToken).ConfigureAwait(false);
        bool namesSkill;
        lock (entry.Gate)
        {
            namesSkill = NamesAskingSkill(entry, command);
        }

        return ApprovalRouting.Of(
            new ApprovalAsk(asked.Rule!, command)
            {
                AsksForNetwork = AsksForNetwork(request, asked),
                Line = line,
                RunOf = runStep?.Owner,
                AllowedThisTextBefore = history.UserAllowed(KeyOf(request, folders)),
                NamesAskingSkill = namesSkill,
                StartFolderIsAltered = IsShownAltered(folders),
                StartsInWorkingFolder = string.Equals(folders.Start, folders.Working, StringComparison.Ordinal),
                MessageCut = messageCut,
            },
            ProgramLookup.Resolves);
    }

    /// <summary>The folder it starts in is shown to the user with codes. One outside the working folder has another reason to be theirs.</summary>
    private static bool IsShownAltered(CommandFolders folders) => folders.Below is string below && !CommandRules.ShowsWhole(below);

    /// <summary>Under the thread's lock.</summary>
    private bool NamesAskingSkill(ThreadEntry entry, string command) => AskFolders(entry) is { } skills && skills.Any(folder => PermissionEngine.Names(command, folder));

    /// <summary>
    /// What is known of a line that is a project command's, whoever asks to run it: it counts as accepted when one of that text in the folder it
    /// starts in is (feature 0051, AC-13), and the last commit lists it where the repository's file does. One that isn't accepted says so wherever it starts.
    /// </summary>
    private async Task<ListedLine> ListedLineOfAsync(ThreadEntry entry, string command, CommandFolders folders, CancellationToken cancellationToken)
    {
        Projects.ProjectCommand[] same;
        lock (entry.Gate)
        {
            same = [.. entry.CommandSet.All.Where(listed => string.Equals(listed.Line, command, StringComparison.Ordinal))];
        }

        bool isHere = Array.Exists(same, listed => listed.Folder == folders.Below);
        ListedLine found = isHere || !Array.TrueForAll(same, Projects.ProjectCommandSet.IsListed) ? ListedLine.NotAccepted : ListedLine.None;
        foreach (Projects.ProjectCommand listed in same.Where(Projects.ProjectCommandSet.IsListed))
        {
            if (listed.Source != Projects.ProjectCommandSource.Repository
                || await LastCommitOfAsync(entry, listed.Name, command, cancellationToken).ConfigureAwait(false) == LastCommit.Lists)
            {
                if (listed.Folder == folders.Below)
                {
                    return ListedLine.Accepted;
                }

                continue;
            }

            found = ListedLine.NotInLastCommit;
        }

        return found;
    }

    /// <summary>AC-7: what is true now. Snapshots are said to be kept only when the newest attempt was written.</summary>
    private CheckerFacts FactsOf(ThreadEntry entry, RunStepAsk? runStep, bool agentWrote)
    {
        lock (entry.Gate)
        {
            FolderKind folder = entry.Workspace switch
            {
                null => FolderKind.Scratchpad,
                { Kind: WorkspaceKind.Worktree } => FolderKind.Worktree,
                _ => FolderKind.Checkout,
            };
            bool snapshots = PlaceOf(entry) is not null && entry.Snapshots.Count > 0 && !entry.SnapshotGap && !entry.ChangesNotRecorded;
            return new CheckerFacts(folder, snapshots) { RunOf = runStep?.Owner, NamedFile = agentWrote ? FileAuthor.AnAgent : FileAuthor.NotKnown };
        }
    }

    private static readonly char[] BetweenWords = [' ', '\t', '\n', '\r', '"', '\'', '`', ';', '|', '&', '<', '>', '(', ')', '=', ',', '$', '{', '}'];

    /// <summary>
    /// AC-7b: whether a file tool of an agent's wrote, in this thread, a file whose path is a word of the command. False says nothing: a command can write a file too, so it is never told as "no agent".
    /// </summary>
    private async Task<bool> HasAgentWrittenAsync(ThreadEntry entry, CheckerHistory history, string command, CommandFolders folders, CancellationToken cancellationToken)
    {
        HashSet<string> named = [.. command.Split(BetweenWords, StringSplitOptions.RemoveEmptyEntries).Where(word => !word.Contains('\0', StringComparison.Ordinal)).Select(word => Path.GetFullPath(word, folders.Start))];
        string writes = Snake(nameof(ToolEffect.Writes));
        long[] calls = [.. history.Calls
            .Where(call => call.Value.Effect == writes && call.Value.Target is { Length: > 0 } target && !target.Contains('\0', StringComparison.Ordinal) && named.Contains(Path.GetFullPath(target, folders.Working)))
            .Select(call => call.Key)];
        if (calls.Length == 0)
        {
            return false;
        }

        IReadOnlyList<StoredEvent> results = await store.ReadByRefAsync(entry.Id, calls.Min(), calls.Max(), EventKinds.ToolResult, cancellationToken).ConfigureAwait(false);
        return results.Any(result => result.RefSeq is long call && calls.Contains(call) && ReadPayload(result.PayloadJson, EventJson.Default.ToolResultPayload)?.Outcome == ToolOutcomes.Succeeded);
    }

    /// <summary>AC-6a: whether a run here can be given a proxy of its own that reaches <paramref name="hosts"/>.</summary>
    private async Task<bool> CanReachAsync(ActiveTurn turn, IReadOnlyList<string> hosts, CancellationToken cancellationToken)
    {
        if (WithCurrentRegistries(turn.CommandPolicy) is not SandboxPolicy ordinary)
        {
            return false;
        }

        SandboxPolicy policy = ordinary with { NamedHosts = hosts };
        return (await SelfTestFor(policy).WaitAsync(cancellationToken).ConfigureAwait(false)).Reason is null && commands.CanGiveProxy(policy);
    }

    /// <summary>The call, and what its reply comes to. An answer counts only from the exact model the user's yes was for (ADR 0086, point 11).</summary>
    private async Task CallCheckerAsync(ThreadEntry entry, ActiveTurn turn, CheckerQuestion question, CheckerModel model, Checking checking, bool isStep, CancellationToken cancellationToken)
    {
        if (Signals.BeforeCheck is { } before)
        {
            await before().ConfigureAwait(false);
        }

        if (StartCheck(entry, turn, question, model.Alias, checking) is not CheckCall call)
        {
            checking.Outcome = CheckerOutcomes.Stopped;
            return;
        }

        checking.CallDone = call.Done;
        CheckEnd end;
        try
        {
            end = await call.Answer.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // Nobody waits for it: its process goes now, not when its time is up.
            await CancelAsync(entry, call.Stop).ConfigureAwait(false);
            throw;
        }

        if (end.Reply is not CheckReply reply)
        {
            checking.Outcome = end.Outcome;
            return;
        }

        if (ModelProblem(entry, checking, model, reply.Model, end.RuntimeVersion) is string problem)
        {
            checking.Outcome = problem;
            return;
        }

        CheckerAnswer answer = CheckerAnswer.Read(reply.Text);
        checking.Reason = CommandRules.ReasonForDisplay(answer.Reason);
        checking.AnsweredBy = CommandRules.ReasonForDisplay(reply.Model) ?? string.Empty;
        checking.Outcome = !answer.WasRead || checking.Reason is null ? CheckerOutcomes.Unread : answer.Verdict switch
        {
            CheckerVerdict.Allow => CheckerOutcomes.Allowed,
            CheckerVerdict.Deny => isStep ? CheckerOutcomes.RefusedStep : CheckerOutcomes.Refused,
            _ => CheckerOutcomes.LeftToUser,
        };
    }

    private static async Task CancelAsync(ThreadEntry entry, CancellationTokenSource stop)
    {
        Task cancelling;
        using (entry.Enter())
        {
            cancelling = entry.Check is { Ended: false } call && call.Stop == stop ? stop.CancelAsync() : Task.CompletedTask;
        }

        await cancelling.ConfigureAwait(false);
    }

    /// <summary>Why the answer of the model the reply names can't be used, whichever way it went; null when it can. Never by the alias.</summary>
    private string? ModelProblem(ThreadEntry entry, Checking checking, CheckerModel model, string? reported, string? runtimeVersion)
    {
        string[] names = reported?.Split(CheckReply.BetweenModels, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries) ?? [];
        ThreadCheckerRecord checker = checking.Checker;
        checking.Failed = names.FirstOrDefault(name => CheckerModels!.StandingOf(name, runtimeVersion) == CheckerStanding.Failed);
        if (checking.Failed is not null)
        {
            return CheckerOutcomes.FailedModel;
        }

        if (CheckerStandings.OneModel(reported) is not string one)
        {
            return checker.Untested ? null : CheckerOutcomes.UntestedModel;
        }

        if (!IsConfirmedName(checker, model, one))
        {
            using (entry.Enter())
            {
                if (ReferenceEquals(entry.Checker, checker))
                {
                    entry.CheckerReported = new ReportedModel(model, checking.Choices, one);
                    Post(entry, new ComposerChanged(Composer(entry)));
                }
            }

            return CheckerOutcomes.AnotherModel;
        }

        return checker.Untested || CheckerModels!.StandingOf(one, runtimeVersion) == CheckerStanding.Passed ? null : CheckerOutcomes.UntestedModel;
    }

    /// <summary>Starts the call, recorded on the thread before it runs, so that a stop, deletion and quit find it; null when the turn is over or Saffron is closing.</summary>
    private CheckCall? StartCheck(ThreadEntry entry, ActiveTurn turn, CheckerQuestion question, string alias, Checking checking)
    {
        using (entry.Enter())
        {
            // As for a title call: quit marks the engine stopped and then stops each thread's call under this lock.
            if (entry.Turn != turn || turn.Token.IsCancellationRequested || entry.Deleted || !lifecycle.IsReady || !ReferenceEquals(entry.Checker, checking.Checker))
            {
                return null;
            }

            CancellationTokenSource stop = new();
            TaskCompletionSource<CheckEnd> answer = new(TaskCreationOptions.RunContinuationsAsynchronously);
            Task done = Task.Run(() => RunCheckAsync(entry, question, alias, answer, stop), CancellationToken.None);
            Signals.CheckStarted?.Invoke(done);
            return entry.Check = new CheckCall(stop, answer.Task, done);
        }
    }

    /// <summary>The call and its clean-up. Never throws. The answer is given as soon as there is one or its time is up; <see cref="CheckCall.Done"/> waits for the process and the folders.</summary>
    private async Task RunCheckAsync(ThreadEntry entry, CheckerQuestion question, string alias, TaskCompletionSource<CheckEnd> answer, CancellationTokenSource stop)
    {
        string key = Guid.NewGuid().ToString("N");
        string folder = paths.ScratchDirectory(key);
        bool called = false;
        CancellationTokenSource patience = new(CheckerPatience, time);
        CancellationTokenSource linked = CancellationTokenSource.CreateLinkedTokenSource(stop.Token, patience.Token);
        CancellationTokenRegistration stopped = stop.Token.Register(() => answer.TrySetResult(new CheckEnd(CheckerOutcomes.Stopped)));
        CancellationTokenRegistration late = patience.Token.Register(() => answer.TrySetResult(new CheckEnd(CheckerOutcomes.TimedOut)));
        try
        {
            RuntimeApproval approval = await settings.RecheckAsync(linked.Token).ConfigureAwait(false);
            if (approval.Block != SendBlock.None)
            {
                answer.TrySetResult(new CheckEnd(CheckerOutcomes.Blocked));
                return;
            }

            CheckRequest request = new()
            {
                Message = question.Text,
                Instructions = CheckerQuestion.Instructions,
                ModelAlias = alias,
                WorkingDirectory = folder,
                ProviderStateDirectory = paths.ProviderStateDirectory(provider.Id.Value, key),
                Credential = settings.Credential,
                Runtime = approval.Pin,
                RuntimeUntestedAllowed = approval.UntestedAllowed,
                Timeouts = new TurnTimeouts(CheckerPatience, CheckerPatience),
            };
            called = true;
            CheckReply? reply = await provider.CheckAsync(request, new SmallCallHost(this, entry), linked.Token).ConfigureAwait(false);
            answer.TrySetResult(
                reply is null or { FailureCode: not null, WasDeclined: false } ? new CheckEnd(CheckerOutcomes.Failed)
                : reply.WasDeclined ? new CheckEnd(CheckerOutcomes.Declined)
                : new CheckEnd(CheckerOutcomes.Allowed, reply, approval.Pin?.Version));
        }
#pragma warning disable CA1031 // A check that fails in any way is the user's to answer; its outcome alone is logged, with the request.
        catch (Exception)
#pragma warning restore CA1031
        {
            answer.TrySetResult(new CheckEnd(CheckerOutcomes.Failed));
        }
        finally
        {
            if (called)
            {
                await RemoveProviderFilesAsync(key, provider.Id.Value, session: null, folder).ConfigureAwait(false);
                TryDelete(folder);
            }

            // Under the lock it is stopped under, so that nothing cancels the source once it is disposed.
            using (entry.Enter())
            {
                if (entry.Check is CheckCall mine && mine.Stop == stop)
                {
                    entry.Check = mine with { Ended = true };
                }
            }

            await stopped.DisposeAsync().ConfigureAwait(false);
            await late.DisposeAsync().ConfigureAwait(false);
            linked.Dispose();
            patience.Dispose();
            stop.Dispose();
        }
    }

    /// <summary>
    /// AC-3 and AC-12a: what the request comes to now that the rules were looked at again. An answer counts only while the switch, the model and the rule are those it was given for, and the user has said no to nothing since. Under the thread's lock.
    /// </summary>
    private string Settled(ThreadEntry entry, Checking checking, PermissionEvaluation now) =>
        now.Outcome != PermissionOutcome.Ask ? CheckerOutcomes.Changed
        : checking.Outcome is not (CheckerOutcomes.Allowed or CheckerOutcomes.Refused or CheckerOutcomes.RefusedStep or CheckerOutcomes.Stopped) ? checking.Outcome
        : entry.Checker is null ? CheckerOutcomes.SwitchedOff
        : !ReferenceEquals(entry.Checker, checking.Checker) || CheckerModels?.Current != checking.Model || now.Rule != checking.Rule || entry.UserDenials != checking.Denials ? CheckerOutcomes.Changed
        : checking.Outcome;

    /// <summary>The checker's decision, stored before anything runs or the agent is told (AC-12, AC-14). Under the thread's lock.</summary>
    private void DecideByChecker(ThreadEntry entry, PermissionRequest request, OpenToolCall call, PermissionEvaluation evaluation, Checking checking, bool allowed, string stepExecutionId, List<WriteOp> ops)
    {
        bool network = AsksForNetwork(request, evaluation);
        CheckedPayload answer = new(allowed, checking.Reason!, network ? true : null, allowed && network && Registries is { Current.Count: > 0 } ? true : null)
        {
            Model = checking.AnsweredBy,
            Sites = network ? Sorted(checking.Hosts) : null,
        };
        DecisionPayload decision = new(request.CallId, null, allowed ? Allow : Deny, PermissionBy.Checker, evaluation.Rule, null, 0, null) { Checker = answer, CommandKey = allowed ? null : checking.Key };
        ops.Add(new AppendEvent(NewEvent(entry, EventKinds.Decision, JsonSerializer.Serialize(decision, EventJson.Default.DecisionPayload), stepExecutionId, refSeq: call.Seq)));
        entry.CheckerNotes[request.CallId] = answer;
        if (!allowed)
        {
            entry.DeniedTails[request.CallId] = PermissionMessages.CheckerRefusedRow(checking.Reason!);
            entry.Refused.Add(request.CallId);
        }

        RepostOpenRow(entry, request.CallId);
    }

    /// <summary>The run's own registries, in place of those there were when it was allowed: the row says what it could reach.</summary>
    private static void NoteRegistries(ThreadEntry entry, string callId, bool registries)
    {
        using (entry.Enter())
        {
            if (entry.CheckerNotes.TryGetValue(callId, out CheckedPayload? answer) && answer is not null && (answer.Registries == true) != registries)
            {
                entry.CheckerNotes[callId] = answer with { Registries = registries ? true : null };
                RepostOpenRow(entry, callId);
            }
        }
    }

    private static void TakeBackAnswer(ThreadEntry entry, ActiveTurn turn, string callId)
    {
        using (entry.Enter())
        {
            entry.CheckerNotes.Remove(callId);
            if (entry.Turn == turn && entry.OpenCalls.TryGetValue(callId, out OpenToolCall? open))
            {
                SayNotSaved(entry, callId, open.Seq);
            }
        }
    }

    /// <summary>Whether a request that is the user's came to them with an answer of the model's: its reason is on the card and kept with the request (feature 0056, AC-2).</summary>
    private static bool IsAnswered(string? outcome) => outcome is CheckerOutcomes.LeftToUser or CheckerOutcomes.RefusedStep;

    /// <summary>
    /// Feature 0056, AC-3: the sites a command that asks for the network asks for, as the approving agent's route reads them, whoever decides; or why there are none, one of
    /// <see cref="NoSitesCodes"/>. Neither for a command that doesn't ask for it.
    /// </summary>
    private (IReadOnlyList<string>? Sites, string? None) SitesAskedFor(PermissionRequest request, PermissionEvaluation evaluation) =>
        request.Command is not string command || !AsksForNetwork(request, evaluation) ? (null, null)
        : command.Length > ApprovalRouting.LongestCommand ? (null, NoSitesCodes.NotRead)
        : NetworkCommand.Hosts(command, ProgramLookup.Resolves) is { } hosts ? (Sorted(hosts), null)
        : (null, ShellWords.Parts(command) is null ? NoSitesCodes.NotRead : NoSitesCodes.NoneRead);

    /// <summary>Feature 0056, AC-4: for a request the approving agent wasn't looked to for, that the user was asked while the switch was on; null while it is off. Its card says nothing of it.</summary>
    private static string? NotLookedTo(ThreadEntry entry, RunStepAsk? runStep) =>
        entry.Checker is null ? null
        : runStep is { IsAlwaysTheUsers: true } ? CheckerOutcomes.SeveralProjects
        : CheckerOutcomes.NotLookedTo;

    /// <summary>Sites as they are stored: canonical already, and in one order whatever the command's was.</summary>
    private static IReadOnlyList<string> Sorted(IReadOnlyList<string> hosts) => [.. hosts.Order(StringComparer.Ordinal)];

    /// <summary>What the user's card says of it; null when it says nothing.</summary>
    private CheckerCardNote? CardNoteOf(ThreadEntry entry, string? outcome, Checking? checking) =>
        checking is not null && outcome is not null && CheckerOutcomes.CardReason(outcome) is CheckerCardReason why
            ? new CheckerCardNote(why, IsAnswered(outcome) ? checking.Reason : null, checking.Refused)
            {
                Model = why == CheckerCardReason.ConfirmModel ? CheckerNow(entry)?.Name : why == CheckerCardReason.ModelFailed ? checking.Failed : null,
            }
            : null;

    /// <summary>Shows an open call's row again with what the checker does now. Under the thread's lock.</summary>
    private static void RepostOpenRow(ThreadEntry entry, string callId)
    {
        if (entry.OpenCalls.TryGetValue(callId, out OpenToolCall? open))
        {
            PostOpenRow(entry, open, open.Shown ?? open.Row(ToolCallStatus.Running));
        }
    }

    private static CheckerNote? CheckerNoteOf(ThreadEntry entry, OpenToolCall open) =>
        !entry.CheckerNotes.TryGetValue(open.CallId, out CheckedPayload? answer) ? null
        : answer is null ? new CheckerNote(CheckerDecision.Deciding)
        : EventProjection.NoteOf(answer, open.Run);

    private void LogCheck(ThreadEntry entry, Checking checking, string outcome)
    {
        long milliseconds = (long)time.GetElapsedTime(checking.Started).TotalMilliseconds;
        RequestChecked(logger, entry.Id, outcome, milliseconds);
    }

    /// <summary>AC-19: an outcome of <see cref="CheckerOutcomes"/>, how long it took and the thread's id. Never the command, a message, the reason or a model's words.</summary>
    [LoggerMessage(EventId = 1317, Level = LogLevel.Information, Message = "An approval went through the checker: {Outcome}, {Milliseconds} ms, thread {ThreadId}")]
    private static partial void RequestChecked(ILogger logger, string threadId, string outcome, long milliseconds);
}

/// <summary>How a check's call ended: with a reply, or with the outcome that says why there is none.</summary>
/// <param name="RuntimeVersion">The version of the provider's program that gave the reply.</param>
internal sealed record CheckEnd(string Outcome, CheckReply? Reply = null, string? RuntimeVersion = null);

/// <summary>What a reply said answers in place of the model that was expected (feature 0046).</summary>
/// <param name="Set">The model as it was set and known when it was asked.</param>
/// <param name="Choices"><see cref="CheckerModels.Choices"/> then.</param>
/// <param name="Model">The exact model that answered.</param>
internal sealed record ReportedModel(CheckerModel Set, int Choices, string Model);

/// <summary>A thread's check under way, or its last one (feature 0046).</summary>
/// <param name="Answer">Completes with the first of its reply, its stop and the end of its time.</param>
/// <param name="Done">Completes when its process and its folders are gone.</param>
/// <param name="Ended">Set under the thread's lock before <paramref name="Stop"/> is disposed.</param>
internal sealed record CheckCall(CancellationTokenSource Stop, Task<CheckEnd> Answer, Task Done, bool Ended = false);
