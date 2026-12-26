using Saffron.Contracts.Hosting;
using Saffron.Contracts.Providers;
using Saffron.Contracts.Shells;
using Saffron.Contracts.Threads;
using Saffron.Contracts.Workspace;
using Saffron.Core.Git;
using Saffron.Core.Providers;
using Saffron.Core.Shells;
using Saffron.Engine.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Engine.Tests.Shells;

/// <summary>Feature 0045 in the engine: a thread's folder for its shells, and shells beside deleting, quitting and agents' commands (AC-2, AC-2a, AC-5, AC-5a, AC-19, AC-21).</summary>
public sealed class ThreadShellsTests : IAsyncDisposable
{
    private static readonly ShellSize Size = new(80, 24);

    private readonly EngineFixture _fixture = new();
    private string _folder = string.Empty;
    private string _projectId = string.Empty;

    public ValueTask DisposeAsync() => _fixture.DisposeAsync();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private IUserShells Shells => _fixture.Engine.Shells;

    private Task<ShellOpenResult> TryOpenAsync(ThreadId thread) => Shells.OpenAsync(new ShellOpenRequest(thread, Size), Token);

    private async Task<FakeShellProcess> OpenAsync(ThreadId thread)
    {
        (await TryOpenAsync(thread)).ShouldBeOfType<ShellOpened>();
        return _fixture.ShellHost.Started[^1];
    }

    private async Task<ShellFolderFinding?> FindingAsync(ThreadId thread) => (await TryOpenAsync(thread)) is ShellFolderAsks asks ? asks.Question.Finding : null;

    private async Task<ShellRefusal> RefusedAsync(ThreadId thread) => (await TryOpenAsync(thread)).ShouldBeOfType<ShellRefused>().Reason;

    /// <summary>A project in the fake git, or one that is no repository.</summary>
    private async Task<ThreadId> InProjectAsync(WorkspaceKind kind, bool isRepository = true)
    {
        await _fixture.StartAsync();
        _folder = Path.Combine(_fixture.Root, "projects", "one");
        Directory.CreateDirectory(_folder);
        if (isRepository)
        {
            string git = Directory.CreateDirectory(Path.Combine(_folder, ".git")).FullName;
            _fixture.Git.AddRepository(_folder, new RepositoryFacts(_folder, git, git, string.Empty, "main", null), [new BaseBranch("main", false)]);
        }

        _projectId = ((ProjectAdded)await _fixture.Engine.Workspace.AddProjectAsync(_folder, Token)).ProjectId;
        StartThreadResult result = await _fixture.Engine.Threads.StartAsync(new ProjectSource(_projectId), "Hello", new Placement(kind, kind == WorkspaceKind.Worktree ? "main" : null), Token);
        ThreadId thread = result.ShouldBeOfType<ThreadStarted>().Id;
        await using ThreadView view = _fixture.Observe(thread);
        await view.WaitForStateAsync(ThreadState.Done);
        return thread;
    }

    private async Task<ThreadId> InScratchpadAsync()
    {
        await _fixture.StartAsync();
        return await _fixture.RunThreadAsync("Hello");
    }

    private string WorktreeOf(ThreadId thread) => _fixture.Paths.WorktreeDirectory(_projectId, thread.Value);

    [Fact]
    public async Task In_the_Scratchpad_it_is_the_threads_own_folder_and_any_repository_is_asked_about()
    {
        ThreadId thread = await InScratchpadAsync();
        string folder = _fixture.Paths.ScratchDirectory(thread.Value);
        (await OpenAsync(thread)).Start.Folder.ShouldBe(folder);
        Directory.CreateDirectory(Path.Combine(folder, ".git"));
        (await FindingAsync(thread)).ShouldBe(ShellFolderFinding.Repository);
        Directory.Delete(folder, recursive: true);
        (await RefusedAsync(thread)).ShouldBe(ShellRefusal.FolderGone);
        Directory.CreateSymbolicLink(folder, _fixture.Root);
        (await RefusedAsync(thread)).ShouldBe(ShellRefusal.FolderChanged);
    }

    [Fact]
    public async Task In_a_worktree_only_its_own_git_file_isnt_asked_about()
    {
        ThreadId thread = await InProjectAsync(WorkspaceKind.Worktree);
        string folder = WorktreeOf(thread);
        (await OpenAsync(thread)).Start.Folder.ShouldBe(folder);
        string link = Path.Combine(folder, ".git");
        File.WriteAllText(link, "gitdir: /somewhere/else\n");
        (await RefusedAsync(thread)).ShouldBe(ShellRefusal.FolderChanged);
        File.Delete(link);
        Directory.CreateDirectory(link);
        (await RefusedAsync(thread)).ShouldBe(ShellRefusal.FolderChanged);
        Directory.Delete(folder, recursive: true);
        (await RefusedAsync(thread)).ShouldBe(ShellRefusal.FolderGone);
    }

    [Fact]
    public async Task In_my_checkout_the_projects_own_repository_isnt_asked_about_and_another_one_is()
    {
        ThreadId thread = await InProjectAsync(WorkspaceKind.Checkout);
        (await OpenAsync(thread)).Start.Folder.ShouldBe(_folder);
        foreach (string name in new[] { "HEAD", "refs", "objects" })
        {
            Directory.CreateDirectory(Path.Combine(_folder, name));
        }

        (await FindingAsync(thread)).ShouldBe(ShellFolderFinding.Repository);
        Directory.Delete(Path.Combine(_folder, "HEAD"));
        Directory.Delete(Path.Combine(_folder, ".git"), recursive: true);
        Directory.CreateDirectory(Path.Combine(_folder, "other"));
        File.WriteAllText(Path.Combine(_folder, ".git"), "gitdir: other\n");
        (await FindingAsync(thread)).ShouldBe(ShellFolderFinding.Repository);
        _fixture.Files.Replace(_folder);
        (await RefusedAsync(thread)).ShouldBe(ShellRefusal.FolderChanged);
    }

    [Fact]
    public async Task A_repository_made_in_a_project_that_had_none_is_asked_about()
    {
        ThreadId thread = await InProjectAsync(WorkspaceKind.Checkout, isRepository: false);
        await OpenAsync(thread);
        Directory.CreateDirectory(Path.Combine(_folder, ".git"));
        (await FindingAsync(thread)).ShouldBe(ShellFolderFinding.Repository);
        _fixture.Files.Unreadable(Path.Combine(_folder, ".git"));
        (await FindingAsync(thread)).ShouldBe(ShellFolderFinding.CouldNotTell);
    }

    [Theory]
    [InlineData(WorkspaceRemoval.Remove)]
    [InlineData(WorkspaceRemoval.Keep)]
    public async Task Deleting_a_thread_ends_its_shells_before_any_folder_goes(WorkspaceRemoval removal)
    {
        ThreadId thread = await InProjectAsync(WorkspaceKind.Worktree);
        FakeShellProcess shell = await OpenAsync(thread);
        TaskCompletionSource mayEnd = new(TaskCreationOptions.RunContinuationsAsynchronously);
        shell.MayEnd = mayEnd.Task;
        Task<DeletionResult> deleting = _fixture.Engine.Threads.DeleteAsync(thread, removal, Token);
        await shell.Ending.WaitAsync(Token);
        (await RefusedAsync(thread)).ShouldBe(ShellRefusal.ThreadEnding);
        (deleting.IsCompleted, Directory.Exists(WorktreeOf(thread))).ShouldBe((false, true));
        mayEnd.SetResult();
        (await deleting).ShouldBe(DeletionResult.Done);
        Directory.Exists(WorktreeOf(thread)).ShouldBe(removal == WorkspaceRemoval.Keep);
        (await RefusedAsync(thread)).ShouldBe(ShellRefusal.ThreadNotFound);
        _fixture.ShellTerminals.Made[0].EndedFirst.ShouldBeTrue();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task What_couldnt_be_ended_keeps_the_folder_until_a_start_that_finds_nobody_in_it(bool isWorktree)
    {
        ThreadId thread = isWorktree ? await InProjectAsync(WorkspaceKind.Worktree) : await InScratchpadAsync();
        string folder = isWorktree ? WorktreeOf(thread) : _fixture.Paths.ScratchDirectory(thread.Value);
        (await OpenAsync(thread)).CantEnd = ["sudo"];
        (await _fixture.Engine.Threads.DeleteAsync(thread, WorkspaceRemoval.Remove, Token)).StillRunning.Names.ShouldBe(["sudo"]);
        _fixture.Column("SELECT count(*) FROM thread").ShouldBe(["0"]);
        Directory.Exists(folder).ShouldBeTrue();
        _fixture.ShellHost.Used.Add(folder);
        await _fixture.RestartAsync();
        Directory.Exists(folder).ShouldBeTrue();
        _fixture.ShellHost.Used.Clear();
        await _fixture.RestartAsync();
        Directory.Exists(folder).ShouldBeFalse();
        _fixture.Column("SELECT count(*) FROM setting WHERE key LIKE 'deletion.pending.%'").ShouldBe(["0"]);
        EngineFixture.FilesContaining(_fixture.LogDirectory, "sudo").ShouldBeEmpty();
    }

    /// <summary>E-1: the tab was closed first, and what couldn't be ended with it still works in the folder.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task What_a_closed_tab_left_keeps_the_folder_of_a_deleted_thread(bool stillRuns)
    {
        ThreadId thread = await InProjectAsync(WorkspaceKind.Worktree);
        string folder = WorktreeOf(thread);
        FakeShellProcess shell = await OpenAsync(thread);
        shell.CantEnd = shell.Programs = ["sudo"];
        ShellId id = (await Shells.ObserveAsync(thread, Token).FirstAsync(Token)).Shells.Single().Id;
        (await Shells.CloseAsync(id, endPrograms: true, Token)).ShouldBeOfType<ShellClosed>().StillRunning.Names.ShouldBe(["sudo"]);
        shell.CantEnd = stillRuns ? ["sudo"] : [];

        DeletionResult deleted = await _fixture.Engine.Threads.DeleteAsync(thread, WorkspaceRemoval.Remove, Token);

        (deleted.StillRunning.Any, Directory.Exists(folder)).ShouldBe((stillRuns, stillRuns));
    }

    [Fact]
    public async Task A_deletion_that_couldnt_be_written_lets_shells_start_again()
    {
        ThreadId thread = await InScratchpadAsync();
        await OpenAsync(thread);
        _fixture.Execute("CREATE TRIGGER stop_it BEFORE DELETE ON thread BEGIN SELECT RAISE(ABORT, 'planted'); END");
        await Should.ThrowAsync<Exception>(_fixture.Engine.Threads.DeleteAsync(thread, Token));
        await OpenAsync(thread);
    }

    [Fact]
    public async Task Quitting_ends_every_shell_and_none_starts_after()
    {
        ThreadId thread = await InScratchpadAsync();
        FakeShellProcess shell = await OpenAsync(thread);
        TaskCompletionSource mayEnd = new(TaskCreationOptions.RunContinuationsAsynchronously);
        shell.MayEnd = mayEnd.Task;

        Task stopping = _fixture.Engine.StopAsync(Token);
        await shell.Ending.WaitAsync(Token);
        for (int read = 0; read < 200; read++)
        {
            // More work than all the rest of the quit has. A quit that doesn't wait is over by then; one that does passes however long this takes.
            _fixture.Column("SELECT count(*) FROM thread");
        }

        stopping.IsCompleted.ShouldBeFalse();
        mayEnd.SetResult();
        await stopping;
        shell.HasEnded.ShouldBeTrue();
        (await RefusedAsync(thread)).ShouldBe(ShellRefusal.SaffronClosing);
    }

    [Fact]
    public async Task While_an_agents_command_runs_in_the_folder_the_tab_says_so_and_Saffrons_own_hold_isnt_one()
    {
        await _fixture.StartAsync();
        string pipe = Path.Combine(_fixture.Root, "hold");
        NamedPipe.Make(pipe);
        PermissionRequest request = FakeAsk.Command("c1", $"echo live; cat '{pipe}'").Request;
        _fixture.Provider.Enqueue(new FakeTurn().Session()
            .Emit(new ToolCallStarted(request.CallId, request.Tool, request.Effect, request.Target, request.InputJson, request.Verdict))
            .Host(async (host, cancellationToken) => await host.RunCommandAsync(request, timeout: null, cancellationToken))
            .Emit(new ToolResult("c1", ToolOutcome.Succeeded, "x", OmittedBlocks: 0)).Emit(new MessageStarted()).Emit(new MessageCompleted("Done.")).Emit(new TurnCompleted()));
        ThreadId thread = await _fixture.StartThreadAsync("Run it");
        await using ThreadView view = _fixture.Observe(thread);
        await view.WaitForAsync(seen => seen.Approval is not null);
        await OpenAsync(thread);
        (await WorkingAsync()).ShouldBeFalse();
        await _fixture.Engine.Threads.AnswerAsync(thread, view.Approval!.RequestSeq, ApprovalAnswer.AllowOnce, note: null, Token);
        await view.WaitForAsync(seen => seen.ToolCalls is [{ } call] && seen.LiveOutputOf(call.Seq) == "live\n");
        (await WorkingAsync()).ShouldBeTrue();
        await NamedPipe.WriteAsync(pipe, string.Empty, Token);
        await view.WaitForStateAsync(ThreadState.Done);
        (await WorkingAsync()).ShouldBeFalse();

        async Task<bool> WorkingAsync() => (await Shells.ObserveAsync(thread, Token).FirstAsync(Token)).Shells.Single().AgentWorking;
    }

    [Fact]
    public async Task Nothing_of_a_shell_is_stored_or_logged_or_reaches_the_provider()
    {
        const string Canary = "canary-shell-quokka";
        ThreadId thread = await InScratchpadAsync();
        FakeShellProcess shell = await OpenAsync(thread);
        shell.Programs = [Canary];
        ShellId id = (await Shells.ObserveAsync(thread, Token).FirstAsync(Token)).Shells.Single().Id;
        IShellScreens screens = _fixture.Engine.ShellScreens;
        screens.SendText(id, Canary);
        await screens.PasteAsync(id, Canary, Token);
        await Shells.CloseAsync(id, endPrograms: false, Token);
        string events = string.Join("\n", _fixture.Column("SELECT payload_json FROM event"));
        _fixture.Provider.Enqueue(new FakeTurn().Session().Emit(new MessageStarted()).Emit(new MessageCompleted("Done.")).Emit(new TurnCompleted()));
        await _fixture.Engine.Threads.SendAsync(thread, "Go on", Token);
        await using ThreadView view = _fixture.Observe(thread);
        await view.WaitForAsync(_ => _fixture.Provider.Requests.Count == 2);
        await view.WaitForStateAsync(ThreadState.Done);
        await _fixture.Engine.StopAsync(Token);
        events.ShouldNotContain(Canary);
        _fixture.Provider.Requests.ShouldAllBe(request => !request.UserMessage.Contains(Canary, StringComparison.Ordinal));
        EngineFixture.FilesContaining(_fixture.Root, Canary).ShouldBeEmpty();
    }
}
