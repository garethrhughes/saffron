using Saffron.Contracts.Changes;
using Saffron.Contracts.Hosting;
using Saffron.Contracts.Threads;
using Saffron.Core.Git;
using Saffron.Core.Providers;
using Saffron.Core.Storage;
using Saffron.Engine.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Engine.Tests;

/// <summary>
/// Issue #114: Changes, Whole thread says "Includes changes made outside this thread." of a workflow only when its folder changed while none of its own steps ran. The engine, a real
/// SQLite file, the fake provider and git in memory.
/// </summary>
public sealed class OutsideChangesTests : IAsyncDisposable
{
    private const string Built = """{"summary":"Made it."}""";

    private readonly SnapshotWorld _world = new();

    public OutsideChangesTests()
    {
        Fixture.HomeDirectory = Path.Combine(Fixture.Root, "user");
        WorkflowFiles.Agent(HomeRoot, "developer", "  summary: { type: text }\n");
        WorkflowFiles.Agent(HomeRoot, "reviewer", "  summary: { type: text }\n");
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private EngineFixture Fixture => _world.Fixture;

    private string HomeRoot => Path.Combine(Fixture.HomeDirectory!, AppIdentity.GlobalFolderName);

    public ValueTask DisposeAsync() => _world.DisposeAsync();

    [Fact]
    public async Task What_a_step_changed_is_not_said_to_be_made_outside_when_the_next_one_begins()
    {
        ThreadId thread = await BeginAsync("  - agent: developer\n  - agent: reviewer\n", Changing("a.txt"), Returning());
        await EndAsync(thread);

        await KindsAsync(thread, SnapshotKinds.Baseline, SnapshotKinds.BeforeTurn, SnapshotKinds.AfterTurn);
        await SaysOutsideAsync(thread, false);
    }

    [Fact]
    public async Task What_a_run_step_changed_is_not_said_to_be_made_outside()
    {
        ThreadId thread = await BeginAsync("  - agent: developer\n  - id: tests\n    run: echo made > made.txt\n  - agent: reviewer\n", Returning(), Returning());
        await using (ThreadView view = Fixture.Observe(thread))
        {
            await view.WaitForAsync(seen => seen.Approval is not null);
            (await _world.Threads.AnswerAsync(thread, view.Approval!.RequestSeq, ApprovalAnswer.AllowOnce, note: null, Token)).ShouldBe(AnswerResult.Accepted);
        }

        await EndAsync(thread);

        await KindsAsync(thread, SnapshotKinds.Baseline, SnapshotKinds.BeforeTurn, SnapshotKinds.AfterTurn);
        await SaysOutsideAsync(thread, false);
    }

    /// <summary>The first step after the question finds the folder as the turn before left it, so no snapshot stands between that turn's end and what the step then changes.</summary>
    [Fact]
    public async Task What_a_step_changed_after_a_question_is_not_said_to_be_made_outside()
    {
        ThreadId thread = await BeginAsync(
            "  - agent: developer\n  - id: ok\n    gate:\n      show: [developer.summary]\n  - agent: developer\n    id: again\n  - agent: reviewer\n",
            Changing("a.txt"), Changing("b.txt"), Returning());
        await AcceptAsync(thread, attempts: 2);
        await EndAsync(thread);

        await KindsAsync(thread, SnapshotKinds.Baseline, SnapshotKinds.AfterTurn, SnapshotKinds.BeforeTurn, SnapshotKinds.AfterTurn);
        await SaysOutsideAsync(thread, false);
    }

    [Fact]
    public async Task An_edit_by_hand_while_the_workflow_waits_for_an_answer_is_made_outside_also_after_a_restart()
    {
        ThreadId thread = await BeginAsync(
            "  - agent: developer\n  - id: ok\n    gate:\n      show: [developer.summary]\n  - agent: developer\n    id: again\n  - agent: reviewer\n",
            Changing("a.txt"), Changing("b.txt"), Returning());
        await AcceptAsync(thread, attempts: 2, () => SnapshotWorld.Write(_world.Folder, "by-hand.txt", "the user's\n"));
        await EndAsync(thread);

        await KindsAsync(thread, SnapshotKinds.Baseline, SnapshotKinds.AfterTurn, SnapshotKinds.BeforeTurn, SnapshotKinds.BeforeTurn, SnapshotKinds.AfterTurn);
        await SaysOutsideAsync(thread, true);

        await Fixture.RestartAsync();
        await SaysOutsideAsync(thread, true);
    }

    /// <summary>A step that failed changed the folder, and the user presses Retry: the turn's own snapshot has the change.</summary>
    [Fact]
    public async Task What_a_failed_step_changed_is_not_said_to_be_made_outside_after_Retry()
    {
        FakeTurn failing = _world.Acting(folder => SnapshotWorld.Write(folder, "a.txt", "half\n")).Emit(new TurnFailed(RunErrorKind.ProviderError, Retryable: true, RetryAfter: null, "test"));
        ThreadId thread = await BeginAsync("  - agent: developer\n  - agent: reviewer\n", failing, Changing("b.txt"), Returning());
        await using (ThreadView view = Fixture.Observe(thread))
        {
            await view.WaitForStateAsync(ThreadState.Failed);
        }

        (await _world.Threads.RetryAsync(thread, note: null, Token)).ShouldBe(SendBlock.None);
        await EndAsync(thread);

        await SaysOutsideAsync(thread, false);
    }

    /// <summary>What the step changed is still not in a snapshot, so the next one that is written has it.</summary>
    [Fact]
    public async Task A_snapshot_that_failed_leaves_the_steps_work_to_the_next_one()
    {
        ThreadId thread = await BeginAsync(
            "  - agent: developer\n  - id: ok\n    gate:\n      show: [developer.summary]\n  - agent: reviewer\n",
            Changing("a.txt", () => _world.Git.FailNextCapture(SnapshotCodes.GitFailed)), Returning());
        await AcceptAsync(thread, attempts: 2);
        await EndAsync(thread);

        (await _world.RowsAsync(thread, attempts: 4)).Select(row => (row.Kind, row.OwnWork))
            .ShouldBe([(SnapshotKinds.Baseline, false), (SnapshotKinds.BeforeTurn, true), (SnapshotKinds.AfterTurn, true)]);
    }

    /// <summary>The user pauses the workflow while the snapshot before its second step is taken: that one is never written.</summary>
    [Fact]
    public async Task A_snapshot_that_was_cut_short_leaves_the_steps_work_to_the_next_one()
    {
        TaskCompletionSource never = new(TaskCreationOptions.RunContinuationsAsynchronously);
        ThreadId thread = await BeginAsync("  - agent: developer\n  - agent: reviewer\n", Changing("a.txt", () => _world.Git.CaptureWaitsFor = never.Task));
        await _world.Git.CalledAsync("capture", times: 2);

        await _world.Threads.PauseAsync(thread, Token);

        (await _world.RowsAsync(thread, attempts: 2)).Select(row => (row.Kind, row.OwnWork)).ShouldBe([(SnapshotKinds.Baseline, false), (SnapshotKinds.AfterTurn, true)]);
        _world.Git.CapturesCancelled.ShouldBe(1);
    }

    /// <summary>A copy of the workflow that can't be read any more is still a workflow's: what its steps changed is not said to be anyone else's.</summary>
    [Fact]
    public async Task A_workflow_whose_copy_can_not_be_read_any_more_says_nothing()
    {
        ThreadId thread = await BeginAsync("  - agent: developer\n  - agent: reviewer\n", Changing("a.txt"), Returning());
        await EndAsync(thread);
        await KindsAsync(thread, SnapshotKinds.Baseline, SnapshotKinds.BeforeTurn, SnapshotKinds.AfterTurn);
        await Fixture.Engine.StopAsync(Token);
        Fixture.Execute("UPDATE thread_workflow SET cursor = 'garbage'");
        await Fixture.StartAsync();

        await SaysOutsideAsync(thread, false);
    }

    /// <summary>The app died while a step worked: the snapshot owed for it is taken at the next start, and holds what the step changed.</summary>
    [Fact]
    public async Task A_snapshot_owed_from_the_last_run_is_marked_as_the_threads_own_work()
    {
        TurnGate hold = new();
        ThreadId thread = await BeginAsync("  - agent: developer\n", _world.Acting(folder => SnapshotWorld.Write(folder, "a.txt", "half\n")).Wait(hold));
        await hold.Reached;
        await _world.AttemptsAsync(thread, 1);

        await Fixture.StartAfterAKillAsync();

        (await _world.RowsAsync(thread, attempts: 2)).Select(row => (row.Kind, row.OwnWork)).ShouldBe([(SnapshotKinds.Baseline, false), (SnapshotKinds.AfterTurn, true)]);
    }

    /// <summary>A row from before it was looked for: of a workflow it can't be told whose change it was, so nothing is said.</summary>
    [Fact]
    public async Task A_workflow_from_before_it_was_looked_for_says_nothing()
    {
        ThreadId thread = await BeginAsync(
            "  - agent: developer\n  - id: ok\n    gate:\n      show: [developer.summary]\n  - agent: reviewer\n", Changing("a.txt"), Returning());
        await AcceptAsync(thread, attempts: 2, () => SnapshotWorld.Write(_world.Folder, "by-hand.txt", "the user's\n"));
        await EndAsync(thread);
        await _world.AttemptsAsync(thread, 4);
        await SaysOutsideAsync(thread, true);

        await AsBeforeAsync();
        await SaysOutsideAsync(thread, false);
    }

    [Fact]
    public async Task A_thread_with_one_agent_from_before_it_was_looked_for_still_says_it()
    {
        await _world.StartAsync();
        Fixture.Provider.Enqueue(_world.Editing(folder => SnapshotWorld.Write(folder, "a.txt", "one\n")));
        ThreadId thread = await _world.RunAsync(SnapshotWorld.Checkout);
        await _world.AttemptsAsync(thread, 2);
        SnapshotWorld.Write(_world.Folder, "by-hand.txt", "the user's\n");
        Fixture.Provider.Enqueue(_world.Editing(folder => SnapshotWorld.Write(folder, "b.txt", "two\n")));
        await _world.SendAsync(thread, turn: 2);
        await _world.AttemptsAsync(thread, 4);

        await AsBeforeAsync();
        await SaysOutsideAsync(thread, true);
    }

    private static FakeTurn Returning() => FakeTurn.Returning(Built);

    private FakeTurn Changing(string file, Action? then = null) =>
        _world.Acting(folder =>
        {
            SnapshotWorld.Write(folder, file, "changed\n");
            then?.Invoke();
        }).Emit(new OutputReturned(Built)).Emit(new TurnCompleted());

    private async Task<ThreadId> BeginAsync(string steps, params FakeTurn[] turns)
    {
        WorkflowFiles.Write(Path.Combine(HomeRoot, "workflows", "flow.yml"), "name: Flow\nsteps:\n" + steps);
        await _world.StartAsync();
        foreach (FakeTurn turn in turns)
        {
            Fixture.Provider.Enqueue(turn);
        }

        StartThreadResult result = await _world.Threads.StartAsync(new ProjectSource(_world.ProjectId), "Change it", SnapshotWorld.Checkout, "workflow:flow", Token);
        return result.ShouldBeOfType<ThreadStarted>().Id;
    }

    /// <summary>Accepts at the gate once the turn before it has its snapshot, after <paramref name="meanwhile"/>.</summary>
    private async Task AcceptAsync(ThreadId thread, int attempts, Action? meanwhile = null)
    {
        await using ThreadView view = Fixture.Observe(thread);
        await view.WaitForAsync(seen => seen.Gate is not null);
        await _world.AttemptsAsync(thread, attempts);
        meanwhile?.Invoke();
        (await _world.Threads.AnswerGateAsync(thread, view.Gate!.RequestSeq, new GateAnswer(GateAnswers.Accept), Token)).ShouldBe(SendBlock.None);
    }

    private async Task EndAsync(ThreadId thread)
    {
        await using ThreadView view = Fixture.Observe(thread);
        await view.WaitForStateAsync(ThreadState.Done);
    }

    private async Task KindsAsync(ThreadId thread, params string[] kinds) =>
        (await _world.RowsAsync(thread, attempts: kinds.Length)).Select(row => row.Kind).ShouldBe(kinds);

    /// <summary>Every stored row as it reads after the script that adds the column.</summary>
    private async Task AsBeforeAsync()
    {
        Fixture.Execute("UPDATE git_snapshot SET own_work = 1");
        await Fixture.RestartAsync();
    }

    private async Task SaysOutsideAsync(ThreadId thread, bool says) =>
        (await _world.ListAsync(thread, ChangesScope.WholeThread)).Notes.OutsideChanges.ShouldBe(says);
}
