namespace Saffron.Contracts.Threads;

public readonly record struct ThreadId(string Value);

/// <summary>ADR 0011. Slice 1 enters Working, Done, Failed and Stopped only.</summary>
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
}

/// <summary>Why the composer cannot send right now.</summary>
public enum SendBlock { None, ThreadBusy, CredentialMissing, CredentialRejected, SecretStoreUnavailable, SecretStoreLocked, RuntimeMissing, RuntimeNotTrusted }
