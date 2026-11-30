using Saffron.Contracts.Threads;

namespace Saffron.Core.Storage;

/// <summary>A row of <c>thread</c> (feature brief 0001, section 3.2).</summary>
public sealed record ThreadRecord(
    string Id, string? ProjectId, string Title, ThreadState State, ThreadStateReason Reason,
    string ProviderId, string ModelAlias, string? ProviderSession, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt);

/// <summary>A row of <c>event</c>. <paramref name="PayloadJson"/> is one of the payload records in <c>Saffron.Core.Threads</c>.</summary>
/// <param name="BlobRef">The SHA-256 of the blob that holds the payload's large field, or null (feature 0002, section 4.3).</param>
/// <param name="RefSeq">The event this one completes (a <c>tool_result</c> names its <c>tool_call</c>), or null.</param>
public sealed record StoredEvent(string ThreadId, long Seq, string? StepExecutionId, string Kind, DateTimeOffset At, string PayloadJson, string? BlobRef = null, long? RefSeq = null);

/// <summary>A row of <c>message_in_flight</c>: the text of a message that was still streaming at its last checkpoint.</summary>
public sealed record InFlightMessage(string ThreadId, long Seq, string StepExecutionId, string RunId, DateTimeOffset StartedAt, DateTimeOffset CheckpointedAt, string Text);

/// <summary>One change to the store. A closed set; the store applies the ones in a command in order, in one transaction.</summary>
public abstract record WriteOp;

public sealed record InsertThread(ThreadRecord Thread) : WriteOp;

public sealed record UpdateThreadState(string ThreadId, ThreadState State, ThreadStateReason Reason, DateTimeOffset At) : WriteOp;

/// <param name="Session">Null forgets the session: the provider no longer has it.</param>
public sealed record SetThreadSession(string ThreadId, string? Session, DateTimeOffset At) : WriteOp;

public sealed record AppendEvent(StoredEvent Event) : WriteOp;

public sealed record OpenInFlight(InFlightMessage Message) : WriteOp;

/// <summary>The whole text so far. Only the newest checkpoint of a message in a batch is written.</summary>
public sealed record CheckpointInFlight(string ThreadId, long Seq, string Text, DateTimeOffset At) : WriteOp;

/// <summary>Inserts the message event at the reserved sequence number and deletes the in-flight row.</summary>
public sealed record CloseInFlight(StoredEvent Message) : WriteOp;

/// <summary>Removes the thread; its events and any in-flight row go with it.</summary>
public sealed record DeleteThread(string ThreadId) : WriteOp;

/// <param name="ValueJson">Null removes the setting.</param>
public sealed record SetSetting(string Key, string? ValueJson, DateTimeOffset At) : WriteOp;

/// <param name="Text">Empty removes the draft.</param>
public sealed record SetDraft(string Scope, string Text, DateTimeOffset At) : WriteOp;

/// <param name="Flush">Commit at once; the write completes after the commit (feature brief 0001, section 3.3).</param>
/// <param name="ThreadId">The thread whose run is stopped if this cannot be written. Null when no run depends on it.</param>
public sealed record WriteCommand(IReadOnlyList<WriteOp> Ops, bool Flush, string? ThreadId = null);

public enum StoreOpenOutcome { Ready, MigrationFailedAndRestored, DatabaseNewerThanApp, Unavailable }

/// <param name="ThreadId">The thread named by the command that could not be written, if any.</param>
/// <param name="ResultCode">The store's own result code, for the log.</param>
public sealed record StoreWriteFailure(string? ThreadId, int ResultCode);

/// <summary>A flushed command could not be committed.</summary>
public sealed class StoreWriteException : Exception
{
    public StoreWriteException()
    {
    }

    public StoreWriteException(string message)
        : base(message)
    {
    }

    public StoreWriteException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    public StoreWriteException(int resultCode, Exception innerException)
        : base("The store could not commit a write.", innerException) => ResultCode = resultCode;

    public int ResultCode { get; }
}

/// <summary>
/// The durable store behind the engine: threads, their events, the streaming checkpoint, drafts and settings.
/// One writer, batched; readers are separate (feature brief 0001, section 3.3). Core allocates sequence
/// numbers; the store only keeps them.
/// </summary>
public interface IThreadStore : IAsyncDisposable
{
    /// <summary>Called for a command that was accepted and then could not be written. Nothing is dropped silently.</summary>
    Action<StoreWriteFailure>? WriteFailed { get; set; }

    /// <summary>Creates or migrates the database. Nothing else may be called until this returns <see cref="StoreOpenOutcome.Ready"/>.</summary>
    Task<StoreOpenOutcome> OpenAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Queues a command. An ordinary command completes when it is queued and is committed within the batch
    /// window; a flushed one completes after its commit, or throws <see cref="StoreWriteException"/>.
    /// </summary>
    ValueTask WriteAsync(WriteCommand command, CancellationToken cancellationToken);

    /// <summary>Completes when everything queued before the call is committed.</summary>
    Task FlushAsync(CancellationToken cancellationToken);

    Task<IReadOnlyList<ThreadRecord>> ReadThreadsAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Up to <paramref name="count"/> events below <paramref name="beforeSeq"/>, the newest ones, oldest first.
    /// <paramref name="kinds"/> empty means every kind.
    /// </summary>
    Task<IReadOnlyList<StoredEvent>> ReadEventsAsync(string threadId, long beforeSeq, int count, IReadOnlyList<string> kinds, CancellationToken cancellationToken);

    /// <summary>
    /// Every event of <paramref name="kind"/> whose <c>ref_seq</c> is between <paramref name="fromRefSeq"/> and
    /// <paramref name="toRefSeq"/>, both included, in seq order: the results of the calls on a page (feature 0002, section 4.5).
    /// </summary>
    Task<IReadOnlyList<StoredEvent>> ReadByRefAsync(string threadId, long fromRefSeq, long toRefSeq, string kind, CancellationToken cancellationToken);

    Task<IReadOnlyList<InFlightMessage>> ReadInFlightAsync(CancellationToken cancellationToken);

    /// <summary>The highest sequence number each thread has used, in an event or an in-flight row.</summary>
    Task<IReadOnlyDictionary<string, long>> ReadHighestSeqAsync(CancellationToken cancellationToken);

    Task<string?> ReadSettingAsync(string key, CancellationToken cancellationToken);

    /// <summary>Every setting whose key starts with <paramref name="keyPrefix"/>, by key.</summary>
    Task<IReadOnlyDictionary<string, string>> ReadSettingsAsync(string keyPrefix, CancellationToken cancellationToken);

    Task<string?> ReadDraftAsync(string scope, CancellationToken cancellationToken);
}
