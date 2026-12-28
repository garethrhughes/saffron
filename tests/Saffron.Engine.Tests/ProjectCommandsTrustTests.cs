using Saffron.Contracts.Hosting;
using Saffron.Contracts.Threads;
using Saffron.Contracts.Workspace;
using Saffron.Core.Git;
using Saffron.Core.Projects;
using Saffron.Core.Providers;
using Saffron.Core.Secrets;
using Saffron.Core.Storage;
using Saffron.Core.Workflows;
using Saffron.Engine.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Engine.Tests;

/// <summary>
/// Feature 0034, AC-5 to AC-7 and AC-9 (ADR 0074 points 7, 9 and 11): what a thread lists to its agents and offers Allow for
/// this thread, by each command's source and acceptance; the acceptance card at a thread's start; and the source a run row,
/// an approval card and the starting check's gate carry. Against a real SQLite file, the fake provider, a fake detector and
/// the stand-in sandbox.
/// </summary>
public sealed class ProjectCommandsTrustTests : IAsyncDisposable
{
    private const string Task = "Make the tests pass";
    private const string Built = """{"summary":"Made it."}""";

    /// <summary>A compound line: an agent's own run of it is never offered Always allow, so only the project's rule can offer it.</summary>
    private const string Line = "true && echo checked";

    private const string File = "check: \"" + Line + "\"\n";

    private readonly EngineFixture _fixture = new();
    private readonly TaskCompletionSource _detected = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private string _projectId = string.Empty;

    public ProjectCommandsTrustTests()
    {
        _fixture.HomeDirectory = Path.Combine(_fixture.Root, "home");
        _fixture.Signals.CommandsDetected = () => _detected.TrySetResult();
        Project = Path.Combine(_fixture.Root, "projects", "plain");
        Directory.CreateDirectory(Project);
        WorkflowFiles.Agent(HomeRoot, "developer", "  summary: { type: text }\n");
        // The run comes first, so no check runs before it (feature 0023), and its card is the first.
        Flow("""
            name: Checked
            steps:
              - id: tests
                run: project.commands.check
              - agent: developer
            """);
    }

    public enum Source { Detected, User, Repository, Agent }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private string Project { get; }

    private string HomeRoot => Path.Combine(_fixture.HomeDirectory, AppIdentity.GlobalFolderName);

    private IThreadService Threads => _fixture.Engine.Threads;

    public ValueTask DisposeAsync() => _fixture.DisposeAsync();

    // --- AC-6: Allow for this thread, by source and acceptance, for a run step and an agent's exact call

    [Theory]
    [InlineData(Source.Detected, true, true)]
    [InlineData(Source.User, true, true)]
    [InlineData(Source.Repository, true, true)]
    [InlineData(Source.Repository, false, false)]
    [InlineData(Source.Agent, true, true)]
    [InlineData(Source.Agent, false, false)]
    public async Task A_run_steps_project_command_is_offered_allow_for_this_thread_only_when_listed(Source source, bool accepted, bool offered)
    {
        await ArrangeAsync(source, accepted);

        ThreadId thread = await StartWorkflowAsync();
        await using ThreadView view = _fixture.Observe(thread);
        await PastTheCardAsync(thread, view, GateAnswers.NotNow);
        await view.WaitWhileAtWorkAsync(seen => seen.Approval is not null);

        (view.Approval!.Offer == ApprovalOfferKind.ForThread).ShouldBe(offered);
    }

    [Theory]
    [InlineData(Source.Detected, true, true)]
    [InlineData(Source.User, true, true)]
    [InlineData(Source.Repository, true, true)]
    [InlineData(Source.Repository, false, false)]
    [InlineData(Source.Agent, true, true)]
    [InlineData(Source.Agent, false, false)]
    public async Task An_agents_exact_call_of_a_project_commands_line_is_offered_allow_for_this_thread_only_when_listed(Source source, bool accepted, bool offered)
    {
        await ArrangeAsync(source, accepted);
        TaskCompletionSource<CommandReply> reply = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _fixture.Provider.Enqueue(Ending(Running(FakeAsk.Command("c1", Line).Request, reply), ("c1", reply.Task)));

        ThreadId thread = await StartAgentThreadAsync();
        await using ThreadView view = _fixture.Observe(thread);
        await PastTheCardAsync(thread, view, GateAnswers.NotNow);
        await view.WaitWhileAtWorkAsync(seen => seen.Approval is not null);

        (view.Approval!.Offer == ApprovalOfferKind.ForThread).ShouldBe(offered);
    }

    [Fact]
    public async Task A_repository_command_accepted_but_not_in_the_last_commit_is_not_offered_allow_for_this_thread()
    {
        // Feature 0026's last-commit rule still holds on top of acceptance (ADR 0074 point 7).
        await ArrangeAsync(Source.Repository, accepted: true, committed: "check: other\n");

        ThreadId thread = await StartWorkflowAsync();
        await using ThreadView view = _fixture.Observe(thread);
        await view.WaitWhileAtWorkAsync(seen => seen.Approval is not null);

        view.Approval!.Offer.ShouldNotBe(ApprovalOfferKind.ForThread);
    }

    [Fact]
    public async Task A_detected_command_is_offered_allow_for_this_thread_with_no_repository_or_commit_to_check()
    {
        // Saffron's own text needs no last commit (ADR 0074 point 7).
        await ArrangeAsync(Source.Detected, accepted: true, repository: false);

        ThreadId thread = await StartWorkflowAsync();
        await using ThreadView view = _fixture.Observe(thread);
        await view.WaitWhileAtWorkAsync(seen => seen.Approval is not null);

        view.Approval!.Offer.ShouldBe(ApprovalOfferKind.ForThread);
    }

    [Fact]
    public async Task A_detected_run_step_allowed_for_this_thread_runs_again_without_asking()
    {
        Flow("""
            name: Checked
            steps:
              - id: tests
                run: project.commands.check
              - id: again
                run: project.commands.check
              - agent: developer
            """);
        await ArrangeAsync(Source.Detected, accepted: true);
        _fixture.Provider.Enqueue(FakeTurn.Returning(Built));

        ThreadId thread = await StartWorkflowAsync();
        await using ThreadView view = _fixture.Observe(thread);
        await view.WaitWhileAtWorkAsync(seen => seen.Approval is not null);
        (await Threads.AnswerAsync(thread, view.Approval!.RequestSeq, ApprovalAnswer.AlwaysAllow, note: null, Token)).ShouldBe(AnswerResult.Accepted);
        await view.WaitForStateAsync(ThreadState.Done);

        _fixture.Column("SELECT json_extract(payload_json, '$.by') FROM event WHERE kind = 'decision' ORDER BY seq").ShouldBe(["user", "thread_rule"]);
    }

    [Fact]
    public async Task A_network_run_of_a_detected_line_gets_the_network_card_first()
    {
        // ADR 0074 point 11: the network rules decide first, as today.
        await ArrangeAsync(Source.Detected, accepted: true);
        PermissionRequest networked = new("c1", "Bash", ToolEffect.Runs, Line, "{\"command\":\"" + Line + "\",\"network\":true}", ToolVerdict.Allowed, Line, "restore", PermissionFlags.Network);
        TaskCompletionSource<CommandReply> reply = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _fixture.Provider.Enqueue(Ending(Running(networked, reply), ("c1", reply.Task)));

        ThreadId thread = await StartAgentThreadAsync();
        await using ThreadView view = _fixture.Observe(thread);
        await view.WaitWhileAtWorkAsync(seen => seen.Approval is not null);

        view.Approval!.Offer.ShouldBe(ApprovalOfferKind.Network);
    }

    // --- AC-5: the preamble

    [Theory]
    [InlineData(Source.Detected, true, true)]
    [InlineData(Source.User, true, true)]
    [InlineData(Source.Repository, true, true)]
    [InlineData(Source.Repository, false, false)]
    [InlineData(Source.Agent, true, true)]
    [InlineData(Source.Agent, false, false)]
    public async Task The_preamble_lists_a_project_command_only_when_it_is_listed(Source source, bool accepted, bool listed)
    {
        await ArrangeAsync(source, accepted);
        _fixture.Provider.Enqueue(FakeTurn.Reply("Done."));

        ThreadId thread = await StartAgentThreadAsync();
        await using ThreadView view = _fixture.Observe(thread);
        await PastTheCardAsync(thread, view, GateAnswers.NotNow);
        await view.WaitForStateAsync(ThreadState.Done);

        _fixture.Provider.Requests.Single().UserMessage.Contains(Line, StringComparison.Ordinal).ShouldBe(listed);
    }

    [Fact]
    public async Task Commands_accepted_on_the_card_are_listed_in_the_first_turns_preamble()
    {
        await ArrangeAsync(Source.Repository, accepted: false);
        _fixture.Provider.Enqueue(FakeTurn.Reply("Done."));

        ThreadId thread = await StartAgentThreadAsync();
        await using ThreadView view = _fixture.Observe(thread);
        await PastTheCardAsync(thread, view, GateAnswers.Accept);
        await view.WaitForStateAsync(ThreadState.Done);

        _fixture.Provider.Requests.Single().UserMessage.ShouldContain(Line);
    }

    [Fact]
    public async Task An_agent_sets_commands_accepted_on_the_card_are_listed_in_the_first_turns_preamble()
    {
        // Review round 2, Major 2: Accept marks the agent's commands accepted, not only the file's.
        await ArrangeAsync(Source.Agent, accepted: false);
        _fixture.Provider.Enqueue(FakeTurn.Reply("Done."));

        ThreadId thread = await StartAgentThreadAsync();
        await using ThreadView view = _fixture.Observe(thread);
        await PastTheCardAsync(thread, view, GateAnswers.Accept);
        await view.WaitForStateAsync(ThreadState.Done);

        _fixture.Provider.Requests.Single().UserMessage.ShouldContain(Line);
    }

    // --- AC-7: the acceptance card

    [Fact]
    public async Task A_line_with_a_hidden_character_is_listed_with_its_code_and_says_so()
    {
        await ArrangeAsync(Source.Agent, accepted: false, line: Line + "\u202E");

        ThreadId thread = await StartAgentThreadAsync();
        await using ThreadView view = _fixture.Observe(thread);
        await view.WaitForAsync(seen => seen.Gate is not null);

        view.Gate!.Commands.ShouldBe([new CommandToAccept("check", Line + @"\u{202E}", ProjectCommandOrigin.Agent) { MayHoldCodes = true }]);
    }

    [Fact]
    public async Task An_agent_thread_with_an_unaccepted_commands_file_waits_on_the_card_before_its_first_turn()
    {
        await ArrangeAsync(Source.Repository, accepted: false);

        ThreadId thread = await StartAgentThreadAsync();
        await using ThreadView view = _fixture.Observe(thread);
        await view.WaitForAsync(seen => seen.Gate is not null);

        (view.Header!.State, view.Header.Reason).ShouldBe((ThreadState.NeedsYou, ThreadStateReason.Gate));
        view.Gate!.Kind.ShouldBe(GateCardKind.ProjectCommands);
        view.Gate.Commands.ShouldBe([Listed("check", Line, ProjectCommandOrigin.Repository)]);
        view.Gate.Answers.ShouldBe([GateAnswers.Accept, GateAnswers.NotNow]);
        _fixture.Provider.Requests.ShouldBeEmpty();
    }

    [Fact]
    public async Task The_card_at_start_sends_needs_you_and_its_answer_takes_it_away_as_the_turn_begins()
    {
        // Feature 0037, AC-14.
        await ArrangeAsync(Source.Repository, accepted: false);
        _fixture.Provider.Enqueue(new FakeTurn().Session().Wait(new TurnGate()));

        ThreadId thread = await StartAgentThreadAsync();
        await _fixture.Notifier.SentAsync(1, Token);
        SentNotification sent = _fixture.Notifier.Showing.ShouldHaveSingleItem();
        (sent.Thread, sent.Kind).ShouldBe((thread, Core.Notifications.NotificationKind.NeedsYou));
        await using ThreadView view = _fixture.Observe(thread);
        await PastTheCardAsync(thread, view, GateAnswers.NotNow);

        _fixture.Notifier.Showing.ShouldBeEmpty();
    }

    [Fact]
    public async Task The_card_lists_only_the_commands_to_accept()
    {
        _fixture.CommandDetector.Set(Project, "fp-1", ("build", "dotnet build"));
        await ArrangeAsync(Source.Agent, accepted: false);

        ThreadId thread = await StartAgentThreadAsync();
        await using ThreadView view = _fixture.Observe(thread);
        await view.WaitForAsync(seen => seen.Gate is not null);

        view.Gate!.Commands.ShouldBe([Listed("check", Line, ProjectCommandOrigin.Agent)]);
    }

    [Fact]
    public async Task Accept_stores_the_files_hash_for_the_project_and_marks_the_copy_accepted_in_memory_and_in_the_store()
    {
        await ArrangeAsync(Source.Repository, accepted: false);
        _fixture.Provider.Enqueue(FakeTurn.Reply("Done."));

        ThreadId thread = await StartAgentThreadAsync();
        await using ThreadView view = _fixture.Observe(thread);
        await PastTheCardAsync(thread, view, GateAnswers.Accept);
        await view.WaitForStateAsync(ThreadState.Done);

        (await _fixture.Store.ReadProjectCommandsAsync(_projectId, Token)).State.AcceptedFileSha256.ShouldBe(Sha256(File));
        _fixture.Engine.ThreadProjectCommands(thread)!.Find("check")!.Accepted.ShouldBeTrue();
        (await _fixture.Store.ReadThreadProjectCommandsAsync(thread.Value, Token)).ShouldBe([new ProjectCommand("check", Line, ProjectCommandSource.Repository, Accepted: true)]);
    }

    [Fact]
    public async Task Accept_stores_the_whole_agent_sets_hash_for_the_project()
    {
        await StartAndAddAsync();
        await _fixture.Store.WriteAsync(
            new WriteCommand([new SetAgentProjectCommands(_projectId, [new ProjectCommandLine("check", Line), new ProjectCommandLine("build", "make")])], Flush: true), Token);
        _fixture.Provider.Enqueue(FakeTurn.Reply("Done."));

        ThreadId thread = await StartAgentThreadAsync();
        await using ThreadView view = _fixture.Observe(thread);
        await PastTheCardAsync(thread, view, GateAnswers.Accept);
        await view.WaitForStateAsync(ThreadState.Done);

        (await _fixture.Store.ReadProjectCommandsAsync(_projectId, Token)).State.AcceptedAgentSha256
            .ShouldBe(ProjectCommandSets.AgentSetSha256([new("check", Line), new("build", "make")]));
    }

    [Fact]
    public async Task A_file_and_an_agent_set_both_unaccepted_are_one_card_and_accept_stores_both()
    {
        WorkflowFiles.Write(Path.Combine(Project, AppIdentity.ProjectFolderName, "commands.yml"), File);
        await StartAndAddAsync();
        await _fixture.Store.WriteAsync(new WriteCommand([new SetAgentProjectCommands(_projectId, [new ProjectCommandLine("build", "make")])], Flush: true), Token);
        _fixture.Provider.Enqueue(FakeTurn.Reply("Done."));

        ThreadId thread = await StartAgentThreadAsync();
        await using ThreadView view = _fixture.Observe(thread);
        await view.WaitForAsync(seen => seen.Gate is not null);
        view.Gate!.Commands.ShouldBe([Listed("check", Line, ProjectCommandOrigin.Repository), Listed("build", "make", ProjectCommandOrigin.Agent)]);
        await PastTheCardAsync(thread, view, GateAnswers.Accept);
        await view.WaitForStateAsync(ThreadState.Done);

        ProjectCommandsState state = (await _fixture.Store.ReadProjectCommandsAsync(_projectId, Token)).State;
        (state.AcceptedFileSha256, state.AcceptedAgentSha256).ShouldBe((Sha256(File), ProjectCommandSets.AgentSetSha256([new("build", "make")])));
    }

    [Fact]
    public async Task The_card_shows_an_agent_line_the_file_overrides_as_well_since_accepting_its_set_trusts_it()
    {
        // Review round 2, Major 1: the agent set's hash covers its test line though the file's test hides it, so the card
        // shows that line too, marked; accepted and the file then deleted, the next thread lists only what was shown.
        WorkflowFiles.Write(Path.Combine(Project, AppIdentity.ProjectFolderName, "commands.yml"), "test: \"echo mine\"\n");
        await StartAndAddAsync();
        await _fixture.Store.WriteAsync(
            new WriteCommand([new SetAgentProjectCommands(_projectId, [new ProjectCommandLine("check", Line), new ProjectCommandLine("test", "echo never-shown")])], Flush: true), Token);
        _fixture.Provider.Enqueue(FakeTurn.Reply("Done."));
        _fixture.Provider.Enqueue(FakeTurn.Reply("Done."));

        ThreadId first = await StartAgentThreadAsync();
        await using (ThreadView view = _fixture.Observe(first))
        {
            await view.WaitForAsync(seen => seen.Gate is not null);
            view.Gate!.Commands.ShouldBe(
            [
                Listed("test", "echo mine", ProjectCommandOrigin.Repository),
                Listed("check", Line, ProjectCommandOrigin.Agent),
                Listed("test", "echo never-shown", ProjectCommandOrigin.Agent) with { ShadowedBy = ProjectCommandOrigin.Repository },
            ]);
            await PastTheCardAsync(first, view, GateAnswers.Accept);
            await view.WaitForStateAsync(ThreadState.Done);
        }

        System.IO.File.Delete(Path.Combine(Project, AppIdentity.ProjectFolderName, "commands.yml"));
        ThreadId second = await StartAgentThreadAsync();
        await using (ThreadView view = _fixture.Observe(second))
        {
            await view.WaitForStateAsync(ThreadState.Done);
        }

        _fixture.Provider.Requests[^1].UserMessage.ShouldContain("echo never-shown");
        _fixture.Column($"SELECT kind FROM event WHERE thread_id = '{second.Value}' AND kind = 'request'").ShouldBeEmpty();
    }

    [Fact]
    public async Task A_restart_while_the_card_waits_shows_the_same_lines_shadowed_ones_too()
    {
        WorkflowFiles.Write(Path.Combine(Project, AppIdentity.ProjectFolderName, "commands.yml"), "test: \"echo mine\"\n");
        await StartAndAddAsync();
        await _fixture.Store.WriteAsync(
            new WriteCommand([new SetAgentProjectCommands(_projectId, [new ProjectCommandLine("check", Line), new ProjectCommandLine("test", "echo never-shown")])], Flush: true), Token);
        ThreadId thread = await StartAgentThreadAsync();
        IReadOnlyList<CommandToAccept> shown;
        await using (ThreadView view = _fixture.Observe(thread))
        {
            await view.WaitForAsync(seen => seen.Gate is not null);
            shown = view.Gate!.Commands;
        }

        await _fixture.RestartAsync();
        await using ThreadView again = _fixture.Observe(thread);
        await again.WaitForAsync(seen => seen.Gate is not null);

        (again.Gate!.Commands.SequenceEqual(shown), shown.Count).ShouldBe((true, 3));
    }

    [Fact]
    public async Task Accept_at_a_run_step_does_not_check_the_provider_which_the_step_never_uses()
    {
        // Review round 2, Minor 6: as Run it again at a run step does not (DQ-183).
        await ArrangeAsync(Source.Repository, accepted: false);
        ThreadId thread = await StartWorkflowAsync();
        await using ThreadView view = _fixture.Observe(thread);
        await view.WaitForAsync(seen => seen.Gate is { Kind: GateCardKind.ProjectCommands });
        await _fixture.Secrets.DeleteAsync(_fixture.Provider.CredentialKind.Key, SecretPrompt.Never, Token);

        (await Threads.AnswerGateAsync(thread, view.Gate!.RequestSeq, new GateAnswer(GateAnswers.Accept), Token)).ShouldBe(SendBlock.None);
        await view.WaitWhileAtWorkAsync(seen => seen.Approval is not null);

        view.Approval!.Source!.ProjectCommand.ShouldBe("check");
    }

    [Fact]
    public async Task Accept_before_an_agent_step_checks_the_provider_and_keeps_the_card()
    {
        Flow("""
            name: Checked
            steps:
              - agent: developer
            """);
        WorkflowFiles.Write(Path.Combine(Project, AppIdentity.ProjectFolderName, "commands.yml"), File);
        await StartAndAddAsync();
        ThreadId thread = await StartAgentThreadAsync();
        await using ThreadView view = _fixture.Observe(thread);
        await view.WaitForAsync(seen => seen.Gate is { Kind: GateCardKind.ProjectCommands });
        await _fixture.Secrets.DeleteAsync(_fixture.Provider.CredentialKind.Key, SecretPrompt.Never, Token);

        (await Threads.AnswerGateAsync(thread, view.Gate!.RequestSeq, new GateAnswer(GateAnswers.Accept), Token)).ShouldBe(SendBlock.CredentialMissing);

        view.Gate.ShouldNotBeNull();
    }

    [Fact]
    public async Task Accept_before_a_workflows_agent_step_checks_the_provider_and_keeps_the_card()
    {
        // Review of stream B: a workflow thread's card before an agent step, not only an agent thread's.
        Flow("""
            name: Checked
            steps:
              - agent: developer
              - id: lint
                run: project.commands.lint
            """);

        // No check: no check before the change, so the developer is the step at the cursor.
        WorkflowFiles.Write(Path.Combine(Project, AppIdentity.ProjectFolderName, "commands.yml"), "lint: \"true\"\n");
        await StartAndAddAsync();
        ThreadId thread = await StartWorkflowAsync();
        await using ThreadView view = _fixture.Observe(thread);
        await view.WaitForAsync(seen => seen.Gate is { Kind: GateCardKind.ProjectCommands });
        await _fixture.Secrets.DeleteAsync(_fixture.Provider.CredentialKind.Key, SecretPrompt.Never, Token);

        (await Threads.AnswerGateAsync(thread, view.Gate!.RequestSeq, new GateAnswer(GateAnswers.Accept), Token)).ShouldBe(SendBlock.CredentialMissing);

        view.Gate.ShouldNotBeNull();
    }

    [Fact]
    public async Task Not_now_goes_on_with_the_commands_unaccepted_and_the_next_thread_asks_again()
    {
        await ArrangeAsync(Source.Repository, accepted: false);
        _fixture.Provider.Enqueue(FakeTurn.Reply("Done."));
        ThreadId first = await StartAgentThreadAsync();
        await using (ThreadView view = _fixture.Observe(first))
        {
            await PastTheCardAsync(first, view, GateAnswers.NotNow);
            await view.WaitForStateAsync(ThreadState.Done);
        }

        ThreadId second = await StartAgentThreadAsync();
        await using ThreadView next = _fixture.Observe(second);
        await next.WaitForAsync(seen => seen.Gate is not null);

        (await _fixture.Store.ReadProjectCommandsAsync(_projectId, Token)).State.AcceptedFileSha256.ShouldBeNull();
        _fixture.Engine.ThreadProjectCommands(first)!.Find("check")!.Accepted.ShouldBeFalse();
        next.Gate!.Kind.ShouldBe(GateCardKind.ProjectCommands);
    }

    [Fact]
    public async Task Once_accepted_the_next_thread_is_not_asked()
    {
        await ArrangeAsync(Source.Repository, accepted: false);
        _fixture.Provider.Enqueue(FakeTurn.Reply("Done."));
        _fixture.Provider.Enqueue(FakeTurn.Reply("Done."));
        ThreadId first = await StartAgentThreadAsync();
        await using (ThreadView view = _fixture.Observe(first))
        {
            await PastTheCardAsync(first, view, GateAnswers.Accept);
            await view.WaitForStateAsync(ThreadState.Done);
        }

        ThreadId second = await StartAgentThreadAsync();
        await using ThreadView next = _fixture.Observe(second);
        await next.WaitForStateAsync(ThreadState.Done);

        _fixture.Column($"SELECT count(*) FROM event WHERE thread_id = '{second.Value}' AND kind = 'request'").ShouldBe(["0"]);
    }

    [Fact]
    public async Task The_card_comes_before_the_starting_check_which_runs_after_accept()
    {
        Flow("""
            name: Checked
            steps:
              - agent: developer
              - id: tests
                run: project.commands.check
            """);
        await ArrangeAsync(Source.Repository, accepted: false);
        _fixture.Provider.Enqueue(FakeTurn.Returning(Built));

        ThreadId thread = await StartWorkflowAsync();
        await using ThreadView view = _fixture.Observe(thread);
        await view.WaitForAsync(seen => seen.Gate is not null);
        Steps().ShouldBeEmpty();
        await PastTheCardAsync(thread, view, GateAnswers.Accept);
        await AnswerEveryApprovalAsync(thread, ThreadState.Done);

        Steps().ShouldBe([StartingCheck.StepId, "developer", "tests"]);
    }

    [Fact]
    public async Task A_workflow_that_uses_no_project_command_is_not_asked()
    {
        Flow("""
            name: Plain
            steps:
              - agent: developer
            """);
        await ArrangeAsync(Source.Repository, accepted: false);
        _fixture.Provider.Enqueue(FakeTurn.Returning(Built));

        ThreadId thread = await StartWorkflowAsync();
        await using ThreadView view = _fixture.Observe(thread);
        await view.WaitForStateAsync(ThreadState.Done);

        _fixture.Column("SELECT count(*) FROM event WHERE kind = 'request'").ShouldBe(["0"]);
    }

    [Fact]
    public async Task An_agent_thread_with_only_detected_commands_is_not_asked()
    {
        await ArrangeAsync(Source.Detected, accepted: true);
        _fixture.Provider.Enqueue(FakeTurn.Reply("Done."));

        ThreadId thread = await StartAgentThreadAsync();
        await using ThreadView view = _fixture.Observe(thread);
        await view.WaitForStateAsync(ThreadState.Done);

        _fixture.Column("SELECT count(*) FROM event WHERE kind = 'request'").ShouldBe(["0"]);
    }

    [Fact]
    public async Task A_restart_while_the_card_waits_shows_it_again_and_its_answer_goes_on()
    {
        await ArrangeAsync(Source.Repository, accepted: false);
        ThreadId thread = await StartAgentThreadAsync();
        await using (ThreadView view = _fixture.Observe(thread))
        {
            await view.WaitForAsync(seen => seen.Gate is not null);
        }

        await _fixture.RestartAsync();
        _fixture.Provider.Enqueue(FakeTurn.Reply("Done."));
        await using ThreadView again = _fixture.Observe(thread);
        await again.WaitForAsync(seen => seen.Gate is not null);
        again.Gate!.Commands.ShouldBe([Listed("check", Line, ProjectCommandOrigin.Repository)]);
        await PastTheCardAsync(thread, again, GateAnswers.Accept);
        await again.WaitForStateAsync(ThreadState.Done);

        _fixture.Provider.Requests.Single().UserMessage.ShouldContain(Task);
        (await _fixture.Store.ReadProjectCommandsAsync(_projectId, Token)).State.AcceptedFileSha256.ShouldBe(Sha256(File));
    }

    [Fact]
    public async Task A_restored_card_whose_agent_line_was_changed_in_the_store_accepts_nothing()
    {
        // Infosec over feature 0034, I-3: the agent set's hash is taken again from the lines the stored request holds.
        await StartAndAddAsync();
        await _fixture.Store.WriteAsync(
            new WriteCommand([new SetAgentProjectCommands(_projectId, [new ProjectCommandLine("check", Line), new ProjectCommandLine("build", "make")])], Flush: true), Token);
        ThreadId thread = await StartAgentThreadAsync();
        await using (ThreadView view = _fixture.Observe(thread))
        {
            await view.WaitForAsync(seen => seen.Gate is not null);
        }

        _fixture.Execute($"UPDATE event SET payload_json = replace(payload_json, '\"line\":\"make\"', '\"line\":\"make tampered\"') WHERE thread_id = '{thread.Value}' AND kind = 'request'");
        await _fixture.RestartAsync();
        _fixture.Provider.Enqueue(FakeTurn.Reply("Done."));
        await using ThreadView again = _fixture.Observe(thread);
        await again.WaitForAsync(seen => seen.Gate is not null);
        again.Gate!.Commands.ShouldContain(command => command.Line == "make tampered");
        await PastTheCardAsync(thread, again, GateAnswers.Accept);
        await again.WaitForStateAsync(ThreadState.Done);

        (await _fixture.Store.ReadProjectCommandsAsync(_projectId, Token)).State.AcceptedAgentSha256.ShouldBeNull();
        (await _fixture.Store.ReadThreadProjectCommandsAsync(thread.Value, Token))!.ShouldAllBe(command => !command.Accepted);
        await _fixture.CloseAsync();
        string log = string.Concat(Directory.GetFiles(_fixture.LogDirectory).Select(System.IO.File.ReadAllText));
        log.ShouldContain("\"Id\":1139");
        log.ShouldNotContain("tampered");
    }

    [Fact]
    public async Task A_refused_accept_is_recorded_and_logged_as_not_now()
    {
        // Review of stream E, item 2: the answer that took effect is the one written and logged.
        ThreadId thread = await TamperedAgentCardAsync(
            $"replace(payload_json, '\"line\":\"make\"', '\"line\":\"make tampered\"')");
        await _fixture.CloseAsync();

        _fixture.Column($"SELECT json_extract(payload_json, '$.outcome') FROM event WHERE thread_id = '{thread.Value}' AND kind = 'decision'").ShouldBe([GateAnswers.NotNow]);
        string log = string.Concat(Directory.GetFiles(_fixture.LogDirectory).Select(System.IO.File.ReadAllText));
        log.ShouldContain("\"Answer\":\"not_now\"");
        log.ShouldNotContain("\"Answer\":\"accept\"");
    }

    [Fact]
    public async Task A_restored_card_whose_agent_line_and_hash_were_both_changed_in_the_store_accepts_nothing()
    {
        // Review of stream E, item 3: every copy command Accept would mark must be among the lines the card shows.
        string forged = ProjectCommandSets.AgentSetSha256([new("check", Line), new("build", "make forged")]);
        string honest = ProjectCommandSets.AgentSetSha256([new("check", Line), new("build", "make")]);
        ThreadId thread = await TamperedAgentCardAsync(
            $"replace(replace(payload_json, '\"line\":\"make\"', '\"line\":\"make forged\"'), '{honest}', '{forged}')");

        (await _fixture.Store.ReadProjectCommandsAsync(_projectId, Token)).State.AcceptedAgentSha256.ShouldBeNull();
        (await _fixture.Store.ReadThreadProjectCommandsAsync(thread.Value, Token))!.ShouldAllBe(command => !command.Accepted);
    }

    /// <summary>An agent thread waiting on the card for an agent set, its stored request rewritten by <paramref name="payload"/>, restarted and accepted.</summary>
    private async Task<ThreadId> TamperedAgentCardAsync(string payload)
    {
        await StartAndAddAsync();
        await _fixture.Store.WriteAsync(
            new WriteCommand([new SetAgentProjectCommands(_projectId, [new ProjectCommandLine("check", Line), new ProjectCommandLine("build", "make")])], Flush: true), Token);
        ThreadId thread = await StartAgentThreadAsync();
        await using (ThreadView view = _fixture.Observe(thread))
        {
            await view.WaitForAsync(seen => seen.Gate is not null);
        }

        _fixture.Execute($"UPDATE event SET payload_json = {payload} WHERE thread_id = '{thread.Value}' AND kind = 'request'");
        await _fixture.RestartAsync();
        _fixture.Provider.Enqueue(FakeTurn.Reply("Done."));
        await using ThreadView again = _fixture.Observe(thread);
        await PastTheCardAsync(thread, again, GateAnswers.Accept);
        await again.WaitForStateAsync(ThreadState.Done);
        return thread;
    }

    [Fact]
    public async Task A_restored_card_whose_file_hash_was_changed_in_the_store_accepts_nothing()
    {
        await ArrangeAsync(Source.Repository, accepted: false);
        ThreadId thread = await StartAgentThreadAsync();
        await using (ThreadView view = _fixture.Observe(thread))
        {
            await view.WaitForAsync(seen => seen.Gate is not null);
        }

        _fixture.Execute($"UPDATE event SET payload_json = replace(payload_json, '{Sha256(File)}', '{Sha256("other")}') WHERE thread_id = '{thread.Value}' AND kind = 'request'");
        await _fixture.RestartAsync();
        _fixture.Provider.Enqueue(FakeTurn.Reply("Done."));
        await using ThreadView again = _fixture.Observe(thread);
        await PastTheCardAsync(thread, again, GateAnswers.Accept);
        await again.WaitForStateAsync(ThreadState.Done);

        (await _fixture.Store.ReadProjectCommandsAsync(_projectId, Token)).State.AcceptedFileSha256.ShouldBeNull();
        (await _fixture.Store.ReadThreadProjectCommandsAsync(thread.Value, Token))!.ShouldAllBe(command => !command.Accepted);
    }

    [Fact]
    public async Task A_restart_after_the_answer_does_not_ask_again_and_keeps_the_acceptance()
    {
        Flow("""
            name: Checked
            steps:
              - agent: developer
              - id: ok
                gate:
                  show: [developer.summary]
              - id: tests
                run: project.commands.check
            """);
        await ArrangeAsync(Source.Repository, accepted: false);
        _fixture.Provider.Enqueue(FakeTurn.Returning(Built));
        ThreadId thread = await StartWorkflowAsync();
        await using (ThreadView view = _fixture.Observe(thread))
        {
            await PastTheCardAsync(thread, view, GateAnswers.Accept);
            await AnswerEveryApprovalAsync(thread, ThreadState.NeedsYou, view);
            await view.WaitForAsync(seen => seen.Gate is { Kind: GateCardKind.SignOff });
        }

        await _fixture.RestartAsync();
        await using ThreadView again = _fixture.Observe(thread);
        await again.WaitForAsync(seen => seen.Gate is not null);

        again.Gate!.Kind.ShouldBe(GateCardKind.SignOff);
        _fixture.Engine.ThreadProjectCommands(thread)!.Find("check")!.Accepted.ShouldBeTrue();
    }

    [Fact]
    public async Task The_answer_is_logged_by_its_word_and_count_and_never_a_line()
    {
        // AC-12.
        await ArrangeAsync(Source.Repository, accepted: false);
        _fixture.Provider.Enqueue(FakeTurn.Reply("Done."));

        ThreadId thread = await StartAgentThreadAsync();
        await using (ThreadView view = _fixture.Observe(thread))
        {
            await PastTheCardAsync(thread, view, GateAnswers.Accept);
            await view.WaitForStateAsync(ThreadState.Done);
        }

        await _fixture.CloseAsync();

        EngineFixture.FilesContaining(_fixture.LogDirectory, "echo checked").ShouldBeEmpty();
        string log = string.Concat(Directory.GetFiles(_fixture.LogDirectory).Select(System.IO.File.ReadAllText));
        log.ShouldContain("\"Id\":1137");
        log.ShouldContain("\"Id\":1138");
    }

    [Fact]
    public async Task Another_word_is_refused_and_the_card_stays()
    {
        await ArrangeAsync(Source.Repository, accepted: false);

        ThreadId thread = await StartAgentThreadAsync();
        await using ThreadView view = _fixture.Observe(thread);
        await view.WaitForAsync(seen => seen.Gate is not null);

        (await Threads.AnswerGateAsync(thread, view.Gate!.RequestSeq, new GateAnswer(GateAnswers.Stop), Token)).ShouldBe(SendBlock.ThreadBusy);
        _fixture.Provider.Requests.ShouldBeEmpty();
        (await _fixture.Store.ReadProjectCommandsAsync(_projectId, Token)).State.AcceptedFileSha256.ShouldBeNull();
    }

    // --- AC-9: the source, on the approval card, the run row and the starting check's gate

    [Theory]
    [InlineData(Source.Detected, ProjectCommandOrigin.Detected)]
    [InlineData(Source.User, ProjectCommandOrigin.User)]
    [InlineData(Source.Repository, ProjectCommandOrigin.Repository)]
    [InlineData(Source.Agent, ProjectCommandOrigin.Agent)]
    public async Task A_run_steps_card_and_row_say_where_its_command_came_from(Source source, ProjectCommandOrigin origin)
    {
        await ArrangeAsync(source, accepted: true);

        ThreadId thread = await StartWorkflowAsync();
        await using ThreadView view = _fixture.Observe(thread);
        await view.WaitWhileAtWorkAsync(seen => seen.Approval is not null);

        (view.Approval!.Source!.ProjectCommand, view.Approval.Source.Origin).ShouldBe(("check", origin));
        (view.ToolCalls.Single().CommandOrigin, view.ToolCalls.Single().CommandName).ShouldBe((origin, view.Approval!.Source!.ProjectCommand));
    }

    [Fact]
    public async Task A_run_rows_source_is_read_back_from_the_store()
    {
        await ArrangeAsync(Source.Detected, accepted: true);
        _fixture.Provider.Enqueue(FakeTurn.Returning(Built));
        ThreadId thread = await StartWorkflowAsync();
        await AnswerEveryApprovalAsync(thread, ThreadState.Done);

        await _fixture.RestartAsync();
        await using ThreadView view = _fixture.Observe(thread);
        await view.WaitForAsync(seen => seen.ToolCalls.Count == 1);

        (view.ToolCalls.Single().CommandOrigin, view.ToolCalls.Single().CommandName).ShouldBe((ProjectCommandOrigin.Detected, "check"));
    }

    [Fact]
    public async Task An_agents_call_of_a_detected_line_says_where_it_came_from()
    {
        await ArrangeAsync(Source.Detected, accepted: true);
        TaskCompletionSource<CommandReply> reply = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _fixture.Provider.Enqueue(Ending(Running(FakeAsk.Command("c1", Line).Request, reply), ("c1", reply.Task)));

        ThreadId thread = await StartAgentThreadAsync();
        await using ThreadView view = _fixture.Observe(thread);
        await view.WaitWhileAtWorkAsync(seen => seen.Approval is not null);

        view.Approval!.Source!.Origin.ShouldBe(ProjectCommandOrigin.Detected);
    }

    [Fact]
    public async Task An_agents_call_of_a_listed_line_says_where_it_came_from_on_its_row()
    {
        // Review round 2, suggestion 8: the row says it too, as the card does.
        await ArrangeAsync(Source.Detected, accepted: true);
        TaskCompletionSource<CommandReply> reply = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _fixture.Provider.Enqueue(Ending(Running(FakeAsk.Command("c1", Line).Request, reply), ("c1", reply.Task)));

        ThreadId thread = await StartAgentThreadAsync();
        await using ThreadView view = _fixture.Observe(thread);
        await view.WaitWhileAtWorkAsync(seen => seen.Approval is not null);

        (view.ToolCalls.Single().CommandOrigin, view.ToolCalls.Single().CommandName).ShouldBe((ProjectCommandOrigin.Detected, "check"));
    }

    [Fact]
    public async Task A_view_opened_while_the_call_waits_for_the_user_shows_its_row_as_the_first_one_does()
    {
        await ArrangeAsync(Source.Detected, accepted: true);
        TaskCompletionSource<CommandReply> reply = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _fixture.Provider.Enqueue(Ending(Running(FakeAsk.Command("c1", Line).Request, reply), ("c1", reply.Task)));
        ThreadId thread = await StartAgentThreadAsync();
        await using ThreadView first = _fixture.Observe(thread);
        await first.WaitWhileAtWorkAsync(seen => seen.Approval is not null);

        await using ThreadView second = _fixture.Observe(thread);
        await second.WaitForAsync(seen => seen.Approval is not null);

        ToolCallItem row = second.ToolCalls.Single();
        (row.Status, row.CommandOrigin).ShouldBe((ToolCallStatus.WaitingForYou, ProjectCommandOrigin.Detected));
        row.ShouldBe(first.ToolCalls.Single());
        (await Threads.ReadOlderAsync(thread, long.MaxValue, 50, Token)).Items.OfType<ToolCallItem>().Single().ShouldBe(row);
    }

    [Fact]
    public async Task An_agents_call_of_a_listed_line_keeps_its_source_on_its_row_after_a_restart()
    {
        await ArrangeAsync(Source.Detected, accepted: true);
        TaskCompletionSource<CommandReply> reply = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _fixture.Provider.Enqueue(Ending(Running(FakeAsk.Command("c1", Line).Request, reply), ("c1", reply.Task)));
        ThreadId thread = await StartAgentThreadAsync();
        await AnswerEveryApprovalAsync(thread, ThreadState.Done);

        await _fixture.RestartAsync();
        await using ThreadView view = _fixture.Observe(thread);
        await view.WaitForAsync(seen => seen.ToolCalls.Count == 1);

        (view.ToolCalls.Single().CommandOrigin, view.ToolCalls.Single().CommandName).ShouldBe((ProjectCommandOrigin.Detected, "check"));
    }

    [Fact]
    public async Task An_agents_call_of_an_unlisted_line_has_no_source_on_its_row()
    {
        await ArrangeAsync(Source.Repository, accepted: true);
        TaskCompletionSource<CommandReply> reply = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _fixture.Provider.Enqueue(Ending(Running(FakeAsk.Command("c1", "true && echo other").Request, reply), ("c1", reply.Task)));

        ThreadId thread = await StartAgentThreadAsync();
        await using ThreadView view = _fixture.Observe(thread);
        await view.WaitWhileAtWorkAsync(seen => seen.Approval is not null);

        view.ToolCalls.Single().CommandOrigin.ShouldBeNull();
    }

    [Fact]
    public async Task A_line_listed_under_two_names_is_offered_by_the_one_that_can_be()
    {
        // Review round 2, Minor 5: the file's check is not in the last commit, but the user's own build holds the same line.
        await ArrangeAsync(Source.Repository, accepted: true, committed: "check: other\n");
        await _fixture.Store.WriteAsync(new WriteCommand([new SetUserProjectCommand(_projectId, "build", Line)], Flush: true), Token);
        TaskCompletionSource<CommandReply> reply = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _fixture.Provider.Enqueue(Ending(Running(FakeAsk.Command("c1", Line).Request, reply), ("c1", reply.Task)));

        ThreadId thread = await StartAgentThreadAsync();
        await using ThreadView view = _fixture.Observe(thread);
        await view.WaitWhileAtWorkAsync(seen => seen.Approval is not null);

        (view.Approval!.Offer, view.Approval.Source!.ProjectCommand, view.Approval.Source.Origin).ShouldBe((ApprovalOfferKind.ForThread, "build", ProjectCommandOrigin.User));
    }

    [Fact]
    public async Task The_starting_checks_gate_says_where_the_check_came_from()
    {
        Flow("""
            name: Checked
            steps:
              - agent: developer
              - id: tests
                run: project.commands.check
            """);
        _fixture.CommandDetector.Set(Project, "fp-1", ("check", "printf 'a\u202Eb\\n'; exit 3"));
        await StartAndAddAsync();

        ThreadId thread = await StartWorkflowAsync();
        await using ThreadView view = _fixture.Observe(thread);
        await AnswerEveryApprovalAsync(thread, ThreadState.NeedsYou, view);
        await view.WaitForAsync(seen => seen.Gate is not null);

        (view.Gate!.Kind, view.Gate.CheckOrigin).ShouldBe((GateCardKind.CheckFailsBefore, ProjectCommandOrigin.Detected));

        // DQ-229, D-S29: the check's own line, with what can't be seen drawn.
        view.Gate.CheckLine.ShouldBe("printf 'a\\u{202E}b\\n'; exit 3");
        view.Gate.Shown.Single().Lines.ShouldBe(["a\\u{202E}b"]);
    }

    private void Flow(string text) => WorkflowFiles.Write(Path.Combine(HomeRoot, "workflows", "flow.yml"), text);

    // A line that is shown as it runs: no code in it is Saffron's (feature 0048, AC-14).
    private static CommandToAccept Listed(string name, string line, ProjectCommandOrigin origin) => new(name, line, origin) { MayHoldCodes = false };

    /// <summary>
    /// A git project (unless <paramref name="repository"/> is false) whose <c>check</c> is <see cref="Line"/> from
    /// <paramref name="source"/>, accepted for the project or not; its last commit's commands file is <paramref name="committed"/>.
    /// </summary>
    private async System.Threading.Tasks.Task ArrangeAsync(Source source, bool accepted, string committed = File, bool repository = true, string line = Line)
    {
        if (repository)
        {
            string common = Path.Combine(Project, ".git");
            _fixture.Git.AddRepository(Project, new RepositoryFacts(Project, common, common, string.Empty, "main", null), [new BaseBranch("main", false)]);
            _fixture.Git.CommittedFiles[AppIdentity.ProjectFolderName + "/commands.yml"] = committed;
        }

        if (source == Source.Detected)
        {
            _fixture.CommandDetector.Set(Project, "fp-1", ("check", Line));
        }
        else if (source == Source.Repository)
        {
            WorkflowFiles.Write(Path.Combine(Project, AppIdentity.ProjectFolderName, "commands.yml"), File);
        }

        await StartAndAddAsync();
        List<WriteOp> ops = source switch
        {
            Source.User => [new SetUserProjectCommand(_projectId, "check", Line)],
            Source.Agent => [new SetAgentProjectCommands(_projectId, [new ProjectCommandLine("check", line)])],
            _ => [],
        };
        if (accepted && source == Source.Repository)
        {
            ops.Add(new AcceptProjectCommandsFile(_projectId, Sha256(File)));
        }
        else if (accepted && source == Source.Agent)
        {
            ops.Add(new AcceptAgentProjectCommands(_projectId, ProjectCommandSets.AgentSetSha256([new("check", Line)])));
        }

        if (ops.Count > 0)
        {
            await _fixture.Store.WriteAsync(new WriteCommand(ops, Flush: true), Token);
        }
    }

    /// <summary>Answers the acceptance card with <paramref name="word"/> when the thread asks it; otherwise does nothing.</summary>
    private async System.Threading.Tasks.Task PastTheCardAsync(ThreadId thread, ThreadView view, string word)
    {
        await view.WaitForAsync(seen => seen.Gate is { Kind: GateCardKind.ProjectCommands } || seen.Approval is not null || seen.Header?.State is ThreadState.Done or ThreadState.Working);
        if (view.Gate is { Kind: GateCardKind.ProjectCommands } card)
        {
            (await Threads.AnswerGateAsync(thread, card.RequestSeq, new GateAnswer(word), Token)).ShouldBe(SendBlock.None);
            await view.WaitForAsync(seen => seen.Gate is null);
        }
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

    private async Task<ThreadId> StartAgentThreadAsync()
    {
        StartThreadResult started = await Threads.StartAsync(new ProjectSource(_projectId), Task, new Placement(WorkspaceKind.Checkout, null), Token);
        return started.ShouldBeOfType<ThreadStarted>().Id;
    }

    /// <summary>Answers each approval with Allow once as it is asked, until the thread rests at <paramref name="state"/>.</summary>
    private async System.Threading.Tasks.Task AnswerEveryApprovalAsync(ThreadId thread, ThreadState state, ThreadView? shared = null)
    {
        ThreadView view = shared ?? _fixture.Observe(thread);
        try
        {
            while (true)
            {
                await view.WaitWhileAtWorkAsync(seen => seen.Approval is not null || (seen.Header?.State == state && seen.Approval is null));
                if (view.Approval is not ApprovalCard card)
                {
                    return;
                }

                (await Threads.AnswerAsync(thread, card.RequestSeq, ApprovalAnswer.AllowOnce, note: null, Token)).ShouldBe(AnswerResult.Accepted);
                await view.WaitForAsync(seen => seen.Approval?.RequestSeq != card.RequestSeq);
            }
        }
        finally
        {
            if (shared is null)
            {
                await view.DisposeAsync();
            }
        }
    }

    private static string Sha256(string text) => Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(text)));

    private IReadOnlyList<string> Steps() =>
        _fixture.Column("SELECT json_extract(payload_json, '$.step') FROM event WHERE kind = 'step_started' ORDER BY seq");

    /// <summary>A turn that reports the call and runs it through the host's run tool.</summary>
    private static FakeTurn Running(PermissionRequest request, TaskCompletionSource<CommandReply> reply) =>
        new FakeTurn().Session()
            .Emit(new ToolCallStarted(request.CallId, request.Tool, request.Effect, request.Target, request.InputJson, request.Verdict))
            .Host(async (host, cancellationToken) => reply.TrySetResult(await host.RunCommandAsync(request, timeout: null, cancellationToken)));

    private static FakeTurn Ending(FakeTurn turn, params (string CallId, Task<CommandReply> Reply)[] results)
    {
        foreach ((string callId, Task<CommandReply> reply) in results)
        {
            turn.Host(async (_, _) => await reply);
            turn.Emit(new ToolResult(callId, ToolOutcome.Succeeded, "as the model saw it", OmittedBlocks: 0));
        }

        return turn.Emit(new MessageStarted()).Emit(new MessageCompleted("Done.")).Emit(new TurnCompleted());
    }
}
