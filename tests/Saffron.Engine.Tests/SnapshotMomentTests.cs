using Saffron.Contracts.Changes;
using Saffron.Contracts.Threads;
using Saffron.Core.Changes;
using Saffron.Core.Git;
using Saffron.Core.Providers;
using Saffron.Core.Storage;
using Saffron.Core.Threads;
using Saffron.Engine.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Engine.Tests;

/// <summary>
/// Feature 0005, sections 5 to 7 (AC-1, AC-2, AC-7, AC-9): when a thread's snapshots are taken, what is recorded of each,
/// and that none of it ever changes a turn.
/// </summary>
public sealed class SnapshotMomentTests : IAsyncDisposable
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(20);

    private readonly SnapshotWorld _world = new();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private EngineFixture Fixture => _world.Fixture;

    public ValueTask DisposeAsync() => _world.DisposeAsync();

    [Fact]
    public async Task A_baseline_is_written_before_the_first_turn()
    {
        await _world.StartAsync();
        TaskCompletionSource hold = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _world.Git.CaptureWaitsFor = hold.Task;
        _world.Git.HeadCommit = FakeGitTool.CommitOf("main");
        Fixture.Provider.Enqueue(_world.Editing(folder => SnapshotWorld.Write(folder, "notes.txt", "written by the agent\n")));

        TaskCompletionSource awaited = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Fixture.Signals.BeforeTurnSnapshotAwaited = () => awaited.TrySetResult();
        Task requested = Fixture.Provider.RequestedAsync(1);

        ThreadId thread = await _world.BeginAsync(SnapshotWorld.Worktree);

        // The turn waits for its baseline (O-9). The capture is held until this test releases it, so a turn that went
        // ahead would reach the provider while the engine never says it waits; one that waits says so and stops there.
        try
        {
            await Task.WhenAny(awaited.Task, requested).WaitAsync(Patience, Token);
            requested.IsCompleted.ShouldBeFalse("the provider was given the folder before its baseline was taken");
            awaited.Task.IsCompleted.ShouldBeTrue();
        }
        finally
        {
            hold.TrySetResult();
        }

        IReadOnlyList<SnapshotRecord> rows = await _world.RowsAsync(thread, attempts: 2);

        rows.Select(row => (row.N, row.Kind)).ShouldBe([(0, SnapshotKinds.Baseline), (1, SnapshotKinds.AfterTurn)]);
        rows[0].HeadCommit.ShouldBe(FakeGitTool.CommitOf("main"));
        rows[0].TreeId.ShouldNotBe(rows[1].TreeId);
        _world.Git.Calls.SkipWhile(call => call != "capture").Take(2).ShouldBe(["capture", "snapshot"]);
        Fixture.Provider.Requests.ShouldHaveSingleItem();
    }

    [Theory]
    [InlineData("finished")]
    [InlineData("failed")]
    [InlineData("stopped")]
    public async Task A_snapshot_is_written_after_a_finished_a_failed_and_a_stopped_turn(string ending)
    {
        await _world.StartAsync();
        TurnGate hold = new();
        FakeTurn turn = _world.Acting(folder => SnapshotWorld.Write(folder, "notes.txt", "written by the agent\n"));
        (FakeTurn script, ThreadState state) = ending switch
        {
            "finished" => (turn.Emit(new TurnCompleted()), ThreadState.Done),
            "failed" => (turn.Emit(new TurnFailed(RunErrorKind.ProcessExited, Retryable: true, RetryAfter: null, "stream_ended")), ThreadState.Failed),
            _ => (turn.Wait(hold), ThreadState.Stopped),
        };
        Fixture.Provider.Enqueue(script);

        ThreadId thread = await _world.BeginAsync(SnapshotWorld.Worktree);
        await using ThreadView view = Fixture.Observe(thread);
        if (ending == "stopped")
        {
            await hold.Reached;
            await _world.Threads.PauseAsync(thread, Token);
        }

        await view.WaitForStateAsync(state);
        IReadOnlyList<SnapshotRecord> rows = await _world.RowsAsync(thread, attempts: 2);

        rows.Select(row => row.Kind).ShouldBe([SnapshotKinds.Baseline, SnapshotKinds.AfterTurn]);
        rows[1].TreeId.ShouldNotBe(rows[0].TreeId);

        // Section 6.3: the turn's own end is in the log before its snapshot is.
        _world.EventKindsOf(thread).TakeLast(3).ShouldBe(["step_finished", "state_changed", "snapshot"]);
        string step = Fixture.Column($"SELECT step_execution_id FROM event WHERE kind = 'step_finished' AND thread_id = '{thread.Value}'").ShouldHaveSingleItem();
        rows.Select(row => row.StepExecutionId).ShouldBe([step, step]);
        Fixture.Column($"SELECT step_execution_id FROM event WHERE kind = 'snapshot' AND thread_id = '{thread.Value}'").ShouldBe([step, step]);
    }

    [Fact]
    public async Task An_unchanged_turn_still_writes_a_snapshot()
    {
        await _world.StartAsync();

        ThreadId thread = await _world.RunAsync(SnapshotWorld.Worktree);
        List<SnapshotPayload> attempts = await _world.AttemptsAsync(thread, 2);
        IReadOnlyList<SnapshotRecord> rows = await Fixture.Store.ReadSnapshotsAsync(thread.Value, Token);

        rows.Select(row => row.Kind).ShouldBe([SnapshotKinds.Baseline, SnapshotKinds.AfterTurn]);
        rows[1].TreeId.ShouldBe(rows[0].TreeId);
        rows[1].CommitId.ShouldNotBe(rows[0].CommitId);
        attempts[1].Changed.ShouldBe(false);
    }

    [Fact]
    public async Task Every_snapshot_appends_a_snapshot_event_with_its_number_and_commit()
    {
        await _world.StartAsync();
        Fixture.Provider.Enqueue(_world.Editing(folder => SnapshotWorld.Write(folder, "notes.txt", "one\n")));
        ThreadId thread = await _world.RunAsync(SnapshotWorld.Worktree);
        await _world.SendAsync(thread, turn: 2);

        List<SnapshotPayload> attempts = await _world.AttemptsAsync(thread, 3);
        IReadOnlyList<SnapshotRecord> rows = await Fixture.Store.ReadSnapshotsAsync(thread.Value, Token);

        attempts.ShouldBe(
        [
            new SnapshotPayload(SnapshotKinds.Baseline, SnapshotOutcomes.Written, 0, rows[0].CommitId, Hooks: HooksFacts.Outside),
            new SnapshotPayload(SnapshotKinds.AfterTurn, SnapshotOutcomes.Written, 1, rows[1].CommitId, Changed: true),
            new SnapshotPayload(SnapshotKinds.AfterTurn, SnapshotOutcomes.Written, 2, rows[2].CommitId, Changed: false),
        ]);
        _world.Git.SnapshotRefs(_world.Place(thread)).ShouldBe(rows.ToDictionary(row => row.N, row => row.CommitId), ignoreOrder: true);
        List<string> seqs = Fixture.Column($"SELECT seq FROM event WHERE kind = 'snapshot' AND thread_id = '{thread.Value}' ORDER BY seq");
        rows.Select(row => row.EventSeq.ToString(System.Globalization.CultureInfo.InvariantCulture)).ShouldBe(seqs);
    }

    [Fact]
    public async Task The_event_log_shows_a_snapshot_by_its_kind_outcome_number_and_short_commit()
    {
        await _world.StartAsync();
        _world.Git.FailNextCapture(SnapshotCodes.TooManyFiles);
        ThreadId thread = await _world.RunAsync(SnapshotWorld.Worktree);
        IReadOnlyList<SnapshotRecord> rows = await _world.RowsAsync(thread, attempts: 2);

        EventLogBatch log = await TurnTests.FirstAsync(_world.Threads.ObserveEventLogAsync(thread, 50, Token));

        List<EventLogRow> snapshots = [.. log.Rows.Where(row => row.Kind == "snapshot")];
        snapshots[0].Fields.ShouldBe([new EventLogField("kind", "baseline"), new EventLogField("outcome", "failed"), new EventLogField("code", "too_many_files")]);
        snapshots[1].Fields.ShouldBe(
        [
            new EventLogField("kind", "late_baseline"), new EventLogField("outcome", "written"), new EventLogField("n", "0"),
            new EventLogField("commit", rows[0].CommitId[..12]),
        ]);
    }

    [Fact]
    public async Task A_snapshot_is_not_a_row_of_the_thread()
    {
        await _world.StartAsync();
        ThreadId thread = await _world.RunAsync(SnapshotWorld.Worktree);
        await _world.AttemptsAsync(thread, 2);

        await using ThreadView view = Fixture.Observe(thread);
        await view.WaitForStateAsync(ThreadState.Done);

        view.Items.Select(item => item.GetType().Name).ShouldBe([nameof(UserMessageItem), nameof(AgentMessageItem)]);
    }

    [Fact]
    public async Task Snapshots_are_still_there_after_a_restart()
    {
        await _world.StartAsync();
        Fixture.Provider.Enqueue(_world.Editing(folder => SnapshotWorld.Write(folder, "notes.txt", "one\n")));
        ThreadId thread = await _world.RunAsync(SnapshotWorld.Worktree);
        IReadOnlyList<SnapshotRecord> before = await _world.RowsAsync(thread, attempts: 2);

        await Fixture.RestartAsync();
        IReadOnlyList<SnapshotRecord> after = await Fixture.Store.ReadSnapshotsAsync(thread.Value, Token);
        Fixture.Provider.Enqueue(_world.Editing(folder => SnapshotWorld.Write(folder, "notes.txt", "two\n")));
        await _world.SendAsync(thread, turn: 2);
        IReadOnlyList<SnapshotRecord> later = await _world.RowsAsync(thread, attempts: 3);

        after.ShouldBe(before);

        // The second engine read them: the turn after the restart goes on from their numbers, and nothing was caught up.
        later.Select(row => (row.N, row.Kind)).ShouldBe([(0, SnapshotKinds.Baseline), (1, SnapshotKinds.AfterTurn), (2, SnapshotKinds.AfterTurn)]);
        Fixture.Provider.Tidied.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_turn_that_ended_with_no_snapshot_is_caught_up_at_start()
    {
        await _world.StartAsync();
        TurnGate hold = new();
        Fixture.Provider.Enqueue(_world.Acting(folder => SnapshotWorld.Write(folder, "notes.txt", "written before the app died\n")).Wait(hold));
        ThreadId thread = await _world.BeginAsync(SnapshotWorld.Worktree);
        await hold.Reached;
        await _world.AttemptsAsync(thread, 1);

        await Fixture.StartAfterAKillAsync();
        IReadOnlyList<SnapshotRecord> rows = await _world.RowsAsync(thread, attempts: 2);

        rows.Select(row => (row.N, row.Kind)).ShouldBe([(0, SnapshotKinds.Baseline), (1, SnapshotKinds.AfterTurn)]);
        rows[1].TreeId.ShouldNotBe(rows[0].TreeId);
        rows[1].StepExecutionId.ShouldBe(rows[0].StepExecutionId);
        _world.EventKindsOf(thread).TakeLast(4).ShouldBe(["step_finished", "error", "state_changed", "snapshot"]);
    }

    [Fact]
    public async Task A_turn_stopped_by_quitting_is_caught_up_at_the_next_start()
    {
        await _world.StartAsync();
        TurnGate hold = new();
        Fixture.Provider.Enqueue(_world.Acting(folder => SnapshotWorld.Write(folder, "notes.txt", "written before the quit\n")).Wait(hold));
        ThreadId thread = await _world.BeginAsync(SnapshotWorld.Worktree);
        await hold.Reached;

        await Fixture.Engine.StopAsync(Token);

        // Section 6.1: once the app is leaving, the snapshot of a turn's end is not started.
        _world.SnapshotEvents(thread).Count.ShouldBe(1);
        await Fixture.StartAsync();
        IReadOnlyList<SnapshotRecord> rows = await _world.RowsAsync(thread, attempts: 2);
        rows.Select(row => row.Kind).ShouldBe([SnapshotKinds.Baseline, SnapshotKinds.AfterTurn]);
        rows[1].TreeId.ShouldNotBe(rows[0].TreeId);
        await Fixture.CloseAsync();
        string.Concat(Directory.GetFiles(Fixture.LogDirectory).Select(File.ReadAllText)).ShouldContain("\"Id\":1070");
    }

    [Fact]
    public async Task The_runtimes_leftovers_are_tidied_before_a_caught_up_snapshot()
    {
        await _world.StartAsync();
        TurnGate hold = new();

        // What the runtime does as it starts (feature 0004, Z-1): an empty placeholder in the folder, removed when the turn ends.
        Fixture.Provider.Enqueue(_world.Acting(folder => SnapshotWorld.Write(folder, ".env", string.Empty)).Wait(hold));
        Fixture.Provider.OnTidy = data => File.Delete(Path.Combine(data.WorkingDirectory, ".env"));
        ThreadId thread = await _world.BeginAsync(SnapshotWorld.Checkout);
        await hold.Reached;
        await _world.AttemptsAsync(thread, 1);

        await Fixture.StartAfterAKillAsync();
        IReadOnlyList<SnapshotRecord> rows = await _world.RowsAsync(thread, attempts: 2);

        SessionDataRef tidied = Fixture.Provider.Tidied.ShouldHaveSingleItem();
        (tidied.WorkingDirectory, tidied.ThreadKey, tidied.WorkingDirectoryShared).ShouldBe((_world.Folder, thread.Value, true));
        tidied.ProviderStateDirectory.ShouldBe(Fixture.Paths.ProviderStateDirectory("fake", thread.Value));
        rows[1].TreeId.ShouldBe(rows[0].TreeId);
    }

    [Fact]
    public async Task A_catch_up_that_throws_for_one_thread_still_frees_every_thread_after_it()
    {
        // Review R8: an exception that is not a cancellation left the loop, and the threads after it kept a tail nobody
        // would ever complete: their next turn waited for ever. Three threads, the middle one's catch-up throws.
        await _world.StartAsync();
        await Fixture.Engine.RunSettings.SetRunningCapAsync(3, Token);
        List<ThreadId> threads = [];
        for (int index = 0; index < 3; index++)
        {
            TurnGate hold = new();
            Fixture.Provider.Enqueue(_world.Acting(folder => SnapshotWorld.Write(folder, "notes.txt", "written before the app died\n")).Wait(hold));
            ThreadId thread = await _world.BeginAsync(SnapshotWorld.Worktree);
            await hold.Reached.WaitAsync(Patience, Token);
            await _world.AttemptsAsync(thread, 1);
            threads.Add(thread);
        }

        Fixture.Paths.UnnameableThread = threads[1].Value;
        await Fixture.StartAfterAKillAsync();

        (await _world.RowsAsync(threads[0], attempts: 2)).Count.ShouldBe(2);
        (await _world.RowsAsync(threads[2], attempts: 2)).Count.ShouldBe(2);

        // Every thread's next turn is let through, the one whose catch-up threw too: its change is taken by the marker before the turn.
        Fixture.Paths.UnnameableThread = null;
        foreach (ThreadId thread in threads)
        {
            await using ThreadView view = Fixture.Observe(thread);
            Fixture.Provider.Enqueue(FakeTurn.Reply("ok"));
            (await _world.Threads.SendAsync(thread, "More", Token)).ShouldBe(SendBlock.None);
            await view.WaitForTurnAsync(2, ThreadState.Done);
        }

        (await _world.AttemptsAsync(threads[1], 3)).Select(attempt => attempt.Kind).ShouldBe([SnapshotKinds.Baseline, SnapshotKinds.BeforeTurn, SnapshotKinds.AfterTurn]);
    }

    [Fact]
    public async Task A_tidy_up_that_throws_does_not_stop_the_caught_up_snapshot()
    {
        await _world.StartAsync();
        TurnGate hold = new();
        Fixture.Provider.Enqueue(new FakeTurn().Session().Wait(hold));
        Fixture.Provider.OnTidy = _ => throw new IOException("canary-tidy-failure");
        ThreadId thread = await _world.BeginAsync(SnapshotWorld.Checkout);
        await hold.Reached;

        await Fixture.StartAfterAKillAsync();

        (await _world.RowsAsync(thread, attempts: 2)).Count.ShouldBe(2);
    }

    [Fact]
    public async Task A_ref_left_without_a_row_is_pruned_and_the_number_reused()
    {
        await _world.StartAsync();
        ThreadId thread = await _world.RunAsync(SnapshotWorld.Worktree);
        await _world.AttemptsAsync(thread, 2);
        SnapshotPlace place = _world.Place(thread);
        _world.Git.PlantRef(place, 2);
        string planted = _world.Git.SnapshotRefs(place)[2];

        await _world.SendAsync(thread, turn: 2);
        IReadOnlyList<SnapshotRecord> rows = await _world.RowsAsync(thread, attempts: 3);

        rows.Select(row => row.N).ShouldBe([0, 1, 2]);
        _world.Git.Calls.Count(call => call == "prune").ShouldBe(1);
        IReadOnlyDictionary<int, string> refs = _world.Git.SnapshotRefs(place);
        refs.Keys.Order().ShouldBe([0, 1, 2]);
        refs[2].ShouldBe(rows[2].CommitId);
        refs[2].ShouldNotBe(planted);
    }

    public static TheoryData<string> FailureCodes =>
    [
        SnapshotCodes.GitMissing, SnapshotCodes.GitChanged, SnapshotCodes.TimedOut, SnapshotCodes.StoreFailed, SnapshotCodes.StoreChanged,
        SnapshotCodes.RepositoryUnreachable, SnapshotCodes.RepositoryUnsupported, SnapshotCodes.WorkspaceMissing, SnapshotCodes.TooManyFiles, SnapshotCodes.TooMuchData,
        SnapshotCodes.TooManyFilters, SnapshotCodes.TreeChanging, SnapshotCodes.GitFailed, SnapshotCodes.StoreWriteFailed,
    ];

    [Theory]
    [MemberData(nameof(FailureCodes))]
    public async Task A_failing_snapshot_changes_nothing_about_the_turn(string code)
    {
        Fixture.Changes = new ChangesOptions { TreeChangingRetryDelay = TimeSpan.FromMilliseconds(1) };
        await _world.StartAsync();
        FakeTurn Failing() => _world.Acting(folder => SnapshotWorld.Write(folder, "notes.txt", "one\n"))
            .Emit(new MessageStarted()).Emit(new TextDelta("Half an ans"))
            .Emit(new TurnFailed(RunErrorKind.UsageLimit, Retryable: true, RetryAfter: DateTimeOffset.FromUnixTimeSeconds(1_900_000_000), "usage_limit"));

        Fixture.Provider.Enqueue(Failing());
        ThreadId recorded = await _world.RunAsync(SnapshotWorld.Worktree, state: ThreadState.Failed);
        await _world.AttemptsAsync(recorded, 2);

        // Every capture of the second thread fails: its baseline and its turn's end, the retry of a changing tree included.
        _world.Git.FailNextCapture(code, times: 4);
        Fixture.Provider.Enqueue(Failing());
        ThreadId unrecorded = await _world.RunAsync(SnapshotWorld.Worktree, state: ThreadState.Failed);
        List<SnapshotPayload> attempts = await _world.AttemptsAsync(unrecorded, 2);

        attempts.ShouldBe(
        [
            new SnapshotPayload(SnapshotKinds.Baseline, SnapshotOutcomes.Failed, Code: code),
            new SnapshotPayload(SnapshotKinds.LateBaseline, SnapshotOutcomes.Failed, Code: code),
        ]);
        (await Fixture.Store.ReadSnapshotsAsync(unrecorded.Value, Token)).ShouldBeEmpty();
        await using ThreadView expected = Fixture.Observe(recorded);
        await using ThreadView actual = Fixture.Observe(unrecorded);
        await expected.WaitForStateAsync(ThreadState.Failed);
        await actual.WaitForStateAsync(ThreadState.Failed);
        (actual.Header!.State, actual.Header.Reason, actual.Header.CanPause).ShouldBe((expected.Header!.State, expected.Header.Reason, expected.Header.CanPause));
        actual.Failure.ShouldNotBeNull().ShouldBe(expected.Failure);
        actual.Composer!.Block.ShouldBe(expected.Composer!.Block);
        actual.Composer.Chips.ShouldBe(expected.Composer.Chips);
        actual.Items.Select(Shape).ShouldBe(expected.Items.Select(Shape));
        _world.EventKindsOf(unrecorded).Where(kind => kind != "snapshot").ShouldBe(_world.EventKindsOf(recorded).Where(kind => kind != "snapshot"));
        Payloads(unrecorded).ShouldBe(Payloads(recorded));
        (await ThreadSnapshotAsync(unrecorded)).ChangesNotRecorded.ShouldBeTrue();
        (await ThreadSnapshotAsync(recorded)).ChangesNotRecorded.ShouldBeFalse();

        static string Shape(ThreadItem item) => item switch
        {
            UserMessageItem user => $"user:{user.Text}",
            AgentMessageItem agent => $"agent:{agent.IsStreaming}:{agent.WasInterrupted}:{agent.Blocks.Count}",
            RunErrorItem error => $"error:{error.Kind}:{error.Retryable}:{error.RetryAfter}",
            _ => item.GetType().Name,
        };

        // What the turn itself wrote, less the ids that differ between any two threads.
        List<string> Payloads(ThreadId thread) => Fixture.Column(
            $"SELECT kind || payload_json FROM event WHERE thread_id = '{thread.Value}' AND kind NOT IN ('snapshot', 'step_started', 'workspace') ORDER BY seq");
    }

    [Fact]
    public async Task A_before_turn_failure_lets_the_turn_start()
    {
        await _world.StartAsync();
        ThreadId thread = await _world.RunAsync(SnapshotWorld.Worktree);
        await _world.AttemptsAsync(thread, 2);
        await using ThreadView view = Fixture.Observe(thread);

        // The view must have its snapshot before the failure: one that begins later is told of the failure in that snapshot, and then
        // sees only the recovery as a change (issue #30).
        await view.WaitForAsync(seen => seen.Header is not null);
        _world.Git.FailNextCapture(SnapshotCodes.GitFailed);
        Fixture.Provider.Enqueue(_world.Editing(folder => SnapshotWorld.Write(folder, "notes.txt", "one\n")));

        await _world.SendAsync(thread, turn: 2);
        List<SnapshotPayload> attempts = await _world.AttemptsAsync(thread, 4);

        Fixture.Provider.Requests.Count.ShouldBe(2);
        attempts[2].ShouldBe(new SnapshotPayload(SnapshotKinds.BeforeTurn, SnapshotOutcomes.Failed, Code: SnapshotCodes.GitFailed));

        // Section 5: the snapshot that follows a failed attempt is marked as covering a gap.
        attempts[3].ShouldBe(new SnapshotPayload(SnapshotKinds.AfterTurn, SnapshotOutcomes.Written, 2, attempts[3].Commit, Changed: true, Gap: true));
        (await Fixture.Store.ReadSnapshotsAsync(thread.Value, Token)).Select(row => row.Gap).ShouldBe([false, false, true]);
        await view.WaitForAsync(seen => seen.Batches.SelectMany(batch => batch.Deltas).OfType<ChangesRecordingChanged>().Count() == 2);
        view.Batches.SelectMany(batch => batch.Deltas).OfType<ChangesRecordingChanged>().Select(changed => changed.NotRecorded).ShouldBe([true, false]);
    }

    [Fact]
    public async Task A_snapshot_that_times_out_is_killed_and_recorded()
    {
        Fixture.Changes = new ChangesOptions { BeforeTurnBudget = TimeSpan.FromMilliseconds(50) };
        await _world.StartAsync();
        ThreadId thread = await _world.RunAsync(SnapshotWorld.Worktree);
        await _world.AttemptsAsync(thread, 2);
        // A capture that never answers: only the budget's own timer, the thing under test, ends it.
        _world.Git.CaptureWaitsFor = new TaskCompletionSource().Task;
        Fixture.Provider.Enqueue(_world.Editing(_ => { }));

        await _world.SendAsync(thread, turn: 2);
        List<SnapshotPayload> attempts = await _world.AttemptsAsync(thread, 4);

        attempts[2].ShouldBe(new SnapshotPayload(SnapshotKinds.BeforeTurn, SnapshotOutcomes.Failed, Code: SnapshotCodes.TimedOut));
        attempts[3].Outcome.ShouldBe(SnapshotOutcomes.Written);
        _world.Git.CapturesCancelled.ShouldBe(1);
    }

    [Fact]
    public async Task A_failure_that_is_not_gits_is_recorded_as_a_failed_store()
    {
        await _world.StartAsync();
        _world.Git.FailNextCapture(SnapshotCodes.GitFailed);
        ThreadId thread = await _world.RunAsync(SnapshotWorld.Checkout);
        await _world.AttemptsAsync(thread, 2);

        // Where the store's folder should be there is a file: the fake's own Directory.CreateDirectory throws IOException.
        Directory.Delete(_world.StoreFolder(thread), recursive: true);
        await File.WriteAllTextAsync(_world.StoreFolder(thread), "in the way", Token);
        await _world.SendAsync(thread, turn: 2);
        List<SnapshotPayload> attempts = await _world.AttemptsAsync(thread, 4);

        attempts.Skip(2).ShouldBe(
        [
            new SnapshotPayload(SnapshotKinds.BeforeTurn, SnapshotOutcomes.Failed, Code: SnapshotCodes.StoreFailed),
            new SnapshotPayload(SnapshotKinds.AfterTurn, SnapshotOutcomes.Failed, Code: SnapshotCodes.StoreFailed),
        ]);
        File.Delete(_world.StoreFolder(thread));
    }

    [Fact]
    public async Task A_turn_whose_changes_were_not_recorded_ends_with_a_row_that_says_so()
    {
        // DQ-75: a divider at the end of the turn, live and when the thread is opened again.
        await _world.StartAsync();
        ThreadId thread = await _world.RunAsync(SnapshotWorld.Worktree);
        await _world.AttemptsAsync(thread, 2);
        await using ThreadView view = Fixture.Observe(thread);
        await view.WaitForStateAsync(ThreadState.Done);
        _world.Git.FailNextCapture(SnapshotCodes.GitFailed, times: 8);
        Fixture.Provider.Enqueue(_world.Editing(folder => SnapshotWorld.Write(folder, "notes.txt", "one\n")));

        await _world.SendAsync(thread, turn: 2);
        List<SnapshotPayload> attempts = await _world.AttemptsAsync(thread, 4);
        await view.WaitForAsync(seen => seen.Items.OfType<ChangesNotRecordedItem>().Any());

        attempts[3].ShouldBe(new SnapshotPayload(SnapshotKinds.AfterTurn, SnapshotOutcomes.Failed, Code: SnapshotCodes.GitFailed));
        ChangesNotRecordedItem live = view.Items.OfType<ChangesNotRecordedItem>().ShouldHaveSingleItem();
        view.Items[^1].ShouldBe(live);
        await using ThreadView later = Fixture.Observe(thread);
        await later.WaitForStateAsync(ThreadState.Done);
        // Read back, the time is the store's, to the millisecond.
        ChangesNotRecordedItem stored = later.Items.OfType<ChangesNotRecordedItem>().ShouldHaveSingleItem();
        stored.Seq.ShouldBe(live.Seq);
        (stored.At - live.At).Duration().ShouldBeLessThan(TimeSpan.FromMilliseconds(1));
        later.Items[^1].ShouldBe(stored);
    }

    [Fact]
    public async Task An_exception_nobody_expected_from_a_snapshot_still_leaves_the_turn_alone()
    {
        // AC-7 holds whatever the git tool throws: a defect there must not fail a turn that had nothing to do with it.
        await _world.StartAsync();
        _world.Git.ThrowFromNextCapture(new InvalidOperationException("canary-unexpected"));
        Fixture.Provider.Enqueue(_world.Editing(_ => _world.Git.ThrowFromNextCapture(new FormatException("canary-unexpected"))));

        ThreadId thread = await _world.RunAsync(SnapshotWorld.Worktree);
        List<SnapshotPayload> attempts = await _world.AttemptsAsync(thread, 2);

        attempts.ShouldBe(
        [
            new SnapshotPayload(SnapshotKinds.Baseline, SnapshotOutcomes.Failed, Code: SnapshotCodes.GitFailed),
            new SnapshotPayload(SnapshotKinds.LateBaseline, SnapshotOutcomes.Failed, Code: SnapshotCodes.GitFailed),
        ]);
        Fixture.Provider.Requests.ShouldHaveSingleItem();
        await _world.SendAsync(thread, turn: 2);
        (await _world.AttemptsAsync(thread, 4))[3].Outcome.ShouldBe(SnapshotOutcomes.Written);
    }

    [Fact]
    public async Task A_code_git_was_never_given_is_recorded_as_git_failed()
    {
        await _world.StartAsync();
        _world.Git.FailNextCapture("fatal: canary-git-words");

        ThreadId thread = await _world.RunAsync(SnapshotWorld.Worktree);

        (await _world.AttemptsAsync(thread, 2))[0].ShouldBe(new SnapshotPayload(SnapshotKinds.Baseline, SnapshotOutcomes.Failed, Code: SnapshotCodes.GitFailed));
    }

    [Fact]
    public async Task The_next_turn_waits_for_a_snapshot_of_the_turn_before_that_is_running_and_holds_the_gate()
    {
        // This test holds the capture, so the snapshot of the first turn's end holds the thread's gate: the next turn
        // waits on the gate alone, and the test stays green without SnapshotTail (review R3; stream B's B-2). The tail
        // covers the moment before that snapshot has the gate, which
        // SnapshotWriteFailureTests.A_send_before_the_turns_end_is_committed_still_waits_for_its_snapshot guards.
        await _world.StartAsync();
        TaskCompletionSource hold = new(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            Fixture.Provider.Enqueue(_world.Editing(_ => _world.Git.CaptureWaitsFor = hold.Task));
            ThreadId thread = await _world.RunAsync(SnapshotWorld.Worktree);
            await _world.Git.CalledAsync("capture", 2).WaitAsync(Patience, Token);
            await using ThreadView view = Fixture.Observe(thread);

            // A Send during the snapshot is accepted at once and the thread shows Working (section 6.3).
            (await _world.Threads.SendAsync(thread, "More", Token)).ShouldBe(SendBlock.None);
            await view.WaitForTurnAsync(2, ThreadState.Working);
            int requestsWhileHeld = Fixture.Provider.Requests.Count;
            int eventsWhileHeld = _world.SnapshotEvents(thread).Count;

            hold.SetResult();
            await view.WaitForTurnAsync(2, ThreadState.Done);
            IReadOnlyList<SnapshotRecord> rows = await _world.RowsAsync(thread, attempts: 3);

            requestsWhileHeld.ShouldBe(1);
            eventsWhileHeld.ShouldBe(1);
            Fixture.Provider.Requests.Count.ShouldBe(2);
            rows.Select(row => row.Kind).ShouldBe([SnapshotKinds.Baseline, SnapshotKinds.AfterTurn, SnapshotKinds.AfterTurn]);
            string[] steps = [.. Fixture.Column($"SELECT step_execution_id FROM event WHERE kind = 'step_started' AND thread_id = '{thread.Value}' ORDER BY seq")];
            rows.Select(row => row.StepExecutionId).ShouldBe([steps[0], steps[0], steps[1]]);
        }
        finally
        {
            hold.TrySetResult();
        }
    }

    [Fact]
    public async Task Pausing_during_a_before_turn_snapshot_stops_the_turn_and_writes_no_event_for_it()
    {
        await _world.StartAsync();
        _world.Git.CaptureWaitsFor = new TaskCompletionSource().Task;
        ThreadId thread = await _world.BeginAsync(SnapshotWorld.Worktree);
        await using ThreadView view = Fixture.Observe(thread);
        await _world.Git.CalledAsync("capture").WaitAsync(Patience, Token);

        await _world.Threads.PauseAsync(thread, Token);
        await view.WaitForStateAsync(ThreadState.Stopped);
        List<SnapshotPayload> attempts = await _world.AttemptsAsync(thread, 1);

        Fixture.Provider.Requests.ShouldBeEmpty();
        _world.Git.CapturesCancelled.ShouldBe(1);

        // The cancelled baseline left no event; the stopped turn's end is the thread's first snapshot, a late baseline (O-14).
        attempts[0].ShouldBe(new SnapshotPayload(SnapshotKinds.LateBaseline, SnapshotOutcomes.Written, 0, attempts[0].Commit));
    }

    [Fact]
    public async Task A_before_turn_snapshot_is_written_only_when_the_folder_moved()
    {
        await _world.StartAsync();
        ThreadId thread = await _world.RunAsync(SnapshotWorld.Checkout);
        await _world.SendAsync(thread, turn: 2);
        await _world.AttemptsAsync(thread, 3);
        int captures = _world.Git.Calls.Count(call => call == "capture");
        captures.ShouldBe(4);

        // The user edits between the thread's turns.
        SnapshotWorld.Write(_world.Folder, "by-hand.txt", "the user's\n");
        await _world.SendAsync(thread, turn: 3);
        List<SnapshotPayload> attempts = await _world.AttemptsAsync(thread, 5);

        attempts.Select(attempt => (attempt.Kind, attempt.N, attempt.Changed)).ShouldBe(
        [
            (SnapshotKinds.Baseline, 0, null), (SnapshotKinds.AfterTurn, 1, false), (SnapshotKinds.AfterTurn, 2, false),
            (SnapshotKinds.BeforeTurn, 3, true), (SnapshotKinds.AfterTurn, 4, false),
        ]);
    }

    [Fact]
    public async Task A_thread_whose_baseline_failed_gets_a_late_baseline()
    {
        await _world.StartAsync();
        _world.Git.FailNextCapture(SnapshotCodes.RepositoryUnreachable);

        ThreadId thread = await _world.RunAsync(SnapshotWorld.Worktree);
        List<SnapshotPayload> attempts = await _world.AttemptsAsync(thread, 2);

        attempts.ShouldBe(
        [
            new SnapshotPayload(SnapshotKinds.Baseline, SnapshotOutcomes.Failed, Code: SnapshotCodes.RepositoryUnreachable),
            new SnapshotPayload(SnapshotKinds.LateBaseline, SnapshotOutcomes.Written, 0, attempts[1].Commit),
        ]);
        await SaysChangesAreRecordedAsync(thread);
    }

    [Fact]
    public async Task A_thread_made_before_snapshots_existed_gets_a_late_baseline_at_start()
    {
        await _world.StartAsync();
        ThreadId thread = await _world.RunAsync(SnapshotWorld.Checkout);
        await _world.AttemptsAsync(thread, 2);
        await Fixture.Engine.StopAsync(Token);
        Fixture.Execute("DELETE FROM git_snapshot");
        Fixture.Execute("DELETE FROM event WHERE kind = 'snapshot'");
        Directory.Delete(_world.StoreFolder(thread), recursive: true);

        await Fixture.StartAsync();
        IReadOnlyList<SnapshotRecord> rows = await _world.RowsAsync(thread, attempts: 1);

        rows.Select(row => (row.N, row.Kind, row.Gap)).ShouldBe([(0, SnapshotKinds.LateBaseline, false)]);
        ChangesSnapshot list = await _world.ListAsync(thread, ChangesScope.WholeThread);
        (list.Empty, list.Notes.RecordedFrom).ShouldBe((ChangesEmpty.NoRoundYet, rows[0].CreatedAt));
    }

    [Fact]
    public async Task A_failed_last_snapshot_is_still_said_after_a_restart_and_the_next_one_is_marked_as_a_gap()
    {
        await _world.StartAsync();
        Fixture.Provider.Enqueue(_world.Editing(_ => _world.Git.FailNextCapture(SnapshotCodes.GitFailed)));
        ThreadId thread = await _world.RunAsync(SnapshotWorld.Worktree);
        await _world.AttemptsAsync(thread, 2);

        await Fixture.RestartAsync();

        (await ThreadSnapshotAsync(thread)).ChangesNotRecorded.ShouldBeTrue();
        (await _world.ListAsync(thread, ChangesScope.ThisRound)).Recording.ShouldBe(RecordingState.Failed);
        Fixture.Provider.Enqueue(_world.Editing(folder => SnapshotWorld.Write(folder, "notes.txt", "one\n")));
        await _world.SendAsync(thread, turn: 2);
        List<SnapshotPayload> attempts = await _world.AttemptsAsync(thread, 3);
        attempts[2].ShouldBe(new SnapshotPayload(SnapshotKinds.AfterTurn, SnapshotOutcomes.Written, 1, attempts[2].Commit, Changed: true, Gap: true));
        await SaysChangesAreRecordedAsync(thread);
    }

    [Fact]
    public async Task A_capture_that_met_a_changing_tree_is_tried_once_more()
    {
        Fixture.Changes = new ChangesOptions { TreeChangingRetryDelay = TimeSpan.FromMilliseconds(1) };
        await _world.StartAsync();
        _world.Git.FailNextCapture(SnapshotCodes.TreeChanging);

        ThreadId thread = await _world.RunAsync(SnapshotWorld.Worktree);
        List<SnapshotPayload> attempts = await _world.AttemptsAsync(thread, 2);

        attempts.Select(attempt => (attempt.Kind, attempt.Outcome)).ShouldBe([(SnapshotKinds.Baseline, SnapshotOutcomes.Written), (SnapshotKinds.AfterTurn, SnapshotOutcomes.Written)]);
        _world.Git.Calls.Count(call => call == "capture").ShouldBe(3);
    }

    [Fact]
    public async Task A_tree_still_changing_at_the_retry_fails_the_snapshot()
    {
        Fixture.Changes = new ChangesOptions { TreeChangingRetryDelay = TimeSpan.FromMilliseconds(1) };
        await _world.StartAsync();
        _world.Git.FailNextCapture(SnapshotCodes.TreeChanging, times: 2);

        ThreadId thread = await _world.RunAsync(SnapshotWorld.Worktree);
        List<SnapshotPayload> attempts = await _world.AttemptsAsync(thread, 2);

        attempts[0].ShouldBe(new SnapshotPayload(SnapshotKinds.Baseline, SnapshotOutcomes.Failed, Code: SnapshotCodes.TreeChanging));
        _world.Git.Calls.Count(call => call == "capture").ShouldBe(3);
    }

    [Fact]
    public async Task A_store_that_vanished_is_made_again_and_its_snapshot_marked_as_a_gap()
    {
        await _world.StartAsync();
        ThreadId thread = await _world.RunAsync(SnapshotWorld.Worktree);
        await _world.AttemptsAsync(thread, 2);
        Directory.Delete(_world.StoreFolder(thread), recursive: true);
        Fixture.Provider.Enqueue(_world.Editing(folder => SnapshotWorld.Write(folder, "notes.txt", "one\n")));

        await _world.SendAsync(thread, turn: 2);
        IReadOnlyList<SnapshotRecord> rows = await _world.RowsAsync(thread, attempts: 4);

        // The folder did not move, but the store is new: the marker is written, with no parent to depend on.
        rows.Select(row => (row.N, row.Kind, row.Gap)).ShouldBe(
        [
            (0, SnapshotKinds.Baseline, false), (1, SnapshotKinds.AfterTurn, false), (2, SnapshotKinds.BeforeTurn, true), (3, SnapshotKinds.AfterTurn, false),
        ]);
        _world.Git.SnapshotRefs(_world.Place(thread)).Keys.Order().ShouldBe([2, 3]);

        // The rows before it name commits that are gone: what needs them says so, and the round after it is whole.
        (await _world.ListAsync(thread, ChangesScope.WholeThread)).Empty.ShouldBe(ChangesEmpty.Unreadable);
        (await _world.ListAsync(thread, ChangesScope.ThisRound)).Files.Select(file => (file.Kind, file.Path)).ShouldBe([(ChangeKind.Added, "notes.txt")]);
    }

    [Fact]
    public async Task A_snapshot_running_at_quit_is_given_a_moment_then_killed_and_caught_up_at_the_next_start()
    {
        // The grace a quit gives a running snapshot is the thing under test (feature 0014): the capture is held for ever, so
        // no length of it lets the snapshot finish, and a short one only keeps the test quick.
        Fixture.Changes = new ChangesOptions { QuitGrace = TimeSpan.FromMilliseconds(50) };
        await _world.StartAsync();
        Fixture.Provider.Enqueue(_world.Editing(folder =>
        {
            SnapshotWorld.Write(folder, "notes.txt", "one\n");
            _world.Git.CaptureWaitsFor = new TaskCompletionSource().Task;
        }));
        ThreadId thread = await _world.RunAsync(SnapshotWorld.Worktree);
        await _world.Git.CalledAsync("capture", 2).WaitAsync(Patience, Token);

        await Fixture.Engine.StopAsync(Token);

        _world.Git.CapturesCancelled.ShouldBe(1);
        _world.SnapshotEvents(thread).Count.ShouldBe(1);
        await Fixture.StartAsync();
        IReadOnlyList<SnapshotRecord> rows = await _world.RowsAsync(thread, attempts: 2);
        rows.Select(row => row.Kind).ShouldBe([SnapshotKinds.Baseline, SnapshotKinds.AfterTurn]);
        rows[1].TreeId.ShouldNotBe(rows[0].TreeId);
    }

    [Fact]
    public async Task A_scratchpad_thread_and_a_folder_that_is_not_a_repository_take_no_snapshot()
    {
        await _world.StartAsync(repository: false);

        ThreadId scratchpad = await Fixture.RunThreadAsync();
        ThreadId plain = await _world.RunAsync(SnapshotWorld.Checkout);
        await _world.SendAsync(plain, turn: 2);
        await Fixture.RestartAsync();

        // AC-9: nothing was asked of git for either, before a turn, after one or at start.
        _world.Git.Calls.ShouldNotContain("capture");
        _world.Git.Calls.ShouldNotContain("snapshot");
        Fixture.Column("SELECT count(*) FROM event WHERE kind = 'snapshot'").ShouldBe(["0"]);
        Fixture.Column("SELECT count(*) FROM git_snapshot").ShouldBe(["0"]);
        Directory.Exists(Fixture.Paths.SnapshotRoot).ShouldBeFalse();
        (await _world.ListAsync(scratchpad, ChangesScope.ThisRound)).Empty.ShouldBe(ChangesEmpty.Scratchpad);
        (await _world.ListAsync(plain, ChangesScope.WholeThread)).Empty.ShouldBe(ChangesEmpty.NotARepository);
    }

    [Fact]
    public async Task What_a_capture_left_out_is_recorded_as_counts()
    {
        await _world.StartAsync();
        _world.Git.Skips = new SnapshotSkips(TooLarge: 2, Nested: 1, Other: 0);

        ThreadId thread = await _world.RunAsync(SnapshotWorld.Worktree);
        List<SnapshotPayload> attempts = await _world.AttemptsAsync(thread, 2);

        attempts[0].ShouldBe(new SnapshotPayload(SnapshotKinds.Baseline, SnapshotOutcomes.Written, 0, attempts[0].Commit, SkippedLarge: 2, SkippedNested: 1, Hooks: HooksFacts.Outside));
        (await Fixture.Store.ReadSnapshotsAsync(thread.Value, Token))[1].Skips.ShouldBe(new SnapshotSkips(2, 1, 0));
    }

    [Fact]
    public async Task Nothing_of_a_snapshot_or_a_diff_but_counts_codes_and_kinds_reaches_a_log()
    {
        // Section 12 (AC-7): a file's name, a line of it, what git said, a commit, the branch and the folder are never logged.
        const string NameCanary = "canary-file-name-9c1e";
        const string LineCanary = "canary-line-of-a-file-4b7d";
        const string GitCanary = "canary-git-stderr-2f6a";
        await _world.StartAsync();
        Fixture.Provider.Enqueue(_world.Editing(folder =>
        {
            SnapshotWorld.Write(folder, NameCanary + ".txt", LineCanary + "\n");
            _world.Git.FailNextCapture(SnapshotCodes.GitFailed, inner: new InvalidOperationException("fatal: " + GitCanary));
        }));
        ThreadId thread = await _world.RunAsync(SnapshotWorld.Worktree, "Tidy the notes");
        await _world.AttemptsAsync(thread, 2);
        await _world.SendAsync(thread, turn: 2);
        IReadOnlyList<SnapshotRecord> rows = await _world.RowsAsync(thread, attempts: 4);
        ChangesSnapshot list = await _world.ListAsync(thread, ChangesScope.WholeThread);
        ChangedFile file = list.Files.ShouldHaveSingleItem();
        file.Path.ShouldBe(NameCanary + ".txt");
        List<FileDiffBatch> diff = await _world.OpenAsync(thread, ChangesScope.WholeThread, file.Id);
        diff.SelectMany(batch => batch.Deltas).OfType<DiffLinesAppended>().SelectMany(lines => lines.Lines).ShouldContain(line => line.Text == LineCanary);
        string branch = Fixture.Column("SELECT branch FROM thread_workspace").ShouldHaveSingleItem();
        string folder = _world.WorkingDirectory(thread);

        await Fixture.CloseAsync();

        string log = string.Concat(Directory.GetFiles(Fixture.LogDirectory).Select(File.ReadAllText));
        foreach (int id in new[] { 1068, 1069, 1072, 1073 })
        {
            log.ShouldContain($"\"Id\":{id}");
        }

        string[] secrets = [NameCanary, LineCanary, GitCanary, branch, folder, Fixture.Paths.SnapshotRoot, .. rows.Select(row => row.CommitId), .. rows.Select(row => row.TreeId)];
        foreach (string secret in secrets)
        {
            EngineFixture.FilesContaining(Fixture.LogDirectory, secret).ShouldBeEmpty(secret);
        }
    }

    /// <summary>A snapshot's event is written before the thread says its changes are recorded again: this waits for that to be said (as issue #89).</summary>
    private async Task SaysChangesAreRecordedAsync(ThreadId thread)
    {
        using CancellationTokenSource stop = CancellationTokenSource.CreateLinkedTokenSource(Token);
        stop.CancelAfter(Patience);
        await foreach (ThreadDeltaBatch batch in _world.Threads.ObserveAsync(thread, 50, stop.Token))
        {
            if (batch.Deltas.Any(delta => delta is ThreadReset { Snapshot.ChangesNotRecorded: false } or ChangesRecordingChanged { NotRecorded: false }))
            {
                return;
            }
        }

        throw new InvalidOperationException("The thread ended before it said so.");
    }

    private async Task<ThreadSnapshot> ThreadSnapshotAsync(ThreadId thread)
    {
        ThreadDeltaBatch first = await TurnTests.FirstAsync(_world.Threads.ObserveAsync(thread, 50, Token));
        return first.Deltas.OfType<ThreadReset>().ShouldHaveSingleItem().Snapshot;
    }
}
