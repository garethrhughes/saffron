using Saffron.Contracts.Providers;
using Saffron.Contracts.Threads;
using Saffron.Contracts.Workspace;
using Saffron.Core.Git;
using Saffron.Core.Providers;
using Saffron.Engine.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Engine.Tests;

/// <summary>
/// Feature 0004, section 7.4 (D-29): a New worktree thread needs a passed preflight whose canary included the worktree
/// run. When the stored pass lacks it, the preflight runs again before the turn, and the send is refused with
/// <see cref="SendBlock.IsolationNotChecked"/> if it still cannot check it.
/// </summary>
public sealed class WorktreeIsolationTests : IAsyncDisposable
{
    private static readonly ProviderId Fake = new("fake");
    private static readonly PreflightResult PassedWithoutWorktree = new(Passed: true, Code: null, WorktreeIsolationChecked: false);
    private static readonly PreflightResult PassedWithWorktree = new(Passed: true, Code: null, WorktreeIsolationChecked: true);

    private readonly EngineFixture _fixture = new();
    private string _folder = string.Empty;
    private string _projectId = string.Empty;

    public ValueTask DisposeAsync() => _fixture.DisposeAsync();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private IThreadService Threads => _fixture.Engine.Threads;

    [Fact]
    public async Task A_worktree_thread_runs_the_preflight_again_when_isolation_was_not_checked()
    {
        _fixture.Provider.PreflightResult = PassedWithoutWorktree;
        await StartWithRepositoryAsync();
        _fixture.Provider.PreflightResult = PassedWithWorktree;

        StartThreadResult result = await Threads.StartAsync(new ProjectSource(_projectId), "Hello", new Placement(WorkspaceKind.Worktree, "main"), Token);

        result.ShouldBeOfType<ThreadStarted>();
        _fixture.Provider.Preflights.Count.ShouldBe(2);
    }

    [Fact]
    public async Task A_worktree_thread_is_refused_when_the_preflight_still_cannot_check_isolation()
    {
        _fixture.Provider.PreflightResult = PassedWithoutWorktree;
        await StartWithRepositoryAsync();

        StartThreadResult result = await Threads.StartAsync(new ProjectSource(_projectId), "Hello", new Placement(WorkspaceKind.Worktree, "main"), Token);

        result.ShouldBe(new ThreadRefused(SendBlock.IsolationNotChecked));
        _fixture.Git.Calls.ShouldNotContain("add");
        _fixture.Provider.Preflights.Count.ShouldBe(2);
    }

    /// <summary>Feature 0017 (ADR 0060): an allowed stray file whose run included the worktree run counts as that check.</summary>
    [Fact]
    public async Task An_allowed_stray_file_whose_canary_ran_the_worktree_run_needs_no_second_preflight()
    {
        _fixture.Provider.PreflightResult = new PreflightResult(
            Passed: false, FakeProvider.UnexpectedFileCode, WorktreeIsolationChecked: true, PreflightStrayFiles.Of(["repo/x"]));
        await StartWithRepositoryAsync();
        await _fixture.Engine.Providers.AllowUnexpectedFileAsync(Fake, PreflightStrayFiles.Of(["repo/x"]).Fingerprint, Token);

        StartThreadResult result = await Threads.StartAsync(new ProjectSource(_projectId), "Hello", new Placement(WorkspaceKind.Worktree, "main"), Token);

        result.ShouldBeOfType<ThreadStarted>();
        _fixture.Provider.Preflights.Count.ShouldBe(1);
    }

    [Fact]
    public async Task A_checkout_thread_does_not_need_the_worktree_check()
    {
        _fixture.Provider.PreflightResult = PassedWithoutWorktree;
        await StartWithRepositoryAsync();

        StartThreadResult result = await Threads.StartAsync(new ProjectSource(_projectId), "Hello", new Placement(WorkspaceKind.Checkout, null), Token);

        result.ShouldBeOfType<ThreadStarted>();
        _fixture.Provider.Preflights.Count.ShouldBe(1);
    }

    [Fact]
    public async Task A_checked_worktree_thread_starts_without_another_preflight()
    {
        _fixture.Provider.PreflightResult = PassedWithWorktree;
        await StartWithRepositoryAsync();

        StartThreadResult result = await Threads.StartAsync(new ProjectSource(_projectId), "Hello", new Placement(WorkspaceKind.Worktree, "main"), Token);

        result.ShouldBeOfType<ThreadStarted>();
        _fixture.Provider.Preflights.Count.ShouldBe(1);
    }

    [Fact]
    public async Task A_send_to_a_worktree_thread_is_refused_once_a_new_preflight_could_not_check_isolation()
    {
        _fixture.Provider.PreflightResult = PassedWithWorktree;
        await StartWithRepositoryAsync();
        ThreadId thread = await RunAsync(new Placement(WorkspaceKind.Worktree, "main"));
        _fixture.Provider.PreflightResult = PassedWithoutWorktree;
        await _fixture.Engine.Providers.ResolveRuntimeAsync(Fake, Token);
        int before = _fixture.Provider.Preflights.Count;

        (await Threads.SendAsync(thread, "More", Token)).ShouldBe(SendBlock.IsolationNotChecked);

        _fixture.Provider.Preflights.Count.ShouldBe(before + 1);
        _fixture.Provider.Requests.Count.ShouldBe(1);
    }

    [Fact]
    public async Task A_send_to_a_checkout_thread_is_not_refused_for_the_worktree_check()
    {
        _fixture.Provider.PreflightResult = PassedWithWorktree;
        await StartWithRepositoryAsync();
        ThreadId thread = await RunAsync(new Placement(WorkspaceKind.Checkout, null));
        _fixture.Provider.PreflightResult = PassedWithoutWorktree;
        await _fixture.Engine.Providers.ResolveRuntimeAsync(Fake, Token);

        (await Threads.SendAsync(thread, "More", Token)).ShouldBe(SendBlock.None);
    }

    [Fact]
    public async Task A_rerun_that_fails_refuses_the_send_as_the_runtime_not_trusted()
    {
        _fixture.Provider.PreflightResult = PassedWithoutWorktree;
        await StartWithRepositoryAsync();
        _fixture.Provider.PreflightResult = new PreflightResult(Passed: false, "preflight_isolation_hook");

        StartThreadResult result = await Threads.StartAsync(new ProjectSource(_projectId), "Hello", new Placement(WorkspaceKind.Worktree, "main"), Token);

        result.ShouldBe(new ThreadRefused(SendBlock.RuntimeNotTrusted));
        _fixture.Git.Calls.ShouldNotContain("add");
    }

    [Fact]
    public async Task A_caller_that_asks_again_the_moment_it_is_answered_gets_a_preflight_of_its_own()
    {
        // Feature 0005, X2d-I1; review R7. A preflight's callers are told only once the run is off the service, and they
        // are told on the thread that ended it. So the second start below, made from the first one's continuation, is
        // made at the very moment the first is answered: it must not be judged on the run that has just ended.
        _fixture.Provider.PreflightResult = PassedWithoutWorktree;
        await StartWithRepositoryAsync();
        TaskCompletionSource<StartThreadResult> second = new(TaskCreationOptions.RunContinuationsAsynchronously);

        Task<StartThreadResult> first = Threads.StartAsync(new ProjectSource(_projectId), "Hello", new Placement(WorkspaceKind.Worktree, "main"), CancellationToken.None);
        _ = first.ContinueWith(
            _ => Threads.StartAsync(new ProjectSource(_projectId), "Hello again", new Placement(WorkspaceKind.Worktree, "main"), CancellationToken.None)
                .ContinueWith(asked => second.TrySetResult(asked.Result), CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default),
            CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);

        (await first.WaitAsync(TimeSpan.FromSeconds(20), Token)).ShouldBe(new ThreadRefused(SendBlock.IsolationNotChecked));
        (await second.Task.WaitAsync(TimeSpan.FromSeconds(20), Token)).ShouldBe(new ThreadRefused(SendBlock.IsolationNotChecked));

        // One at start, one for each of the two starts.
        _fixture.Provider.Preflights.Count.ShouldBe(3);
    }

    [Fact]
    public async Task Git_is_found_before_the_first_preflight_so_its_canary_can_make_a_worktree()
    {
        bool gitResolvedFirst = false;
        _fixture.Provider.PreflightStarted = () => gitResolvedFirst = _fixture.Git.Calls.Contains("resolve");

        await _fixture.StartAsync();

        _fixture.Provider.Preflights.Count.ShouldBe(1);
        gitResolvedFirst.ShouldBeTrue();
    }

    private async Task StartWithRepositoryAsync()
    {
        await _fixture.StartAsync();
        _folder = Path.Combine(_fixture.Root, "projects", "saffron-project");
        Directory.CreateDirectory(_folder);
        string common = Path.Combine(_folder, ".git");
        _fixture.Git.AddRepository(_folder, new RepositoryFacts(_folder, common, common, string.Empty, "main", null), [new BaseBranch("main", false)]);
        _projectId = ((ProjectAdded)await _fixture.Engine.Workspace.AddProjectAsync(_folder, Token)).ProjectId;
    }

    private async Task<ThreadId> RunAsync(Placement placement)
    {
        StartThreadResult result = await Threads.StartAsync(new ProjectSource(_projectId), "Hello", placement, Token);
        ThreadId thread = result.ShouldBeOfType<ThreadStarted>().Id;
        await using ThreadView view = _fixture.Observe(thread);
        await view.WaitForStateAsync(ThreadState.Done);
        return thread;
    }
}
