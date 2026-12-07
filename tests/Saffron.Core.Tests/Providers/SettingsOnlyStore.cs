using Saffron.Core.Storage;

namespace Saffron.Core.Tests.Providers;

/// <summary>
/// A store that keeps only settings, in memory, for the provider settings service alone. A test can hold a write on
/// its way in, the way <c>InterceptingStore.HoldWrite</c> does for the engine's tests, and act while it is held.
/// </summary>
internal sealed class SettingsOnlyStore : IThreadStore
{
    private readonly Lock _gate = new();
    private readonly Dictionary<string, string?> _settings = new(StringComparer.Ordinal);

    public Action<StoreWriteFailure>? WriteFailed { get; set; }

    /// <summary>When it returns a task for a command, the command reaches the settings only once that task completes.</summary>
    public Func<WriteCommand, Task?>? HoldWrite { get; set; }

    /// <summary>What the next start would read.</summary>
    public string? Setting(string key)
    {
        lock (_gate)
        {
            return _settings.GetValueOrDefault(key);
        }
    }

    public void Put(string key, string value)
    {
        lock (_gate)
        {
            _settings[key] = value;
        }
    }

    public ValueTask WriteAsync(WriteCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        if (HoldWrite?.Invoke(command) is Task held)
        {
            return HeldAsync(held, command);
        }

        Apply(command);
        return ValueTask.CompletedTask;
    }

    private async ValueTask HeldAsync(Task held, WriteCommand command)
    {
        await held.ConfigureAwait(false);
        Apply(command);
    }

    private void Apply(WriteCommand command)
    {
        lock (_gate)
        {
            foreach (SetSetting setting in command.Ops.OfType<SetSetting>())
            {
                _settings[setting.Key] = setting.ValueJson;
            }
        }
    }

    public Task<string?> ReadSettingAsync(string key, CancellationToken cancellationToken) => Task.FromResult(Setting(key));

    public Task<StoreOpenOutcome> OpenAsync(CancellationToken cancellationToken) => throw new NotSupportedException();

    public Task FlushAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task<IReadOnlyList<ThreadRecord>> ReadThreadsAsync(CancellationToken cancellationToken) => throw new NotSupportedException();

    public Task<IReadOnlyList<StoredEvent>> ReadEventsAsync(string threadId, long beforeSeq, int count, IReadOnlyList<string> kinds, CancellationToken cancellationToken) =>
        throw new NotSupportedException();

    public Task<IReadOnlyList<StoredEvent>> ReadEventsAfterAsync(string threadId, long afterSeq, int count, IReadOnlyList<string> kinds, CancellationToken cancellationToken) =>
        throw new NotSupportedException();

    public Task<IReadOnlyList<StoredEvent>> ReadByRefAsync(string threadId, long fromRefSeq, long toRefSeq, string kind, CancellationToken cancellationToken) =>
        throw new NotSupportedException();

    public Task<IReadOnlyList<InFlightMessage>> ReadInFlightAsync(CancellationToken cancellationToken) => throw new NotSupportedException();

    public Task<IReadOnlyDictionary<string, long>> ReadHighestSeqAsync(CancellationToken cancellationToken) => throw new NotSupportedException();

    public Task<IReadOnlyDictionary<string, string>> ReadSettingsAsync(string keyPrefix, CancellationToken cancellationToken) => throw new NotSupportedException();

    public Task<string?> ReadDraftAsync(string scope, CancellationToken cancellationToken) => throw new NotSupportedException();

    public Task<IReadOnlyList<PermissionRuleRecord>> ReadRulesAsync(string threadId, CancellationToken cancellationToken) => throw new NotSupportedException();

    public Task<IReadOnlyList<LiveProcessRecord>> ReadLiveProcessesAsync(CancellationToken cancellationToken) => throw new NotSupportedException();

    public Task<IReadOnlyList<ProjectRecord>> ReadProjectsAsync(CancellationToken cancellationToken) => throw new NotSupportedException();

    public Task<WorkspaceRecord?> ReadWorkspaceAsync(string threadId, CancellationToken cancellationToken) => throw new NotSupportedException();

    public Task<IReadOnlyList<SnapshotRecord>> ReadSnapshotsAsync(string threadId, CancellationToken cancellationToken) => throw new NotSupportedException();

    public Task<ThreadCopyRecord?> ReadThreadCopyAsync(string threadId, CancellationToken cancellationToken) => throw new NotSupportedException();

    public Task<WorkflowThreadRecord?> ReadWorkflowThreadAsync(string threadId, CancellationToken cancellationToken) => throw new NotSupportedException();

    public Task<IReadOnlyList<ImportOriginRecord>> ReadImportOriginsAsync(string root, CancellationToken cancellationToken) => throw new NotSupportedException();

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}
