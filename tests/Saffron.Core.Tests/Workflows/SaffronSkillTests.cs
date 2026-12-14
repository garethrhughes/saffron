using System.Text.RegularExpressions;
using Saffron.Core.Definitions;
using Saffron.Core.Workflows;
using Saffron.Yaml;
using Shouldly;
using Xunit;

namespace Saffron.Core.Tests.Workflows;

/// <summary>
/// Feature 0019, AC-1 and AC-6 (ADR 0062, points 3 and 4): the shipped <c>saffron-workflows</c> skill loads, every YAML
/// example in it parses, and <c>format.md</c> names every block kind, condition form and returned type the parser knows,
/// and none it does not. These fail when the format moves on and the skill does not.
/// </summary>
public sealed partial class SaffronSkillTests
{
    private const string SkillName = "saffron-workflows";

    private static readonly YamlDotNetReader Yaml = new();

    /// <summary>The skill as the build ships it: <c>defaults/skills/saffron-workflows/</c> beside the app.</summary>
    private static string Folder => Path.Combine(AppContext.BaseDirectory, "defaults", "skills", SkillName);

    private static string FormatText => File.ReadAllText(Path.Combine(Folder, "format.md"));

    [Fact]
    public async Task The_skill_loads_with_its_files_and_no_problem()
    {
        DefinitionRoot saffron = new(DefinitionRootKind.Saffron, Path.Combine(AppContext.BaseDirectory, "defaults"));

        LoadedAgent author = (await new DefinitionStore(Yaml).LoadAgentAsync([saffron], "workflow-author", TestContext.Current.CancellationToken)).Agent.ShouldNotBeNull();

        LoadedSkill skill = author.Skills.ShouldHaveSingleItem();
        (skill.Skill.Name, skill.Root).ShouldBe((SkillName, DefinitionRootKind.Saffron));
        skill.Skill.Description.ShouldNotBeNullOrWhiteSpace();
        skill.Files.Select(file => file.Path).ShouldContain("SKILL.md");
        skill.Files.Select(file => file.Path).ShouldContain("format.md");
        skill.Files.Select(file => file.Path).ShouldContain("review.md");
        skill.Files.Count(file => file.Path.StartsWith("examples/", StringComparison.Ordinal) && file.Path.EndsWith(".yml", StringComparison.Ordinal)
            && file.Path != "examples/" + CommandsFile.FileName).ShouldBeGreaterThanOrEqualTo(4);
    }

    [Fact]
    public void The_examples_have_one_agent_a_review_loop_an_if_with_else_after_a_gate_and_a_run_with_its_command()
    {
        // AC-1.
        WorkflowDefinition[] examples = [.. Examples().Where(file => Path.GetFileName(file) != CommandsFile.FileName)
            .Select(file => WorkflowParser.Parse(Yaml, Path.GetFileName(file), File.ReadAllText(file)))];
        IReadOnlyDictionary<string, string> commands = CommandsFile.Parse(Yaml, File.ReadAllText(Path.Combine(Folder, "examples", CommandsFile.FileName)));

        examples.ShouldContain(workflow => workflow.Steps.Count == 1 && workflow.Steps[0] is AgentBlock);
        examples.ShouldContain(workflow => workflow.AllBlocks().OfType<LoopBlock>().Any(loop => loop.MaxRounds != null && loop.Steps.OfType<AgentBlock>().Count() >= 2));
        examples.ShouldContain(workflow => workflow.AllBlocks().OfType<GateBlock>().Any() && workflow.AllBlocks().OfType<IfBlock>().Any(branch => branch.Else.Count > 0));
        examples.SelectMany(workflow => workflow.ProjectCommands()).ShouldNotBeEmpty();
        examples.SelectMany(workflow => workflow.ProjectCommands()).ShouldAllBe(name => commands.ContainsKey(name));
    }

    [Fact]
    public void Every_example_file_parses_as_a_workflow_or_as_commands_yml()
    {
        foreach (string file in Examples())
        {
            string text = File.ReadAllText(file);
            Should.NotThrow(() => Parse(Path.GetFileName(file), text), file);
        }
    }

    [Fact]
    public void Every_yaml_block_in_the_skills_Markdown_parses()
    {
        List<string> problems = [];
        foreach (string file in Directory.GetFiles(Folder, "*.md", SearchOption.AllDirectories))
        {
            foreach ((string language, string block, int line) in Fences(File.ReadAllText(file)))
            {
                string where = $"{Path.GetFileName(file)}, line {line}";
                try
                {
                    switch (language)
                    {
                        case "yaml":
                            Parse(block.StartsWith("# .saffron/commands.yml", StringComparison.Ordinal) ? CommandsFile.FileName : "example.yml", block);
                            break;
                        case "markdown" when block.StartsWith("---\n", StringComparison.Ordinal):
                            string name = AgentName().Match(block).Groups[1].Value;
                            AgentParser.Parse(Yaml, name + ".md", block);
                            break;
                        default:
                            break;
                    }
                }
                catch (DefinitionFormatException problem)
                {
                    problems.Add($"{where}: {problem.Line}: {problem.Message}");
                }
            }
        }

        problems.ShouldBeEmpty();
    }

    [Fact]
    public void The_check_finds_a_yaml_block_that_does_not_parse()
    {
        string text = "Some words.\n\n```yaml\nname: Broken\nsteps:\n  - nothing: here\n```\n";

        (string language, string block, int line) = Fences(text).ShouldHaveSingleItem();

        (language, line).ShouldBe(("yaml", 4));
        Should.Throw<DefinitionFormatException>(() => Parse("example.yml", block));
    }

    [Fact]
    public void Format_md_names_every_block_kind_the_parser_knows_and_no_others()
    {
        Mismatch(TableNames(FormatText, "Blocks"), WorkflowParser.BlockKinds).ShouldBeEmpty();
    }

    [Fact]
    public void Format_md_names_every_condition_form_the_parser_knows_and_no_others()
    {
        Mismatch(TableNames(FormatText, "Conditions"), ConditionForms()).ShouldBeEmpty();
    }

    [Fact]
    public void Format_md_names_every_returned_type_the_parser_knows_and_no_others()
    {
        Mismatch(TableNames(FormatText, "Returns"), [.. ReturnsDeclaration.TypeNames.Keys]).ShouldBeEmpty();
    }

    [Fact]
    public void Format_md_names_every_key_each_block_may_have_in_its_own_section()
    {
        List<string> missing = [];
        foreach (string kind in WorkflowParser.BlockKinds)
        {
            string section = Section(FormatText, "### `" + kind + "`");
            IEnumerable<string> keys = WorkflowParser.StepKeys[kind]
                .Concat(WorkflowParser.InnerKeys.GetValueOrDefault(kind) ?? [])
                .Concat(kind == "agent" ? WorkflowParser.InnerKeys["limits"] : [])
                .Concat(kind == "publish" ? WorkflowParser.InnerKeys["pull_request"] : []);
            missing.AddRange(keys.Where(key => !section.Contains("`" + key + "`", StringComparison.Ordinal)).Select(key => kind + "." + key));
        }

        string file = Section(FormatText, "## The file");
        missing.AddRange(WorkflowParser.FileKeys.Concat(WorkflowParser.InputKeys).Where(key => !file.Contains("`" + key + "`", StringComparison.Ordinal)));

        missing.ShouldBeEmpty();
    }

    [Fact]
    public void The_vocabulary_check_names_a_block_kind_left_out_and_one_the_parser_does_not_know()
    {
        string text = FormatText.Replace("| `call` |", "| `foreach` |", StringComparison.Ordinal);

        Mismatch(TableNames(text, "Blocks"), WorkflowParser.BlockKinds).ShouldBe(["missing call", "unknown foreach"]);
    }

    [Fact]
    public void The_vocabulary_check_names_a_condition_form_left_out_and_one_the_parser_does_not_know()
    {
        string text = FormatText.Replace("| `is skipped` |", "| `matches` |", StringComparison.Ordinal);

        Mismatch(TableNames(text, "Conditions"), ConditionForms()).ShouldBe(["missing is skipped", "unknown matches"]);
    }

    [Fact]
    public void The_conditions_named_parse_as_the_parser_reads_them()
    {
        // The parser's own lists are what the format names; each form is one the parser accepts.
        foreach (string form in ConditionParser.Forms)
        {
            string condition = form switch
            {
                ConditionParser.InWord => "a.b in [1]",
                _ when form.StartsWith(ConditionParser.IsWord, StringComparison.Ordinal) => "a " + form,
                _ => "a.b " + form + " 1",
            };
            Should.NotThrow(() => ConditionParser.Parse(condition), form);
        }
    }

    /// <summary>The parser's condition forms: each one-line form, then the joins as a list key (<c>all:</c>, <c>any:</c>).</summary>
    private static List<string> ConditionForms() => [.. ConditionParser.Forms, .. WorkflowParser.ConditionJoins.Select(join => join + ":")];

    private static void Parse(string fileName, string text)
    {
        if (fileName == CommandsFile.FileName)
        {
            CommandsFile.Parse(Yaml, text);
        }
        else
        {
            WorkflowParser.Parse(Yaml, fileName, text);
        }
    }

    private static string[] Examples() => Directory.GetFiles(Path.Combine(Folder, "examples"), "*.yml");

    /// <summary>Each name a section's table lists in its first column, in backticks, in order.</summary>
    private static List<string> TableNames(string text, string heading) =>
        [.. TableRow().Matches(Section(text, "## " + heading)).Select(match => match.Groups[1].Value)];

    /// <summary>"missing x" for a name the parser knows that the format does not; "unknown y" for one it names that the parser does not.</summary>
    private static List<string> Mismatch(IReadOnlyList<string> named, IReadOnlyList<string> known) =>
        [.. known.Except(named, StringComparer.Ordinal).Select(name => "missing " + name), .. named.Except(known, StringComparer.Ordinal).Select(name => "unknown " + name)];

    /// <summary>The text from <paramref name="heading"/>'s line to the next heading of the same level or higher.</summary>
    private static string Section(string text, string heading)
    {
        string[] lines = text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        int start = Array.FindIndex(lines, line => line.TrimEnd() == heading);
        start.ShouldBeGreaterThanOrEqualTo(0, $"format.md has no heading {heading}");
        int level = heading.TakeWhile(character => character == '#').Count();
        int end = lines.Length;
        bool fenced = false;
        for (int index = start + 1; index < lines.Length; index++)
        {
            fenced ^= lines[index].StartsWith("```", StringComparison.Ordinal);
            int depth = lines[index].TakeWhile(character => character == '#').Count();
            if (!fenced && depth > 0 && depth <= level && lines[index].Length > depth && lines[index][depth] == ' ')
            {
                end = index;
                break;
            }
        }

        return string.Join('\n', lines[start..end]);
    }

    /// <summary>Each fenced block: its language, its text, and the line its text starts on (1-based).</summary>
    private static List<(string Language, string Block, int Line)> Fences(string text)
    {
        string[] lines = text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        List<(string, string, int)> fences = [];
        for (int index = 0; index < lines.Length; index++)
        {
            if (!lines[index].StartsWith("```", StringComparison.Ordinal))
            {
                continue;
            }

            string language = lines[index][3..].Trim();
            int close = Array.FindIndex(lines, index + 1, line => line.StartsWith("```", StringComparison.Ordinal));
            close.ShouldBeGreaterThan(index, "A fence is not closed.");
            fences.Add((language, string.Join('\n', lines[(index + 1)..close]) + "\n", index + 2));
            index = close;
        }

        return fences;
    }

    [GeneratedRegex(@"^\| `([^`]+)` \|", RegexOptions.Multiline | RegexOptions.CultureInvariant)]
    private static partial Regex TableRow();

    [GeneratedRegex(@"^name: (\S+)$", RegexOptions.Multiline | RegexOptions.CultureInvariant)]
    private static partial Regex AgentName();
}
