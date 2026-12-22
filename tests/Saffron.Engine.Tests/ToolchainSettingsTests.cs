using Saffron.Contracts.Hosting;
using Saffron.Contracts.Sandbox;
using Saffron.Contracts.Threads;
using Saffron.Contracts.Workspace;
using Saffron.Core.Commands;
using Saffron.Core.Providers;
using Saffron.Engine.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Engine.Tests;

/// <summary>
/// ADR 0059 and feature 0016, AC-15: the toolchain folders come only from the user's own Saffron settings, detected when
/// unset; every sandboxed command, an agent's <c>run</c> call and a workflow's <c>run</c> step alike, is given them; no
/// project file can add one; a folder the sandbox refuses shows its reason. Against a real SQLite file, the fake provider and
/// the stand-in sandbox (what the real one binds is tested in <c>Saffron.Sandbox.Tests</c>).
/// </summary>
public sealed class ToolchainSettingsTests : IAsyncDisposable
{
    private const string Task = "Make the tests pass";
    private const string Built = """{"summary":"Made it."}""";

    /// <summary>Where Saffron keeps the list: its settings table (ADR 0059, point 1).</summary>
    private const string SettingKey = "sandbox.toolchain_folders";

    private readonly EngineFixture _fixture;

    public ToolchainSettingsTests()
    {
        _fixture = new EngineFixture();
        _fixture.HomeDirectory = Path.Combine(_fixture.Root, "home");
        Directory.CreateDirectory(In(".dotnet"));
        Directory.CreateDirectory(In(".asdf"));
        Directory.CreateDirectory(In("sdk"));
        WorkflowFiles.Agent(HomeRoot, "developer", "  summary: { type: text }\n");
        WorkflowFiles.Agent(HomeRoot, "reviewer", "  summary: { type: text }\n");
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private IToolchainSettings Settings => _fixture.Engine.Toolchains;

    private string HomeRoot => Path.Combine(_fixture.HomeDirectory, AppIdentity.GlobalFolderName);

    private string In(string relative) => Path.Combine(_fixture.HomeDirectory, relative);

    public ValueTask DisposeAsync() => _fixture.DisposeAsync();

    [Fact]
    public async Task Unset_the_list_is_the_detected_defaults_that_exist_in_order()
    {
        await _fixture.StartAsync();

        ToolchainList list = await Settings.ReadAsync(Token);

        list.Detected.ShouldBeTrue();
        list.Folders.Select(row => (row.Path, row.Shown)).ShouldBe([(In(".dotnet"), "~/.dotnet"), (In(".asdf"), "~/.asdf")]);
    }

    [Fact]
    public async Task A_workflow_run_step_is_given_the_detected_folders()
    {
        WriteFlow("exit 0");
        await _fixture.StartAsync();

        await RunFlowAsync(new ScratchpadSource(), new Placement(WorkspaceKind.Scratchpad, null));

        RunPolicy().Toolchains.ShouldBe(new ToolchainRequest(_fixture.HomeDirectory, _fixture.Paths.DataDirectory, [In(".dotnet"), In(".asdf")]), new RequestComparer());
    }

    [Fact]
    public async Task The_provider_runtimes_own_folder_is_denied_with_the_deny_list()
    {
        WriteFlow("exit 0");
        await _fixture.StartAsync();

        await RunFlowAsync(new ScratchpadSource(), new Placement(WorkspaceKind.Scratchpad, null));

        RunPolicy().Toolchains!.RuntimeFolders.ShouldBe([_fixture.RuntimeFolder]);
    }

    [Fact]
    public async Task An_agents_run_call_is_given_the_same_folders()
    {
        await _fixture.StartAsync();

        await RunAgentCommandAsync();

        RunPolicy().Toolchains!.Folders.ShouldBe([In(".dotnet"), In(".asdf")]);
    }

    /// <summary>One agent turn that runs <c>true</c> through the run tool, allowed once; the self-test runs before it.</summary>
    private async System.Threading.Tasks.Task RunAgentCommandAsync()
    {
        TaskCompletionSource<CommandReply> reply = new(TaskCreationOptions.RunContinuationsAsynchronously);
        PermissionRequest request = FakeAsk.Command("c1", "true").Request;
        FakeTurn turn = new FakeTurn().Session();
        turn.Emit(new ToolCallStarted(request.CallId, request.Tool, request.Effect, request.Target, request.InputJson, request.Verdict));
        turn.Host(async (host, cancellationToken) => reply.TrySetResult(await host.RunCommandAsync(request, timeout: null, cancellationToken)));
        turn.Host(async (_, _) => await reply.Task);
        turn.Emit(new ToolResult("c1", ToolOutcome.Succeeded, "done", OmittedBlocks: 0)).Emit(new MessageStarted()).Emit(new MessageCompleted("Done.")).Emit(new TurnCompleted());
        _fixture.Provider.Enqueue(turn);
        ThreadId thread = await _fixture.StartThreadAsync("Run it");
        await using (ThreadView view = _fixture.Observe(thread))
        {
            await view.WaitForAsync(seen => seen.Approval is not null);
            (await _fixture.Engine.Threads.AnswerAsync(thread, view.Approval!.RequestSeq, ApprovalAnswer.AllowOnce, note: null, Token)).ShouldBe(AnswerResult.Accepted);
            await reply.Task.WaitAsync(Token);
            await view.WaitForStateAsync(ThreadState.Done);
        }
    }

    [Fact]
    public async Task An_added_folder_is_kept_across_a_restart_and_given_to_the_next_command()
    {
        WriteFlow("exit 0");
        await _fixture.StartAsync();

        ToolchainList added = await Settings.AddAsync("~/sdk", Token);
        await _fixture.RestartAsync();
        await RunFlowAsync(new ScratchpadSource(), new Placement(WorkspaceKind.Scratchpad, null));

        added.Detected.ShouldBeFalse();
        (await Settings.ReadAsync(Token)).Folders.Select(row => row.Path).ShouldBe([In(".dotnet"), In(".asdf"), In("sdk")]);
        RunPolicy().Toolchains!.Folders.ShouldBe([In(".dotnet"), In(".asdf"), In("sdk")]);
    }

    [Fact]
    public async Task With_every_folder_removed_a_command_is_given_none()
    {
        WriteFlow("exit 0");
        await _fixture.StartAsync();

        await Settings.RemoveAsync(In(".dotnet"), Token);
        ToolchainList list = await Settings.RemoveAsync(In(".asdf"), Token);
        await RunFlowAsync(new ScratchpadSource(), new Placement(WorkspaceKind.Scratchpad, null));

        list.Folders.ShouldBeEmpty();
        list.Detected.ShouldBeFalse();
        RunPolicy().Toolchains.ShouldBeNull();
    }

    [Fact]
    public async Task A_path_that_is_not_a_full_path_is_not_added_and_says_why()
    {
        await _fixture.StartAsync();

        ToolchainList list = await Settings.AddAsync("sdk", Token);

        list.Problem.ShouldBe("Type a full path, starting with / or ~/.");
        list.Folders.Select(row => row.Path).ShouldBe([In(".dotnet"), In(".asdf")]);
        list.Detected.ShouldBeTrue();
    }

    [Fact]
    public async Task A_folder_the_sandbox_refuses_shows_its_reason()
    {
        _fixture.CommandSandbox.ToolchainRefusals[In(".ssh")] = new ToolchainRefusal(ToolchainRefusalKind.Denied, In(".ssh"));
        await _fixture.StartAsync();

        ToolchainList list = await Settings.AddAsync(In(".ssh"), Token);

        list.Folders.Single(row => row.Path == In(".ssh")).Refusal.ShouldBe("Refused: it is, or leads into, ~/.ssh, which commands never see.");
        list.Folders.Single(row => row.Path == In(".dotnet")).Refusal.ShouldBeNull();
    }

    [Fact]
    public async Task A_project_file_cannot_add_a_folder()
    {
        await _fixture.StartAsync();
        string project = Path.Combine(_fixture.Root, "projects", "cloned");
        Directory.CreateDirectory(project);
        string projectId = ((ProjectAdded)await _fixture.Engine.Workspace.AddProjectAsync(project, Token)).ProjectId;
        WorkflowFiles.Write(Path.Combine(project, AppIdentity.ProjectFolderName, "commands.yml"), $"check: exit 0\ntoolchains: {In(".ssh")}\n");
        await _fixture.AcceptCommandsFileAsync(projectId, $"check: exit 0\ntoolchains: {In(".ssh")}\n");
        WorkflowFiles.Write(Path.Combine(project, AppIdentity.ProjectFolderName, "settings.yml"), $"toolchains:\n  - {In(".ssh")}\n  - {In("sdk")}\n");
        WriteFlow("project.commands.check");

        await RunFlowAsync(new ProjectSource(projectId), new Placement(WorkspaceKind.Checkout, null));

        RunPolicy().Toolchains!.Folders.ShouldBe([In(".dotnet"), In(".asdf")]);
        (await Settings.ReadAsync(Token)).Folders.Select(row => row.Path).ShouldBe([In(".dotnet"), In(".asdf")]);
    }

    [Fact]
    public async Task A_command_is_told_the_folders_commands_can_write_the_projects_the_worktrees_and_the_scratchpad()
    {
        await _fixture.StartAsync();
        string project = Path.Combine(_fixture.Root, "projects", "mine");
        Directory.CreateDirectory(project);
        string projectId = ((ProjectAdded)await _fixture.Engine.Workspace.AddProjectAsync(project, Token)).ProjectId;
        WorkflowFiles.Write(Path.Combine(project, AppIdentity.ProjectFolderName, "commands.yml"), "check: exit 0\n");
        await _fixture.AcceptCommandsFileAsync(projectId, "check: exit 0\n");
        WriteFlow("project.commands.check");

        await RunFlowAsync(new ProjectSource(projectId), new Placement(WorkspaceKind.Checkout, null));

        RunPolicy().Toolchains!.WritableFolders.ShouldBe([project, _fixture.Paths.WorktreeRoot, _fixture.Paths.ScratchRoot], ignoreOrder: true);
    }

    [Fact]
    public async Task With_no_folder_listed_a_command_is_still_told_the_runtimes_own_folders_and_the_data_folder()
    {
        WriteFlow("exit 0");
        await _fixture.StartAsync();
        await Settings.RemoveAsync(In(".dotnet"), Token);
        await Settings.RemoveAsync(In(".asdf"), Token);

        await RunFlowAsync(new ScratchpadSource(), new Placement(WorkspaceKind.Scratchpad, null));

        (RunPolicy().Toolchains, RunPolicy().DataDirectory).ShouldBe((null, _fixture.Paths.DataDirectory));
        RunPolicy().RuntimeFolders.ShouldBe([_fixture.RuntimeFolder]);
    }

    [Theory]
    [InlineData("")]
    [InlineData("app")]
    public async Task A_my_checkout_command_is_shown_its_repositorys_settings_only_as_git_needs_them(string subfolder)
    {
        // ADR 0081: as a worktree's (R-054 b), in the checkout itself and in a project in a subfolder of it.
        await _fixture.StartAsync();
        string repository = Path.Combine(_fixture.Root, "projects", "own");
        string project = Path.Combine(repository, subfolder);
        string common = Path.Combine(repository, ".git");
        Directory.CreateDirectory(project);
        Directory.CreateDirectory(common);
        await File.WriteAllTextAsync(Path.Combine(common, "config"), "[core]\n\tfilemode = true\n[remote \"o\"]\n\turl = https://t:SECRET@example.invalid/r\n", Token);
        _fixture.Git.AddRepository(project, new Core.Git.RepositoryFacts(repository, common, common, subfolder, "main", null), [new BaseBranch("main", false)]);
        string projectId = ((ProjectAdded)await _fixture.Engine.Workspace.AddProjectAsync(project, Token)).ProjectId;
        WriteFlow("exit 0");

        await RunFlowAsync(new ProjectSource(projectId), new Placement(WorkspaceKind.Checkout, null));

        RunPolicy().Files.ShouldBe([new SandboxFile(Path.Combine(common, "config"), "[core]\n\trepositoryformatversion = 0\n\tfilemode = true\n")]);
    }

    [Fact]
    public async Task A_project_in_a_repository_whose_root_the_sandbox_never_shows_is_given_no_repository_and_no_rest_of_the_tree() =>
        await RunInARepositoryTheSandboxRefusesAsync(sandbox => sandbox.NeverShown = [Path.Combine(_fixture.Root, "projects", "dotfiles")]);

    [Fact]
    public async Task A_project_in_a_repository_whose_root_sits_inside_a_masked_folder_is_given_no_repository_and_no_rest_of_the_tree() =>
        await RunInARepositoryTheSandboxRefusesAsync(sandbox => sandbox.NotInside = [Path.Combine(_fixture.Root, "projects")]);

    private async System.Threading.Tasks.Task RunInARepositoryTheSandboxRefusesAsync(Action<FakeCommandSandbox> refuse)
    {
        await _fixture.StartAsync();
        string repository = Path.Combine(_fixture.Root, "projects", "dotfiles");
        string project = Path.Combine(repository, "app");
        Directory.CreateDirectory(project);
        string common = Path.Combine(repository, ".git");
        Directory.CreateDirectory(common);
        _fixture.Git.AddRepository(project, new Core.Git.RepositoryFacts(repository, common, common, "app", "main", null), [new BaseBranch("main", false)]);
        refuse(_fixture.CommandSandbox);
        string projectId = ((ProjectAdded)await _fixture.Engine.Workspace.AddProjectAsync(project, Token)).ProjectId;
        WorkflowFiles.Write(Path.Combine(project, AppIdentity.ProjectFolderName, "commands.yml"), "check: exit 0\n");
        await _fixture.AcceptCommandsFileAsync(projectId, "check: exit 0\n");
        WriteFlow("project.commands.check");

        await RunFlowAsync(new ProjectSource(projectId), new Placement(WorkspaceKind.Checkout, null));

        RunPolicy().ReadOnlyAround.ShouldBeEmpty();
        RunPolicy().Environment["GIT_DIR"].ShouldBe(Path.Combine(_fixture.Paths.DataDirectory, CommandPolicy.NoRepositoryFolder));
        RunPolicy().ReadOnlyInside.ShouldBeEmpty();
    }

    [Fact]
    public async Task The_settings_check_each_folder_against_the_folders_commands_can_write()
    {
        await _fixture.StartAsync();
        string project = Path.Combine(_fixture.Root, "projects", "mine");
        Directory.CreateDirectory(project);
        await _fixture.Engine.Workspace.AddProjectAsync(project, Token);
        _fixture.CommandSandbox.ToolchainChecks.Clear();

        await Settings.ReadAsync(Token);

        _fixture.CommandSandbox.ToolchainChecks.ShouldNotBeEmpty();
        _fixture.CommandSandbox.ToolchainChecks.ShouldAllBe(check => check.Around.WritableFolders.Contains(project) && check.Around.RuntimeFolders.Contains(_fixture.RuntimeFolder));
    }

    [Fact]
    public async Task An_unreadable_stored_list_is_an_empty_list_with_a_problem_not_the_detected_folders()
    {
        WriteFlow("exit 0");
        await _fixture.StartAsync();
        _fixture.Execute($"INSERT INTO setting (key, value_json, updated_at) VALUES ('{SettingKey}', 'not json', 0)");
        await _fixture.RestartAsync();

        ToolchainList list = await Settings.ReadAsync(Token);
        await RunFlowAsync(new ScratchpadSource(), new Placement(WorkspaceKind.Scratchpad, null));

        list.Folders.ShouldBeEmpty();
        list.Detected.ShouldBeFalse();
        list.Problem.ShouldBe("Saffron couldn't read the saved list of folders, so commands see none of them. Add them again.");
        RunPolicy().Toolchains.ShouldBeNull();
    }

    [Fact]
    public async Task A_change_after_an_unreadable_list_is_saved_and_clears_the_problem()
    {
        await _fixture.StartAsync();
        _fixture.Execute($"INSERT INTO setting (key, value_json, updated_at) VALUES ('{SettingKey}', '[1,2]', 0)");
        await _fixture.RestartAsync();

        ToolchainList list = await Settings.AddAsync("~/sdk", Token);

        list.Folders.Select(row => row.Path).ShouldBe([In("sdk")]);
        list.Problem.ShouldBeNull();
    }

    [Fact]
    public async Task A_path_with_a_colon_is_not_added_and_says_why()
    {
        await _fixture.StartAsync();

        ToolchainList list = await Settings.AddAsync("~/odd:bin", Token);

        list.Problem.ShouldBe("A path with a colon (:) can't be listed: commands find programs by a list of folders split at colons.");
        list.Folders.Select(row => row.Path).ShouldBe([In(".dotnet"), In(".asdf")]);
    }

    [Fact]
    public async Task The_self_test_runs_with_the_listed_folders_and_never_probes_one_of_them_as_hidden()
    {
        // Only the listed folders in the home folder: none of them is an entry the self-test may expect to be hidden.
        Directory.Delete(In("sdk"));
        Directory.Delete(HomeRoot, recursive: true);
        await _fixture.StartAsync();
        Directory.EnumerateFileSystemEntries(_fixture.HomeDirectory).Order(StringComparer.Ordinal).ShouldBe([In(".asdf"), In(".dotnet")]);

        await RunAgentCommandAsync();

        SandboxPolicy selfTest = _fixture.CommandSandbox.Started.First(policy => policy.WorkingDirectory.EndsWith("sandbox-check", StringComparison.Ordinal));
        selfTest.Toolchains!.Folders.ShouldBe([In(".dotnet"), In(".asdf")]);
        _fixture.CommandSandbox.SelfTestHiddenPaths.ShouldBe([_fixture.Paths.DatabaseFile]);
    }

    [Fact]
    public async Task The_self_test_still_probes_an_entry_of_the_home_folder_that_is_not_listed()
    {
        Directory.Delete(In("sdk"));
        Directory.Delete(HomeRoot, recursive: true);
        File.WriteAllText(In("notes.txt"), "x");
        await _fixture.StartAsync();

        await RunAgentCommandAsync();

        _fixture.CommandSandbox.SelfTestHiddenPaths.ShouldBe([_fixture.Paths.DatabaseFile, In("notes.txt")]);
    }

    /// <summary>The run step's command, not the self-test's.</summary>
    private SandboxPolicy RunPolicy() =>
        _fixture.CommandSandbox.Started.Last(policy => !policy.WorkingDirectory.EndsWith("sandbox-check", StringComparison.Ordinal));

    private async System.Threading.Tasks.Task RunFlowAsync(ThreadSource source, Placement placement)
    {
        _fixture.Provider.Enqueue(FakeTurn.Returning(Built));
        _fixture.Provider.Enqueue(FakeTurn.Returning(Built));
        StartThreadResult result = await _fixture.Engine.Threads.StartAsync(source, Task, placement, "workflow:flow", Token);
        ThreadId thread = result.ShouldBeOfType<ThreadStarted>().Id;
        await using ThreadView view = _fixture.Observe(thread);

        // The check before the change and the step's run are each allowed as they ask: a project whose last commit does not
        // list the command (feature 0026, round 3) is asked every time.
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

    /// <summary>developer, then the run step <c>tests</c>, then reviewer.</summary>
    private void WriteFlow(string command) =>
        WorkflowFiles.Write(Path.Combine(HomeRoot, "workflows", "flow.yml"), $$"""
            name: Checked
            steps:
              - agent: developer
              - id: tests
                run: "{{command}}"
              - agent: reviewer
            """);

    private sealed class RequestComparer : IEqualityComparer<ToolchainRequest?>
    {
        public bool Equals(ToolchainRequest? x, ToolchainRequest? y) =>
            x is not null && y is not null && x.HomeDirectory == y.HomeDirectory && x.DataDirectory == y.DataDirectory && x.Folders.SequenceEqual(y.Folders);

        public int GetHashCode(ToolchainRequest? obj) => 0;
    }
}
