using Saffron.Contracts.Hosting;
using Saffron.Contracts.Threads;
using Saffron.Contracts.Workspace;
using Saffron.Core.Permissions;
using Saffron.Core.Providers;
using Saffron.Core.Storage;
using Saffron.Core.Threads;
using Saffron.Core.Workflows;
using Saffron.Engine.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Engine.Tests;

/// <summary>
/// Feature 0023, AC-8 to AC-11 (ADR 0067, points 5 and 6): a workflow that runs the project's check runs it once on the
/// starting tree and asks before going on when it fails; a project's named command allowed for the thread runs again there
/// without asking while its text is the same. Against a real SQLite file, the fake provider and the stand-in sandbox, which
/// runs each command as a plain child process.
/// </summary>
public sealed class StartingCheckTests : IAsyncDisposable
{
    private const string Task = "Make the tests pass";
    private const string Built = """{"summary":"Made it."}""";

    private readonly EngineFixture _fixture;
    private InterceptingStore? _store;
    private string _projectId = string.Empty;
    private string _project = string.Empty;

    public StartingCheckTests()
    {
        _fixture = new EngineFixture { WrapStore = store => _store = new InterceptingStore(store) };
        _fixture.HomeDirectory = Path.Combine(_fixture.Root, "home");
        WorkflowFiles.Agent(HomeRoot, "developer", "  summary: { type: text }\n");
        WorkflowFiles.Agent(HomeRoot, "reviewer", "  summary: { type: text }\n");
        WorkflowFiles.Write(Path.Combine(HomeRoot, "workflows", "flow.yml"), """
            name: Checked
            steps:
              - agent: developer
              - id: tests
                run: project.commands.check
              - agent: reviewer
            """);
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private IThreadService Threads => _fixture.Engine.Threads;

    private string HomeRoot => Path.Combine(_fixture.HomeDirectory!, AppIdentity.GlobalFolderName);

    public ValueTask DisposeAsync() => _fixture.DisposeAsync();

    // --- AC-8: the check runs first

    [Fact]
    public async Task A_passing_check_runs_once_before_the_first_step_and_the_workflow_goes_on()
    {
        await StartWithCheckAsync("exit 0");
        _fixture.Provider.Enqueue(FakeTurn.Returning(Built));
        _fixture.Provider.Enqueue(FakeTurn.Returning(Built));
        ThreadId thread = await StartAsync();

        await AnswerEveryApprovalAsync(thread, ApprovalAnswer.AllowOnce, ThreadState.Done);

        Steps().ShouldBe([StartingCheck.StepId, "developer", "tests", "reviewer"]);
        OutputField(StartingCheck.StepId, "exit_code").ShouldBe("0");
    }

    [Fact]
    public async Task The_check_before_the_change_is_not_a_pill_and_is_named_in_the_stage_list()
    {
        await StartWithCheckAsync("exit 0");
        _fixture.Provider.Enqueue(FakeTurn.Returning(Built));
        _fixture.Provider.Enqueue(FakeTurn.Returning(Built));
        ThreadId thread = await StartAsync();
        await AnswerEveryApprovalAsync(thread, ApprovalAnswer.AllowOnce, ThreadState.Done);

        StagesView view = await StagesAsync(thread);

        view.Pills.Select(pill => pill.Step).ShouldBe(["developer", "tests", "reviewer"]);
        StageRow first = view.Sections[0].Rows[0];
        (first.Name, first.Number, first.Mark).ShouldBe((StartingCheck.RowName, (int?)null, StageMark.Done));
        view.Sections[0].Rows[1].Number.ShouldBe(1);
    }

    [Fact]
    public async Task The_developer_is_still_told_it_is_step_1_of_3()
    {
        await StartWithCheckAsync("exit 0");
        _fixture.Provider.Enqueue(FakeTurn.Returning(Built));
        _fixture.Provider.Enqueue(FakeTurn.Returning(Built));
        ThreadId thread = await StartAsync();
        await AnswerEveryApprovalAsync(thread, ApprovalAnswer.AllowOnce, ThreadState.Done);

        _fixture.Provider.Requests[0].UserMessage.ShouldContain("You are step 1 of 3 of a workflow");
    }

    [Fact]
    public async Task A_workflow_whose_optional_check_the_project_lacks_runs_no_check_first()
    {
        WorkflowFiles.Write(Path.Combine(HomeRoot, "workflows", "flow.yml"), """
            name: Checked
            steps:
              - agent: developer
              - id: tests
                run: project.commands.check
                optional: true
            """);
        await StartWithCheckAsync(commands: null);

        // Feature 0034, AC-8: once command-finder has looked and found none.
        await _fixture.MarkCommandFinderRanAsync(_projectId);
        _fixture.Provider.Enqueue(FakeTurn.Returning(Built));
        ThreadId thread = await StartAsync();
        await using ThreadView view = _fixture.Observe(thread);

        await view.WaitForStateAsync(ThreadState.Done);

        Steps().ShouldBe(["developer"]);
    }

    [Fact]
    public async Task A_workflow_that_starts_with_the_check_itself_runs_no_check_before_it()
    {
        // Its own first step is the check on the starting tree: a second run before it would say the same.
        WorkflowFiles.Write(Path.Combine(HomeRoot, "workflows", "flow.yml"), """
            name: Checked
            steps:
              - id: tests
                run: project.commands.check
              - agent: developer
            """);
        await StartWithCheckAsync("exit 0");
        _fixture.Provider.Enqueue(FakeTurn.Returning(Built));
        ThreadId thread = await StartAsync();

        await AnswerEveryApprovalAsync(thread, ApprovalAnswer.AllowOnce, ThreadState.Done);

        Steps().ShouldBe(["tests", "developer"]);
    }

    [Fact]
    public async Task A_workflow_file_cannot_take_the_checks_id()
    {
        WorkflowFiles.Write(Path.Combine(HomeRoot, "workflows", "flow.yml"), """
            name: Checked
            steps:
              - id: baseline
                agent: developer
            """);
        await StartWithCheckAsync("exit 0");

        StartThreadResult started = await Threads.StartAsync(new ProjectSource(_projectId), Task, new Placement(WorkspaceKind.Checkout, null), "workflow:flow", Token);

        started.ShouldBeOfType<AgentRefused>().Reason.ShouldContain("reserved for Saffron's check before the change");
    }

    // --- AC-9: a failing check asks first

    [Fact]
    public async Task A_failing_check_asks_with_its_last_lines_before_any_step_runs()
    {
        await StartWithCheckAsync("printf 'one\\ntwo\\n'; exit 1");
        ThreadId thread = await StartAsync();
        await using ThreadView view = _fixture.Observe(thread);

        await AnswerApprovalAsync(view, thread, ApprovalAnswer.AllowOnce);
        await view.WaitWhileAtWorkAsync(seen => seen.Gate is not null);

        view.Gate!.Kind.ShouldBe(GateCardKind.CheckFailsBefore);
        view.Gate.Answers.ShouldBe([StartingCheck.CarryOn]);
        view.Gate.Shown.Single().Lines.ShouldBe(["one", "two"]);
        view.Gate.Shown.Single().MayHoldCodes.ShouldBeTrue("they are cleaned as a command's output is (feature 0048, AC-14)");
        (view.Header!.State, view.Header.Reason).ShouldBe((ThreadState.NeedsYou, ThreadStateReason.Gate));
        _fixture.Provider.Requests.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_check_that_seems_not_to_have_started_says_so_beside_its_real_code_and_output()
    {
        // Feature 0051, AC-26 to AC-28 (AC-33, test 9).
        const string Said = "No version is set for command npm";
        const string Note = "npm may not have started: its output says no version of it is set. This project names Node 22 in ci.yml. Add a .tool-versions file that says which one to use.";
        ThreadId thread = await StartWithoutNpmAsync(127, "ci.yml");
        await using ThreadView view = _fixture.Observe(thread);

        await AnswerApprovalAsync(view, thread, ApprovalAnswer.AllowOnce);
        await view.WaitWhileAtWorkAsync(seen => seen.Gate is not null);

        OutputField(StartingCheck.StepId, "exit_code").ShouldBe("127");
        OutputField(StartingCheck.StepId, "output").ShouldContain(Said);
        OutputField(StartingCheck.StepId, "summary").ShouldStartWith("Exited 127");
        OutputField(StartingCheck.StepId, "summary").ShouldEndWith(". " + Note);
        OutputField(StartingCheck.StepId, "note").ShouldBe(Note);
        view.Items.OfType<ReturnedItem>().Single().Fields.Select(field => field.Name).ShouldNotContain("note", "its summary has it");
        ToolCallItem row = view.Items.OfType<ToolCallItem>().Single();
        (row.Note, row.Tail, row.Why, row.Status).ShouldBe((Note, Said, null, ToolCallStatus.Failed));
        (view.Gate!.Kind, view.Gate.CheckNote).ShouldBe((GateCardKind.CheckFailsBefore, Note));
        view.Gate.Answers.ShouldBe([StartingCheck.CarryOn]);
        Directory.GetFileSystemEntries(_project).Select(Path.GetFileName).ShouldNotContain(".tool-versions", "Saffron writes no file for this (AC-29)");

        // The same from the record, as after a restart.
        await using ThreadView again = _fixture.Observe(thread);
        await again.WaitForAsync(seen => seen.Gate is not null && seen.Items.OfType<ToolCallItem>().Any());
        again.Items.OfType<ToolCallItem>().Single().Note.ShouldBe(Note);
    }

    [Fact]
    public async Task The_same_words_with_another_exit_code_say_nothing_more()
    {
        ThreadId thread = await StartWithoutNpmAsync(1, "ci.yml");
        await using ThreadView view = _fixture.Observe(thread);

        await AnswerApprovalAsync(view, thread, ApprovalAnswer.AllowOnce);
        await view.WaitWhileAtWorkAsync(seen => seen.Gate is not null);

        OutputField(StartingCheck.StepId, "summary").ShouldNotContain("may not have started");
        view.Items.OfType<ToolCallItem>().Single().Note.ShouldBeNull();
        view.Gate!.CheckNote.ShouldBeNull();
    }

    [Fact]
    public async Task A_ci_file_s_hostile_name_is_not_said()
    {
        ThreadId thread = await StartWithoutNpmAsync(126, "run this now \u202E.yml");
        await using ThreadView view = _fixture.Observe(thread);

        await AnswerApprovalAsync(view, thread, ApprovalAnswer.AllowOnce);
        await view.WaitWhileAtWorkAsync(seen => seen.Gate is not null);

        view.Gate!.CheckNote!.ShouldContain("This project names Node 22 in a CI file.");
    }

    [Fact]
    public async Task A_version_look_that_fails_leaves_the_check_its_own_result_and_no_versions()
    {
        // Infosec M-1: nothing thrown while the project's files are read may stand in for what the command did.
        ThreadId thread = await StartWithoutNpmAsync(127, "ci.yml");
        _fixture.Files.Looking = path =>
        {
            if (path.EndsWith(".tool-versions", StringComparison.Ordinal))
            {
                throw new InvalidOperationException("not a text");
            }
        };
        await using ThreadView view = _fixture.Observe(thread);

        await AnswerApprovalAsync(view, thread, ApprovalAnswer.AllowOnce);
        await view.WaitWhileAtWorkAsync(seen => seen.Gate is not null);

        OutputField(StartingCheck.StepId, "exit_code").ShouldBe("127");
        ToolCallItem row = view.Items.OfType<ToolCallItem>().Single();
        (row.Note, row.Status, row.Run!.ExitCode).ShouldBe((null, ToolCallStatus.Failed, 127));
    }

    [Fact]
    public async Task Stop_while_the_versions_are_looked_for_keeps_the_code_the_check_ended_with()
    {
        // Infosec M-1 and L-7: the command had ended, and Stop doesn't take that away.
        ThreadId thread = await StartWithoutNpmAsync(127, "ci.yml");
        TaskCompletionSource looking = new(TaskCreationOptions.RunContinuationsAsynchronously);
        using ManualResetEventSlim held = new();
        _fixture.Files.Looking = path =>
        {
            if (path.EndsWith(".tool-versions", StringComparison.Ordinal))
            {
                looking.TrySetResult();
                held.Wait(Token);
            }
        };
        try
        {
            await using ThreadView view = _fixture.Observe(thread);
            await AnswerApprovalAsync(view, thread, ApprovalAnswer.AllowOnce);
            await looking.Task.WaitAsync(Token);

            // The turn is cancelled before the look goes on.
            System.Threading.Tasks.Task stopping = Threads.PauseAsync(thread, Token);
            held.Set();
            await stopping;
            await view.WaitForStateAsync(ThreadState.Stopped);

            CommandRun ran = view.Items.OfType<ToolCallItem>().Single().Run!;
            (ran.State, ran.ExitCode).ShouldBe((CommandState.Exited, 127));
        }
        finally
        {
            held.Set();
        }
    }

    [Fact]
    public async Task Stop_while_the_result_is_written_ends_the_check_as_stopped_and_not_at_its_gate()
    {
        await StartWithCheckAsync("exit 3");
        TaskCompletionSource writing = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource held = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _store!.HoldWrite = command =>
        {
            if (!command.Ops.OfType<AppendEvent>().Any(op => op.Event.Kind == EventKinds.ToolResult))
            {
                return null;
            }

            _store.HoldWrite = null;
            writing.TrySetResult();
            return held.Task;
        };
        ThreadId thread = await StartAsync();
        await using ThreadView view = _fixture.Observe(thread);
        await AnswerApprovalAsync(view, thread, ApprovalAnswer.AllowOnce);
        await writing.Task.WaitAsync(Patience.Limit, Token);

        // The turn is cancelled before the write goes on.
        System.Threading.Tasks.Task stopping = Threads.PauseAsync(thread, Token);
        held.SetResult();
        await stopping;
        await view.WaitForStateAsync(ThreadState.Stopped);

        CommandRun ran = view.Items.OfType<ToolCallItem>().Single().Run!;
        (ran.State, ran.ExitCode).ShouldBe((CommandState.Exited, 3));
        _fixture.Column("SELECT json_extract(payload_json, '$.outcome') FROM event WHERE kind = 'step_finished'").ShouldNotContain("completed");
    }

    /// <summary>A check whose <c>npm</c>, a script of its own, ends as a version manager's does without a version.</summary>
    private async Task<ThreadId> StartWithoutNpmAsync(int code, string ciFile)
    {
        await StartWithCheckAsync("./npm test");
        string program = Path.Combine(_project, "npm");
        await File.WriteAllTextAsync(program, $"#!/bin/sh\necho 'No version is set for command npm'\nexit {code}\n", Token);
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(program, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        WorkflowFiles.Write(Path.Combine(_project, ".github", "workflows", ciFile), "steps:\n  - uses: actions/setup-node@v4\n    with:\n      node-version: 22\n");
        return await StartAsync();
    }

    [Fact]
    public async Task A_wait_for_the_checks_question_on_a_thread_that_came_to_rest_otherwise_fails_at_once_saying_so()
    {
        // Feature 0026, AC-1: a question that will never come is said at once, with where the thread rested, not after the limit.
        await StartWithCheckAsync("exit 1");
        ThreadId thread = await StartAsync();
        await using ThreadView view = _fixture.Observe(thread);
        await AnswerApprovalAsync(view, thread, ApprovalAnswer.Deny);

        InvalidOperationException refused = await Should.ThrowAsync<InvalidOperationException>(view.WaitWhileAtWorkAsync(seen => seen.Gate is not null));

        refused.Message.ShouldBe("The thread came to rest as Failed instead.");
    }

    [Fact]
    public async Task A_wait_begun_on_a_thread_already_at_rest_after_work_fails_at_once()
    {
        // Review M9: the rest is seen before the wait begins.
        await StartWithCheckAsync("exit 1");
        ThreadId thread = await StartAsync();
        await using ThreadView view = _fixture.Observe(thread);
        await AnswerApprovalAsync(view, thread, ApprovalAnswer.Deny);
        await view.WaitForStateAsync(ThreadState.Failed);

        InvalidOperationException refused = await Should.ThrowAsync<InvalidOperationException>(view.WaitWhileAtWorkAsync(seen => seen.Gate is not null));

        refused.Message.ShouldBe("The thread came to rest as Failed instead.");
    }

    [Fact]
    public async Task A_thread_seen_working_again_after_a_rest_is_waited_for_until_its_question()
    {
        // Review M9: a rest before the thread was retried refutes nothing once the view has seen it at work again.
        await StartWithCheckAsync("exit 1");
        ThreadId thread = await StartAsync();
        await using ThreadView view = _fixture.Observe(thread);
        await AnswerApprovalAsync(view, thread, ApprovalAnswer.Deny);
        await view.WaitForStateAsync(ThreadState.Failed);

        (await Threads.RetryAsync(thread, note: null, Token)).ShouldBe(SendBlock.None);
        await view.WaitForAsync(seen => seen.Approval is not null);
        await AnswerApprovalAsync(view, thread, ApprovalAnswer.AllowOnce);
        await view.WaitWhileAtWorkAsync(seen => seen.Gate is not null);

        view.Gate!.Kind.ShouldBe(GateCardKind.CheckFailsBefore);
    }

    [Fact]
    public async Task Stop_at_the_failing_check_stops_the_thread_and_runs_nothing()
    {
        await StartWithCheckAsync("exit 1");
        ThreadId thread = await StartAsync();
        await using ThreadView view = _fixture.Observe(thread);
        await AnswerApprovalAsync(view, thread, ApprovalAnswer.AllowOnce);
        await view.WaitWhileAtWorkAsync(seen => seen.Gate is not null);

        (await Threads.AnswerGateAsync(thread, view.Gate!.RequestSeq, new GateAnswer(GateAnswers.Stop), Token)).ShouldBe(SendBlock.None);
        await view.WaitForStateAsync(ThreadState.Stopped);

        _fixture.Provider.Requests.ShouldBeEmpty();
        Steps().ShouldBe([StartingCheck.StepId, StartingCheck.GateId]);
    }

    [Fact]
    public async Task Carry_on_starts_the_workflow_and_every_later_step_is_told_the_check_already_failed()
    {
        await StartWithCheckAsync("printf 'broken before\\n'; exit 1");
        _fixture.Provider.Enqueue(FakeTurn.Returning(Built));
        _fixture.Provider.Enqueue(FakeTurn.Returning(Built));
        ThreadId thread = await StartAsync();
        await CarryOnAsync(thread);

        await AnswerEveryApprovalAsync(thread, ApprovalAnswer.AllowOnce, ThreadState.Done);

        _fixture.Provider.Requests.Count.ShouldBe(2);
        foreach (string sent in _fixture.Provider.Requests.Select(request => request.UserMessage))
        {
            sent.ShouldContain(SaffronPreamble.CheckFailedLead + "\n\n" + SaffronPreamble.DataNote + "\n\n```\nbroken before\n```");
        }
    }

    [Fact]
    public async Task Carried_on_the_stage_list_and_the_report_say_the_check_failed_before_the_change()
    {
        WorkflowFiles.Write(Path.Combine(HomeRoot, "workflows", "flow.yml"), """
            name: Checked
            steps:
              - agent: developer
              - id: tests
                run: project.commands.check
              - report:
                  from: all
            """);
        await StartWithCheckAsync("exit 1");
        _fixture.Provider.Enqueue(FakeTurn.Returning(Built));
        ThreadId thread = await StartAsync();
        await CarryOnAsync(thread);
        await AnswerEveryApprovalAsync(thread, ApprovalAnswer.AllowOnce, ThreadState.Done);

        StagesView view = await StagesAsync(thread);
        string report = File.ReadAllText(ReportPath());

        StageRow check = view.Sections.SelectMany(section => section.Rows).First();
        (check.Name, check.Mark, check.Note).ShouldBe((StartingCheck.RowName, StageMark.Failed, StartingCheck.FailedNote));
        report.ShouldStartWith(StartingCheck.FailedNote + "\n\n");
    }

    [Fact]
    public async Task A_message_while_the_check_is_asked_about_is_refused_as_at_any_gate()
    {
        await StartWithCheckAsync("exit 1");
        ThreadId thread = await StartAsync();
        await using ThreadView view = _fixture.Observe(thread);
        await AnswerApprovalAsync(view, thread, ApprovalAnswer.AllowOnce);
        await view.WaitWhileAtWorkAsync(seen => seen.Gate is not null);

        (await Threads.AnswerGateAsync(thread, view.Gate!.RequestSeq, new GateAnswer(GateAnswers.Revise, "Fix it"), Token)).ShouldBe(SendBlock.ThreadBusy);
    }

    // --- AC-10: a restart

    [Fact]
    public async Task A_thread_waiting_at_the_failing_check_after_a_restart_asks_again_and_never_reruns_it()
    {
        await StartWithCheckAsync("exit 1");
        ThreadId thread = await StartAsync();
        await using (ThreadView view = _fixture.Observe(thread))
        {
            await AnswerApprovalAsync(view, thread, ApprovalAnswer.AllowOnce);
            await view.WaitWhileAtWorkAsync(seen => seen.Gate is not null);
        }

        await _fixture.RestartAsync();
        _fixture.Provider.Enqueue(FakeTurn.Returning(Built));
        _fixture.Provider.Enqueue(FakeTurn.Returning(Built));
        await CarryOnAsync(thread, answerCheck: false);
        await AnswerEveryApprovalAsync(thread, ApprovalAnswer.AllowOnce, ThreadState.Done);

        Steps().ShouldBe([StartingCheck.StepId, StartingCheck.GateId, "developer", "tests", "reviewer"]);
    }

    [Fact]
    public async Task A_thread_restarted_after_its_check_passed_goes_on_without_running_it_again()
    {
        await StartWithCheckAsync("exit 0");
        TurnGate developing = new();
        _fixture.Provider.Enqueue(new FakeTurn().Session().Wait(developing).Emit(new OutputReturned(Built)).Emit(new TurnCompleted()));
        ThreadId thread = await StartAsync();
        await using (ThreadView view = _fixture.Observe(thread))
        {
            await AnswerApprovalAsync(view, thread, ApprovalAnswer.AllowOnce);
            await developing.Reached.WaitAsync(Patience.Limit, Token);
        }

        await _fixture.RestartAsync();
        _fixture.Provider.Enqueue(FakeTurn.Returning(Built));
        _fixture.Provider.Enqueue(FakeTurn.Returning(Built));
        (await Threads.SendAsync(thread, "Go on", Token)).ShouldBe(SendBlock.None);
        await AnswerEveryApprovalAsync(thread, ApprovalAnswer.AllowOnce, ThreadState.Done);

        // The check once, then the developer's step resumed at its own place, then the rest: none skipped, none repeated.
        Steps().ShouldBe([StartingCheck.StepId, "developer", "developer", "tests", "reviewer"]);
    }

    // --- AC-11: a project's command allowed for the thread

    [Fact]
    public async Task A_project_command_allowed_for_the_thread_runs_again_there_without_asking()
    {
        await StartWithCheckAsync("exit 0", committed: true);
        _fixture.Provider.Enqueue(FakeTurn.Returning(Built));
        _fixture.Provider.Enqueue(FakeTurn.Returning(Built));
        ThreadId thread = await StartAsync();
        await using ThreadView view = _fixture.Observe(thread);

        await view.WaitWhileAtWorkAsync(seen => seen.Approval is not null);
        view.Approval!.Offer.ShouldBe(ApprovalOfferKind.ForThread);
        (await Threads.AnswerAsync(thread, view.Approval.RequestSeq, ApprovalAnswer.AlwaysAllow, note: null, Token)).ShouldBe(AnswerResult.Accepted);
        await view.WaitForStateAsync(ThreadState.Done);

        _fixture.Column("SELECT count(*) FROM event WHERE kind = 'request'").ShouldBe(["1"]);
        _fixture.Column("SELECT json_extract(payload_json, '$.by') FROM event WHERE kind = 'decision' ORDER BY seq").ShouldBe(["user", "thread_rule"]);
        view.Items.OfType<ToolCallItem>().Select(row => row.Decision).ShouldBe([ToolCallDecision.AllowedForThread, ToolCallDecision.AllowedForThread]);
        _fixture.Column("SELECT json_extract(payload_json, '$.decision') FROM event WHERE kind = 'tool_result' ORDER BY seq").ShouldBe(["allowed_for_thread", "allowed_for_thread"]);
    }

    [Fact]
    public async Task A_project_command_allowed_for_one_thread_is_asked_about_in_another()
    {
        await StartWithCheckAsync("exit 0", committed: true);
        _fixture.Provider.Enqueue(FakeTurn.Returning(Built));
        _fixture.Provider.Enqueue(FakeTurn.Returning(Built));
        ThreadId first = await StartAsync();
        await AnswerEveryApprovalAsync(first, ApprovalAnswer.AlwaysAllow, ThreadState.Done);

        _fixture.Provider.Enqueue(FakeTurn.Returning(Built));
        _fixture.Provider.Enqueue(FakeTurn.Returning(Built));
        ThreadId second = await StartAsync();
        await using ThreadView view = _fixture.Observe(second);

        await view.WaitWhileAtWorkAsync(seen => seen.Approval is not null);
        view.Approval!.Offer.ShouldBe(ApprovalOfferKind.ForThread);
    }

    [Fact]
    public async Task A_project_command_the_last_commit_does_not_list_is_asked_every_time_with_a_note()
    {
        // Feature 0026, round 3 (infosec R2-1): a line an earlier thread's agent wrote, never committed, earns no thread rule.
        await StartWithCheckAsync("exit 0", committed: false);
        _fixture.Provider.Enqueue(FakeTurn.Returning(Built));
        _fixture.Provider.Enqueue(FakeTurn.Returning(Built));
        ThreadId thread = await StartAsync();
        await using ThreadView view = _fixture.Observe(thread);

        await view.WaitWhileAtWorkAsync(seen => seen.Approval is not null);
        view.Approval!.Offer.ShouldBe(ApprovalOfferKind.None);
        view.Approval.RuleSentence.ShouldBe(PermissionRules.WorkflowRunSentence + " " + PermissionRules.NotInLastCommitNote);
    }

    [Fact]
    public async Task A_project_command_whose_last_commit_lists_another_line_is_asked_every_time()
    {
        await StartWithCheckAsync("exit 0", committed: true, committedLine: "exit 1");
        _fixture.Provider.Enqueue(FakeTurn.Returning(Built));
        _fixture.Provider.Enqueue(FakeTurn.Returning(Built));
        ThreadId thread = await StartAsync();
        await using ThreadView view = _fixture.Observe(thread);

        await view.WaitWhileAtWorkAsync(seen => seen.Approval is not null);
        view.Approval!.Offer.ShouldBe(ApprovalOfferKind.None);
    }

    /// <param name="committed">The project is a git repository whose last commit holds the commands file, with <paramref name="committedLine"/> (by default the same line) as <c>check</c>; false: none committed.</param>
    private async System.Threading.Tasks.Task StartWithCheckAsync(string? commands, bool? committed = null, string? committedLine = null)
    {
        await _fixture.StartAsync();
        _project = Path.Combine(_fixture.Root, "projects", "plain");
        Directory.CreateDirectory(_project);
        if (commands is not null)
        {
            WorkflowFiles.Write(Path.Combine(_project, AppIdentity.ProjectFolderName, "commands.yml"), CheckLine(commands));
        }

        if (committed is bool held)
        {
            string common = Path.Combine(_project, ".git");
            _fixture.Git.AddRepository(_project, new Core.Git.RepositoryFacts(_project, common, common, string.Empty, "main", null), [new BaseBranch("main", false)]);
            if (held && commands is not null)
            {
                _fixture.Git.CommittedFiles[AppIdentity.ProjectFolderName + "/commands.yml"] = CheckLine(committedLine ?? commands);
            }
        }

        _projectId = ((ProjectAdded)await _fixture.Engine.Workspace.AddProjectAsync(_project, Token)).ProjectId;
        if (commands is not null)
        {
            await _fixture.AcceptCommandsFileAsync(_projectId, CheckLine(commands));
        }
    }

    private static string CheckLine(string command) => "check: \"" + command.Replace("\\", "\\\\", StringComparison.Ordinal) + "\"\n";

    private async Task<ThreadId> StartAsync()
    {
        StartThreadResult result = await Threads.StartAsync(new ProjectSource(_projectId), Task, new Placement(WorkspaceKind.Checkout, null), "workflow:flow", Token);
        return result.ShouldBeOfType<ThreadStarted>().Id;
    }

    private async System.Threading.Tasks.Task AnswerApprovalAsync(ThreadView view, ThreadId thread, ApprovalAnswer answer)
    {
        await view.WaitWhileAtWorkAsync(seen => seen.Approval is not null);
        long answered = view.Approval!.RequestSeq;
        (await Threads.AnswerAsync(thread, answered, answer, note: null, Token)).ShouldBe(AnswerResult.Accepted);

        // The next card may come in the same batch as this answer: wait for this one to go, never for no card.
        await view.WaitForAsync(seen => seen.Approval?.RequestSeq != answered);
    }

    /// <summary>The check is allowed, then Carry on is pressed at its question.</summary>
    private async System.Threading.Tasks.Task CarryOnAsync(ThreadId thread, bool answerCheck = true)
    {
        await using ThreadView view = _fixture.Observe(thread);
        if (answerCheck)
        {
            await AnswerApprovalAsync(view, thread, ApprovalAnswer.AllowOnce);
        }

        await view.WaitWhileAtWorkAsync(seen => seen.Gate is not null);
        long asked = view.Gate!.RequestSeq;
        (await Threads.AnswerGateAsync(thread, asked, new GateAnswer(StartingCheck.CarryOn), Token)).ShouldBe(SendBlock.None);
        await view.WaitForAsync(seen => seen.Gate?.RequestSeq != asked);
    }

    /// <summary>Answers each approval as it is asked, until the thread rests at <paramref name="state"/>.</summary>
    private async System.Threading.Tasks.Task AnswerEveryApprovalAsync(ThreadId thread, ApprovalAnswer answer, ThreadState state)
    {
        await using ThreadView view = _fixture.Observe(thread);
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

    private async Task<StagesView> StagesAsync(ThreadId thread)
    {
        await using IAsyncEnumerator<StagesView> views = _fixture.Engine.Stages.ObserveStagesAsync(thread, Token).GetAsyncEnumerator(Token);
        (await views.MoveNextAsync()).ShouldBeTrue();
        return views.Current;
    }

    private string ReportPath() =>
        Path.Combine(
            _fixture.Paths.ReportDirectory(_fixture.Column("SELECT thread_id FROM event WHERE kind = 'report_written'").Single()),
            _fixture.Column("SELECT json_extract(payload_json, '$.path') FROM event WHERE kind = 'report_written'").Single());

    private IReadOnlyList<string> Steps() =>
        _fixture.Column("SELECT json_extract(payload_json, '$.step') FROM event WHERE kind = 'step_started' ORDER BY seq");

    private string OutputField(string step, string field) =>
        _fixture.Column($"SELECT json_extract(payload_json, '$.output.{field}') FROM event WHERE kind = 'step_finished' AND json_extract(payload_json, '$.step') = '{step}' ORDER BY seq DESC LIMIT 1").Single();
}
