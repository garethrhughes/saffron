using Saffron.Contracts.Threads;
using Saffron.Core.Providers;
using Saffron.Core.Storage;
using Saffron.Engine.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Engine.Tests;

/// <summary>What a kill and a clean quit each leave behind (feature brief 0001, section 3.3; AC-13; decision A-11).</summary>
public sealed class RecoveryTests : IAsyncDisposable
{
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(20);

    private readonly ManualTimeProvider _time = new();
    private readonly EngineFixture _fixture;
    private CheckpointCounter _checkpoints = null!;

    public RecoveryTests()
    {
        _fixture = new EngineFixture(_time) { WrapStore = store => _checkpoints = new CheckpointCounter(store) };
    }

    public ValueTask DisposeAsync() => _fixture.DisposeAsync();

    /// <summary>
    /// AC-13, on the fixture's clock. Text that arrives just after a checkpoint is the worst case: it waits
    /// 200 ms for the next checkpoint and 50 ms for the writer's batch. The test walks that case to the
    /// millisecond, then "kills" the process (a second engine opens the same files; the first is never
    /// stopped) and reads what recovery kept.
    /// </summary>
    [Fact]
    public async Task A_kill_mid_stream_loses_at_most_250_ms_of_text_and_leaves_the_thread_failed_and_retryable()
    {
        await _fixture.StartAsync();
        TurnGate beforeSecond = new();
        TurnGate never = new();
        _fixture.Provider.Enqueue(new FakeTurn().Session().Emit(new MessageStarted()).Emit(new TextDelta("first,")).Wait(beforeSecond).Emit(new TextDelta("second")).Wait(never));
        ThreadId thread = await _fixture.StartThreadAsync("Count for me");
        await beforeSecond.Reached;

        // 0 ms: "first," arrived. 200 ms: its checkpoint is queued.
        _time.Advance(TimeSpan.FromMilliseconds(200));
        await _checkpoints.ReachedAsync(1).WaitAsync(Limit, TestContext.Current.CancellationToken);

        // 200 ms: "second" arrives, just after that checkpoint. The next one is due 200 ms after the last.
        beforeSecond.Release();
        await never.Reached;
        long secondSentAt = _time.GetTimestamp();
        _time.Advance(TimeSpan.FromMilliseconds(50));
        await _fixture.CommittedAsync(() => InFlightText() == "first,", "the first checkpoint committed");
        _time.Advance(TimeSpan.FromMilliseconds(149));
        _checkpoints.Count.ShouldBe(1);
        _time.Advance(TimeSpan.FromMilliseconds(1));
        await _checkpoints.ReachedAsync(2).WaitAsync(Limit, TestContext.Current.CancellationToken);

        // One millisecond short of the batch window a kill would still lose "second": it was sent 249 ms ago.
        _time.Advance(TimeSpan.FromMilliseconds(49));
        InFlightText().ShouldBe("first,");
        _time.Advance(TimeSpan.FromMilliseconds(1));
        await _fixture.CommittedAsync(() => InFlightText() == "first,second", "the second checkpoint committed");
        _time.GetElapsedTime(secondSentAt).ShouldBe(TimeSpan.FromMilliseconds(250));

        await _fixture.StartAfterAKillAsync();

        _fixture.Column("SELECT payload_json FROM event WHERE seq >= 4 ORDER BY seq").ShouldBe(
        [
            """{"role":"agent","text":"first,second","interrupted":true}""",
            """{"outcome":"interrupted"}""",
            """{"kind":"interrupted","retryable":true,"code":"app_exited"}""",
            """{"from":"working","to":"failed"}""",
        ]);
        _fixture.Column("SELECT state FROM thread").ShouldBe(["failed"]);
        _fixture.Column("SELECT count(*) FROM message_in_flight").ShouldBe(["0"]);
        ThreadPage page = await _fixture.Engine.Threads.ReadOlderAsync(thread, long.MaxValue, 10, TestContext.Current.CancellationToken);
        page.Items.Select(item => item.GetType()).ShouldBe([typeof(UserMessageItem), typeof(AgentMessageItem), typeof(RunErrorItem)]);
        ((AgentMessageItem)page.Items[1]).WasInterrupted.ShouldBeTrue();
        ((RunErrorItem)page.Items[2]).ShouldSatisfyAllConditions(error => error.Kind.ShouldBe(RunErrorKind.Interrupted), error => error.Retryable.ShouldBeTrue());
    }

    [Fact]
    public async Task A_thread_killed_before_any_text_is_failed_and_can_be_continued_in_the_same_session()
    {
        await _fixture.StartAsync();
        TurnGate never = new();
        _fixture.Provider.Enqueue(new FakeTurn().Session().Wait(never));
        ThreadId thread = await _fixture.StartThreadAsync();
        await never.Reached;

        await _fixture.StartAfterAKillAsync();

        _fixture.Column("SELECT state FROM thread").ShouldBe(["failed"]);
        _fixture.Column("SELECT kind FROM event WHERE seq > 3 ORDER BY seq").ShouldBe(["step_finished", "error", "state_changed"]);
        (await _fixture.Engine.Threads.SendAsync(thread, "continue", TestContext.Current.CancellationToken)).ShouldBe(SendBlock.None);

        // Waited for on the provider itself: this fixture's clock stands still, so nothing that is paced by the
        // clock (a subscription's later batches) can be what the test waits on.
        await _fixture.Provider.RequestedAsync(2).WaitAsync(Limit, TestContext.Current.CancellationToken);
        _fixture.Provider.Requests[^1].Session.ShouldBeOfType<ResumeSession>();
    }

    [Fact]
    public async Task A_clean_quit_pauses_a_working_thread_instead_of_failing_it()
    {
        await _fixture.StartAsync();
        TurnGate hold = new();
        _fixture.Provider.Enqueue(new FakeTurn().Session().Emit(new MessageStarted()).Emit(new TextDelta("Half")).Wait(hold));
        await _fixture.StartThreadAsync();
        await hold.Reached;

        await _fixture.RestartAsync();

        _fixture.Provider.RunningTurns.ShouldBe(0);
        _fixture.Column("SELECT state || '/' || state_reason FROM thread").ShouldBe(["stopped/paused"]);
        _fixture.Column("SELECT count(*) FROM event WHERE kind = 'error'").ShouldBe(["0"]);
        _fixture.Column("SELECT json_extract(payload_json, '$.text') FROM event WHERE seq = 4").ShouldBe(["Half"]);
    }

    private string InFlightText() => _fixture.Column("SELECT text FROM message_in_flight").SingleOrDefault() ?? "<no row>";

    /// <summary>Counts the checkpoints the engine queues, so the test knows one has been queued before it moves the clock on.</summary>
    private sealed class CheckpointCounter(IThreadStore inner) : IThreadStore
    {
        private readonly Lock _gate = new();
        private readonly List<(int Count, TaskCompletionSource Reached)> _waiters = [];
        private int _count;

        public int Count => Volatile.Read(ref _count);

        public Action<StoreWriteFailure>? WriteFailed
        {
            get => inner.WriteFailed;
            set => inner.WriteFailed = value;
        }

        public Task ReachedAsync(int count)
        {
            lock (_gate)
            {
                if (_count >= count)
                {
                    return Task.CompletedTask;
                }

                TaskCompletionSource reached = new(TaskCreationOptions.RunContinuationsAsynchronously);
                _waiters.Add((count, reached));
                return reached.Task;
            }
        }

        public async ValueTask WriteAsync(WriteCommand command, CancellationToken cancellationToken)
        {
            await inner.WriteAsync(command, cancellationToken);
            if (command.Ops.Any(op => op is CheckpointInFlight))
            {
                lock (_gate)
                {
                    _count++;
                    foreach ((int count, TaskCompletionSource reached) in _waiters)
                    {
                        if (_count >= count)
                        {
                            reached.TrySetResult();
                        }
                    }
                }
            }
        }

        public Task<StoreOpenOutcome> OpenAsync(CancellationToken cancellationToken) => inner.OpenAsync(cancellationToken);

        public Task FlushAsync(CancellationToken cancellationToken) => inner.FlushAsync(cancellationToken);

        public Task<IReadOnlyList<ThreadRecord>> ReadThreadsAsync(CancellationToken cancellationToken) => inner.ReadThreadsAsync(cancellationToken);

        public Task<IReadOnlyList<StoredEvent>> ReadEventsAfterAsync(string threadId, long afterSeq, int count, IReadOnlyList<string> kinds, CancellationToken cancellationToken) =>
            inner.ReadEventsAfterAsync(threadId, afterSeq, count, kinds, cancellationToken);

        public Task<IReadOnlyList<StoredEvent>> ReadEventsAsync(string threadId, long beforeSeq, int count, IReadOnlyList<string> kinds, CancellationToken cancellationToken) =>
            inner.ReadEventsAsync(threadId, beforeSeq, count, kinds, cancellationToken);

        public Task<IReadOnlyList<StoredEvent>> ReadByRefAsync(string threadId, long fromRefSeq, long toRefSeq, string kind, CancellationToken cancellationToken) =>
            inner.ReadByRefAsync(threadId, fromRefSeq, toRefSeq, kind, cancellationToken);

        public Task<IReadOnlyList<InFlightMessage>> ReadInFlightAsync(CancellationToken cancellationToken) => inner.ReadInFlightAsync(cancellationToken);

        public Task<IReadOnlyDictionary<string, long>> ReadHighestSeqAsync(CancellationToken cancellationToken) => inner.ReadHighestSeqAsync(cancellationToken);

        public Task<string?> ReadSettingAsync(string key, CancellationToken cancellationToken) => inner.ReadSettingAsync(key, cancellationToken);

        public Task<IReadOnlyDictionary<string, string>> ReadSettingsAsync(string keyPrefix, CancellationToken cancellationToken) => inner.ReadSettingsAsync(keyPrefix, cancellationToken);

        public Task<string?> ReadDraftAsync(string scope, CancellationToken cancellationToken) => inner.ReadDraftAsync(scope, cancellationToken);

        public Task<IReadOnlyList<PermissionRuleRecord>> ReadRulesAsync(string threadId, CancellationToken cancellationToken) => inner.ReadRulesAsync(threadId, cancellationToken);

        public Task<KeptProjectConnections> ReadProjectConnectionsAsync(CancellationToken cancellationToken) => inner.ReadProjectConnectionsAsync(cancellationToken);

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

        public Task<Saffron.Core.Projects.StoredProjectCommands> ReadProjectCommandsAsync(string projectId, CancellationToken cancellationToken) => inner.ReadProjectCommandsAsync(projectId, cancellationToken);

        public Task<WorkflowThreadRecord?> ReadWorkflowThreadAsync(string threadId, CancellationToken cancellationToken) => inner.ReadWorkflowThreadAsync(threadId, cancellationToken);

        public Task<IReadOnlyList<ImportOriginRecord>> ReadImportOriginsAsync(string root, CancellationToken cancellationToken) => inner.ReadImportOriginsAsync(root, cancellationToken);

        public ValueTask DisposeAsync() => inner.DisposeAsync();
    }
}
