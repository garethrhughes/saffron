using Saffron.Contracts.Hosting;
using Saffron.Contracts.Threads;
using Saffron.Contracts.Workspace;
using Saffron.Core.Projects;
using Saffron.Core.Storage;
using Saffron.Core.Workflows;
using Saffron.Engine.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Engine.Tests;

/// <summary>
/// Feature 0034, AC-1 to AC-4, AC-12 and AC-13 (ADR 0074 points 1, 4, 5 and 8): a project's commands are detected when it is
/// added and again at a thread's start when its marker files changed; the run step, the starting check, <c>optional:</c> and
/// a workflow's required commands read the effective set; a thread keeps the set it started with. Against a real SQLite
/// file, the fake provider, a fake detector and the stand-in sandbox, which runs each command as a plain child process.
/// </summary>
public sealed class ProjectCommandsTests : IAsyncDisposable
{
    private const string Task = "Make the tests pass";
    private const string Built = """{"summary":"Made it."}""";

    private readonly EngineFixture _fixture = new();
    private readonly TaskCompletionSource _detected = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private string _projectId = string.Empty;

    public ProjectCommandsTests()
    {
        _fixture.HomeDirectory = Path.Combine(_fixture.Root, "home");
        _fixture.Signals.CommandsDetected = () => _detected.TrySetResult();
        Project = Path.Combine(_fixture.Root, "projects", "plain");
        Directory.CreateDirectory(Project);
        WorkflowFiles.Agent(HomeRoot, "developer", "  summary: { type: text }\n");
        WorkflowFiles.Agent(HomeRoot, "reviewer", "  summary: { type: text }\n");
        Flow("""
            name: Checked
            steps:
              - agent: developer
              - id: tests
                run: project.commands.check
              - agent: reviewer
            """);
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private string Project { get; }

    private string HomeRoot => Path.Combine(_fixture.HomeDirectory, AppIdentity.GlobalFolderName);

    private IThreadService Threads => _fixture.Engine.Threads;

    public ValueTask DisposeAsync() => _fixture.DisposeAsync();

    // --- AC-1: detect on add

    [Fact]
    public async Task Adding_a_project_detects_its_commands_and_stores_them_with_the_fingerprint()
    {
        _fixture.CommandDetector.Set(Project, "fp-1", ("build", "dotnet build"), ("test", "dotnet test"));
        await _fixture.StartAsync();

        await AddProjectAsync();
        await _detected.Task.WaitAsync(Token);
        StoredProjectCommands stored = await _fixture.Store.ReadProjectCommandsAsync(_projectId, Token);

        stored.Commands.ShouldBe([new StoredProjectCommand("build", "dotnet build", ProjectCommandSource.Detected), new StoredProjectCommand("test", "dotnet test", ProjectCommandSource.Detected)]);
        stored.State.Fingerprint.ShouldBe("fp-1");
    }

    [Fact]
    public async Task Adding_a_project_does_not_wait_for_its_detection()
    {
        TaskCompletionSource release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _fixture.CommandDetector.Held = release.Task;
        _fixture.CommandDetector.Set(Project, "fp-1", ("test", "dotnet test"));
        await _fixture.StartAsync();

        AddProjectResult added = await _fixture.Engine.Workspace.AddProjectAsync(Project, Token);
        await _fixture.CommandDetector.Began.Task.WaitAsync(Token);

        added.ShouldBeOfType<ProjectAdded>();
        (await _fixture.Store.ReadProjectCommandsAsync(((ProjectAdded)added).ProjectId, Token)).Commands.ShouldBeEmpty();
        release.SetResult();
        await _detected.Task.WaitAsync(Token);
    }

    [Fact]
    public async Task A_detection_that_fails_leaves_no_commands_and_is_logged_by_its_event_id_and_code_only()
    {
        _fixture.CommandDetector.DetectFails = new IOException("secretcanary in /home/someone/project/package.json");
        await _fixture.StartAsync();

        await AddProjectAsync();
        await _detected.Task.WaitAsync(Token);
        StoredProjectCommands stored = await _fixture.Store.ReadProjectCommandsAsync(_projectId, Token);
        await _fixture.CloseAsync();

        stored.Commands.ShouldBeEmpty();
        EngineFixture.FilesContaining(_fixture.LogDirectory, "secretcanary").ShouldBeEmpty();
        string log = string.Concat(Directory.GetFiles(_fixture.LogDirectory).Select(File.ReadAllText));
        log.ShouldContain("\"Id\":1136");
        log.ShouldContain("IOException");
    }

    [Fact]
    public async Task The_log_names_the_outcome_the_toolchain_and_the_command_names_and_never_a_line()
    {
        // AC-12.
        _fixture.CommandDetector.Set(Project, "fp-1", ("build", "linecanary build"), ("test", "linecanary test"));
        await _fixture.StartAsync();

        await AddProjectAsync();
        await _detected.Task.WaitAsync(Token);
        await _fixture.CloseAsync();

        EngineFixture.FilesContaining(_fixture.LogDirectory, "linecanary").ShouldBeEmpty();
        EngineFixture.FilesContaining(_fixture.LogDirectory, Project).ShouldBeEmpty();
        string log = string.Concat(Directory.GetFiles(_fixture.LogDirectory).Select(File.ReadAllText));
        log.ShouldContain("\"Id\":1135");
        log.ShouldContain("build,test");
        log.ShouldContain("fake");
    }

    [Fact]
    public async Task Lines_and_names_that_break_the_rules_are_dropped_and_the_log_counts_them_without_their_text()
    {
        // AC-12: a detector's own text never reaches the log, not even its toolchain label.
        _fixture.CommandDetector.Set(Project, new ProjectCommandDetection(
            [new ProjectCommandLine("check", "exit 0"), new ProjectCommandLine("test", "make test\nrm -rf canary"), new ProjectCommandLine("bad name canary", "exit 0")],
            "fp-1", "npm; canary /home/x"));
        await _fixture.StartAsync();

        await AddProjectAsync();
        await _detected.Task.WaitAsync(Token);
        StoredProjectCommands stored = await _fixture.Store.ReadProjectCommandsAsync(_projectId, Token);
        await _fixture.CloseAsync();

        stored.Commands.ShouldBe([new StoredProjectCommand("check", "exit 0", ProjectCommandSource.Detected)]);
        EngineFixture.FilesContaining(_fixture.LogDirectory, "canary").ShouldBeEmpty();
        string log = string.Concat(Directory.GetFiles(_fixture.LogDirectory).Select(File.ReadAllText));
        log.ShouldContain("\"Toolchain\":\"other\"");
        log.ShouldContain("\"Dropped\":2");
    }

    [Fact]
    public async Task A_project_removed_while_its_detection_runs_keeps_no_commands()
    {
        TaskCompletionSource release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _fixture.CommandDetector.Held = release.Task;
        _fixture.CommandDetector.Set(Project, "fp-1", ("check", "exit 0"));
        await _fixture.StartAsync();
        await AddProjectAsync();
        await _fixture.CommandDetector.Began.Task.WaitAsync(Token);

        (await _fixture.Engine.Workspace.RemoveProjectAsync(_projectId, Token)).ShouldBe(RemoveProjectResult.Removed);
        release.SetResult();
        await _detected.Task.WaitAsync(Token);

        StoredProjectCommands stored = await _fixture.Store.ReadProjectCommandsAsync(_projectId, Token);
        stored.Commands.ShouldBeEmpty();
        stored.State.ShouldBe(ProjectCommandsState.None);
        _fixture.Column($"SELECT count(*) FROM project_commands_state WHERE project_id = '{_projectId}'").ShouldBe(["0"]);
        _fixture.Engine.HoldsProjectCommands(_projectId).ShouldBeFalse();
    }

    // --- AC-2: detect again on change

    [Fact]
    public async Task A_threads_start_detects_again_when_the_marker_files_changed()
    {
        _fixture.CommandDetector.Set(Project, "fp-1", ("check", "exit 1"));
        await StartAndAddAsync();
        _fixture.CommandDetector.Set(Project, "fp-2", ("check", "exit 0"));
        _fixture.Provider.Enqueue(FakeTurn.Returning(Built));
        _fixture.Provider.Enqueue(FakeTurn.Returning(Built));

        ThreadId thread = await StartWorkflowAsync();
        await AnswerEveryApprovalAsync(thread, ApprovalAnswer.AllowOnce, ThreadState.Done);

        (_fixture.CommandDetector.Detections, _fixture.CommandDetector.Looks).ShouldBe((2, 2), "as it was added and as the thread started, once each");
        OutputField("tests", "exit_code").ShouldBe("0");
        (await _fixture.Store.ReadProjectCommandsAsync(_projectId, Token)).State.Fingerprint.ShouldBe("fp-2");
    }

    [Fact]
    public async Task An_agent_threads_start_detects_again_and_its_copy_and_preamble_have_the_new_line()
    {
        // Infosec over feature 0034, I-1: an agent thread, not only a workflow's, compares the fingerprint at its start.
        _fixture.CommandDetector.Set(Project, "fp-1", ("check", "exit 1"));
        await StartAndAddAsync();
        _fixture.CommandDetector.Set(Project, "fp-2", ("check", "exit 0"));

        ThreadId thread = await RunAgentThreadAsync();

        (await _fixture.Store.ReadThreadProjectCommandsAsync(thread.Value, Token)).ShouldBe([new ProjectCommand("check", "exit 0", ProjectCommandSource.Detected, Accepted: true)]);
        string sent = _fixture.Provider.Requests.Single().UserMessage;
        (sent.Contains("exit 0", StringComparison.Ordinal), sent.Contains("exit 1", StringComparison.Ordinal)).ShouldBe((true, false));
    }

    [Fact]
    public async Task A_cancelled_start_does_not_wait_for_a_stuck_fingerprint()
    {
        _fixture.CommandDetector.Set(Project, "fp-1", ("check", "exit 0"));
        await StartAndAddAsync();
        TaskCompletionSource stuck = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _fixture.CommandDetector.FingerprintHeld = stuck.Task;
        using CancellationTokenSource cancel = new();
        try
        {
            Task<StartThreadResult> start = Threads.StartAsync(new ProjectSource(_projectId), Task, new Placement(WorkspaceKind.Checkout, null), cancel.Token);
            await _fixture.CommandDetector.FingerprintBegan.Task.WaitAsync(Token);
            await cancel.CancelAsync();

            (await start.WaitAsync(Token)).ShouldBeOfType<ThreadStartCancelled>();
        }
        finally
        {
            stuck.SetResult();
        }
    }

    [Fact]
    public async Task A_threads_start_does_not_detect_again_when_the_fingerprint_is_the_same()
    {
        _fixture.CommandDetector.Set(Project, "fp-1", ("test", "dotnet test"));
        await StartAndAddAsync();

        await RunAgentThreadAsync();

        _fixture.CommandDetector.Detections.ShouldBe(1);
    }

    [Fact]
    public async Task Detecting_again_at_a_threads_start_keeps_an_agents_and_the_users_commands()
    {
        _fixture.CommandDetector.Set(Project, "fp-1", ("build", "make"));
        await StartAndAddAsync();
        await _fixture.Store.WriteAsync(
            new WriteCommand([new SetAgentProjectCommands(_projectId, [new ProjectCommandLine("lint", "make lint")]), new SetUserProjectCommand(_projectId, "test", "mine")], Flush: true), Token);
        _fixture.CommandDetector.Set(Project, "fp-2", ("build", "cargo build"));

        await RunAgentThreadAsync();

        (await _fixture.Store.ReadProjectCommandsAsync(_projectId, Token)).Commands.OrderBy(command => command.Name).ShouldBe(
            [new StoredProjectCommand("build", "cargo build", ProjectCommandSource.Detected), new StoredProjectCommand("lint", "make lint", ProjectCommandSource.Agent),
             new StoredProjectCommand("test", "mine", ProjectCommandSource.User)]);
    }

    [Fact]
    public async Task A_thread_starts_with_the_stored_commands_when_the_fingerprint_cannot_be_taken()
    {
        _fixture.CommandDetector.Set(Project, "fp-1", ("check", "exit 0"));
        await StartAndAddAsync();
        _fixture.CommandDetector.FingerprintFails = new IOException("fingerprintcanary");

        ThreadId thread = await RunAgentThreadAsync();

        (await _fixture.Store.ReadThreadProjectCommandsAsync(thread.Value, Token)).ShouldBe([new ProjectCommand("check", "exit 0", ProjectCommandSource.Detected, Accepted: true)]);
        await _fixture.CloseAsync();
        _fixture.CommandDetector.Detections.ShouldBe(1);
        string log = string.Concat(Directory.GetFiles(_fixture.LogDirectory).Select(File.ReadAllText));
        log.ShouldContain("\"Id\":1136");
        log.ShouldContain("\"Stage\":\"fingerprint\"");
        log.ShouldNotContain("fingerprintcanary");
    }

    [Fact]
    public async Task A_thread_starts_with_the_stored_commands_when_detecting_again_fails()
    {
        _fixture.CommandDetector.Set(Project, "fp-1", ("check", "exit 0"));
        await StartAndAddAsync();
        _fixture.CommandDetector.Set(Project, "fp-2", ("check", "exit 1"));
        _fixture.CommandDetector.DetectFails = new IOException("detectcanary");

        ThreadId thread = await RunAgentThreadAsync();

        (await _fixture.Store.ReadThreadProjectCommandsAsync(thread.Value, Token)).ShouldBe([new ProjectCommand("check", "exit 0", ProjectCommandSource.Detected, Accepted: true)]);
        await _fixture.CloseAsync();
        string log = string.Concat(Directory.GetFiles(_fixture.LogDirectory).Select(File.ReadAllText));
        log.ShouldContain("\"Id\":1136");
        log.ShouldContain("\"Stage\":\"detect\"");
        log.ShouldNotContain("detectcanary");
    }

    // --- AC-3: precedence, and every reader of the effective set

    [Fact]
    public async Task A_detected_check_runs_as_the_starting_check_and_as_the_workflows_step()
    {
        _fixture.CommandDetector.Set(Project, "fp-1", ("check", "exit 0"));
        await StartAndAddAsync();
        _fixture.Provider.Enqueue(FakeTurn.Returning(Built));
        _fixture.Provider.Enqueue(FakeTurn.Returning(Built));

        ThreadId thread = await StartWorkflowAsync();
        await AnswerEveryApprovalAsync(thread, ApprovalAnswer.AllowOnce, ThreadState.Done);

        Steps().ShouldBe([StartingCheck.StepId, "developer", "tests", "reviewer"]);
        OutputField(StartingCheck.StepId, "exit_code").ShouldBe("0");
    }

    [Fact]
    public async Task The_projects_own_commands_file_wins_over_a_detected_command()
    {
        // AC-13: Saffron's own repository keeps its .saffron/commands.yml.
        WorkflowFiles.Write(Path.Combine(Project, AppIdentity.ProjectFolderName, "commands.yml"), "check: \"exit 0\"\n");
        _fixture.CommandDetector.Set(Project, "fp-1", ("check", "exit 3"));
        await StartAndAddAsync();
        _fixture.Provider.Enqueue(FakeTurn.Returning(Built));
        _fixture.Provider.Enqueue(FakeTurn.Returning(Built));

        ThreadId thread = await StartWorkflowAsync();
        await AnswerEveryApprovalAsync(thread, ApprovalAnswer.AllowOnce, ThreadState.Done);

        OutputField("tests", "exit_code").ShouldBe("0");
    }

    [Fact]
    public async Task The_users_command_wins_over_the_projects_commands_file()
    {
        WorkflowFiles.Write(Path.Combine(Project, AppIdentity.ProjectFolderName, "commands.yml"), "check: \"exit 3\"\n");
        await StartAndAddAsync();
        await _fixture.Store.WriteAsync(new WriteCommand([new SetUserProjectCommand(_projectId, "check", "exit 0")], Flush: true), Token);
        _fixture.Provider.Enqueue(FakeTurn.Returning(Built));
        _fixture.Provider.Enqueue(FakeTurn.Returning(Built));

        ThreadId thread = await StartWorkflowAsync();
        await AnswerEveryApprovalAsync(thread, ApprovalAnswer.AllowOnce, ThreadState.Done);

        OutputField("tests", "exit_code").ShouldBe("0");
    }

    [Fact]
    public async Task An_agents_command_wins_over_a_detected_one()
    {
        _fixture.CommandDetector.Set(Project, "fp-1", ("check", "exit 3"));
        await StartAndAddAsync();
        await _fixture.Store.WriteAsync(new WriteCommand([new SetAgentProjectCommands(_projectId, [new ProjectCommandLine("check", "exit 0")])], Flush: true), Token);
        _fixture.Provider.Enqueue(FakeTurn.Returning(Built));
        _fixture.Provider.Enqueue(FakeTurn.Returning(Built));

        ThreadId thread = await StartWorkflowAsync();
        await AnswerEveryApprovalAsync(thread, ApprovalAnswer.AllowOnce, ThreadState.Done);

        OutputField("tests", "exit_code").ShouldBe("0");
    }

    [Fact]
    public async Task An_optional_step_runs_a_detected_command()
    {
        Flow("""
            name: Checked
            steps:
              - agent: developer
              - id: tests
                run: project.commands.test
                optional: true
            """);
        _fixture.CommandDetector.Set(Project, "fp-1", ("test", "exit 0"));
        await StartAndAddAsync();
        _fixture.Provider.Enqueue(FakeTurn.Returning(Built));

        ThreadId thread = await StartWorkflowAsync();
        await AnswerEveryApprovalAsync(thread, ApprovalAnswer.AllowOnce, ThreadState.Done);

        Steps().ShouldBe(["developer", "tests"]);
    }

    [Fact]
    public async Task A_workflow_whose_required_command_no_source_gives_is_refused_as_before()
    {
        // Feature 0034, AC-8: once command-finder has looked and found none; before that it runs first.
        _fixture.CommandDetector.Set(Project, "fp-1", ("build", "make"));
        await StartAndAddAsync();
        await _fixture.MarkCommandFinderRanAsync(_projectId);

        StartThreadResult result = await Threads.StartAsync(new ProjectSource(_projectId), Task, new Placement(WorkspaceKind.Checkout, null), "workflow:flow", Token);

        result.ShouldBeOfType<AgentRefused>().Reason.ShouldContain(RunBlock.ProjectCommandsPrefix + "check");
        _fixture.Column("SELECT count(*) FROM thread").ShouldBe(["0"]);
    }

    [Fact]
    public async Task A_workflow_that_needs_a_detected_command_is_listed_as_ready()
    {
        _fixture.CommandDetector.Set(Project, "fp-1", ("check", "make check"));
        await StartAndAddAsync();

        IReadOnlyList<AgentChoice> choices = await Threads.ListAgentsAsync(new ProjectSource(_projectId), Token);

        choices.Single(choice => choice.Key == "workflow:flow").Unavailable.ShouldBeNull();
    }

    [Fact]
    public async Task A_workflow_is_listed_as_ready_once_an_agents_command_is_stored_after_the_project_was_added()
    {
        await StartAndAddAsync();
        await _fixture.Store.WriteAsync(new WriteCommand([new SetAgentProjectCommands(_projectId, [new ProjectCommandLine("check", "make check")])], Flush: true), Token);

        IReadOnlyList<AgentChoice> choices = await Threads.ListAgentsAsync(new ProjectSource(_projectId), Token);

        choices.Single(choice => choice.Key == "workflow:flow").Unavailable.ShouldBeNull();
    }

    // --- AC-4: the copy

    [Fact]
    public async Task A_threads_copy_holds_each_command_with_its_source_and_acceptance()
    {
        WorkflowFiles.Write(Path.Combine(Project, AppIdentity.ProjectFolderName, "commands.yml"), "test: npm test\n");
        _fixture.CommandDetector.Set(Project, "fp-1", ("build", "npm run build"), ("test", "detected test"));
        await StartAndAddAsync();

        ThreadId thread = await RunAgentThreadAsync();

        (await _fixture.Store.ReadThreadProjectCommandsAsync(thread.Value, Token)).ShouldBe(
            [new ProjectCommand("test", "npm test", ProjectCommandSource.Repository, Accepted: false), new ProjectCommand("build", "npm run build", ProjectCommandSource.Detected, Accepted: true)]);
    }

    [Fact]
    public async Task The_projects_file_is_accepted_in_the_copy_when_its_hash_is_the_accepted_one()
    {
        const string File = "test: npm test\n";
        WorkflowFiles.Write(Path.Combine(Project, AppIdentity.ProjectFolderName, "commands.yml"), File);
        await StartAndAddAsync();
        await _fixture.Store.WriteAsync(new WriteCommand([new AcceptProjectCommandsFile(_projectId, Sha256(File))], Flush: true), Token);

        ThreadId thread = await RunAgentThreadAsync();

        _fixture.Engine.ThreadProjectCommands(thread)!.Find("test")!.Accepted.ShouldBeTrue();
    }

    [Fact]
    public async Task A_scratchpad_thread_has_no_project_commands()
    {
        await _fixture.StartAsync();

        ThreadId thread = await _fixture.RunThreadAsync(Task);

        _fixture.Engine.ThreadProjectCommands(thread)!.All.ShouldBeEmpty();
        (await _fixture.Store.ReadThreadProjectCommandsAsync(thread.Value, Token)).ShouldBeNull();
    }

    [Fact]
    public async Task A_restarted_thread_runs_the_commands_it_started_with_after_the_store_and_file_change()
    {
        Flow("""
            name: Checked
            steps:
              - agent: developer
              - id: ok
                gate:
                  show: [developer.summary]
              - id: tests
                run: project.commands.test
            """);
        _fixture.CommandDetector.Set(Project, "fp-1", ("test", "exit 0"));
        await StartAndAddAsync();
        _fixture.Provider.Enqueue(FakeTurn.Returning(Built));
        ThreadId thread = await StartWorkflowAsync();
        await using (ThreadView view = _fixture.Observe(thread))
        {
            await view.WaitForAsync(shown => shown.Gate is not null);
        }

        _fixture.CommandDetector.Set(Project, "fp-2", ("test", "exit 3"));
        WorkflowFiles.Write(Path.Combine(Project, AppIdentity.ProjectFolderName, "commands.yml"), "test: \"exit 4\"\n");
        await _fixture.Store.WriteAsync(new WriteCommand([new SetUserProjectCommand(_projectId, "test", "exit 5")], Flush: true), Token);
        await _fixture.RestartAsync();
        await using (ThreadView view = _fixture.Observe(thread))
        {
            await view.WaitForAsync(shown => shown.Gate is not null);
            (await Threads.AnswerGateAsync(thread, view.Gate!.RequestSeq, new GateAnswer(GateAnswers.Accept), Token)).ShouldBe(SendBlock.None);
        }

        await AnswerEveryApprovalAsync(thread, ApprovalAnswer.AllowOnce, ThreadState.Done);

        OutputField("tests", "exit_code").ShouldBe("0");
        _fixture.Engine.ThreadProjectCommands(thread)!.Find("test").ShouldBe(new ProjectCommand("test", "exit 0", ProjectCommandSource.Detected, Accepted: true));
    }

    [Fact]
    public async Task A_thread_stored_before_this_feature_loads_its_files_commands_as_the_repositorys()
    {
        const string File = "check: dotnet test\n";
        WorkflowFiles.Write(Path.Combine(Project, AppIdentity.ProjectFolderName, "commands.yml"), File);
        await StartAndAddAsync();
        ThreadId thread = await RunAgentThreadAsync();
        _fixture.Execute("DELETE FROM thread_project_commands");
        await _fixture.Store.WriteAsync(new WriteCommand([new AcceptProjectCommandsFile(_projectId, Sha256(File))], Flush: true), Token);

        await _fixture.RestartAsync();

        _fixture.Engine.ThreadProjectCommands(thread)!.All.ShouldBe([new ProjectCommand("check", "dotnet test", ProjectCommandSource.Repository, Accepted: true)]);
    }

    [Fact]
    public async Task A_workflow_thread_stored_before_this_feature_still_runs_its_files_command()
    {
        Flow("""
            name: Checked
            steps:
              - agent: developer
              - id: ok
                gate:
                  show: [developer.summary]
              - id: tests
                run: project.commands.test
            """);
        WorkflowFiles.Write(Path.Combine(Project, AppIdentity.ProjectFolderName, "commands.yml"), "test: \"exit 0\"\n");
        await StartAndAddAsync();
        await _fixture.Store.WriteAsync(new WriteCommand([new AcceptProjectCommandsFile(_projectId, Sha256("test: \"exit 0\"\n"))], Flush: true), Token);
        _fixture.Provider.Enqueue(FakeTurn.Returning(Built));
        ThreadId thread = await StartWorkflowAsync();
        await using (ThreadView view = _fixture.Observe(thread))
        {
            await view.WaitForAsync(shown => shown.Gate is not null);
        }

        _fixture.Execute("DELETE FROM thread_project_commands");
        await _fixture.RestartAsync();
        await using (ThreadView view = _fixture.Observe(thread))
        {
            await view.WaitForAsync(shown => shown.Gate is not null);
            (await Threads.AnswerGateAsync(thread, view.Gate!.RequestSeq, new GateAnswer(GateAnswers.Accept), Token)).ShouldBe(SendBlock.None);
        }

        await AnswerEveryApprovalAsync(thread, ApprovalAnswer.AllowOnce, ThreadState.Done);

        OutputField("tests", "exit_code").ShouldBe("0");
    }

    private void Flow(string text) => WorkflowFiles.Write(Path.Combine(HomeRoot, "workflows", "flow.yml"), text);

    private async System.Threading.Tasks.Task StartAndAddAsync()
    {
        await _fixture.StartAsync();
        await AddProjectAsync();
        await _detected.Task.WaitAsync(Token);
    }

    private async System.Threading.Tasks.Task AddProjectAsync() =>
        _projectId = ((ProjectAdded)await _fixture.Engine.Workspace.AddProjectAsync(Project, Token)).ProjectId;

    private async Task<ThreadId> StartWorkflowAsync()
    {
        StartThreadResult result = await Threads.StartAsync(new ProjectSource(_projectId), Task, new Placement(WorkspaceKind.Checkout, null), "workflow:flow", Token);
        return result.ShouldBeOfType<ThreadStarted>().Id;
    }

    private async Task<ThreadId> RunAgentThreadAsync()
    {
        StartThreadResult started = await Threads.StartAsync(new ProjectSource(_projectId), Task, new Placement(WorkspaceKind.Checkout, null), Token);
        ThreadId thread = started.ShouldBeOfType<ThreadStarted>().Id;
        await using ThreadView view = _fixture.Observe(thread);
        await NotNowAsync(thread, view);
        await view.WaitForStateAsync(ThreadState.Done);
        return thread;
    }

    /// <summary>Answers each approval as it is asked, until the thread rests at <paramref name="state"/>.</summary>
    private async System.Threading.Tasks.Task AnswerEveryApprovalAsync(ThreadId thread, ApprovalAnswer answer, ThreadState state)
    {
        await using ThreadView view = _fixture.Observe(thread);
        await NotNowAsync(thread, view);
        while (true)
        {
            await view.WaitWhileAtWorkAsync(seen => seen.Approval is not null || (seen.Header?.State == state && seen.Approval is null));
            if (view.Approval is not ApprovalCard card)
            {
                return;
            }

            (await Threads.AnswerAsync(thread, card.RequestSeq, answer, note: null, Token)).ShouldBe(AnswerResult.Accepted);
            await view.WaitForAsync(seen => seen.Approval?.RequestSeq != card.RequestSeq);
        }
    }

    /// <summary>Feature 0034, AC-7: a project file not accepted asks first; these tests go on with it not accepted.</summary>
    private async System.Threading.Tasks.Task NotNowAsync(ThreadId thread, ThreadView view)
    {
        await view.WaitForAsync(seen => seen.Header?.State is not null and not ThreadState.Draft);
        if (view.Gate is { Kind: GateCardKind.ProjectCommands } card)
        {
            (await Threads.AnswerGateAsync(thread, card.RequestSeq, new GateAnswer(GateAnswers.NotNow), Token)).ShouldBe(SendBlock.None);
            await view.WaitForAsync(seen => seen.Gate?.RequestSeq != card.RequestSeq);
        }
    }

    private static string Sha256(string text) => Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(text)));

    private IReadOnlyList<string> Steps() =>
        _fixture.Column("SELECT json_extract(payload_json, '$.step') FROM event WHERE kind = 'step_started' ORDER BY seq");

    private string OutputField(string step, string field) =>
        _fixture.Column($"SELECT json_extract(payload_json, '$.output.{field}') FROM event WHERE kind = 'step_finished' AND json_extract(payload_json, '$.step') = '{step}' ORDER BY seq DESC LIMIT 1").Single();
}
