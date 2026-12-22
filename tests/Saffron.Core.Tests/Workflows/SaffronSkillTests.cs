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
        examples.SelectMany(workflow => workflow.RequiredProjectCommands()).ShouldAllBe(name => commands.ContainsKey(name));
    }

    [Fact]
    public void An_example_marks_its_check_optional_and_format_md_says_what_an_optional_step_does_without_its_command()
    {
        // ADR 0064: the format gains optional, and the skill teaches it.
        WorkflowDefinition[] examples = [.. Examples().Where(file => Path.GetFileName(file) != CommandsFile.FileName)
            .Select(file => WorkflowParser.Parse(Yaml, Path.GetFileName(file), File.ReadAllText(file)))];
        string run = Section(FormatText, "### `run`");

        examples.SelectMany(workflow => workflow.AllBlocks().OfType<RunBlock>()).ShouldContain(step => step.Optional && step.ProjectCommand == "check");
        run.ShouldSatisfyAllConditions(
            () => run.ShouldContain(SkipReasons.Line("check")),
            () => run.ShouldContain("check is skipped"),
            () => run.ShouldContain("project.commands.<name>"));
    }

    [Fact]
    public void Format_md_says_a_publish_step_opens_the_pull_request_and_names_every_field_it_returns()
    {
        // Feature 0036, AC-9: pull_request: runs, and the step's output names the pull request.
        string publish = Section(FormatText, "### `publish`");

        publish.ShouldSatisfyAllConditions(
            () => publish.ShouldNotContain("later version"),
            () => publish.ShouldContain("opens the pull request"),
            () => PublishOutput.Types.Keys.Where(name => !name.Contains('.', StringComparison.Ordinal)).ShouldAllBe(name => publish.Contains("`" + name + "`", StringComparison.Ordinal)),
            () => publish.ShouldContain("`pull_request.number`"),
            () => publish.ShouldContain("`pull_request.url`"));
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
        Directory.GetFiles(Folder, "*.md", SearchOption.AllDirectories)
            .SelectMany(file => FenceProblems(Path.GetFileName(file), File.ReadAllText(file)))
            .ShouldBeEmpty();
    }

    [Fact]
    public void The_check_reports_an_unlabelled_fence_and_a_yml_fence()
    {
        // Re-review of b14804e: a fence the check cannot read is a problem, not passed over.
        string text = "```\nname: A\n```\n\n```yml\nname: B\n```\n\n```yaml\nname: C\nsteps:\n  - agent: helper\n```\n";

        FenceProblems("example.md", text).ShouldBe(
        [
            "example.md, line 2: a fence labelled \"\"; label each yaml or markdown, so the check reads it.",
            "example.md, line 6: a fence labelled \"yml\"; label each yaml or markdown, so the check reads it.",
        ]);
    }

    /// <summary>Each fence of one Markdown file that is not labelled yaml or markdown, or does not parse as its label says.</summary>
    private static List<string> FenceProblems(string fileName, string text)
    {
        List<string> problems = [];
        foreach ((string language, string block, int line) in Fences(text))
        {
            string where = $"{fileName}, line {line}";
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
                    case "markdown":
                        break;
                    default:
                        problems.Add($"{where}: a fence labelled \"{language}\"; label each yaml or markdown, so the check reads it.");
                        break;
                }
            }
            catch (DefinitionFormatException problem)
            {
                problems.Add($"{where}: {problem.Line}: {problem.Message}");
            }
        }

        return problems;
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
    public void The_check_refuses_a_fence_that_is_neither_yaml_nor_markdown()
    {
        // Review of d7f9495, Minor 2: an unlabelled or yml fence would otherwise go unchecked.
        Fences("```\nname: A\n```\n\n```yml\nname: B\n```\n").Select(fence => fence.Language).ShouldBe(["", "yml"]);
        Fences(File.ReadAllText(Path.Combine(Folder, "format.md"))).Select(fence => fence.Language).Distinct().ShouldBe(["yaml", "markdown"], ignoreOrder: true);
    }

    [Fact]
    public void Every_condition_kind_the_parser_builds_is_a_form_format_md_names()
    {
        // Review of d7f9495, Minor 1: a new Condition record with no form or join fails here, whatever Forms says.
        Dictionary<Type, IReadOnlyList<string>> forms = new()
        {
            [typeof(CompareCondition)] = [.. ConditionParser.Operators.Keys],
            [typeof(InCondition)] = [ConditionParser.InWord],
            [typeof(SkippedCondition)] = [ConditionParser.IsWord + " " + ConditionParser.SkippedWord],
            [typeof(AllCondition)] = ["all:"],
            [typeof(AnyCondition)] = ["any:"],
        };
        Type[] kinds = [.. typeof(Condition).Assembly.GetTypes().Where(type => type.IsSubclassOf(typeof(Condition)) && !type.IsAbstract)];

        kinds.ShouldBe(forms.Keys, ignoreOrder: true);
        forms.Values.SelectMany(form => form).ShouldBe(ConditionForms(), ignoreOrder: true);
        Enum.GetValues<CompareOp>().ShouldBe(ConditionParser.Operators.Values, ignoreOrder: true);
    }

    [Fact]
    public void Every_key_format_md_lists_for_a_block_is_one_the_parser_accepts()
    {
        // Review of d7f9495, Minor 1: doc to parser, so a key the parser drops is dropped from the skill too.
        List<string> unknown = [];
        foreach (string kind in WorkflowParser.BlockKinds)
        {
            HashSet<string> accepted = [.. WorkflowParser.StepKeys[kind], .. WorkflowParser.InnerKeys.GetValueOrDefault(kind) ?? [],
                .. kind == "agent" ? WorkflowParser.InnerKeys["limits"] : [], .. kind == "publish" ? WorkflowParser.InnerKeys["pull_request"] : [],
                .. kind == "report" ? WorkflowParser.InnerKeys["headline"] : []];
            unknown.AddRange(ListedKeys(Section(FormatText, "### `" + kind + "`")).Where(key => !accepted.Contains(key)).Select(key => kind + "." + key));
        }

        unknown.AddRange(ListedKeys(Section(FormatText, "## The file")).Where(key => !WorkflowParser.FileKeys.Contains(key)));

        unknown.ShouldBeEmpty();
    }

    [Fact]
    public void The_key_check_names_a_key_listed_that_the_parser_does_not_accept()
    {
        string text = FormatText.Replace("- `max_rounds`:", "- `max_turns`:", StringComparison.Ordinal);

        ListedKeys(Section(text, "### `loop`")).Except(WorkflowParser.StepKeys["loop"].Concat(WorkflowParser.InnerKeys["loop"])).ShouldBe(["max_turns"]);
    }

    [Fact]
    public void SKILL_md_gives_the_three_tasks_and_review_md_its_numbered_checks()
    {
        // Review of d7f9495, Minor 7 (AC-3 and AC-5).
        string skill = File.ReadAllText(Path.Combine(Folder, "SKILL.md"));
        string review = File.ReadAllText(Path.Combine(Folder, "review.md"));
        List<int> numbers = [.. ReviewItem().Matches(review).Select(match => int.Parse(match.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture))];

        foreach (string task in new[] { "## Create a workflow", "## Update a workflow", "## Review a workflow" })
        {
            skill.ShouldContain("\n" + task + "\n", Case.Sensitive, task);
            Section(skill, task).ShouldContain("1. ", Case.Sensitive, task);
        }

        numbers.ShouldBe(Enumerable.Range(1, numbers.Count));
        numbers.Count.ShouldBeGreaterThanOrEqualTo(10);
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
                .Concat(kind == "publish" ? WorkflowParser.InnerKeys["pull_request"] : [])
                .Concat(kind == "report" ? WorkflowParser.InnerKeys["headline"] : []);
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

    /// <summary>The keys a section lists, each a bullet that starts with it in backticks and a colon.</summary>
    private static List<string> ListedKeys(string section) => [.. ListedKey().Matches(section).Select(match => match.Groups[1].Value)];

    [GeneratedRegex(@"^- `([a-z_]+)`:", RegexOptions.Multiline | RegexOptions.CultureInvariant)]
    private static partial Regex ListedKey();

    [GeneratedRegex(@"^## (\d+)\. ", RegexOptions.Multiline | RegexOptions.CultureInvariant)]
    private static partial Regex ReviewItem();

    [GeneratedRegex(@"^\| `([^`]+)` \|", RegexOptions.Multiline | RegexOptions.CultureInvariant)]
    private static partial Regex TableRow();

    [GeneratedRegex(@"^name: (\S+)$", RegexOptions.Multiline | RegexOptions.CultureInvariant)]
    private static partial Regex AgentName();
}
