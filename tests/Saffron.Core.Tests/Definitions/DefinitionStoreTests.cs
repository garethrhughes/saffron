using System.Text;
using Saffron.Core.Definitions;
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

    private static void WriteAgent(DefinitionRoot root, string name, string description, string? skills = null) =>
        Write(root, $"agents/{name}.md", $"---\nname: {name}\ndescription: {description}\n" + (skills is null ? string.Empty : $"skills: {skills}\n") + "---\nInstructions.\n");

    private static void WriteSkill(DefinitionRoot root, string name) =>
        Write(root, $"skills/{name}/SKILL.md", $"---\nname: {name}\ndescription: The {name} skill\n---\nSkill body.\n");

    private static void Write(DefinitionRoot root, string relative, string text)
    {
        string path = Path.Combine(root.Path, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }
}
