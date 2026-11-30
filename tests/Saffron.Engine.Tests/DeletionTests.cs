using Saffron.Contracts.Threads;
using Saffron.Contracts.Workspace;
using Saffron.Core.Providers;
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
        _fixture.Provider.Enqueue(new FakeTurn().Session().Emit(new MessageStarted()).Emit(new TextDelta("An answer about the " + Canary)).Wait(hold));
        ThreadId doomed = await _fixture.StartThreadAsync("A question with the " + Canary);
        await using ThreadView view = _fixture.Observe(doomed);
        await hold.Reached;
        File.WriteAllText(Path.Combine(_fixture.Paths.ScratchDirectory(doomed.Value), "left-by-a-tool.txt"), Canary);
        string scratch = _fixture.Paths.ScratchDirectory(doomed.Value);
        string state = _fixture.Paths.ProviderStateDirectory("fake", doomed.Value);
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

        // 3. The selection that named it.
        _fixture.Column("SELECT count(*) FROM setting WHERE key = 'workspace.selection'").ShouldBe(["0"]);
        (await WorkspaceTests.SnapshotAsync(_fixture)).Selection.ShouldBe(new NewThreadSelected(new ScratchpadSource()));

        // 4. Its working directory.
        Directory.Exists(scratch).ShouldBeFalse();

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
