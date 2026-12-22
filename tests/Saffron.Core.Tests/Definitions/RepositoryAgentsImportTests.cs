using System.Text;
using Saffron.Contracts.Threads;
using Saffron.Core.Definitions;
using Saffron.Core.Definitions.Import;
using Saffron.Yaml;
using Shouldly;
using Xunit;

namespace Saffron.Core.Tests.Definitions;

/// <summary>
/// Feature 0009, V3c-1: the repository's own <c>.claude/</c> (the upstream copy, read in place and never written) converts,
/// and every agent other than the two orchestrators loads, with <c>engineering-rules</c>, through Saffron's own store.
/// </summary>
public sealed class RepositoryAgentsImportTests : IDisposable
{
    private static readonly YamlDotNetReader Yaml = new();

    private readonly string _target = Path.Combine(Path.GetTempPath(), "saffron-v3c1-" + Guid.NewGuid().ToString("N"), ".saffron");

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public void Dispose() => Directory.Delete(Path.GetDirectoryName(_target)!, recursive: true);

    private static string Repository()
    {
        DirectoryInfo? folder = new(AppContext.BaseDirectory);
        while (folder is not null && !File.Exists(Path.Combine(folder.FullName, "Saffron.slnx")))
        {
            folder = folder.Parent;
        }

        return folder?.FullName ?? throw new InvalidOperationException("The repository was not found above the test assembly.");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Every_agent_but_the_orchestrators_converts_and_loads_with_its_skill(bool rewrite)
    {
        string source = Path.Combine(Repository(), ".claude");
        string[] expected = [.. Directory.EnumerateFiles(Path.Combine(source, "agents"), "*.md").Select(Path.GetFileNameWithoutExtension).OfType<string>()
            .Where(name => name is not "create-feature" and not "jira-feature").Order(StringComparer.Ordinal)];

        ImportPlan plan = await ClaudeImportPlanner.PlanAsync(Yaml, Path.GetDirectoryName(source)!, ["sonnet", "opus", "haiku"], Token);

        plan.Agents.Select(agent => agent.Name).ShouldBe(expected);
        plan.Skills.Select(skill => skill.Name).ShouldBe([ClaudeFormat.SharedSkill]);
        plan.Notices.Where(notice => notice.Kind == ImportNoticeKind.Orchestrator).Select(notice => notice.Name).ShouldBe(["create-feature", "jira-feature"]);
        plan.Notices.ShouldNotContain(notice => notice.Kind == ImportNoticeKind.Problem);
        plan.ConflictLines.ShouldBeGreaterThan(0);

        foreach (PlannedSkill skill in plan.Skills)
        {
            await ImportWriter.WriteSkillAsync(_target, skill.Name, [.. skill.Files.Select(file => (file.Path, rewrite ? file.Rewritten : file.Plain))], replacing: null, openRegular: null, Token);
        }

        foreach (PlannedAgent agent in plan.Agents)
        {
            ImportWriter.WriteAgent(_target, agent.Name, Encoding.UTF8.GetBytes(rewrite ? agent.Rewritten : agent.Plain), replace: false);
        }

        DefinitionStore store = new(Yaml);
        DefinitionRoot[] roots = [new(DefinitionRootKind.Project, _target)];
        foreach (string name in expected)
        {
            AgentLoad load = await store.LoadAgentAsync(roots, name, Token);
            load.Problem.ShouldBeNull(name);
            load.Agent!.Skills.ShouldHaveSingleItem().Skill.Name.ShouldBe(ClaudeFormat.SharedSkill);
        }

        AgentDefinition developer = (await store.LoadAgentAsync(roots, "developer", Token)).Agent!.Agent;
        developer.Returns.Fields.Select(field => field.Name).ShouldBe(["summary", "files_changed", "tests", "touches_security", "pr_draft"]);
        developer.Instructions.ShouldNotContain("](../RULES.md");
        developer.Instructions.StartsWith("> **In Saffron.**", StringComparison.Ordinal).ShouldBe(rewrite);
    }
}
