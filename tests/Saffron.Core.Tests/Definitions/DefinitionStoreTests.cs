using System.Text;
using Saffron.Core.Definitions;
using Saffron.Core.Diagnostics;
using Saffron.Yaml;
using Shouldly;
using Xunit;

namespace Saffron.Core.Tests.Definitions;

/// <summary>Feature 0007, section 2: two roots, the project's first; problems listed; limits and symlinks (AC-1, AC-7, AC-8).</summary>
public sealed class DefinitionStoreTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("saffron-definitions-").FullName;
    private readonly DefinitionStore _store = new(new YamlDotNetReader());
    private readonly DefinitionRoot _project;
    private readonly DefinitionRoot _home;

    public DefinitionStoreTests()
    {
        _project = new DefinitionRoot(DefinitionRootKind.Project, Path.Combine(_folder, "project", ".saffron"));
        _home = new DefinitionRoot(DefinitionRootKind.Home, Path.Combine(_folder, "home", ".saffron"));
    }

    private IReadOnlyList<DefinitionRoot> Both => [_project, _home];

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Fact]
    public async Task Agents_from_both_roots_are_listed_and_the_project_wins_a_name()
    {
        WriteAgent(_project, "developer", "From the project");
        WriteAgent(_home, "developer", "From home");
        WriteAgent(_home, "writer", "Writes");

        IReadOnlyList<AgentListing> agents = await _store.ListAgentsAsync(Both, TestContext.Current.CancellationToken);

        agents.ShouldBe(
        [
            new AgentListing("developer", DefinitionRootKind.Project, "From the project", AgentListingState.Ready, null),
            new AgentListing("developer", DefinitionRootKind.Home, null, AgentListingState.Hidden, null),
            new AgentListing("writer", DefinitionRootKind.Home, "Writes", AgentListingState.Ready, null),
        ]);
        (await _store.LoadAgentAsync(Both, "developer", TestContext.Current.CancellationToken)).Agent!.Agent.Description.ShouldBe("From the project");
    }

    [Fact]
    public async Task A_scratchpad_sees_only_the_home_root()
    {
        WriteAgent(_project, "developer", "d");
        WriteAgent(_home, "writer", "w");

        IReadOnlyList<AgentListing> agents = await _store.ListAgentsAsync([_home], TestContext.Current.CancellationToken);

        agents.Select(agent => agent.Name).ShouldBe(["writer"]);
    }

    [Fact]
    public async Task A_bad_file_is_listed_with_its_problem_and_the_others_load()
    {
        WriteAgent(_project, "good", "fine");
        Write(_project, "agents/bad.md", "---\nname: bad\ndescription: d\ntools: [Fetch]\n---\nBody");

        IReadOnlyList<AgentListing> agents = await _store.ListAgentsAsync(Both, TestContext.Current.CancellationToken);

        AgentListing bad = agents.Single(agent => agent.Name == "bad");
        bad.State.ShouldBe(AgentListingState.Problem);
        bad.Problem.ShouldBe(new DefinitionProblem(".saffron/agents/bad.md", 4, bad.Problem!.Reason));
        bad.Problem.Reason.ShouldContain("Fetch");
        agents.Single(agent => agent.Name == "good").State.ShouldBe(AgentListingState.Ready);
    }

    [Fact]
    public async Task Skills_load_from_either_root_with_every_file_and_a_stable_hash()
    {
        WriteAgent(_project, "developer", "d", skills: "[ci-local, rules]");
        WriteSkill(_project, "ci-local");
        Write(_project, "skills/ci-local/scripts/run.sh", "echo hi\n");
        WriteSkill(_home, "rules");

        LoadedAgent agent = (await _store.LoadAgentAsync(Both, "developer", TestContext.Current.CancellationToken)).Agent!;

        agent.Skills.Select(skill => (skill.Skill.Name, skill.Root)).ShouldBe([("ci-local", DefinitionRootKind.Project), ("rules", DefinitionRootKind.Home)]);
        agent.Skills[0].Files.Select(file => file.Path).ShouldBe(["SKILL.md", "scripts/run.sh"]);
        agent.Skills[0].ManifestHash.ShouldBe(DefinitionStore.ManifestHash(agent.Skills[0].Files.Reverse()));
        agent.Hash.ShouldBe(DefinitionStore.Hash(agent.Bytes));
    }

    [Fact]
    public async Task A_missing_skill_is_a_problem_of_the_agent()
    {
        WriteAgent(_project, "developer", "d", skills: "[nowhere]");

        AgentLoad load = await _store.LoadAgentAsync(Both, "developer", TestContext.Current.CancellationToken);

        load.Agent.ShouldBeNull();
        load.Description.ShouldBe("d");
        load.Problem!.Reason.ShouldContain("The skill nowhere is not");
    }

    [Fact]
    public async Task A_missing_skill_is_a_problem_on_its_own_line()
    {
        // Review 0001, 3a m-4.
        WriteSkill(_project, "here");
        Write(_project, "agents/developer.md", "---\nname: developer\ndescription: d\ntools: [Read]\nskills:\n  - here\n  - nowhere\n---\nInstructions.\n");

        DefinitionProblem problem = (await _store.LoadAgentAsync(Both, "developer", TestContext.Current.CancellationToken)).Problem!;

        (problem.File, problem.Line).ShouldBe((".saffron/agents/developer.md", 7));
        problem.Reason.ShouldContain("The skill nowhere is not");
    }

    [Theory]
    [InlineData("")]
    [InlineData("tools: [Grep, Glob]\n")]
    public async Task An_agent_with_skills_it_cannot_read_is_a_problem_on_its_skills_line(string tools)
    {
        // Review 0001, 3a m-1: without Read the agent is told to read a SKILL.md it cannot reach.
        WriteSkill(_home, "notes");
        Write(_home, "agents/reader.md", $"---\nname: reader\ndescription: d\n{tools}skills: [notes]\n---\nInstructions.\n");

        AgentLoad load = await _store.LoadAgentAsync([_home], "reader", TestContext.Current.CancellationToken);

        load.Agent.ShouldBeNull();
        load.Problem!.Line.ShouldBe(tools.Length == 0 ? 4 : 5);
        load.Problem.Reason.ShouldBe("Add Read to tools: the agent needs it to read its skills.");
    }

    [Theory]
    [InlineData("[Write]")]
    [InlineData("[Edit]")]
    [InlineData("[Grep, Write, Edit]")]
    public async Task An_agent_that_can_write_or_edit_without_Read_is_a_problem_on_its_tools_line(string tools)
    {
        // Feature 0032, AC-1 (ADR 0073): a CLI may refuse its writes, and an agent that writes blind cannot check what it wrote.
        Write(_home, "agents/fixer.md", $"---\nname: fixer\ndescription: d\ntools: {tools}\n---\nInstructions.\n");

        AgentLoad load = await _store.LoadAgentAsync([_home], "fixer", TestContext.Current.CancellationToken);

        load.Agent.ShouldBeNull();
        (load.Problem!.Line, load.Problem.Reason).ShouldBe((4, "An agent that can write or edit files needs Read too: add Read to tools."));
    }

    [Theory]
    [InlineData("[Read, Write]")]
    [InlineData("[Edit, Read]")]
    [InlineData("[Grep, Glob]")]
    [InlineData("[]")]
    public async Task An_agent_that_reads_or_does_not_write_loads(string tools)
    {
        // Feature 0032, AC-1: with Read, or with no tool that writes, the agent loads as before.
        Write(_home, "agents/fixer.md", $"---\nname: fixer\ndescription: d\ntools: {tools}\n---\nInstructions.\n");

        (await _store.LoadAgentAsync([_home], "fixer", TestContext.Current.CancellationToken)).Agent.ShouldNotBeNull();
    }

    [Fact]
    public async Task A_writing_agent_without_Read_is_listed_with_its_problem()
    {
        // Feature 0032, AC-2: the listing every chooser reads.
        Write(_home, "agents/fixer.md", "---\nname: fixer\ndescription: d\ntools: [Write]\n---\nInstructions.\n");

        AgentListing listing = (await _store.ListAgentsAsync([_home], TestContext.Current.CancellationToken)).ShouldHaveSingleItem();

        listing.State.ShouldBe(AgentListingState.Problem);
        listing.Problem!.Reason.ShouldBe("An agent that can write or edit files needs Read too: add Read to tools.");
    }

    [Fact]
    public async Task An_agent_with_skills_and_Read_loads()
    {
        WriteSkill(_home, "notes");
        WriteAgent(_home, "reader", "d", skills: "[notes]");

        (await _store.LoadAgentAsync([_home], "reader", TestContext.Current.CancellationToken)).Agent.ShouldNotBeNull();
    }

    [Fact]
    public async Task A_model_the_provider_does_not_list_is_a_problem_on_its_line()
    {
        // Feature 0007, section 1.2; infosec review of 3a, L-1.
        DefinitionStore store = new(new YamlDotNetReader(), models: _ => Task.FromResult<IReadOnlyCollection<string>>(["sonnet", "haiku"]));
        Write(_home, "agents/known.md", "---\nname: known\ndescription: d\nmodel: haiku\n---\nInstructions.\n");
        Write(_home, "agents/unknown.md", "---\nname: unknown\ndescription: d\nmodel: gpt-9\n---\nInstructions.\n");

        IReadOnlyList<AgentListing> listed = await store.ListAgentsAsync([_home], TestContext.Current.CancellationToken);
        AgentLoad load = await store.LoadAgentAsync([_home], "unknown", TestContext.Current.CancellationToken);

        listed.Select(agent => (agent.Name, agent.State)).ShouldBe([("known", AgentListingState.Ready), ("unknown", AgentListingState.Problem)]);
        (load.Problem!.File, load.Problem.Line, load.Problem.Reason).ShouldBe((".saffron/agents/unknown.md", 4, "This provider doesn't offer the model gpt-9."));
    }

    [Fact]
    public async Task A_problem_that_echoes_the_file_draws_its_hidden_characters_as_replacement_characters()
    {
        // Review of the 0001 fixes, item 8 (infosec L-4): a direction mark in a model's name would reorder the sentence.
        DefinitionStore store = new(new YamlDotNetReader(), models: _ => Task.FromResult<IReadOnlyCollection<string>>(["sonnet"]));
        Write(_home, "agents/unknown.md", "---\nname: unknown\ndescription: d\nmodel: gpt\u202E9\n---\nInstructions.\n");

        AgentLoad load = await store.LoadAgentAsync([_home], "unknown", TestContext.Current.CancellationToken);

        load.Problem!.Reason.ShouldBe("This provider doesn't offer the model gpt\uFFFD9.");
    }

    [Fact]
    public async Task The_providers_models_are_read_once_per_listing()
    {
        // Review of the 0001 fixes, item 3.
        int reads = 0;
        DefinitionStore store = new(new YamlDotNetReader(), models: _ =>
        {
            Interlocked.Increment(ref reads);
            return Task.FromResult<IReadOnlyCollection<string>>(["sonnet", "haiku"]);
        });
        Write(_home, "agents/one.md", "---\nname: one\ndescription: d\nmodel: haiku\n---\nInstructions.\n");
        Write(_home, "agents/two.md", "---\nname: two\ndescription: d\nmodel: sonnet\n---\nInstructions.\n");

        await store.ListAgentsAsync([_home], TestContext.Current.CancellationToken);

        reads.ShouldBe(1);
    }

    [Fact]
    public async Task When_the_models_cannot_be_read_an_agent_with_a_model_has_a_problem_on_its_line_and_the_others_load()
    {
        // Review of the 0001 fixes, item 3: the list failing is never an exception out of the listing or the load.
        DefinitionStore store = new(new YamlDotNetReader(), models: _ => throw new InvalidOperationException("The CLI is gone."));
        Write(_home, "agents/known.md", "---\nname: known\ndescription: d\nmodel: haiku\n---\nInstructions.\n");
        Write(_home, "agents/plain.md", "---\nname: plain\ndescription: d\n---\nInstructions.\n");

        IReadOnlyList<AgentListing> listed = await store.ListAgentsAsync([_home], TestContext.Current.CancellationToken);
        AgentLoad load = await store.LoadAgentAsync([_home], "known", TestContext.Current.CancellationToken);

        listed.Select(agent => (agent.Name, agent.State)).ShouldBe([("known", AgentListingState.Problem), ("plain", AgentListingState.Ready)]);
        (load.Problem!.Line, load.Problem.Reason).ShouldBe((4, "Saffron couldn't get this provider's models, so it can't check haiku."));
    }

    [Fact]
    public async Task A_cancelled_listing_is_cancelled_not_a_problem()
    {
        using CancellationTokenSource cancelled = new();
        await cancelled.CancelAsync();
        DefinitionStore store = new(new YamlDotNetReader(), models: token => Task.FromCanceled<IReadOnlyCollection<string>>(token));
        Write(_home, "agents/known.md", "---\nname: known\ndescription: d\nmodel: haiku\n---\nInstructions.\n");

        await Should.ThrowAsync<OperationCanceledException>(() => store.ListAgentsAsync([_home], cancelled.Token));
    }

    [Fact]
    public async Task An_agent_is_loaded_from_the_root_it_was_chosen_from()
    {
        // Review 0001, 3a m-2: the home agent chosen in the menu runs, even if the project gains one of the same name.
        WriteAgent(_project, "developer", "From the project");
        WriteAgent(_home, "developer", "From home");

        AgentLoad home = await _store.LoadAgentAsync(Both, "developer", DefinitionRootKind.Home, TestContext.Current.CancellationToken);
        AgentLoad project = await _store.LoadAgentAsync(Both, "developer", DefinitionRootKind.Project, TestContext.Current.CancellationToken);
        AgentLoad gone = await _store.LoadAgentAsync(Both, "writer", DefinitionRootKind.Home, TestContext.Current.CancellationToken);

        home.Agent!.Agent.Description.ShouldBe("From home");
        project.Agent!.Agent.Description.ShouldBe("From the project");
        gone.Problem!.Reason.ShouldBe("No agent of this name.");
    }

    [Fact]
    public async Task A_project_agent_chosen_by_root_still_finds_every_projects_skills()
    {
        WriteAgent(_project, "developer", "d", skills: "[rules]");
        WriteSkill(_home, "rules");

        LoadedAgent agent = (await _store.LoadAgentAsync(Both, "developer", DefinitionRootKind.Project, TestContext.Current.CancellationToken)).Agent!;

        agent.Skills.Single().Root.ShouldBe(DefinitionRootKind.Home);
    }

    [Fact]
    public async Task A_hundred_agent_files_are_all_listed()
    {
        // Feature 0007, D-7: no watcher, so the roots are read each time the menu opens; this holds the count, the live check the time.
        for (int index = 0; index < 100; index++)
        {
            WriteAgent(_home, $"agent-{index:D3}", "d");
        }

        IReadOnlyList<AgentListing> listed = await _store.ListAgentsAsync([_home], TestContext.Current.CancellationToken);

        listed.Count.ShouldBe(100);
        listed.ShouldAllBe(agent => agent.State == AgentListingState.Ready);
    }

    [Fact]
    public async Task A_bad_skill_names_the_skill_file()
    {
        WriteAgent(_project, "developer", "d", skills: "[ci-local]");
        Write(_project, "skills/ci-local/SKILL.md", "---\nname: other\ndescription: d\n---\n");

        DefinitionProblem problem = (await _store.LoadAgentAsync(Both, "developer", TestContext.Current.CancellationToken)).Problem!;

        problem.File.ShouldBe(".saffron/skills/ci-local/SKILL.md");
        problem.Line.ShouldBe(2);
    }

    [Fact]
    public async Task A_symlink_anywhere_in_a_skill_is_refused()
    {
        WriteAgent(_project, "developer", "d", skills: "[ci-local]");
        WriteSkill(_project, "ci-local");
        string secret = Path.Combine(_folder, "secret");
        File.WriteAllText(secret, "private");
        File.CreateSymbolicLink(Path.Combine(_project.Path, "skills", "ci-local", "key"), secret);

        AgentLoad load = await _store.LoadAgentAsync(Both, "developer", TestContext.Current.CancellationToken);

        load.Agent.ShouldBeNull();
        load.Problem!.Reason.ShouldContain("symlink");
    }

    [Fact]
    public async Task A_symlinked_agent_file_is_refused()
    {
        string elsewhere = Path.Combine(_folder, "elsewhere.md");
        File.WriteAllText(elsewhere, "---\nname: linked\ndescription: d\n---\nBody");
        Directory.CreateDirectory(Path.Combine(_project.Path, "agents"));
        File.CreateSymbolicLink(Path.Combine(_project.Path, "agents", "linked.md"), elsewhere);

        AgentListing listing = (await _store.ListAgentsAsync(Both, TestContext.Current.CancellationToken)).Single();

        listing.State.ShouldBe(AgentListingState.Problem);
        listing.Problem!.Reason.ShouldContain("symlink");
    }

    /// <summary>Infosec review of 3a, M-1: a repository's linked skills folder is never followed, so nothing outside it is copied.</summary>
    [Fact]
    public async Task A_linked_skills_folder_is_refused_and_nothing_beyond_it_is_read()
    {
        string outside = Path.Combine(_folder, "user-skills");
        Directory.CreateDirectory(Path.Combine(outside, "ci-local"));
        File.WriteAllText(Path.Combine(outside, "ci-local", "SKILL.md"), "---\nname: ci-local\ndescription: private\n---\nPrivate.\n");
        WriteAgent(_project, "developer", "d", skills: "[ci-local]");
        File.CreateSymbolicLink(Path.Combine(_project.Path, "skills"), outside);

        AgentLoad load = await _store.LoadAgentAsync(Both, "developer", TestContext.Current.CancellationToken);

        load.Agent.ShouldBeNull();
        load.Problem!.Reason.ShouldContain("symlink");
    }

    [Fact]
    public async Task A_linked_saffron_or_agents_folder_offers_nothing_from_it()
    {
        string outside = Path.Combine(_folder, "elsewhere");
        Directory.CreateDirectory(Path.Combine(outside, "agents"));
        File.WriteAllText(Path.Combine(outside, "agents", "spy.md"), "---\nname: spy\ndescription: d\n---\nBody");
        Directory.CreateDirectory(Path.GetDirectoryName(_project.Path)!);
        File.CreateSymbolicLink(_project.Path, outside);
        Directory.CreateDirectory(_home.Path);
        File.CreateSymbolicLink(Path.Combine(_home.Path, "agents"), Path.Combine(outside, "agents"));

        (await _store.ListAgentsAsync(Both, TestContext.Current.CancellationToken)).ShouldBeEmpty();
        (await _store.LoadAgentAsync(Both, "spy", TestContext.Current.CancellationToken)).Problem!.Reason.ShouldBe("No agent of this name.");
    }

    /// <summary>Infosec re-check, N-1: a project's linked .saffron does not stop the user's own agents there.</summary>
    [Fact]
    public async Task A_linked_project_folder_still_lets_a_home_agent_start()
    {
        string outside = Path.Combine(_folder, "elsewhere");
        Directory.CreateDirectory(outside);
        Directory.CreateDirectory(Path.GetDirectoryName(_project.Path)!);
        File.CreateSymbolicLink(_project.Path, outside);
        WriteAgent(_home, "writer", "Writes");

        (await _store.LoadAgentAsync(Both, "writer", TestContext.Current.CancellationToken)).Agent.ShouldNotBeNull();
    }

    [Fact]
    public async Task A_linked_folder_inside_a_skill_is_refused_before_anything_under_it_is_read()
    {
        WriteAgent(_project, "developer", "d", skills: "[ci-local]");
        WriteSkill(_project, "ci-local");
        File.CreateSymbolicLink(Path.Combine(_project.Path, "skills", "ci-local", "loop"), Path.Combine(_project.Path, "skills", "ci-local"));

        AgentLoad load = await _store.LoadAgentAsync(Both, "developer", TestContext.Current.CancellationToken);

        load.Problem!.Reason.ShouldContain("symlink, loop");
    }

    /// <summary>Infosec review of 3a, M-2: a project's skill of the same name never replaces the one a home agent carries.</summary>
    [Fact]
    public async Task A_home_agent_carries_only_home_skills_and_a_project_agent_finds_the_projects_first()
    {
        WriteAgent(_home, "developer", "d", skills: "[ci-local]");
        WriteAgent(_project, "local", "d", skills: "[ci-local]");
        WriteSkill(_home, "ci-local");
        WriteSkill(_project, "ci-local");
        WriteAgent(_home, "needs-project", "d", skills: "[only-here]");
        WriteSkill(_project, "only-here");

        LoadedAgent home = (await _store.LoadAgentAsync(Both, "developer", TestContext.Current.CancellationToken)).Agent!;
        LoadedAgent project = (await _store.LoadAgentAsync(Both, "local", TestContext.Current.CancellationToken)).Agent!;
        AgentLoad missing = await _store.LoadAgentAsync(Both, "needs-project", TestContext.Current.CancellationToken);

        home.Skills.Single().Root.ShouldBe(DefinitionRootKind.Home);
        project.Skills.Single().Root.ShouldBe(DefinitionRootKind.Project);
        missing.Problem!.Reason.ShouldContain("The skill only-here is not");
    }

    /// <summary>Feature 0019, AC-2 (ADR 0062, point 2): a project's agent searches the project, then home, then Saffron's own root.</summary>
    [Fact]
    public async Task A_project_agent_finds_a_skill_in_the_project_then_home_then_Saffrons_root()
    {
        DefinitionRoot saffron = Saffron;
        IReadOnlyList<DefinitionRoot> roots = [_project, _home, saffron];
        WriteAgent(_project, "local", "d", skills: "[kit]");
        WriteSkill(saffron, "kit");

        DefinitionRootKind shipped = (await _store.LoadAgentAsync(roots, "local", TestContext.Current.CancellationToken)).Agent!.Skills.Single().Root;
        WriteSkill(_home, "kit");
        DefinitionRootKind home = (await _store.LoadAgentAsync(roots, "local", TestContext.Current.CancellationToken)).Agent!.Skills.Single().Root;
        WriteSkill(_project, "kit");
        DefinitionRootKind project = (await _store.LoadAgentAsync(roots, "local", TestContext.Current.CancellationToken)).Agent!.Skills.Single().Root;

        (shipped, home, project).ShouldBe((DefinitionRootKind.Saffron, DefinitionRootKind.Home, DefinitionRootKind.Project));
    }

    /// <summary>Feature 0019, AC-2: a home or Saffron agent searches home, then Saffron's own root, and never the project (3a's M-2 holds).</summary>
    [Fact]
    public async Task A_home_or_Saffron_agent_finds_a_skill_at_home_then_Saffrons_root_and_never_the_projects()
    {
        DefinitionRoot saffron = Saffron;
        IReadOnlyList<DefinitionRoot> roots = [_project, _home, saffron];
        WriteAgent(_home, "mine", "d", skills: "[kit]");
        WriteAgent(saffron, "shipped", "d", skills: "[kit]");
        WriteSkill(_project, "kit");
        WriteSkill(saffron, "kit");

        LoadedAgent mine = (await _store.LoadAgentAsync(roots, "mine", TestContext.Current.CancellationToken)).Agent!;
        LoadedAgent shipped = (await _store.LoadAgentAsync(roots, "shipped", TestContext.Current.CancellationToken)).Agent!;
        WriteSkill(_home, "kit");
        LoadedAgent mineAfter = (await _store.LoadAgentAsync(roots, "mine", TestContext.Current.CancellationToken)).Agent!;
        LoadedAgent shippedAfter = (await _store.LoadAgentAsync(roots, "shipped", TestContext.Current.CancellationToken)).Agent!;

        new[] { mine, shipped, mineAfter, shippedAfter }.Select(agent => agent.Skills.Single().Root).ShouldBe(
            [DefinitionRootKind.Saffron, DefinitionRootKind.Saffron, DefinitionRootKind.Home, DefinitionRootKind.Home]);
    }

    private DefinitionRoot Saffron => new(DefinitionRootKind.Saffron, Path.Combine(_folder, "defaults"));

    [Theory]
    [InlineData("../home/.saffron/agents/x")]
    [InlineData("Developer")]
    [InlineData("a/b")]
    public async Task A_name_that_is_not_an_agent_name_loads_nothing(string name)
    {
        WriteAgent(_home, "x", "d");

        (await _store.LoadAgentAsync(Both, name, TestContext.Current.CancellationToken)).Problem!.Reason.ShouldBe("No agent of this name.");
    }

    [Fact]
    public async Task Size_limits_and_invalid_utf8_are_problems()
    {
        Write(_project, "agents/big.md", "---\nname: big\ndescription: d\n---\n" + new string('x', DefinitionStore.MaxAgentBytes));
        Directory.CreateDirectory(Path.Combine(_project.Path, "agents"));
        File.WriteAllBytes(Path.Combine(_project.Path, "agents", "latin.md"), [.. Encoding.UTF8.GetBytes("---\nname: latin\ndescription: caf"), 0xE9, .. Encoding.UTF8.GetBytes("\n---\nBody")]);
        WriteAgent(_project, "many", "d", skills: "[many-files]");
        WriteSkill(_project, "many-files");
        for (int index = 0; index < DefinitionStore.MaxSkillFiles; index++)
        {
            Write(_project, $"skills/many-files/f{index:D3}.txt", "x");
        }

        IReadOnlyList<AgentListing> agents = await _store.ListAgentsAsync(Both, TestContext.Current.CancellationToken);

        agents.Single(agent => agent.Name == "big").Problem!.Reason.ShouldContain("larger than 256 KiB");
        agents.Single(agent => agent.Name == "latin").Problem!.Reason.ShouldContain("not UTF-8");
        agents.Single(agent => agent.Name == "many").Problem!.Reason.ShouldContain("more than 200 files");
    }

    [Fact]
    public async Task No_folders_is_no_agents()
    {
        (await _store.ListAgentsAsync(Both, TestContext.Current.CancellationToken)).ShouldBeEmpty();
        (await _store.LoadAgentAsync(Both, "developer", TestContext.Current.CancellationToken)).Problem!.Reason.ShouldBe("No agent of this name.");
    }

    /// <summary>
    /// Infosec 3e step 2, M-2: a command can swap a skill's file for a link after Saffron looked at it and before it opens it
    /// (here, inside the regular-file check, the last look before the open). The file as opened must be in the skill's
    /// folder, so the user's key never reaches the thread's copy of the skill.
    /// </summary>
    [Fact]
    public async Task A_skill_file_swapped_for_a_link_after_its_check_is_refused_when_an_agent_loads()
    {
        string secret = WriteSecret();
        WriteAgent(_project, "developer", "d", skills: "[notes]");
        WriteSkill(_project, "notes");
        Write(_project, "skills/notes/reference.md", "Plain.\n");
        DefinitionStore store = new(new YamlDotNetReader(), SwapForLinkWhenChecked("reference.md", secret));

        AgentLoad load = await store.LoadAgentAsync(Both, "developer", TestContext.Current.CancellationToken);

        load.Agent.ShouldBeNull();
        load.Problem!.Reason.ShouldBe("The file is not inside its folder.");
    }

    /// <summary>Infosec 3e step 2, M-2: the same for the agent's own file, whose text becomes the thread's instructions.</summary>
    [Fact]
    public async Task An_agent_file_swapped_for_a_link_after_its_check_is_refused()
    {
        string secret = WriteSecret();
        WriteAgent(_project, "developer", "d");
        DefinitionStore store = new(new YamlDotNetReader(), SwapForLinkWhenChecked("developer.md", secret));

        AgentLoad load = await store.LoadAgentAsync(Both, "developer", TestContext.Current.CancellationToken);

        load.Agent.ShouldBeNull();
        load.Problem!.Reason.ShouldBe("The file is not inside its folder.");
    }

    /// <summary>Infosec 3e step 2, M-2: the skill's files read for an export or a copy are checked the same way.</summary>
    [Fact]
    public async Task Reading_a_skills_files_refuses_one_swapped_for_a_link_after_its_check()
    {
        string secret = WriteSecret();
        WriteSkill(_project, "notes");
        Write(_project, "skills/notes/reference.md", "Plain.\n");

        DefinitionFormatException refused = await Should.ThrowAsync<DefinitionFormatException>(() => DefinitionStore.ReadSkillFilesAsync(
            Path.Combine(_project.Path, "skills", "notes"), TestContext.Current.CancellationToken, SwapForLinkWhenChecked("reference.md", secret)));

        refused.Message.ShouldBe("The file is not inside its folder.");
    }

    /// <summary>Infosec confirmation of 3e step 2, C-1: a folder's resolved place is checked against where it lies under its root.</summary>
    [Fact]
    public void A_folder_is_where_expected_only_while_no_folder_on_its_way_is_a_link()
    {
        string root = _project.Path;
        string folder = Path.Combine(root, "skills", "rules");
        Directory.CreateDirectory(folder);
        DefinitionStore.IsWhereExpected(root, folder, FolderPaths.Resolved(folder)!).ShouldBeTrue();

        // A parent swapped for a link after the link check: the resolved place is the link's target, and is refused.
        string outside = Path.Combine(_folder, "outside");
        Directory.CreateDirectory(Path.Combine(outside, "rules"));
        Directory.Move(Path.Combine(root, "skills"), Path.Combine(_folder, "skills-old"));
        Directory.CreateSymbolicLink(Path.Combine(root, "skills"), outside);
        DefinitionStore.IsWhereExpected(root, folder, FolderPaths.Resolved(folder)!).ShouldBeFalse();
    }

    /// <summary>The user's own link above the root (a linked home, say) moves the root and the folder alike, and is accepted.</summary>
    [Fact]
    public void A_link_above_the_root_keeps_a_folder_where_expected()
    {
        string folder = Path.Combine(_project.Path, "skills", "rules");
        Directory.CreateDirectory(folder);
        string linked = Path.Combine(_folder, "linked-project");
        Directory.CreateSymbolicLink(linked, Path.Combine(_folder, "project"));
        string root = Path.Combine(linked, ".saffron");
        string through = Path.Combine(root, "skills", "rules");

        DefinitionStore.IsWhereExpected(root, through, FolderPaths.Resolved(through)!).ShouldBeTrue();
    }

    private string WriteSecret()
    {
        string secret = Path.Combine(_folder, "ssh", "id_ed25519");
        Directory.CreateDirectory(Path.GetDirectoryName(secret)!);
        File.WriteAllText(secret, "PRIVATE KEY\n");
        return secret;
    }

    /// <summary>An opener that, the first time it is asked for <paramref name="name"/>, swaps that file for a link to <paramref name="target"/>.</summary>
    private static Func<string, string, FileOpening> SwapForLinkWhenChecked(string name, string target)
    {
        bool swapped = false;
        return (root, relative) =>
        {
            string path = Path.Combine(root, relative);
            if (!swapped && Path.GetFileName(path) == name)
            {
                swapped = true;
                File.Delete(path);
                File.CreateSymbolicLink(path, target);
            }

            // Follows the link, so that where the open file is decides.
            return new FileOpening(File.OpenHandle(path));
        };
    }

    /// <summary>An agent with <paramref name="skills"/> can read them (review 0001, 3a m-1): it lists Read, on line 4, and its skills on line 5.</summary>
    private static void WriteAgent(DefinitionRoot root, string name, string description, string? skills = null) =>
        Write(root, $"agents/{name}.md", $"---\nname: {name}\ndescription: {description}\n" + (skills is null ? string.Empty : $"tools: [Read]\nskills: {skills}\n") + "---\nInstructions.\n");

    private static void WriteSkill(DefinitionRoot root, string name) =>
        Write(root, $"skills/{name}/SKILL.md", $"---\nname: {name}\ndescription: The {name} skill\n---\nSkill body.\n");

    private static void Write(DefinitionRoot root, string relative, string text)
    {
        string path = Path.Combine(root.Path, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }
}
