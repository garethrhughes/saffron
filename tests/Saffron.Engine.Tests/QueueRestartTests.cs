using Saffron.Contracts.Commits;
using Saffron.Contracts.Threads;
using Saffron.Contracts.Workspace;
using Saffron.Core.Providers;
using Saffron.Core.Threads;
using Saffron.Engine.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Engine.Tests;

/// <summary>
/// Feature 0037, AC-6 and AC-7 (ADR 0077 points 8 and 10): a queued thread across a quit, a crash and a restart, and what may be done
/// to one meanwhile.
/// </summary>
public sealed class QueueRestartTests : IAsyncDisposable
{
    /// <summary>The store keeps a thread's time to the millisecond, so threads made in one test are put seconds apart.</summary>
    private readonly ShiftableTimeProvider _time = new();
    private readonly QueueWorld _world;

    public QueueRestartTests() => _world = new QueueWorld(_time);

    private static CancellationToken Token => QueueWorld.Token;

    private EngineFixture Fixture => _world.Fixture;

    private IThreadService Threads => _world.Threads;

    public ValueTask DisposeAsync() => _world.DisposeAsync();

    // --- AC-6

    [Fact]
    public async Task A_quit_stops_what_works_and_leaves_the_queue_which_begins_oldest_first_once_resumed()
    {
        await _world.StartAsync();
        await Fixture.Engine.RunSettings.SetRunningCapAsync(1, Token);
        ThreadId working = await _world.WorkingAsync("Working");
        ThreadId older = await Fixture.StartThreadAsync("Older");
        _time.Advance(TimeSpan.FromSeconds(1));
        ThreadId younger = await Fixture.StartThreadAsync("Younger");

        await Fixture.CloseAsync();

        (_world.Stored(working), _world.Stored(older), _world.Stored(younger)).ShouldBe(("stopped", "queued", "queued"));
        _world.Events(older).ShouldBe(["message", "state_changed draft>queued"]);

        TurnGate first = _world.HoldNextTurn();
        TurnGate second = _world.HoldNextTurn();
        await _world.StartAsync();
        await Threads.ResumeQueueAsync(Token);
        await QueueWorld.WithinAsync(first.Reached, "the older's turn");
        (_world.Stored(older), _world.Stored(younger)).ShouldBe(("working", "queued"));
        first.Release();
        await QueueWorld.WithinAsync(second.Reached, "the younger's turn");
        Fixture.Provider.Requests[1].UserMessage.ShouldEndWith("Older");
        Fixture.Provider.Requests[2].UserMessage.ShouldEndWith("Younger");
        _world.Stored(working).ShouldBe("stopped");
    }

    [Fact]
    public async Task A_queued_workflow_whose_first_step_is_a_command_is_read_after_a_restart_and_begins_once_resumed()
    {
        // Issue #76: no agent step has run in it.
        WorkflowFiles.Agent(_world.HomeRoot, "developer", "  summary: { type: text }\n");
        WorkflowFiles.Write(Path.Combine(_world.HomeRoot, "workflows", "flow.yml"), "name: Flow\nsteps:\n  - id: check\n    run: \"true\"\n  - agent: developer\n");
        await _world.StartAsync();
        await Fixture.Engine.RunSettings.SetRunningCapAsync(1, Token);
        await _world.WorkingAsync("Working");
        ThreadId queued = await _world.StartAsync(new ScratchpadSource(), "Later", new Placement(WorkspaceKind.Scratchpad, null), "workflow:flow");
        _world.Stored(queued).ShouldBe("queued");
        await Fixture.CloseAsync();

        await _world.StartAsync();
        _world.Stored(queued).ShouldBe("queued");
        await Threads.ResumeQueueAsync(Token);

        await using ThreadView view = Fixture.Observe(queued);
        await view.WaitForAsync(seen => seen.Approval is not null);
    }

    [Fact]
    public async Task Three_queued_and_a_cap_of_two_start_two_once_resumed()
    {
        await _world.StartAsync();
        await _world.WorkingAsync("One");
        await _world.WorkingAsync("Two");
        List<ThreadId> queued = [];
        foreach (string text in (string[])["A", "B", "C"])
        {
            queued.Add(await Fixture.StartThreadAsync(text));
            _time.Advance(TimeSpan.FromSeconds(1));
        }

        await Fixture.CloseAsync();
        TurnGate first = _world.HoldNextTurn();
        TurnGate second = _world.HoldNextTurn();

        await _world.StartAsync();
        await Threads.ResumeQueueAsync(Token);

        await QueueWorld.WithinAsync(first.Reached, "a turn");
        await QueueWorld.WithinAsync(second.Reached, "a turn");
        queued.Select(_world.Stored).ShouldBe(["working", "working", "queued"]);
    }

    [Fact]
    public async Task A_crash_leaves_the_queue_as_it_was_and_once_resumed_it_starts_with_a_baseline_and_its_own_message()
    {
        await _world.StartAsync();
        (string project, _) = await _world.ProjectAsync();
        await _world.WorkingAsync("One");
        await _world.WorkingAsync("Two");
        ThreadId thread = await _world.StartAsync(new ProjectSource(project), "The task", new Placement(WorkspaceKind.Worktree, "develop"));
        TurnGate begun = _world.HoldNextTurn();

        await Fixture.StartAfterAKillAsync();
        await Threads.ResumeQueueAsync(Token);

        await QueueWorld.WithinAsync(begun.Reached, "the turn");
        Fixture.Provider.Requests[^1].UserMessage.ShouldEndWith("The task");
        Fixture.Provider.Requests[^1].WorkingDirectory.ShouldBe(Fixture.Paths.WorktreeDirectory(project, thread.Value));
        Fixture.Column($"SELECT kind FROM git_snapshot WHERE thread_id = '{thread.Value}' ORDER BY n").First().ShouldBe("baseline");
        _world.Events(thread).Take(5).ShouldBe(["workspace", "message", "state_changed draft>queued", "state_changed queued>working", "step_started"]);
    }

    [Fact]
    public async Task A_queued_workflow_begins_its_first_step_once_resumed_after_a_restart()
    {
        WorkflowFiles.Agent(_world.HomeRoot, "developer", "  summary: { type: text }\n");
        WorkflowFiles.Write(Path.Combine(_world.HomeRoot, "workflows", "flow.yml"), """
            name: Flow
            steps:
              - agent: developer
            """);
        await _world.StartAsync();
        await _world.WorkingAsync("One");
        await _world.WorkingAsync("Two");
        ThreadId thread = await _world.StartAsync(new ScratchpadSource(), "The task", new Placement(WorkspaceKind.Scratchpad, null), "workflow:flow");
        await Fixture.CloseAsync();
        Fixture.Provider.Enqueue(FakeTurn.Returning("""{"summary":"Made it."}"""));

        await _world.StartAsync();
        await Threads.ResumeQueueAsync(Token);

        await _world.StateAsync(thread, ThreadState.Done);
        Fixture.Provider.Requests[^1].UserMessage.ShouldContain("The task");
        _world.StepsStarted(thread).ShouldBe(1);
    }

    [Fact]
    public async Task A_queued_workflow_already_past_an_if_begins_at_the_step_after_it_once_resumed_after_a_restart()
    {
        WorkflowFiles.Agent(_world.HomeRoot, "developer", "  summary: { type: text }\n");
        WorkflowFiles.Agent(_world.HomeRoot, "reviewer", "  summary: { type: text }\n");
        WorkflowFiles.Write(Path.Combine(_world.HomeRoot, "workflows", "flow.yml"), """
            name: Flow
            steps:
              - if: reviewer.summary == "never"
                steps:
                  - agent: developer
              - agent: reviewer
            """);
        await _world.StartAsync();
        await _world.WorkingAsync("One");
        await _world.WorkingAsync("Two");
        ThreadId thread = await _world.StartAsync(new ScratchpadSource(), "The task", new Placement(WorkspaceKind.Scratchpad, null), "workflow:flow");
        List<string> queued = _world.Events(thread);
        queued.ShouldBe(["message", "state_changed draft>queued", "condition", "skipped"]);
        await Fixture.CloseAsync();
        Fixture.Provider.Enqueue(FakeTurn.Returning("""{"summary":"Read it."}"""));

        await _world.StartAsync();
        await Threads.ResumeQueueAsync(Token);

        await _world.StateAsync(thread, ThreadState.Done);

        // The condition was judged as the thread was made, and is not judged, or stored, again.
        List<string> after = _world.Events(thread);
        after.Take(queued.Count).ShouldBe(queued);
        after.Count(kind => kind == "condition").ShouldBe(1);
        Fixture.Column($"SELECT json_extract(payload_json, '$.step') FROM event WHERE thread_id = '{thread.Value}' AND kind = 'step_started'").ShouldBe(["reviewer"]);
    }

    // --- AC-7

    [Fact]
    public async Task Deleting_a_queued_thread_removes_it_its_place_and_its_worktree_as_chosen()
    {
        await _world.StartAsync();
        (string project, _) = await _world.ProjectAsync();
        ThreadId first = await _world.WorkingAsync("One");
        await _world.WorkingAsync("Two");
        ThreadId thread = await _world.StartAsync(new ProjectSource(project), "The task", new Placement(WorkspaceKind.Worktree, "main"));
        ThreadId behind = await Fixture.StartThreadAsync("Behind");

        await Threads.DeleteAsync(thread, WorkspaceRemoval.Remove, Token);

        Fixture.Column($"SELECT count(*) FROM thread WHERE id = '{thread.Value}'").ShouldBe(["0"]);
        Fixture.Git.Worktrees.ShouldBeEmpty();
        Directory.Exists(Fixture.Paths.WorktreeDirectory(project, thread.Value)).ShouldBeFalse();
        TurnGate begun = _world.HoldNextTurn();
        await _world.EndAsync(first);
        await QueueWorld.WithinAsync(begun.Reached, "the turn");
        _world.Stored(behind).ShouldBe("working");
    }

    [Fact]
    public async Task A_message_a_retry_and_a_pause_do_nothing_to_a_queued_thread()
    {
        await _world.StartAsync();
        await _world.WorkingAsync("One");
        await _world.WorkingAsync("Two");
        ThreadId thread = await Fixture.StartThreadAsync("The task");

        (await Threads.SendAsync(thread, "And this", Token)).ShouldBe(SendBlock.Queued);
        (await Threads.RetryAsync(thread, "note", Token)).ShouldBe(SendBlock.Queued);
        await Threads.PauseAsync(thread, Token);
        await Threads.StopAsync(thread, Token);

        _world.Stored(thread).ShouldBe("queued");
        _world.Events(thread).ShouldBe(["message", "state_changed draft>queued"]);
    }

    [Fact]
    public async Task A_queued_thread_is_refused_a_commit_a_push_and_a_pull_request_as_a_working_one_is()
    {
        await _world.StartAsync();
        (string project, _) = await _world.ProjectAsync();
        await _world.WorkingAsync("One");
        await _world.WorkingAsync("Two");
        ThreadId thread = await _world.StartAsync(new ProjectSource(project), "The task", new Placement(WorkspaceKind.Worktree, "main"));
        string id = new('a', 40);

        (await Fixture.Engine.Commits.ReadStateAsync(thread, Token)).Unavailable.ShouldBe(CommitUnavailable.ThreadWorking);
        (await Fixture.Engine.Commits.CommitAsync(new CommitRequest(thread, id, "m"), Token)).ShouldBe(new CommitRefused(CommitRefusal.Unavailable, Unavailable: CommitUnavailable.ThreadWorking));
        (await Fixture.Engine.Commits.PushAsync(new PushRequest(thread, id), Token)).ShouldBe(new PushRefused(PushRefusal.ThreadWorking));
        (await Fixture.Engine.PullRequests.OpenAsync(new OpenPullRequestRequest(thread, new PullRequestEdit("T", "B", Draft: false)), Token))
            .ShouldBe(new PullRequestRefused(PullRequestRefusal.ThreadWorking));
    }

    // --- AC-17

    [Fact]
    public async Task The_queue_logs_ids_codes_and_counts_only()
    {
        await _world.StartAsync();
        (_, string folder) = await _world.ProjectAsync();
        ThreadId first = await _world.WorkingAsync("One");
        await _world.WorkingAsync("Two");
        ThreadId loop = await Fixture.StartThreadAsync("Canary title 77e1");
        ThreadId now = await Fixture.StartThreadAsync("Canary title 77e1");
        TurnGate begunNow = _world.HoldNextTurn();
        await Threads.StartNowAsync(now, Token);
        await QueueWorld.WithinAsync(begunNow.Reached, "the turn");
        begunNow.Release();
        await _world.StateAsync(now, ThreadState.Done);
        Fixture.Secrets.Problem = Contracts.Common.SecretStoreProblem.Locked;
        int passes = _world.Passes;
        await _world.EndAsync(first);
        await _world.PassAsync(passes + 1);
        Fixture.Secrets.Problem = Contracts.Common.SecretStoreProblem.None;
        TurnGate begun = _world.HoldNextTurn();
        await Fixture.Engine.RunSettings.SetRunningCapAsync(3, Token);
        await QueueWorld.WithinAsync(begun.Reached, "the turn");
        await Fixture.CloseAsync();

        string log = string.Concat(Directory.EnumerateFiles(Fixture.LogDirectory, "*", SearchOption.AllDirectories).Select(File.ReadAllText));
        string[] lines = log.Split('\n');
        Logged("waits for a slot", $"\"QueuedThreadId\":\"{loop.Value}\"");
        Logged("begins (Start now", $"\"QueuedThreadId\":\"{now.Value}\",\"ByUser\":true");
        Logged("begins (Start now", $"\"QueuedThreadId\":\"{loop.Value}\",\"ByUser\":false");
        Logged("cannot begin yet", $"\"QueuedThreadId\":\"{loop.Value}\",\"Block\":\"SecretStoreLocked\"");
        Logged("The running cap is now", "\"Cap\":3");
        log.ShouldNotContain("Canary title");
        log.ShouldNotContain(folder);

        void Logged(string message, string values) =>
            lines.ShouldContain(line => line.Contains(message, StringComparison.Ordinal) && line.Contains(values, StringComparison.Ordinal), message);
    }
}
