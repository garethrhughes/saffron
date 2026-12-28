using Saffron.Contracts.Hosting;
using Saffron.Contracts.Threads;
using Saffron.Contracts.Workspace;
using Saffron.Core.Connections;
using Saffron.Core.Projects;
using Saffron.Core.Storage;
using Saffron.Core.Threads;
using Saffron.Core.Workflows;
using Saffron.Engine.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Engine.Tests;

/// <summary>
/// Feature 0034, AC-8 and AC-12 (ADR 0074 point 6): when a workflow needs the project's check and the project has none,
/// Saffron's own <c>command-finder</c> step runs first, reading only; what it names is checked, stored as named by an agent
/// and taken into the thread's copy, and the check before the change runs it. With nothing usable the workflow carries on
/// with no check, and it is not run again for the project until its marker files change. Against a real SQLite file, the
/// fake provider, a fake detector and the stand-in sandbox, which runs each command as a plain child process.
/// </summary>
public sealed class CommandFinderTests : IAsyncDisposable
{
    private const string Task = "Make the tests pass";
    private const string Built = """{"summary":"Made it."}""";
    private const string Found = """{"build":"exit 0","test":"exit 0","lint":"","install":""}""";
    private const string NothingFound = """{"build":"","test":"","lint":"","install":""}""";

    private const string OptionalCheck = """
        name: Checked
        steps:
          - agent: developer
          - id: tests
            run: project.commands.check
            optional: true
          - agent: reviewer
        """;

    private const string RequiredCheck = """
        name: Checked
        steps:
          - agent: developer
          - id: tests
            run: project.commands.check
          - agent: reviewer
        """;

    private readonly EngineFixture _fixture;
    private InterceptingStore? _store;
    private readonly TaskCompletionSource _detected = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private string _projectId = string.Empty;

    public CommandFinderTests()
    {
        _fixture = new EngineFixture { WrapStore = store => _store = new InterceptingStore(store) };
        _fixture.HomeDirectory = Path.Combine(_fixture.Root, "home");
        _fixture.Signals.CommandsDetected = () => _detected.TrySetResult();
        Project = Path.Combine(_fixture.Root, "projects", "plain");
        Directory.CreateDirectory(Project);
        _fixture.CommandDetector.Set(Project, "fp-1");
        WorkflowFiles.Agent(HomeRoot, "developer", "  summary: { type: text }\n");
        WorkflowFiles.Agent(HomeRoot, "reviewer", "  summary: { type: text }\n");
        Flow(OptionalCheck);
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private string Project { get; }

    private string HomeRoot => Path.Combine(_fixture.HomeDirectory, AppIdentity.GlobalFolderName);

    private IThreadService Threads => _fixture.Engine.Threads;

    public ValueTask DisposeAsync() => _fixture.DisposeAsync();

    // --- when it runs

    [Fact]
    public async Task It_runs_first_and_the_check_before_the_change_then_runs_what_it_named()
    {
        await StartAndAddAsync();
        EnqueueFinderAndSteps(Found);

        ThreadId thread = await StartWorkflowAsync();
        await AnswerEveryApprovalAsync(thread, ApprovalAnswer.AllowOnce, ThreadState.Done);

        Steps().ShouldBe([CommandFinder.StepId, StartingCheck.StepId, "developer", "tests", "reviewer"]);
        OutputField(StartingCheck.StepId, "exit_code").ShouldBe("0");
    }

    [Fact]
    public async Task It_runs_for_a_workflow_whose_check_is_required()
    {
        Flow(RequiredCheck);
        await StartAndAddAsync();
        EnqueueFinderAndSteps(Found);

        ThreadId thread = await StartWorkflowAsync();
        await AnswerEveryApprovalAsync(thread, ApprovalAnswer.AllowOnce, ThreadState.Done);

        Steps().ShouldBe([CommandFinder.StepId, StartingCheck.StepId, "developer", "tests", "reviewer"]);
    }

    [Fact]
    public async Task It_does_not_run_when_the_project_has_a_check()
    {
        _fixture.CommandDetector.Set(Project, "fp-1", ("check", "exit 0"));
        await StartAndAddAsync();
        _fixture.Provider.Enqueue(FakeTurn.Returning(Built));
        _fixture.Provider.Enqueue(FakeTurn.Returning(Built));

        ThreadId thread = await StartWorkflowAsync();
        await AnswerEveryApprovalAsync(thread, ApprovalAnswer.AllowOnce, ThreadState.Done);

        Steps().ShouldBe([StartingCheck.StepId, "developer", "tests", "reviewer"]);
    }

    [Fact]
    public async Task It_does_not_run_for_a_workflow_that_runs_no_check()
    {
        Flow("""
            name: Plain
            steps:
              - agent: developer
            """);
        await StartAndAddAsync();
        _fixture.Provider.Enqueue(FakeTurn.Returning(Built));

        await RunToAsync(await StartWorkflowAsync(), ThreadState.Done);

        Steps().ShouldBe(["developer"]);
    }

    // --- what it is

    /// <summary>Feature 0039: it has no connection, whatever the user's file says.</summary>
    [Fact]
    public async Task It_is_offered_no_connection_even_when_the_file_names_it()
    {
        await using FakeConnectionServers servers = new();
        _fixture.ConnectionServers = _ => servers;
        WorkflowFiles.Write(Path.Combine(HomeRoot, ConnectionsFile.FileName), "connections:\n  notes:\n    command: /opt/server\n    agents: [saffron:command-finder, home:command-finder, assistant, home:reviewer]\n");
        await StartAndAddAsync();
        EnqueueFinderAndSteps(Found);

        ThreadId thread = await StartWorkflowAsync();
        await AnswerEveryApprovalAsync(thread, ApprovalAnswer.AllowOnce, ThreadState.Done);

        _fixture.Provider.Requests.Select(request => request.ConnectionTools.Count).ShouldBe([0, 0, 1]);
        servers.Asked.ShouldBe(["notes"]);
    }

    [Fact]
    public async Task Its_turn_reads_only_and_is_sent_its_own_task_never_the_threads()
    {
        await StartAndAddAsync();
        EnqueueFinderAndSteps(Found);

        ThreadId thread = await StartWorkflowAsync();
        await AnswerEveryApprovalAsync(thread, ApprovalAnswer.AllowOnce, ThreadState.Done);

        Core.Providers.TurnRequest finder = _fixture.Provider.Requests[0];
        finder.ShouldSatisfyAllConditions(
            request => request.GrantedTools.ShouldBe(["Read", "Grep", "Glob"]),
            request => request.UserMessage.ShouldContain(CommandFinder.Task),
            request => request.UserMessage.ShouldNotContain(Task),
            request => request.OutputSchema.ShouldNotBeNull().ShouldContain("\"install\""),
            request => request.ModelAlias.ShouldBe(_fixture.Provider.Requests[1].ModelAlias));
    }

    [Fact]
    public async Task Its_row_is_named_by_what_it_does_and_is_no_pill_and_no_step_of_the_workflow()
    {
        await StartAndAddAsync();
        EnqueueFinderAndSteps(Found);
        ThreadId thread = await StartWorkflowAsync();
        await AnswerEveryApprovalAsync(thread, ApprovalAnswer.AllowOnce, ThreadState.Done);

        StagesView view = await StagesAsync(thread);

        view.Pills.Select(pill => pill.Step).ShouldBe(["developer", "tests", "reviewer"]);
        StageRow first = view.Sections[0].Rows[0];
        (first.Name, first.Number, first.Note).ShouldBe((CommandFinder.RowName, (int?)null, (string?)null));
        _fixture.Provider.Requests[1].UserMessage.ShouldContain("You are step 1 of 3 of a workflow");
    }

    [Fact]
    public async Task It_is_in_no_agent_list_and_no_definition_of_any_root()
    {
        await StartAndAddAsync();
        EnqueueFinderAndSteps(Found);
        ThreadId thread = await StartWorkflowAsync();
        await AnswerEveryApprovalAsync(thread, ApprovalAnswer.AllowOnce, ThreadState.Done);

        IReadOnlyList<AgentChoice> choices = await Threads.ListAgentsAsync(new ProjectSource(_projectId), Token);
        DefinitionCatalog catalog = await Threads.ListDefinitionsAsync(new ProjectSource(_projectId), Token);

        choices.ShouldNotContain(choice => choice.Name.Contains(CommandFinder.AgentName, StringComparison.Ordinal));
        catalog.Agents.ShouldNotContain(row => row.Ref.Name.Contains(CommandFinder.AgentName, StringComparison.Ordinal));
        Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, "defaults"), "*command-finder*", SearchOption.AllDirectories).ShouldBeEmpty();
    }

    [Fact]
    public async Task A_projects_own_agent_of_its_name_is_never_taken_for_it()
    {
        WorkflowFiles.Agent(HomeRoot, "command-finder", "  summary: { type: text }\n");
        Flow("""
            name: Checked
            steps:
              - agent: command-finder
              - id: tests
                run: project.commands.check
                optional: true
            """);
        await StartAndAddAsync();
        _fixture.Provider.Enqueue(FakeTurn.Returning(NothingFound));
        _fixture.Provider.Enqueue(FakeTurn.Returning(Built));

        await RunToAsync(await StartWorkflowAsync(), ThreadState.Done);

        _fixture.Provider.Requests.Select(request => request.GrantedTools.Count).ShouldBe([3, 0]);
        Steps().ShouldBe([CommandFinder.StepId, "command-finder-2"]);
    }

    // --- what is kept

    [Fact]
    public async Task What_it_named_is_stored_as_an_agents_and_the_threads_copy_takes_it_unaccepted()
    {
        await StartAndAddAsync();
        EnqueueFinderAndSteps(Found);

        ThreadId thread = await StartWorkflowAsync();
        await using ThreadView view = _fixture.Observe(thread);
        await CardAsync(view);

        // Stored, and taken into the copy, before the card and the check before the change ask.
        (await _fixture.Store.ReadProjectCommandsAsync(_projectId, Token)).Commands.Where(command => command.Source == ProjectCommandSource.Agent).ShouldBe(
            [Agent("build", "exit 0"), Agent("test", "exit 0"), Agent("check", "exit 0 && exit 0")]);
        (await _fixture.Store.ReadThreadProjectCommandsAsync(thread.Value, Token))!.ShouldContain(
            new ProjectCommand("check", "exit 0 && exit 0", ProjectCommandSource.Agent, Accepted: false));
    }

    [Fact]
    public async Task A_set_the_user_accepted_before_is_taken_into_the_copy_accepted()
    {
        // ADR 0074 point 7: acceptance is of the exact set; the same set named again needs no new acceptance.
        await StartAndAddAsync();
        await _fixture.Store.WriteAsync(
            new Core.Storage.WriteCommand(
                [new Core.Storage.AcceptAgentProjectCommands(_projectId, ProjectCommandSets.AgentSetSha256([new("build", "exit 0"), new("test", "exit 0"), new("check", "exit 0 && exit 0")]))],
                Flush: true),
            Token);
        EnqueueFinderAndSteps(Found);

        ThreadId thread = await StartWorkflowAsync();
        await using ThreadView view = _fixture.Observe(thread);
        await view.WaitWhileAtWorkAsync(seen => seen.Approval is not null);

        (await _fixture.Store.ReadThreadProjectCommandsAsync(thread.Value, Token))!.ShouldContain(
            new ProjectCommand("check", "exit 0 && exit 0", ProjectCommandSource.Agent, Accepted: true));

        // Nothing to ask: the check before the change asks to run straight away.
        _fixture.Column("SELECT count(*) FROM event WHERE kind = 'request' AND json_extract(payload_json, '$.kind') = 'project_commands'").ShouldBe(["0"]);
        Steps().ShouldBe([CommandFinder.StepId, StartingCheck.StepId]);
    }

    // --- the acceptance card (AC-7) after it

    [Fact]
    public async Task What_it_named_waits_on_the_acceptance_card_before_the_check_before_the_change()
    {
        await StartAndAddAsync();
        EnqueueFinderAndSteps(Found);

        ThreadId thread = await StartWorkflowAsync();
        await using ThreadView view = _fixture.Observe(thread);
        GateCard card = await CardAsync(view);

        Steps().ShouldBe([CommandFinder.StepId]);
        view.Header!.State.ShouldBe(ThreadState.NeedsYou);
        card.Commands.Select(command => (command.Name, command.Line, command.Origin)).ShouldBe(
            [("build", "exit 0", ProjectCommandOrigin.Agent), ("test", "exit 0", ProjectCommandOrigin.Agent), ("check", "exit 0 && exit 0", ProjectCommandOrigin.Agent)],
            ignoreOrder: true);
    }

    /// <summary>Issue #67: nothing of what it named is kept, and Retry runs it again.</summary>
    [Fact]
    public async Task A_card_that_is_not_saved_fails_the_thread_and_Retry_asks_it()
    {
        await StartAndAddAsync();
        _fixture.Provider.Enqueue(FakeTurn.Returning(Found));
        EnqueueFinderAndSteps(Found);
        _store!.FailWrite = Asks;

        ThreadId thread = await StartWorkflowAsync();
        await using ThreadView view = _fixture.Observe(thread);
        await view.WaitForAsync(seen => seen.Header?.State == ThreadState.Failed && seen.Failure is not null);

        (view.Failure!.Kind, view.Failure.CanRetry, view.Gate).ShouldBe((RunErrorKind.StorageFailed, true, null));
        (await _fixture.Store.ReadProjectCommandsAsync(_projectId, Token)).Commands.ShouldBeEmpty();
        view.Items.OfType<StepHeaderItem>().Single().Outcome.ShouldBe(StepOutcome.Failed);

        (await Threads.RetryAsync(thread, note: null, Token)).ShouldBe(SendBlock.None);
        await CardAsync(view);
        Steps().ShouldBe([CommandFinder.StepId, CommandFinder.StepId]);
        _fixture.Provider.Requests[1].OutputSchema.ShouldBe(_fixture.Provider.Requests[0].OutputSchema);
        await AnswerEveryApprovalAsync(thread, ApprovalAnswer.AllowOnce, ThreadState.Done);
        Steps().ShouldBe([CommandFinder.StepId, CommandFinder.StepId, StartingCheck.StepId, "developer", "tests", "reviewer"]);
    }

    [Fact]
    public async Task What_was_named_with_a_card_that_was_not_saved_is_not_used()
    {
        await StartAndAddAsync();
        _fixture.Provider.Enqueue(FakeTurn.Returning(Found));
        EnqueueFinderAndSteps(NothingFound);
        _store!.FailWrite = Asks;
        ThreadId thread = await StartWorkflowAsync();
        await RunToAsync(thread, ThreadState.Failed);

        (await Threads.RetryAsync(thread, note: null, Token)).ShouldBe(SendBlock.None);
        await AnswerEveryApprovalAsync(thread, ApprovalAnswer.AllowOnce, ThreadState.Done);

        Steps().ShouldBe([CommandFinder.StepId, CommandFinder.StepId, "developer", "reviewer"]);
    }

    /// <summary>Issue #67: past the end of the turn, what throws is no second end: the thread waits on its card.</summary>
    [Fact]
    public async Task A_read_that_throws_after_the_card_was_saved_leaves_the_card()
    {
        await StartAndAddAsync();
        EnqueueFinderAndSteps(Found);
        bool threw = false;
        _store!.BeforeWrite = command =>
        {
            if (Asks(command))
            {
                _store.ReadingProjectCommands = () =>
                {
                    _store.ReadingProjectCommands = null;
                    threw = true;
                    throw new TimeoutException();
                };
            }
        };

        ThreadId thread = await StartWorkflowAsync();
        await AnswerEveryApprovalAsync(thread, ApprovalAnswer.AllowOnce, ThreadState.Done);
        await _fixture.CloseAsync();

        threw.ShouldBeTrue();
        _fixture.Column("SELECT count(*) FROM event WHERE kind = 'error'").ShouldBe(["0"]);
        _fixture.Column($"SELECT count(*) FROM event WHERE kind = 'step_finished' AND json_extract(payload_json, '$.step') = '{CommandFinder.StepId}'").ShouldBe(["1"]);
    }

    [Theory]
    [InlineData(GateAnswers.Accept)]
    [InlineData(GateAnswers.NotNow)]
    public async Task Either_answer_runs_what_it_named_in_the_check_before_the_change_and_the_workflows_own_check(string answer)
    {
        // The deferred Major on stream B: the copy the workflow's walker and run steps read is the one the finder replaced.
        await StartAndAddAsync();
        EnqueueFinderAndSteps(Found);

        ThreadId thread = await StartWorkflowAsync();
        IReadOnlyList<string> ran = await AnswerEveryApprovalAsync(thread, ApprovalAnswer.AllowOnce, ThreadState.Done, answer);

        Steps().ShouldBe([CommandFinder.StepId, StartingCheck.StepId, "developer", "tests", "reviewer"]);
        ran.ShouldBe(["exit 0 && exit 0", "exit 0 && exit 0"]);
        OutputField("tests", "exit_code").ShouldBe("0");
    }

    [Theory]
    [InlineData(GateAnswers.Accept, true)]
    [InlineData(GateAnswers.NotNow, false)]
    public async Task The_preamble_lists_what_it_named_only_once_accepted(string answer, bool listed)
    {
        await StartAndAddAsync();
        EnqueueFinderAndSteps(Found);

        ThreadId thread = await StartWorkflowAsync();
        await AnswerEveryApprovalAsync(thread, ApprovalAnswer.AllowOnce, ThreadState.Done, answer);

        _fixture.Provider.Requests[1].UserMessage.Contains("exit 0 && exit 0", StringComparison.Ordinal).ShouldBe(listed);
    }

    [Theory]
    [InlineData(GateAnswers.Accept, true)]
    [InlineData(GateAnswers.NotNow, false)]
    public async Task Allow_for_this_thread_is_offered_for_what_it_named_only_once_accepted(string answer, bool offered)
    {
        await StartAndAddAsync();
        EnqueueFinderAndSteps(Found);

        ThreadId thread = await StartWorkflowAsync();
        await using ThreadView view = _fixture.Observe(thread);
        GateCard card = await CardAsync(view);
        (await Threads.AnswerGateAsync(thread, card.RequestSeq, new GateAnswer(answer), Token)).ShouldBe(SendBlock.None);
        await view.WaitWhileAtWorkAsync(seen => seen.Approval is not null);

        (view.Approval!.Offer == ApprovalOfferKind.ForThread).ShouldBe(offered);
    }

    [Fact]
    public async Task A_restart_while_the_card_waits_shows_the_same_card_and_goes_on_from_the_same_step()
    {
        await StartAndAddAsync();
        EnqueueFinderAndSteps(Found);
        ThreadId thread = await StartWorkflowAsync();
        IReadOnlyList<CommandToAccept> before;
        await using (ThreadView view = _fixture.Observe(thread))
        {
            before = (await CardAsync(view)).Commands;
        }

        await _fixture.RestartAsync();
        await using ThreadView after = _fixture.Observe(thread);
        GateCard again = await CardAsync(after);
        _fixture.Provider.Enqueue(FakeTurn.Returning(Built));
        _fixture.Provider.Enqueue(FakeTurn.Returning(Built));
        IReadOnlyList<string> ran = await AnswerEveryApprovalAsync(thread, ApprovalAnswer.AllowOnce, ThreadState.Done);

        again.Commands.ShouldBe(before);
        Steps().ShouldBe([CommandFinder.StepId, StartingCheck.StepId, "developer", "tests", "reviewer"]);
        ran.ShouldBe(["exit 0 && exit 0", "exit 0 && exit 0"]);
    }

    [Fact]
    public async Task After_not_now_on_the_starting_card_its_card_asks_only_about_what_it_named()
    {
        // The project's file was answered once in this thread; the finder's card does not ask about it again.
        WorkflowFiles.Write(Path.Combine(Project, AppIdentity.ProjectFolderName, "commands.yml"), "lint: \"true\"\n");
        await StartAndAddAsync();
        EnqueueFinderAndSteps(Found);
        ThreadId thread = await StartWorkflowAsync();
        await using ThreadView view = _fixture.Observe(thread);
        GateCard first = await CardAsync(view);
        first.Commands.Select(command => command.Origin).ShouldBe([ProjectCommandOrigin.Repository]);
        (await Threads.AnswerGateAsync(thread, first.RequestSeq, new GateAnswer(GateAnswers.NotNow), Token)).ShouldBe(SendBlock.None);

        // The next card, whether or not this view saw the first one go between them.
        await view.WaitForAsync(seen => seen.Gate is { Kind: GateCardKind.ProjectCommands } next && next.RequestSeq != first.RequestSeq);
        GateCard second = view.Gate!;

        Steps().ShouldBe([CommandFinder.StepId]);
        second.Commands.Select(command => command.Origin).ShouldAllBe(origin => origin == ProjectCommandOrigin.Agent);
    }

    [Fact]
    public async Task Accept_on_its_card_after_not_now_on_the_file_accepts_its_commands_and_leaves_the_files()
    {
        // Stream E's check at Accept: the card's lines hold only agent commands, and only agent commands must be among them.
        WorkflowFiles.Write(Path.Combine(Project, AppIdentity.ProjectFolderName, "commands.yml"), "lint: \"true\"\n");
        await StartAndAddAsync();
        EnqueueFinderAndSteps(Found);
        ThreadId thread = await StartWorkflowAsync();
        await using ThreadView view = _fixture.Observe(thread);
        GateCard first = await CardAsync(view);
        (await Threads.AnswerGateAsync(thread, first.RequestSeq, new GateAnswer(GateAnswers.NotNow), Token)).ShouldBe(SendBlock.None);
        await view.WaitForAsync(seen => seen.Gate is { Kind: GateCardKind.ProjectCommands } next && next.RequestSeq != first.RequestSeq);

        (await Threads.AnswerGateAsync(thread, view.Gate!.RequestSeq, new GateAnswer(GateAnswers.Accept), Token)).ShouldBe(SendBlock.None);
        await view.WaitWhileAtWorkAsync(seen => seen.Approval is not null);

        IReadOnlyList<ProjectCommand> copy = (await _fixture.Store.ReadThreadProjectCommandsAsync(thread.Value, Token))!;
        copy.Where(command => command.Source == ProjectCommandSource.Agent).ShouldAllBe(command => command.Accepted);
        copy.Single(command => command.Source == ProjectCommandSource.Repository).Accepted.ShouldBeFalse();
        _fixture.Column("SELECT json_extract(payload_json, '$.outcome') FROM event WHERE kind = 'decision' ORDER BY seq").ShouldBe([GateAnswers.NotNow, GateAnswers.Accept]);
    }

    [Theory]
    [InlineData(GateAnswers.Accept, true)]
    [InlineData(GateAnswers.NotNow, false)]
    public async Task After_a_restart_while_the_card_waits_only_accept_lists_and_offers_what_it_named(string answer, bool trusted)
    {
        // The copy read back from the store holds no agent set: Accept must still mark its agent commands accepted.
        await StartAndAddAsync();
        EnqueueFinderAndSteps(Found);
        ThreadId thread = await StartWorkflowAsync();
        await using (ThreadView waiting = _fixture.Observe(thread))
        {
            await CardAsync(waiting);
        }

        await _fixture.RestartAsync();
        await using ThreadView view = _fixture.Observe(thread);
        GateCard card = await CardAsync(view);
        (await Threads.AnswerGateAsync(thread, card.RequestSeq, new GateAnswer(answer), Token)).ShouldBe(SendBlock.None);
        await view.WaitWhileAtWorkAsync(seen => seen.Approval is not null);
        bool offered = view.Approval!.Offer == ApprovalOfferKind.ForThread;
        await AnswerEveryApprovalAsync(thread, ApprovalAnswer.AllowOnce, ThreadState.Done);

        offered.ShouldBe(trusted);
        _fixture.Provider.Requests[^2].UserMessage.Contains("exit 0 && exit 0", StringComparison.Ordinal).ShouldBe(trusted);
    }

    [Theory]
    [InlineData(GateAnswers.Accept)]
    [InlineData(GateAnswers.NotNow)]
    public async Task A_restart_after_the_answer_runs_the_same_check(string answer)
    {
        await StartAndAddAsync();
        EnqueueFinderAndSteps(Found);
        ThreadId thread = await StartWorkflowAsync();
        await using (ThreadView view = _fixture.Observe(thread))
        {
            GateCard card = await CardAsync(view);
            (await Threads.AnswerGateAsync(thread, card.RequestSeq, new GateAnswer(answer), Token)).ShouldBe(SendBlock.None);
            await view.WaitWhileAtWorkAsync(seen => seen.Approval is not null);
        }

        // The project's store changes; the thread keeps the copy it took.
        await _fixture.Store.WriteAsync(new Core.Storage.WriteCommand([new Core.Storage.SetAgentProjectCommands(_projectId, [new("check", "exit 7")])], Flush: true), Token);
        await _fixture.StartAfterAKillAsync();
        (await Threads.RetryAsync(thread, note: null, Token)).ShouldBe(SendBlock.None);
        IReadOnlyList<string> ran = await AnswerEveryApprovalAsync(thread, ApprovalAnswer.AllowOnce, ThreadState.Done);

        ran.ShouldBe(["exit 0 && exit 0", "exit 0 && exit 0"]);
    }

    [Fact]
    public async Task With_the_provider_unavailable_accept_still_runs_the_check_before_the_change_which_never_uses_it()
    {
        await StartAndAddAsync();
        EnqueueFinderAndSteps(Found);
        ThreadId thread = await StartWorkflowAsync();
        await using ThreadView view = _fixture.Observe(thread);
        GateCard card = await CardAsync(view);
        await _fixture.Secrets.DeleteAsync(_fixture.Provider.CredentialKind.Key, Core.Secrets.SecretPrompt.Never, Token);

        (await Threads.AnswerGateAsync(thread, card.RequestSeq, new GateAnswer(GateAnswers.Accept), Token)).ShouldBe(SendBlock.None);
        await view.WaitWhileAtWorkAsync(seen => seen.Approval is not null);

        CommandOf(view.Approval!).ShouldBe("exit 0 && exit 0");
    }

    [Fact]
    public async Task A_line_that_breaks_the_rules_is_dropped_and_the_rest_kept()
    {
        await StartAndAddAsync();
        EnqueueFinderAndSteps("""{"build":"make\nrm -rf ~","test":"exit 0","lint":"","install":""}""");

        ThreadId thread = await StartWorkflowAsync();
        await AnswerEveryApprovalAsync(thread, ApprovalAnswer.AllowOnce, ThreadState.Done);

        (await _fixture.Store.ReadProjectCommandsAsync(_projectId, Token)).Commands.ShouldBe([Agent("test", "exit 0"), Agent("check", "exit 0")]);
    }

    // --- nothing usable

    [Fact]
    public async Task With_nothing_found_the_workflow_carries_on_with_no_check_and_the_row_says_why()
    {
        await StartAndAddAsync();
        EnqueueFinderAndSteps(NothingFound);

        ThreadId thread = await StartWorkflowAsync();
        await RunToAsync(thread, ThreadState.Done);
        StagesView view = await StagesAsync(thread);

        Steps().ShouldBe([CommandFinder.StepId, "developer", "reviewer"]);
        view.Sections[0].Rows[0].Note.ShouldBe(CommandFinder.NothingFoundNote);
        (await _fixture.Store.ReadProjectCommandsAsync(_projectId, Token)).Commands.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_blocked_agent_is_not_held_its_lines_are_not_kept_and_the_row_says_why()
    {
        await StartAndAddAsync();
        EnqueueFinderAndSteps("""{"build":"exit 0","test":"exit 0","lint":"","install":"","blocked":"No build files."}""");

        ThreadId thread = await StartWorkflowAsync();
        await RunToAsync(thread, ThreadState.Done);
        StagesView view = await StagesAsync(thread);

        Steps().ShouldBe([CommandFinder.StepId, "developer", "reviewer"]);
        view.Sections[0].Rows[0].Note.ShouldBe(CommandFinder.BlockedNote);
        (await _fixture.Store.ReadProjectCommandsAsync(_projectId, Token)).Commands.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_required_check_still_missing_fails_the_thread_closed_before_any_step_of_the_workflow()
    {
        Flow(RequiredCheck);
        await StartAndAddAsync();
        _fixture.Provider.Enqueue(FakeTurn.Returning(NothingFound));

        ThreadId thread = await StartWorkflowAsync();
        await using ThreadView view = _fixture.Observe(thread);
        await view.WaitForStateAsync(ThreadState.Failed);

        _fixture.Provider.Requests.Count.ShouldBe(1);
        Steps().ShouldBe([CommandFinder.StepId]);
        view.Failure.ShouldNotBeNull().ShouldSatisfyAllConditions(
            failure => failure.Kind.ShouldBe(RunErrorKind.RunFailed),

            // Running it again on the same files would find the same: the user names the check, then starts again.
            failure => failure.CanRetry.ShouldBeFalse());
        await FinderSaysAsync(thread, view, 0, StepOutcome.Failed);
    }

    /// <summary>Feature 0047, DQ-239: its header has how many it found, live and read back.</summary>
    [Theory]
    [InlineData(Found, 2, StepOutcome.Done)]
    [InlineData(NothingFound, 0, StepOutcome.HandedOff)]
    public async Task Its_header_says_how_many_commands_it_found(string returned, int found, StepOutcome outcome)
    {
        await StartAndAddAsync();
        EnqueueFinderAndSteps(returned);

        ThreadId thread = await StartWorkflowAsync();
        await AnswerEveryApprovalAsync(thread, ApprovalAnswer.AllowOnce, ThreadState.Done);

        await using ThreadView view = _fixture.Observe(thread);
        await FinderSaysAsync(thread, view, found, outcome);
        view.Items.OfType<StepHeaderItem>().Skip(1).ShouldAllBe(step => step.Search == null);
    }

    private async Task FinderSaysAsync(ThreadId thread, ThreadView live, int found, StepOutcome outcome)
    {
        await live.WaitForAsync(seen => seen.Items.OfType<StepHeaderItem>().Any());
        StepHeaderItem header = live.Items.OfType<StepHeaderItem>().First();
        (header.Search, header.Outcome).ShouldBe((new CommandSearch(found), outcome));
        await using ThreadView again = _fixture.Observe(thread);
        await again.WaitForAsync(seen => seen.Items.OfType<StepHeaderItem>().Any());
        again.Items.OfType<StepHeaderItem>().First().ShouldBe(header);
    }

    [Fact]
    public async Task A_message_after_it_failed_closed_continues_it_as_any_failed_step_with_reading_tools_only()
    {
        Flow(RequiredCheck);
        await StartAndAddAsync();
        _fixture.Provider.Enqueue(FakeTurn.Returning(NothingFound));
        ThreadId thread = await StartWorkflowAsync();
        await RunToAsync(thread, ThreadState.Failed);
        _fixture.Provider.Enqueue(FakeTurn.Returning(NothingFound));

        (await Threads.SendAsync(thread, "The tests are in the Makefile", Token)).ShouldBe(SendBlock.None);
        await RunToAsync(thread, ThreadState.Failed);

        _fixture.Provider.Requests[1].ShouldSatisfyAllConditions(
            request => request.GrantedTools.ShouldBe(["Read", "Grep", "Glob"]),
            request => request.UserMessage.ShouldContain("The tests are in the Makefile"));
    }

    [Fact]
    public async Task A_reply_it_cannot_read_fails_as_any_steps_and_names_no_agent_file_to_open()
    {
        await StartAndAddAsync();
        _fixture.Provider.Enqueue(FakeTurn.Returning("""{"build":1}"""));
        _fixture.Provider.Enqueue(FakeTurn.Returning("""{"build":1}"""));

        ThreadId thread = await StartWorkflowAsync();
        await using ThreadView view = _fixture.Observe(thread);
        await view.WaitForStateAsync(ThreadState.Failed);

        // Saffron's own agent has no file: the card offers none to open.
        view.Failure.ShouldNotBeNull().ShouldSatisfyAllConditions(
            failure => failure.Kind.ShouldBe(RunErrorKind.OutputInvalid),
            failure => failure.Agent.ShouldBeNull());
    }

    [Fact]
    public async Task A_required_check_still_missing_beside_other_commands_fails_closed_and_asks_nothing()
    {
        // Nothing would run what the card asks about: the thread fails as it does with nothing found.
        Flow(RequiredCheck);
        await StartAndAddAsync();
        _fixture.Provider.Enqueue(FakeTurn.Returning("""{"build":"exit 0","test":"","lint":"","install":""}"""));

        ThreadId thread = await StartWorkflowAsync();
        await RunToAsync(thread, ThreadState.Failed);

        _fixture.Column("SELECT count(*) FROM event WHERE kind = 'request'").ShouldBe(["0"]);
        (await _fixture.Store.ReadProjectCommandsAsync(_projectId, Token)).Commands.ShouldBe([Agent("build", "exit 0")]);
    }

    [Fact]
    public async Task After_a_required_check_was_not_found_a_later_thread_is_refused_as_before()
    {
        Flow(RequiredCheck);
        await StartAndAddAsync();
        _fixture.Provider.Enqueue(FakeTurn.Returning(NothingFound));
        await RunToAsync(await StartWorkflowAsync(), ThreadState.Failed);

        StartThreadResult later = await Threads.StartAsync(new ProjectSource(_projectId), Task, new Placement(WorkspaceKind.Checkout, null), "workflow:flow", Token);

        later.ShouldBeOfType<AgentRefused>().Reason.ShouldContain("project.commands.check");
    }

    // --- once per project

    [Fact]
    public async Task A_later_thread_finds_the_stored_commands_and_runs_no_finder()
    {
        await StartAndAddAsync();
        EnqueueFinderAndSteps(Found);
        await AnswerEveryApprovalAsync(await StartWorkflowAsync(), ApprovalAnswer.AllowOnce, ThreadState.Done);
        _fixture.Provider.Enqueue(FakeTurn.Returning(Built));
        _fixture.Provider.Enqueue(FakeTurn.Returning(Built));

        ThreadId later = await StartWorkflowAsync();
        await AnswerEveryApprovalAsync(later, ApprovalAnswer.AllowOnce, ThreadState.Done);

        StepsOf(later).ShouldBe([StartingCheck.StepId, "developer", "tests", "reviewer"]);
    }

    [Fact]
    public async Task After_it_found_nothing_a_later_thread_does_not_run_it_again()
    {
        await StartAndAddAsync();
        EnqueueFinderAndSteps(NothingFound);
        await RunToAsync(await StartWorkflowAsync(), ThreadState.Done);
        _fixture.Provider.Enqueue(FakeTurn.Returning(Built));
        _fixture.Provider.Enqueue(FakeTurn.Returning(Built));

        ThreadId later = await StartWorkflowAsync();
        await RunToAsync(later, ThreadState.Done);

        StepsOf(later).ShouldBe(["developer", "reviewer"]);
    }

    [Fact]
    public async Task After_it_found_nothing_it_runs_again_once_the_marker_files_changed()
    {
        await StartAndAddAsync();
        EnqueueFinderAndSteps(NothingFound);
        await RunToAsync(await StartWorkflowAsync(), ThreadState.Done);
        _fixture.CommandDetector.Set(Project, "fp-2");
        EnqueueFinderAndSteps(NothingFound);

        ThreadId later = await StartWorkflowAsync();
        await RunToAsync(later, ThreadState.Done);

        StepsOf(later).ShouldBe([CommandFinder.StepId, "developer", "reviewer"]);
    }

    // --- restarts

    [Fact]
    public async Task A_restart_after_it_stored_commands_does_not_run_it_again_and_uses_the_threads_copy()
    {
        await StartAndAddAsync();
        _fixture.Provider.Enqueue(FakeTurn.Returning(Found));
        ThreadId thread = await StartWorkflowAsync();
        await using (ThreadView view = _fixture.Observe(thread))
        {
            await CardAsync(view);
        }

        // The project's store changes; the thread keeps the copy it took, and waits on the card again.
        await _fixture.Store.WriteAsync(new Core.Storage.WriteCommand([new Core.Storage.SetAgentProjectCommands(_projectId, [new("check", "exit 7")])], Flush: true), Token);
        await _fixture.StartAfterAKillAsync();
        _fixture.Provider.Enqueue(FakeTurn.Returning(Built));
        _fixture.Provider.Enqueue(FakeTurn.Returning(Built));
        await AnswerEveryApprovalAsync(thread, ApprovalAnswer.AllowOnce, ThreadState.Done);

        Steps().Count(step => step == CommandFinder.StepId).ShouldBe(1);
        OutputField(StartingCheck.StepId, "exit_code").ShouldBe("0");
        _fixture.Provider.Requests.Count.ShouldBe(3);
    }

    [Fact]
    public async Task A_restart_in_the_middle_of_it_for_a_required_check_runs_it_again()
    {
        // The thread's copy still lacks the check it is finding; the restored workflow is not refused for it.
        Flow(RequiredCheck);
        await StartAndAddAsync();
        TurnGate hold = new();
        _fixture.Provider.Enqueue(new FakeTurn().Session().Wait(hold));
        ThreadId thread = await StartWorkflowAsync();
        await hold.Reached;

        await _fixture.StartAfterAKillAsync();
        EnqueueFinderAndSteps(Found);
        (await Threads.RetryAsync(thread, note: null, Token)).ShouldBe(SendBlock.None);
        await AnswerEveryApprovalAsync(thread, ApprovalAnswer.AllowOnce, ThreadState.Done);

        Steps().ShouldBe([CommandFinder.StepId, CommandFinder.StepId, StartingCheck.StepId, "developer", "tests", "reviewer"]);
    }

    [Fact]
    public async Task A_restart_in_the_middle_of_it_runs_it_again_as_any_agent_step()
    {
        await StartAndAddAsync();
        TurnGate hold = new();
        _fixture.Provider.Enqueue(new FakeTurn().Session().Wait(hold));
        ThreadId thread = await StartWorkflowAsync();
        await hold.Reached;

        await _fixture.StartAfterAKillAsync();
        EnqueueFinderAndSteps(Found);
        (await Threads.RetryAsync(thread, note: null, Token)).ShouldBe(SendBlock.None);
        await AnswerEveryApprovalAsync(thread, ApprovalAnswer.AllowOnce, ThreadState.Done);

        // The finder's own turn runs again, resuming its session as any agent step's does; then the check it named.
        _fixture.Provider.Requests[1].GrantedTools.ShouldBe(["Read", "Grep", "Glob"]);
        OutputField(StartingCheck.StepId, "exit_code").ShouldBe("0");
    }

    // --- AC-12: the log

    [Fact]
    public async Task The_log_names_the_outcome_the_names_and_the_counts_and_never_a_line()
    {
        await StartAndAddAsync();
        EnqueueFinderAndSteps("""{"build":"linecanary build","test":"linecanary test","lint":"lintcanary\nx","install":""}""");
        await AnswerEveryApprovalAsync(await StartWorkflowAsync(), ApprovalAnswer.Deny, ThreadState.Failed);

        await _fixture.CloseAsync();

        EngineFixture.FilesContaining(_fixture.LogDirectory, "linecanary").ShouldBeEmpty();
        EngineFixture.FilesContaining(_fixture.LogDirectory, "lintcanary").ShouldBeEmpty();
        string log = string.Concat(Directory.GetFiles(_fixture.LogDirectory).Select(File.ReadAllText));
        log.ShouldContain("\"Id\":1270");
        log.ShouldContain("build,test,check");
    }

    private void Flow(string text) => WorkflowFiles.Write(Path.Combine(HomeRoot, "workflows", "flow.yml"), text);

    /// <summary>The finder's turn, then the developer's and the reviewer's.</summary>
    private void EnqueueFinderAndSteps(string found)
    {
        _fixture.Provider.Enqueue(FakeTurn.Returning(found));
        _fixture.Provider.Enqueue(FakeTurn.Returning(Built));
        _fixture.Provider.Enqueue(FakeTurn.Returning(Built));
    }

    private async System.Threading.Tasks.Task StartAndAddAsync()
    {
        await _fixture.StartAsync();
        _projectId = ((ProjectAdded)await _fixture.Engine.Workspace.AddProjectAsync(Project, Token)).ProjectId;
        await _detected.Task.WaitAsync(Token);
    }

    private async Task<ThreadId> StartWorkflowAsync()
    {
        StartThreadResult result = await Threads.StartAsync(new ProjectSource(_projectId), Task, new Placement(WorkspaceKind.Checkout, null), "workflow:flow", Token);
        return result.ShouldBeOfType<ThreadStarted>().Id;
    }

    private async System.Threading.Tasks.Task RunToAsync(ThreadId thread, ThreadState state)
    {
        await using ThreadView view = _fixture.Observe(thread);
        await view.WaitForStateAsync(state);
    }

    /// <summary>
    /// Answers each approval as it is asked, and the acceptance card with <paramref name="card"/>, until the thread rests at
    /// <paramref name="state"/>. Returns the command of each approval, in order.
    /// </summary>
    private async Task<IReadOnlyList<string>> AnswerEveryApprovalAsync(ThreadId thread, ApprovalAnswer answer, ThreadState state, string card = GateAnswers.Accept)
    {
        await using ThreadView view = _fixture.Observe(thread);
        List<string> asked = [];
        while (true)
        {
            // Not refuted on rest: the card's needs_you is posted before the card, which waits for the store.
            await view.WaitForAsync(seen => seen.Approval is not null || seen.Gate is { Kind: GateCardKind.ProjectCommands }
                || (seen.Header?.State == state && seen.Approval is null && seen.Gate is null));
            if (view.Gate is { Kind: GateCardKind.ProjectCommands } commands)
            {
                (await Threads.AnswerGateAsync(thread, commands.RequestSeq, new GateAnswer(card), Token)).ShouldBe(SendBlock.None);
                await view.WaitForAsync(seen => seen.Gate?.RequestSeq != commands.RequestSeq);
                continue;
            }

            if (view.Approval is not ApprovalCard approval)
            {
                return asked;
            }

            asked.Add(CommandOf(approval));
            (await Threads.AnswerAsync(thread, approval.RequestSeq, answer, note: null, Token)).ShouldBe(AnswerResult.Accepted);
            await view.WaitForAsync(seen => seen.Approval?.RequestSeq != approval.RequestSeq);
        }
    }

    /// <summary>Waits for the acceptance card and returns it.</summary>
    private static async Task<GateCard> CardAsync(ThreadView view)
    {
        await view.WaitForAsync(seen => seen.Gate is { Kind: GateCardKind.ProjectCommands });
        return view.Gate!;
    }

    private async Task<StagesView> StagesAsync(ThreadId thread)
    {
        await using IAsyncEnumerator<StagesView> views = _fixture.Engine.Stages.ObserveStagesAsync(thread, Token).GetAsyncEnumerator(Token);
        (await views.MoveNextAsync()).ShouldBeTrue();
        return views.Current;
    }

    private static bool Asks(WriteCommand command) => command.Ops.OfType<AppendEvent>().Any(op => op.Event.Kind == EventKinds.Request && op.Event.PayloadJson.Contains("project_commands", StringComparison.Ordinal));

    private static string CommandOf(ApprovalCard card) => card.Input;

    private static StoredProjectCommand Agent(string name, string line) => new(name, line, ProjectCommandSource.Agent);

    private IReadOnlyList<string> Steps() =>
        _fixture.Column("SELECT json_extract(payload_json, '$.step') FROM event WHERE kind = 'step_started' ORDER BY seq");

    private IReadOnlyList<string> StepsOf(ThreadId thread) =>
        _fixture.Column($"SELECT json_extract(payload_json, '$.step') FROM event WHERE kind = 'step_started' AND thread_id = '{thread.Value}' ORDER BY seq");

    private string OutputField(string step, string field) =>
        _fixture.Column($"SELECT json_extract(payload_json, '$.output.{field}') FROM event WHERE kind = 'step_finished' AND json_extract(payload_json, '$.step') = '{step}' ORDER BY seq DESC LIMIT 1").Single();
}
