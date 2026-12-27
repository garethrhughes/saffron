using Saffron.Contracts.Providers;
using Saffron.Contracts.Threads;
using Saffron.Contracts.Workspace;
using Saffron.Engine.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Engine.Tests;

/// <summary>The side panel, the selection and the new-thread form (feature brief 0001, AC-4).</summary>
public sealed class WorkspaceTests : IAsyncDisposable
{
    private readonly EngineFixture _fixture = new();

    public ValueTask DisposeAsync() => _fixture.DisposeAsync();

    [Fact]
    public async Task No_thread_row_until_the_first_message()
    {
        await _fixture.StartAsync();
        NewThreadState form = await TurnTests.FirstAsync(_fixture.Engine.Workspace.ObserveNewThreadAsync(new ScratchpadSource(), TestContext.Current.CancellationToken));
        await _fixture.Engine.Workspace.SaveDraftAsync(new ScratchpadSource(), "half a thought", TestContext.Current.CancellationToken);
        await _fixture.Engine.Workspace.SelectAsync(new NewThreadSelected(new ScratchpadSource()), TestContext.Current.CancellationToken);
        await _fixture.Store.FlushAsync(TestContext.Current.CancellationToken);

        form.Composer.CanSend.ShouldBeTrue();
        _fixture.Column("SELECT count(*) FROM thread").ShouldBe(["0"]);
        _fixture.Column("SELECT count(*) FROM event").ShouldBe(["0"]);
        Directory.EnumerateFileSystemEntries(_fixture.Paths.ScratchRoot).ShouldBeEmpty();

        await _fixture.RunThreadAsync("The first message");

        _fixture.Column("SELECT title FROM thread").ShouldBe(["The first message"]);
        Directory.EnumerateDirectories(_fixture.Paths.ScratchRoot).ShouldHaveSingleItem();
    }

    [Fact]
    public async Task Draft_is_kept_per_source()
    {
        await _fixture.StartAsync();
        IWorkspaceService workspace = _fixture.Engine.Workspace;
        await workspace.SaveDraftAsync(new ScratchpadSource(), "for the scratchpad", TestContext.Current.CancellationToken);
        await workspace.SaveDraftAsync(new ProjectSource("p1"), "for a project", TestContext.Current.CancellationToken);
        await workspace.SelectAsync(new NewThreadSelected(new ProjectSource("p1")), TestContext.Current.CancellationToken);

        await _fixture.RestartAsync();
        workspace = _fixture.Engine.Workspace;

        (await TurnTests.FirstAsync(workspace.ObserveNewThreadAsync(new ScratchpadSource(), TestContext.Current.CancellationToken))).DraftText.ShouldBe("for the scratchpad");
        NewThreadState project = await TurnTests.FirstAsync(workspace.ObserveNewThreadAsync(new ProjectSource("p1"), TestContext.Current.CancellationToken));
        project.DraftText.ShouldBe("for a project");

        await workspace.SaveDraftAsync(new ScratchpadSource(), "", TestContext.Current.CancellationToken);
        (await TurnTests.FirstAsync(workspace.ObserveNewThreadAsync(new ScratchpadSource(), TestContext.Current.CancellationToken))).DraftText.ShouldBe("");
    }

    [Fact]
    public async Task Starting_a_thread_uses_up_the_draft_and_selects_the_thread()
    {
        await _fixture.StartAsync();
        await _fixture.Engine.Workspace.SaveDraftAsync(new ScratchpadSource(), "The first message", TestContext.Current.CancellationToken);

        ThreadId thread = await _fixture.RunThreadAsync("The first message");

        (await TurnTests.FirstAsync(_fixture.Engine.Workspace.ObserveNewThreadAsync(new ScratchpadSource(), TestContext.Current.CancellationToken))).DraftText.ShouldBe("");
        (await SnapshotAsync(_fixture)).Selection.ShouldBe(new ThreadSelected(thread));
    }

    [Fact]
    public async Task The_first_launch_opens_a_new_scratchpad_thread_with_nothing_in_the_panel()
    {
        await _fixture.StartAsync();

        WorkspaceSnapshot snapshot = await SnapshotAsync(_fixture);

        snapshot.Scratchpad.ShouldBeEmpty();
        snapshot.Projects.ShouldBeEmpty();
        snapshot.NeedsYou.ShouldBeEmpty();
        snapshot.Selection.ShouldBe(new NewThreadSelected(new ScratchpadSource()));
        snapshot.Footer.ShouldBe(new ProviderFooter("Fake Provider", "Fake token", ProviderConnection.Connected));
    }

    /// <summary>
    /// The workspace's row follows the thread's own view, so a row of the thread before can still come: each wait looks at one thread's rows. The turns
    /// whose Working row is looked for are held open until it came.
    /// </summary>
    [Fact]
    public async Task A_row_change_is_an_upsert_with_the_rows_index_after_the_change()
    {
        await _fixture.StartAsync();
        ThreadId older = await _fixture.RunThreadAsync("Older");
        await using IAsyncEnumerator<WorkspaceDeltaBatch> deltas = _fixture.Engine.Workspace.ObserveAsync(TestContext.Current.CancellationToken).GetAsyncEnumerator(TestContext.Current.CancellationToken);
        (await deltas.MoveNextAsync()).ShouldBeTrue();
        deltas.Current.Deltas.ShouldHaveSingleItem().ShouldBeOfType<WorkspaceReset>().Snapshot.Scratchpad.ShouldHaveSingleItem().Id.ShouldBe(older);
        List<WorkspaceDelta> seen = [];

        TurnGate first = new();
        _fixture.Provider.Enqueue(new FakeTurn().Session().Wait(first).Emit(new Saffron.Core.Providers.TurnCompleted()));
        ThreadId newer = await _fixture.StartThreadAsync("Newer");
        (await RowAsync(newer, ThreadState.Working)).ShouldBe(new ThreadRowChanged(new ThreadRow(newer, "Newer", ThreadState.Working, ThreadStateReason.None), ProjectId: null, Index: 0));
        first.Release();
        (await RowAsync(newer, ThreadState.Done)).ShouldBe(new ThreadRowChanged(new ThreadRow(newer, "Newer", ThreadState.Done, ThreadStateReason.None), ProjectId: null, Index: 0));
        seen.OfType<ThreadRowChanged>().First(change => change.Row.Id == newer).Row.State.ShouldBe(ThreadState.Working);
        seen.OfType<SelectionChanged>().ShouldHaveSingleItem().Selection.ShouldBe(new ThreadSelected(newer));

        TurnGate second = new();
        _fixture.Provider.Enqueue(new FakeTurn().Session().Wait(second).Emit(new Saffron.Core.Providers.TurnCompleted()));
        await _fixture.Engine.Threads.SendAsync(older, "Again", TestContext.Current.CancellationToken);
        (await RowAsync(older, ThreadState.Working)).ShouldBe(new ThreadRowChanged(new ThreadRow(older, "Older", ThreadState.Working, ThreadStateReason.None), ProjectId: null, Index: 0));
        second.Release();

        async Task<ThreadRowChanged> RowAsync(ThreadId thread, ThreadState state)
        {
            while (true)
            {
                (await deltas.MoveNextAsync()).ShouldBeTrue();
                seen.AddRange(deltas.Current.Deltas);
                if (deltas.Current.Deltas.OfType<ThreadRowChanged>().LastOrDefault(change => change.Row.Id == thread && change.Row.State == state) is { } row)
                {
                    return row;
                }
            }
        }
    }

    [Fact]
    public async Task Scratchpad_threads_are_ordered_by_their_latest_activity_and_stay_so_after_a_restart()
    {
        await _fixture.StartAsync();
        ThreadId older = await _fixture.RunThreadAsync("Older");
        ThreadId newer = await _fixture.RunThreadAsync("Newer");
        (await SnapshotAsync(_fixture)).Scratchpad.Select(row => row.Id).ShouldBe([newer, older]);

        await _fixture.Engine.Threads.SendAsync(older, "Again", TestContext.Current.CancellationToken);
        await using (ThreadView view = _fixture.Observe(older))
        {
            await view.WaitForTurnAsync(2, ThreadState.Done);
        }

        (await SnapshotAsync(_fixture)).Scratchpad.Select(row => row.Id).ShouldBe([older, newer]);
        await _fixture.RestartAsync();
        (await SnapshotAsync(_fixture)).Scratchpad.Select(row => row.Id).ShouldBe([older, newer]);
    }

    [Fact]
    public async Task A_thread_that_does_not_exist_cannot_be_selected()
    {
        await _fixture.StartAsync();
        ThreadId first = await _fixture.RunThreadAsync("First");
        await _fixture.RunThreadAsync("Second");

        await _fixture.Engine.Workspace.SelectAsync(new ThreadSelected(first), TestContext.Current.CancellationToken);
        await _fixture.Engine.Workspace.SelectAsync(new ThreadSelected(new ThreadId("no-such-thread")), TestContext.Current.CancellationToken);

        (await SnapshotAsync(_fixture)).Selection.ShouldBe(new ThreadSelected(first));
    }

    [Fact]
    public async Task The_new_thread_form_says_how_many_other_threads_are_working()
    {
        await _fixture.StartAsync();
        TurnGate hold = new();
        _fixture.Provider.Enqueue(new FakeTurn().Session().Wait(hold).Emit(new Saffron.Core.Providers.TurnCompleted()));
        await using IAsyncEnumerator<NewThreadState> form = _fixture.Engine.Workspace.ObserveNewThreadAsync(new ScratchpadSource(), TestContext.Current.CancellationToken).GetAsyncEnumerator(TestContext.Current.CancellationToken);
        (await form.MoveNextAsync()).ShouldBeTrue();
        form.Current.OtherWorkingThreads.ShouldBe(0);
        form.Current.Location.ShouldBe(new ThreadLocation(ThreadLocationKind.Scratchpad, "Scratchpad"));
        // DQ-20: one model and one permission mode, not a choice yet; the permission mode is a code. The agent is a
        // choice from slice 3a (feature 0007, section 5).
        form.Current.Composer.Chips.ShouldBe([
            new ComposerChip("agent", "assistant", IsLiteral: false, HasMenu: true), new ComposerChip("model", "fake-default", IsLiteral: true, HasMenu: false),
            new ComposerChip("permissions", "ask-before-commands", IsLiteral: false, HasMenu: false)]);

        await _fixture.StartThreadAsync();
        (await form.MoveNextAsync()).ShouldBeTrue();
        form.Current.OtherWorkingThreads.ShouldBe(1);

        hold.Release();
        (await form.MoveNextAsync()).ShouldBeTrue();
        form.Current.OtherWorkingThreads.ShouldBe(0);
    }

    internal static async Task<WorkspaceSnapshot> SnapshotAsync(EngineFixture fixture)
    {
        WorkspaceDeltaBatch first = await TurnTests.FirstAsync(fixture.Engine.Workspace.ObserveAsync(CancellationToken.None));
        return ((WorkspaceReset)first.Deltas[0]).Snapshot;
    }
}
