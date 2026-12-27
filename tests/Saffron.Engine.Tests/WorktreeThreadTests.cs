using System.Text.Json;
using Saffron.Contracts.Threads;
using Saffron.Contracts.Workspace;
using Saffron.Core.Git;
using Saffron.Core.Providers;
using Saffron.Core.Threads;
using Saffron.Engine.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Engine.Tests;

/// <summary>Feature 0004, sections 4.1, 4.2, 4.5 and 2.5 (AC-2, AC-3, AC-6): project threads, their workspaces, and deleting them.</summary>
public sealed class WorktreeThreadTests : IAsyncDisposable
{
    private readonly EngineFixture _fixture = new();
    private string _folder = string.Empty;
    private string _projectId = string.Empty;

    public ValueTask DisposeAsync() => _fixture.DisposeAsync();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private IThreadService Threads => _fixture.Engine.Threads;

    private string Common => Path.Combine(_folder, ".git");

    [Fact]
    public async Task A_worktree_thread_records_its_workspace_with_the_thread()
    {
        await StartWithRepositoryAsync(relativeFolder: "src/app");

        ThreadId thread = await RunAsync("Tidy the notes", new Placement(WorkspaceKind.Worktree, "develop"));

        string path = _fixture.Paths.WorktreeDirectory(_projectId, thread.Value);
        string branch = Saffron.Core.Git.WorktreeBranches.Prefix + "tidy-the-notes-" + thread.Value[^6..];
        WorktreeRecord made = _fixture.Git.Worktrees.ShouldHaveSingleItem();
        made.ShouldBe(new WorktreeRecord(thread.Value, Common, path, branch, FakeGitTool.CommitOf("develop")));
        _fixture.Column("SELECT kind || '|' || working_directory || '|' || repository_root || '|' || git_dir || '|' || common_dir || '|' || branch || '|' || base_ref || '|' || base_commit FROM thread_workspace")
            .ShouldBe([string.Join('|', "worktree", Path.Combine(path, "src/app"), _folder, Path.Combine(Common, "worktrees", thread.Value), Common, branch, "develop", FakeGitTool.CommitOf("develop"))]);
        _fixture.Column("SELECT project_id FROM thread").ShouldBe([_projectId]);
        _fixture.Column("SELECT count(*) FROM setting WHERE key LIKE 'workspace.pending.%'").ShouldBe(["0"]);
        TurnRequest request = _fixture.Provider.Requests.ShouldHaveSingleItem();
        (request.WorkingDirectory, request.Folder).ShouldBe((Path.Combine(path, "src/app"), FolderKind.Worktree));
        request.WriteProtectedDirectories.ShouldBe([Path.Combine(Common, "worktrees", thread.Value), Common]);

        // Review round 3: the agent's git is pinned to the worktree's own git folder and root.
        (request.GitDirectory, request.GitWorkTree).ShouldBe((Path.Combine(Common, "worktrees", thread.Value), path));
        if (!OperatingSystem.IsWindows())
        {
            File.GetUnixFileMode(_fixture.Paths.WorktreeRoot).ShouldBe(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
    }

    [Fact]
    public async Task A_worktree_thread_starts_with_a_workspace_event_naming_its_branch_and_base()
    {
        // X2c-I9 (sections 9.3 and 14, AC-2): kind, branch, base ref and commit; no path.
        await StartWithRepositoryAsync();

        ThreadId thread = await RunAsync("Tidy the notes", new Placement(WorkspaceKind.Worktree, "develop"));

        string branch = Saffron.Core.Git.WorktreeBranches.Prefix + "tidy-the-notes-" + thread.Value[^6..];
        _fixture.Column("SELECT seq || '|' || kind || '|' || payload_json FROM event WHERE kind = 'workspace'")
            .ShouldBe([$"1|workspace|{{\"kind\":\"worktree\",\"branch\":\"{branch}\",\"base_ref\":\"develop\",\"base_commit\":\"{FakeGitTool.CommitOf("develop")}\"}}"]);
    }

    [Fact]
    public async Task A_checkout_thread_starts_with_a_workspace_event_of_its_kind_only()
    {
        await StartWithRepositoryAsync();

        await RunAsync("Hello", new Placement(WorkspaceKind.Checkout, null));

        _fixture.Column("SELECT payload_json FROM event WHERE kind = 'workspace'").ShouldBe(["{\"kind\":\"checkout\"}"]);
    }

    [Fact]
    public async Task A_scratchpad_thread_has_no_workspace_event()
    {
        await _fixture.StartAsync();

        StartThreadResult started = await Threads.StartAsync(new ScratchpadSource(), "Hello", Token);
        await using ThreadView view = _fixture.Observe(started.ShouldBeOfType<ThreadStarted>().Id);
        await view.WaitForStateAsync(ThreadState.Done);

        _fixture.Column("SELECT count(*) FROM event WHERE kind = 'workspace'").ShouldBe(["0"]);
    }

    [Fact]
    public async Task The_event_log_shows_the_workspace_event_by_its_kind_alone()
    {
        await StartWithRepositoryAsync();
        ThreadId thread = await RunAsync("Hello", new Placement(WorkspaceKind.Worktree, "main"));

        EventLogBatch log = await TurnTests.FirstAsync(_fixture.Engine.Threads.ObserveEventLogAsync(thread, 50, Token));

        log.Rows.Single(row => row.Kind == "workspace").Fields.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_remote_base_is_given_to_git_as_its_remote_tracking_ref()
    {
        // Review C: a local branch named origin/main would shadow the remote one under the short name.
        await StartWithRepositoryAsync();

        await RunAsync("Hello", new Placement(WorkspaceKind.Worktree, "origin/main", BaseIsRemote: true));

        _fixture.Git.BaseRefs.ShouldBe(["refs/remotes/origin/main"]);
    }

    [Fact]
    public async Task A_local_base_is_given_to_git_as_its_branch_ref()
    {
        await StartWithRepositoryAsync();

        await RunAsync("Hello", new Placement(WorkspaceKind.Worktree, null));

        _fixture.Git.BaseRefs.ShouldBe(["refs/heads/main"]);
    }

    [Fact]
    public async Task A_remote_base_asked_for_as_local_is_gone()
    {
        await StartWithRepositoryAsync();

        (await Threads.StartAsync(new ProjectSource(_projectId), "Hello", new Placement(WorkspaceKind.Worktree, "origin/main"), Token)).ShouldBe(new ThreadRefused(SendBlock.BaseBranchGone));
    }

    [Fact]
    public async Task The_header_shows_the_branch_and_names_the_base()
    {
        await StartWithRepositoryAsync();
        ThreadId thread = await RunAsync("Hello", new Placement(WorkspaceKind.Worktree, null));

        await using ThreadView view = _fixture.Observe(thread);
        await view.WaitForAsync(current => current.Header is not null);

        view.Header!.Location.ShouldBe(new ThreadLocation(ThreadLocationKind.Project, "saffron-project", WorkspaceKind.Worktree, Saffron.Core.Git.WorktreeBranches.Prefix + "hello-" + thread.Value[^6..], "main", _folder));
    }

    /// <summary>
    /// Infosec review of the third round, L-3: the chip's tooltip shows the base and the folder, which a repository or a
    /// folder name chose; a character that draws as nothing or turns the text around is drawn as U+FFFD.
    /// </summary>
    [Fact]
    public async Task The_headers_base_branch_has_its_hidden_characters_replaced()
    {
        await StartWithRepositoryAsync(extraBase: "dev\u202Eelop\u200B");
        ThreadId thread = await RunAsync("Hello", new Placement(WorkspaceKind.Worktree, "dev\u202Eelop\u200B"));

        await using ThreadView view = _fixture.Observe(thread);
        await view.WaitForAsync(current => current.Header is not null);

        view.Header!.Location.BaseBranch.ShouldBe("dev\uFFFDelop\uFFFD");
    }

    [Fact]
    public async Task The_headers_folder_has_its_hidden_characters_replaced()
    {
        await StartWithRepositoryAsync(folderName: "saffron\u202Eproject");
        ThreadId thread = await RunAsync("Hello", new Placement(WorkspaceKind.Worktree, null));

        await using ThreadView view = _fixture.Observe(thread);
        await view.WaitForAsync(current => current.Header is not null);

        view.Header!.Location.DisplayPath!.ShouldEndWith("saffron\uFFFDproject");
    }

    [Fact]
    public async Task A_project_thread_with_no_placement_takes_the_default()
    {
        await StartWithRepositoryAsync();

        StartThreadResult result = await Threads.StartAsync(new ProjectSource(_projectId), "Hello", Token);

        result.ShouldBeOfType<ThreadStarted>();
        _fixture.Git.Worktrees.ShouldHaveSingleItem().BaseCommit.ShouldBe(FakeGitTool.CommitOf("main"));
    }

    [Fact]
    public async Task A_hooks_path_that_is_the_project_folder_protects_all_of_it()
    {
        // Review of slice 5a stream A, item 5: every file of the tree is then a hook, so the agent may write none.
        await StartWithRepositoryAsync(hooksInsideTree: ".");

        await RunAsync("Hello", new Placement(WorkspaceKind.Checkout, null));

        _fixture.Provider.Requests.ShouldHaveSingleItem().WriteProtectedDirectories.ShouldBe([Common, _folder]);
    }

    [Fact]
    public async Task A_checkout_thread_runs_in_the_project_folder()
    {
        await StartWithRepositoryAsync(hooksInsideTree: ".husky");

        ThreadId thread = await RunAsync("Hello", new Placement(WorkspaceKind.Checkout, null));

        _fixture.Git.Worktrees.ShouldBeEmpty();
        _fixture.Column("SELECT kind || '|' || working_directory || '|' || git_dir || '|' || ifnull(branch, '-') FROM thread_workspace").ShouldBe([$"checkout|{_folder}|{Common}|-"]);
        TurnRequest request = _fixture.Provider.Requests.ShouldHaveSingleItem();
        (request.WorkingDirectory, request.Folder).ShouldBe((_folder, FolderKind.Checkout));
        request.WriteProtectedDirectories.ShouldBe([Common, Path.Combine(_folder, ".husky")]);
        (request.GitDirectory, request.GitWorkTree).ShouldBe((Common, _folder));
        await using ThreadView view = _fixture.Observe(thread);
        await view.WaitForAsync(current => current.Header is not null);
        view.Header!.Location.Workspace.ShouldBe(WorkspaceKind.Checkout);
    }

    [Fact]
    public async Task A_failed_worktree_keeps_the_draft_and_makes_no_thread()
    {
        await StartWithRepositoryAsync();
        await _fixture.Engine.Workspace.SaveDraftAsync(new ProjectSource(_projectId), "Hello", Token);
        _fixture.Git.AddFailure = "git_failed";

        (await Threads.StartAsync(new ProjectSource(_projectId), "Hello", new Placement(WorkspaceKind.Worktree, "main"), Token)).ShouldBe(new ThreadRefused(SendBlock.WorktreeFailed));

        await _fixture.Store.FlushAsync(Token);
        _fixture.Column("SELECT count(*) FROM thread").ShouldBe(["0"]);
        _fixture.Column("SELECT count(*) FROM setting WHERE key LIKE 'workspace.pending.%'").ShouldBe(["0"]);
        _fixture.Column("SELECT text FROM draft WHERE scope = 'project:" + _projectId + "'").ShouldBe(["Hello"]);
    }

    [Fact]
    public async Task A_worktree_that_could_be_neither_finished_nor_removed_is_still_owed_a_removal()
    {
        await StartWithRepositoryAsync();
        _fixture.Git.AddFailure = WorktreeCodes.HooksReachTree;
        _fixture.Git.AddLeavesItsFolder = true;

        (await Threads.StartAsync(new ProjectSource(_projectId), "Hello", new Placement(WorkspaceKind.Worktree, "main"), Token)).ShouldBe(new ThreadRefused(SendBlock.WorktreeHooks));

        await _fixture.Store.FlushAsync(Token);
        _fixture.Column("SELECT count(*) FROM thread").ShouldBe(["0"]);
        _fixture.Column("SELECT count(*) FROM setting WHERE key LIKE 'workspace.pending.%'").ShouldBe(["1"]);
    }

    [Theory]
    [InlineData(WorktreeCodes.FiltersReachTree, SendBlock.WorktreeFilters)]
    [InlineData(WorktreeCodes.ProgramLeftOut, SendBlock.WorktreeProgramLeftOut)]
    [InlineData(WorktreeCodes.SettingsInProject, SendBlock.WorktreeSettings)]
    public async Task A_worktree_refused_for_a_filter_or_the_settings_place_says_which_reason_and_keeps_the_draft(string code, SendBlock block)
    {
        await StartWithRepositoryAsync();
        await _fixture.Engine.Workspace.SaveDraftAsync(new ProjectSource(_projectId), "Hello", Token);
        _fixture.Git.AddFailure = code;

        (await Threads.StartAsync(new ProjectSource(_projectId), "Hello", new Placement(WorkspaceKind.Worktree, "main"), Token)).ShouldBe(new ThreadRefused(block));

        await _fixture.Store.FlushAsync(Token);
        _fixture.Column("SELECT text FROM draft WHERE scope = 'project:" + _projectId + "'").ShouldBe(["Hello"]);
        _fixture.Column("SELECT count(*) FROM setting WHERE key LIKE 'workspace.pending.%'").ShouldBe(["0"]);
    }

    [Fact]
    public async Task A_worktree_refused_for_the_users_hooks_says_so_keeps_the_draft_and_leaves_nothing_pending()
    {
        // Issue #48.
        await StartWithRepositoryAsync();
        await _fixture.Engine.Workspace.SaveDraftAsync(new ProjectSource(_projectId), "Hello", Token);
        _fixture.Git.AddFailure = WorktreeCodes.HooksReachTree;
        _fixture.Git.AddFailureSetting = "hook.lint.command";

        (await Threads.StartAsync(new ProjectSource(_projectId), "Hello", new Placement(WorkspaceKind.Worktree, "main"), Token)).ShouldBe(new ThreadRefused(SendBlock.WorktreeHooks) { Setting = "hook.lint.command" });

        await _fixture.Store.FlushAsync(Token);
        _fixture.Column("SELECT count(*) FROM thread").ShouldBe(["0"]);
        _fixture.Column("SELECT count(*) FROM setting WHERE key LIKE 'workspace.pending.%'").ShouldBe(["0"]);
        _fixture.Column("SELECT text FROM draft WHERE scope = 'project:" + _projectId + "'").ShouldBe(["Hello"]);
    }

    [Fact]
    public async Task A_start_cancelled_while_its_worktree_is_made_removes_the_worktree_and_makes_no_thread()
    {
        // DQ-54: Cancel while "Making a worktree…". git is not stopped half way; what it made goes again.
        await StartWithRepositoryAsync();
        await _fixture.Engine.Workspace.SaveDraftAsync(new ProjectSource(_projectId), "Hello", Token);
        TaskCompletionSource adding = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _fixture.Git.AddStarted = adding;
        _fixture.Git.AddWaitsFor = release.Task;
        using CancellationTokenSource cancel = new();

        Task<StartThreadResult> starting = Threads.StartAsync(new ProjectSource(_projectId), "Hello", new Placement(WorkspaceKind.Worktree, "main"), cancel.Token);
        await adding.Task.WaitAsync(Token);
        await cancel.CancelAsync();
        release.SetResult();

        (await starting.WaitAsync(Token)).ShouldBe(new ThreadStartCancelled());
        await _fixture.Store.FlushAsync(Token);
        _fixture.Column("SELECT count(*) FROM thread").ShouldBe(["0"]);
        _fixture.Git.Worktrees.ShouldBeEmpty();
        _fixture.Git.Branches.ShouldBeEmpty();
        _fixture.Column("SELECT count(*) FROM setting WHERE key LIKE 'workspace.pending.%'").ShouldBe(["0"]);
        _fixture.Column("SELECT text FROM draft WHERE scope = 'project:" + _projectId + "'").ShouldBe(["Hello"]);
    }

    [Fact]
    public async Task A_start_cancelled_before_git_runs_makes_nothing()
    {
        await StartWithRepositoryAsync();
        using CancellationTokenSource cancel = new();
        await cancel.CancelAsync();

        (await Threads.StartAsync(new ProjectSource(_projectId), "Hello", new Placement(WorkspaceKind.Worktree, "main"), cancel.Token)).ShouldBe(new ThreadStartCancelled());

        _fixture.Git.Calls.ShouldNotContain("add");
        _fixture.Column("SELECT count(*) FROM thread").ShouldBe(["0"]);
    }

    [Fact]
    public async Task A_base_that_is_gone_is_refused_before_anything_is_made()
    {
        await StartWithRepositoryAsync();

        (await Threads.StartAsync(new ProjectSource(_projectId), "Hello", new Placement(WorkspaceKind.Worktree, "deleted"), Token)).ShouldBe(new ThreadRefused(SendBlock.BaseBranchGone));

        _fixture.Git.Calls.ShouldNotContain("add");
    }

    [Fact]
    public async Task A_worktree_is_not_offered_for_a_folder_that_is_not_a_repository()
    {
        await StartWithRepositoryAsync();
        string plain = Path.Combine(_fixture.Root, "projects", "plain");
        Directory.CreateDirectory(plain);
        string id = ((ProjectAdded)await _fixture.Engine.Workspace.AddProjectAsync(plain, Token)).ProjectId;

        (await Threads.StartAsync(new ProjectSource(id), "Hello", new Placement(WorkspaceKind.Worktree, "main"), Token)).ShouldBe(new ThreadRefused(SendBlock.WorktreeFailed));
        (await Threads.StartAsync(new ProjectSource(id), "Hello", Token)).ShouldBeOfType<ThreadStarted>();
        _fixture.Column("SELECT kind FROM thread_workspace").ShouldBe(["checkout"]);
    }

    [Fact]
    public async Task A_placement_must_match_its_source()
    {
        await StartWithRepositoryAsync();

        await Should.ThrowAsync<ArgumentException>(() => Threads.StartAsync(new ScratchpadSource(), "Hello", new Placement(WorkspaceKind.Worktree, "main"), Token));
        await Should.ThrowAsync<ArgumentException>(() => Threads.StartAsync(new ProjectSource(_projectId), "Hello", new Placement(WorkspaceKind.Scratchpad, null), Token));
    }

    [Fact]
    public async Task A_crash_between_worktree_and_thread_is_cleaned_at_start()
    {
        await StartWithRepositoryAsync();
        string orphan = "0193a6f2c4d84e1b9a7c5d3e2f1a0b9c";
        string path = _fixture.Paths.WorktreeDirectory(_projectId, orphan);
        RepositoryFacts facts = new(_folder, Common, Common, string.Empty, "main", null);
        await _fixture.Git.AddWorktreeAsync(facts, orphan, path, "saffron/x-0193a6", "refs/heads/main", Token);
        await _fixture.Engine.StopAsync(Token);
        string pending = JsonSerializer.Serialize(new PendingWorkspace(_projectId, Common, path, "saffron/x-0193a6"), EventJson.Default.PendingWorkspace).Replace("'", "''", StringComparison.Ordinal);
        _fixture.Execute($"INSERT INTO setting (key, value_json, updated_at) VALUES ('workspace.pending.{orphan}', '{pending}', 0)");

        await _fixture.StartAsync();

        _fixture.Git.Worktrees.ShouldBeEmpty();
        _fixture.Git.Branches.ShouldBeEmpty();
        _fixture.Column("SELECT count(*) FROM setting WHERE key LIKE 'workspace.pending.%'").ShouldBe(["0"]);
        DatabaseFilesHolding("saffron/x-0193a6").ShouldBeEmpty();
    }

    [Fact]
    public async Task A_checkout_thread_of_a_missing_project_cannot_be_sent_to()
    {
        await StartWithRepositoryAsync();
        ThreadId thread = await RunAsync("Hello", new Placement(WorkspaceKind.Checkout, null));
        Directory.Move(_folder, _folder + "-moved");

        (await Threads.SendAsync(thread, "More", Token)).ShouldBe(SendBlock.ProjectMissing);
    }

    [Fact]
    public async Task A_worktree_thread_whose_folder_is_gone_fails_its_turn_as_workspace_missing()
    {
        await StartWithRepositoryAsync();
        ThreadId thread = await RunAsync("Hello", new Placement(WorkspaceKind.Worktree, "main"));
        Directory.Delete(_fixture.Paths.WorktreeDirectory(_projectId, thread.Value), recursive: true);
        await using ThreadView view = _fixture.Observe(thread);

        (await Threads.SendAsync(thread, "More", Token)).ShouldBe(SendBlock.None);

        await view.WaitForStateAsync(ThreadState.Failed);
        _fixture.Provider.Requests.Count.ShouldBe(1);
        _fixture.Column("SELECT payload_json FROM event WHERE kind = 'error'").ShouldHaveSingleItem().ShouldContain("workspace_missing");
    }

    [Fact]
    public async Task A_worktree_thread_keeps_its_workspace_after_a_restart()
    {
        await StartWithRepositoryAsync();
        ThreadId thread = await RunAsync("Hello", new Placement(WorkspaceKind.Worktree, "main"));
        await _fixture.RestartAsync();
        _fixture.Provider.Enqueue(FakeTurn.Reply("again"));
        await using ThreadView view = _fixture.Observe(thread);

        (await Threads.SendAsync(thread, "More", Token)).ShouldBe(SendBlock.None);

        await view.WaitForTurnAsync(userMessages: 2, ThreadState.Done);
        _fixture.Provider.Requests[^1].WorkingDirectory.ShouldBe(_fixture.Paths.WorktreeDirectory(_projectId, thread.Value));
    }

    [Fact]
    public async Task The_prompt_names_the_branch_and_warns_about_changes_and_commits()
    {
        await StartWithRepositoryAsync();
        ThreadId thread = await RunAsync("Hello", new Placement(WorkspaceKind.Worktree, "main"));
        _fixture.Git.SetFacts(_fixture.Paths.WorktreeDirectory(_projectId, thread.Value), new WorktreeFacts(Present: true, UncommittedChanges: 3, CommitsAhead: 3, RepositoryReachable: true));

        DeletionPrompt prompt = await Threads.DescribeDeletionAsync(thread, Token);

        prompt.ShouldBe(new DeletionPrompt(HasWorktree: true, Saffron.Core.Git.WorktreeBranches.Prefix + "hello-" + thread.Value[^6..], UncommittedChanges: 3, CommitsAhead: 3, RepositoryReachable: true, "main"));
    }

    [Fact]
    public async Task A_checkout_thread_offers_nothing_to_remove()
    {
        await StartWithRepositoryAsync();
        ThreadId thread = await RunAsync("Hello", new Placement(WorkspaceKind.Checkout, null));

        (await Threads.DescribeDeletionAsync(thread, Token)).HasWorktree.ShouldBeFalse();
    }

    [Fact]
    public async Task Deleting_with_remove_removes_the_worktree_and_branch()
    {
        await StartWithRepositoryAsync();
        ThreadId thread = await RunAsync("Hello", new Placement(WorkspaceKind.Worktree, "main"));

        await Threads.DeleteAsync(thread, WorkspaceRemoval.Remove, Token);

        _fixture.Git.Worktrees.ShouldBeEmpty();
        _fixture.Git.Branches.ShouldBeEmpty();
        _fixture.Column("SELECT count(*) FROM thread_workspace").ShouldBe(["0"]);
        _fixture.Column("SELECT count(*) FROM setting WHERE key LIKE 'deletion.pending.%'").ShouldBe(["0"]);
        _fixture.Provider.Deleted.ShouldHaveSingleItem().WorkingDirectory.ShouldBe(_fixture.Paths.WorktreeDirectory(_projectId, thread.Value));
    }

    /// <summary>
    /// Found by check-terminal-engine.sh: the record of the folders still to be removed names the branch, and so words of the first message. It stayed in the
    /// database file after it had been removed, until Saffron closed.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Once_a_thread_is_deleted_no_file_of_the_database_holds_its_branch(bool isFinishedAtTheNextStart)
    {
        await StartWithRepositoryAsync();
        ThreadId thread = await RunAsync("Zanzibar", new Placement(WorkspaceKind.Worktree, "main"));
        _fixture.Column("SELECT count(*) FROM thread_workspace WHERE branch LIKE '%zanzibar-%'").ShouldBe(["1"]);
        _fixture.Git.Available = !isFinishedAtTheNextStart;

        await Threads.DeleteAsync(thread, WorkspaceRemoval.Remove, Token);
        if (isFinishedAtTheNextStart)
        {
            _fixture.Git.Available = true;
            await _fixture.RestartAsync();
        }

        DatabaseFilesHolding("zanzibar-").ShouldBeEmpty();
    }

    /// <summary>The record of a worktree being made names its branch too: no file of the database holds it once a start that came to nothing has removed it.</summary>
    [Theory]
    [InlineData("git failed")]
    [InlineData("cancelled")]
    [InlineData("not written")]
    public async Task Once_a_start_has_failed_no_file_of_the_database_holds_the_branch_it_made(string how)
    {
        await StartWithRepositoryAsync();
        using CancellationTokenSource cancel = new();
        TaskCompletionSource adding = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _fixture.Git.AddStarted = adding;
        _fixture.Git.AddWaitsFor = release.Task;
        _fixture.Git.AddFailure = how == "git failed" ? "git_failed" : null;
        if (how == "not written")
        {
            _fixture.Execute("CREATE TRIGGER refuse_thread BEFORE INSERT ON thread BEGIN SELECT RAISE(ABORT, 'refused'); END");
        }

        Task<StartThreadResult> starting = Threads.StartAsync(new ProjectSource(_projectId), "Zanzibar", new Placement(WorkspaceKind.Worktree, "main"), cancel.Token);
        await adding.Task.WaitAsync(Token);
        _fixture.Column("SELECT count(*) FROM setting WHERE key LIKE 'workspace.pending.%' AND value_json LIKE '%zanzibar-%'").ShouldBe(["1"]);
        if (how == "cancelled")
        {
            await cancel.CancelAsync();
        }

        release.SetResult();
        if (how == "not written")
        {
            await Should.ThrowAsync<Saffron.Core.Storage.StoreWriteException>(() => starting.WaitAsync(Token));
        }
        else
        {
            (await starting.WaitAsync(Token)).ShouldNotBeOfType<ThreadStarted>();
        }

        _fixture.Column("SELECT count(*) FROM setting WHERE key LIKE 'workspace.pending.%'").ShouldBe(["0"]);
        DatabaseFilesHolding("zanzibar-").ShouldBeEmpty();
    }

    private string?[] DatabaseFilesHolding(string words) =>
        [.. Directory.EnumerateFiles(_fixture.Paths.DataDirectory, "saffron.db*")
            .Where(file => File.ReadAllBytes(file).AsSpan().IndexOf(System.Text.Encoding.UTF8.GetBytes(words)) >= 0).Select(Path.GetFileName)];

    [Fact]
    public async Task Deleting_with_keep_leaves_both_and_the_sweep_leaves_them()
    {
        await StartWithRepositoryAsync();
        ThreadId thread = await RunAsync("Hello", new Placement(WorkspaceKind.Worktree, "main"));
        string path = _fixture.Paths.WorktreeDirectory(_projectId, thread.Value);
        Directory.CreateDirectory(path);
        await File.WriteAllTextAsync(Path.Combine(path, "work.txt"), "kept", Token);

        await Threads.DeleteAsync(thread, WorkspaceRemoval.Keep, Token);
        await _fixture.RestartAsync();

        _fixture.Git.Worktrees.ShouldHaveSingleItem().Path.ShouldBe(path);
        _fixture.Git.Branches.ShouldHaveSingleItem();
        _fixture.Git.Unlocked.ShouldBe([path]);
        File.ReadAllText(Path.Combine(path, "work.txt")).ShouldBe("kept");
        _fixture.Column("SELECT count(*) FROM thread").ShouldBe(["0"]);
    }

    [Fact]
    public async Task The_old_delete_keeps_the_worktree()
    {
        await StartWithRepositoryAsync();
        ThreadId thread = await RunAsync("Hello", new Placement(WorkspaceKind.Worktree, "main"));

        await Threads.DeleteAsync(thread, Token);

        _fixture.Git.Worktrees.ShouldHaveSingleItem();
        _fixture.Git.Calls.ShouldNotContain("remove");
    }

    [Fact]
    public async Task An_interrupted_removal_finishes_at_start()
    {
        await StartWithRepositoryAsync();
        ThreadId thread = await RunAsync("Hello", new Placement(WorkspaceKind.Worktree, "main"));
        _fixture.Git.Available = false;

        await Threads.DeleteAsync(thread, WorkspaceRemoval.Remove, Token);

        _fixture.Git.Worktrees.ShouldHaveSingleItem();
        _fixture.Column("SELECT count(*) FROM setting WHERE key LIKE 'deletion.pending.%'").ShouldBe(["1"]);
        _fixture.Git.Available = true;
        await _fixture.RestartAsync();
        _fixture.Git.Worktrees.ShouldBeEmpty();
        _fixture.Git.Branches.ShouldBeEmpty();
        _fixture.Column("SELECT count(*) FROM setting WHERE key LIKE 'deletion.pending.%'").ShouldBe(["0"]);
    }

    [Theory]
    [InlineData("git")]
    [InlineData("io")]
    public async Task A_removal_that_throws_keeps_the_deletion_pending_and_the_engine_still_starts(string failure)
    {
        // Reviewer 4: a GitOperationException or IOException from git counts as a failed removal, never a failed start.
        await StartWithRepositoryAsync();
        ThreadId thread = await RunAsync("Hello", new Placement(WorkspaceKind.Worktree, "main"));
        _fixture.Git.RemoveThrows = failure == "git" ? new GitOperationException("git_failed") : new IOException("disk");

        await Threads.DeleteAsync(thread, WorkspaceRemoval.Remove, Token);
        await _fixture.RestartAsync();

        _fixture.Column("SELECT count(*) FROM setting WHERE key LIKE 'deletion.pending.%'").ShouldBe(["1"]);
        _fixture.Git.RemoveThrows = null;
        await _fixture.RestartAsync();
        _fixture.Git.Worktrees.ShouldBeEmpty();
        _fixture.Column("SELECT count(*) FROM setting WHERE key LIKE 'deletion.pending.%'").ShouldBe(["0"]);
    }

    [Fact]
    public async Task A_pending_worktree_whose_removal_throws_is_kept_and_the_engine_still_starts()
    {
        await StartWithRepositoryAsync();
        string orphan = "0193a6f2c4d84e1b9a7c5d3e2f1a0b9d";
        string path = _fixture.Paths.WorktreeDirectory(_projectId, orphan);
        RepositoryFacts facts = new(_folder, Common, Common, string.Empty, "main", null);
        await _fixture.Git.AddWorktreeAsync(facts, orphan, path, "saffron/x-0193a6", "refs/heads/main", Token);
        await _fixture.Engine.StopAsync(Token);
        string pending = JsonSerializer.Serialize(new PendingWorkspace(_projectId, Common, path, "saffron/x-0193a6"), EventJson.Default.PendingWorkspace).Replace("'", "''", StringComparison.Ordinal);
        _fixture.Execute($"INSERT INTO setting (key, value_json, updated_at) VALUES ('workspace.pending.{orphan}', '{pending}', 0)");
        _fixture.Git.RemoveThrows = new GitOperationException("git_failed");

        await _fixture.StartAsync();

        _fixture.Column("SELECT count(*) FROM setting WHERE key LIKE 'workspace.pending.%'").ShouldBe(["1"]);
        _fixture.Git.Worktrees.ShouldHaveSingleItem();
    }

    [Fact]
    public async Task A_worktree_whose_changes_could_not_be_checked_says_so_in_the_prompt()
    {
        // Review F3: git was not run in a worktree whose link an agent changed.
        await StartWithRepositoryAsync();
        ThreadId thread = await RunAsync("Hello", new Placement(WorkspaceKind.Worktree, "main"));
        _fixture.Git.SetFacts(_fixture.Paths.WorktreeDirectory(_projectId, thread.Value), new WorktreeFacts(Present: true, UncommittedChanges: 0, CommitsAhead: 0, RepositoryReachable: true, ChangesChecked: false));

        DeletionPrompt prompt = await Threads.DescribeDeletionAsync(thread, Token);

        prompt.ChangesUnknown.ShouldBeTrue();
    }

    [Fact]
    public async Task A_removal_finished_at_start_keeps_a_branch_that_moved_after_the_users_choice()
    {
        // Review E (reviewer 7): the tip is recorded with the choice; the sweep skips deleting a branch that moved since.
        await StartWithRepositoryAsync();
        ThreadId thread = await RunAsync("Hello", new Placement(WorkspaceKind.Worktree, "main"));
        string branch = Saffron.Core.Git.WorktreeBranches.Prefix + "hello-" + thread.Value[^6..];
        _fixture.Git.RemoveThrows = new GitOperationException("git_failed");
        await Threads.DeleteAsync(thread, WorkspaceRemoval.Remove, Token);
        _fixture.Git.MoveBranch(branch);
        _fixture.Git.RemoveThrows = null;

        await _fixture.RestartAsync();

        _fixture.Git.Worktrees.ShouldBeEmpty();
        _fixture.Git.Branches.ShouldBe([branch]);
        _fixture.Column("SELECT count(*) FROM setting WHERE key LIKE 'deletion.pending.%'").ShouldBe(["0"]);
    }

    [Fact]
    public async Task A_checkout_threads_runtime_files_are_named_as_shared()
    {
        await StartWithRepositoryAsync();
        ThreadId thread = await RunAsync("Hello", new Placement(WorkspaceKind.Checkout, null));

        await Threads.DeleteAsync(thread, Token);

        SessionDataRef deleted = _fixture.Provider.Deleted.ShouldHaveSingleItem();
        (deleted.WorkingDirectory, deleted.WorkingDirectoryShared).ShouldBe((_folder, true));
        Directory.Exists(_folder).ShouldBeTrue();
    }

    [Fact]
    public async Task No_branch_or_worktree_path_reaches_a_log()
    {
        await StartWithRepositoryAsync();
        ThreadId thread = await RunAsync("Canary title 77e1", new Placement(WorkspaceKind.Worktree, "main"));
        await Threads.DescribeDeletionAsync(thread, Token);
        await Threads.DeleteAsync(thread, WorkspaceRemoval.Remove, Token);
        await _fixture.CloseAsync();

        EngineFixture.FilesContaining(_fixture.LogDirectory, "canary-title-77e1").ShouldBeEmpty();
        EngineFixture.FilesContaining(_fixture.LogDirectory, _fixture.Paths.WorktreeRoot).ShouldBeEmpty();
        EngineFixture.FilesContaining(_fixture.LogDirectory, "saffron-project").ShouldBeEmpty();
    }

    /// <summary>The engine, and a project whose folder is a repository in the fake git with bases main, develop and origin/main.</summary>
    private async Task StartWithRepositoryAsync(string relativeFolder = "", string? hooksInsideTree = null, string folderName = "saffron-project", string? extraBase = null)
    {
        await _fixture.StartAsync();
        _folder = Path.Combine(_fixture.Root, "projects", folderName);
        Directory.CreateDirectory(_folder);
        List<BaseBranch> bases = [new BaseBranch("main", false), new BaseBranch("develop", false), new BaseBranch("origin/main", true)];
        if (extraBase is not null)
        {
            bases.Add(new BaseBranch(extraBase, false));
        }

        _fixture.Git.AddRepository(_folder, new RepositoryFacts(_folder, Common, Common, relativeFolder, "main", hooksInsideTree), bases);
        _projectId = ((ProjectAdded)await _fixture.Engine.Workspace.AddProjectAsync(_folder, Token)).ProjectId;
    }

    private async Task<ThreadId> RunAsync(string text, Placement placement)
    {
        StartThreadResult result = await Threads.StartAsync(new ProjectSource(_projectId), text, placement, Token);
        ThreadId thread = result.ShouldBeOfType<ThreadStarted>().Id;
        await using ThreadView view = _fixture.Observe(thread);
        await view.WaitForStateAsync(ThreadState.Done);
        return thread;
    }
}
