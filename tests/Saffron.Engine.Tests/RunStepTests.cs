using Saffron.Contracts.Hosting;
using Saffron.Contracts.Threads;
using Saffron.Contracts.Workspace;
using Saffron.Core.Commands;
using Saffron.Core.Secrets;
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
    /// <summary>Issue #31: the host socket a refusal is for, which only the user's row names.</summary>
    private static readonly HostSocketAtFault HeldSocket = new("/opt/thing/s.sock") { Holder = new SocketHolder("python3", 1_987_654_321, SocketHolderKind.Program) };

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
            card.Source.ShouldBe(new RunCommandSource(ProjectCommand: null, AgentOrigin.EveryProject));
            (await Threads.AnswerAsync(thread, card.RequestSeq, ApprovalAnswer.AllowOnce, note: null, Token)).ShouldBe(AnswerResult.Accepted);
            await view.WaitForStateAsync(ThreadState.Done);

            // Section 6, as built: the run's row is the command row an agent's command draws; a run step has no header.
            view.Items.OfType<StepHeaderItem>().Select(header => header.Step).ShouldBe(["developer", "fixer"]);
            view.Items.OfType<ToolCallItem>().Single().ShouldSatisfyAllConditions(
                row => row.Target.ShouldBe(Command),
                row => row.Status.ShouldBe(ToolCallStatus.Failed));
        }

        Steps().ShouldBe(["developer", "tests", "fixer"]);
        // The summary names the time from one second on (DQ-169), which a loaded machine can reach: only its start is fixed.
        (OutputField("tests", "exit_code"), OutputField("tests", "output")).ShouldBe(("3", "runcanary-out\n"));
        OutputField("tests", "summary").ShouldStartWith("Exited 3");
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
    public async Task A_run_steps_card_offers_no_always_allow_and_asks_again_in_every_round()
    {
        // Infosec L-3 (final review): an earlier agent step can change what an approved plain command runs.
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
        ApprovalCard first = view.Approval!;
        first.Offer.ShouldBe(ApprovalOfferKind.None);
        // Answered Always allow all the same (an old card, or a caller that ignores the offer): no rule is stored.
        (await Threads.AnswerAsync(thread, first.RequestSeq, ApprovalAnswer.AlwaysAllow, note: null, Token)).ShouldBe(AnswerResult.Accepted);
        await view.WaitForAsync(seen => seen.Approval is { } card && card.RequestSeq != first.RequestSeq);
        view.Approval!.Offer.ShouldBe(ApprovalOfferKind.None);
        (await Threads.AnswerAsync(thread, view.Approval.RequestSeq, ApprovalAnswer.AllowOnce, note: null, Token)).ShouldBe(AnswerResult.Accepted);
        await view.WaitForStateAsync(ThreadState.Done);

        _fixture.Column("SELECT count(*) FROM event WHERE kind = 'request'").ShouldBe(["2"]);
        _fixture.Column("SELECT json_extract(payload_json, '$.by') FROM event WHERE kind = 'decision' ORDER BY seq").ShouldBe(["user", "user"]);
        _fixture.Column("SELECT count(*) FROM permission_rule").ShouldBe(["0"]);
        Rounds().ShouldBe(["developer:1", "tests:1", "developer:2", "tests:2"]);
    }

    [Fact]
    public async Task A_project_workflows_name_is_shown_on_the_card_cleaned_of_hidden_characters_and_its_command_named_as_the_workflow_files()
    {
        // Infosec L-1 and L-2 (final review).
        await _fixture.StartAsync();
        string project = await AddProjectAsync();
        WorkflowFiles.Write(Path.Combine(project, AppIdentity.ProjectFolderName, "workflows", "flow.yml"), """
            name: "Che\u202Eck"
            steps:
              - agent: developer
              - id: tests
                run: exit 0
            """);
        _fixture.Provider.Enqueue(FakeTurn.Returning(Built));
        StartThreadResult result = await Threads.StartAsync(new ProjectSource(_projectId), Task, new Placement(WorkspaceKind.Checkout, null), "workflow:flow", Token);
        ThreadId thread = result.ShouldBeOfType<ThreadStarted>().Id;
        await using ThreadView view = _fixture.Observe(thread);
        await view.WaitForAsync(seen => seen.Approval is not null);

        (view.Approval!.Workflow, view.Approval.Source).ShouldBe(("Che\uFFFDck", new RunCommandSource(ProjectCommand: null, AgentOrigin.Project)));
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
    public async Task Where_the_sandbox_does_not_start_after_Allow_the_step_fails_with_its_reason_and_returns_nothing()
    {
        // Review of stream C, Major 3: the sandbox passed its check, the user allowed the command, and then it did not start.
        WriteFlow("printf 'never\\n'");
        await _fixture.StartAsync();
        _fixture.Provider.Enqueue(FakeTurn.Returning(Built));
        ThreadId thread = await StartAsync();
        await using ThreadView view = _fixture.Observe(thread);
        await view.WaitForAsync(seen => seen.Approval is not null);
        _fixture.CommandSandbox.FailNextStart = SandboxReasons.StartFailed;
        (await Threads.AnswerAsync(thread, view.Approval!.RequestSeq, ApprovalAnswer.AllowOnce, note: null, Token)).ShouldBe(AnswerResult.Accepted);
        await view.WaitForStateAsync(ThreadState.Failed);

        (view.Failure!.Kind, view.Failure.CanRetry).ShouldBe((RunErrorKind.RunFailed, true));
        _fixture.Column("SELECT json_extract(payload_json, '$.code') FROM event WHERE kind = 'error'").ShouldBe([SandboxReasons.StartFailed]);
        view.Items.OfType<ToolCallItem>().Single().ShouldSatisfyAllConditions(
            row => row.Status.ShouldBe(ToolCallStatus.Failed),
            row => row.Tail.ShouldBe(SandboxMessages.For(SandboxReasons.StartFailed)));
        _fixture.Column("SELECT json_extract(payload_json, '$.step') || ':' || json_extract(payload_json, '$.outcome') || ':' || coalesce(json_extract(payload_json, '$.output'), 'none') FROM event WHERE kind = 'step_finished' ORDER BY seq")
            .ShouldBe(["developer:completed:" + Built, "tests:failed:none"]);
    }

    [Fact]
    public async Task A_check_whose_status_was_lost_fails_the_step_and_never_passes()
    {
        // Issue #58, ADR 0079: the process was reported to have exited 0 and no status line came.
        WriteFlow("printf 'checked\\n'");
        await _fixture.StartAsync();
        _fixture.Provider.Enqueue(FakeTurn.Returning(Built));
        ThreadId thread = await StartAsync();
        await using ThreadView view = _fixture.Observe(thread);
        await view.WaitForAsync(seen => seen.Approval is not null);
        _fixture.CommandSandbox.ReportsExit = 0;
        _fixture.CommandSandbox.Control = _ => Stream.Null;
        (await Threads.AnswerAsync(thread, view.Approval!.RequestSeq, ApprovalAnswer.AllowOnce, note: null, Token)).ShouldBe(AnswerResult.Accepted);
        await view.WaitForAsync(seen => seen.Header?.State is ThreadState.Failed or ThreadState.Done);

        view.Header!.State.ShouldBe(ThreadState.Failed);
        (view.Failure!.Kind, view.Failure.CanRetry).ShouldBe((RunErrorKind.RunStatusUnknown, true));
        _fixture.Column("SELECT json_extract(payload_json, '$.code') FROM event WHERE kind = 'error'").ShouldBe([CommandRunner.StatusUnknownCode]);
        view.Items.OfType<ToolCallItem>().Single().ShouldSatisfyAllConditions(
            row => row.Status.ShouldBe(ToolCallStatus.Failed),
            row => row.Tail.ShouldBe(CommandRunner.StatusUnknownNote));
        _fixture.Column("SELECT json_extract(payload_json, '$.output') || coalesce(json_extract(payload_json, '$.exit_code'), 'none') FROM event WHERE kind = 'tool_result'").ShouldBe(["checked\nnone"]);
        _fixture.Column("SELECT json_extract(payload_json, '$.step') || ':' || json_extract(payload_json, '$.outcome') || ':' || coalesce(json_extract(payload_json, '$.output'), 'none') FROM event WHERE kind = 'step_finished' ORDER BY seq")
            .ShouldBe(["developer:completed:" + Built, "tests:failed:none"]);
    }

    [Fact]
    public async Task A_run_step_refused_for_a_host_socket_names_the_program_on_its_row_only()
    {
        // The round-5 decision on record: the name is shown to the user; the recorded output, which a report may carry, is plain.
        WriteFlow("printf 'never\\n'");
        await _fixture.StartAsync();
        _fixture.Provider.Enqueue(FakeTurn.Returning(Built));
        ThreadId thread = await StartAsync();
        await using ThreadView view = _fixture.Observe(thread);
        await view.WaitForAsync(seen => seen.Approval is not null);
        _fixture.CommandSandbox.FailNextStart = SandboxReasons.HostSocketUnsafe;
        _fixture.CommandSandbox.FailNextStartHeldBy = "python3";
        _fixture.CommandSandbox.FailNextStartSocket = HeldSocket;
        (await Threads.AnswerAsync(thread, view.Approval!.RequestSeq, ApprovalAnswer.AllowOnce, note: null, Token)).ShouldBe(AnswerResult.Accepted);
        await view.WaitForStateAsync(ThreadState.Failed);

        view.Items.OfType<ToolCallItem>().Single().Tail!.ShouldContain(HeldSocket.Name);
        view.Items.OfType<ToolCallItem>().Single().Tail.ShouldBe(SandboxMessages.For(SandboxReasons.HostSocketUnsafe, new RefusalDetail("python3", HeldSocket)));
        _fixture.Column("SELECT coalesce(json_extract(payload_json, '$.output'), '') FROM event WHERE kind = 'tool_result'").ShouldBe([SandboxMessages.For(SandboxReasons.HostSocketUnsafe)]);
    }

    /// <summary>Feature 0047, D-S24: a refusal's words for the user stay out of what the next agent is handed, also after a Retry.</summary>
    [Theory]
    [InlineData(SandboxReasons.HostSocketUnsafe, "python3")]
    [InlineData(SandboxReasons.GitFolderUnsafe, "deep/sub/.git")]
    public async Task What_only_the_user_is_told_of_a_refused_run_step_is_not_handed_to_the_next_agent(string reason, string heldBy)
    {
        WorkflowFiles.Write(Path.Combine(HomeRoot, "workflows", "flow.yml"), """
            name: Checked
            steps:
              - agent: developer
              - id: tests
                run: "printf 'checked\\n'"
              - agent: fixer
                with:
                  output: tests.output
            """);
        await _fixture.StartAsync();
        _fixture.Provider.Enqueue(FakeTurn.Returning(Built));
        _fixture.Provider.Enqueue(FakeTurn.Returning(Built));
        ThreadId thread = await StartAsync();
        await using ThreadView view = _fixture.Observe(thread);
        await view.WaitForAsync(seen => seen.Approval is not null);
        _fixture.CommandSandbox.FailNextStart = reason;
        _fixture.CommandSandbox.FailNextStartHeldBy = heldBy;
        if (reason == SandboxReasons.HostSocketUnsafe)
        {
            _fixture.CommandSandbox.FailNextStartSocket = HeldSocket;
        }

        (await Threads.AnswerAsync(thread, view.Approval!.RequestSeq, ApprovalAnswer.AllowOnce, note: null, Token)).ShouldBe(AnswerResult.Accepted);
        await view.WaitForStateAsync(ThreadState.Failed);
        WhyLines why = view.Items.OfType<ToolCallItem>().Single().Why!;
        string[] owns = [heldBy, HeldSocket.Name, why.First, why.Second!];

        // The next agent, a report and Stages read a step from these events: only the result's `tail`, `why` and `apart`, which are the row's, hold the user's words.
        string recorded = string.Join('\n', _fixture.Column("SELECT json_remove(payload_json, '$.tail', '$.why', '$.apart') FROM event"));
        recorded.ShouldContain(reason);
        owns.ShouldAllBe(own => !recorded.Contains(own, StringComparison.Ordinal));

        (await Threads.RetryAsync(thread, note: null, Token)).ShouldBe(SendBlock.None);
        await view.WaitForAsync(seen => seen.Approval is not null);
        (await Threads.AnswerAsync(thread, view.Approval!.RequestSeq, ApprovalAnswer.AllowOnce, note: null, Token)).ShouldBe(AnswerResult.Accepted);
        await view.WaitForStateAsync(ThreadState.Done);

        Steps()[^1].ShouldBe("fixer");
        string handed = _fixture.Provider.Requests[^1].UserMessage;
        handed.ShouldContain("checked");
        owns.ShouldAllBe(own => !handed.Contains(own, StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_run_step_whose_self_test_is_refused_for_a_host_socket_records_plain_output_and_names_the_program_on_its_row()
    {
        // Review m-1: the self-test's refusal is the run step's recorded output (what the next step and a report read); the
        // program's name is the user's, on the row only.
        WriteFlow("printf 'never\\n'");
        _fixture.CommandSandbox.FailNextSelfTest = SandboxReasons.HostSocketUnsafe;
        _fixture.CommandSandbox.FailNextSelfTestHeldBy = "python3";
        _fixture.CommandSandbox.FailNextSelfTestSocket = HeldSocket;
        await _fixture.StartAsync();
        _fixture.Provider.Enqueue(FakeTurn.Returning(Built));
        ThreadId thread = await StartAsync();
        await using ThreadView view = _fixture.Observe(thread);
        await view.WaitForStateAsync(ThreadState.Failed);

        _fixture.Column("SELECT coalesce(json_extract(payload_json, '$.output'), '') FROM event WHERE kind = 'tool_result'").ShouldBe([SandboxMessages.For(SandboxReasons.HostSocketUnsafe)]);
        view.Items.OfType<ToolCallItem>().Single().Tail!.ShouldContain(HeldSocket.Name);
        view.Items.OfType<ToolCallItem>().Single().Tail.ShouldBe(SandboxMessages.For(SandboxReasons.HostSocketUnsafe, new RefusalDetail("python3", HeldSocket)));
    }

    [Fact]
    public async Task A_command_past_its_time_is_an_outcome_with_no_exit_code()
    {
        // Review of stream C, Minor 6: a timeout completes the step; the walk reads exit_code as null.
        // ADR 0056: the one-second limit is the behaviour under test, not a wait: the command sleeps far past it and only
        // the limit ends it. What it printed before the limit is not asserted: a loaded machine may not have run it yet.
        WriteFlow("printf 'before\\n'; sleep 300");
        _fixture.RunStepTimeout = TimeSpan.FromSeconds(1);
        await _fixture.StartAsync();
        _fixture.Provider.Enqueue(FakeTurn.Returning(Built));
        _fixture.Provider.Enqueue(FakeTurn.Returning(Built));
        ThreadId thread = await StartAsync();
        await using ThreadView view = _fixture.Observe(thread);
        await view.WaitForAsync(seen => seen.Approval is not null);
        (await Threads.AnswerAsync(thread, view.Approval!.RequestSeq, ApprovalAnswer.AllowOnce, note: null, Token)).ShouldBe(AnswerResult.Accepted);
        await view.WaitForStateAsync(ThreadState.Done);

        (OutputField("tests", "exit_code"), OutputField("tests", "summary")).ShouldBe(("null", "Timed out after 1 s."));
        Steps().ShouldBe(["developer", "tests", "fixer"]);
    }

    [Fact]
    public void A_run_step_is_given_the_longest_time_a_command_may_have_by_default() =>
        new Saffron.Core.Hosting.EngineOptions(_fixture.Paths, _fixture.LogDirectory).RunStepTimeout.ShouldBe(TimeSpan.FromMinutes(10));

    [Fact]
    public async Task A_workflow_with_no_agent_step_is_refused_at_start_and_nothing_is_made()
    {
        // Review of stream C, Major 4 (DQ-181).
        WorkflowFiles.Write(Path.Combine(HomeRoot, "workflows", "flow.yml"), """
            name: Bare
            steps:
              - id: tests
                run: exit 0
              - report:
                  from: all
            """);
        await _fixture.StartAsync();

        StartThreadResult result = await Threads.StartAsync(new ScratchpadSource(), Task, new Placement(WorkspaceKind.Scratchpad, null), "workflow:flow", Token);

        result.ShouldBeOfType<AgentRefused>().Reason.ShouldBe("It has no agent step, so there is nothing to start with.");
        _fixture.Column("SELECT count(*) FROM thread").ShouldBe(["0"]);
        _fixture.Column("SELECT count(*) FROM event").ShouldBe(["0"]);
        _fixture.Provider.Requests.ShouldBeEmpty();
        _fixture.CommandSandbox.Started.Count.ShouldBe(_fixture.CommandSandbox.SelfTests);
    }

    [Fact]
    public async Task A_message_at_a_failed_run_step_is_refused_and_nothing_is_stored_or_sent_and_Retry_runs_it_again()
    {
        // Owner, 2026-12-08: Send is refused at a failed or stopped run or report step (DQ-183).
        WriteFlow("exit 0");
        await _fixture.StartAsync();
        _fixture.Provider.Enqueue(FakeTurn.Returning(Built));
        ThreadId thread = await StartAsync();
        await using ThreadView view = _fixture.Observe(thread);
        await view.WaitForAsync(seen => seen.Approval is not null);
        (await Threads.AnswerAsync(thread, view.Approval!.RequestSeq, ApprovalAnswer.Deny, note: null, Token)).ShouldBe(AnswerResult.Accepted);
        await view.WaitForStateAsync(ThreadState.Failed);
        await view.WaitForAsync(seen => seen.Composer?.Block == SendBlock.RetryOwnStep);
        List<string> before = EventKinds();

        (await Threads.SendAsync(thread, "Just run it", Token)).ShouldBe(SendBlock.RetryOwnStep);

        EventKinds().ShouldBe(before);
        _fixture.Provider.Requests.Count.ShouldBe(1);
        view.Header!.State.ShouldBe(ThreadState.Failed);

        _fixture.Provider.Enqueue(FakeTurn.Returning(Built));
        (await Threads.RetryAsync(thread, note: null, Token)).ShouldBe(SendBlock.None);
        await view.WaitForAsync(seen => seen.Approval is not null);
        (await Threads.AnswerAsync(thread, view.Approval!.RequestSeq, ApprovalAnswer.AllowOnce, note: null, Token)).ShouldBe(AnswerResult.Accepted);
        await view.WaitForStateAsync(ThreadState.Done);
        Steps().ShouldBe(["developer", "tests", "tests", "reviewer"]);
    }

    [Fact]
    public async Task A_message_at_a_stopped_run_step_is_refused_and_Run_it_again_runs_the_step()
    {
        // Owner, 2026-12-08 (DQ-183): nothing typed is stored; the line's Run it again is a Retry of the stopped step.
        WriteFlow("exit 0");
        await _fixture.StartAsync();
        _fixture.Provider.Enqueue(FakeTurn.Returning(Built));
        ThreadId thread = await StartAsync();
        await using ThreadView view = _fixture.Observe(thread);
        await view.WaitForAsync(seen => seen.Approval is not null);
        await Threads.PauseAsync(thread, Token);
        await view.WaitForStateAsync(ThreadState.Stopped);
        await view.WaitForAsync(seen => seen.Composer?.Block == SendBlock.RunOwnStepAgain);
        List<string> before = EventKinds();

        (await Threads.SendAsync(thread, "Just run it", Token)).ShouldBe(SendBlock.RunOwnStepAgain);

        EventKinds().ShouldBe(before);
        _fixture.Provider.Requests.Count.ShouldBe(1);

        _fixture.Provider.Enqueue(FakeTurn.Returning(Built));
        (await Threads.RetryAsync(thread, note: null, Token)).ShouldBe(SendBlock.None);
        await view.WaitForAsync(seen => seen.Approval is not null);
        (await Threads.AnswerAsync(thread, view.Approval!.RequestSeq, ApprovalAnswer.AllowOnce, note: null, Token)).ShouldBe(AnswerResult.Accepted);
        await view.WaitForStateAsync(ThreadState.Done);
        Steps().ShouldBe(["developer", "tests", "tests", "reviewer"]);
        _fixture.Column("SELECT count(*) FROM event WHERE kind = 'message' AND json_extract(payload_json, '$.text') = 'Just run it'").ShouldBe(["0"]);
    }

    [Fact]
    public async Task Run_it_again_at_a_stopped_run_step_does_not_check_the_provider_and_the_next_agent_step_does()
    {
        // Re-review of stream C, Minor (DQ-183): a run step never uses the provider, so the composer offers Run it again
        // with the credential gone, and Retry runs the step; the handoff to the agent after it is checked and stops there.
        WriteFlow("exit 0");
        await _fixture.StartAsync();
        _fixture.Provider.Enqueue(FakeTurn.Returning(Built));
        ThreadId thread = await StartAsync();
        await using ThreadView view = _fixture.Observe(thread);
        await view.WaitForAsync(seen => seen.Approval is not null);
        await Threads.PauseAsync(thread, Token);
        await view.WaitForStateAsync(ThreadState.Stopped);
        await _fixture.Secrets.DeleteAsync(_fixture.Provider.CredentialKind.Key, SecretPrompt.Never, Token);
        await view.WaitForAsync(seen => seen.Composer?.Block == SendBlock.RunOwnStepAgain);

        (await Threads.RetryAsync(thread, note: null, Token)).ShouldBe(SendBlock.None);
        await view.WaitForAsync(seen => seen.Approval is not null);
        (await Threads.AnswerAsync(thread, view.Approval!.RequestSeq, ApprovalAnswer.AllowOnce, note: null, Token)).ShouldBe(AnswerResult.Accepted);
        await view.WaitForAsync(seen => seen.Header?.State == ThreadState.Stopped && seen.Composer?.Block == SendBlock.CredentialMissing);

        Steps().ShouldBe(["developer", "tests", "tests"]);
        (OutputField("tests", "exit_code"), _fixture.Provider.Requests.Count).ShouldBe(("0", 1));
    }

    [Fact]
    public async Task Run_it_again_at_a_stopped_run_step_whose_project_folder_moved_is_refused_until_it_returns()
    {
        // Review of 2720aa5, Major: a run step skips only the provider's check, never the folder's. Refused, the thread
        // stays Stopped and can be run again once the folder is back.
        await _fixture.StartAsync();
        string project = await AddProjectAsync();
        WriteFlow("exit 0");
        _fixture.Provider.Enqueue(FakeTurn.Returning(Built));
        StartThreadResult result = await Threads.StartAsync(new ProjectSource(_projectId), Task, new Placement(WorkspaceKind.Checkout, null), "workflow:flow", Token);
        ThreadId thread = result.ShouldBeOfType<ThreadStarted>().Id;
        await using (ThreadView view = _fixture.Observe(thread))
        {
            await view.WaitForAsync(seen => seen.Approval is not null);
            await Threads.PauseAsync(thread, Token);
            await view.WaitForAsync(seen => seen.Header?.State == ThreadState.Stopped && seen.Composer?.Block == SendBlock.RunOwnStepAgain);
        }

        Directory.Move(project, project + "-moved");
        (await Threads.RetryAsync(thread, note: null, Token)).ShouldBe(SendBlock.ProjectMissing);

        // Feature 0044: lines the step can't take don't hide that its folder is gone.
        (await Threads.RetryAsync(thread, note: null, [new MessageAttachment("npm test", "FAIL")], Token)).ShouldBe(SendBlock.ProjectMissing);
        await using (ThreadView moved = _fixture.Observe(thread))
        {
            await moved.WaitForAsync(seen => seen.Composer is not null);
            (moved.Header!.State, moved.Composer!.Block, moved.Failure).ShouldBe((ThreadState.Stopped, SendBlock.ProjectMissing, (FailureCard?)null));
        }

        Directory.Move(project + "-moved", project);
        _fixture.Provider.Enqueue(FakeTurn.Returning(Built));
        (await Threads.RetryAsync(thread, note: null, Token)).ShouldBe(SendBlock.None);
        await using ThreadView back = _fixture.Observe(thread);
        await back.WaitForAsync(seen => seen.Approval is not null);
        (await Threads.AnswerAsync(thread, back.Approval!.RequestSeq, ApprovalAnswer.AllowOnce, note: null, Token)).ShouldBe(AnswerResult.Accepted);
        await back.WaitForStateAsync(ThreadState.Done);

        Steps().ShouldBe(["developer", "tests", "tests", "reviewer"]);
        OutputField("tests", "exit_code").ShouldBe("0");
    }

    [Fact]
    public async Task Retry_is_refused_at_a_stopped_agent_step_which_a_message_continues()
    {
        // Only a step Saffron runs itself is run again from Stopped; an agent step is continued by a message, as before.
        WriteFlow("exit 0");
        await _fixture.StartAsync();
        TurnGate hold = new();
        _fixture.Provider.Enqueue(new FakeTurn().Session().Wait(hold));
        ThreadId thread = await StartAsync();
        await using ThreadView view = _fixture.Observe(thread);
        await hold.Reached;
        await Threads.PauseAsync(thread, Token);
        await view.WaitForStateAsync(ThreadState.Stopped);

        (await Threads.RetryAsync(thread, note: null, Token)).ShouldBe(SendBlock.ThreadBusy);
        view.Composer!.Block.ShouldBe(SendBlock.None);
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
        string project = await AddProjectAsync(committedCommands: "# Checks.\ncheck: printf 'copied\\n'\n");
        string commands = Path.Combine(project, AppIdentity.ProjectFolderName, "commands.yml");
        WorkflowFiles.Write(commands, "# Checks.\ncheck: printf 'copied\\n'\n");
        await _fixture.AcceptCommandsFileAsync(_projectId, "# Checks.\ncheck: printf 'copied\\n'\n");
        WriteFlow("project.commands.check");
        _fixture.Provider.Enqueue(FakeTurn.Returning(Built));
        _fixture.Provider.Enqueue(FakeTurn.Returning(Built));
        StartThreadResult result = await Threads.StartAsync(new ProjectSource(_projectId), Task, new Placement(WorkspaceKind.Checkout, null), "workflow:flow", Token);
        ThreadId thread = result.ShouldBeOfType<ThreadStarted>().Id;
        await using ThreadView view = _fixture.Observe(thread);
        await view.WaitForAsync(seen => seen.Approval is not null);
        File.WriteAllText(commands, "check: printf 'edited\\n'\n");

        view.Approval!.Input.ShouldBe("printf 'copied\\n'");
        view.Approval.Source.ShouldBe(new RunCommandSource(ProjectCommand: "check", AgentOrigin.EveryProject));

        // Feature 0023: the check before the change asks first; allowed for the thread, the step's run of it does not.
        (await Threads.AnswerAsync(thread, view.Approval.RequestSeq, ApprovalAnswer.AlwaysAllow, note: null, Token)).ShouldBe(AnswerResult.Accepted);
        await view.WaitForStateAsync(ThreadState.Done);

        // As above: the summary's time is not fixed on a loaded machine.
        (OutputField("tests", "exit_code"), OutputField("tests", "output")).ShouldBe(("0", "copied\n"));
        OutputField("tests", "summary").ShouldStartWith("Exited 0");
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

    // --- Feature 0026, AC-3: a run's output as an agent is given it

    [Fact]
    public async Task A_run_steps_output_given_to_an_agent_is_its_last_200_lines_after_a_line_saying_how_many_were_left_out()
    {
        await RunThenGiveOutputAsync(lines: 250);

        string sent = _fixture.Provider.Requests[^1].UserMessage;
        sent.ShouldContain("### output\n```\n(50 earlier lines left out)\nline 51\n");
        (sent.Contains("line 250\n\n```", StringComparison.Ordinal), sent.Contains("line 50\n", StringComparison.Ordinal)).ShouldBe((true, false));
    }

    [Fact]
    public async Task A_run_steps_full_output_stays_in_its_own_record()
    {
        await RunThenGiveOutputAsync(lines: 250);

        OutputField("tests", "output").ShouldBe(string.Concat(Enumerable.Range(1, 250).Select(line => "line " + line + "\n")));
    }

    [Fact]
    public async Task A_run_steps_output_of_200_lines_is_given_whole()
    {
        await RunThenGiveOutputAsync(lines: 200);

        _fixture.Provider.Requests[^1].UserMessage.ShouldContain("### output\n```\nline 1\nline 2\n");
        _fixture.Provider.Requests[^1].UserMessage.ShouldNotContain("earlier lines left out");
    }

    [Fact]
    public async Task Stages_shows_the_fixer_the_run_steps_output_cut_as_it_was_sent()
    {
        await RunThenGiveOutputAsync(lines: 250);
        ThreadId thread = new(_fixture.Column("SELECT id FROM thread").Single());

        await using IAsyncEnumerator<StagesView> views = _fixture.Engine.Stages.ObserveStagesAsync(thread, Token).GetAsyncEnumerator(Token);
        (await views.MoveNextAsync()).ShouldBeTrue();
        StageRow fixer = views.Current.Sections.SelectMany(section => section.Rows).Single(row => row.Name == "fixer");
        StageDetail detail = (await _fixture.Engine.Stages.ReadStageDetailAsync(thread, fixer.Key, Token))!;

        detail.Given!.ShouldContain("### output\n```\n(50 earlier lines left out)\nline 51\n");
    }

    [Fact]
    public async Task An_agent_steps_own_output_field_is_given_whole()
    {
        // Review M8: only a run step's output is cut; an agent may return a field of the same name.
        WorkflowFiles.Agent(HomeRoot, "printer", "  output: { type: text }\n");
        WorkflowFiles.Write(Path.Combine(HomeRoot, "workflows", "flow.yml"), """
            name: Printed
            steps:
              - agent: printer
              - agent: fixer
                with:
                  output: printer.output
            """);
        await _fixture.StartAsync();
        string printed = string.Concat(Enumerable.Range(1, 250).Select(line => "line " + line + "\n"));
        _fixture.Provider.Enqueue(FakeTurn.Returning("{\"output\":\"" + printed.Replace("\n", "\\n", StringComparison.Ordinal) + "\"}"));
        _fixture.Provider.Enqueue(FakeTurn.Returning(Built));
        ThreadId thread = await StartAsync();
        await using ThreadView view = _fixture.Observe(thread);
        await view.WaitForStateAsync(ThreadState.Done);

        string sent = _fixture.Provider.Requests[^1].UserMessage;
        (sent.Contains("### output\n```\nline 1\nline 2\n", StringComparison.Ordinal), sent.Contains("earlier lines left out", StringComparison.Ordinal)).ShouldBe((true, false));
    }

    /// <summary>The developer, a run that prints <paramref name="lines"/> numbered lines and fails, then the fixer given its output.</summary>
    private async Task RunThenGiveOutputAsync(int lines)
    {
        WorkflowFiles.Write(Path.Combine(HomeRoot, "workflows", "flow.yml"), $$"""
            name: Checked
            steps:
              - agent: developer
              - id: tests
                run: "seq 1 {{lines}} | sed 's/^/line /'; exit 1"
              - agent: fixer
                with:
                  output: tests.output
            """);
        await _fixture.StartAsync();
        _fixture.Provider.Enqueue(FakeTurn.Returning(Built));
        _fixture.Provider.Enqueue(FakeTurn.Returning(Built));
        ThreadId thread = await StartAsync();
        await using ThreadView view = _fixture.Observe(thread);
        await view.WaitForAsync(seen => seen.Approval is not null);
        (await Threads.AnswerAsync(thread, view.Approval!.RequestSeq, ApprovalAnswer.AllowOnce, note: null, Token)).ShouldBe(AnswerResult.Accepted);
        await view.WaitForStateAsync(ThreadState.Done);
    }

    private string _projectId = string.Empty;

    /// <param name="committedCommands">When given, the project is a git repository whose last commit holds this commands file (feature 0026, round 3).</param>
    private async Task<string> AddProjectAsync(string? committedCommands = null)
    {
        string folder = Path.Combine(_fixture.Root, "projects", "plain");
        Directory.CreateDirectory(folder);
        if (committedCommands is not null)
        {
            string common = Path.Combine(folder, ".git");
            _fixture.Git.AddRepository(folder, new Core.Git.RepositoryFacts(folder, common, common, string.Empty, "main", null), [new BaseBranch("main", false)]);
            _fixture.Git.CommittedFiles[AppIdentity.ProjectFolderName + "/commands.yml"] = committedCommands;
        }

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

    private List<string> EventKinds() => _fixture.Column("SELECT kind FROM event ORDER BY seq");

    private IReadOnlyList<string> Steps() =>
        _fixture.Column("SELECT json_extract(payload_json, '$.step') FROM event WHERE kind = 'step_started' ORDER BY seq");

    private IReadOnlyList<string> Rounds() =>
        _fixture.Column("SELECT json_extract(payload_json, '$.step') || ':' || coalesce(json_extract(payload_json, '$.round'), '') FROM event WHERE kind = 'step_started' ORDER BY seq");

    /// <summary>One field of the step's latest output, as SQLite gives it: a JSON null is the text <c>null</c>.</summary>
    private string OutputField(string step, string field) =>
        _fixture.Column($"SELECT CASE json_type(payload_json, '$.output.{field}') WHEN 'null' THEN 'null' ELSE json_extract(payload_json, '$.output.{field}') END FROM event WHERE kind = 'step_finished' AND json_extract(payload_json, '$.step') = '{step}' ORDER BY seq DESC LIMIT 1").Single();

    private string Output(string step) =>
        _fixture.Column($"SELECT json_extract(payload_json, '$.output') FROM event WHERE kind = 'step_finished' AND json_extract(payload_json, '$.step') = '{step}' ORDER BY seq DESC LIMIT 1").Single();
}
