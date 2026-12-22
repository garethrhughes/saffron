using System.Text.RegularExpressions;
using Saffron.Core.Definitions;
using Saffron.Core.Workflows;
using Saffron.Yaml;
using Shouldly;
using Xunit;

namespace Saffron.Engine.Tests;

/// <summary>
/// Issue #41 (feature 0019, AC-6; feature 0038, AC-1): every YAML snippet in the shipped skills and in the shipped agents' text is found here, not
/// listed, and loaded by Saffron's own <see cref="DefinitionStore"/> from a project's folder, with Saffron's shipped agents.
/// <list type="bullet">
/// <item>A fence, and a file in <c>examples/</c>, is a whole file: a workflow, a <c>commands.yml</c> when its first line
/// starts <c># .saffron/commands.yml</c>, or, labelled <c>markdown</c>, an agent, or a skill when its second line is
/// <c># .saffron/skills/&lt;name&gt;/SKILL.md</c>.</item>
/// <item>One Saffron refuses says so in its first line, <c># Refused: </c> and the reason Saffron gives.</item>
/// <item>A fragment is in the text, in backticks: a <c>key: value</c>, a condition or a quoted value. It is put into the
/// smallest file for its key. One that comes straight after "not" or "never" is a mistake (<see cref="Mistakes"/>).</item>
/// </list>
/// </summary>
public sealed partial class SkillSnippetTests : IDisposable
{
    private const string CommandsMark = "# .saffron/commands.yml";
    private const string RefusedMark = "# Refused: ";

    /// <summary>Why Saffron refuses each fragment the text says not to write. One that is not here fails.</summary>
    private static readonly Dictionary<string, string> Mistakes = new(StringComparer.Ordinal)
    {
        ["== pass"] = "if: pass is not a value: write a string in double quotes, a number, true, false or null.",
    };

    private static readonly YamlDotNetReader Yaml = new();

    private readonly string _folder = Directory.CreateTempSubdirectory("saffron-snippets-").FullName;

    private static string Shipped => Path.Combine(AppContext.BaseDirectory, "defaults");

    private static string Skill => Path.Combine(Shipped, "skills", "saffron-workflows");

    /// <summary>The commands a snippet's project has: the ones <c>format.md</c> shows, or for an example, those beside it.</summary>
    private static string ShownCommands =>
        Find("format.md", File.ReadAllText(Path.Combine(Skill, "format.md"))).Single(snippet => snippet.Text.StartsWith(CommandsMark, StringComparison.Ordinal)).Text;

    private static string ExampleCommands => File.ReadAllText(Path.Combine(Skill, "examples", CommandsFile.FileName));

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    public static TheoryData<string> ShippedSnippets() => [.. AllSnippets().Select(snippet => snippet.Where)];

    [Theory]
    [MemberData(nameof(ShippedSnippets))]
    public async Task A_shipped_snippet_loads_or_is_refused_as_it_says(string where)
    {
        Snippet snippet = AllSnippets().Single(one => one.Where == where);

        (await ProblemAsync(snippet, snippet.Language == Example ? ExampleCommands : ShownCommands)).ShouldBeNull(snippet.Text);
    }

    [Fact]
    public void A_snippet_is_found_however_it_is_fenced_and_a_fragment_only_where_it_is_YAML()
    {
        const string text = """
            Give `with:` and `id`, `optional: true`, `<id> is skipped`, or `{ from:
            task }`; never `== pass`. It says `<title>: <value>`.

            - A list:

              ```yaml
              name: A
              ```

            ~~~yml
            name: `b: c`
            ~~~
            """;

        Find("a.md", text).Select(snippet => (snippet.Where, snippet.Language, snippet.Text, snippet.Mistake)).ShouldBe(
        [
            ("a.md, line 7", "yaml", "name: A\n", false),
            ("a.md, line 11", "yml", "name: `b: c`\n", false),
            ("a.md, line 1: optional: true", Fragment, "optional: true", false),
            ("a.md, line 1: <id> is skipped", Fragment, "<id> is skipped", false),
            ("a.md, line 1: { from: task }", Fragment, "{ from: task }", false),
            ("a.md, line 2: == pass (a mistake)", Fragment, "== pass", true),
        ]);
    }

    [Theory]
    [InlineData("yaml", "name: A\nsteps:\n  - agent: developer\n    wiht: { a: thread.task }\n", "wiht")]
    [InlineData("yaml", "name: A\nsteps:\n  - agent: architect\n", "The agent architect cannot be used")]
    [InlineData("yaml", "name: A\nsteps:\n  - agent: reviewer\n    with: { a: reviewer.notes }\n", "reviewer.notes, which its step does not return")]
    [InlineData("yaml", "name: A\nsteps:\n  - id: t\n    run: project.commands.lint\n", "project.commands.lint")]
    [InlineData("yaml", "agent: developer\n", "agent")]
    [InlineData("yaml", "# Refused: The file is empty.\nname: A\nsteps:\n  - agent: developer\n", "it loads")]
    [InlineData("yaml", "# Refused: The file is empty.\nname: A\nsteps:\n  - call: b\n", "Uses a call block")]
    [InlineData("yaml", "# .saffron/commands.yml\nTest: make test\n", "The name Test")]
    [InlineData("yml", "name: A\nsteps:\n  - agent: developer\n", "labelled \"yml\"")]
    [InlineData("", "name: A\n", "labelled \"\"")]
    [InlineData("markdown", "---\nname: a\ndescription: A.\ntools: [Write]\n---\n\nWrite.\n", "add Read to tools")]
    [InlineData("markdown", "Some words.\n", "front matter")]
    [InlineData("markdown", "---\n# .saffron/skills/notes/SKILL.md\nname: note\ndescription: A.\n---\n", "is not the folder's name, notes")]
    [InlineData("markdown", "---\n# .saffron/skills/notes/SKILL.md\nname: notes\ndescription: A.\ntools: [Read]\n---\n", "Unknown key tools")]
    [InlineData(Fragment, "optional: maybe", "optional")]
    [InlineData(Fragment, "on_exhausted: stop", "on_exhausted is ask, fail or continue.")]
    [InlineData(Fragment, "{ from: tasks }", "from is task.")]
    [InlineData(Fragment, "reviewer.verdict == pass", "pass is not a value")]
    [InlineData(Fragment, "reviewer.notes == null", "reviewer.notes, which its step does not return")]
    [InlineData(Fragment, "any: [check.exit == 0, check is skipped]", "check.exit, which its step does not return")]
    [InlineData(Fragment, "'v1.2'", "v1.2")]
    [InlineData("yaml", "name: A\nsteps:\n  - loop:\n      until: reviewer.verdict in [\"pass\", \"approved\"]\n      steps:\n        - agent: reviewer\n", "reviewer.verdict \"approved\"")]
    [InlineData(Fragment, "reviewer.verdict != \"passed\"", "reviewer.verdict \"passed\"")]
    [InlineData("yaml", "name: A\nsteps:\n  - agent: developer\n  - id: pr\n    publish: {}\n  - agent: reviewer\n    with: { a: pr.pull_request.nmber }\n", "pr.pull_request.nmber, which its step does not return")]
    [InlineData(Fragment, "colour: red", "no file for a fragment")]
    public async Task A_broken_snippet_is_named_with_its_problem(string language, string text, string problem)
    {
        (await ProblemAsync(new Snippet("a.md, line 1", language, text), ShownCommands)).ShouldNotBeNull().ShouldContain(problem);
    }

    [Fact]
    public async Task YAML_outside_a_fence_is_a_problem()
    {
        Snippet snippet = Find("a.md", "Words:\n\n    name: A\n    steps:\n      - agent: developer\n").ShouldHaveSingleItem();

        (snippet.Where, await ProblemAsync(snippet, ShownCommands)).ShouldBe(("a.md, line 4", "A workflow's YAML with no fence; put it in one labelled yaml."));
    }

    [Fact]
    public void A_fragment_written_twice_on_a_line_is_one_snippet_unless_one_is_a_mistake()
    {
        Find("a.md", "`a.b == 1` or `a.b == 1`, never `a.b == 1`.\n").Select(snippet => snippet.Where)
            .ShouldBe(["a.md, line 1: a.b == 1", "a.md, line 1: a.b == 1 (a mistake)"]);
    }

    [Fact]
    public void Each_file_has_the_fragments_it_had()
    {
        // A fragment whose shape is broken ("a.b = 0", "a is skiped", "Optional: true") is no longer seen as one, so only the count tells.
        Dictionary<string, int> counts = Directory.GetFiles(Shipped, "*.md", SearchOption.AllDirectories)
            .Select(file => (File: Named(file), Count: Find(Named(file), File.ReadAllText(file)).Count(snippet => snippet.Language == Fragment)))
            .Where(file => file.Count > 0).ToDictionary(file => file.File, file => file.Count);

        counts.ShouldBe(new Dictionary<string, int> { ["skills/saffron-workflows/SKILL.md"] = 2, ["skills/saffron-workflows/format.md"] = 17, ["skills/saffron-workflows/review.md"] = 11 }, ignoreOrder: true,
            "Fewer: a fragment may be misspelt and no longer checked. If you added or removed one on purpose, update its file's number here.");
    }

    [Fact]
    public async Task A_mistake_whose_reason_is_not_known_is_a_problem()
    {
        (await ProblemAsync(new Snippet("a.md, line 1", Fragment, "optional: maybe", Mistake: true), ShownCommands)).ShouldBe("optional: maybe is not in Mistakes.");
    }

    private const string Example = "example";
    private const string Fragment = "fragment";
    private const string Unfenced = "unfenced";

    /// <param name="Language">A fence's label, <see cref="Example"/>, <see cref="Fragment"/> or <see cref="Unfenced"/>.</param>
    private sealed record Snippet(string Where, string Language, string Text, bool Mistake = false);

    private static IEnumerable<Snippet> AllSnippets() =>
        Directory.GetFiles(Path.Combine(Skill, "examples")).Select(file => new Snippet("examples/" + Path.GetFileName(file), Example, File.ReadAllText(file)))
            .Concat(Directory.GetFiles(Shipped, "*.md", SearchOption.AllDirectories).SelectMany(file => Find(Named(file), File.ReadAllText(file))));

    /// <summary>A shipped file by its path in Saffron's root: both skills have a SKILL.md.</summary>
    private static string Named(string file) => Path.GetRelativePath(Shipped, file).Replace(Path.DirectorySeparatorChar, '/');

    /// <summary>Every fence of <paramref name="text"/>, then every fragment outside them.</summary>
    private static List<Snippet> Find(string file, string text)
    {
        text = text.ReplaceLineEndings("\n");
        List<Snippet> found = [];
        string prose = Fence().Replace(text, fence =>
        {
            string indent = fence.Groups["indent"].Value;
            string block = string.Concat(fence.Groups["line"].Captures.Select(line => line.Value.StartsWith(indent, StringComparison.Ordinal) ? line.Value[indent.Length..] : line.Value));
            found.Add(new Snippet($"{file}, line {LineAt(text, fence.Index) + 1}", fence.Groups["label"].Value.Trim(), block));
            return new string('\n', fence.Value.Count(character => character == '\n'));
        });
        // A fence with no end would hide what follows it.
        prose.ShouldNotContain("```", Case.Sensitive, file);
        prose.ShouldNotContain("~~~", Case.Sensitive, file);
        foreach (Match span in Span().Matches(prose))
        {
            string code = Space().Replace(span.Groups["code"].Value, " ");
            if (FragmentShape().IsMatch(code))
            {
                bool mistake = span.Groups["not"].Success;
                found.Add(new Snippet($"{file}, line {LineAt(prose, span.Index)}: {code}{(mistake ? " (a mistake)" : string.Empty)}", Fragment, code, mistake));
            }
        }

        found.AddRange(UnfencedSteps().Matches(prose).Select(steps => new Snippet($"{file}, line {LineAt(prose, steps.Index)}", Unfenced, steps.Value)));
        return [.. found.Distinct()];
    }

    private static int LineAt(string text, int index) => text.AsSpan(0, index).Count('\n') + 1;

    /// <summary>What is wrong with a snippet; null when it loads, or is refused as it says.</summary>
    private async Task<string?> ProblemAsync(Snippet snippet, string commands)
    {
        string text = snippet.Text;
        if (snippet.Mistake)
        {
            return Mistakes.TryGetValue(text, out string? reason) ? AsSaid(reason, await FragmentProblemAsync(text, commands)) : $"{text} is not in Mistakes.";
        }

        switch (snippet.Language)
        {
            case Fragment:
                return await FragmentProblemAsync(text, commands);
            case Unfenced:
                return "A workflow's YAML with no fence; put it in one labelled yaml.";
            case "markdown" when SkillMark().Match(text) is { Success: true } skill:
                return await SkillProblemAsync(skill.Groups[1].Value, text);
            case "markdown":
                return await AgentProblemAsync(text);
            case "yaml" or Example when text.StartsWith(CommandsMark, StringComparison.Ordinal):
                return CommandsProblem(text);
            case "yaml" or Example:
                string? problem = await WorkflowProblemAsync(text, commands);
                return text.StartsWith(RefusedMark, StringComparison.Ordinal) ? AsSaid(text[RefusedMark.Length..text.IndexOf('\n', StringComparison.Ordinal)], problem) : problem;
            default:
                return $"A fence labelled \"{snippet.Language}\"; label it yaml or markdown, and make it a whole file.";
        }
    }

    private static string? AsSaid(string reason, string? problem) =>
        problem == reason ? null : $"The text says Saffron refuses it with \"{reason}\", and {(problem is null ? "it loads." : "the problem is: " + problem)}";

    private static string? CommandsProblem(string text)
    {
        try
        {
            CommandsFile.Parse(Yaml, text);
            return null;
        }
        catch (DefinitionFormatException problem)
        {
            return problem.Message;
        }
    }

    private async Task<string?> AgentProblemAsync(string text)
    {
        string name = AgentName().Match(text) is { Success: true } match ? match.Groups[1].Value : "agent";
        Write(DefinitionStore.AgentsFolder, name + ".md", text);
        return (await new DefinitionStore(Yaml).LoadAgentAsync(Roots, name, TestContext.Current.CancellationToken)).Problem?.Reason;
    }

    /// <summary>Loads a skill as an agent that carries it does.</summary>
    private async Task<string?> SkillProblemAsync(string name, string text)
    {
        Write(Path.Combine(DefinitionStore.SkillsFolder, name), SkillParser.FileName, text);
        return await AgentProblemAsync($"---\nname: agent\ndescription: A.\ntools: [Read]\nskills: [{name}]\n---\n\nRead.\n");
    }

    private async Task<string?> WorkflowProblemAsync(string text, string commands)
    {
        const string name = "snippet";
        Write(string.Empty, CommandsFile.FileName, commands);
        Write(DefinitionStore.WorkflowsFolder, name + WorkflowParser.Extension, text);
        WorkflowLoad load = await new DefinitionStore(Yaml).LoadWorkflowAsync(Roots, name, TestContext.Current.CancellationToken);
        if (load.Workflow is null)
        {
            return load.Problem.ShouldNotBeNull().Reason;
        }

        // Saffron does not check that a step returns the field read; the skill tells an author to (review.md, section 2).
        List<string> unreturned = SaffronRootTests.Unreturned(name + WorkflowParser.Extension, text);
        return unreturned.Count == 0 ? null : $"It reads {string.Join(", ", unreturned)}, which its step does not return.";
    }

    /// <summary>Loads a fragment in the smallest file for its key; a placeholder such as <c>&lt;id&gt;</c> is its own word.</summary>
    private async Task<string?> FragmentProblemAsync(string fragment, string commands)
    {
        string text = Placeholder().Replace(fragment.Replace("project.commands.<name>", "project.commands.check", StringComparison.Ordinal), "$1");
        const string start = "name: A\nsteps:\n";
        const string agent = "- agent: developer\n";
        switch (FragmentKey().Match(text).Groups[1].Value)
        {
            case "from" or "default":
                return await WorkflowProblemAsync($"name: A\ninputs:\n  a: {text}\nsteps:\n{agent}", commands);
            case "run":
                return await WorkflowProblemAsync($"{start}- id: a\n  {text}\n", commands);
            case "optional":
                return await WorkflowProblemAsync($"{start}- id: a\n  run: project.commands.check\n  {text}\n", commands);
            case "on_exhausted":
                return await WorkflowProblemAsync($"{start}- loop:\n    until: developer.tests == \"passed\"\n    {text}\n    steps:\n    {agent}", commands);
            case "all" or "any":
                return await ConditionProblemAsync("\n    " + text, commands);
            case "" when text.StartsWith('\''):
                return await WorkflowProblemAsync($"{start}{agent}  with:\n    a: {text}\n", commands);
            case "":
                return await ConditionProblemAsync(char.IsAsciiLetterLower(text[0]) ? text : "developer.tests " + text, commands);
            default:
                return $"There is no file for a fragment {fragment}: add its key here, or show a whole file.";
        }
    }

    /// <summary>
    /// Loads a condition after the steps it reads: a shipped agent of that name, else the first of a run, a gate and a publish
    /// step that returns the fields read. The problem is the first one's when none does.
    /// </summary>
    private async Task<string?> ConditionProblemAsync(string condition, string commands)
    {
        string[] ids = [.. StepRead().Matches(condition).Select(match => match.Groups[1].Value).Distinct()];
        string? first = null;
        foreach (string kind in new[] { "run: project.commands.check\n  baseline: baseline", "gate: {}", "publish: {}" })
        {
            string steps = string.Concat(ids.Select(id => $"- id: {id}\n  {(File.Exists(Path.Combine(Shipped, "agents", id + ".md")) ? "agent: " + id : kind)}\n"));
            string? problem = await WorkflowProblemAsync($"name: A\nsteps:\n{steps}- if: {condition}\n  steps:\n  - id: last\n    agent: developer\n", commands);
            if (problem is null)
            {
                return null;
            }

            first ??= problem;
        }

        return first;
    }

    private DefinitionRoot[] Roots => [new(DefinitionRootKind.Project, _folder), new(DefinitionRootKind.Saffron, Shipped)];

    private void Write(string folder, string file, string text)
    {
        Directory.CreateDirectory(Path.Combine(_folder, folder));
        File.WriteAllText(Path.Combine(_folder, folder, file), text);
    }

    [GeneratedRegex(@"^(?<indent>[ \t]*)(?<fence>`{3,}|~{3,})(?<label>[^\n]*)\n(?<line>[^\n]*\n)*?[ \t]*\k<fence>[ \t]*(?=\n|\z)", RegexOptions.Multiline | RegexOptions.CultureInvariant)]
    private static partial Regex Fence();

    [GeneratedRegex(@"(?<not>\b(?:not|never)\s+)?`(?<code>[^`]+)`", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Span();

    /// <summary>A key with its value, in braces or not; a value in single quotes; or a condition, or its end.</summary>
    [GeneratedRegex(@"^(?:\{ ?)?[a-z_]+: \S|^'|(?:^|\s)(?:[=!<>]=|[<>]) \S| in \[|\S is skipped$", RegexOptions.CultureInvariant)]
    private static partial Regex FragmentShape();

    [GeneratedRegex(@"^(?:\{ ?)?([a-z_]+): ", RegexOptions.CultureInvariant)]
    private static partial Regex FragmentKey();

    [GeneratedRegex(@"([a-z][a-z0-9_-]*)(?:\.[a-z]| is skipped)", RegexOptions.CultureInvariant)]
    private static partial Regex StepRead();

    [GeneratedRegex(@"^[ \t]*(?:- )?steps:[ \t]*$", RegexOptions.Multiline | RegexOptions.CultureInvariant)]
    private static partial Regex UnfencedSteps();

    [GeneratedRegex("<([a-z]+)>", RegexOptions.CultureInvariant)]
    private static partial Regex Placeholder();

    [GeneratedRegex(@"\s+", RegexOptions.CultureInvariant)]
    private static partial Regex Space();

    [GeneratedRegex(@"^---\n# \.saffron/skills/([a-z0-9-]+)/SKILL\.md\n", RegexOptions.CultureInvariant)]
    private static partial Regex SkillMark();

    [GeneratedRegex(@"^name: (\S+)$", RegexOptions.Multiline | RegexOptions.CultureInvariant)]
    private static partial Regex AgentName();
}
