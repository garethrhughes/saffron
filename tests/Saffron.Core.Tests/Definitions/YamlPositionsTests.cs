using Saffron.Core.Connections;
using Saffron.Core.Definitions;
using Saffron.Core.Workflows;
using Saffron.Yaml;
using Shouldly;
using Xunit;

namespace Saffron.Core.Tests.Definitions;

/// <summary>
/// Where a value stands in its text (feature 0040, AC-9), for texts whose value is not in them: a document of nothing but its <c>---</c>
/// has an empty value the library places past the text's end. Such a file is one file's problem, never the list's it is in.
/// </summary>
public sealed class YamlPositionsTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("saffron-yaml-positions-").FullName;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Theory]
    [InlineData("---")]
    [InlineData("---\n")]
    [InlineData("---\r\n")]
    [InlineData("---\n# x\n")]
    [InlineData("--- # x")]
    [InlineData("--- # x\n")]
    [InlineData("---\n...\n")]
    [InlineData("\n\n---\n\n\n")]
    [InlineData("~")]
    [InlineData("''")]
    public void A_document_with_nothing_in_it_is_an_empty_value_inside_the_text(string text)
    {
        YamlScalar read = new YamlDotNetReader().Read(text).ShouldBeOfType<YamlScalar>();

        read.Value.ShouldBeOneOf(string.Empty, "~");
        Inside(read, text);
    }

    [Theory]
    [InlineData("a:")]
    [InlineData("a:\n")]
    [InlineData("a: # x")]
    [InlineData("a:\n  b:\n")]
    [InlineData("a:\n  -\n  - # x\n")]
    [InlineData("- ")]
    [InlineData("a: [")]
    [InlineData("a: []")]
    [InlineData("a: {}")]
    [InlineData("? a")]
    [InlineData("? a\n:")]
    [InlineData("a: |\n")]
    [InlineData("a: |+\n\n\n")]
    [InlineData("a: >-\n  b\n\n")]
    [InlineData("--- {a: }")]
    [InlineData("--- [ , ]")]
    public void Every_value_begins_and_ends_inside_the_text(string text)
    {
        YamlNode read;
        try
        {
            read = new YamlDotNetReader().Read(text);
        }
        catch (YamlReadException)
        {
            return;
        }

        Inside(read, text);
    }

    [Theory]
    [InlineData("---\n")]
    [InlineData("---\n# x\n")]
    [InlineData("--- # x")]
    public async Task A_workflow_file_with_nothing_in_it_is_a_problem_and_the_others_are_listed(string text)
    {
        await WriteAsync("agents/writer.md", "---\nname: writer\ndescription: Writes\n---\nBody\n");
        await WriteAsync("workflows/good.yml", "name: Good\nsteps:\n  - agent: writer\n");
        await WriteAsync("workflows/nothing.yml", text);

        IReadOnlyList<WorkflowListing> listed = await Store().ListWorkflowsAsync(Roots, Token);

        listed.Select(each => (each.File, each.State)).ShouldBe([("good", WorkflowListingState.Ready), ("nothing", WorkflowListingState.Problem)]);
        (await Store().LoadWorkflowAsync(Roots, "nothing", Token)).Problem.ShouldNotBeNull();
    }

    [Theory]
    [InlineData("---\n---\nbody\n")]
    [InlineData("---\n# x\n---\nbody\n")]
    [InlineData("---\n--- # x\n---\nbody\n")]
    public async Task An_agent_file_with_nothing_in_its_head_is_a_problem_and_the_others_are_listed(string text)
    {
        await WriteAsync("agents/writer.md", "---\nname: writer\ndescription: Writes\n---\nBody\n");
        await WriteAsync("agents/nothing.md", text);

        IReadOnlyList<AgentListing> listed = await Store().ListAgentsAsync(Roots, Token);

        listed.Select(each => (each.Name, each.State)).ShouldBe([("nothing", AgentListingState.Problem), ("writer", AgentListingState.Ready)]);
    }

    [Theory]
    [InlineData("---\n", 1)]
    [InlineData("---\n# x\n", 1)]
    [InlineData("--- # x", 1)]
    [InlineData("\n\n---\n", 3)]
    public void A_connections_file_with_nothing_in_it_is_a_problem_with_its_line(string text, int line)
    {
        ConnectionProblem problem = ConnectionsFile.Parse(new YamlDotNetReader(), text).Problems.ShouldHaveSingleItem();

        (problem.Id, problem.IsBadName).ShouldBe((null, false));
        problem.Line.ShouldNotBeNull().ShouldBeGreaterThanOrEqualTo(line);
    }

    private IReadOnlyList<DefinitionRoot> Roots => [new DefinitionRoot(DefinitionRootKind.Home, _folder)];

    private static DefinitionStore Store() => new(new YamlDotNetReader());

    private async Task WriteAsync(string name, string text)
    {
        string path = Path.Combine(_folder, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await File.WriteAllTextAsync(path, text, Token);
    }

    private static void Inside(YamlNode node, string text)
    {
        node.Start.ShouldBeGreaterThanOrEqualTo(0);
        node.End.ShouldBeInRange(node.Start, text.Length);
        foreach (YamlNode child in node switch { YamlList list => list.Items, YamlMap map => map.Entries.SelectMany(entry => new[] { entry.Key, entry.Value }), _ => [] })
        {
            Inside(child, text);
        }
    }
}
