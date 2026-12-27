using Saffron.Contracts.Hosting;
using Saffron.Contracts.Threads;
using Saffron.Contracts.Workspace;
using Saffron.Core.Definitions;
using Saffron.Core.Permissions;
using Saffron.Core.Providers;
using Saffron.Core.Threads;
using Saffron.Engine.Testing;
using Saffron.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Engine.Tests;

/// <summary>
/// Feature 0038, AC-5 to AC-12 (ADR 0082): the check of Saffron's own files as a thread runs it: who has it, what it answers beside
/// the screens, that nothing outside the working folder leaves it, and its limits.
/// </summary>
public sealed class FileCheckTests : IAsyncDisposable
{
    private const string Mark = "canary-51c9";
    private const string Good = "---\nname: helper\ndescription: Helps.\ntools: [Read]\nmodel: fake-large\n---\nHelp.\n";
    private const string Workflow = "name: Release\nsteps:\n  - agent: helper\n";

    private readonly ShiftableTimeProvider _time = new();
    private readonly EngineFixture _fixture;
    private readonly List<CommandReply> _replies = [];
    private string _projectId = string.Empty;
    private string _project = string.Empty;

    public FileCheckTests()
    {
        _fixture = new EngineFixture(_time);
        _fixture.HomeDirectory = Path.Combine(_fixture.Root, "home");
        _fixture.SaffronRoot = Path.Combine(_fixture.Root, "defaults");
        Directory.CreateDirectory(HomeRoot);
        WriteSkill(_fixture.SaffronRoot, "saffron-files");
        WriteSkill(_fixture.SaffronRoot, "saffron-workflows");
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private IThreadService Threads => _fixture.Engine.Threads;

    private string HomeRoot => Path.Combine(_fixture.HomeDirectory, AppIdentity.GlobalFolderName);

    private string Own => Path.Combine(_project, AppIdentity.ProjectFolderName);

    public ValueTask DisposeAsync() => _fixture.DisposeAsync();

    [Fact]
    public async Task The_row_says_what_was_found_with_no_question_and_says_it_after_a_restart()
    {
        await StartAsync();
        Write(Own, "agents/helper.md", Good);
        Write(Own, "workflows/release.yml", "name: Release\nsteps:\n  - agent: nobody\n");

        ThreadId thread = await RunAsync(new FakeTurn().Session().Check("c1", ".saffron/agents/helper.md", _replies).Check("c2", ".saffron/workflows/release.yml", _replies)
            .Check("c3", "/etc/passwd", _replies).Emit(new TurnCompleted()));

        _replies.Select(reply => (reply.IsError, reply.Allowed)).ShouldBe([(false, true), (false, true), (true, true)]);
        _replies[0].Text.ShouldBe(".saffron/agents/helper.md loads.");
        _replies[1].Text.ShouldContain("line 3: The agent nobody cannot be used");
        (string, string, ToolKind, ToolCallStatus, FileCheckResult, ToolCallDecision)[] rows =
        [
            ("Check", ".saffron/agents/helper.md", ToolKind.File, ToolCallStatus.Succeeded, FileCheckResult.Loads, ToolCallDecision.None),
            ("Check", ".saffron/workflows/release.yml", ToolKind.File, ToolCallStatus.Succeeded, FileCheckResult.DoesNotLoad, ToolCallDecision.None),
            ("Check", "/etc/passwd", ToolKind.File, ToolCallStatus.Failed, FileCheckResult.None, ToolCallDecision.None),
        ];
        (await RowsAsync(thread)).ShouldBe(rows);
        _fixture.Column("SELECT count(*) FROM event WHERE kind = 'request'").ShouldBe(["0"]);

        await _fixture.RestartAsync();

        (await RowsAsync(thread)).ShouldBe(rows);
    }

    /// <summary>AC-6: the built-in assistant, and an agent given one of the two skills; no other.</summary>
    [Fact]
    public async Task Only_the_assistant_and_an_agent_given_one_of_the_two_skills_has_the_tool()
    {
        await StartAsync();
        Write(HomeRoot, "agents/author.md", "---\nname: author\ndescription: Writes.\ntools: [Read]\nskills: [saffron-workflows]\n---\nWrite.\n");
        Write(HomeRoot, "agents/plain.md", "---\nname: plain\ndescription: Reads.\ntools: [Read]\n---\nRead.\n");

        await RunAsync(FakeTurn.Reply("Hi."));
        await RunAsync(FakeTurn.Returning("""{"summary":"Done"}"""), "author");
        await RunAsync(FakeTurn.Returning("""{"summary":"Done"}"""), "plain");

        _fixture.Provider.Requests.Select(request => string.Join(',', request.GrantedTools)).ShouldBe(["Read,Grep,Glob,Edit,Write,Bash,Check", "Read,Check", "Read"]);
    }

    [Fact]
    public async Task A_call_in_a_turn_without_the_tool_is_refused_as_any_tool_not_granted_and_nothing_is_checked()
    {
        await StartAsync();
        Write(HomeRoot, "agents/plain.md", "---\nname: plain\ndescription: Reads.\ntools: [Read]\n---\nRead.\n");
        Write(Own, "agents/helper.md", Good);

        // The adapter's verdict is not what decides: Core's own list is.
        await RunAsync(new FakeTurn().Session().Check("c1", ".saffron/agents/helper.md", _replies).Emit(new OutputReturned("""{"summary":"Done"}""")).Emit(new TurnCompleted()), "plain");

        _replies.ShouldBe([new CommandReply(PermissionMessages.NotGranted, IsError: true, Allowed: false)]);
        await _fixture.Engine.StopAsync(Token);
        LogText().ShouldNotContain("DoesNotLoad");
        LogText().ShouldNotContain("\"Code\":\"Loads\"");
    }

    /// <summary>AC-5: over one set of files, the check and the app's own screens say the same.</summary>
    [Fact]
    public async Task The_answers_are_the_screens_own()
    {
        await StartAsync();
        Dictionary<string, string> agents = new(StringComparer.Ordinal)
        {
            ["good"] = "---\nname: good\ndescription: d\ntools: [Read]\n---\nBody\n",
            ["tool"] = "---\nname: tool\ndescription: d\ntools: [Fetch]\n---\nBody\n",
            ["model"] = "---\nname: model\ndescription: d\nmodel: huge\n---\nBody\n",
            ["other"] = "---\nname: another\ndescription: d\n---\nBody\n",
            ["skill"] = "---\nname: skill\ndescription: d\ntools: [Read]\nskills: [gone]\n---\nBody\n",
            ["broken"] = "---\nname: broken\ndescription: d\ntools: [Read]\nskills: [bad]\n---\nBody\n",
            ["blind"] = "---\nname: blind\ndescription: d\ntools: [Write]\n---\nBody\n",
            ["empty"] = string.Empty,
            ["big"] = new string('x', DefinitionStore.MaxAgentBytes + 1),
            ["bytes"] = "written below",
        };
        Dictionary<string, string> skills = new(StringComparer.Ordinal)
        {
            ["fine"] = "---\nname: fine\ndescription: d\n---\nBody\n",
            ["bad"] = "---\nname: bad\nwhat: d\n---\nBody\n",
            ["none"] = "Body\n",
            ["many"] = "---\nname: many\ndescription: d\n---\nBody\n",
            ["deep"] = "---\nname: deep\ndescription: d\n---\nBody\n",
        };
        Dictionary<string, string> workflows = new(StringComparer.Ordinal)
        {
            ["ok"] = "name: Ok\nsteps:\n  - agent: good\n",
            ["agentless"] = "name: A\nsteps:\n  - agent: nobody\n",
            ["through"] = "name: T\nsteps:\n  - agent: good\n  - agent: broken\n",
            ["key"] = "name: K\nstep: x\n",
            ["command"] = "name: C\nsteps:\n  - id: test\n    run: project.commands.check\n",
        };
        Write(Own, "commands.yml", "check: [\n");
        foreach ((string name, string text) in agents)
        {
            Write(Own, $"agents/{name}.md", text);
        }

        foreach ((string name, string text) in skills)
        {
            Write(Own, $"skills/{name}/SKILL.md", text);
        }

        foreach ((string name, string text) in workflows)
        {
            Write(Own, $"workflows/{name}.yml", text);
        }

        File.WriteAllBytes(Path.Combine(Own, "agents", "bytes.md"), [0xFF, 0xFE]);
        foreach (int index in Enumerable.Range(0, DefinitionStore.MaxSkillFiles))
        {
            Write(Own, $"skills/many/{index}.md", "x");
        }

        Write(Own, "skills/deep/" + string.Concat(Enumerable.Repeat("a/", DefinitionStore.MaxSkillDepth + 1)) + "x.md", "x");
        foreach (string skill in (string[])["many", "deep"])
        {
            // The screen opens such a skill's page, and says why on the agent that lists it.
            agents["lists-" + skill] = $"---\nname: lists-{skill}\ndescription: d\ntools: [Read]\nskills: [{skill}]\n---\nBody\n";
            Write(Own, $"agents/lists-{skill}.md", agents["lists-" + skill]);
            skills.Remove(skill);
        }

        ProjectSource place = new(_projectId);
        Dictionary<string, string?> shown = new(StringComparer.Ordinal);
        foreach (DefinitionRow row in (await Threads.ListDefinitionsAsync(place, Token)).Agents.Where(row => row.Ref.Origin == AgentOrigin.Project))
        {
            shown[$".saffron/agents/{row.Ref.Name}.md"] = row.Problem;
        }

        foreach (string name in skills.Keys)
        {
            shown[$".saffron/skills/{name}/SKILL.md"] = (await Threads.ReadDefinitionAsync(place, new DefinitionRef(DefinitionKind.Skill, name, AgentOrigin.Project), Token))!.Problem;
        }

        foreach (AgentChoice choice in (await Threads.ListAgentsAsync(place, Token)).Where(choice => choice.Origin == AgentOrigin.Project && choice.Kind == AgentChoiceKind.Workflow))
        {
            shown[$".saffron/workflows/{choice.Name}.yml"] = choice.Unavailable;
        }

        shown.Count.ShouldBe(agents.Count + skills.Count + workflows.Count);
        FakeTurn turn = new FakeTurn().Session();
        foreach (string path in shown.Keys)
        {
            turn.Check(path, path, _replies);
        }

        turn.Check("commands", ".saffron/commands.yml", _replies);
        await RunAsync(turn.Emit(new TurnCompleted()));

        foreach (((string path, string? problem), CommandReply reply) in shown.Zip(_replies))
        {
            if (problem is null)
            {
                reply.Text.ShouldStartWith(path + " loads.");
            }
            else
            {
                reply.Text.ShouldStartWith(path + " does not load.");
                reply.Text.ShouldContain(problem, customMessage: path);
            }
        }

        // A commands file has no row of its own: the workflow that runs one of its commands says its problem.
        string own = _replies[^1].Text.Split("```\n")[1].Split('\n')[0].Replace(".saffron/commands.yml, ", string.Empty, StringComparison.Ordinal);
        shown[".saffron/workflows/command.yml"]!.ShouldEndWith("can't be used: " + own);
    }

    /// <summary>
    /// AC-5: what a start refuses whatever the task is said beside "loads", from the start's own code: the start's answer is compared. The
    /// skill two agents share is not named, as one of the two is an agent from outside the project (AC-8).
    /// </summary>
    [Theory]
    [InlineData("name: W\nsteps:\n  - id: test\n    run: make test\n", "It has no agent step, so there is nothing to start with.", null, 1)]
    [InlineData("name: W\nsteps:\n  - id: ok\n    gate: {}\n  - agent: helper\n", "It begins with a sign-off. Put an agent step first.", null, 2)]
    [InlineData("name: W\ninputs:\n  mode: { default: fast }\nsteps:\n  - if: inputs.mode == \"slow\"\n    steps:\n      - agent: helper\n", "None of its steps would run, whatever the task.", null, 1)]
    [InlineData("name: W\nsteps:\n  - agent: mine\n  - agent: theirs\n", "Its agents carry two different skills named notes.", "Its agents carry two different skills of one name.", 2)]
    public async Task A_workflow_no_task_could_start_loads_and_is_said_not_to_start(string workflow, string refused, string? told, int steps)
    {
        await StartAsync();
        Write(Own, "agents/helper.md", Good);
        Write(Own, "agents/mine.md", "---\nname: mine\ndescription: d\ntools: [Read]\nskills: [notes]\n---\nBody\n");
        WriteSkill(Own, "notes");
        Write(HomeRoot, "agents/theirs.md", "---\nname: theirs\ndescription: d\ntools: [Read]\nskills: [notes]\n---\nBody\n");
        Write(HomeRoot, "skills/notes/SKILL.md", "---\nname: notes\ndescription: Others.\n---\nOther.\n");
        Write(Own, "workflows/w.yml", workflow);

        ThreadId thread = await RunAsync(new FakeTurn().Session().Check("c1", ".saffron/workflows/w.yml", _replies).Emit(new TurnCompleted()));

        _replies.ShouldHaveSingleItem().ShouldBe(new CommandReply(".saffron/workflows/w.yml loads, but Saffron would not start it: " + (told ?? refused), IsError: false, Allowed: true));
        (await Threads.StartAsync(new ProjectSource(_projectId), "Hello", new Placement(WorkspaceKind.Checkout, null), "workflow:w", Token)).ShouldBeOfType<AgentRefused>().Reason.ShouldBe(refused);

        // DQ-284: the menu says it before the press, by the same rule. The start above keeps its own check.
        AgentChoice row = (await Threads.ListAgentsAsync(new ProjectSource(_projectId), Token)).Single(choice => choice.Key == "workflow:w");
        (row.CanChoose, row.Unavailable, row.StepCount).ShouldBe((false, refused, steps));
        await using ThreadView view = _fixture.Observe(thread);
        await view.WaitForAsync(shown => shown.ToolCalls.Count == 1);
        view.ToolCalls.Single().FileCheck.ShouldBe(FileCheckResult.Loads);
    }

    /// <summary>What depends on the task is not judged, and the answer says so: here only a task that says "slow" has a step to run.</summary>
    [Theory]
    [InlineData("")]
    [InlineData("    else:\n      - id: ok\n        gate: {}\n")]
    public async Task What_depends_on_the_task_is_neither_refused_nor_promised(string otherwise)
    {
        await StartAsync();
        Write(Own, "agents/helper.md", Good);
        Write(Own, "workflows/w.yml", $"name: W\ninputs:\n  request: {{ from: task }}\nsteps:\n  - if: inputs.request == \"slow\"\n    steps:\n      - agent: helper\n{otherwise}");

        await RunAsync(new FakeTurn().Session().Check("c1", ".saffron/workflows/w.yml", _replies).Emit(new TurnCompleted()));

        _replies.ShouldHaveSingleItem().Text.ShouldBe(".saffron/workflows/w.yml loads. Whether it can start may still depend on the task.");

        // DQ-284: the menu offers it, as a task can start it.
        (await Threads.ListAgentsAsync(new ProjectSource(_projectId), Token)).Single(choice => choice.Key == "workflow:w").CanChoose.ShouldBeTrue();
    }

    /// <summary>The commands Saffron keeps for the project count, as they do on the screen and at a start.</summary>
    [Fact]
    public async Task A_workflow_that_needs_a_command_only_Saffron_keeps_loads()
    {
        await StartAsync();
        Write(Own, "agents/helper.md", Good);
        Write(Own, "workflows/w.yml", "name: W\nsteps:\n  - agent: helper\n  - id: lint\n    run: project.commands.lint\n");
        await _fixture.Store.WriteAsync(new Core.Storage.WriteCommand([new Core.Storage.SetUserProjectCommand(_projectId, "lint", "make lint")], Flush: true), Token);

        await RunAsync(new FakeTurn().Session().Check("c1", ".saffron/workflows/w.yml", _replies).Emit(new TurnCompleted()));

        _replies.ShouldHaveSingleItem().Text.ShouldStartWith(".saffron/workflows/w.yml loads.");
    }

    /// <summary>AC-8: neither the reply, the event log, the row nor the log holds a word of a file outside the working folder.</summary>
    [Fact]
    public async Task Nothing_of_a_file_outside_the_working_folder_reaches_the_reply_the_events_the_row_or_the_log()
    {
        await StartAsync();
        Write(HomeRoot, "agents/helper.md", $"---\nname: helper\ndescription: {Mark}\ntools: [{Mark}]\n---\n{Mark}\n");
        Write(HomeRoot, "skills/notes/SKILL.md", $"---\nname: notes\n{Mark}: {Mark}\n---\n{Mark}\n");
        Write(_fixture.SaffronRoot!, "agents/shipped.md", $"---\nname: shipped\ndescription: {Mark}\nmodel: {Mark}\n---\n{Mark}\n");
        Write(Own, "agents/mine.md", "---\nname: mine\ndescription: Mine.\ntools: [Read]\nskills: [notes]\n---\nMine.\n");
        Write(Own, "workflows/release.yml", Workflow);
        Write(Own, "workflows/shipped.yml", "name: S\nsteps:\n  - agent: shipped\n");
        Write(Own, "workflows/mine.yml", "name: M\nsteps:\n  - agent: mine\n");
        File.CreateSymbolicLink(Path.Combine(Own, "agents", "linked.md"), Path.Combine(HomeRoot, "agents", "helper.md"));

        ThreadId thread = await RunAsync(new FakeTurn().Session()
            .Check("c1", ".saffron/workflows/release.yml", _replies).Check("c2", ".saffron/workflows/shipped.yml", _replies).Check("c3", ".saffron/workflows/mine.yml", _replies)
            .Check("c4", ".saffron/agents/mine.md", _replies).Check("c5", ".saffron/agents/linked.md", _replies).Check("c6", Path.Combine(HomeRoot, "agents", "helper.md"), _replies)
            .Emit(new TurnCompleted()));

        _replies.Count.ShouldBe(6);
        _replies.ShouldAllBe(reply => !reply.Text.Contains(Mark, StringComparison.Ordinal));
        _replies.Take(4).ShouldAllBe(reply => reply.Text.Contains("outside this project, does not load; the user can see why on the Agents and skills screen.", StringComparison.Ordinal));
        await using (ThreadView view = _fixture.Observe(thread))
        {
            await view.WaitForStateAsync(ThreadState.Done);
            view.ToolCalls.ShouldAllBe(row => !(row.Tail ?? string.Empty).Contains(Mark, StringComparison.Ordinal));
        }

        await _fixture.Engine.StopAsync(Token);
        EngineFixture.FilesContaining(_fixture.Paths.DataDirectory, Mark).ShouldBeEmpty();
        EngineFixture.FilesContaining(_fixture.LogDirectory, Mark).ShouldBeEmpty();
    }

    /// <summary>AC-12: the kind of file, how it ended and the time; no path, name or problem.</summary>
    [Fact]
    public async Task The_log_says_the_kind_the_code_and_the_time_only()
    {
        await StartAsync();
        Write(Own, "agents/secretive.md", "---\nname: secretive\ndescription: d\ntools: [Unheard]\n---\nBody\n");

        await RunAsync(new FakeTurn().Session().Check("c1", ".saffron/agents/secretive.md", _replies).Emit(new TurnCompleted()));

        await _fixture.Engine.StopAsync(Token);
        string log = LogText();
        log.ShouldMatch("\"Kind\":\"Agent\",\"Code\":\"DoesNotLoad\",\"Milliseconds\":[0-9]+,");
        log.ShouldNotContain("secretive");
        log.ShouldNotContain("Unheard");
    }

    /// <summary>AC-9: the project's folder, what Saffron keeps of definitions, and whether its commands are accepted.</summary>
    [Fact]
    public async Task A_check_changes_no_file_no_kept_definition_and_accepts_nothing()
    {
        await StartAsync();
        Write(Own, "agents/helper.md", Good);
        List<string> before = [];
        FakeTurn turn = new FakeTurn().Session().Host((_, _) =>
        {
            Write(Own, "commands.yml", "check: npm test\n");
            return Task.FromResult(before = State());
        });
        foreach (string path in (string[])[".saffron/agents/helper.md", ".saffron/commands.yml", ".saffron/agents/none.md"])
        {
            turn.Check(path, path, _replies);
        }

        List<string> after = [];
        await RunAsync(turn.Host((_, _) => Task.FromResult(after = State())).Emit(new TurnCompleted()));

        _replies.Count(reply => !reply.IsError).ShouldBe(2);
        after.ShouldBe(before);
        after.ShouldNotBeEmpty();
    }

    /// <summary>A worktree's own files are the ones checked, not the project folder's.</summary>
    [Fact]
    public async Task In_a_worktree_the_worktrees_own_file_is_checked()
    {
        await StartAsync(repository: true);
        Write(Own, "agents/helper.md", Good);

        await RunAsync(
            new FakeTurn().Session()
                .Host((_, _) =>
                {
                    Write(Path.Combine(_fixture.Provider.Requests[^1].WorkingDirectory, ".saffron"), "agents/helper.md", "---\nname: helper\n---\nHelp.\n");
                    return Task.CompletedTask;
                })
                .Check("c1", ".saffron/agents/helper.md", _replies).Emit(new TurnCompleted()),
            placement: new Placement(WorkspaceKind.Worktree, "main"));

        _fixture.Provider.Requests[^1].WorkingDirectory.ShouldNotBe(_project);
        _replies.ShouldHaveSingleItem().Text.ShouldStartWith(".saffron/agents/helper.md does not load.");
    }

    [Fact]
    public async Task In_the_Scratchpad_the_answer_says_the_file_is_not_used_there()
    {
        await StartAsync();

        await RunAsync(
            new FakeTurn().Session()
                .Host((_, _) =>
                {
                    Write(Path.Combine(_fixture.Provider.Requests[^1].WorkingDirectory, ".saffron"), "commands.yml", "check: npm test\n");
                    return Task.CompletedTask;
                })
                .Check("c1", ".saffron/commands.yml", _replies).Emit(new TurnCompleted()),
            placement: new Placement(WorkspaceKind.Scratchpad, null));

        _replies.ShouldHaveSingleItem().Text.ShouldContain("Saffron does not use a .saffron folder in the Scratchpad");
    }

    /// <summary>AC-11: a second check while one runs is told so; past 10 seconds the first is; and one stuck past its limit still holds the thread's turn at checking.</summary>
    [Fact]
    public async Task One_check_at_a_time_and_at_most_ten_seconds()
    {
        await StartAsync();
        Write(Own, "agents/helper.md", Good);
        TurnGate held = new();
        _fixture.Provider.ModelsGate = held;
        List<CommandReply> replies = [];
        ThreadId thread = await RunAsync(new FakeTurn().Session()
            .Host(async (host, cancellationToken) =>
            {
                Task<CommandReply> first = Ask(host, "c1", cancellationToken);
                await held.Reached;
                replies.Add(await Ask(host, "c2", cancellationToken));
                await _time.ArmedAsync(static wait => wait == TimeSpan.FromSeconds(10), cancellationToken).WaitAsync(TimeSpan.FromSeconds(20), cancellationToken);
                _time.Advance(TimeSpan.FromSeconds(10));
                replies.Add(await first);
                replies.Add(await Ask(host, "c3", cancellationToken));
            })
            .Emit(new TurnCompleted()));
        held.Release();

        replies.Select(reply => (reply.Text, reply.IsError)).ShouldBe(
        [
            ("Nothing was checked: another check in this thread is still running. Check one file at a time.", true),
            ("Saffron could not check this file: it took more than 10 seconds.", true),
            ("Nothing was checked: another check in this thread is still running. Check one file at a time.", true),
        ]);
        thread.Value.ShouldNotBeEmpty();
    }

    [Fact]
    public async Task Stop_ends_a_check_that_is_running()
    {
        await StartAsync();
        Write(Own, "agents/helper.md", Good);
        TurnGate held = new();
        _fixture.Provider.ModelsGate = held;
        _fixture.Provider.Enqueue(new FakeTurn().Session().Check("c1", ".saffron/agents/helper.md", _replies).Emit(new TurnCompleted()));
        ThreadId thread = (await Threads.StartAsync(new ProjectSource(_projectId), "Hello", new Placement(WorkspaceKind.Checkout, null), agent: null, Token)).ShouldBeOfType<ThreadStarted>().Id;
        await using ThreadView view = _fixture.Observe(thread);
        await held.Reached;

        try
        {
            await Threads.PauseAsync(thread, Token).WaitAsync(TimeSpan.FromSeconds(20), Token);
            await view.WaitForStateAsync(ThreadState.Stopped);
        }
        finally
        {
            // A check that Stop does not end is let go, so the test fails and does not hang.
            held.Release();
        }

        _replies.ShouldBeEmpty();
        view.ToolCalls.ShouldHaveSingleItem().Status.ShouldBe(ToolCallStatus.Interrupted);
    }

    private static Task<CommandReply> Ask(ITurnHost host, string callId, CancellationToken cancellationToken) => host.CheckFileAsync(
        new PermissionRequest(callId, "Check", ToolEffect.Reads, ".saffron/agents/helper.md", "{}", ToolVerdict.Allowed, null, null, PermissionFlags.None), ".saffron/agents/helper.md", cancellationToken).AsTask();

    private List<string> State() =>
    [
        .. Directory.EnumerateFiles(_project, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal).Select(file => $"{file} {File.GetLastWriteTimeUtc(file):O} {File.ReadAllText(file)}"),
        .. ((string[])["thread_definition", "thread_definition_file", "definition_content", "project_command", "project_commands_state"]).SelectMany(Rows),
    ];

    /// <summary>Every row of a table, every column of it as SQL writes the value.</summary>
    private IEnumerable<string> Rows(string table)
    {
        string columns = string.Join(" || '|' || ", _fixture.Column($"SELECT 'quote(' || name || ')' FROM pragma_table_info('{table}')"));
        return _fixture.Column($"SELECT '{table} ' || {columns} FROM {table} ORDER BY 1");
    }

    private string LogText() => string.Concat(Directory.EnumerateFiles(_fixture.LogDirectory).Select(File.ReadAllText));

    private async Task<(string, string, ToolKind, ToolCallStatus, FileCheckResult, ToolCallDecision)[]> RowsAsync(ThreadId thread)
    {
        await using ThreadView view = _fixture.Observe(thread);
        await view.WaitForAsync(shown => shown.ToolCalls.Count == 3);
        return [.. view.ToolCalls.Select(row => (row.Tool, row.Target, row.Kind, row.Status, row.FileCheck, row.Decision))];
    }

    private async Task StartAsync(bool repository = false)
    {
        await _fixture.StartAsync();
        _project = Path.Combine(_fixture.Root, "projects", "plain");
        Directory.CreateDirectory(_project);
        if (repository)
        {
            string common = Path.Combine(_project, ".git");
            _fixture.Git.AddRepository(_project, new Core.Git.RepositoryFacts(_project, common, common, string.Empty, "main", null), [new BaseBranch("main", false)]);
        }

        _projectId = ((ProjectAdded)await _fixture.Engine.Workspace.AddProjectAsync(_project, Token)).ProjectId;
    }

    private async Task<ThreadId> RunAsync(FakeTurn turn, string? agent = null, Placement? placement = null)
    {
        _fixture.Provider.Enqueue(turn);
        placement ??= new Placement(WorkspaceKind.Checkout, null);
        ThreadSource source = placement.Kind == WorkspaceKind.Scratchpad ? new ScratchpadSource() : new ProjectSource(_projectId);
        ThreadId thread = (await Threads.StartAsync(source, "Hello", placement, agent, Token)).ShouldBeOfType<ThreadStarted>().Id;
        await using ThreadView view = _fixture.Observe(thread);
        await view.WaitForStateAsync(ThreadState.Done);
        return thread;
    }

    private static void Write(string root, string path, string text) => WorkflowFiles.Write(Path.Combine(root, path), text);

    private static void WriteSkill(string root, string name) => Write(root, $"skills/{name}/SKILL.md", $"---\nname: {name}\ndescription: About {name}.\n---\nBody.\n");
}
