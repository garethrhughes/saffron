using System.Threading.Tasks.Sources;
using Saffron.Core.Storage;

namespace Saffron.Engine.Testing;

/// <summary>Stands between the engine and the store so a test can act at the moment the engine hands over a write.</summary>
public sealed class InterceptingStore(IThreadStore inner) : IThreadStore
{
    private Func<Task>? _beforeFlush;

    /// <summary>Called on the engine's thread, before the command reaches the store.</summary>
    public Action<WriteCommand>? BeforeWrite { get; set; }

    public Action<StoreWriteFailure>? WriteFailed
    {
        get => inner.WriteFailed;
        set => inner.WriteFailed = value;
    }

    /// <summary>When set, the next flushed command waits for it before it reaches the store; then it is cleared.</summary>
    public Task? BeforeFlushBlocking { get; set; }

    /// <summary>
    /// When set, a command for which it returns a task waits for that task before it reaches the store; a null task lets
    /// the command through at once. The engine's await of the write waits with it, so a test can act while a write is
    /// on its way and not yet queued.
    /// </summary>
    public Func<WriteCommand, Task?>? HoldWrite { get; set; }

    /// <summary>As <see cref="HoldWrite"/>, once the store has the command: it is stored, and the engine isn't told yet.</summary>
    public Func<WriteCommand, Task?>? HoldWritten { get; set; }

    /// <summary>
    /// When set, given the kinds a newest-first read of events asked for, once the store has read them: what was read reaches the engine
    /// when the task it returns ends, whatever was written meanwhile; null lets it through.
    /// </summary>
    public Func<IReadOnlyList<string>, Task?>? HoldRead { get; set; }

    /// <summary>When set, called as a project's commands are read; what it throws, the read throws.</summary>
    public Action? ReadingProjectCommands { get; set; }

    private Action? _heldFlushAwaited;

    /// <summary>
    /// When set with <see cref="BeforeFlushBlocking"/>, called once, on the engine's flow, at the moment the engine awaits that
    /// held write; then cleared (feature 0014). It is the definite moment at which the engine has chosen to wait for the
    /// commit: a test lets the write go then, where it once gave a broken engine a few hundred milliseconds to answer early.
    /// <para>
    /// Its limit: it is told when anything waits on the write, and <c>written.AsTask()</c> left unawaited waits on it too, so
    /// an engine that turns the write into a task it then drops is not told apart here. A test pairs it with
    /// <see cref="HeldFlushCommitted"/>, which sees the order at the commit itself.
    /// </para>
    /// </summary>
    public Action? HeldFlushAwaited
    {
        get => _heldFlushAwaited;
        set => _heldFlushAwaited = value;
    }

    /// <summary>
    /// When set with <see cref="BeforeFlushBlocking"/>, called once, after that held write has committed in the store and
    /// before the engine's await of it can end; then cleared (feature 0014). What a test reads here is how things stood at
    /// the commit.
    /// </summary>
    public Action? HeldFlushCommitted { get; set; }

    /// <summary>When set, a command it picks fails as a write the database refused would; then it is cleared.</summary>
    public Func<WriteCommand, bool>? FailWrite { get; set; }

    public ValueTask WriteAsync(WriteCommand command, CancellationToken cancellationToken)
    {
        BeforeWrite?.Invoke(command);
        if (FailWrite is { } fail && fail(command))
        {
            FailWrite = null;
            return ValueTask.FromException(new StoreWriteException("The test refused this write."));
        }

        if (HoldWrite?.Invoke(command) is Task held)
        {
            return HeldAsync(held, command, cancellationToken);
        }

        if (HoldWritten?.Invoke(command) is Task untold)
        {
            return UntoldAsync(inner.WriteAsync(command, cancellationToken), untold);
        }

        if (command.Flush && BeforeFlushBlocking is Task blocking)
        {
            BeforeFlushBlocking = null;
            Action? committed = HeldFlushCommitted;
            HeldFlushCommitted = null;
            Task flushed = HeldThenToldAsync(blocking, command, committed, cancellationToken);
            return Interlocked.Exchange(ref _heldFlushAwaited, null) is Action awaited ? new ValueTask(new AwaitWatch(flushed, awaited), 0) : new ValueTask(flushed);
        }

        return inner.WriteAsync(command, cancellationToken);
    }

    private static async ValueTask UntoldAsync(ValueTask written, Task untold)
    {
        await written.ConfigureAwait(false);
        await untold.ConfigureAwait(false);
    }

    private async ValueTask HeldAsync(Task blocking, WriteCommand command, CancellationToken cancellationToken)
    {
        await blocking.ConfigureAwait(false);
        await inner.WriteAsync(command, cancellationToken).ConfigureAwait(false);
    }

    private async Task HeldThenToldAsync(Task blocking, WriteCommand command, Action? committed, CancellationToken cancellationToken)
    {
        await HeldAsync(blocking, command, cancellationToken).ConfigureAwait(false);
        committed?.Invoke();
    }

    public Task<StoreOpenOutcome> OpenAsync(CancellationToken cancellationToken) => inner.OpenAsync(cancellationToken);

    /// <summary>Called once, on the next flush after it is set, before the flush reaches the store; then cleared.</summary>
    public Func<Task>? BeforeFlush
    {
        get => _beforeFlush;
        set => _beforeFlush = value;
    }

    public async Task FlushAsync(CancellationToken cancellationToken)
    {
        if (Interlocked.Exchange(ref _beforeFlush, null) is Func<Task> before)
        {
            await before().ConfigureAwait(false);
        }

        await inner.FlushAsync(cancellationToken).ConfigureAwait(false);
    }

    public Task<IReadOnlyList<ThreadRecord>> ReadThreadsAsync(CancellationToken cancellationToken) => inner.ReadThreadsAsync(cancellationToken);

    public Task<IReadOnlyList<StoredEvent>> ReadEventsAfterAsync(string threadId, long afterSeq, int count, IReadOnlyList<string> kinds, CancellationToken cancellationToken) =>
        inner.ReadEventsAfterAsync(threadId, afterSeq, count, kinds, cancellationToken);

    public async Task<IReadOnlyList<StoredEvent>> ReadEventsAsync(string threadId, long beforeSeq, int count, IReadOnlyList<string> kinds, CancellationToken cancellationToken)
    {
        IReadOnlyList<StoredEvent> events = await inner.ReadEventsAsync(threadId, beforeSeq, count, kinds, cancellationToken).ConfigureAwait(false);
        if (HoldRead?.Invoke(kinds) is Task held)
        {
            await held.ConfigureAwait(false);
        }

        return events;
    }

    public Task<IReadOnlyList<StoredEvent>> ReadByRefAsync(string threadId, long fromRefSeq, long toRefSeq, string kind, CancellationToken cancellationToken) =>
        inner.ReadByRefAsync(threadId, fromRefSeq, toRefSeq, kind, cancellationToken);

    public Task<IReadOnlyList<InFlightMessage>> ReadInFlightAsync(CancellationToken cancellationToken) => inner.ReadInFlightAsync(cancellationToken);

    public Task<IReadOnlyDictionary<string, long>> ReadHighestSeqAsync(CancellationToken cancellationToken) => inner.ReadHighestSeqAsync(cancellationToken);

    public Task<string?> ReadSettingAsync(string key, CancellationToken cancellationToken) => inner.ReadSettingAsync(key, cancellationToken);

    public Task<IReadOnlyDictionary<string, string>> ReadSettingsAsync(string keyPrefix, CancellationToken cancellationToken) => inner.ReadSettingsAsync(keyPrefix, cancellationToken);

    public Task<string?> ReadDraftAsync(string scope, CancellationToken cancellationToken) => inner.ReadDraftAsync(scope, cancellationToken);

    public Task<IReadOnlyList<PermissionRuleRecord>> ReadRulesAsync(string threadId, CancellationToken cancellationToken) => inner.ReadRulesAsync(threadId, cancellationToken);

    /// <summary>When set, what is kept of projects' connections can't be read: it is thrown.</summary>
    public Exception? ProjectConnectionsUnreadable { get; set; }

    public Task<KeptProjectConnections> ReadProjectConnectionsAsync(CancellationToken cancellationToken) =>
        ProjectConnectionsUnreadable is Exception failure ? Task.FromException<KeptProjectConnections>(failure) : inner.ReadProjectConnectionsAsync(cancellationToken);

    public Task<IReadOnlyList<KeptConnectionDefinition>> ReadConnectionDefinitionsAsync(CancellationToken cancellationToken) =>
        inner.ReadConnectionDefinitionsAsync(cancellationToken);

    public Task<IReadOnlyList<(ConnectionToolKey Key, string Definition)>> ReadConnectionAllowancesAsync(string threadId, CancellationToken cancellationToken) =>
        inner.ReadConnectionAllowancesAsync(threadId, cancellationToken);

    public Task<IReadOnlyList<(long CallSeq, ConnectionToolKey Key)>> ReadConnectionCallsAsync(string threadId, CancellationToken cancellationToken) =>
        inner.ReadConnectionCallsAsync(threadId, cancellationToken);

    public Task<ThreadCheckerRecord?> ReadCheckerAsync(string threadId, CancellationToken cancellationToken) => inner.ReadCheckerAsync(threadId, cancellationToken);

    public Task<IReadOnlyList<Saffron.Contracts.Threads.ThreadAllowance>> ReadAllowancesAsync(string threadId, CancellationToken cancellationToken) =>
        inner.ReadAllowancesAsync(threadId, cancellationToken);

    public Task<IReadOnlyList<PullRequestRecord>> ReadPullRequestsAsync(CancellationToken cancellationToken) => inner.ReadPullRequestsAsync(cancellationToken);

    public Task<IReadOnlyList<LiveProcessRecord>> ReadLiveProcessesAsync(CancellationToken cancellationToken) => inner.ReadLiveProcessesAsync(cancellationToken);

    public Task<IReadOnlyList<ProjectRecord>> ReadProjectsAsync(CancellationToken cancellationToken) => inner.ReadProjectsAsync(cancellationToken);

    public Task<WorkspaceRecord?> ReadWorkspaceAsync(string threadId, CancellationToken cancellationToken) => inner.ReadWorkspaceAsync(threadId, cancellationToken);

    public Task<IReadOnlyList<SnapshotRecord>> ReadSnapshotsAsync(string threadId, CancellationToken cancellationToken) => inner.ReadSnapshotsAsync(threadId, cancellationToken);

    public Task<ThreadCopyRecord?> ReadThreadCopyAsync(string threadId, CancellationToken cancellationToken) => inner.ReadThreadCopyAsync(threadId, cancellationToken);

    public Task<IReadOnlyList<SkillCopyRecord>> ReadAssistantSkillsAsync(string threadId, CancellationToken cancellationToken) => inner.ReadAssistantSkillsAsync(threadId, cancellationToken);

    public Task<DefinitionFileCopy?> ReadThreadCommandsAsync(string threadId, CancellationToken cancellationToken) => inner.ReadThreadCommandsAsync(threadId, cancellationToken);

    public Task<IReadOnlyList<Saffron.Core.Projects.ProjectCommand>?> ReadThreadProjectCommandsAsync(string threadId, CancellationToken cancellationToken) => inner.ReadThreadProjectCommandsAsync(threadId, cancellationToken);

    public Task<Saffron.Core.Projects.ThreadProjectParts> ReadThreadProjectPartsAsync(string threadId, CancellationToken cancellationToken) => inner.ReadThreadProjectPartsAsync(threadId, cancellationToken);

    public Task<Saffron.Core.Projects.StoredProjectCommands> ReadProjectCommandsAsync(string projectId, CancellationToken cancellationToken)
    {
        ReadingProjectCommands?.Invoke();
        return inner.ReadProjectCommandsAsync(projectId, cancellationToken);
    }

    public Task<WorkflowThreadRecord?> ReadWorkflowThreadAsync(string threadId, CancellationToken cancellationToken) => inner.ReadWorkflowThreadAsync(threadId, cancellationToken);

    public Task<IReadOnlyList<ImportOriginRecord>> ReadImportOriginsAsync(string root, CancellationToken cancellationToken) => inner.ReadImportOriginsAsync(root, cancellationToken);

    public ValueTask DisposeAsync() => inner.DisposeAsync();

    /// <summary>A held write as the engine sees it, which says when it is first awaited.</summary>
    private sealed class AwaitWatch(Task held, Action awaited) : IValueTaskSource
    {
        private int _told;

        public ValueTaskSourceStatus GetStatus(short token) => held.Status switch
        {
            TaskStatus.RanToCompletion => ValueTaskSourceStatus.Succeeded,
            TaskStatus.Faulted => ValueTaskSourceStatus.Faulted,
            TaskStatus.Canceled => ValueTaskSourceStatus.Canceled,
            _ => ValueTaskSourceStatus.Pending,
        };

        public void OnCompleted(Action<object?> continuation, object? state, short token, ValueTaskSourceOnCompletedFlags flags)
        {
            if (Interlocked.Exchange(ref _told, 1) == 0)
            {
                awaited();
            }

            held.ContinueWith(_ => continuation(state), CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        }

        public void GetResult(short token) => held.GetAwaiter().GetResult();
    }
}
