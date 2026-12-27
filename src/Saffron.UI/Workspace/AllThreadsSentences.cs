using System.Globalization;
using Saffron.Contracts.Threads;
using Saffron.Contracts.Workspace;
using Saffron.UI.Commits;
using Saffron.UI.Threads;

namespace Saffron.UI.Workspace;

/// <summary>
/// Every word All threads writes (feature 0037, AC-12). The engine sends codes, a step's number and its name; the sentence is
/// written here. "Step 2 · developer wants to run a command", "Reply drafted, waiting to send", "Step 1 · stopped, the provider
/// dropped out", "Step 1 · technical-writer" and "Starts when a running thread finishes" are WsAll's own; every other sentence
/// is DQ-260, and the empty filters' are DQ-262.
/// </summary>
public static class AllThreadsSentences
{
    public const string Title = "All threads";
    public const string Scratchpad = PlaceSentences.Scratchpad;

    /// <summary>The footer, in three runs: the number between them is drawn in Geist Mono (WsAll).</summary>
    public const string FooterLead = "Running at most ";

    /// <summary>One row's sentence: a fragment with no full stop, as WsAll writes them.</summary>
    public static string For(AllThreadsRow row, ProviderWords words)
    {
        ArgumentNullException.ThrowIfNull(row);
        ArgumentNullException.ThrowIfNull(words);
        return row.State switch
        {
            ThreadState.NeedsYou => ForWaiting(row),
            ThreadState.Working => row.Step is { } step ? Step(step) + step.Name : RunSentences.Working,
            ThreadState.Failed => AfterStep(row.Step, row.Failure is { } kind ? "stopped, " + ForFailure(kind, words) : "stopped"),
            ThreadState.Stopped => AfterStep(row.Step, row.StoppedByUser ? "stopped by you" : row.Reason == ThreadStateReason.Paused ? "paused" : "stopped"),
            ThreadState.Queued => ForQueue(row.QueueBlock, words),
            ThreadState.Done => "Finished",
            _ => string.Empty,
        };
    }

    /// <summary>Feature 0037, AC-18 (DQ-269): the Queued heading's link while any thread is paused, and its accessible name.</summary>
    public const string Resume = "Resume";

    /// <inheritdoc cref="Resume"/>
    public const string ResumeName = "Resume queued threads";

    /// <summary>What the footer says between the number and its link, <see cref="GeneralLink"/> (DQ-267).</summary>
    public static string FooterTail(int cap) => $" {(cap == 1 ? "thread" : "threads")} at once. Change it in ";

    /// <summary>The footer's link, which opens that page.</summary>
    public const string GeneralLink = "Settings, General";

    /// <summary>The footer's full stop, after the link.</summary>
    public const string FooterEnd = ".";

    public static string GroupName(AllThreadsGroup group) => group switch
    {
        AllThreadsGroup.NeedsYou => "Needs you",
        AllThreadsGroup.Working => RunSentences.Working,
        AllThreadsGroup.Queued => RunSentences.Queued,
        _ => "Done",
    };

    public static string ActionName(AllThreadsAction action) => action switch
    {
        AllThreadsAction.Review => "Review",
        AllThreadsAction.Retry => RunSentences.Retry,
        AllThreadsAction.StartNow => RunSentences.StartNow,
        _ => "Open",
    };

    /// <summary>DQ-262: what the list says when the filter has nothing in it.</summary>
    public static string EmptyText(AllThreadsFilter filter) => filter switch
    {
        AllThreadsFilter.NeedsYou => "Nothing needs you.",
        AllThreadsFilter.Working => "No thread is working.",
        AllThreadsFilter.Done => "No thread is done yet.",
        _ => "No threads yet.",
    };

    /// <summary>
    /// DQ-260: the row's sentence after its Retry or Start now was refused, until the thread's next change: the
    /// composer's own words for the block, or that nothing happened.
    /// </summary>
    public static string ForRefusal(SendBlock block, ProviderWords words) => RunSentences.ForBlock(block, words) ?? "That didn't start. Open the thread to see why.";

    // The commands card stops a thread as a gate does, before its first step: it is told apart by what it asks.
    private static string ForWaiting(AllThreadsRow row) => row.Asks == WaitingFor.ProjectCommands ? "The project's commands wait for you" : row.Reason switch
    {
        ThreadStateReason.Approval => Who(row.Step) + row.Asks switch
        {
            WaitingFor.Command => " wants to run a command",
            WaitingFor.Edit => " wants to edit a file",
            _ => " needs your approval",
        },
        ThreadStateReason.Gate => row.Step is { } gate ? Step(gate) + gate.Name + " waits for your sign-off" : "Waiting for your sign-off",
        ThreadStateReason.Question => Who(row.Step) + " has a question for you",
        ThreadStateReason.RoundsExhausted => AfterStep(row.Step, "the loop stopped and asks you"),
        ThreadStateReason.HeldSend => "Reply drafted, waiting to send",
        ThreadStateReason.HeldPublish => CommitSentences.HeldPublish,
        _ => "Waiting for you",
    };

    /// <summary>Why a queued thread waits, in its row and, after a sentence of its own, above its composer (AC-13).</summary>
    public static string ForQueue(SendBlock block, ProviderWords words) => block switch
    {
        SendBlock.None => "Starts when a running thread finishes",
        SendBlock.CredentialMissing => $"Waits: add your {words.Credential} in Settings",
        SendBlock.CredentialRejected => $"Waits: {words.Provider} didn't accept your {words.Credential}",
        SendBlock.SecretStoreUnavailable => "Waits: Saffron can't reach your keychain",
        SendBlock.SecretStoreLocked => "Waits: your keychain is locked",
        SendBlock.RuntimeMissing => $"Waits: {words.Runtime} isn't installed",
        SendBlock.RuntimeNotTrusted => $"Waits: {words.Runtime} hasn't been checked",

        // The check in a worktree was tried and could not be made: git may be gone, or the check did not pass.
        SendBlock.IsolationNotChecked => $"Waits: Saffron can't check {words.Runtime} yet",
        SendBlock.ProjectMissing => "Waits: the project's folder is missing",

        // Feature 0037, AC-18. Provisional (DQ-269): it does not wait for anything but the user.
        SendBlock.PausedSinceReopened => "Paused when Saffron closed",
        _ => "Waits: Saffron can't start it yet",
    };

    // After "stopped, ": short enough for the row. The thread's own card says the rest.
    private static string ForFailure(RunErrorKind kind, ProviderWords words) => kind switch
    {
        RunErrorKind.CredentialMissing => $"your {words.Credential} is missing",
        RunErrorKind.CredentialRejected => $"{words.Provider} didn't accept your {words.Credential}",
        RunErrorKind.SecretStoreUnavailable => "Saffron can't reach your keychain",
        RunErrorKind.RuntimeMissing => $"{words.Runtime} isn't installed",
        RunErrorKind.RuntimeIncompatible => $"this version of {words.Runtime} doesn't work with Saffron",
        RunErrorKind.RuntimeNotTrusted => $"{words.Runtime} hasn't been checked",
        RunErrorKind.RuntimeManaged => $"{words.Runtime} has settings Saffron can't check",
        RunErrorKind.UsageLimit => "you've reached your plan's usage limit",
        RunErrorKind.ModelUnavailable => "the model isn't available on your plan",
        RunErrorKind.ProviderError => "the provider dropped out",
        RunErrorKind.TimedOut => "the run stopped responding",
        RunErrorKind.ProcessExited => "the run ended unexpectedly",
        RunErrorKind.Interrupted => "the run was interrupted",
        RunErrorKind.StorageFailed => "Saffron couldn't save it",
        RunErrorKind.FolderUnsafe => "its folder holds an unsafe file",
        RunErrorKind.SandboxUnavailable => "the sandbox couldn't run commands",
        RunErrorKind.SandboxCheckoutGit => "commands can't run in your checkout",
        RunErrorKind.WorkspaceMissing => "its folder was moved or deleted",
        RunErrorKind.ClosedWhileWaiting => "Saffron was closed while it waited for you",
        RunErrorKind.OutputInvalid => "the agent didn't return its fields",
        RunErrorKind.AgentCopyUnreadable => "its copy of the agent can't be read",
        RunErrorKind.WorkflowCopyUnreadable => "its copy of the workflow can't be read",
        RunErrorKind.RoundsExhausted => "the loop used all its rounds",
        RunErrorKind.RunDenied => "its command wasn't allowed",
        RunErrorKind.RunFailed => "its command couldn't run",

        // PLACEHOLDER, DQ-270 (ADR 0079).
        RunErrorKind.RunStatusUnknown => "how its command ended couldn't be read",
        RunErrorKind.ReportRefused => "its report couldn't be written",
        _ => "the run broke",
    };

    private static string Step(AllThreadsStep step) => string.Create(CultureInfo.InvariantCulture, $"Step {step.Number} · ");

    private static string Who(AllThreadsStep? step) => step is null ? "The agent" : Step(step) + step.Name;

    // "Step 1 · stopped", or "Stopped" for a thread with no steps.
    private static string AfterStep(AllThreadsStep? step, string words) => step is null ? char.ToUpperInvariant(words[0]) + words[1..] : Step(step) + words;
}
