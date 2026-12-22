namespace Saffron.Contracts.Threads;

public readonly record struct ThreadId(string Value);

/// <summary>ADR 0011. Queued: a new thread over the running cap, which has begun nothing (ADR 0077).</summary>
public enum ThreadState { Draft, Queued, Working, NeedsYou, Failed, Done, Stopped }

/// <summary>ADR 0011. Slice 1 produces None and Paused only.</summary>
public enum ThreadStateReason { None, Paused, Approval, Gate, Question, RoundsExhausted, HeldSend, HeldPublish }

/// <summary>Why a run broke or could not start. The UI writes the sentence; it never shows provider prose.</summary>
public enum RunErrorKind
{
    CredentialMissing, CredentialRejected, SecretStoreUnavailable,
    RuntimeMissing, RuntimeIncompatible, UsageLimit, ModelUnavailable,
    ProviderError, TimedOut, ProcessExited, Interrupted, StorageFailed,

    /// <summary>The program the provider drives is not pinned, has changed, is unsafe, untested, or failed its preflight (feature 0002, section 2).</summary>
    RuntimeNotTrusted,

    /// <summary>The thread's folder holds a file the program must not be started next to (feature 0002, infosec F1 and C2). Retry and the Providers page cannot fix it.</summary>
    FolderUnsafe,

    /// <summary>The program has settings on this computer that Saffron cannot check, such as an administrator's (feature 0002, infosec F11).</summary>
    RuntimeManaged,

    /// <summary>
    /// The program's sandbox cannot start any command on this machine (feature 0003, Y-1; X2b-I6). A one-time machine
    /// setting fixes it; Retry and the Providers page cannot.
    /// </summary>
    SandboxUnavailable,

    /// <summary>A project thread's folder, or its project's folder, is gone or was replaced (feature 0004, sections 2.5 and 5.6).</summary>
    WorkspaceMissing,

    /// <summary>
    /// The program's sandbox cannot start any command in the user's own checkout with this version (feature 0004,
    /// Z-3). Not retryable; a New worktree thread can run commands.
    /// </summary>
    SandboxCheckoutGit,

    /// <summary>Saffron was closed, or stopped, while the agent waited for the user (feature 0003, section 9; delta 2026-12-01, DQ-42). Retry asks again.</summary>
    ClosedWhileWaiting,

    /// <summary>An agent's reply did not return the JSON its file declares, twice in a step (feature 0008, AC-4). Retry asks again.</summary>
    OutputInvalid,

    /// <summary>
    /// The thread's stored copy of its agent can no longer be read: it does not parse, or part of it is missing (review
    /// 0001, 3a M-1). Nothing is started; Retry cannot fix it.
    /// </summary>
    AgentCopyUnreadable,

    /// <summary>
    /// A workflow thread's stored copy can no longer be read: its workflow or an agent does not parse, part of it is
    /// missing, or its cursor is damaged (feature 0013, section 3). Nothing is started and no tool is given; Retry cannot fix it.
    /// </summary>
    WorkflowCopyUnreadable,

    /// <summary>
    /// A workflow's loop used its rounds and its condition is still false, with <c>on_exhausted: fail</c> (feature 0016,
    /// section 4). Retry runs one more round.
    /// </summary>
    RoundsExhausted,

    /// <summary>A workflow's <c>run</c> step was denied: by the user, or by a fixed rule such as the git guard (feature 0016, section 6). Retry asks again.</summary>
    RunDenied,

    /// <summary>A workflow's <c>run</c> step could not run its command: the sandbox is unavailable or did not start (feature 0016, section 6). Retryable.</summary>
    RunFailed,

    /// <summary>A workflow's <c>report</c> step could not write its file in the working folder (feature 0016, section 8). Retryable.</summary>
    ReportRefused,

    /// <summary>A workflow's <c>run</c> step ran its command, and how it ended was lost (ADR 0079): never a pass. Retry runs it again.</summary>
    RunStatusUnknown,
}

/// <summary>
/// Why the composer cannot send right now. AwaitingApproval: a call waits for the user; SendAsync refuses with it,
/// and the UI routes Send to AnswerAsync as a Deny with the text as the note (feature 0003, section 6.2).
/// ProjectMissing, WorktreeFailed, BaseBranchGone and IsolationNotChecked: feature 0004, sections 2.5, 4.1 and 7.4.
/// NotSaved: the store refused the write that would have taken the message or answer (feature 0016, stream B); nothing
/// changed, and the same can be sent again.
/// RetryOwnStep and RunOwnStepAgain: the workflow waits at a <c>run</c> or <c>report</c> step that failed (RetryOwnStep) or
/// was stopped (RunOwnStepAgain). Saffron runs that step itself and no agent would read a message, so none is taken and
/// nothing is stored (owner, 2026-12-08): the failure card's Retry, or the line's Run it again, runs the step again (DQ-183).
/// </summary>
public enum SendBlock
{
    None, ThreadBusy, CredentialMissing, CredentialRejected, SecretStoreUnavailable, SecretStoreLocked, RuntimeMissing, RuntimeNotTrusted, AwaitingApproval,
    ProjectMissing, WorktreeFailed, BaseBranchGone, IsolationNotChecked, NotSaved, RetryOwnStep, RunOwnStepAgain,

    /// <summary>Feature 0036, AC-12: the thread's worktree was removed after its pull request merged; it can be read, not sent to (DQ-257).</summary>
    WorktreeRemoved,

    /// <summary>Feature 0037, AC-7: the thread waits in the queue and has begun nothing. It takes no message and no Retry; Start now begins it.</summary>
    Queued,

    /// <summary>
    /// Only ever a queued thread's <c>QueueBlock</c> (feature 0037, AC-18): it was queued when Saffron last closed, and waits for the
    /// user's Resume, or its own Start now, whatever slots are free.
    /// </summary>
    PausedSinceReopened,

    /// <summary>
    /// Issue #48: no worktree was made, as a hook in git's configuration is set in, or reaches into, the project's folder, where an agent could
    /// change what it runs. Nothing is left behind and the draft is kept.
    /// </summary>
    WorktreeHooks,

    /// <summary>As <see cref="WorktreeHooks"/>, for a filter of the user's git configuration that checking the files out would run.</summary>
    WorktreeFilters,

    /// <summary>No worktree was made: a filter's program was not found, and Saffron had left folders of the PATH out where an agent could put one.</summary>
    WorktreeProgramLeftOut,

    /// <summary>
    /// No worktree was made: the user's git settings file, or a file it includes, is in the project, where an agent could change it as git runs
    /// (owner, 2026-12-23). My checkout works there.
    /// </summary>
    WorktreeSettings,
}
