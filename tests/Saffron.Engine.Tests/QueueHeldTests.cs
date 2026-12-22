using Saffron.Contracts.Common;
using Saffron.Contracts.Providers;
using Saffron.Contracts.Threads;
using Saffron.Core.Providers;
using Saffron.Core.Secrets;
using Saffron.Core.Storage;
using Saffron.Engine.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Engine.Tests;

/// <summary>
/// Feature 0037, AC-4 (ADR 0077 points 2 and 7): what stops a queued thread from beginning, whom else it stops, and what lets it go:
/// the check in a worktree, a keychain unlocked outside Saffron, a begin that was not written.
/// </summary>
public sealed class QueueHeldTests : IAsyncDisposable
{
    private static readonly PreflightResult NotCheckedInAWorktree = new(Passed: true, Code: null, WorktreeIsolationChecked: false);
    private static readonly PreflightResult CheckedInAWorktree = new(Passed: true, Code: null, WorktreeIsolationChecked: true);

    private readonly QueueWorld _world = new();

    private static CancellationToken Token => QueueWorld.Token;

    private EngineFixture Fixture => _world.Fixture;

    private IThreadService Threads => _world.Threads;

    public ValueTask DisposeAsync() => _world.DisposeAsync();

    // --- The check in a worktree

    [Fact]
    public async Task A_thread_whose_check_in_a_worktree_cannot_be_made_is_passed_over_and_those_behind_it_begin()
    {
        (ThreadId first, ThreadId second, string project) = await FullAsync();
        ThreadId older = await WorktreeAsync(project);
        ThreadId younger = await WorktreeAsync(project);
        ThreadId behind = await _world.QueuedAsync("Behind");
        await GitGoneAsync();
        int checks = Fixture.Provider.Preflights.Count;
        TurnGate begun = _world.HoldNextTurn();

        await _world.EndAsync(first);
        await QueueWorld.WithinAsync(begun.Reached, "the turn of the thread behind");

        (_world.Stored(older), _world.Stored(younger), _world.Stored(behind)).ShouldBe(("queued", "queued", "working"));
        await BlockAsync(older, SendBlock.IsolationNotChecked);
        await BlockAsync(younger, SendBlock.IsolationNotChecked);

        // The check was asked for once, not once for each of them.
        Fixture.Provider.Preflights.Count.ShouldBe(checks + 1);

        // With a slot free, a new thread takes it, though the two are older.
        int passes = _world.Passes;
        await _world.EndAsync(second);
        await _world.PassAsync(passes + 1);
        ThreadId fresh = await _world.WorkingAsync("New");
        (_world.Stored(fresh), _world.Stored(older)).ShouldBe(("working", "queued"));
    }

    [Fact]
    public async Task Git_found_again_begins_the_threads_passed_over_for_it_oldest_first()
    {
        (ThreadId first, _, string project) = await FullAsync();
        ThreadId older = await WorktreeAsync(project);
        ThreadId younger = await WorktreeAsync(project);
        await GitGoneAsync();
        int passes = _world.Passes;
        await _world.EndAsync(first);
        await _world.PassAsync(passes + 1);
        (_world.Stored(older), _world.Stored(younger)).ShouldBe(("queued", "queued"));
        TurnGate begun = _world.HoldNextTurn();

        Fixture.Provider.PreflightResult = CheckedInAWorktree;
        await CheckGitAsync(available: true);

        await QueueWorld.WithinAsync(begun.Reached, "the older's turn");
        (_world.Stored(older), _world.Stored(younger)).ShouldBe(("working", "queued"));
        await BlockAsync(younger, SendBlock.None);
    }

    [Fact]
    public async Task A_thread_passed_over_is_tried_again_when_a_slot_is_freed()
    {
        // Nothing in the settings says that the check would pass now: only trying tells.
        (ThreadId first, ThreadId second, string project) = await FullAsync();
        ThreadId thread = await WorktreeAsync(project);
        await GitGoneAsync();
        System.Threading.Tasks.Task quiet = _world.QuietAsync(_world.Passes + 1);
        await _world.EndAsync(first);
        await quiet;
        _world.Stored(thread).ShouldBe("queued");
        Fixture.Provider.PreflightResult = CheckedInAWorktree;
        TurnGate begun = _world.HoldNextTurn();

        await _world.EndAsync(second);

        await QueueWorld.WithinAsync(begun.Reached, "the turn");
        _world.Stored(thread).ShouldBe("working");
    }

    [Fact]
    public async Task Once_nobody_is_passed_over_any_more_the_next_worktree_thread_is_checked_not_put_aside()
    {
        // The re-review of stream A, 1: what the last pass put aside for must not outlive the thread it was put aside for.
        await _world.StartAsync();
        (string project, _) = await _world.ProjectAsync();
        await CapAsync(1);
        ThreadId one = await _world.WorkingAsync("One");
        ThreadId older = await WorktreeAsync(project);
        TurnGate pad = _world.HoldNextTurn();
        ThreadId scratchpad = await _world.QueuedAsync("Pad");
        ThreadId younger = await WorktreeAsync(project);
        await GitGoneAsync();
        await _world.EndAsync(one);
        await QueueWorld.WithinAsync(pad.Reached, "the Scratchpad thread's turn");
        await BlockAsync(older, SendBlock.IsolationNotChecked);
        int passes = _world.Passes;
        await Threads.DeleteAsync(older, Token);
        await _world.PassAsync(passes + 1);

        // Nothing in the settings says that the check would pass now: only trying tells.
        Fixture.Provider.PreflightResult = CheckedInAWorktree;
        TurnGate begun = _world.HoldNextTurn();
        pad.Release();
        await _world.StateAsync(scratchpad, ThreadState.Done);

        await QueueWorld.WithinAsync(begun.Reached, "the younger's turn");
        _world.Stored(younger).ShouldBe("working");
    }

    [Fact]
    public async Task A_worktree_thread_whose_first_step_is_saffrons_own_is_not_passed_over_with_the_others()
    {
        WorkflowFiles.Agent(_world.HomeRoot, "developer", "  summary: { type: text }\n");
        WorkflowFiles.Write(Path.Combine(_world.HomeRoot, "workflows", "flow.yml"), """
            name: Flow
            steps:
              - id: tests
                run: "touch ran.txt"
              - agent: developer
            """);
        (ThreadId first, _, string project) = await FullAsync();
        ThreadId needsTheCheck = await WorktreeAsync(project);
        ThreadId runsFirst = await _world.StartAsync(new ProjectSource(project), "A command first", new Placement(WorkspaceKind.Worktree, "main"), "workflow:flow");
        await GitGoneAsync();

        await _world.EndAsync(first);

        // It has begun: its command asks.
        await _world.StateAsync(runsFirst, ThreadState.NeedsYou);
        (_world.StepsStarted(runsFirst), _world.Stored(needsTheCheck)).ShouldBe((1, "queued"));
    }

    [Fact]
    public async Task With_nobody_behind_them_threads_passed_over_ask_for_the_check_once_in_a_pass()
    {
        (ThreadId first, _, string project) = await FullAsync();
        await WorktreeAsync(project);
        ThreadId younger = await WorktreeAsync(project);
        await GitGoneAsync();
        int checks = Fixture.Provider.Preflights.Count;
        Task quiet = _world.QuietAsync(_world.Passes + 1);

        await _world.EndAsync(first);
        await quiet;

        await BlockAsync(younger, SendBlock.IsolationNotChecked);
        Fixture.Provider.Preflights.Count.ShouldBe(checks + 1);
    }

    // --- A begin the store refused leaves the head waiting with slots free

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Start_now_of_a_head_the_store_refused_lets_those_behind_it_go(bool fails)
    {
        (ThreadId first, ThreadId second, string project) = await FullAsync();
        ThreadId head = await WorktreeAsync(project);
        ThreadId behind = await _world.QueuedAsync("Behind");
        int passes = _world.Passes;
        _world.Store.HoldWrite = command =>
            command.Ops.OfType<UpdateThreadState>().Any(op => op.ThreadId == head.Value) ? Task.FromException(new StoreWriteException("The test refused this write.")) : null;
        await _world.EndAsync(first);
        await _world.PassAsync(passes + 1);
        await _world.EndAsync(second);
        await _world.PassAsync(passes + 2);
        (_world.Stored(head), _world.Stored(behind)).ShouldBe(("queued", "queued"));
        _world.Store.HoldWrite = null;
        if (fails)
        {
            Directory.Delete(Fixture.Paths.WorktreeDirectory(project, head.Value), recursive: true);
        }

        TurnGate one = _world.HoldNextTurn();
        TurnGate two = _world.HoldNextTurn();
        (await Threads.StartNowAsync(head, Token)).ShouldBe(SendBlock.None);

        await QueueWorld.WithinAsync(one.Reached, "a turn");
        if (!fails)
        {
            await QueueWorld.WithinAsync(two.Reached, "the turn of the one behind");
        }

        await _world.StateAsync(behind, ThreadState.Working);
        _world.Stored(head).ShouldBe(fails ? "failed" : "working");
    }

    // --- A keychain unlocked outside Saffron

    [Fact]
    public async Task A_look_that_throws_is_logged_as_a_look_and_the_next_one_is_made()
    {
        ThreadId thread = await LockedAsync();
        Fixture.Secrets.HoldExists = () => throw new InvalidOperationException("not logged");

        await Fixture.Engine.LookAgainForQueueAsync();
        Fixture.Secrets.HoldExists = null;
        Fixture.Secrets.Problem = SecretStoreProblem.None;
        TurnGate begun = _world.HoldNextTurn();
        await Fixture.Engine.LookAgainForQueueAsync();

        await QueueWorld.WithinAsync(begun.Reached, "the turn");
        _world.Stored(thread).ShouldBe("working");
        await Fixture.CloseAsync();
        string log = string.Concat(Directory.EnumerateFiles(Fixture.LogDirectory).Select(File.ReadAllText));
        log.ShouldContain("The look for a queue the provider holds threw {ExceptionType}");
        log.ShouldContain("InvalidOperationException");
        log.ShouldNotContain("A pass of the queue threw");
        log.ShouldNotContain("not logged");
    }

    [Fact]
    public async Task A_keychain_unlocked_outside_saffron_lets_the_queue_go_when_the_window_gains_focus()
    {
        ThreadId thread = await LockedAsync();
        Fixture.Secrets.Problem = SecretStoreProblem.None;
        int asked = Fixture.Secrets.Prompts.Count;
        TurnGate begun = _world.HoldNextTurn();

        await Fixture.Engine.LookAgainForQueueAsync();

        await QueueWorld.WithinAsync(begun.Reached, "the turn");
        _world.Stored(thread).ShouldBe("working");
        Fixture.Secrets.Prompts.Skip(asked).ShouldAllBe(prompt => prompt == SecretPrompt.Never);
    }

    [Fact]
    public async Task The_look_is_made_only_while_the_provider_holds_the_queue()
    {
        await FullAsync();
        await _world.QueuedAsync("Waits for a slot");
        int looks = 0;
        Fixture.Secrets.HoldExists = () =>
        {
            looks++;
            return null;
        };

        await Fixture.Engine.LookAgainForQueueAsync();

        looks.ShouldBe(0);
    }

    [Fact]
    public async Task Two_looks_never_overlap_and_a_quit_does_not_wait_for_one()
    {
        ThreadId thread = await LockedAsync();
        TaskCompletionSource looking = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource never = new(TaskCreationOptions.RunContinuationsAsynchronously);
        int looks = 0;
        Fixture.Secrets.HoldExists = () =>
        {
            looks++;
            looking.TrySetResult();
            return never.Task;
        };

        _ = Fixture.Engine.LookAgainForQueueAsync();
        await QueueWorld.WithinAsync(looking.Task, "the look");
        await QueueWorld.WithinAsync(Fixture.Engine.LookAgainForQueueAsync(), "the second, which looks at nothing");

        looks.ShouldBe(1);
        await QueueWorld.WithinAsync(Fixture.CloseAsync(), "the quit");
        _world.Stored(thread).ShouldBe("queued");
    }

    [Fact]
    public async Task A_look_that_fails_is_not_the_last()
    {
        ThreadId thread = await LockedAsync();
        Fixture.Secrets.HoldExists = () => System.Threading.Tasks.Task.FromException(new TimeoutException());
        await Fixture.Engine.LookAgainForQueueAsync();
        Fixture.Secrets.HoldExists = null;
        Fixture.Secrets.Problem = SecretStoreProblem.None;
        TurnGate begun = _world.HoldNextTurn();

        await Fixture.Engine.LookAgainForQueueAsync();

        await QueueWorld.WithinAsync(begun.Reached, "the turn");
        _world.Stored(thread).ShouldBe("working");
    }

    // --- A pass that did not end as it should

    [Theory]
    [InlineData("refused")]
    [InlineData("threw")]
    public async Task After_a_begin_that_was_not_made_a_change_of_the_providers_makes_a_pass(string how)
    {
        (ThreadId first, _, _) = await FullAsync();
        ThreadId thread = await _world.QueuedAsync("Waits");
        if (how == "refused")
        {
            _world.Store.FailWrite = command => command.Ops.OfType<UpdateThreadState>().Any(op => op.ThreadId == thread.Value);
        }
        else
        {
            Fixture.Secrets.HoldExists = () =>
            {
                Fixture.Secrets.HoldExists = null;
                return System.Threading.Tasks.Task.FromException(new TimeoutException());
            };
        }

        int passes = _world.Passes;
        await _world.EndAsync(first);
        await _world.PassAsync(passes + 1);
        _world.Stored(thread).ShouldBe("queued");
        TurnGate begun = _world.HoldNextTurn();

        // Another credential that is refused, then taken: the card changes, and the queue was never held by it.
        Fixture.Secrets.Problem = SecretStoreProblem.Locked;
        await Fixture.Engine.Providers.RefreshAsync(Fixture.Provider.Id, mayPrompt: false, Token);
        await _world.PassAsync(passes + 2);
        Fixture.Secrets.Problem = SecretStoreProblem.None;
        await Fixture.Engine.Providers.RefreshAsync(Fixture.Provider.Id, mayPrompt: false, Token);

        await QueueWorld.WithinAsync(begun.Reached, "the turn");
        _world.Stored(thread).ShouldBe("working");
    }

    /// <summary>Two threads working, the cap, and a repository opened as a project.</summary>
    private async Task<(ThreadId First, ThreadId Second, string Project)> FullAsync()
    {
        await _world.StartAsync();
        (string project, _) = await _world.ProjectAsync();
        return (await _world.WorkingAsync("One"), await _world.WorkingAsync("Two"), project);
    }

    /// <summary>Sets the cap; a cap raised makes a pass, one lowered finds nothing to do and makes one too.</summary>
    private async Task CapAsync(int cap)
    {
        int before = _world.Passes;
        await Fixture.Engine.RunSettings.SetRunningCapAsync(cap, Token);
        await _world.PassAsync(before + 1);
    }

    private async Task<ThreadId> WorktreeAsync(string project)
    {
        int before = _world.Passes;
        ThreadId thread = await _world.StartAsync(new ProjectSource(project), "In a worktree", new Placement(WorkspaceKind.Worktree, "main"));
        _world.Stored(thread).ShouldBe("queued");
        await _world.PassAsync(before + 1);
        return thread;
    }

    /// <summary>Git is gone, and so is the check in a worktree that is made with it.</summary>
    private async Task GitGoneAsync()
    {
        await CheckGitAsync(available: false);
        Fixture.Provider.PreflightResult = NotCheckedInAWorktree;
        await Fixture.Engine.Providers.ResolveRuntimeAsync(Fixture.Provider.Id, Token);
    }

    /// <summary>"Check again" on the Git line, whose answer is only then what git is now, as the real one's is.</summary>
    private async Task CheckGitAsync(bool available)
    {
        TaskCompletionSource asked = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource answer = new(TaskCreationOptions.RunContinuationsAsynchronously);
        (Fixture.Git.ResolveStarted, Fixture.Git.ResolveWaitsFor) = (asked, answer.Task);
        Task<GitCard> check = Fixture.Engine.Providers.CheckGitAsync(findAgain: true, Token);
        await QueueWorld.WithinAsync(asked.Task, "the check of git");
        Fixture.Git.Available = available;
        answer.SetResult();
        await check;
    }

    /// <summary>A queue of one held by a locked keychain, a slot free; returns the thread.</summary>
    private async Task<ThreadId> LockedAsync()
    {
        (ThreadId first, _, _) = await FullAsync();
        ThreadId thread = await _world.QueuedAsync("Waits");
        Fixture.Secrets.Problem = SecretStoreProblem.Locked;
        int passes = _world.Passes;
        await _world.EndAsync(first);

        // The pass that finds it, and the one for the change it found.
        await _world.PassAsync(passes + 2);
        _world.Stored(thread).ShouldBe("queued");
        return thread;
    }

    private async Task BlockAsync(ThreadId thread, SendBlock block)
    {
        await using ThreadView view = Fixture.Observe(thread);
        await view.WaitForAsync(seen => seen.Composer is { Block: SendBlock.Queued } composer && composer.QueueBlock == block);
    }
}
