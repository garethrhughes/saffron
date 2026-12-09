using Saffron.Contracts.Hosting;
using Saffron.Contracts.Threads;
using Saffron.Contracts.Workspace;
using Saffron.Core.Diagnostics;
using Saffron.Core.Permissions;
using Saffron.Core.Providers;
using Saffron.Core.Storage;
using Saffron.Engine.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Engine.Tests;

/// <summary>Deleting a thread removes every one of the six things feature brief 0001, section 3.5 lists (AC-15).</summary>
public sealed class DeletionTests : IAsyncDisposable
{
    private const string Canary = "canary-phrase-quokka-flume-4417";

    private readonly EngineFixture _fixture = new();

    public ValueTask DisposeAsync() => _fixture.DisposeAsync();

    [Fact]
    public async Task Delete_removes_everything_the_thread_owned()
    {
        await _fixture.StartAsync();
        ThreadId kept = await _fixture.RunThreadAsync("A thread that stays");
        TurnGate hold = new();
        _fixture.Provider.Enqueue(new FakeTurn().Session().Emit(new MessageStarted()).Emit(new TextDelta("An answer about the " + Canary))
            .Emit(ToolEventTests.Write("c1", "notes.txt", Canary + new string('z', Saffron.Core.Storage.BlobStore.InlineLimitBytes))).Emit(ToolEventTests.Done("c1"))
            .Host(async (host, token) => await host.NoteProcessAsync(new ProcessMark(new RunId("ignored"), 4343, 4343, 88, "boot-0001"), token))
            .Wait(hold));
        ThreadId doomed = await _fixture.StartThreadAsync("A question with the " + Canary);
        await using ThreadView view = _fixture.Observe(doomed);
        await hold.Reached;
        File.WriteAllText(Path.Combine(_fixture.Paths.ScratchDirectory(doomed.Value), "left-by-a-tool.txt"), Canary);
        string scratch = _fixture.Paths.ScratchDirectory(doomed.Value);
        string state = _fixture.Paths.ProviderStateDirectory("fake", doomed.Value);
        string blobs = _fixture.Paths.BlobDirectory(doomed.Value);
        await view.WaitForAsync(seen => seen.ToolCalls.Count == 1);
        Directory.GetFiles(blobs).ShouldHaveSingleItem();

        // Feature 0003 (review fixes F2): a thread rule whose words name the canary, and the running CLI's process mark.
        await _fixture.Store.WriteAsync(
            new WriteCommand([new AddPermissionRule(new PermissionRuleRecord(doomed.Value, CommandRule.Exact("rule-doomed", "Bash", "echo " + Canary), DateTimeOffset.UnixEpoch, 1))], Flush: true),
            TestContext.Current.CancellationToken);
        _fixture.Column($"SELECT count(*) FROM permission_rule WHERE thread_id = '{doomed.Value}'").ShouldBe(["1"]);
        _fixture.Column($"SELECT count(*) FROM live_process WHERE thread_id = '{doomed.Value}'").ShouldBe(["1"]);

        // Feature 0005 (section 11.1, AC-8): a snapshot row, and the folder that is the thread's store and private index.
        string snapshots = _fixture.Paths.SnapshotDirectory(doomed.Value);
        Directory.CreateDirectory(Path.Combine(snapshots, "store.git", "objects"));
        File.WriteAllText(Path.Combine(snapshots, "index"), Canary);
        SnapshotRecord row = new(
            doomed.Value, 0, Saffron.Core.Git.SnapshotKinds.Baseline, new string('a', 40), new string('b', 40), null, null, 0, Gap: false, Saffron.Core.Git.SnapshotSkips.None,
            DateTimeOffset.UnixEpoch);
        await _fixture.Store.WriteAsync(new WriteCommand([new InsertSnapshot(row)], Flush: true), TestContext.Current.CancellationToken);
        _fixture.Column($"SELECT count(*) FROM git_snapshot WHERE thread_id = '{doomed.Value}'").ShouldBe(["1"]);
        string session = _fixture.Provider.Requests[^1].Session.ShouldBeOfType<NewSession>().Id.ToString();
        Directory.Exists(scratch).ShouldBeTrue();
        File.Exists(Path.Combine(state, FakeProvider.TranscriptFileName)).ShouldBeTrue();
        Directory.EnumerateDirectories(_fixture.Provider.TempRoot!).Count(folder => folder.Contains(doomed.Value, StringComparison.Ordinal)).ShouldBe(1);

        await _fixture.Engine.Threads.DeleteAsync(doomed, TestContext.Current.CancellationToken);

        // 1. The running turn.
        _fixture.Provider.RunningTurns.ShouldBe(0);

        // 2. The thread, its events and its in-flight row.
        _fixture.Column("SELECT id FROM thread").ShouldBe([kept.Value]);
        _fixture.Column($"SELECT count(*) FROM event WHERE thread_id = '{doomed.Value}'").ShouldBe(["0"]);
        _fixture.Column("SELECT count(*) FROM message_in_flight").ShouldBe(["0"]);

        // 2b. Its permission rules and its process marks (feature 0003, section 5.3).
        _fixture.Column("SELECT count(*) FROM permission_rule").ShouldBe(["0"]);
        _fixture.Column("SELECT count(*) FROM live_process").ShouldBe(["0"]);

        // 3. The selection that named it.
        _fixture.Column("SELECT count(*) FROM setting WHERE key = 'workspace.selection'").ShouldBe(["0"]);
        (await WorkspaceTests.SnapshotAsync(_fixture)).Selection.ShouldBe(new NewThreadSelected(new ScratchpadSource()));

        // 4. Its working directory, with every file the agent wrote there.
        Directory.Exists(scratch).ShouldBeFalse();

        // 4b. Its blobs (feature 0002, section 4.6).
        Directory.Exists(blobs).ShouldBeFalse();

        // 4c. Its snapshots: the rows by cascade, the folder whole (feature 0005, section 11.1).
        _fixture.Column("SELECT count(*) FROM git_snapshot").ShouldBe(["0"]);
        Directory.Exists(snapshots).ShouldBeFalse();

        // 5 and 6. What the provider's runtime wrote, in its state folder and under its temp root.
        _fixture.Provider.Deleted.ShouldHaveSingleItem().ShouldBe(new SessionDataRef(session, scratch, state, doomed.Value));
        Directory.Exists(state).ShouldBeFalse();
        Directory.EnumerateDirectories(_fixture.Provider.TempRoot!).Where(folder => folder.Contains(doomed.Value, StringComparison.Ordinal)).ShouldBeEmpty();

        // Its observers are told, with their next batch.
        await view.WaitForAsync(seen => seen.Removed);

        // Nothing of it is left anywhere but the log, which may hold the thread id and never the text.
        await _fixture.CloseAsync();
        EngineFixture.FilesContaining(_fixture.Root, Canary).ShouldBeEmpty();
        EngineFixture.FilesContaining(_fixture.Root, session).ShouldBeEmpty();
        EngineFixture.FilesContaining(_fixture.Root, doomed.Value).ShouldAllBe(file => file.StartsWith(Path.Combine("data", "logs"), StringComparison.Ordinal));

        // The other thread is untouched.
        Directory.Exists(_fixture.Paths.ScratchDirectory(kept.Value)).ShouldBeTrue();
        Directory.Exists(_fixture.Paths.ProviderStateDirectory("fake", kept.Value)).ShouldBeTrue();
    }

    [Fact]
    public async Task Delete_removes_what_a_workflow_threads_run_step_stored()
    {
        // Feature 0016, section 6: a run step's output (its step_finished, its command's result) and the thread's copy of the
        // workflow go with the thread. The output is made by the command, so the workflow file on disk does not hold it.
        const string Output = "runout-quokka-7781";
        _fixture.HomeDirectory = Path.Combine(_fixture.Root, "home");
        string home = Path.Combine(_fixture.HomeDirectory, AppIdentity.GlobalFolderName);
        WorkflowFiles.Agent(home, "developer", "  summary: { type: text }\n");
        WorkflowFiles.Write(Path.Combine(home, "workflows", "flow.yml"), """
            name: Checked
            steps:
              - agent: developer
              - id: tests
                run: "printf 'runout%s\\n' -quokka-7781"
            """);
        await _fixture.StartAsync();
        _fixture.Provider.Enqueue(FakeTurn.Returning("""{"summary":"Made it."}"""));
        StartThreadResult started = await _fixture.Engine.Threads.StartAsync(
            new ScratchpadSource(), "Make the tests pass", new Placement(WorkspaceKind.Scratchpad, null), "workflow:flow", TestContext.Current.CancellationToken);
        ThreadId doomed = started.ShouldBeOfType<ThreadStarted>().Id;
        await using (ThreadView view = _fixture.Observe(doomed))
        {
            await view.WaitForAsync(seen => seen.Approval is not null);
            (await _fixture.Engine.Threads.AnswerAsync(doomed, view.Approval!.RequestSeq, ApprovalAnswer.AllowOnce, note: null, TestContext.Current.CancellationToken))
                .ShouldBe(AnswerResult.Accepted);
            await view.WaitForStateAsync(ThreadState.Done);
        }

        _fixture.Column("SELECT json_extract(payload_json, '$.output.output') FROM event WHERE kind = 'step_finished' AND json_extract(payload_json, '$.step') = 'tests'")
            .ShouldBe([Output + "\n"]);
        _fixture.Column($"SELECT count(*) FROM thread_definition WHERE thread_id = '{doomed.Value}'").ShouldNotBe(["0"]);

        await _fixture.Engine.Threads.DeleteAsync(doomed, TestContext.Current.CancellationToken);

        _fixture.Column($"SELECT count(*) FROM event WHERE thread_id = '{doomed.Value}'").ShouldBe(["0"]);
        _fixture.Column($"SELECT count(*) FROM thread_definition WHERE thread_id = '{doomed.Value}'").ShouldBe(["0"]);
        await _fixture.CloseAsync();
        EngineFixture.FilesContaining(_fixture.Root, Output).ShouldBeEmpty();
    }

    [Fact]
    public async Task The_side_panel_and_every_observer_are_told_and_the_streams_end()
    {
        await _fixture.StartAsync();
        ThreadId thread = await _fixture.RunThreadAsync();
        await using ThreadView view = _fixture.Observe(thread);
        await view.WaitForAsync(seen => seen.Header is not null);
        await using IAsyncEnumerator<EventLogBatch> log = _fixture.Engine.Threads.ObserveEventLogAsync(thread, 10, TestContext.Current.CancellationToken).GetAsyncEnumerator(TestContext.Current.CancellationToken);
        (await log.MoveNextAsync()).ShouldBeTrue();
        await using IAsyncEnumerator<WorkspaceDeltaBatch> workspace = _fixture.Engine.Workspace.ObserveAsync(TestContext.Current.CancellationToken).GetAsyncEnumerator(TestContext.Current.CancellationToken);
        (await workspace.MoveNextAsync()).ShouldBeTrue();

        await _fixture.Engine.Threads.DeleteAsync(thread, TestContext.Current.CancellationToken);

        await view.WaitForAsync(seen => seen.Completed);
        view.Removed.ShouldBeTrue();
        (await log.MoveNextAsync()).ShouldBeFalse();
        (await workspace.MoveNextAsync()).ShouldBeTrue();
        workspace.Current.Deltas.ShouldBe([new ThreadRowRemoved(thread), new SelectionChanged(new NewThreadSelected(new ScratchpadSource()))]);
    }

    [Fact]
    public async Task Deleting_a_thread_that_is_not_selected_leaves_the_selection_alone()
    {
        await _fixture.StartAsync();
        ThreadId first = await _fixture.RunThreadAsync("First");
        ThreadId second = await _fixture.RunThreadAsync("Second");

        await _fixture.Engine.Threads.DeleteAsync(first, TestContext.Current.CancellationToken);

        (await WorkspaceTests.SnapshotAsync(_fixture)).ShouldSatisfyAllConditions(
            snapshot => snapshot.Selection.ShouldBe(new ThreadSelected(second)),
            snapshot => snapshot.Scratchpad.Select(row => row.Id).ShouldBe([second]));
    }

    /// <summary>
    /// The runtime's files could not be removed (its process slow to die and holding one). The thread's rows are
    /// gone, so it is gone from the list; what is left on disk is recorded in the same transaction as the row
    /// delete, said in the log, and removed at the next start.
    /// </summary>
    [Fact]
    public async Task Files_that_could_not_be_removed_are_recorded_said_in_the_log_and_removed_at_the_next_start()
    {
        await _fixture.StartAsync();
        ThreadId thread = await _fixture.RunThreadAsync("A question with the " + Canary);
        string state = _fixture.Paths.ProviderStateDirectory("fake", thread.Value);
        _fixture.Provider.DeletionFailure = new IOException("a file is held: " + Canary);

        await _fixture.Engine.Threads.DeleteAsync(thread, TestContext.Current.CancellationToken);

        _fixture.Column("SELECT count(*) FROM thread").ShouldBe(["0"]);
        (await WorkspaceTests.SnapshotAsync(_fixture)).Scratchpad.ShouldBeEmpty();
        Directory.Exists(_fixture.Paths.ScratchDirectory(thread.Value)).ShouldBeFalse();
        Directory.Exists(state).ShouldBeTrue();
        _fixture.Column("SELECT key FROM setting WHERE key LIKE 'deletion.pending.%'").ShouldBe(["deletion.pending." + thread.Value]);

        _fixture.Provider.DeletionFailure = null;
        await _fixture.RestartAsync();

        Directory.Exists(state).ShouldBeFalse();
        Directory.EnumerateDirectories(_fixture.Provider.TempRoot!).ShouldBeEmpty();
        _fixture.Column("SELECT count(*) FROM setting WHERE key LIKE 'deletion.pending.%'").ShouldBe(["0"]);
        await _fixture.CloseAsync();
        string log = string.Concat(Directory.GetFiles(_fixture.LogDirectory).Select(File.ReadAllText));
        log.ShouldContain("could not be removed");
        log.ShouldContain(thread.Value);
        log.ShouldContain("IOException");
        log.ShouldNotContain(Canary);
        EngineFixture.FilesContaining(_fixture.Root, Canary).ShouldBeEmpty();
    }

    /// <summary>Saffron is killed after the rows are deleted and before the runtime's files are: the next start finishes the job.</summary>
    [Fact]
    public async Task A_delete_cut_short_by_a_kill_is_finished_at_the_next_start()
    {
        await _fixture.StartAsync();
        ThreadId thread = await _fixture.RunThreadAsync("A question with the " + Canary);
        string state = _fixture.Paths.ProviderStateDirectory("fake", thread.Value);
        TurnGate midDelete = new();
        _fixture.Provider.DeletionGate = midDelete;
        Task deleting = _fixture.Engine.Threads.DeleteAsync(thread, TestContext.Current.CancellationToken);
        await midDelete.Reached;

        _fixture.Column("SELECT count(*) FROM thread").ShouldBe(["0"]);
        Directory.Exists(state).ShouldBeTrue();
        deleting.IsCompleted.ShouldBeFalse();
        _fixture.Provider.DeletionGate = null;
        await _fixture.StartAfterAKillAsync();

        Directory.Exists(state).ShouldBeFalse();
        Directory.EnumerateDirectories(_fixture.Provider.TempRoot!).ShouldBeEmpty();
        _fixture.Column("SELECT count(*) FROM setting WHERE key LIKE 'deletion.pending.%'").ShouldBe(["0"]);
        (await WorkspaceTests.SnapshotAsync(_fixture)).Scratchpad.ShouldBeEmpty();
    }

    /// <summary>At start, a folder with no thread row is removed (a kill while a thread was being made, or files put back by a restore), and a live thread's folders are not touched.</summary>
    [Fact]
    public async Task The_start_up_sweep_removes_folders_with_no_thread_and_leaves_a_live_threads_alone()
    {
        const string Orphan = "0193a6f0c0de7000a0000000000000aa";
        const string OtherOrphan = "0193a6f0c0de7000a0000000000000bb";
        await _fixture.StartAsync();
        ThreadId live = await _fixture.RunThreadAsync("A thread that stays");
        string[] kept =
        [
            Path.Combine(_fixture.Paths.ProviderStateDirectory("fake", live.Value), FakeProvider.TranscriptFileName),
            Path.Combine(_fixture.Provider.TempRoot!, "-" + live.Value + "-tasks", "task.output"),
            Path.Combine(_fixture.Paths.ProviderDirectory("fake"), "probe", "settings.json"),
            Path.Combine(_fixture.Paths.BlobDirectory(live.Value), "0123abcd"),
        ];
        string[] orphaned =
        [
            Path.Combine(_fixture.Paths.ScratchDirectory(Orphan), "left.txt"),
            Path.Combine(_fixture.Paths.ProviderStateDirectory("fake", Orphan), FakeProvider.TranscriptFileName),
            Path.Combine(_fixture.Provider.TempRoot!, "-" + Orphan + "-tasks", "task.output"),
            Path.Combine(_fixture.Paths.ProviderStateDirectory("fake", OtherOrphan), FakeProvider.TranscriptFileName),
            Path.Combine(_fixture.Paths.ScratchRoot, "not-a-thread", "x"),
            Path.Combine(_fixture.Paths.BlobDirectory(Orphan), "0123abcd"),
            Path.Combine(_fixture.Paths.BlobRoot, "not-a-thread", "0123abcd"),
        ];
        foreach (string file in kept.Concat(orphaned))
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(file, Canary);
        }

        await _fixture.RestartAsync();

        orphaned.Where(File.Exists).ShouldBeEmpty();
        Directory.Exists(_fixture.Paths.ScratchDirectory(Orphan)).ShouldBeFalse();
        Directory.Exists(Path.Combine(_fixture.Paths.ScratchRoot, "not-a-thread")).ShouldBeFalse();
        Directory.Exists(_fixture.Paths.BlobDirectory(Orphan)).ShouldBeFalse();
        kept.Where(file => !File.Exists(file)).ShouldBeEmpty();
        Directory.Exists(_fixture.Paths.ScratchDirectory(live.Value)).ShouldBeTrue();
        (await WorkspaceTests.SnapshotAsync(_fixture)).Scratchpad.Select(row => row.Id).ShouldBe([live]);
        await _fixture.CloseAsync();
        string log = string.Concat(Directory.GetFiles(_fixture.LogDirectory).Select(File.ReadAllText));
        log.ShouldContain("Start-up sweep");
        log.ShouldNotContain(Orphan);
        log.ShouldNotContain(_fixture.Root);
    }

    /// <summary>
    /// The guard on the guard (RULES.md, testing): with the provider's deletion switched off, rows 5 and 6 of
    /// section 3.5 are skipped, and the checks the test above makes for them must fail.
    /// </summary>
    [Fact]
    public async Task The_checks_for_the_runtimes_files_fail_when_that_deletion_is_skipped()
    {
        await _fixture.StartAsync();
        _fixture.Provider.SkipsDeletion = true;
        ThreadId thread = await _fixture.RunThreadAsync("A question with the " + Canary);

        await _fixture.Engine.Threads.DeleteAsync(thread, TestContext.Current.CancellationToken);

        Directory.Exists(_fixture.Paths.ProviderStateDirectory("fake", thread.Value)).ShouldBeTrue();
        Directory.EnumerateDirectories(_fixture.Provider.TempRoot!).Where(folder => folder.Contains(thread.Value, StringComparison.Ordinal)).ShouldNotBeEmpty();
        EngineFixture.FilesContaining(Path.Combine(_fixture.Root, "data", "provider"), Canary).ShouldNotBeEmpty();
    }
}
