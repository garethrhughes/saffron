using Microsoft.Extensions.Logging.Abstractions;
using Saffron.Contracts.Hosting;
using Saffron.Contracts.Threads;
using Saffron.Contracts.Workspace;
using Saffron.Core.Commands;
using Saffron.Core.Git;
using Saffron.Core.Hosting;
using Saffron.Core.Storage;
using Saffron.Core.Threads;
using Saffron.Engine.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Engine.Tests;

/// <summary>
/// ADR 0081, point 10: which threads keep the repositories their commands make, and when what is known of them is asked for
/// and forgotten. What the sandbox does with it is tested in <c>Saffron.Sandbox.Tests</c>.
/// </summary>
public sealed class OwnRepositoriesTests : IAsyncDisposable
{
    private const string Thread = "01HZX5T7Q0000000000000000A";

    private readonly EngineFixture _fixture = new();

    public OwnRepositoriesTests()
    {
        _fixture.HomeDirectory = Path.Combine(_fixture.Root, "home");
        string root = Path.Combine(_fixture.HomeDirectory, AppIdentity.GlobalFolderName);
        WorkflowFiles.Agent(root, "developer", "  summary: { type: text }\n");
        WorkflowFiles.Write(Path.Combine(root, "workflows", "flow.yml"), "name: Checked\nsteps:\n  - agent: developer\n  - id: one\n    run: \"exit 0\"\n  - id: two\n    run: \"exit 0\"\n");
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public ValueTask DisposeAsync() => _fixture.DisposeAsync();

    [Theory]
    [InlineData(null, null, true)]
    [InlineData(WorkspaceKind.Worktree, "/data/worktrees/p/" + Thread, true)]
    [InlineData(WorkspaceKind.Worktree, "/data/worktrees/p/" + Thread + "/", true)]
    [InlineData(WorkspaceKind.Worktree, "/data/worktrees/p/" + Thread + "/src/app", false)]
    [InlineData(WorkspaceKind.Worktree, "/somewhere/else", false)]
    [InlineData(WorkspaceKind.Checkout, "/home/u/project", false)]
    [InlineData(WorkspaceKind.Checkout, "/home/u/" + Thread, false)]
    public void Only_a_scratchpad_thread_and_one_in_its_whole_worktree_keep_them(WorkspaceKind? kind, string? folder, bool keeps)
    {
        WorkspaceRecord? workspace = kind is WorkspaceKind given ? new(Thread, given, folder!, null, null, null, null, null, null, DateTimeOffset.UnixEpoch) : null;
        ThreadEntry entry = new(Thread, "T", DateTimeOffset.UnixEpoch, new RunSlots(() => 1)) { Workspace = workspace };

        ThreadEngine.KeepsRepositories(entry).ShouldBe(keeps);
    }

    [Fact]
    public async Task A_threads_commands_share_one_memory_and_another_thread_has_its_own()
    {
        await _fixture.StartAsync();

        await RunFlowAsync(new ScratchpadSource(), new Placement(WorkspaceKind.Scratchpad, null));
        await RunFlowAsync(new ScratchpadSource(), new Placement(WorkspaceKind.Scratchpad, null));

        ThreadRepositories?[] given = [.. Commands().Select(policy => policy.Repositories)];
        given.Length.ShouldBe(4);
        given.ShouldAllBe(memory => memory != null);
        (given[0] == given[1], given[2] == given[3], given[0] == given[2]).ShouldBe((true, true, false));
        _fixture.CommandSandbox.RepositoryEvents.ShouldNotContain("self-test");
    }

    [Fact]
    public async Task A_my_checkout_threads_commands_are_given_none()
    {
        await _fixture.StartAsync();
        string project = Directory.CreateDirectory(Path.Combine(_fixture.Root, "projects", "own")).FullName;
        string projectId = ((ProjectAdded)await _fixture.Engine.Workspace.AddProjectAsync(project, Token)).ProjectId;

        await RunFlowAsync(new ProjectSource(projectId), new Placement(WorkspaceKind.Checkout, null));

        Commands().Count.ShouldBe(2);
        Commands().ShouldAllBe(policy => policy.Repositories == null);
    }

    [Fact]
    public async Task No_command_runs_where_the_checkouts_repository_keeps_its_references_elsewhere()
    {
        // Point 11: the thread has no repository of its own then, and the project may be a subfolder of it, where no look at the folder finds the settings.
        await _fixture.StartAsync();
        string project = Directory.CreateDirectory(Path.Combine(_fixture.Root, "projects", "own")).FullName;
        _fixture.Git.NotUsable[project] = new NotUsable(WorktreeUnavailable.RepositoryUnsupported, ReferenceStorage.ElsewhereCode);
        string projectId = ((ProjectAdded)await _fixture.Engine.Workspace.AddProjectAsync(project, Token)).ProjectId;
        _fixture.Provider.Enqueue(FakeTurn.Returning("""{"summary":"Made it."}"""));

        ThreadId thread = (await _fixture.Engine.Threads.StartAsync(new ProjectSource(projectId), "Make the tests pass", new Placement(WorkspaceKind.Checkout, null), "workflow:flow", Token))
            .ShouldBeOfType<ThreadStarted>().Id;
        await using ThreadView view = _fixture.Observe(thread);
        await view.WaitForAsync(seen => seen.Approval is not null);
        await _fixture.Engine.Threads.AnswerAsync(thread, view.Approval!.RequestSeq, ApprovalAnswer.AllowOnce, note: null, Token);
        await view.WaitForStateAsync(ThreadState.Failed);

        Commands().ShouldBeEmpty();
        view.Items.OfType<ToolCallItem>().Last().Tail.ShouldBe(SandboxMessages.For(SandboxReasons.ReferencesElsewhere));
    }

    [Theory]
    [InlineData("exit 0", "ended by itself")]
    [InlineData("exit 3", "ended by itself")]
    [InlineData("kill -9 $PPID; kill -9 $$", "ended otherwise")]
    public async Task The_memory_is_told_how_a_command_ended(string command, string told)
    {
        FakeCommandSandbox sandbox = new();
        CommandRunner runner = new(sandbox, NullLogger.Instance);

        await runner.RunAsync(Policy(runner), command, _fixture.Root, Patience.Limit, null, Token);

        sandbox.RepositoryEvents.ShouldBe(["started", told]);
    }

    [Fact]
    public async Task A_command_out_of_time_or_refused_ended_otherwise()
    {
        FakeCommandSandbox sandbox = new();
        CommandRunner runner = new(sandbox, NullLogger.Instance);
        (await runner.RunAsync(Policy(runner), "exec sleep infinity", _fixture.Root, TimeSpan.FromMilliseconds(50), null, Token)).TimedOut.ShouldBeTrue();
        sandbox.FailNextStart = SandboxReasons.StartFailed;
        await runner.RunAsync(Policy(runner), "exit 0", _fixture.Root, Patience.Limit, null, Token);

        sandbox.RepositoryEvents.ShouldBe(["started", "ended otherwise", "started", "ended otherwise"]);
    }

    [Fact]
    public async Task A_stopped_command_ended_otherwise()
    {
        FakeCommandSandbox sandbox = new();
        CommandRunner runner = new(sandbox, NullLogger.Instance);
        using CancellationTokenSource stop = CancellationTokenSource.CreateLinkedTokenSource(Token);

        await Should.ThrowAsync<OperationCanceledException>(() =>
            runner.RunAsync(Policy(runner), "echo here; exec sleep infinity", _fixture.Root, Patience.Limit, _ => stop.Cancel(), stop.Token));

        sandbox.RepositoryEvents.ShouldBe(["started", "ended otherwise"]);
    }

    [Fact]
    public async Task The_memory_is_told_before_the_folder_is_let_go()
    {
        // The second waits for the folder while the first runs, by the runner's own signal; it starts only after the first was told.
        FakeCommandSandbox sandbox = new();
        EngineSignals signals = new();
        CommandRunner runner = new(sandbox, NullLogger.Instance, signals);
        string stop = Path.Combine(_fixture.Root, "stop");
        NamedPipe.Make(stop);
        TaskCompletionSource<Task<int>> first = new(TaskCreationOptions.RunContinuationsAsynchronously);
        sandbox.NextProgram = first;
        Task<CommandResult> holding = runner.RunAsync(Policy(runner), $"read line < '{stop}'", _fixture.Root, Patience.Limit, null, Token);
        await first.Task.WaitAsync(Patience.Limit, Token);
        TaskCompletionSource queued = new(TaskCreationOptions.RunContinuationsAsynchronously);
        signals.FolderQueued = () => queued.TrySetResult();
        Task<CommandResult> waiting = runner.RunAsync(Policy(runner), "exit 0", _fixture.Root, Patience.Limit, null, Token);
        await queued.Task.WaitAsync(Patience.Limit, Token);

        await NamedPipe.WriteAsync(stop, "stop\n", Token);
        await Task.WhenAll(holding, waiting).WaitAsync(Patience.Limit, Token);

        sandbox.RepositoryEvents.ShouldBe(["started", "ended by itself", "started", "ended by itself"]);
    }

    private SandboxPolicy Policy(CommandRunner runner) =>
        new(_fixture.Root, [], [], new Dictionary<string, string> { ["PATH"] = "/usr/bin:/bin" }) { Repositories = runner.NewRepositories() };

    private List<SandboxPolicy> Commands() =>
        [.. _fixture.CommandSandbox.Started.Where(policy => !policy.WorkingDirectory.EndsWith("sandbox-check", StringComparison.Ordinal))];

    private async Task RunFlowAsync(ThreadSource source, Placement placement)
    {
        _fixture.Provider.Enqueue(FakeTurn.Returning("""{"summary":"Made it."}"""));
        StartThreadResult result = await _fixture.Engine.Threads.StartAsync(source, "Make the tests pass", placement, "workflow:flow", Token);
        ThreadId thread = result.ShouldBeOfType<ThreadStarted>().Id;
        await using ThreadView view = _fixture.Observe(thread);
        while (true)
        {
            await view.WaitWhileAtWorkAsync(seen => seen.Approval is not null || (seen.Header?.State == ThreadState.Done && seen.Approval is null));
            if (view.Approval is not ApprovalCard card)
            {
                return;
            }

            (await _fixture.Engine.Threads.AnswerAsync(thread, card.RequestSeq, ApprovalAnswer.AllowOnce, note: null, Token)).ShouldBe(AnswerResult.Accepted);
            await view.WaitForAsync(seen => seen.Approval?.RequestSeq != card.RequestSeq);
        }
    }
}
