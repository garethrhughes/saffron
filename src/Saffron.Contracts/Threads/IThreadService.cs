namespace Saffron.Contracts.Threads;

public abstract record StartThreadResult;

public sealed record ThreadStarted(ThreadId Id) : StartThreadResult;

/// <summary>Nothing was created; the draft is kept.</summary>
public sealed record ThreadRefused(SendBlock Reason) : StartThreadResult;

/// <summary>Commands return once accepted; what they cause arrives on the delta stream (proposal 0001, section 4).</summary>
public interface IThreadService
{
    /// <summary>Creates the thread record with its first message and starts the turn. The thread record is created here, not when the form opens.</summary>
    Task<StartThreadResult> StartAsync(ThreadSource source, string text, CancellationToken cancellationToken);

    /// <summary>Returns <see cref="SendBlock.None"/> when accepted. Refused while the thread is working.</summary>
    Task<SendBlock> SendAsync(ThreadId thread, string text, CancellationToken cancellationToken);

    /// <summary>Stops the running turn; the thread becomes Stopped with reason Paused. A later SendAsync continues it.</summary>
    Task PauseAsync(ThreadId thread, CancellationToken cancellationToken);

    /// <summary>
    /// Continues a Failed thread whose error is retryable (feature 0002, section 5.3): resumes the stored session
    /// with <paramref name="note"/>, or a fixed text when there is none, or starts a new session with the last
    /// user message when there is no session. Refused with ThreadBusy, or the provider's block, otherwise.
    /// </summary>
    Task<SendBlock> RetryAsync(ThreadId thread, string? note, CancellationToken cancellationToken);

    /// <summary>
    /// Answers the waiting request <paramref name="requestSeq"/> (feature 0003, section 6.2). Deny carries
    /// <paramref name="note"/>, which the agent is told; the other answers ignore it. NotPending when it was already
    /// answered, stopped or expired.
    /// </summary>
    Task<AnswerResult> AnswerAsync(ThreadId thread, long requestSeq, ApprovalAnswer answer, string? note, CancellationToken cancellationToken);

    /// <summary>Failed to Stopped with reason None; the failure card goes, the error row stays. Does nothing in any other state.</summary>
    Task StopAsync(ThreadId thread, CancellationToken cancellationToken);

    /// <summary>Removes everything section 3.5 lists. Completes when all of it is gone.</summary>
    Task DeleteAsync(ThreadId thread, CancellationToken cancellationToken);

    /// <summary>The newest <paramref name="newestItems"/> items as a ThreadReset, then changes, until cancelled or the thread is removed.</summary>
    IAsyncEnumerable<ThreadDeltaBatch> ObserveAsync(ThreadId thread, int newestItems, CancellationToken cancellationToken);

    Task<ThreadPage> ReadOlderAsync(ThreadId thread, long beforeSeq, int count, CancellationToken cancellationToken);

    IAsyncEnumerable<EventLogBatch> ObserveEventLogAsync(ThreadId thread, int newestRows, CancellationToken cancellationToken);

    Task<EventLogPage> ReadOlderEventsAsync(ThreadId thread, long beforeSeq, int count, CancellationToken cancellationToken);
}
