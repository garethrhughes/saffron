using System.Text;
using Saffron.Core.Definitions;
using Saffron.Yaml;
using Shouldly;
using Xunit;

namespace Saffron.Core.Tests.Definitions;

/// <summary>
/// What the reader refuses is refused before YamlDotNet builds its model of the text: that takes time out of all proportion to the
/// file when an alias is a key, and cannot be stopped. And whatever the library throws about a text is that text's problem alone.
/// </summary>
public sealed class YamlLimitsTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("saffron-yaml-").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private const string Anchors = "YAML anchors and aliases are not allowed.";
    private const string TooDeep = "The YAML is nested too deeply.";
    private const string Directives = "YAML directives are not allowed.";
    private const string Tags = "YAML tags are not allowed.";
    private const string Unread = "The YAML cannot be read.";

    /// <summary>On a thread of its own that ends with the test process: a reader that builds the model first would never come back.</summary>
    [Fact]
    public async Task Aliases_of_aliases_as_a_key_are_refused_before_the_model_is_built()
    {
        TaskCompletionSource<YamlReadException> refused = new(TaskCreationOptions.RunContinuationsAsynchronously);
        new Thread(() => refused.TrySetResult(Refused(Hostile(levels: 40)))) { IsBackground = true }.Start();

        YamlReadException problem = await refused.Task.WaitAsync(TimeSpan.FromSeconds(20), TestContext.Current.CancellationToken);

        (problem.Line, problem.Message).ShouldBe((1, Anchors));
    }

    [Theory]
    [InlineData("a: 1\nb: &x two\n", 2, Anchors)]
    [InlineData("a: &x [1]\nb: *x\n", 1, Anchors)]
    [InlineData("a: 1\n&x b: 2\n", 2, Anchors)]
    [InlineData("a: 1\nb: *x\n", 2, Unread)]
    [InlineData("a: 1\n[b, c]: 2\n", 2, "A key is not a plain value.")]
    [InlineData("a: 1\n---\nb: 2\n", 3, "More than one YAML document.")]
    [InlineData("a: &x 1\nb: [\n", 3, Unread)]
    public void The_problem_and_its_line_are_as_before(string yaml, int line, string message)
    {
        YamlReadException problem = Refused(yaml);

        (problem.Line, problem.Message, problem.DuplicateKey).ShouldBe((line, message, false));
    }

    /// <summary>An imported file whose text only looks like an alias (<c>*bold*</c>) is read line by line instead, which the inner exception decides.</summary>
    [Fact]
    public void An_alias_of_nothing_is_still_a_text_the_importer_reads_loosely() => Refused("a: *x\n").InnerException.ShouldNotBeNull();

    /// <summary>
    /// Every value a <c>%TAG</c> names keeps its own copy of the whole prefix, so a small file would take gigabytes. This one would
    /// take under 10 MiB, so that a failure is only a failure.
    /// </summary>
    [Theory]
    [InlineData("%TAG !a! {0}\n--- [{1}]\n")]
    [InlineData("a: 1\n...\n%TAG !a! {0}\n--- [{1}]\n")]
    public void A_tag_prefix_is_refused_before_any_value_copies_it(string shape)
    {
        string yaml = shape.Replace("{0}", new string('x', 4_000), StringComparison.Ordinal)
            .Replace("{1}", string.Join(",", Enumerable.Repeat("!a!x 1", 1_000)), StringComparison.Ordinal);
        Refused(yaml);
        long before = GC.GetAllocatedBytesForCurrentThread();

        YamlReadException problem = Refused(yaml);

        problem.Message.ShouldBe(Directives);
        (GC.GetAllocatedBytesForCurrentThread() - before).ShouldBeLessThan(512 * 1024);
    }

    [Theory]
    [InlineData("%YAML 1.2\n---\na: 1\n", 1)]
    [InlineData("\uFEFF%YAML 1.2\n---\na: 1\n", 1)]
    [InlineData("# note\n\n%TAG !a! x\n---\na: 1\n", 3)]
    [InlineData("# note\r\n%TAG !a! x\r\n---\r\na: 1\r\n", 2)]
    [InlineData("%FOO bar\n---\na: 1\n", 1)]
    [InlineData("% foo\n---\na: 1\n", 1)]
    [InlineData("a: 1\n...\n%YAML 1.2\n---\nb: 1\n", 3)]
    [InlineData("a: 1\n%TAG !a! x\n", 2)]
    public void A_directive_is_refused_wherever_it_stands(string yaml, int line)
    {
        YamlReadException problem = Refused(yaml);

        (problem.Line, problem.Message, problem.InnerException).ShouldBe((line, Directives, null));
    }

    [Theory]
    [InlineData("a: 1\nb: !important x\n", 2)]
    [InlineData("a: 1\nb: !!str 5\n", 2)]
    [InlineData("a: !<tag:x> [1]\n", 1)]
    [InlineData("a: ! x\n", 1)]
    [InlineData("a: 1\n!!str b: 2\n", 2)]
    public void A_tag_is_refused(string yaml, int line)
    {
        YamlReadException problem = Refused(yaml);

        (problem.Line, problem.Message, problem.InnerException).ShouldBe((line, Tags, null));
    }

    [Theory]
    [InlineData("a: |\n  %TAG !a! x\n  %y\n", "%TAG !a! x\n%y\n")]
    [InlineData("a: x\n  %y\n", "x %y")]
    [InlineData("a: \"%TAG x\n  %y\"\n", "%TAG x %y")]
    [InlineData("a: 5!x !y\n", "5!x !y")]
    public void A_percent_or_an_exclamation_mark_in_a_value_loads(string yaml, string value) =>
        new YamlDotNetReader().Read(yaml).ShouldBeOfType<YamlMap>().Entries[0].Value.ShouldBeOfType<YamlScalar>().Value.ShouldBe(value);

    /// <summary>A block text at the top may hold such a line where a directive would stand.</summary>
    [Fact]
    public void A_line_of_a_text_at_the_very_start_of_a_line_loads() =>
        new YamlDotNetReader().Read("--- |\n%TAG x\n").ShouldBeOfType<YamlScalar>().Value.ShouldBe("%TAG x\n");

    [Fact]
    public void Front_matter_with_a_directive_says_so() =>
        Should.Throw<DefinitionFormatException>(() => AgentParser.Parse(new YamlDotNetReader(), "a.md", "---\n%TAG !a! x\n--- [1]\n---\nBody\n"))
            .Message.ShouldBe("The front matter is refused: YAML directives are not allowed.");

    [Theory]
    [InlineData(33)]
    [InlineData(101)]
    [InlineData(60_000)]
    public void Nesting_past_the_limit_is_one_problem_whatever_its_depth(int levels)
    {
        YamlReadException problem = Refused("a: 1\nb: " + new string('[', levels) + new string(']', levels) + "\n");

        (problem.Line, problem.Message).ShouldBe((2, TooDeep));
        Refused("a: 1\nb: " + new string('[', levels)).Message.ShouldBe(TooDeep);
    }

    [Fact]
    public void Nesting_up_to_the_limit_loads() =>
        new YamlDotNetReader().Read("b: " + new string('[', YamlDotNetReader.MaxDepth) + new string(']', YamlDotNetReader.MaxDepth)).ShouldBeOfType<YamlMap>();

    [Fact]
    public void A_very_long_flat_list_is_refused_at_the_value_past_the_limit()
    {
        StringBuilder yaml = new("list:\n");
        for (int index = 0; index < 200_000; index++)
        {
            yaml.Append("- x\n");
        }

        YamlReadException problem = Refused(yaml.ToString());

        // The map and the list are values too.
        (problem.Line, problem.Message).ShouldBe((YamlDotNetReader.MaxNodes, "The YAML has too many values."));
    }

    /// <summary>
    /// Refused as the limit is passed, not once the whole file is read: five times the values cost no more. Read whole, this one
    /// would take tens of MiB, so that a failure is only a failure.
    /// </summary>
    [Fact]
    public void What_a_long_flat_list_costs_does_not_grow_past_the_limit()
    {
        Cost(12_000);

        long shorter = Cost(12_000);
        long longer = Cost(60_000);

        longer.ShouldBeLessThan(shorter * 3 / 2);

        static long Cost(int values)
        {
            string yaml = "list:\n" + string.Concat(Enumerable.Repeat("- x\n", values));
            long before = GC.GetAllocatedBytesForCurrentThread();
            Refused(yaml).Message.ShouldBe("The YAML has too many values.");
            return GC.GetAllocatedBytesForCurrentThread() - before;
        }
    }

    [Fact]
    public void A_big_ordinary_file_still_loads()
    {
        StringBuilder yaml = new();
        for (int index = 0; index < 4_900; index++)
        {
            yaml.Append("key-").Append(index).Append(":\n  - a value of some length\n");
        }

        YamlMap map = new YamlDotNetReader().Read(yaml.ToString()).ShouldBeOfType<YamlMap>();

        map.Entries.Count.ShouldBe(4_900);
        map.Entries[^1].Value.ShouldBeOfType<YamlList>().Line.ShouldBe(9_800);
    }

    /// <summary>One file nested past what the library itself takes is its own row's problem: the rest of the list is there.</summary>
    [Fact]
    public async Task One_bad_file_never_takes_a_list_down()
    {
        DefinitionRoot root = new(DefinitionRootKind.Project, Path.Combine(_folder, ".saffron"));
        string deep = new string('[', 101) + new string(']', 101);
        Write(root, "agents/bad.md", $"---\nname: bad\ndescription: {deep}\n---\nBody\n");
        Write(root, "agents/good.md", "---\nname: good\ndescription: Good.\n---\nBody\n");
        Write(root, "workflows/bad.yml", $"name: Bad\nsteps: {deep}\n");
        Write(root, "workflows/good.yml", "name: Good\nsteps:\n  - agent: good\n");
        DefinitionStore store = new(new YamlDotNetReader());

        (await store.ListAgentsAsync([root], TestContext.Current.CancellationToken)).Select(agent => (agent.Name, agent.State))
            .ShouldBe([("bad", AgentListingState.Problem), ("good", AgentListingState.Ready)]);
        (await store.ListWorkflowsAsync([root], TestContext.Current.CancellationToken)).Select(workflow => (workflow.File, workflow.State))
            .ShouldBe([("bad", WorkflowListingState.Problem), ("good", WorkflowListingState.Ready)]);
    }

    /// <summary>What the library throws as something else than its own exception, found by a million random texts, is not YAML; it is no repeated key.</summary>
    [Theory]
    [InlineData("a: \"\\UFFFFFFFF\"\n")]
    [InlineData("a: !<> b\n")]
    [InlineData("!!]")]
    [InlineData("? {\na")]
    public void Text_the_library_fails_on_in_any_way_is_not_yaml(string yaml)
    {
        YamlReadException problem = Refused(yaml);

        (problem.Message, problem.DuplicateKey).ShouldBe((Unread, false));
        problem.InnerException!.GetType().Namespace.ShouldBe("System");
    }

    private static void Write(DefinitionRoot root, string path, string text)
    {
        string file = Path.Combine(root.Path, path);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, text);
    }

    private static YamlReadException Refused(string yaml) => Should.Throw<YamlReadException>(() => new YamlDotNetReader().Read(yaml));

    private static string Hostile(int levels)
    {
        StringBuilder yaml = new("- &a0 [x, x]\n");
        for (int level = 1; level < levels; level++)
        {
            yaml.Append("- &a").Append(level).Append(" [*a").Append(level - 1).Append(", *a").Append(level - 1).Append("]\n");
        }

        return yaml.Append("- ? *a").Append(levels - 1).Append("\n  : x\n").ToString();
    }
}
