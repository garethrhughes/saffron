using Saffron.Contracts.Threads;
using Saffron.Contracts.Workspace;
using Saffron.Core.Providers;
using Saffron.Core.Storage;
using Saffron.Core.Threads;
using Saffron.Engine.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Engine.Tests;

/// <summary>
/// Feature 0037, AC-1 to AC-5, AC-8 and AC-9 (ADR 0077 points 1 to 7, 9 and 16): a new thread takes a slot or waits, what a waiting
/// thread holds, what lets it go, and Start now. Races are in <see cref="QueueRaceTests"/>, restarts in <see cref="QueueRestartTests"/>.
/// </summary>
public sealed class QueueTests : IAsyncDisposable
{
    private const string Task = "Make the tests pass";

    private readonly QueueWorld _world = new();

    private static CancellationToken Token => QueueWorld.Token;

    private EngineFixture Fixture => _world.Fixture;

    private IThreadService Threads => _world.Threads;

    public ValueTask DisposeAsync() => _world.DisposeAsync();

    // --- AC-1: the slot

    [Fact]
    public async Task With_two_working_a_scratchpad_thread_and_a_project_thread_are_queued()
    {
        await _world.StartAsync();
        (string project, _) = await _world.ProjectAsync();
        await _world.WorkingAsync("One");
        await _world.WorkingAsync("Two");

        ThreadId scratchpad = await Fixture.StartThreadAsync("Three");
        ThreadId worktree = await _world.StartAsync(new ProjectSource(project), "Four", new Placement(WorkspaceKind.Worktree, "develop"));

        (_world.Stored(scratchpad), _world.Stored(worktree)).ShouldBe(("queued", "queued"));
        Fixture.Provider.Requests.Count.ShouldBe(2);
    }

    [Fact]
    public async Task With_one_working_the_next_start_works()
    {
        await _world.StartAsync();
        await _world.WorkingAsync("One");

        ThreadId second = await _world.WorkingAsync("Two");

        _world.Stored(second).ShouldBe("working");
    }

    [Fact]
    public async Task A_start_whose_write_fails_gives_its_slot_back()
    {
        await _world.StartAsync();
        await _world.WorkingAsync("One");
        _world.Store.FailWrite = command => command.Ops.Any(op => op is InsertThread);

        await Should.ThrowAsync<StoreWriteException>(() => Fixture.StartThreadAsync("Lost"));

        ThreadId next = await _world.WorkingAsync("Two");
        _world.Stored(next).ShouldBe("working");
    }

    [Fact]
    public async Task A_start_whose_write_fails_gives_its_place_back()
    {
        await _world.StartAsync();
        ThreadId first = await _world.WorkingAsync("One");
        await _world.WorkingAsync("Two");
        _world.Store.FailWrite = command => command.Ops.Any(op => op is InsertThread);
        await Should.ThrowAsync<StoreWriteException>(() => Fixture.StartThreadAsync("Lost"));

        await _world.EndAsync(first);

        // The lost place would hold this one behind it for ever.
        _world.Stored(await _world.WorkingAsync("Three")).ShouldBe("working");
    }

    // --- AC-1: everything else runs at once (point 3)

    [Fact]
    public async Task A_message_and_a_retry_run_at_once_with_the_cap_full()
    {
        await _world.StartAsync();
        ThreadId done = await Fixture.RunThreadAsync("Done");
        Fixture.Provider.Enqueue(FakeTurn.Fails(RunErrorKind.ProviderError));
        ThreadId failed = await Fixture.RunThreadAsync("Failed", ThreadState.Failed);
        ThreadId one = await _world.WorkingAsync("One");
        await _world.WorkingAsync("Two");
        ThreadId waiting = await Fixture.StartThreadAsync("Three");

        TurnGate message = _world.HoldNextTurn();
        (await Threads.SendAsync(done, "Again", Token)).ShouldBe(SendBlock.None);
        await QueueWorld.WithinAsync(message.Reached, "the turn");
        TurnGate retry = _world.HoldNextTurn();
        (await Threads.RetryAsync(failed, note: null, Token)).ShouldBe(SendBlock.None);
        await QueueWorld.WithinAsync(retry.Reached, "the turn");

        // Four work with a cap of two: nothing leaves the queue until fewer than two do (AC-4).
        int passes = _world.Passes;
        message.Release();
        await _world.PassAsync(passes + 1);
        await _world.EndAsync(one);
        await _world.PassAsync(passes + 2);
        _world.Stored(waiting).ShouldBe("queued");

        TurnGate begun = _world.HoldNextTurn();
        retry.Release();
        await QueueWorld.WithinAsync(begun.Reached, "the turn");
        _world.Stored(waiting).ShouldBe("working");
    }

    [Fact]
    public async Task An_approvals_answer_runs_at_once_and_its_stop_had_freed_the_slot()
    {
        await _world.StartAsync();
        await _world.WorkingAsync("One");
        TaskCompletionSource<CommandReply> reply = new(TaskCreationOptions.RunContinuationsAsynchronously);
        using FakeAsk ask = FakeAsk.Command("c1", "rm notes.txt");
        TurnGate after = new();
        Fixture.Provider.Enqueue(new FakeTurn().Session().Ask(ask).Wait(after).Emit(new TurnCompleted()));
        ThreadId asking = await Fixture.StartThreadAsync("Asks");
        await using ThreadView view = Fixture.Observe(asking);
        await view.WaitForAsync(seen => seen.Approval is not null);

        // The approval's stop freed a slot (AC-4), so this one starts and fills the cap again.
        await _world.WorkingAsync("Two");
        ThreadId waiting = await Fixture.StartThreadAsync("Three");
        (await Threads.AnswerAsync(asking, view.Approval!.RequestSeq, ApprovalAnswer.AllowOnce, note: null, Token)).ShouldBe(AnswerResult.Accepted);
        await QueueWorld.WithinAsync(after.Reached, "the turn");

        (_world.Stored(asking), _world.Stored(waiting)).ShouldBe(("working", "queued"));
        after.Release();
    }

    [Theory]
    [InlineData("gate")]
    [InlineData("rounds")]
    public async Task A_workflows_question_frees_the_slot_and_its_answer_runs_at_once_with_the_cap_full(string question)
    {
        Agent("developer");
        Flow(question == "gate"
            ? """
              name: Flow
              steps:
                - agent: developer
                - id: ok
                  gate:
                    show: [developer.summary]
                - id: again
                  agent: developer
              """
            : """
              name: Flow
              steps:
                - loop:
                    until: developer.summary == "never"
                    max_rounds: 1
                    on_exhausted: ask
                    steps:
                      - agent: developer
              """);
        await _world.StartAsync();
        await _world.WorkingAsync("One");
        Fixture.Provider.Enqueue(FakeTurn.Returning("""{"summary":"Made it."}"""));
        ThreadId asking = await StartFlowAsync();
        await using ThreadView view = Fixture.Observe(asking);
        await view.WaitForAsync(seen => seen.Gate is not null || seen.Rounds is not null);
        TurnGate begun = _world.HoldNextTurn();
        ThreadId second = await Fixture.StartThreadAsync("Two");
        await QueueWorld.WithinAsync(begun.Reached, "the turn");
        _world.Stored(second).ShouldBe("working");

        TurnGate answered = _world.HoldNextTurn();
        SendBlock block = question == "gate"
            ? await Threads.AnswerGateAsync(asking, view.Gate!.RequestSeq, new GateAnswer(GateAnswers.Accept), Token)
            : await Threads.AnswerRoundsAsync(asking, view.Rounds!.RequestSeq, RoundsAnswer.OneMoreRound, note: null, Token);

        block.ShouldBe(SendBlock.None);
        await QueueWorld.WithinAsync(answered.Reached, "the turn");
        _world.Stored(asking).ShouldBe("working");
    }

    // --- AC-2: a queued thread has begun nothing

    [Fact]
    public async Task A_queued_agent_thread_holds_only_its_message_and_is_selected_with_its_draft_used()
    {
        await FullAsync();
        await Fixture.Engine.Workspace.SaveDraftAsync(new ScratchpadSource(), Task, Token);

        ThreadId thread = await Fixture.StartThreadAsync(Task);

        _world.Events(thread).ShouldBe(["message", "state_changed draft>queued"]);
        Fixture.Provider.Requests.Count.ShouldBe(2);
        Fixture.Column("SELECT count(*) FROM draft WHERE length(text) > 0").ShouldBe(["0"]);
        (await WorkspaceTests.SnapshotAsync(Fixture)).Selection.ShouldBe(new ThreadSelected(thread));
        await using ThreadView view = Fixture.Observe(thread);
        await view.WaitForAsync(seen => seen.Header is not null);
        (view.Header!.State, view.Header.CanPause, view.Composer!.Block).ShouldBe((ThreadState.Queued, false, SendBlock.Queued));
        view.Items.ShouldHaveSingleItem().ShouldBeOfType<UserMessageItem>().Text.ShouldBe(Task);
    }

    [Fact]
    public async Task A_queued_worktree_thread_has_its_worktree_at_the_base_chosen()
    {
        await _world.StartAsync();
        (string project, _) = await _world.ProjectAsync();
        await _world.WorkingAsync("One");
        await _world.WorkingAsync("Two");

        ThreadId thread = await _world.StartAsync(new ProjectSource(project), Task, new Placement(WorkspaceKind.Worktree, "develop"));

        _world.Events(thread).ShouldBe(["workspace", "message", "state_changed draft>queued"]);
        Fixture.Git.Worktrees.ShouldHaveSingleItem().BaseCommit.ShouldBe(FakeGitTool.CommitOf("develop"));
        Directory.Exists(Fixture.Paths.WorktreeDirectory(project, thread.Value)).ShouldBeTrue();
        Fixture.Column("SELECT count(*) FROM git_snapshot").ShouldBe(["0"]);
    }

    [Fact]
    public async Task A_title_that_arrives_while_a_thread_is_queued_is_stored_and_shown()
    {
        // A thread at work has a title call of its own, which ends here first: it is not the queued thread's.
        SettledTitles titles = new(Fixture.Signals);
        TaskCompletionSource<TitleReply?> working = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource<TitleReply?> queued = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Fixture.Provider.Titles = (request, _, _) =>
            request.Message.Contains("\nOne\n", StringComparison.Ordinal) ? working.Task
            : request.Message.Contains($"\n{Task}\n", StringComparison.Ordinal) ? queued.Task
            : System.Threading.Tasks.Task.FromResult<TitleReply?>(null);
        ThreadId first = await FullAsync();

        ThreadId thread = await Fixture.StartThreadAsync(Task);
        titles.Has(first).ShouldBeFalse();
        working.SetResult(null);
        await titles.WaitAsync(first);
        titles.Has(thread).ShouldBeFalse();
        queued.SetResult(new TitleReply("A short name"));
        await titles.WaitAsync(thread);

        Fixture.Column($"SELECT title || '|' || state FROM thread WHERE id = '{thread.Value}'").ShouldBe(["A short name|queued"]);
        (await WorkspaceTests.SnapshotAsync(Fixture)).Scratchpad.Single(row => row.Id == thread).Title.ShouldBe("A short name");
    }

    [Fact]
    public async Task It_begins_in_one_write_and_is_sent_the_message_it_was_started_with()
    {
        ThreadId first = await FullAsync();
        (string project, _) = await _world.ProjectAsync();
        ThreadId thread = await _world.StartAsync(new ProjectSource(project), Task, new Placement(WorkspaceKind.Worktree, "main"));
        List<WriteCommand> begins = [];
        _world.Store.BeforeWrite = command =>
        {
            if (command.Ops.OfType<UpdateThreadState>().Any(op => op.ThreadId == thread.Value && op.State == ThreadState.Working))
            {
                begins.Add(command);
            }
        };

        TurnGate begun = await FreeASlotAsync(first);

        _world.Events(thread).Take(5).ShouldBe(["workspace", "message", "state_changed draft>queued", "state_changed queued>working", "step_started"]);
        begins.ShouldHaveSingleItem().Ops.OfType<AppendEvent>().Select(op => op.Event.Kind).ShouldBe([EventKinds.StateChanged, EventKinds.StepStarted]);
        Fixture.Provider.Requests[^1].UserMessage.ShouldEndWith(Task);
        begun.Release();
        await _world.StateAsync(thread, ThreadState.Done);
        Fixture.Column($"SELECT kind FROM git_snapshot WHERE thread_id = '{thread.Value}' ORDER BY n").First().ShouldBe("baseline");
    }

    [Fact]
    public async Task A_queued_workflow_thread_walks_to_its_first_step_and_is_sent_it_composed()
    {
        Agent("developer");
        Flow("""
            name: Flow
            steps:
              - agent: developer
            """);
        ThreadId first = await FullAsync();

        ThreadId thread = await StartFlowAsync();
        List<string> queued = _world.Events(thread);
        await using ThreadView view = Fixture.Observe(thread);
        await view.WaitForAsync(seen => seen.Header?.State == ThreadState.Queued);
        view.Items.OfType<StepHeaderItem>().ShouldBeEmpty();
        TurnGate begun = await FreeASlotAsync(first);

        queued.ShouldBe(["message", "state_changed draft>queued"]);
        string sent = Fixture.Provider.Requests[^1].UserMessage;
        sent.ShouldContain(Task);
        sent.ShouldNotBe(Task);
        await view.WaitForAsync(seen => seen.Items.OfType<StepHeaderItem>().Any());
        begun.Release();
    }

    [Fact]
    public async Task A_queued_workflow_whose_first_step_is_a_command_sends_nothing_when_it_begins()
    {
        Agent("developer");
        Flow("""
            name: Flow
            steps:
              - id: tests
                run: "true"
              - agent: developer
            """);
        ThreadId first = await FullAsync();
        ThreadId thread = await StartFlowAsync();
        _world.StepsStarted(thread).ShouldBe(0);

        await _world.EndAsync(first);
        await using ThreadView view = Fixture.Observe(thread);
        await view.WaitForAsync(seen => seen.Approval is not null);

        _world.StepsStarted(thread).ShouldBe(1);
        Fixture.Provider.Requests.Count.ShouldBe(2);
    }

    // --- AC-3: the commands card comes first

    [Theory]
    [InlineData(GateAnswers.Accept)]
    [InlineData(GateAnswers.NotNow)]
    public async Task A_start_that_asks_about_commands_needs_the_user_with_the_cap_full_and_its_answer_begins_it_at_once(string answer)
    {
        await _world.StartAsync();
        (string project, string folder) = await _world.ProjectAsync();
        WorkflowFiles.Write(Path.Combine(folder, Contracts.Hosting.AppIdentity.ProjectFolderName, "commands.yml"), "check: \"true\"\n");
        await _world.WorkingAsync("One");
        await _world.WorkingAsync("Two");

        ThreadId asking = await _world.StartAsync(new ProjectSource(project), Task, new Placement(WorkspaceKind.Checkout, null));
        await using ThreadView view = Fixture.Observe(asking);
        await view.WaitForAsync(seen => seen.Gate is { Kind: GateCardKind.ProjectCommands });
        _world.Stored(asking).ShouldBe("needs_you");

        TurnGate begun = _world.HoldNextTurn();
        (await Threads.AnswerGateAsync(asking, view.Gate!.RequestSeq, new GateAnswer(answer), Token)).ShouldBe(SendBlock.None);
        await QueueWorld.WithinAsync(begun.Reached, "the turn");
        _world.Stored(asking).ShouldBe("working");
    }

    [Fact]
    public async Task A_thread_that_asks_about_commands_holds_no_slot()
    {
        await _world.StartAsync();
        (string project, string folder) = await _world.ProjectAsync();
        WorkflowFiles.Write(Path.Combine(folder, Contracts.Hosting.AppIdentity.ProjectFolderName, "commands.yml"), "check: \"true\"\n");
        ThreadId asking = await _world.StartAsync(new ProjectSource(project), Task, new Placement(WorkspaceKind.Checkout, null));

        await _world.WorkingAsync("One");
        await _world.WorkingAsync("Two");

        _world.Stored(asking).ShouldBe("needs_you");
    }

    // --- AC-4: leaving the queue

    [Theory]
    [InlineData("done")]
    [InlineData("failed")]
    [InlineData("stopped")]
    [InlineData("deleted")]
    public async Task A_working_thread_that_ends_starts_the_oldest_queued(string how)
    {
        await _world.StartAsync();
        TurnGate gate = new();
        Fixture.Provider.Enqueue(new FakeTurn().Session().Wait(gate).Emit(
            how == "failed" ? new TurnFailed(RunErrorKind.ProviderError, Retryable: true, RetryAfter: null, "fake") : new TurnCompleted()));
        ThreadId ending = await Fixture.StartThreadAsync("Ends");
        await QueueWorld.WithinAsync(gate.Reached, "the turn");
        await _world.WorkingAsync("Two");
        ThreadId older = await Fixture.StartThreadAsync("Older");
        ThreadId younger = await Fixture.StartThreadAsync("Younger");
        TurnGate begun = _world.HoldNextTurn();

        switch (how)
        {
            case "stopped":
                await Threads.PauseAsync(ending, Token);
                break;
            case "deleted":
                await Threads.DeleteAsync(ending, Token);
                break;
            default:
                gate.Release();
                break;
        }

        await QueueWorld.WithinAsync(begun.Reached, "the turn");
        (_world.Stored(older), _world.Stored(younger)).ShouldBe(("working", "queued"));
    }

    [Fact]
    public async Task An_answer_the_store_refuses_frees_the_slot_it_took()
    {
        // The undo puts the state back, and the slot goes with it.
        Agent("developer");
        Flow("""
            name: Flow
            steps:
              - agent: developer
              - id: ok
                gate:
                  show: [developer.summary]
              - id: again
                agent: developer
            """);
        await _world.StartAsync();
        Fixture.Provider.Enqueue(FakeTurn.Returning("""{"summary":"Made it."}"""));
        ThreadId asking = await StartFlowAsync();
        await using ThreadView view = Fixture.Observe(asking);
        await view.WaitForAsync(seen => seen.Gate is not null);
        await _world.WorkingAsync("One");
        (System.Threading.Tasks.Task reached, TaskCompletionSource release) = _world.HoldWriteTo(ThreadState.Working);
        Task<SendBlock> answer = Threads.AnswerGateAsync(asking, view.Gate!.RequestSeq, new GateAnswer(GateAnswers.Accept), Token);
        await reached;
        ThreadId waiting = await Fixture.StartThreadAsync("Waits");
        _world.Stored(waiting).ShouldBe("queued");
        TurnGate begun = _world.HoldNextTurn();

        release.SetException(new StoreWriteException("The test refused this write."));

        (await answer).ShouldBe(SendBlock.NotSaved);
        await QueueWorld.WithinAsync(begun.Reached, "the turn");
        _world.Stored(waiting).ShouldBe("working");
    }

    [Fact]
    public async Task While_the_provider_is_blocked_the_queue_holds_and_starts_when_the_block_goes_without_spinning()
    {
        ThreadId first = await FullAsync();
        ThreadId thread = await _world.QueuedAsync(Task);
        ThreadId behind = await _world.QueuedAsync("Behind");
        _world.Passes.ShouldBe(3);

        // The keychain locks unseen: the pass's own look finds it, and that look raises Changed from inside the pass.
        Fixture.Secrets.Problem = Contracts.Common.SecretStoreProblem.Locked;
        await _world.EndAsync(first);
        await _world.PassAsync(4);

        // Once more, for the change that look found; then never again until something is different. A raised cap asks for one pass:
        // a loop that woke itself would have made more by the time the second of these is over.
        await _world.PassAsync(5);
        await Fixture.Engine.RunSettings.SetRunningCapAsync(3, Token);
        await _world.PassAsync(6);
        await Fixture.Engine.RunSettings.SetRunningCapAsync(4, Token);
        await _world.PassAsync(7);
        _world.Passes.ShouldBe(7);
        (_world.Stored(thread), _world.Stored(behind)).ShouldBe(("queued", "queued"));
        _world.Events(thread).Count.ShouldBe(2);

        Fixture.Secrets.Problem = Contracts.Common.SecretStoreProblem.None;
        TurnGate begun = _world.HoldNextTurn();
        TurnGate next = _world.HoldNextTurn();
        await Fixture.Engine.Providers.RefreshAsync(Fixture.Provider.Id, mayPrompt: false, Token);

        await QueueWorld.WithinAsync(begun.Reached, "the turn");
        await QueueWorld.WithinAsync(next.Reached, "the turn");
        (_world.Stored(thread), _world.Stored(behind)).ShouldBe(("working", "working"));
    }

    [Fact]
    public async Task A_check_that_each_look_makes_again_and_reports_does_not_wake_the_loop_for_ever()
    {
        // A worktree thread asks for the check in a worktree whenever the stored one lacks it, and each check raises Changed.
        ThreadId first = await FullAsync();
        (string project, _) = await _world.ProjectAsync();
        ThreadId thread = await _world.StartAsync(new ProjectSource(project), Task, new Placement(WorkspaceKind.Worktree, "main"));
        await _world.PassAsync(2);
        Fixture.Provider.PreflightResult = new PreflightResult(Passed: true, Code: null, WorktreeIsolationChecked: false);
        await Fixture.Engine.Providers.ResolveRuntimeAsync(Fixture.Provider.Id, Token);
        int checks = Fixture.Provider.Preflights.Count;
        System.Threading.Tasks.Task quiet = _world.QuietAsync(3);

        await _world.EndAsync(first);
        await quiet;

        (_world.Passes, Fixture.Provider.Preflights.Count, _world.Stored(thread)).ShouldBe((3, checks + 1, "queued"));

        Fixture.Provider.PreflightResult = new PreflightResult(Passed: true, Code: null, WorktreeIsolationChecked: true);
        TurnGate begun = _world.HoldNextTurn();
        await Fixture.Engine.Providers.ResolveRuntimeAsync(Fixture.Provider.Id, Token);
        await QueueWorld.WithinAsync(begun.Reached, "the turn");
        _world.Stored(thread).ShouldBe("working");
    }

    [Theory]
    [InlineData(WorkspaceKind.Checkout)]
    [InlineData(WorkspaceKind.Worktree)]
    public async Task A_thread_whose_folder_is_gone_fails_and_the_next_starts_in_the_same_pass(WorkspaceKind kind)
    {
        await _world.StartAsync();
        (string project, string folder) = await _world.ProjectAsync();
        ThreadId first = await _world.WorkingAsync("One");
        await _world.WorkingAsync("Two");
        ThreadId gone = await _world.StartAsync(new ProjectSource(project), Task, new Placement(kind, kind == WorkspaceKind.Worktree ? "main" : null));
        await _world.PassAsync(2);
        ThreadId next = await _world.QueuedAsync("Next");
        int passes = _world.Passes;
        Directory.Delete(kind == WorkspaceKind.Worktree ? Fixture.Paths.WorktreeDirectory(project, gone.Value) : folder, recursive: true);
        TurnGate begun = _world.HoldNextTurn();

        await _world.EndAsync(first);
        await QueueWorld.WithinAsync(begun.Reached, "the turn");
        await _world.PassAsync(passes + 1);

        _world.Passes.ShouldBe(passes + 1);
        (_world.Stored(gone), _world.Stored(next)).ShouldBe(("failed", "working"));
        _world.Events(gone).ShouldBe(["workspace", "message", "state_changed draft>queued", "error", "state_changed queued>failed"]);
        await using ThreadView view = Fixture.Observe(gone);
        await view.WaitForAsync(seen => seen.Failure is not null);
        (view.Failure!.Kind, view.Failure.CanRetry).ShouldBe((RunErrorKind.WorkspaceMissing, false));
    }

    [Fact]
    public async Task A_thread_whose_own_message_cannot_be_read_back_fails_and_the_next_starts()
    {
        ThreadId first = await FullAsync();
        ThreadId unreadable = await _world.QueuedAsync(Task);
        ThreadId next = await _world.QueuedAsync("Next");
        await MakeUnreadableAsync(unreadable);

        TurnGate begun = await FreeASlotAsync(first);

        (_world.Stored(unreadable), _world.Stored(next)).ShouldBe(("failed", "working"));
        begun.Release();
    }

    [Fact]
    public async Task A_begin_the_store_refuses_leaves_the_thread_queued_and_is_not_tried_until_the_next_wake()
    {
        ThreadId first = await FullAsync();
        (string project, _) = await _world.ProjectAsync();
        ThreadId thread = await _world.StartAsync(new ProjectSource(project), Task, new Placement(WorkspaceKind.Checkout, null));
        await _world.PassAsync(2);
        int refused = 0;
        _world.Store.HoldWrite = command =>
        {
            if (!command.Ops.OfType<UpdateThreadState>().Any(op => op.ThreadId == thread.Value && op.State == ThreadState.Working))
            {
                return null;
            }

            refused++;
            return System.Threading.Tasks.Task.FromException(new StoreWriteException("The test refused this write."));
        };

        int passes = _world.Passes;
        await _world.EndAsync(first);
        await _world.PassAsync(passes + 1);

        // The next wake is the test's: had the refusal woken the loop itself, there would be more than one refused write before it.
        refused.ShouldBe(1);
        _world.Events(thread).ShouldBe(["workspace", "message", "state_changed draft>queued"]);
        await using (ThreadView view = Fixture.Observe(thread))
        {
            await view.WaitForAsync(seen => seen.Header is not null);
            (view.Header!.State, view.Composer!.Block).ShouldBe((ThreadState.Queued, SendBlock.Queued));
        }

        await Fixture.Engine.RunSettings.SetRunningCapAsync(3, Token);
        await _world.PassAsync(passes + 2);
        refused.ShouldBe(2);

        _world.Store.HoldWrite = null;
        TurnGate begun = _world.HoldNextTurn();
        await Fixture.Engine.RunSettings.SetRunningCapAsync(4, Token);
        await QueueWorld.WithinAsync(begun.Reached, "the turn");
        _world.StepsStarted(thread).ShouldBe(1);
        begun.Release();
        await _world.StateAsync(thread, ThreadState.Done);
        Fixture.Column($"SELECT kind FROM git_snapshot WHERE thread_id = '{thread.Value}' ORDER BY n").First().ShouldBe("baseline");
    }

    [Fact]
    public async Task A_failure_the_store_refuses_leaves_the_thread_queued_and_is_not_tried_until_the_next_wake()
    {
        await _world.StartAsync();
        (string project, _) = await _world.ProjectAsync();
        ThreadId first = await _world.WorkingAsync("One");
        await _world.WorkingAsync("Two");
        ThreadId gone = await _world.StartAsync(new ProjectSource(project), Task, new Placement(WorkspaceKind.Worktree, "main"));
        await _world.PassAsync(2);
        Directory.Delete(Fixture.Paths.WorktreeDirectory(project, gone.Value), recursive: true);
        int refused = 0;
        _world.Store.HoldWrite = command =>
        {
            if (!command.Ops.OfType<UpdateThreadState>().Any(op => op.State == ThreadState.Failed))
            {
                return null;
            }

            refused++;
            return System.Threading.Tasks.Task.FromException(new StoreWriteException("The test refused this write."));
        };

        await _world.EndAsync(first);
        await _world.PassAsync(3);
        await using ThreadView view = Fixture.Observe(gone);
        await view.WaitForAsync(seen => seen.Header is not null);
        (view.Header!.State, view.Failure).ShouldBe((ThreadState.Queued, null));

        // The next two wakes are the test's: a refusal that woke the loop would have made more passes than these by the second's end.
        await Fixture.Engine.RunSettings.SetRunningCapAsync(3, Token);
        await _world.PassAsync(4);
        await Fixture.Engine.RunSettings.SetRunningCapAsync(4, Token);
        await _world.PassAsync(5);
        (refused, _world.Passes).ShouldBe((3, 5));

        _world.Store.HoldWrite = null;
        await Fixture.Engine.RunSettings.SetRunningCapAsync(5, Token);
        await _world.StateAsync(gone, ThreadState.Failed);
    }

    [Theory]
    [InlineData("on its way")]
    [InlineData("handed over")]
    public async Task Whatever_a_begins_write_throws_the_thread_is_queued_again_with_no_slot_and_no_turn(string when)
    {
        // Infosec over stream A, L-3: an exception the store does not name.
        ThreadId first = await FullAsync();
        ThreadId thread = await _world.QueuedAsync(Task);
        int thrown = 0;
        _world.Store.HoldWrite = command =>
        {
            if (!command.Ops.OfType<UpdateThreadState>().Any(op => op.ThreadId == thread.Value))
            {
                return null;
            }

            thrown++;
            return when == "handed over" ? throw new TimeoutException() : System.Threading.Tasks.Task.FromException(new TimeoutException());
        };

        await _world.EndAsync(first);
        await _world.PassAsync(3);

        (thrown, _world.Stored(thread)).ShouldBe((1, "queued"));
        _world.Store.HoldWrite = null;

        // Its slot is free: raised by none, the queue still has room for it, and it is the one that begins.
        TurnGate begun = _world.HoldNextTurn();
        (await Threads.StartNowAsync(thread, Token)).ShouldBe(SendBlock.None);
        await QueueWorld.WithinAsync(begun.Reached, "the turn");
        begun.Release();
        await _world.StateAsync(thread, ThreadState.Done);
        _world.Stored(await _world.WorkingAsync("After")).ShouldBe("working");
    }

    [Theory]
    [InlineData("link")]
    [InlineData("a folder above it")]
    [InlineData(".git names another")]
    public async Task A_worktree_swapped_for_another_folder_fails_a_queued_thread_whose_first_step_is_saffrons_own(string how)
    {
        // Infosec over stream A, L-1: no adapter looks at the folder before a step Saffron runs itself.
        Agent("developer");
        Flow("""
            name: Flow
            steps:
              - id: tests
                run: "touch ran.txt"
              - agent: developer
            """);
        await _world.StartAsync();
        (string project, _) = await _world.ProjectAsync();
        ThreadId first = await _world.WorkingAsync("One");
        await _world.WorkingAsync("Two");
        ThreadId thread = await _world.StartAsync(new ProjectSource(project), Task, new Placement(WorkspaceKind.Worktree, "main"), "workflow:flow");
        SwapWorktree(Fixture.Paths.WorktreeDirectory(project, thread.Value), how);

        await _world.EndAsync(first);
        await _world.StateAsync(thread, ThreadState.Failed);

        _world.Events(thread).ShouldBe(["workspace", "message", "state_changed draft>queued", "error", "state_changed queued>failed"]);
        Fixture.Column($"SELECT json_extract(payload_json, '$.code') FROM event WHERE thread_id = '{thread.Value}' AND kind = 'error'").ShouldBe(["workspace_missing"]);
        _world.StepsStarted(thread).ShouldBe(0);
    }

    [Fact]
    public async Task A_worktree_swapped_for_a_link_during_an_agents_step_stops_the_run_step_after_it()
    {
        Agent("developer");
        Flow("""
            name: Flow
            steps:
              - agent: developer
              - id: tests
                run: "touch ran.txt"
            """);
        await _world.StartAsync();
        (string project, _) = await _world.ProjectAsync();
        TurnGate gate = new();
        Fixture.Provider.Enqueue(new FakeTurn().Session().Wait(gate).Emit(new OutputReturned("""{"summary":"Made it."}""")).Emit(new TurnCompleted()));
        ThreadId thread = await _world.StartAsync(new ProjectSource(project), Task, new Placement(WorkspaceKind.Worktree, "main"), "workflow:flow");
        await QueueWorld.WithinAsync(gate.Reached, "the turn");
        SwapWorktree(Fixture.Paths.WorktreeDirectory(project, thread.Value), "link");

        gate.Release();

        await _world.StateAsync(thread, ThreadState.Failed);
        Fixture.Column($"SELECT json_extract(payload_json, '$.code') FROM event WHERE thread_id = '{thread.Value}' AND kind = 'error'").ShouldBe(["workspace_missing"]);
        Fixture.Column($"SELECT count(*) FROM event WHERE thread_id = '{thread.Value}' AND kind = 'request'").ShouldBe(["0"]);
    }

    // --- AC-5: Start now

    [Fact]
    public async Task Start_now_begins_over_the_cap_which_does_not_change()
    {
        await FullAsync();
        await Fixture.StartThreadAsync("Older");
        ThreadId thread = await Fixture.StartThreadAsync(Task);
        TurnGate begun = _world.HoldNextTurn();

        (await Threads.StartNowAsync(thread, Token)).ShouldBe(SendBlock.None);

        await QueueWorld.WithinAsync(begun.Reached, "the turn");
        _world.Stored(thread).ShouldBe("working");
        (await Fixture.Engine.RunSettings.ReadAsync(Token)).RunningCap.ShouldBe(2);
        _world.Stored(await Fixture.StartThreadAsync("Next")).ShouldBe("queued");
    }

    [Fact]
    public async Task Start_now_is_refused_for_a_thread_that_is_not_queued()
    {
        await _world.StartAsync();
        ThreadId working = await _world.WorkingAsync("One");
        ThreadId done = await Fixture.RunThreadAsync("Done");

        (await Threads.StartNowAsync(working, Token)).ShouldBe(SendBlock.ThreadBusy);
        (await Threads.StartNowAsync(done, Token)).ShouldBe(SendBlock.ThreadBusy);
        (_world.StepsStarted(working), _world.StepsStarted(done)).ShouldBe((1, 1));
    }

    [Fact]
    public async Task Start_now_with_the_provider_blocked_is_refused_with_its_reason_and_the_thread_stays_queued()
    {
        await FullAsync();
        ThreadId thread = await Fixture.StartThreadAsync(Task);
        Fixture.Secrets.Problem = Contracts.Common.SecretStoreProblem.Locked;

        (await Threads.StartNowAsync(thread, Token)).ShouldBe(SendBlock.SecretStoreLocked);

        _world.Stored(thread).ShouldBe("queued");
        _world.Events(thread).Count.ShouldBe(2);
    }

    [Fact]
    public async Task Start_now_with_the_project_folder_gone_is_refused_and_the_thread_stays_queued()
    {
        await _world.StartAsync();
        (string project, string folder) = await _world.ProjectAsync();
        await _world.WorkingAsync("One");
        await _world.WorkingAsync("Two");
        ThreadId thread = await _world.StartAsync(new ProjectSource(project), Task, new Placement(WorkspaceKind.Checkout, null));
        Directory.Move(folder, folder + "-moved");

        (await Threads.StartNowAsync(thread, Token)).ShouldBe(SendBlock.ProjectMissing);

        _world.Stored(thread).ShouldBe("queued");
        _world.Events(thread).ShouldBe(["workspace", "message", "state_changed draft>queued"]);

        // Put back, it begins.
        Directory.Move(folder + "-moved", folder);
        TurnGate begun = _world.HoldNextTurn();
        (await Threads.StartNowAsync(thread, Token)).ShouldBe(SendBlock.None);
        await QueueWorld.WithinAsync(begun.Reached, "the turn");
    }

    [Fact]
    public async Task Start_now_with_the_worktree_gone_fails_the_thread_as_the_loop_does()
    {
        await _world.StartAsync();
        (string project, _) = await _world.ProjectAsync();
        await _world.WorkingAsync("One");
        await _world.WorkingAsync("Two");
        ThreadId thread = await _world.StartAsync(new ProjectSource(project), Task, new Placement(WorkspaceKind.Worktree, "main"));
        Directory.Delete(Fixture.Paths.WorktreeDirectory(project, thread.Value), recursive: true);

        (await Threads.StartNowAsync(thread, Token)).ShouldBe(SendBlock.None);

        _world.Events(thread).ShouldBe(["workspace", "message", "state_changed draft>queued", "error", "state_changed queued>failed"]);
        await using ThreadView view = Fixture.Observe(thread);
        await view.WaitForAsync(seen => seen.Failure is not null);
        view.Failure!.Kind.ShouldBe(RunErrorKind.WorkspaceMissing);
        Fixture.Provider.Requests.Count.ShouldBe(2);
    }

    [Fact]
    public async Task Start_now_with_its_own_message_unreadable_fails_the_thread_as_the_loop_does()
    {
        await FullAsync();
        ThreadId thread = await _world.QueuedAsync(Task);
        await MakeUnreadableAsync(thread);

        (await Threads.StartNowAsync(thread, Token)).ShouldBe(SendBlock.None);

        _world.Events(thread).ShouldBe(["message", "state_changed draft>queued", "error", "state_changed queued>failed"]);
        Fixture.Provider.Requests.Count.ShouldBe(2);
    }

    [Fact]
    public async Task Start_now_the_store_refuses_says_so_and_the_loop_may_try_again()
    {
        await FullAsync();
        ThreadId thread = await Fixture.StartThreadAsync(Task);
        _world.Store.FailWrite = command => command.Ops.OfType<UpdateThreadState>().Any(op => op.State == ThreadState.Working);

        (await Threads.StartNowAsync(thread, Token)).ShouldBe(SendBlock.NotSaved);
        _world.Stored(thread).ShouldBe("queued");

        TurnGate begun = _world.HoldNextTurn();
        (await Threads.StartNowAsync(thread, Token)).ShouldBe(SendBlock.None);
        await QueueWorld.WithinAsync(begun.Reached, "the turn");
    }

    // --- AC-8: the cap changes

    [Fact]
    public async Task Raising_the_cap_by_one_starts_one_queued_thread_and_lowering_it_stops_none()
    {
        ThreadId first = await FullAsync();
        ThreadId older = await Fixture.StartThreadAsync("Older");
        ThreadId younger = await Fixture.StartThreadAsync("Younger");
        TurnGate begun = _world.HoldNextTurn();

        await Fixture.Engine.RunSettings.SetRunningCapAsync(3, Token);
        await QueueWorld.WithinAsync(begun.Reached, "the turn");
        (_world.Stored(older), _world.Stored(younger)).ShouldBe(("working", "queued"));

        await Fixture.Engine.RunSettings.SetRunningCapAsync(1, Token);
        (_world.Stored(first), _world.Stored(older), _world.Stored(younger)).ShouldBe(("working", "working", "queued"));
        Fixture.Provider.RunningTurns.ShouldBe(3);
    }

    // --- AC-9: what the form is told

    [Fact]
    public async Task The_form_says_whether_a_start_now_would_queue_and_changes_as_slots_free()
    {
        await _world.StartAsync();
        await using IAsyncEnumerator<NewThreadState> form = Fixture.Engine.Workspace.ObserveNewThreadAsync(new ScratchpadSource(), Token).GetAsyncEnumerator(Token);
        (await form.MoveNextAsync()).ShouldBeTrue();
        form.Current.WouldQueue.ShouldBeFalse();
        await _world.WorkingAsync("One");
        ThreadId second = await _world.WorkingAsync("Two");
        await FormAsync(form, state => state is { WouldQueue: true, OtherWorkingThreads: 2 });

        await _world.EndAsync(second);
        await FormAsync(form, state => state is { WouldQueue: false, OtherWorkingThreads: 1 });

        // The cap alone changes it too.
        await Fixture.Engine.RunSettings.SetRunningCapAsync(1, Token);
        await FormAsync(form, state => state is { WouldQueue: true, OtherWorkingThreads: 1 });
    }

    private static async System.Threading.Tasks.Task FormAsync(IAsyncEnumerator<NewThreadState> form, Func<NewThreadState, bool> met)
    {
        while (!met(form.Current))
        {
            (await form.MoveNextAsync().AsTask().WaitAsync(Patience.Limit, Token)).ShouldBeTrue();
        }
    }

    private void SwapWorktree(string worktree, string how)
    {
        string elsewhere = Path.Combine(Fixture.Root, "elsewhere");
        switch (how)
        {
            case "link":
                Directory.Move(worktree, elsewhere);
                Directory.CreateSymbolicLink(worktree, elsewhere);
                break;
            case "a folder above it":
                string above = Path.GetDirectoryName(worktree)!;
                Directory.Move(above, elsewhere);
                Directory.CreateSymbolicLink(above, elsewhere);
                break;
            default:
                File.WriteAllText(Path.Combine(worktree, ".git"), "gitdir: " + elsewhere + "\n");
                break;
        }
    }

    /// <summary>The thread's own message, as stored, is no longer one.</summary>
    private async System.Threading.Tasks.Task MakeUnreadableAsync(ThreadId thread)
    {
        await using Microsoft.Data.Sqlite.SqliteConnection connection = new($"Data Source={Fixture.Paths.DatabaseFile};Pooling=False");
        await connection.OpenAsync(Token);
        await using Microsoft.Data.Sqlite.SqliteCommand damage = connection.CreateCommand();
        damage.CommandText = "UPDATE event SET payload_json = '{}' WHERE thread_id = $thread AND kind = 'message'";
        damage.Parameters.Add(new Microsoft.Data.Sqlite.SqliteParameter("$thread", thread.Value));
        (await damage.ExecuteNonQueryAsync(Token)).ShouldBe(1);
    }

    /// <summary>The engine with two threads working, the cap; returns the first.</summary>
    private async Task<ThreadId> FullAsync()
    {
        await _world.StartAsync();
        ThreadId first = await _world.WorkingAsync("One");
        await _world.WorkingAsync("Two");
        return first;
    }

    /// <summary>Ends <paramref name="working"/>; returns the gate of the turn that begins in its place, once it is reached.</summary>
    private async Task<TurnGate> FreeASlotAsync(ThreadId working)
    {
        TurnGate begun = _world.HoldNextTurn();
        await _world.EndAsync(working);
        await QueueWorld.WithinAsync(begun.Reached, "the turn");
        return begun;
    }

    private void Agent(string name) => WorkflowFiles.Agent(_world.HomeRoot, name, "  summary: { type: text }\n");

    private void Flow(string text) => WorkflowFiles.Write(Path.Combine(_world.HomeRoot, "workflows", "flow.yml"), text);

    private Task<ThreadId> StartFlowAsync() => _world.StartAsync(new ScratchpadSource(), Task, new Placement(WorkspaceKind.Scratchpad, null), "workflow:flow");
}
