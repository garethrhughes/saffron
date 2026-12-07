using System.Text.Json;
using Saffron.Contracts.Hosting;
using Saffron.Contracts.Threads;
using Saffron.Contracts.Workspace;
using Saffron.Core.Definitions;
using Saffron.Core.Permissions;
using Saffron.Core.Providers;
using Saffron.Engine.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Engine.Tests;

/// <summary>Feature 0007 (slice 3a): a thread that runs an agent file, from its copy (AC-1 to AC-4, AC-6, AC-7, AC-9 to AC-11).</summary>
public sealed class AgentThreadTests : IAsyncDisposable
{
    private const string Marker = "AGENT-MARKER-5c1e";

    /// <summary>What an agent with no <c>returns:</c> block returns (feature 0008).</summary>
    private const string Summary = """{"summary":"Done"}""";

    private readonly EngineFixture _fixture;
    private readonly string _home;

    public AgentThreadTests()
    {
        _fixture = new EngineFixture();
        _home = Path.Combine(_fixture.Root, "home");
        _fixture.HomeDirectory = _home;
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static Placement Scratchpad => new(WorkspaceKind.Scratchpad, null);

    private IThreadService Threads => _fixture.Engine.Threads;

    private string HomeRoot => Path.Combine(_home, AppIdentity.GlobalFolderName);

    public ValueTask DisposeAsync() => _fixture.DisposeAsync();

    [Fact]
    public async Task The_menu_lists_the_assistant_then_the_projects_agents_then_every_projects()
    {
        await _fixture.StartAsync();
        string project = await AddProjectAsync();
        WriteAgent(Path.Combine(project, AppIdentity.ProjectFolderName), "developer", "From the project");
        WriteAgent(HomeRoot, "developer", "From home");
        WriteAgent(HomeRoot, "writer", "Writes", tools: "[Fetch]");

        IReadOnlyList<AgentChoice> scratch = await Threads.ListAgentsAsync(new ScratchpadSource(), Token);
        IReadOnlyList<AgentChoice> inProject = await Threads.ListAgentsAsync(new ProjectSource(_projectId), Token);

        scratch.Select(choice => (choice.Name, choice.Origin, choice.CanChoose)).ShouldBe(
            [("assistant", AgentOrigin.BuiltIn, true), ("developer", AgentOrigin.EveryProject, true), ("writer", AgentOrigin.EveryProject, false)]);
        inProject.Select(choice => (choice.Name, choice.Origin, choice.CanChoose)).ShouldBe(
            [("assistant", AgentOrigin.BuiltIn, true), ("developer", AgentOrigin.Project, true), ("developer", AgentOrigin.EveryProject, false), ("writer", AgentOrigin.EveryProject, false)]);
        inProject[2].Unavailable!.ShouldContain("Hidden");
        inProject[3].Unavailable!.ShouldContain("agents/writer.md, line 4");
    }

    [Fact]
    public async Task When_the_provider_cannot_list_its_models_an_agent_with_a_model_has_a_problem_and_the_others_run()
    {
        // Review of the 0001 fixes, item 3: the menu and a start never fail on the model list; it is read once per listing.
        await _fixture.StartAsync();
        _fixture.Provider.ModelsFailure = new InvalidOperationException("The CLI is not there.");
        WriteAgent(HomeRoot, "developer", "Builds", model: "fake-large");
        WriteAgent(HomeRoot, "writer", "Writes");
        WriteAgent(HomeRoot, "reader", "Reads", model: "fake-default");
        int before = _fixture.Provider.ModelsReads;

        IReadOnlyList<AgentChoice> choices = await Threads.ListAgentsAsync(new ScratchpadSource(), Token);

        _fixture.Provider.ModelsReads.ShouldBe(before + 1);
        choices.Select(choice => (choice.Name, choice.CanChoose)).ShouldBe([("assistant", true), ("developer", false), ("reader", false), ("writer", true)]);
        choices.Single(choice => choice.Name == "developer").Unavailable!.ShouldContain("line 4: Saffron couldn't get this provider's models, so it can't check fake-large.");
        _fixture.Provider.Enqueue(FakeTurn.Returning(Summary));
        (await Threads.StartAsync(new ScratchpadSource(), "Write it", Scratchpad, "writer", Token)).ShouldBeOfType<ThreadStarted>();
        (await Threads.StartAsync(new ScratchpadSource(), "Build it", Scratchpad, "developer", Token)).ShouldNotBeOfType<ThreadStarted>();
    }

    [Fact]
    public async Task A_thread_runs_with_the_agents_instructions_model_tools_and_skills()
    {
        await _fixture.StartAsync();
        WriteAgent(HomeRoot, "reader", "Reads", tools: "[Read, Grep]", model: "fake-large", skills: "[notes]");
        WriteSkill(HomeRoot, "notes", "How to keep notes");
        _fixture.Provider.Enqueue(FakeTurn.Returning(Summary, "Done."));

        ThreadId thread = await RunAsync("Read the notes", "reader");

        TurnRequest request = _fixture.Provider.Requests.Single();
        request.ModelAlias.ShouldBe("fake-large");
        request.GrantedTools.ShouldBe(["Read", "Grep"]);
        string instructions = await File.ReadAllTextAsync(request.InstructionsFile!, Token);
        instructions.ShouldStartWith(Marker);
        instructions.ShouldContain("- notes: How to keep notes (" + Path.Combine(request.SkillsDirectory!, "notes", "SKILL.md") + ")");
        File.Exists(Path.Combine(request.SkillsDirectory!, "notes", "scripts", "tidy.sh")).ShouldBeTrue();
        request.InstructionsFile.ShouldStartWith(_fixture.Paths.RunDirectory(thread.Value));
        StepStarted().ShouldBe(("reader", "fake-large", true));
    }

    [Fact]
    public async Task No_agent_runs_as_the_assistant_with_every_tool_and_no_instructions()
    {
        await _fixture.StartAsync();
        _fixture.Provider.Enqueue(FakeTurn.Reply("Hi."));

        await RunAsync("Hello", agent: null);

        TurnRequest request = _fixture.Provider.Requests.Single();
        request.InstructionsFile.ShouldBeNull();
        request.SkillsDirectory.ShouldBeNull();
        request.GrantedTools.ShouldBe(ScratchpadPolicy.Tools);
        StepStarted().ShouldBe(("assistant", "fake-default", false));
    }

    [Fact]
    public async Task An_agent_with_no_tools_line_gets_no_tools_and_a_call_is_denied_not_asked()
    {
        await _fixture.StartAsync();
        WriteAgent(HomeRoot, "talker", "Talks");
        PermissionDecision? decision = null;
        _fixture.Provider.Enqueue(new FakeTurn().Session().Host(async (host, cancellationToken) =>
        {
            decision = await host.RequestPermissionAsync(FakeAsk.Command("call-1", "ls").Request, cancellationToken);
        }).Emit(new OutputReturned(Summary)).Emit(new TurnCompleted()));

        await RunAsync("List the files", "talker");

        _fixture.Provider.Requests.Single().GrantedTools.ShouldBeEmpty();
        decision.ShouldNotBeNull().ShouldNotBeOfType<PermissionAllowed>();
        _fixture.Column("SELECT count(*) FROM event WHERE kind = 'request'").ShouldBe(["0"]);
        _fixture.Column("SELECT payload_json FROM event WHERE kind = 'decision'").Single().ShouldContain(PermissionRules.NotGranted);
    }

    [Fact]
    public async Task Editing_or_deleting_the_files_changes_nothing_for_a_started_thread_across_a_restart()
    {
        await _fixture.StartAsync();
        WriteAgent(HomeRoot, "reader", "Reads", tools: "[Read]", skills: "[notes]");
        WriteSkill(HomeRoot, "notes", "How to keep notes");
        _fixture.Provider.Enqueue(FakeTurn.Returning(Summary, "One."));
        ThreadId thread = await RunAsync("First", "reader");
        string first = await File.ReadAllTextAsync(_fixture.Provider.Requests[0].InstructionsFile!, Token);

        WriteAgent(HomeRoot, "reader", "Changed", tools: "[Read, Edit, Write, Bash]", body: "Something else entirely.");
        Directory.Delete(Path.Combine(HomeRoot, "skills"), recursive: true);
        Directory.Delete(_fixture.Paths.RunDirectory(thread.Value), recursive: true);
        await _fixture.RestartAsync();
        _fixture.Provider.Enqueue(FakeTurn.Returning(Summary, "Two."));
        (await _fixture.Engine.Threads.SendAsync(thread, "Second", Token)).ShouldBe(SendBlock.None);
        await using (ThreadView view = _fixture.Observe(thread))
        {
            await view.WaitForStateAsync(ThreadState.Done);
        }

        TurnRequest second = _fixture.Provider.Requests[^1];
        (await File.ReadAllTextAsync(second.InstructionsFile!, Token)).ShouldBe(first);
        second.GrantedTools.ShouldBe(["Read"]);
        File.Exists(Path.Combine(second.SkillsDirectory!, "notes", "SKILL.md")).ShouldBeTrue();
    }

    [Fact]
    public async Task A_thread_whose_copy_no_longer_parses_fails_its_next_turn_and_never_runs_as_the_assistant()
    {
        // Review 0001, 3a M-1: a copy an earlier build accepted and this build's reader refuses (more returns fields than allowed).
        string fields = string.Concat(Enumerable.Range(0, ReturnsDeclaration.MaxFields + 1).Select(index => $"  f{index}:\n    type: text\n"));
        byte[] refused = System.Text.Encoding.UTF8.GetBytes($"---\nname: reader\ndescription: Reads\ntools: [Read]\nreturns:\n{fields}---\n{Marker}\n");
        ThreadId thread = await RunReaderThenChangeItsCopyAsync(
            $"UPDATE definition_content SET bytes = X'{Convert.ToHexString(refused)}' WHERE hash = (SELECT hash FROM thread_definition WHERE kind = 'agent')");

        await SendAndWaitForFailedAsync(thread);

        _fixture.Provider.Requests.Count.ShouldBe(1);
        _fixture.Column("SELECT json_extract(payload_json, '$.kind') FROM event WHERE kind = 'error'").ShouldBe(["agent_copy_unreadable"]);
    }

    [Fact]
    public async Task A_thread_whose_copy_has_lost_its_agent_file_fails_its_next_turn_and_never_runs_as_the_assistant()
    {
        // Review 0001, 3a nit: the content row the copy names is gone; reading the copy must not throw.
        ThreadId thread = await RunReaderThenChangeItsCopyAsync(
            "DELETE FROM definition_content WHERE hash = (SELECT hash FROM thread_definition WHERE kind = 'agent')");

        await SendAndWaitForFailedAsync(thread);

        _fixture.Provider.Requests.Count.ShouldBe(1);
        _fixture.Column("SELECT json_extract(payload_json, '$.kind') FROM event WHERE kind = 'error'").ShouldBe(["agent_copy_unreadable"]);
    }

    [Fact]
    public async Task A_thread_whose_copy_has_lost_a_skill_file_fails_its_next_turn_infosec_L2()
    {
        // Infosec, review 0001 fixes, L-2: a skill file other than SKILL.md whose content row is gone was dropped silently.
        await _fixture.StartAsync();
        WriteAgent(HomeRoot, "reader", "Reads", tools: "[Read]", skills: "[notes]");
        WriteSkill(HomeRoot, "notes", "How to keep notes");
        _fixture.Provider.Enqueue(FakeTurn.Returning(Summary, "One."));
        ThreadId thread = await RunAsync("First", "reader");
        await _fixture.Engine.StopAsync(Token);
        _fixture.Execute("DELETE FROM definition_content WHERE hash = (SELECT hash FROM thread_definition_file WHERE path = 'scripts/tidy.sh')");
        await _fixture.StartAsync();

        await SendAndWaitForFailedAsync(thread);

        _fixture.Provider.Requests.Count.ShouldBe(1);
        _fixture.Column("SELECT json_extract(payload_json, '$.kind') FROM event WHERE kind = 'error'").ShouldBe(["agent_copy_unreadable"]);
    }

    [Fact]
    public async Task A_thread_with_a_workflow_copy_is_never_loaded_as_the_assistant_infosec_M1()
    {
        // Infosec, review 0001 fixes, M-1: a thread_workflow row makes the thread a workflow thread, whatever else it has.
        await _fixture.StartAsync();
        _fixture.Provider.Enqueue(FakeTurn.Returning(Summary, "One."));
        ThreadId thread = await RunAsync("First", agent: null);
        await _fixture.Engine.StopAsync(Token);
        string hash = new('a', 64);
        _fixture.Execute($"INSERT INTO definition_content (hash, bytes) VALUES ('{hash}', X'6E616D653A204379636C65')");
        _fixture.Execute($"INSERT INTO thread_workflow (thread_id, name, root, hash, cursor) VALUES ('{thread.Value}', 'cycle', 'home', '{hash}', '{{}}')");
        await _fixture.StartAsync();

        await SendAndWaitForFailedAsync(thread);

        // Feature 0013: a workflow thread's own kind, not an agent copy's.
        _fixture.Provider.Requests.Count.ShouldBe(1);
        _fixture.Column("SELECT json_extract(payload_json, '$.kind') FROM event WHERE kind = 'error'").ShouldBe(["workflow_copy_unreadable"]);
    }

    [Fact]
    public async Task A_thread_whose_copy_cannot_be_read_offers_no_retry()
    {
        ThreadId thread = await RunReaderThenChangeItsCopyAsync(
            "DELETE FROM definition_content WHERE hash = (SELECT hash FROM thread_definition WHERE kind = 'agent')");
        await SendAndWaitForFailedAsync(thread);

        SendBlock retried = await Threads.RetryAsync(thread, note: null, Token);

        retried.ShouldBe(SendBlock.ThreadBusy);
    }

    [Fact]
    public async Task A_thread_whose_copy_cannot_be_read_still_names_its_agent_not_the_assistant()
    {
        ThreadId thread = await RunReaderThenChangeItsCopyAsync(
            "DELETE FROM definition_content WHERE hash = (SELECT hash FROM thread_definition WHERE kind = 'agent')");
        await SendAndWaitForFailedAsync(thread);

        _fixture.Column("SELECT json_extract(payload_json, '$.agent') FROM event WHERE kind = 'step_started' ORDER BY seq").ShouldBe(["reader", "reader"]);
    }

    [Fact]
    public async Task An_agent_with_a_problem_is_refused_and_nothing_is_made()
    {
        await _fixture.StartAsync();
        WriteAgent(HomeRoot, "broken", "Broken", tools: "[Read]", skills: "[missing]");

        StartThreadResult result = await Threads.StartAsync(new ScratchpadSource(), "Hello", Scratchpad, "broken", Token);

        result.ShouldBeOfType<AgentRefused>().Reason.ShouldContain("The skill missing is not");
        _fixture.Column("SELECT count(*) FROM thread").ShouldBe(["0"]);
        _fixture.Provider.Requests.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_project_thread_uses_the_projects_agent_over_the_home_one()
    {
        await _fixture.StartAsync();
        string project = await AddProjectAsync();
        WriteAgent(Path.Combine(project, AppIdentity.ProjectFolderName), "developer", "Project's", body: "PROJECT-COPY");
        WriteAgent(HomeRoot, "developer", "Home's", body: "HOME-COPY");
        _fixture.Provider.Enqueue(FakeTurn.Returning(Summary, "Ok."));

        StartThreadResult result = await Threads.StartAsync(new ProjectSource(_projectId), "Go", new Placement(WorkspaceKind.Checkout, null), "developer", Token);
        ThreadId thread = result.ShouldBeOfType<ThreadStarted>().Id;
        await using (ThreadView view = _fixture.Observe(thread))
        {
            await view.WaitForStateAsync(ThreadState.Done);
        }

        (await File.ReadAllTextAsync(_fixture.Provider.Requests.Single().InstructionsFile!, Token)).ShouldStartWith("PROJECT-COPY");
        _fixture.Column("SELECT root FROM thread_definition WHERE kind = 'agent'").ShouldBe(["project"]);
    }

    [Fact]
    public async Task A_thread_runs_the_agent_from_the_folder_it_was_chosen_in()
    {
        // Review 0001, 3a m-2: the home agent was chosen; a project agent of the same name that appears after does not run instead.
        await _fixture.StartAsync();
        string project = await AddProjectAsync();
        WriteAgent(HomeRoot, "developer", "Home's", body: "HOME-COPY");
        WriteAgent(Path.Combine(project, AppIdentity.ProjectFolderName), "developer", "Project's", body: "PROJECT-COPY");
        _fixture.Provider.Enqueue(FakeTurn.Returning(Summary, "Ok."));

        StartThreadResult result = await Threads.StartAsync(new ProjectSource(_projectId), "Go", new Placement(WorkspaceKind.Checkout, null), "developer", AgentOrigin.EveryProject, Token);
        ThreadId thread = result.ShouldBeOfType<ThreadStarted>().Id;
        await using (ThreadView view = _fixture.Observe(thread))
        {
            await view.WaitForStateAsync(ThreadState.Done);
        }

        (await File.ReadAllTextAsync(_fixture.Provider.Requests.Single().InstructionsFile!, Token)).ShouldStartWith("HOME-COPY");
        _fixture.Column("SELECT root FROM thread_definition WHERE kind = 'agent'").ShouldBe(["home"]);
    }

    [Fact]
    public async Task A_project_agent_chosen_and_then_removed_is_refused_not_replaced_by_the_home_one()
    {
        await _fixture.StartAsync();
        await AddProjectAsync();
        WriteAgent(HomeRoot, "developer", "Home's");

        StartThreadResult result = await Threads.StartAsync(new ProjectSource(_projectId), "Go", new Placement(WorkspaceKind.Checkout, null), "developer", AgentOrigin.Project, Token);

        result.ShouldBeOfType<AgentRefused>().Reason.ShouldContain("No agent of this name.");
        _fixture.Column("SELECT count(*) FROM thread").ShouldBe(["0"]);
    }

    [Fact]
    public async Task An_agent_on_a_model_the_provider_does_not_list_cannot_be_chosen_or_started()
    {
        // Feature 0007, section 1.2; infosec review of 3a, L-1.
        await _fixture.StartAsync();
        WriteAgent(HomeRoot, "dreamer", "Dreams", model: "fake-unknown");

        IReadOnlyList<AgentChoice> listed = await Threads.ListAgentsAsync(new ScratchpadSource(), Token);
        StartThreadResult result = await Threads.StartAsync(new ScratchpadSource(), "Hello", Scratchpad, "dreamer", Token);

        listed.Single(choice => choice.Name == "dreamer").Unavailable!.ShouldContain("The model fake-unknown is not one this provider offers.");
        result.ShouldBeOfType<AgentRefused>().Reason.ShouldContain("agents/dreamer.md, line 4");
        _fixture.Provider.Requests.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_tool_left_out_of_the_agents_list_is_denied_not_asked_while_its_tools_still_run()
    {
        // AC-4 with a grant that is not empty: Read is offered, a command is not.
        await _fixture.StartAsync();
        WriteAgent(HomeRoot, "reader", "Reads", tools: "[Read, Grep]");
        PermissionDecision? decision = null;
        _fixture.Provider.Enqueue(new FakeTurn().Session().Host(async (host, cancellationToken) =>
        {
            decision = await host.RequestPermissionAsync(FakeAsk.Command("call-1", "ls").Request, cancellationToken);
        }).Emit(new OutputReturned(Summary)).Emit(new TurnCompleted()));

        await RunAsync("List the files", "reader");

        _fixture.Provider.Requests.Single().GrantedTools.ShouldBe(["Read", "Grep"]);
        decision.ShouldNotBeNull().ShouldNotBeOfType<PermissionAllowed>();
        _fixture.Column("SELECT count(*) FROM event WHERE kind = 'request'").ShouldBe(["0"]);
        _fixture.Column("SELECT payload_json FROM event WHERE kind = 'decision'").Single().ShouldContain(PermissionRules.NotGranted);
    }

    [Fact]
    public async Task Deleting_one_of_two_threads_that_share_a_skill_keeps_the_shared_content()
    {
        // AC-9: content another thread still uses stays; the deleted thread's own goes.
        await _fixture.StartAsync();
        WriteSkill(HomeRoot, "notes", "How to keep notes");
        WriteAgent(HomeRoot, "reader", "Reads", tools: "[Read]", skills: "[notes]", body: "FIRST-COPY");
        _fixture.Provider.Enqueue(FakeTurn.Returning(Summary, "One."));
        ThreadId first = await RunAsync("Hello", "reader");
        WriteAgent(HomeRoot, "reader", "Reads", tools: "[Read]", skills: "[notes]", body: "SECOND-COPY");
        _fixture.Provider.Enqueue(FakeTurn.Returning(Summary, "Two."));
        ThreadId second = await RunAsync("Hello", "reader");
        string firstAgent = AgentHashOf(first);
        string secondAgent = AgentHashOf(second);
        List<string> skillFiles = _fixture.Column($"SELECT hash FROM thread_definition_file WHERE thread_id = '{second.Value}'");

        await Threads.DeleteAsync(first, Token);

        List<string> kept = _fixture.Column("SELECT hash FROM definition_content");
        kept.ShouldNotContain(firstAgent);
        kept.ShouldContain(secondAgent);
        skillFiles.ShouldNotBeEmpty();
        skillFiles.ShouldAllBe(hash => kept.Contains(hash));
        Directory.Exists(_fixture.Paths.RunDirectory(first.Value)).ShouldBeFalse();
        Directory.Exists(_fixture.Paths.RunDirectory(second.Value)).ShouldBeTrue();
    }

    private string AgentHashOf(ThreadId thread) =>
        _fixture.Column($"SELECT hash FROM thread_definition WHERE kind = 'agent' AND thread_id = '{thread.Value}'").Single();

    [Fact]
    public async Task Deleting_the_thread_deletes_its_copy_and_run_folder()
    {
        await _fixture.StartAsync();
        WriteAgent(HomeRoot, "reader", "Reads", tools: "[Read]", skills: "[notes]");
        WriteSkill(HomeRoot, "notes", "How to keep notes");
        _fixture.Provider.Enqueue(FakeTurn.Returning(Summary, "Ok."));
        ThreadId thread = await RunAsync("Hello", "reader");
        Directory.Exists(_fixture.Paths.RunDirectory(thread.Value)).ShouldBeTrue();

        await Threads.DeleteAsync(thread, Token);

        Directory.Exists(_fixture.Paths.RunDirectory(thread.Value)).ShouldBeFalse();
        _fixture.Column("SELECT count(*) FROM thread_definition").ShouldBe(["0"]);
        _fixture.Column("SELECT count(*) FROM definition_content").ShouldBe(["0"]);
    }

    [Fact]
    public async Task The_agents_content_is_in_no_log()
    {
        await _fixture.StartAsync();
        WriteAgent(HomeRoot, "reader", "Reads", tools: "[Read]");
        _fixture.Provider.Enqueue(FakeTurn.Returning(Summary, "Ok."));
        await RunAsync("Hello", "reader");
        await _fixture.Engine.StopAsync(Token);

        foreach (string file in Directory.EnumerateFiles(_fixture.LogDirectory))
        {
            (await File.ReadAllTextAsync(file, Token)).ShouldNotContain(Marker);
        }
    }

    private string _projectId = string.Empty;

    private async Task<string> AddProjectAsync()
    {
        string folder = Path.Combine(_fixture.Root, "projects", "plain");
        Directory.CreateDirectory(folder);
        _projectId = ((ProjectAdded)await _fixture.Engine.Workspace.AddProjectAsync(folder, Token)).ProjectId;
        return folder;
    }

    private async Task<ThreadId> RunAsync(string text, string? agent)
    {
        StartThreadResult result = await Threads.StartAsync(new ScratchpadSource(), text, Scratchpad, agent, Token);
        ThreadId thread = result.ShouldBeOfType<ThreadStarted>().Id;
        await using ThreadView view = _fixture.Observe(thread);
        await view.WaitForStateAsync(ThreadState.Done);
        return thread;
    }

    /// <summary>A reader thread that ran once; then, with the engine stopped, <paramref name="change"/> made to its stored copy, and a new launch.</summary>
    private async Task<ThreadId> RunReaderThenChangeItsCopyAsync(string change)
    {
        await _fixture.StartAsync();
        WriteAgent(HomeRoot, "reader", "Reads", tools: "[Read]");
        _fixture.Provider.Enqueue(FakeTurn.Returning(Summary, "One."));
        ThreadId thread = await RunAsync("First", "reader");
        await _fixture.Engine.StopAsync(Token);
        _fixture.Execute(change);
        await _fixture.StartAsync();
        return thread;
    }

    /// <summary>Sends a second message. A provider turn is queued, so a turn that wrongly runs ends Done rather than hanging.</summary>
    private async Task SendAndWaitForFailedAsync(ThreadId thread)
    {
        _fixture.Provider.Enqueue(FakeTurn.Returning(Summary, "Two."));
        await using ThreadView view = _fixture.Observe(thread);
        (await Threads.SendAsync(thread, "Second", Token)).ShouldBe(SendBlock.None);
        await view.WaitForTurnAsync(userMessages: 2, ThreadState.Failed);
    }

    private (string Agent, string Model, bool HasHash) StepStarted()
    {
        using JsonDocument payload = JsonDocument.Parse(_fixture.Column("SELECT payload_json FROM event WHERE kind = 'step_started'").Single());
        JsonElement root = payload.RootElement;
        return (root.GetProperty("agent").GetString()!, root.GetProperty("model").GetString()!, root.TryGetProperty("agent_hash", out _));
    }

    private static void WriteAgent(string root, string name, string description, string? tools = null, string? model = null, string? skills = null, string? body = null)
    {
        string front = $"---\nname: {name}\ndescription: {description}\n"
            + (tools is null ? string.Empty : $"tools: {tools}\n")
            + (model is null ? string.Empty : $"model: {model}\n")
            + (skills is null ? string.Empty : $"skills: {skills}\n")
            + "---\n";
        Write(Path.Combine(root, "agents", name + ".md"), front + (body ?? Marker + " Follow these instructions.") + "\n");
    }

    private static void WriteSkill(string root, string name, string description)
    {
        Write(Path.Combine(root, "skills", name, "SKILL.md"), $"---\nname: {name}\ndescription: {description}\n---\nThe skill.\n");
        Write(Path.Combine(root, "skills", name, "scripts", "tidy.sh"), "echo tidy\n");
    }

    private static void Write(string path, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }
}
