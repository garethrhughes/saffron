using Saffron.Contracts.Hosting;
using Saffron.Contracts.Threads;
using Saffron.Contracts.Workspace;
using Saffron.Core.Commands;
using Saffron.Engine.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Engine.Tests;

/// <summary>
/// Feature 0016, section 6 (AC-6, AC-7, AC-12): a <c>run</c> step runs its command through Saffron's sandbox in the working
/// folder, asked for as an agent's command is; it completes with <c>{ exit_code, summary, output }</c> whatever the exit,
/// and fails, retryably, only when it is denied or cannot run. Against a real SQLite file, the fake provider and the
/// stand-in sandbox, which runs the command as a plain child process.
/// </summary>
public sealed class RunStepTests : IAsyncDisposable
{
    private const string Task = "Make the tests pass";
    private const string Built = """{"summary":"Made it."}""";
    private const string Command = "printf 'runcanary-out\\n'; exit 3";

    private readonly EngineFixture _fixture;

    public RunStepTests()
    {
        _fixture = new EngineFixture();
        _fixture.HomeDirectory = Path.Combine(_fixture.Root, "home");
        WorkflowFiles.Agent(HomeRoot, "developer", "  summary: { type: text }\n");
        WorkflowFiles.Agent(HomeRoot, "reviewer", "  summary: { type: text }\n");
        WorkflowFiles.Agent(HomeRoot, "fixer", "  summary: { type: text }\n");
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private IThreadService Threads => _fixture.Engine.Threads;

    private string HomeRoot => Path.Combine(_fixture.HomeDirectory!, AppIdentity.GlobalFolderName);

    public ValueTask DisposeAsync() => _fixture.DisposeAsync();

    [Fact]
    public async Task An_allowed_run_step_completes_with_its_exit_code_summary_and_output_and_the_walk_reads_them()
    {
        WriteFlow(Command);
        await _fixture.StartAsync();
        _fixture.Provider.Enqueue(FakeTurn.Returning(Built));
        _fixture.Provider.Enqueue(FakeTurn.Returning(Built));
        ThreadId thread = await StartAsync();
        await using (ThreadView view = _fixture.Observe(thread))
        {
            await view.WaitForAsync(seen => seen.Approval is not null);
            ApprovalCard card = view.Approval!;
            (card.Tool, card.Kind, card.Input, card.Workflow).ShouldBe(("Bash", ToolKind.Command, Command, "Checked"));
            (await Threads.AnswerAsync(thread, card.RequestSeq, ApprovalAnswer.AllowOnce, note: null, Token)).ShouldBe(AnswerResult.Accepted);
            await view.WaitForStateAsync(ThreadState.Done);

            // Section 6, as built: the run's row is the command row an agent's command draws; a run step has no header.
            view.Items.OfType<StepHeaderItem>().Select(header => header.Step).ShouldBe(["developer", "fixer"]);
            view.Items.OfType<ToolCallItem>().Single().ShouldSatisfyAllConditions(
                row => row.Target.ShouldBe(Command),
                row => row.Status.ShouldBe(ToolCallStatus.Failed));
        }

        Steps().ShouldBe(["developer", "tests", "fixer"]);
        Output("tests").ShouldBe("""{"exit_code":3,"summary":"Exited 3.","output":"runcanary-out\n"}""");
        _fixture.Provider.Requests.Count.ShouldBe(2);
        _fixture.Column("SELECT json_extract(payload_json, '$.agent') || ':' || coalesce(json_extract(payload_json, '$.begins'), '') FROM event WHERE kind = 'step_started' AND json_extract(payload_json, '$.step') = 'tests'")
            .ShouldBe([":"]);
        _fixture.Column("SELECT count(*) FROM event WHERE kind = 'tool_call' AND step_execution_id = (SELECT step_execution_id FROM event WHERE kind = 'step_started' AND json_extract(payload_json, '$.step') = 'tests')")
            .ShouldBe(["1"]);
        _fixture.CommandSandbox.Started.Count(policy => policy.WorkingDirectory == _fixture.Paths.ScratchDirectory(thread.Value)).ShouldBe(1);
    }

    [Fact]
    public async Task A_denied_run_fails_retryably_with_run_denied_and_Retry_asks_again()
    {
        WriteFlow("exit 0");
        await _fixture.StartAsync();
        _fixture.Provider.Enqueue(FakeTurn.Returning(Built));
        ThreadId thread = await StartAsync();
        await using ThreadView view = _fixture.Observe(thread);
        await view.WaitForAsync(seen => seen.Approval is not null);
        (await Threads.AnswerAsync(thread, view.Approval!.RequestSeq, ApprovalAnswer.Deny, note: null, Token)).ShouldBe(AnswerResult.Accepted);
        await view.WaitForStateAsync(ThreadState.Failed);

        view.Failure!.Kind.ShouldBe(RunErrorKind.RunDenied);
        view.Failure.CanRetry.ShouldBeTrue();
        _fixture.Column("SELECT json_extract(payload_json, '$.code') FROM event WHERE kind = 'error'").ShouldBe(["run_denied"]);
        _fixture.Column("SELECT json_extract(payload_json, '$.step') || ':' || json_extract(payload_json, '$.outcome') FROM event WHERE kind = 'step_finished' ORDER BY seq")
            .ShouldBe(["developer:completed", "tests:failed"]);

        _fixture.Provider.Enqueue(FakeTurn.Returning(Built));
        (await Threads.RetryAsync(thread, note: null, Token)).ShouldBe(SendBlock.None);
        await view.WaitForAsync(seen => seen.Approval is not null);
        (await Threads.AnswerAsync(thread, view.Approval!.RequestSeq, ApprovalAnswer.AllowOnce, note: null, Token)).ShouldBe(AnswerResult.Accepted);
        await view.WaitForStateAsync(ThreadState.Done);

        Steps().ShouldBe(["developer", "tests", "tests", "reviewer"]);
        _fixture.Provider.Requests.Count.ShouldBe(2);
    }

    [Fact]
    public async Task Always_allow_for_the_exact_command_runs_it_again_without_asking()
    {
        WorkflowFiles.Write(Path.Combine(HomeRoot, "workflows", "flow.yml"), """
            name: Twice
            steps:
              - loop:
                  until: tests.exit_code == 0
                  max_rounds: 2
                  on_exhausted: continue
                  steps:
                    - agent: developer
                    - id: tests
                      run: exit 1
            """);
        await _fixture.StartAsync();
        _fixture.Provider.Enqueue(FakeTurn.Returning(Built));
        _fixture.Provider.Enqueue(FakeTurn.Returning(Built));
        ThreadId thread = await StartAsync();
        await using ThreadView view = _fixture.Observe(thread);
        await view.WaitForAsync(seen => seen.Approval is not null);
        (await Threads.AnswerAsync(thread, view.Approval!.RequestSeq, ApprovalAnswer.AlwaysAllow, note: null, Token)).ShouldBe(AnswerResult.Accepted);
        await view.WaitForStateAsync(ThreadState.Done);

        _fixture.Column("SELECT count(*) FROM event WHERE kind = 'request'").ShouldBe(["1"]);
        _fixture.Column("SELECT json_extract(payload_json, '$.by') FROM event WHERE kind = 'decision' ORDER BY seq").ShouldBe(["user", "thread_rule"]);
        Rounds().ShouldBe(["developer:1", "tests:1", "developer:2", "tests:2"]);
    }

    [Fact]
    public async Task A_command_the_git_guard_refuses_fails_run_denied_without_asking()
    {
        WriteFlow("git push origin main");
        await _fixture.StartAsync();
        _fixture.Provider.Enqueue(FakeTurn.Returning(Built));
        ThreadId thread = await StartAsync();
        await using ThreadView view = _fixture.Observe(thread);
        await view.WaitForStateAsync(ThreadState.Failed);

        view.Failure!.Kind.ShouldBe(RunErrorKind.RunDenied);
        _fixture.Column("SELECT count(*) FROM event WHERE kind = 'request'").ShouldBe(["0"]);
        _fixture.CommandSandbox.Started.Count(policy => policy.WorkingDirectory == _fixture.Paths.ScratchDirectory(thread.Value)).ShouldBe(0);
    }

    [Fact]
    public async Task Where_the_sandbox_cannot_run_the_step_fails_retryably_with_its_reason_and_runs_nothing()
    {
        WriteFlow("exit 0");
        _fixture.CommandSandbox.Missing = SandboxReasons.UnsupportedPlatform;
        await _fixture.StartAsync();
        _fixture.Provider.Enqueue(FakeTurn.Returning(Built));
        ThreadId thread = await StartAsync();
        await using ThreadView view = _fixture.Observe(thread);
        await view.WaitForStateAsync(ThreadState.Failed);

        (view.Failure!.Kind, view.Failure.CanRetry).ShouldBe((RunErrorKind.RunFailed, true));
        _fixture.Column("SELECT json_extract(payload_json, '$.code') FROM event WHERE kind = 'error'").ShouldBe([SandboxReasons.UnsupportedPlatform]);
        _fixture.Column("SELECT count(*) FROM event WHERE kind = 'request'").ShouldBe(["0"]);
        view.Items.OfType<ToolCallItem>().Single().Tail.ShouldBe(SandboxMessages.For(SandboxReasons.UnsupportedPlatform));
    }

    [Fact]
    public async Task Pause_during_a_run_kills_the_command_and_stops_the_thread_at_the_step()
    {
        WriteFlow("sleep 300");
        await _fixture.StartAsync();
        _fixture.Provider.Enqueue(FakeTurn.Returning(Built));
        TaskCompletionSource<Task<int>> program = new(TaskCreationOptions.RunContinuationsAsynchronously);
        ThreadId thread = await StartAsync();
        await using ThreadView view = _fixture.Observe(thread);
        await view.WaitForAsync(seen => seen.Approval is not null);
        _fixture.CommandSandbox.NextProgram = program;
        (await Threads.AnswerAsync(thread, view.Approval!.RequestSeq, ApprovalAnswer.AllowOnce, note: null, Token)).ShouldBe(AnswerResult.Accepted);

        Task<int> exit = await program.Task.WaitAsync(Patience.Limit, Token);
        exit.IsCompleted.ShouldBeFalse();
        await Threads.PauseAsync(thread, Token);
        await view.WaitForStateAsync(ThreadState.Stopped);

        (await exit.WaitAsync(Patience.Limit, Token)).ShouldBe(137);
        _fixture.Column("SELECT json_extract(payload_json, '$.step') || ':' || json_extract(payload_json, '$.outcome') FROM event WHERE kind = 'step_finished' ORDER BY seq")
            .ShouldBe(["developer:completed", "tests:interrupted"]);
        view.Items.OfType<ToolCallItem>().Single().Status.ShouldBe(ToolCallStatus.Interrupted);
    }

    [Fact]
    public async Task A_project_command_runs_from_the_threads_copy_and_an_edit_after_the_start_changes_nothing()
    {
        // AC-7: the commands file is copied with the thread.
        await _fixture.StartAsync();
        string project = await AddProjectAsync();
        string commands = Path.Combine(project, AppIdentity.ProjectFolderName, "commands.yml");
        WorkflowFiles.Write(commands, "# Checks.\ncheck: printf 'copied\\n'\n");
        WriteFlow("project.commands.check");
        _fixture.Provider.Enqueue(FakeTurn.Returning(Built));
        _fixture.Provider.Enqueue(FakeTurn.Returning(Built));
        StartThreadResult result = await Threads.StartAsync(new ProjectSource(_projectId), Task, new Placement(WorkspaceKind.Checkout, null), "workflow:flow", Token);
        ThreadId thread = result.ShouldBeOfType<ThreadStarted>().Id;
        await using ThreadView view = _fixture.Observe(thread);
        await view.WaitForAsync(seen => seen.Approval is not null);
        File.WriteAllText(commands, "check: printf 'edited\\n'\n");

        view.Approval!.Input.ShouldBe("printf 'copied\\n'");
        (await Threads.AnswerAsync(thread, view.Approval.RequestSeq, ApprovalAnswer.AllowOnce, note: null, Token)).ShouldBe(AnswerResult.Accepted);
        await view.WaitForStateAsync(ThreadState.Done);

        Output("tests").ShouldBe("""{"exit_code":0,"summary":"Exited 0.","output":"copied\n"}""");
        _fixture.Column("SELECT count(*) FROM thread_definition WHERE kind = 'commands'").ShouldBe(["1"]);
    }

    [Fact]
    public async Task A_workflow_naming_a_project_command_cannot_be_chosen_in_the_Scratchpad()
    {
        WriteFlow("project.commands.check");
        await _fixture.StartAsync();

        AgentChoice workflow = (await Threads.ListAgentsAsync(new ScratchpadSource(), Token)).Single(choice => choice.Kind == AgentChoiceKind.Workflow);
        StartThreadResult started = await Threads.StartAsync(new ScratchpadSource(), Task, new Placement(WorkspaceKind.Scratchpad, null), "workflow:flow", Token);

        workflow.CanChoose.ShouldBeFalse();
        workflow.Unavailable.ShouldBe($"{AppIdentity.GlobalFolderName}/workflows/flow.yml, line 4: Runs project.commands.check, and a thread with no project has no project commands.");
        started.ShouldBeOfType<AgentRefused>();
    }

    [Fact]
    public async Task Neither_the_command_nor_its_output_is_logged()
    {
        // AC-12.
        WriteFlow("printf 'outputcanary41\\n' # commandcanary77");
        await _fixture.StartAsync();
        _fixture.Provider.Enqueue(FakeTurn.Returning(Built));
        _fixture.Provider.Enqueue(FakeTurn.Returning(Built));
        ThreadId thread = await StartAsync();
        await using (ThreadView view = _fixture.Observe(thread))
        {
            await view.WaitForAsync(seen => seen.Approval is not null);
            (await Threads.AnswerAsync(thread, view.Approval!.RequestSeq, ApprovalAnswer.AllowOnce, note: null, Token)).ShouldBe(AnswerResult.Accepted);
            await view.WaitForStateAsync(ThreadState.Done);
        }

        await _fixture.CloseAsync();

        Output("tests").ShouldContain("outputcanary41");
        EngineFixture.FilesContaining(_fixture.LogDirectory, "outputcanary41").ShouldBeEmpty();
        EngineFixture.FilesContaining(_fixture.LogDirectory, "commandcanary77").ShouldBeEmpty();
    }

    private string _projectId = string.Empty;

    private async Task<string> AddProjectAsync()
    {
        string folder = Path.Combine(_fixture.Root, "projects", "plain");
        Directory.CreateDirectory(folder);
        _projectId = ((ProjectAdded)await _fixture.Engine.Workspace.AddProjectAsync(folder, Token)).ProjectId;
        return folder;
    }

    /// <summary>developer, then the run step <c>tests</c> on line 4, then reviewer when it exited 0 and fixer when it did not.</summary>
    private void WriteFlow(string command) =>
        WorkflowFiles.Write(Path.Combine(HomeRoot, "workflows", "flow.yml"), $$"""
            name: Checked
            steps:
              - agent: developer
              - id: tests
                run: "{{command.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal)}}"
              - if: tests.exit_code == 0
                steps:
                  - agent: reviewer
                else:
                  - agent: fixer
            """);

    private async Task<ThreadId> StartAsync()
    {
        StartThreadResult result = await Threads.StartAsync(new ScratchpadSource(), Task, new Placement(WorkspaceKind.Scratchpad, null), "workflow:flow", Token);
        return result.ShouldBeOfType<ThreadStarted>().Id;
    }

    private IReadOnlyList<string> Steps() =>
        _fixture.Column("SELECT json_extract(payload_json, '$.step') FROM event WHERE kind = 'step_started' ORDER BY seq");

    private IReadOnlyList<string> Rounds() =>
        _fixture.Column("SELECT json_extract(payload_json, '$.step') || ':' || coalesce(json_extract(payload_json, '$.round'), '') FROM event WHERE kind = 'step_started' ORDER BY seq");

    private string Output(string step) =>
        _fixture.Column($"SELECT json_extract(payload_json, '$.output') FROM event WHERE kind = 'step_finished' AND json_extract(payload_json, '$.step') = '{step}' ORDER BY seq DESC LIMIT 1").Single();
}
