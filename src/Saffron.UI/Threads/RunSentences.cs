using System.Globalization;
using Saffron.Contracts.Connections;
using Saffron.Contracts.Hosting;
using Saffron.Contracts.Providers;
using Saffron.Contracts.Threads;
using Saffron.UI.Workspace;

namespace Saffron.UI.Threads;

/// <summary>The names a sentence puts in. They come from the provider's card, never from this project.</summary>
/// <param name="Provider">The provider's name as its adapter writes it.</param>
/// <param name="Credential">What the provider's card calls its credential.</param>
/// <param name="Runtime">The program the provider needs on this machine.</param>
/// <param name="RuntimeVersion">That program's version, when it was found.</param>
/// <param name="ModelFamily">What a reply's model line names the models by (DQ-17); null: the provider's name.</param>
/// <param name="Account">What the user has an account with ("Connect … to start", DQ-15); the adapter writes it.</param>
public sealed record ProviderWords(
    string Provider, string Credential, string Runtime, string? RuntimeVersion, string? ModelFamily = null, string Account = "your provider")
{
    /// <summary>The first word of a reply's model line.</summary>
    public string ModelLineName => ModelFamily ?? Provider;

    /// <summary>What a sentence says before any provider card has arrived.</summary>
    public static ProviderWords Unknown { get; } = new("Your provider", "token", "The agent runtime", null);
}

/// <summary>
/// Every sentence the UI writes about a run that broke or cannot start (feature brief 0001, sections 4.4 and
/// 5.3). The engine sends a kind; the words are here, as templates: no provider, credential or program is
/// named in this file.
/// </summary>
public static class RunSentences
{
    /// <summary>The first-run card's title (DQ-15, FirstRun.dc.html).</summary>
    public static string FirstRunTitle(ProviderWords words) => $"Connect {words.Account} to start";

    /// <summary>The first-run card's sentence (DQ-15, FirstRun.dc.html).</summary>
    public static string FirstRunSentence(ProviderWords words) => $"Saffron runs {words.Runtime} with your {words.Credential}. Add it on Providers.";

    /// <summary>The line above a composer that cannot send, or null when nothing needs saying.</summary>
    public static string? ForBlock(SendBlock block, ProviderWords words) => block switch
    {
        SendBlock.CredentialMissing => $"Add your {words.Credential} in Settings to start a thread.",
        SendBlock.CredentialRejected => $"{words.Provider} didn't accept your {words.Credential}.",
        SendBlock.SecretStoreUnavailable => "Saffron can't reach your keychain.",
        SendBlock.SecretStoreLocked => "Your keychain is locked.",
        SendBlock.RuntimeMissing => $"{words.Runtime} isn't installed, or isn't on your PATH.",
        SendBlock.RuntimeNotTrusted => $"Saffron won't run {words.Runtime} until it has been checked. See Providers in Settings.",

        // Feature 0004, sections 2.5, 4.1 and 7.4. PLACEHOLDER (DQ-51, DQ-54): no frame draws them.
        SendBlock.ProjectMissing => "This project's folder was moved or deleted.",
        SendBlock.WorktreeFailed => "Saffron couldn't make a worktree for this thread. Your text is kept: send it again, or choose My checkout.",

        SendBlock.WorktreeHooks or SendBlock.WorktreeFilters or SendBlock.WorktreeSettings or SendBlock.WorktreeProgramLeftOut => WorktreeRefusals.ForStart(block, setting: null)?.Line,
        SendBlock.BaseBranchGone => "That base branch no longer exists. Choose another one.",
        SendBlock.IsolationNotChecked => $"Saffron hasn't yet checked that {words.Runtime} ignores a project's own settings. See Providers in Settings.",
        SendBlock.NotSaved => NotSaved,

        // Owner, 2026-12-08. PLACEHOLDER (DQ-183): no frame draws a workflow waiting at a step Saffron runs itself.
        SendBlock.RetryOwnStep => OwnStepFailed,
        SendBlock.RunOwnStepAgain => OwnStepStopped,

        // Feature 0036, AC-12. Provisional (DQ-257): no frame draws a thread whose worktree went when its pull request merged.
        SendBlock.WorktreeRemoved => WorktreeRemoved,

        // Feature 0037, AC-13. DQ-264: no frame draws a queued thread's own view.
        SendBlock.Queued => QueuedThread,

        // Feature 0037, AC-18. DQ-269.
        SendBlock.PausedSinceReopened => PausedThread,
        _ => null,
    };

    /// <summary>
    /// True when the way out of <paramref name="block"/> is on the Providers page. A missing project, a worktree that
    /// could not be made and a base that went are fixed in the form itself (feature 0004).
    /// </summary>
    public static bool BlockLeadsToProviders(SendBlock block) => block is not (SendBlock.None or SendBlock.ThreadBusy or SendBlock.AwaitingApproval
        or SendBlock.ProjectMissing or SendBlock.WorktreeFailed or SendBlock.WorktreeHooks or SendBlock.WorktreeFilters or SendBlock.WorktreeSettings or SendBlock.WorktreeProgramLeftOut or SendBlock.BaseBranchGone or SendBlock.NotSaved
        or SendBlock.RetryOwnStep or SendBlock.RunOwnStepAgain or SendBlock.WorktreeRemoved or SendBlock.Queued or SendBlock.PausedSinceReopened);

    /// <summary>Feature 0037, AC-13. DQ-264: the line above a queued thread's composer, beside <see cref="StartNow"/>.</summary>
    public const string QueuedThread = "This thread is queued. It starts when a running thread finishes.";

    /// <summary>
    /// The same line with the reason the provider holds the whole queue, in All threads' own words (DQ-264). No running
    /// thread's end starts it then.
    /// </summary>
    public static string ForQueuedThread(SendBlock queueBlock, ProviderWords words) =>
        queueBlock == SendBlock.None ? QueuedThread
        : queueBlock == SendBlock.PausedSinceReopened ? PausedThread
        : $"This thread is queued. {AllThreadsSentences.ForQueue(queueBlock, words)}.";

    /// <summary>
    /// Feature 0037, AC-18. DQ-269: the line of a thread that was queued when Saffron last closed, beside
    /// <see cref="StartNow"/> and <see cref="ResumeQueue"/>.
    /// </summary>
    public const string PausedThread = "This thread is paused. It was queued when Saffron closed.";

    /// <summary>Feature 0037, AC-18. DQ-269: lets every paused thread go, from one paused thread's own view.</summary>
    public const string ResumeQueue = "Resume queue";

    /// <summary>Feature 0037 (WsAll): begins a queued thread now, over the cap.</summary>
    public const string StartNow = "Start now";

    /// <summary>Feature 0037, AC-13. DQ-264: the header's word while a thread waits in the queue.</summary>
    public const string Queued = "Queued";

    /// <summary>DQ-433: a thread the user stopped, in its header, and its mark's name in the side panel.</summary>
    public const string StoppedByYou = "Stopped by you";

    /// <summary>Feature 0036, AC-12 (DQ-257): the composer's line once the merge watch removed the thread's worktree.</summary>
    public const string WorktreeRemoved = "This thread's worktree was removed after the merge. Start a new thread to go on.";

    /// <summary>
    /// Feature 0016, stream B. PLACEHOLDER (DQ-172): what the composer or a card says when Saffron could not save the
    /// answer or the message, and nothing happened; the user can send it again.
    /// </summary>
    public const string NotSaved = "Saffron couldn't save that, so nothing happened. Try again.";

    /// <summary>
    /// Owner, 2026-12-08. PLACEHOLDER (DQ-183): the line above the composer when a workflow's run or report step failed. Saffron
    /// runs that step itself, so a message would reach no agent; the failure card's Retry runs it again.
    /// </summary>
    public const string OwnStepFailed = "Saffron runs this step itself, so it takes no message. Use Retry to run it again, or Stop.";

    /// <summary>Owner, 2026-12-08. PLACEHOLDER (DQ-183): the same line when that step was stopped; its button is <see cref="RunItAgain"/>.</summary>
    public const string OwnStepStopped = "Saffron runs this step itself, so it takes no message.";

    /// <summary>Owner, 2026-12-08. PLACEHOLDER (DQ-183): the button on the line above a composer at a stopped run or report step.</summary>
    public const string RunItAgain = "Run it again";

    /// <summary>The rounds card's buttons (WsRounds). "Take over in the terminal" is not drawn until slice 7.</summary>
    public const string OneMoreRound = "One more round";
    public const string AcceptAsItIs = "Accept as it is";
    public const string Stop = "Stop";

    /// <summary>The rounds card's sentence (WsRounds).</summary>
    public const string RoundsBody = "The workflow is set to ask you when rounds run out. Your choice applies to this thread only.";

    /// <summary>
    /// Feature 0028: the rounds card when a round changed nothing; "the same checks failed" only for a loop that runs a check
    /// (round 2).
    /// </summary>
    public static string UnchangedTitle(int round, bool checks) =>
        checks
            ? string.Create(System.Globalization.CultureInfo.InvariantCulture, $"Round {round} changed nothing: the same checks failed.")
            : string.Create(System.Globalization.CultureInfo.InvariantCulture, $"Round {round} changed nothing.");

    /// <summary>Feature 0028: under <see cref="UnchangedTitle"/>.</summary>
    public const string UnchangedBody = "Another round would likely do the same. Your choice applies to this thread only.";

    /// <summary>
    /// Feature 0028, round 2 (infosec I-1): under <see cref="UnchangedTitle"/>, the part of the loop's condition not met first:
    /// the agent that has not met it, or the sign-off not given.
    /// </summary>
    public static string UnchangedBodyFor(string? agent, string? gate) => (agent, gate) switch
    {
        (_, not null) => "Your sign-off hasn't been given. " + UnchangedBody,
        (not null, _) => $"The {agent} agent still hasn't met the loop's condition. " + UnchangedBody,
        _ => UnchangedBody,
    };

    /// <summary>Feature 0028: the rounds card when an agent said it is blocked.</summary>
    public static string BlockedTitle(string? agent) => agent is null ? "An agent says it is blocked" : $"The {agent} agent says it is blocked";

    /// <summary>DQ-236: over the box with a blocked agent's own words, which come before Saffron's sentence.</summary>
    public const string WhatItSaid = "What it said";

    /// <summary>Feature 0028: under <see cref="BlockedTitle"/> in a loop.</summary>
    public const string BlockedBody = "The loop stopped, and the steps after this agent did not run this round. Your choice applies to this thread only.";

    /// <summary>ADR 0069, amendment 2: under <see cref="BlockedTitle"/> when the round changed the folder and ran to its end.</summary>
    public const string BlockedRoundRanBody = "The rest of this round ran, then the loop stopped. Your choice applies to this thread only.";

    /// <summary>ADR 0069, amendment 2: under <see cref="BlockedTitle"/> when that round also met the loop's condition.</summary>
    public const string BlockedRoundMetBody = "The rest of this round ran and passed, but the agent says it is blocked. Your choice applies to this thread only.";

    /// <summary>Feature 0028: under <see cref="BlockedTitle"/> for a step outside a loop.</summary>
    public const string BlockedOutsideLoopBody = "The workflow paused at this step. Your choice applies to this thread only.";

    /// <summary>Feature 0028: One more round's label for a blocked step outside a loop, which runs that step again.</summary>
    public const string TryAgain = "Try again";

    private static readonly string[] CountWords = ["No", "One", "Two", "Three", "Four", "Five", "Six", "Seven", "Eight", "Nine", "Ten"];

    /// <summary>
    /// The rounds card's title, from fixed words and the agent's name only (WsRounds: "Three rounds used, and the reviewer
    /// still has one finding"). PLACEHOLDER (DQ-166): the frame's ending is the reviewer's own summary, which a general
    /// condition does not give.
    /// </summary>
    public static string RoundsTitle(int rounds, string? agent, string? gate = null)
    {
        string count = rounds >= 0 && rounds < CountWords.Length ? CountWords[rounds] : rounds.ToString(System.Globalization.CultureInfo.InvariantCulture);
        string used = $"{count} {(rounds == 1 ? "round" : "rounds")} used";
        if (gate is not null)
        {
            // Feature 0028, round 2 (infosec I-1).
            return $"{used}, and your sign-off still hasn't been given";
        }

        return agent is null
            ? $"{used}, and the loop's condition still isn't met"
            : $"{used}, and the {agent} agent still hasn't met the loop's condition";
    }

    /// <summary>The sign-off card's title (ThreadCards, DQ-10): "Your sign-off: " and the gate's id.</summary>
    public static string GateTitle(string step) => $"Your sign-off: {step}";

    /// <summary>The sign-off card's buttons (ThreadCards, DQ-10).</summary>
    public const string Approve = "Approve";

    /// <summary>Feature 0023, AC-9 (DQ-229, the owner's words; the look is the sign-off card's): the check failed on the starting code.</summary>
    public const string CheckFailsBefore = "The check fails before any change.";

    /// <summary>The same of a check of several projects, with those it fails in: "… in 2 of 6 projects: infra/, mcp/." (feature 0051, AC-22).</summary>
    public static string CheckFailsBeforeIn(string? projects) => projects is null ? CheckFailsBefore : $"{CheckFailsBefore.TrimEnd('.')} in {projects}";

    /// <summary>Under it: why Saffron asks (DQ-229).</summary>
    public const string CheckFailsBeforeBody = "Saffron ran it before the first step, so what fails here was already failing.";

    /// <summary>Over the check's own last lines (DQ-229).</summary>
    public const string ItsLastLines = "Its last lines";

    /// <summary>Feature 0023, AC-9: the check's question's way on, in the place of Approve.</summary>
    public const string CarryOn = "Carry on";
    public const string RequestChanges = "Request changes";

    /// <summary>What a screen reader is told once when a rounds or sign-off card appears (as the approval card's, section 6.3).</summary>
    public const string WorkflowWaiting = "The workflow is waiting for you";

    /// <summary>
    /// The sign-off card's line under its fields, in a loop (ThreadCards: "Request changes sends your message to the
    /// architect and goes round again: round 1 of 3."); "round 2" alone when the loop has no cap.
    /// </summary>
    /// <remarks>PLACEHOLDER (DQ-177): in the loop's last round there is no round after it, so the line says "the last" in
    /// place of "goes round again"; no frame draws that case.</remarks>
    public static string GateHint(string agent, int round, int? maxRounds)
    {
        System.Globalization.CultureInfo invariant = System.Globalization.CultureInfo.InvariantCulture;
        if (maxRounds is int max && round >= max)
        {
            return string.Create(invariant, $"Request changes sends your message to the {agent}: round {round} of {max}, the last.");
        }

        string cap = maxRounds is int limit ? string.Create(invariant, $" of {limit}") : string.Empty;
        return string.Create(invariant, $"Request changes sends your message to the {agent} and goes round again: round {round}{cap}.");
    }

    /// <summary>The filler at the end of the sign-off card's buttons (ThreadCards).</summary>
    public const string WorkflowPaused = "The workflow is paused";

    /// <summary>PLACEHOLDER (DQ-167): Request changes with nothing in the composer; nothing is sent.</summary>
    public const string FeedbackNeeded = "Write what should change in the message box, then press Request changes.";

    /// <summary>
    /// PLACEHOLDER (DQ-176): the composer's placeholder while a gate that takes no Request changes waits:
    /// it cannot send until the card is answered (review of stream B, M4).
    /// </summary>
    public const string AnswerTheCardFirst = "Answer the card above first";

    /// <summary>
    /// Issue #36. DQ-281: the composer's placeholder while a rounds card waits: sending is <paramref name="round"/>,
    /// the card's own button (<see cref="OneMoreRound"/> or <see cref="TryAgain"/>), with the text as its note.
    /// </summary>
    public static string RoundNotePlaceholder(string round) => $"Add a note to go with {round}";

    /// <summary>
    /// Issue #36. DQ-281: the line above the composer once a note is typed there, where the placeholder no longer
    /// shows: which answer sends it, and what becomes of it with the others.
    /// </summary>
    public static string RoundNoteTyped(string round) => $"This goes with {round}. {AcceptAsItIs} and {Stop} leave it here, not sent.";

    /// <summary>PLACEHOLDER (DQ-167): the composer's placeholder while a gate waits: sending is Request changes with the text.</summary>
    public const string GateNotePlaceholder = "Say what should change";

    /// <summary>The sentence of an error row in a thread.</summary>
    public static string ForError(RunErrorKind kind, DateTimeOffset? retryAfter, ProviderWords words, TimeZoneInfo zone) => kind switch
    {
        RunErrorKind.CredentialMissing => $"Add your {words.Credential} in Settings to start a thread.",
        RunErrorKind.CredentialRejected => $"{words.Provider} didn't accept your {words.Credential}.",
        RunErrorKind.SecretStoreUnavailable => "Saffron can't reach your keychain.",
        RunErrorKind.RuntimeMissing => $"{words.Runtime} isn't installed, or isn't on your PATH.",
        RunErrorKind.RuntimeIncompatible => words.RuntimeVersion is { } version
            ? $"This version of {words.Runtime} ({version}) doesn't behave the way Saffron expects. See Providers in Settings."
            : $"This version of {words.Runtime} doesn't behave the way Saffron expects. See Providers in Settings.",
        RunErrorKind.UsageLimit => retryAfter is { } at
            ? $"You've reached your plan's usage limit. It resets at {TimeZoneInfo.ConvertTime(at, zone).ToString("HH:mm", CultureInfo.InvariantCulture)}."
            : "You've reached your plan's usage limit.",
        RunErrorKind.ModelUnavailable => "This model isn't available on your plan.",
        RunErrorKind.ProviderError => "The run stopped because of a provider error. Send a message to try again.",
        RunErrorKind.TimedOut => "The run stopped responding.",
        RunErrorKind.ProcessExited => "The run stopped unexpectedly. Send a message to continue.",
        RunErrorKind.Interrupted => "The run was interrupted. Send a message to continue.",
        RunErrorKind.StorageFailed => "Saffron couldn't save this thread. Send a message to try again.",
        RunErrorKind.RuntimeNotTrusted => $"Saffron won't run {words.Runtime} until it has been checked. See Providers in Settings.",

        // PLACEHOLDER (the second review, pending the owner's review): neither has a frame.
        RunErrorKind.FolderUnsafe => $"This thread's folder holds a file Saffron won't run {words.Runtime} next to. Delete this thread, or start a new one.",
        // An old row only (feature 0006, D-8): commands now run in Saffron's own sandbox, so there is no fix to point at.
        RunErrorKind.SandboxUnavailable => $"{words.Runtime}'s sandbox couldn't run commands on this machine. Commands now run in Saffron's own sandbox: send a new message to carry on.",
        RunErrorKind.WorkspaceMissing => "This thread's folder was moved or deleted.",
        RunErrorKind.SandboxCheckoutGit => $"{words.Runtime} can't run commands in your own checkout with this version. Start a New worktree thread to run commands.",
        RunErrorKind.RuntimeManaged => $"{words.Runtime} has settings on this computer that Saffron can't check, such as ones an administrator put there, so Saffron won't run it. See Providers in Settings.",
        RunErrorKind.ClosedWhileWaiting => "Saffron was closed while the agent was waiting for you. Retry asks again.",
        RunErrorKind.OutputInvalid => "The agent didn't return the fields it declares.",

        // DQ-127, as built (feature 0007; review 0001, 3a M-1).
        RunErrorKind.AgentCopyUnreadable => "Saffron can't read this thread's copy of its agent. Start a new thread to run the agent.",

        // DQ-147, as built (feature 0013, section 3).
        RunErrorKind.WorkflowCopyUnreadable => "Saffron can't read this thread's copy of its workflow. Start a new thread to run the workflow.",

        // PLACEHOLDER, DQ-171 (feature 0016, section 4): no frame draws on_exhausted: fail; WsRounds draws ask.
        RunErrorKind.RoundsExhausted => "The loop used all its rounds and its condition still isn't met. Retry runs one more round.",

        // PLACEHOLDER, DQ-179 (feature 0016, section 6): no frame draws a run step that was denied or could not run.
        RunErrorKind.RunDenied => "The workflow's command wasn't allowed, so the step stopped. Retry asks again.",
        RunErrorKind.RunFailed => "The workflow's command couldn't run. Its row says why. Retry runs it again.",

        // DQ-270 (ADR 0079): no frame draws a command whose status was lost. It ran; its row says the same.
        RunErrorKind.RunStatusUnknown => "Saffron couldn't read how the workflow's command ended, so it doesn't count as passed. Retry runs it again.",

        // PLACEHOLDER, DQ-180 (feature 0016, section 8): no frame draws a report that could not be written.
        RunErrorKind.ReportRefused => "Saffron couldn't write the workflow's report in this thread's folder. Retry writes it again.",
        _ => "The run stopped.",
    };

    /// <summary>True when the error row offers a button to the Providers page.</summary>
    public static bool ErrorLeadsToProviders(RunErrorKind kind) => kind is RunErrorKind.CredentialMissing
        or RunErrorKind.CredentialRejected or RunErrorKind.SecretStoreUnavailable or RunErrorKind.RuntimeMissing or RunErrorKind.RuntimeIncompatible or RunErrorKind.RuntimeNotTrusted
        or RunErrorKind.RuntimeManaged;

    /// <summary>
    /// True when a failure card that cannot be retried offers Open Providers. A thread whose folder is unsafe, and a
    /// sandbox that cannot run commands (X2b-I6), a missing folder and commands that cannot run in a checkout (feature
    /// 0004, Z-3) cannot be fixed there, nor a copy of an agent that cannot be read (DQ-127): the card offers Stop the
    /// thread only (pending the owner's review).
    /// </summary>
    public static bool CardLeadsToProviders(RunErrorKind kind) =>
        kind is not (RunErrorKind.FolderUnsafe or RunErrorKind.SandboxUnavailable or RunErrorKind.WorkspaceMissing or RunErrorKind.SandboxCheckoutGit
            or RunErrorKind.AgentCopyUnreadable or RunErrorKind.WorkflowCopyUnreadable);

    /// <summary>The failure card's title in a single-agent thread (ThreadCards, DQ-32). A workflow step's card is WsFailed's.</summary>
    public const string FailureTitle = "The run stopped";

    /// <summary>The failure card's Retry (ThreadCards, DQ-32).</summary>
    public const string Retry = "Retry";
    public const string StopTheThread = "Stop the thread";
    public const string OpenProviders = "Open Providers";

    /// <summary>The second miss's card: opens the agent on Agents and skills so its declaration can be fixed (DQ-86).</summary>
    public const string OpenTheAgent = "Open the agent";

    /// <summary>The composer's placeholder while the failure card offers Retry (WsFailed).</summary>
    public const string RetryNotePlaceholder = "Add a note for when it resumes";

    /// <summary>The thread header's status while it works (DQ-17): before the first text of a reply, and once it arrives.</summary>
    public const string Thinking = "Thinking";
    public const string Working = "Working";

    /// <summary>The line under a message that was cut off (DQ-17), and the name of the dots under a block still arriving.</summary>
    public const string Interrupted = "Interrupted";
    public const string Writing = "Writing";

    /// <summary>The Retried divider's word (DQ-33).</summary>
    public const string RetriedLabel = "Retried";

    /// <summary>A time of day as the frames write it, "14:32", in <paramref name="zone"/>; empty when there is none.</summary>
    public static string ClockTime(DateTimeOffset? at, TimeZoneInfo zone) =>
        at is { } when ? TimeZoneInfo.ConvertTime(when, zone).ToString("HH:mm", CultureInfo.InvariantCulture) : string.Empty;

    /// <summary>
    /// The failure card's paragraph (ThreadCards, DQ-32): the kind's own sentence, then, when a retryable run had
    /// finished a tool call, "Everything up to the last tool call is saved." The card's buttons say what to do, so its
    /// sentence never says to send a message; a usage limit's ends at the reset time (DQ-18), and closed while waiting
    /// has its own (DQ-42).
    /// </summary>
    public static string ForFailureCard(FailureCard card, ProviderWords words, TimeZoneInfo zone)
    {
        ArgumentNullException.ThrowIfNull(card);
        string kind = card.Kind switch
        {
            RunErrorKind.ProviderError => "The run stopped because of a provider error.",
            RunErrorKind.ProcessExited => "The run stopped unexpectedly.",
            RunErrorKind.Interrupted => "The run was interrupted.",
            RunErrorKind.StorageFailed => "Saffron couldn't save this thread.",

            // AgentsSheet, "When the second reply doesn't match" (DQ-86).
            RunErrorKind.OutputInvalid when card.AskedAgain => "The agent didn't return the fields it declares. It was asked twice.",

            // DQ-132, as built: the first reply missed and there was no session to ask again in (review 0001, 3b n6).
            RunErrorKind.OutputInvalid => "The agent didn't return the fields it declares.",

            // DQ-287 (issue #76): an earlier build could not read the copy and this one can.
            RunErrorKind.WorkflowCopyUnreadable when card.CanRetry =>
                "Saffron couldn't read this thread's copy of its workflow before, but it can now. Retry carries on from here.",
            _ => ForError(card.Kind, card.RetryAfter, words, zone),
        };
        bool saysSaved = card.CanRetry && card.ToolCallsFinished > 0 && card.Kind is not (RunErrorKind.UsageLimit or RunErrorKind.ClosedWhileWaiting or RunErrorKind.OutputInvalid
            or RunErrorKind.WorkflowCopyUnreadable);
        return saysSaved ? $"{kind} {EverythingSaved}" : kind;
    }

    private const string EverythingSaved = "Everything up to the last tool call is saved.";

    /// <summary>The status word at the right of a tool row (DQ-34).</summary>
    public static string ToolStatus(ToolCallStatus status) => status switch
    {
        ToolCallStatus.Succeeded => "done",
        ToolCallStatus.Running => "running",
        ToolCallStatus.Failed => "failed",
        ToolCallStatus.Denied => "denied",
        ToolCallStatus.Interrupted => "interrupted",
        ToolCallStatus.WaitingForYou => "waiting for you",
        ToolCallStatus.Refused => "refused",
        _ => string.Empty,
    };

    /// <summary>
    /// The status word led by who decided (DQ-41, ThreadCards "Once answered"): "allowed once · done",
    /// "always allowed · failed"; the user's no is "denied by you" alone.
    /// </summary>
    public static string ToolStatus(ToolCallStatus status, ToolCallDecision decision) => decision switch
    {
        ToolCallDecision.DeniedByYou when status == ToolCallStatus.Denied => "denied by you",
        _ => LedBy(decision, runs: status == ToolCallStatus.Running) + ToolStatus(status),
    };

    /// <summary>DQ-270 (CommandRows): the word of a command that ran and whose end couldn't be read: neither a failure nor a pass. Who decided leads it as any other's.</summary>
    public static string StatusUnknown(ToolCallDecision decision)
    {
        const string word = "unknown";
        string done = ToolStatus(ToolCallStatus.Succeeded);
        string led = ToolStatus(ToolCallStatus.Succeeded, decision);
        return led[..^done.Length] + word;
    }

    /// <summary>DQ-276 (CommandRows): after a search's filter, when Saffron had it leave git folders out.</summary>
    public const string NotInGit = " · not in .git";

    /// <summary>
    /// Feature 0038, AC-10 (words: DQ-283): a finished check of one of Saffron's own files says what it found in place of "done".
    /// </summary>
    public static string ToolStatus(ToolCallStatus status, ToolCallDecision decision, FileCheckResult check) => (status, check) switch
    {
        (ToolCallStatus.Succeeded, FileCheckResult.Loads) => "loads",
        (ToolCallStatus.Succeeded, FileCheckResult.DoesNotLoad) => "doesn't load",
        _ => ToolStatus(status, decision),
    };

    /// <summary>
    /// DQ-298, DQ-299, DQ-307 (feature 0047, item 7): the word of a call of a connection's tool; one that was sent and broken off says where. Who let it through leads, as on a
    /// command's row (DQ-424, H-S20), only of one that was let through.
    /// </summary>
    public static string ConnectionCallStatus(ToolCallStatus status, ToolCallDecision decision, ConnectionCallEnd end) => (status, decision, end) switch
    {
        (_, _, ConnectionCallEnd.CutOff) => LedBy(decision) + "cut off",
        (_, _, ConnectionCallEnd.NotDelivered) => LedBy(decision) + "not delivered",
        (ToolCallStatus.Denied, not ToolCallDecision.DeniedByYou, _) or (ToolCallStatus.Refused or ToolCallStatus.WaitingForYou, _, _) => ToolStatus(status),
        _ => ToolStatus(status, decision),
    };

    /// <summary>Who let a call through, before how it went; empty when that isn't recorded, or nobody did.</summary>
    private static string LedBy(ToolCallDecision decision, bool runs = false) => decision switch
    {
        ToolCallDecision.AllowedOnce => "allowed once · ",
        ToolCallDecision.AlwaysAllowed => "always allowed · ",

        // A project's command allowed for the thread (feature 0023, AC-11; DQ-230), or one a thread allowance covered (feature 0031, AC-4).
        ToolCallDecision.AllowedForThread or ToolCallDecision.AllowedByThreadAllowance => "allowed for this thread · ",

        // PLACEHOLDER (DQ-588): nobody was asked, so it doesn't say that anybody allowed it (feature 0056, AC-11).
        ToolCallDecision.RanUnasked => runs ? "without asking · " : "ran without asking · ",
        _ => string.Empty,
    };

    /// <summary>
    /// Feature 0047, infosec L-1: who let a connection's call through, over its input and result, in a sentence. Empty when it
    /// isn't known, or it wasn't let through.
    /// </summary>
    public static string ConnectionCallAllowedBy(ToolCallDecision decision) => decision switch
    {
        ToolCallDecision.AllowedOnce => "You allowed this call once.",
        ToolCallDecision.AllowedByThreadAllowance => "You allowed this tool in this thread.",
        ToolCallDecision.AlwaysAllowed => "This tool is set to Allow.",
        _ => string.Empty,
    };

    /// <summary>The approval card's title (feature 0003, section 6.2). A Scratchpad thread has no workflow step to name (DQ-35).</summary>
    public const string ApprovalTitle = "The agent wants to run a command";

    /// <summary>PLACEHOLDER (DQ-168, feature 0016, section 6): a workflow's run step's card names the workflow.</summary>
    public static string WorkflowApprovalTitle(string workflow, int commands = 1) =>
        commands < 2 ? $"{workflow} wants to run a command" : string.Create(CultureInfo.InvariantCulture, $"{workflow} wants to run {commands:N0} commands");

    /// <summary>
    /// Infosec L-1 (feature 0016's final review; DQ-187): where a run step's command came from, on its own
    /// line over the command (CommandCards, DQ-238): the project command's source and name (feature 0034, AC-9; DQ-238), or whose workflow file it
    /// is written in. A source written before feature 0034 reads as the project's file.
    /// </summary>
    public static string RunSource(RunCommandSource source)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (source.ProjectCommand is string name)
        {
            return CommandSource(source.Origin, name);
        }

        return source.WorkflowFrom switch
        {
            AgentOrigin.EveryProject => $"From the workflow file in ~/{AppIdentity.GlobalFolderName}.",
            AgentOrigin.Saffron => "From Saffron's own workflow file.",
            _ => "From the workflow file in this project.",
        };
    }

    /// <summary>The acceptance card's title (DQ-237; feature 0034, AC-7).</summary>
    public const string AcceptCommandsTitle = "Accept this project's commands?";

    /// <summary>What the bar over the whole window says of that card (feature 0050, AC-6a).</summary>
    public static string HowManyCommands(int count) => count == 1 ? "1 command" : string.Create(CultureInfo.InvariantCulture, $"{count} commands");

    /// <summary>What accepting does, under the card's title (DQ-237; its last sentence is a PLACEHOLDER, feature 0056, AC-14).</summary>
    public const string AcceptCommandsBody = "Accepted commands are listed to this project's agents and can be allowed for a thread. While a model answers for you, they run without asking.";

    /// <summary>What Not now does, by the buttons (DQ-237, in infosec's words): a workflow still runs a command that isn't accepted, asking (ADR 0074, point 7).</summary>
    public const string NotNowLeaves = "Not now leaves them unlisted. A workflow can still run them, asking you each time, and the next thread asks you again.";

    /// <summary>At the right of the acceptance card's buttons (CommandCards).</summary>
    public const string CommandsWaiting = "The thread waits for your answer";

    /// <summary>The card's buttons (DQ-237): Accept raised, not filled, and Not now a ghost.</summary>
    public const string AcceptCommands = "Accept";

    /// <inheritdoc cref="AcceptCommands"/>
    public const string NotNow = "Not now";

    /// <summary>
    /// DQ-237 (review round 2, Major 1): under a card's line another source overrides, which Accept trusts too.
    /// </summary>
    public static string ShadowedNote(ProjectCommandOrigin by) => by switch
    {
        ProjectCommandOrigin.User => "Not used while your own command sets this name.",
        ProjectCommandOrigin.Detected => "Not used while Saffron's detected command sets this name.",
        ProjectCommandOrigin.Agent => "Not used while an agent's command sets this name.",
        _ => $"Not used while this project's {AppIdentity.ProjectFolderName}/commands.yml sets this name.",
    };

    /// <summary>DQ-238 (CommandCards; feature 0034, AC-9): "test · Detected by Saffron": the project command's name, then where it came from. No name in an older record.</summary>
    public static string CommandSource(ProjectCommandOrigin origin, string? name) => name is null ? CommandSource(origin) : $"{name} · {CommandSource(origin)}";

    /// <summary>Where a project's command came from.</summary>
    public static string CommandSource(ProjectCommandOrigin origin) => origin switch
    {
        ProjectCommandOrigin.Detected => "Detected by Saffron",
        ProjectCommandOrigin.Agent => "Named by an agent",
        ProjectCommandOrigin.User => "Yours, from Settings",
        _ => $"From this project's {AppIdentity.ProjectFolderName}/commands.yml",
    };

    /// <summary>
    /// DQ-303 (feature 0047; feature 0039, AC-7): the title of the card that asks about a connection's tool. A project's name is a repository's own word, so it comes last
    /// and is cut; <see cref="WholeProject"/> has the rest.
    /// </summary>
    public static string ConnectionApprovalTitle(ConnectionAsk ask)
    {
        ArgumentNullException.ThrowIfNull(ask);
        string whose = ask.Project is null ? string.Empty : ", from the project " + ConnectionWords.CutProject(ask.Project);
        return $"{ask.Agent ?? "The assistant"} wants to use {ask.Connection}{whose}";
    }

    /// <summary>Under a title that has only the beginning of a project's name (review 0003, row 27).</summary>
    public static string WholeProject(string name) => $"The project's whole name: {name}";

    /// <summary>The filler at the end of the card's buttons, with the agent's name as the title has it.</summary>
    /// <param name="agent">Null for Saffron's own assistant.</param>
    public static string NamedAgentPaused(string? agent) => $"The {agent ?? "assistant"} is paused";

    /// <summary>DQ-303: before the tool's name.</summary>
    public const string ToolLabel = "Tool";

    /// <summary>DQ-295: why the card is there, when nothing else says so.</summary>
    public const string ToolAsks = "This tool is set to Ask me.";

    /// <summary>DQ-341 (feature 0040, AC-25): something of the project's asks.</summary>
    public static string AsksForProject(ConnectionAskOrigin origin) => origin == ConnectionAskOrigin.ProjectWorkflow
        ? "In a workflow from the project, a connection's tool asks every time."
        : "This agent comes from the project, so a connection's tool asks every time.";

    /// <summary>DQ-296 (feature 0039, AC-18).</summary>
    public const string ToolCutOff = "An earlier call of this tool was cut off and may have taken effect. Check before you allow another.";

    /// <summary>DQ-305 (feature 0039, AC-10; review 0003, row 30): how a tool on Allow differs; null when it doesn't.</summary>
    public static string? ToolChanged(ConnectionAskChange change) => change switch
    {
        ConnectionAskChange.None => null,
        ConnectionAskChange.NotSeen => "You haven't seen this tool as its server describes it now, so it asks before Allow counts for it.",
        ConnectionAskChange.Description => "This tool changed since you set it to Allow: its description is another now.",
        ConnectionAskChange.Takes => "This tool changed since you set it to Allow: what it takes is another now.",
        ConnectionAskChange.Both => "This tool changed since you set it to Allow: its description and what it takes are both others now.",
        _ => "This tool has changed since you set it to Allow.",
    };

    /// <summary>The input box's name. Not the input itself, which can fill a window and is read as the text in the box.</summary>
    public static string InputName(int characters) => string.Create(CultureInfo.InvariantCulture, $"Input, {characters:N0} characters");

    /// <summary>DQ-304 (feature 0039, AC-8): the button for this tool in this thread.</summary>
    public const string AllowToolInThread = "Allow this tool in this thread";

    /// <summary>DQ-305 (feature 0039, AC-10): the button that accepts a tool on Allow as it is described now.</summary>
    public const string AllowToolFromNowOn = "Allow from now on";

    /// <summary>DQ-304: what <see cref="AllowToolInThread"/> gives, after its name.</summary>
    public const string ToolInThreadGives = "covers any input, until you take it back or the tool changes. Better not for a tool that writes files, runs commands or sends things.";

    /// <summary>DQ-305: what <see cref="AllowToolFromNowOn"/> gives, after its name.</summary>
    public const string ToolFromNowOnGives = "accepts the tool as it is described now, in every thread.";

    /// <summary>DQ-308 (feature 0039, security M-1): the heading of the box with the server's own words.</summary>
    public const string ServerDescribes = "The server describes it as";

    /// <summary>DQ-308: in place of that box when there are none.</summary>
    public const string ServerDescribesNothing = "The server gives no description.";

    /// <summary>DQ-308: under a description that was longer than Saffron keeps.</summary>
    public const string DescriptionCut = "Cut here. There was more, and the agent doesn't get it either.";

    /// <summary>The description box's name, as <see cref="InputName"/>.</summary>
    public static string DescriptionName(int characters) => string.Create(CultureInfo.InvariantCulture, $"The server's description, {characters:N0} characters");

    /// <summary>DQ-308: the heading over what the tool takes, when that is accepted anew.</summary>
    public const string ServerTakes = "What the tool takes, as the server gives it";

    /// <summary>The name of that text's box, as <see cref="InputName"/>.</summary>
    public static string TakesName(int characters) => string.Create(CultureInfo.InvariantCulture, $"What the tool takes, {characters:N0} characters");

    /// <summary>DQ-308, DQ-310 (review 0003, row 28): over the buttons of a card that accepts a changed tool: how much of the server's text there is to read.</summary>
    public static string ServerTextLength(int characters, int lines) => $"The server's text is {Length(characters, lines)}. Read all of it before you accept it.";

    /// <summary>DQ-306, DQ-310: over the buttons beside an input whose box scrolls.</summary>
    public static string LongInput(int characters, int lines) => $"The input is {Length(characters, lines)}. Read all of it before you allow it.";

    /// <summary>Feature 0049, AC-13 (provisional words), as <see cref="LongInput"/>: over the buttons of a command's card that isn't all on screen at once.</summary>
    public static string LongCommand(int characters, int lines) => $"The command is {Length(characters, lines)}. Read all of it before you allow it.";

    /// <summary>The same of a check of several projects, folders and lines together (feature 0051, AC-13).</summary>
    public static string LongLines(int commands, int characters, int lines) => string.Create(
        CultureInfo.InvariantCulture, $"The list is {commands:N0} {(commands == 1 ? "command" : "commands")}, {Length(characters, lines)}. Read all of it before you allow it.");

    /// <summary>Under the lines a card asks about: how many run with them that were allowed before (feature 0051, AC-13; not the designer's words yet).</summary>
    public static string RunsToo(int commands) => string.Create(CultureInfo.InvariantCulture, $"{commands:N0} more {(commands == 1 ? "runs" : "run")} with it, which you allowed for this thread before.");

    public const string ShowThem = "Show";
    public const string HideThem = "Hide";
    public const string ShowAllowedBefore = "Show what you allowed before";
    public const string HideAllowedBefore = "Hide what you allowed before";

    /// <inheritdoc cref="LongCommand"/>
    public static string LongList(int commands, int characters, int lines) => string.Create(
        CultureInfo.InvariantCulture, $"The list is {commands:N0} {(commands == 1 ? "command" : "commands")}, {Length(characters, lines)}. Read all of it before you accept it.");

    private static string Length(int characters, int lines) => string.Create(
        CultureInfo.InvariantCulture, $"{characters:N0} {(characters == 1 ? "character" : "characters")} on {lines:N0} {(lines == 1 ? "line" : "lines")}");

    /// <summary>The name of the box with what came back, as <see cref="InputName"/>.</summary>
    public static string ResultName(int characters) => string.Create(CultureInfo.InvariantCulture, $"Result, {characters:N0} characters");

    /// <summary>DQ-294: the link of a row that says a connection was left out, and of one that says some tools were.</summary>
    public const string OpenLeftOut = "Open it";
    public const string WhyLeftOut = "Why";

    /// <summary>DQ-313: in the heading of a box with a text from outside.</summary>
    public const string CopyBox = "Copy";

    /// <summary>What a screen reader calls it: what is copied is the text with its codes and marks, which isn't always what is sent (review 0003, answer 1).</summary>
    public const string CopyInput = "Copy the input as it is shown";

    /// <inheritdoc cref="CopyInput"/>
    public const string CopyDescription = "Copy the server's description as it is shown";

    /// <inheritdoc cref="CopyInput"/>
    public const string CopyTakes = "Copy what the tool takes as it is shown";

    /// <inheritdoc cref="CopyInput"/>
    public const string CopyResult = "Copy the result as it is shown";

    /// <summary>DQ-307 (feature 0039, AC-19): what a connection's call is called in its row; its connection and tool are the target.</summary>
    public const string ConnectionRowName = "Tool";

    /// <summary>DQ-307: over the two parts of an opened call, and over a card's input.</summary>
    public const string InputHeading = "Input";

    /// <inheritdoc cref="InputHeading"/>
    public const string ResultHeading = "Result";

    /// <summary>DQ-307: ends an opened call of which not all is kept: the server's answer is cut long before a command's output is.</summary>
    public const string ResultCut = "Cut here. There was more.";

    /// <summary>DQ-307: as <see cref="OutputOf"/>, for a call of a connection's tool.</summary>
    public static string InputAndResultOf(string target) => $"Input and result of {target}";

    /// <summary>DQ-307: as <see cref="OutputShown"/>, for a call of a connection's tool.</summary>
    public const string InputAndResultShown = "input and result shown";

    public const string AllowOnce = "Allow once";

    public const string Deny = "Deny";
    /// <summary>Always allow, which stores the exact command (section 4.3, DQ-37/47).</summary>
    public const string AlwaysAllowExact = "Always allow this exact command";

    /// <summary>Feature 0023, AC-11 (DQ-230; the button looks as Always allow does): a project's named command, for this thread.</summary>
    public const string AllowForThread = "Allow for this thread";

    /// <summary>Feature 0031, AC-3: what "Allow for this thread" gives, on the card under the rule line.</summary>
    public static string AllowanceGives(ThreadAllowance allowance) => allowance switch
    {
        ThreadAllowance.BuildsAndTests => "Allows builds, tests and reading for the rest of this thread",
        _ => "Allows reading commands for the rest of this thread",
    };

    /// <summary>Feature 0031, AC-6 (PLACEHOLDER, a designer question): an allowance's name in the permission chip's list.</summary>
    public static string AllowanceName(ThreadAllowance allowance) => allowance switch
    {
        ThreadAllowance.BuildsAndTests => "Builds and tests",
        _ => "Reading",
    };

    /// <summary>Feature 0031, AC-6 (PLACEHOLDER): the permission chip's list's heading over the thread's allowances.</summary>
    public const string AllowedForThisThread = "Allowed for this thread";

    /// <summary>Feature 0031, AC-6 (PLACEHOLDER): what each allowance's row offers.</summary>
    public const string RemoveAllowance = "Remove";

    /// <summary>Feature 0031, round 2 (infosec L-6; PLACEHOLDER, a designer question): the heading over withdrawals not saved.</summary>
    public const string RemovalNotSaved = "Removal not saved";

    /// <summary>Feature 0031, round 2 (infosec L-6; PLACEHOLDER): what a withdrawal not saved offers.</summary>
    public const string TryRemovalAgain = "Try again";

    /// <summary>Feature 0031, round 2 (infosec L-4; PLACEHOLDER, a designer question): the card's line naming where a command starts.</summary>
    public static string StartsIn(string folder) => "Starts in " + folder;

    /// <summary>The network card's, before the folder in Geist Mono (DQ-513; RunAnswers): "In web/".</summary>
    public const string In = "In ";

    /// <summary>Feature 0031, AC-6: the thread's allowances in one line, "Allowed for this thread: Reading · Builds and tests".</summary>
    public static string AllowanceSummary(IReadOnlyList<ThreadAllowance> allowances, IReadOnlyList<ConnectionAllowance> tools)
    {
        ArgumentNullException.ThrowIfNull(allowances);
        ArgumentNullException.ThrowIfNull(tools);
        return AllowedForThisThread + ": " + string.Join(" \u00B7 ", allowances.Select(AllowanceName).Concat(tools.Select(tool => tool.Shown)));
    }

    /// <summary>The network card (DQ-232; CommandCards): this one run, with the network.</summary>
    public const string AllowWithNetwork = "Allow with network";

    /// <summary>The network card's first choice, the safer one: run it as any allowed command.</summary>
    public const string RunWithoutNetwork = "Run without network";

    /// <summary>What the network card's body leads with, before the agent's reason.</summary>
    public const string NetworkAsk = "This command asks for the network.";

    /// <summary>Feature 0024, infosec M-1: what marks the agent's words on a network card as its own.</summary>
    public const string AgentSays = "The agent says: ";

    /// <summary>Over the list of what the network reaches (DQ-232).</summary>
    public const string NetworkReachesLead = "With the network it can reach:";

    /// <summary>
    /// What the network reaches, one thing a line (DQ-232). What may act as the user is in the words infosec confirmed (R-078).
    /// </summary>
    /// <param name="abstractSockets">Core says that this computer can't keep a run from them (D-S22).</param>
    public static IReadOnlyList<string> NetworkReaches(bool abstractSockets) =>
    [
        "the internet", "your local network", "services on this computer, which may let it act as you",
        .. abstractSockets ? ["abstract sockets on this computer, such as the display's, which may let it act as you"] : Array.Empty<string>(),
    ];

    /// <summary>Under the list.</summary>
    public const string HiddenFoldersStayHidden = "The folders the sandbox hides stay hidden.";

    /// <summary>Feature 0024, AC-6 (DQ-231): the label beside a command whose run had the network.</summary>
    public const string NetworkLabel = "network";

    /// <summary>Feature 0024, AC-6: what a row that had the network adds to its name.</summary>
    public const string WithTheNetwork = "with the network";

    /// <summary>Feature 0025, AC-10 (DQ-233): the line under a command naming the registries its proxy reached.</summary>
    public const string RegistriesReached = "Reached: ";

    /// <summary>Feature 0025, AC-10 (DQ-233): the line naming the hosts its proxy refused.</summary>
    public const string RegistriesRefused = "Refused: ";

    /// <summary>Feature 0025, AC-10: a registry line, "Reached: a, b and 3 more".</summary>
    public static string RegistryLine(string lead, IReadOnlyList<string> names, int more)
    {
        ArgumentNullException.ThrowIfNull(names);
        return lead + string.Join(", ", names) + (more > 0 ? " and " + more.ToString(System.Globalization.CultureInfo.InvariantCulture) + " more" : string.Empty);
    }

    /// <summary>The filler at the end of the card's buttons (the frame's "The developer is paused").</summary>
    public const string AgentPaused = "The agent is paused";

    /// <summary>What a screen reader is told once when the card appears (section 6.3).</summary>
    public const string AgentWaiting = "The agent is waiting for you";

    /// <summary>
    /// What a screen reader is told when the panel over the thread closes, or will not open, so it hides none of a
    /// waiting approval card (infosec review of the third round, M-1). <paramref name="view"/> is the panel's view name.
    /// </summary>
    public static string PanelClosedForRequest(string view) => $"{view} closed so you can see the request";

    /// <summary>The composer's placeholder while a request waits: sending is a Deny with the text as its note.</summary>
    public const string ApprovalNotePlaceholder = "Or tell the agent to do it another way";

    /// <summary>The command box's accessible name: "Command: " and the command (section 6.3).</summary>
    public static string CommandName(string command) => $"Command: {command}";

    /// <summary>The requests queued behind the one shown, in the paused text's place (DQ-38); empty when none.</summary>
    public static string MoreWaiting(int count) =>
        count <= 0 ? string.Empty : string.Create(CultureInfo.InvariantCulture, $"{count} more waiting");

    /// <summary>The same for a call of a connection's tool.</summary>
    public static string ConnectionRowNamed(string target, ToolCallStatus status, ToolCallDecision decision, ConnectionCallEnd end) =>
        $"{ConnectionRowName} {target}, {ConnectionCallStatus(status, decision, end)}";

    /// <summary>Feature 0022, AC-4: what an open command row's name ends with.</summary>
    public const string OutputShown = "output shown";

    /// <summary>PLACEHOLDER wording (issue #31): as <see cref="OutputShown"/>, for a command that was not run, whose open row says why.</summary>
    public const string ReasonShown = "reason shown";

    /// <summary>PLACEHOLDER wording (issue #31): as <see cref="OutputOf"/>, for a command that was not run.</summary>
    public static string WhyNotRun(string target) => $"Why {target} was not run";

    /// <summary>The opened output's name, one text region in the accessible tree (feature 0022, AC-4).</summary>
    public static string OutputOf(string target) => $"Output of {target}";

    /// <summary>The opened output of a command that has printed nothing yet (feature 0022, AC-3).</summary>
    public const string NoOutputYet = "No output yet.";

    /// <summary>The opened output while its kept copy is read.</summary>
    public const string ReadingOutput = "Reading the output.";

    /// <summary>The opened output of a finished command that printed nothing.</summary>
    public const string NoOutput = "No output.";

    /// <summary>The opened output of a call whose output is not kept, or could not be read.</summary>
    public const string NoOutputKept = "No output kept.";

    /// <summary>The line that ends an opened output the record cut (feature 0022, AC-3).</summary>
    public const string OutputCut = "The rest of the output wasn't kept.";

    /// <summary>
    /// The status at the right of the Providers card's program row (feature 0002, section 2.6). The trust is matched
    /// before <see cref="RuntimeState.Unusable"/>: a program refused when it was resolved has nothing pinned, so the
    /// engine sends Unusable with the trust that says why (Unsafe, UnsupportedPlatform), and the why is what the
    /// user can act on. Unusable with no reason left is the only "Found, but it won't run" (DQ-29).
    /// </summary>
    public static string RuntimeStatus(RuntimeCard runtime) => runtime switch
    {
        { State: RuntimeState.Missing } => "Not found",
        { Trust: RuntimeTrust.Trusted } => "Ready",
        { Trust: RuntimeTrust.Changed } => "Changed",
        { Trust: RuntimeTrust.Unsafe or RuntimeTrust.Script or RuntimeTrust.NoVersion } => "Not safe to run",
        { Trust: RuntimeTrust.Untested } => "Not a tested version",
        { Trust: RuntimeTrust.PreflightFailed } => "Check failed",
        { Trust: RuntimeTrust.UnsupportedPlatform } => "Not supported here",
        { Trust: RuntimeTrust.Blocked } => "Blocked",
        { Trust: RuntimeTrust.UnexpectedFile } => "Unexpected file",
        { State: RuntimeState.Unusable } => "Found, but it won't run",
        _ => "Not checked",
    };

    /// <summary>
    /// The one sentence under a program row that is not ready, or empty when it is (frame ProvidersCard, DQ-29, DQ-56).
    /// Matched in the order of <see cref="RuntimeStatus"/>. A script and a program with no version follow git's matching
    /// sentences (DQ-105; DQ-125 and DQ-126, as built).
    /// </summary>
    public static string ForRuntime(RuntimeCard runtime) => runtime switch
    {
        { State: RuntimeState.Missing } => $"{runtime.Name} isn't installed, or isn't on your PATH. Install it, then Check again.",
        { Trust: RuntimeTrust.Trusted } => string.Empty,
        { Trust: RuntimeTrust.Changed } => $"The {runtime.Name} file changed after Saffron checked it. Check again to look at it afresh.",
        { Trust: RuntimeTrust.Unsafe } => "Another account can change this file, so Saffron won't run it. Fix its permissions, then Check again.",
        { Trust: RuntimeTrust.Script } => $"This {runtime.Name} is a script, not a program, so Saffron won't run it.",
        { Trust: RuntimeTrust.NoVersion } => $"This {runtime.Name} didn't answer with its version, so Saffron won't run it.",
        { Trust: RuntimeTrust.Untested } => UntestedSentence(runtime),
        { Trust: RuntimeTrust.PreflightFailed } => "Saffron couldn't finish checking this version. Check again.",
        { Trust: RuntimeTrust.UnsupportedPlatform } => $"{runtime.Name} can't be used on this operating system yet.",
        { Trust: RuntimeTrust.Blocked, UnexpectedFile: { } first } => BlockedFilesSentence(first, runtime.UnexpectedFileMore),
        { Trust: RuntimeTrust.Blocked } =>
            $"This version would load a project's {runtime.ProjectFiles ?? "own files"}, so Saffron won't run it. Install a different version, then Check again.",
        { Trust: RuntimeTrust.UnexpectedFile } => UnexpectedFileSentence(runtime),
        { State: RuntimeState.Unusable } => $"{runtime.Name} was found, but it won't run.",
        _ => "Saffron hasn't checked this version yet.",
    };

    /// <summary>
    /// The button under a program row that is not ready (delta 2026-12-07, Providers): Check now for a version not yet
    /// checked, none where nothing can help (Not supported here), otherwise Check again. Empty when there is none.
    /// </summary>
    public static string RuntimeCheck(RuntimeCard runtime) => runtime switch
    {
        { State: RuntimeState.Missing } => CheckAgain,
        { Trust: RuntimeTrust.Trusted or RuntimeTrust.UnsupportedPlatform } => string.Empty,
        { Trust: RuntimeTrust.NotChecked, State: not RuntimeState.Unusable } => "Check now",
        _ => CheckAgain,
    };

    private const string CheckAgain = "Check again";

    /// <summary>
    /// ADR 0060: the first file the test run added, in quotes, as the engine sent it (hidden characters drawn visibly, a long
    /// path cut in its middle; feature 0017, AC-8), how many more (D-10), and that nothing of the project's loaded.
    /// </summary>
    private static string UnexpectedFileSentence(RuntimeCard runtime)
    {
        const string Rest = "It loaded none of the project's own files.";
        if (runtime.UnexpectedFile is not { } first)
        {
            return $"In its test run this version left a file Saffron doesn't expect. {Rest}";
        }

        return runtime.UnexpectedFileMore <= 0
            ? $"In its test run this version left a file Saffron doesn't expect: \"{first}\". {Rest}"
            : string.Create(
                CultureInfo.InvariantCulture,
                $"In its test run this version left files Saffron doesn't expect: \"{first}\" and {runtime.UnexpectedFileMore} more. {Rest}");
    }

    /// <summary>
    /// Feature 0017, D-20: a check blocked by files its test run changed or added (not by loading the project's files) names
    /// the first, as the engine sent it, and how many more.
    /// </summary>
    private static string BlockedFilesSentence(string first, int more)
    {
        const string Rest = "Install a different version, then Check again.";
        return more <= 0
            ? $"In its test run this version changed or added files Saffron doesn't allow: \"{first}\". {Rest}"
            : string.Create(
                CultureInfo.InvariantCulture,
                $"In its test run this version changed or added files Saffron doesn't allow: \"{first}\" and {more} more. {Rest}");
    }

    /// <summary>DQ-29: names the version Saffron was tested with, and whether the one found is newer or older.</summary>
    private static string UntestedSentence(RuntimeCard runtime)
    {
        const string Rest = "can change how it runs tools, so Saffron won't run it until you say so.";
        if (runtime.TestedVersion is not { } tested)
        {
            return $"Saffron wasn't tested with this version. Another version {Rest}";
        }

        bool older = Version.TryParse(runtime.Version, out Version? found) && Version.TryParse(tested, out Version? known) && found < known;
        return $"Saffron was tested with {tested}. {(older ? "An older" : "A newer")} version {Rest}";
    }

    /// <summary>
    /// The line under the new-thread composer. Feature 0037, AC-9: with no free slot it says the thread would wait. Provisional
    /// (DQ-265): no frame draws that line.
    /// </summary>
    public static string RunsLine(int otherWorkingThreads, bool wouldQueue = false) => otherWorkingThreads switch
    {
        <= 0 when wouldQueue => "Waits in Queued behind the threads before it.",
        _ when wouldQueue => "Waits in Queued until a running thread finishes.",
        <= 0 => "Runs now.",
        1 => "Runs now. One other thread is working.",
        _ => string.Create(CultureInfo.InvariantCulture, $"Runs now. {otherWorkingThreads} other threads are working."),
    };

    /// <summary>What the start-up error page says for an engine that did not start.</summary>
    public static string ForStartup(EngineStartOutcome outcome) => outcome switch
    {
        EngineStartOutcome.MigrationFailedAndRestored => "Saffron couldn't update its database, so it put the previous one back. No thread can start until this is fixed.",
        EngineStartOutcome.DatabaseNewerThanApp => "This database was written by a newer version of Saffron. Nothing in it was changed. Install the newer version to open it.",
        EngineStartOutcome.AlreadyRunning => "Saffron is already running with this data. Use the window that is already open, or close it first.",
        EngineStartOutcome.StorageUnavailable => CouldNotOpen,
        _ => ForStartupNamed(outcome.ToString()),
    };

    /// <summary>
    /// The sentence for an outcome this build has no case for, from its name. An outcome that says the data
    /// folder is held by another running Saffron gets its own sentence (PLACEHOLDER, no frame); anything
    /// else, known or not, is the plain "couldn't open". It is by name so that the UI needs no change when
    /// the engine adds that outcome.
    /// </summary>
    public static string ForStartupNamed(string outcomeName) => HeldByAnotherWords.Any(word => outcomeName.Contains(word, StringComparison.OrdinalIgnoreCase))
        ? "Saffron is already running on this data. Use that window, or close it and start again."
        : CouldNotOpen;

    private const string CouldNotOpen = "Saffron couldn't open its database.";

    private static readonly string[] HeldByAnotherWords = ["InUse", "Running", "Locked", "Held"];
}
