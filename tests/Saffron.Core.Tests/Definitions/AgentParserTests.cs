using Saffron.Core.Definitions;
using Saffron.Yaml;
using Shouldly;
using Xunit;

namespace Saffron.Core.Tests.Definitions;

/// <summary>Feature 0007, section 1.2 and AC-7: the agent file, and one test per problem with its line.</summary>
public sealed class AgentParserTests
{
    private static readonly YamlDotNetReader Yaml = new();

    private const string Developer = """
        ---
        name: developer
        description: Implements a feature or fix, test first.
        model: sonnet
        tools: [Read, Grep, Glob, Edit, Write, Bash]
        skills: [ci-local]
        returns:
          summary: { type: text, shows: The step's one-line summary }
          tests: { type: one_of, values: [passed, failed, not_run] }
        ---

        The instructions.
        """;

    [Fact]
    public void A_whole_file_parses()
    {
        AgentDefinition agent = AgentParser.Parse(Yaml, "developer.md", Developer);

        agent.Name.ShouldBe("developer");
        agent.Description.ShouldBe("Implements a feature or fix, test first.");
        agent.Model.ShouldBe("sonnet");
        agent.Tools.ShouldBe(["Read", "Grep", "Glob", "Edit", "Write", "Bash"]);
        agent.Skills.ShouldBe(["ci-local"]);
        agent.Returns.Fields.Select(field => field.Name).ShouldBe(["summary", "tests"]);
        agent.Instructions.ShouldBe("The instructions.");
        agent.ReservedKeys.ShouldBeEmpty();
    }

    /// <summary>Infosec review of 3a, M-3: aliases are refused, so a file of aliases of aliases cannot be walked into billions of values.</summary>
    [Theory]
    [InlineData("---\nname: a\ndescription: &d words\nmodel: *d\n---\nBody")]
    [InlineData("---\nname: a\ndescription: d\nreturns:\n  x: &l text\n  y: *l\n---\nBody")]
    public void Anchors_and_aliases_are_refused(string text)
    {
        DefinitionFormatException problem = Should.Throw<DefinitionFormatException>(() => AgentParser.Parse(Yaml, "a.md", text));

        problem.Message.ShouldContain("anchors and aliases");
    }

    [Fact]
    public void A_billion_laughs_is_refused_at_once()
    {
        System.Text.StringBuilder text = new("---\nname: a\ndescription: d\nx0: &x0 [l, l, l, l, l, l, l, l, l, l]\n");
        for (int level = 1; level < 10; level++)
        {
            text.Append($"x{level}: &x{level} [" + string.Join(", ", Enumerable.Repeat($"*x{level - 1}", 10)) + "]\n");
        }

        text.Append("---\nBody");
        System.Diagnostics.Stopwatch watch = System.Diagnostics.Stopwatch.StartNew();

        Should.Throw<DefinitionFormatException>(() => AgentParser.Parse(Yaml, "a.md", text.ToString()));

        watch.Elapsed.ShouldBeLessThan(TimeSpan.FromSeconds(2));
    }

    [Fact]
    public void A_control_character_in_a_value_is_refused()
    {
        DefinitionFormatException problem = Should.Throw<DefinitionFormatException>(() => AgentParser.Parse(Yaml, "a.md", "---\nname: a\ndescription: d\nmodel: \"haiku\\r\\u001b[2J\"\n---\nBody"));

        problem.Message.ShouldContain("control character");
    }

    [Fact]
    public void No_tools_line_is_no_tools_and_no_returns_is_a_summary()
    {
        AgentDefinition agent = AgentParser.Parse(Yaml, "plain.md", "---\nname: plain\ndescription: d\n---\nBody\n");

        agent.Tools.ShouldBeEmpty();
        agent.Model.ShouldBeNull();
        agent.Returns.ShouldBe(ReturnsDeclaration.Default);
    }

    [Fact]
    public void A_reserved_key_loads_and_is_named()
    {
        AgentDefinition agent = AgentParser.Parse(Yaml, "a.md", "---\nname: a\ndescription: d\nallow: [x]\n---\nBody");

        agent.ReservedKeys.ShouldBe(["allow"]);
    }

    [Fact]
    public void Windows_line_endings_and_a_byte_order_mark_are_read()
    {
        AgentDefinition agent = AgentParser.Parse(Yaml, "a.md", "﻿---\r\nname: a\r\ndescription: d\r\n---\r\nBody\r\n");

        agent.Instructions.ShouldBe("Body");
    }

    /// <summary>The Agent Skills standard's limit (changed from 500 on 2026-12-07): a description of 1,024 characters loads.</summary>
    [Fact]
    public void A_description_of_1024_characters_loads()
    {
        AgentDefinition agent = AgentParser.Parse(Yaml, "a.md", "---\nname: a\ndescription: " + new string('d', 1024) + "\n---\nBody");

        agent.Description.Length.ShouldBe(1024);
    }

    [Fact]
    public void A_description_over_1024_characters_is_a_problem_on_its_line()
    {
        DefinitionFormatException problem = Should.Throw<DefinitionFormatException>(
            () => AgentParser.Parse(Yaml, "a.md", "---\nname: a\ndescription: " + new string('d', 1025) + "\n---\nBody"));

        (problem.Line, problem.Message).ShouldBe((3, "description is longer than 1,024 characters."));
    }

    [Fact]
    public void A_skill_description_of_1024_characters_loads_and_one_over_is_a_problem()
    {
        SkillParser.Parse(Yaml, "s", "---\nname: s\ndescription: " + new string('d', 1024) + "\n---\nBody").Description.Length.ShouldBe(1024);
        Should.Throw<DefinitionFormatException>(() => SkillParser.Parse(Yaml, "s", "---\nname: s\ndescription: " + new string('d', 1025) + "\n---\nBody"))
            .Line.ShouldBe(3);
    }

    [Theory]
    [InlineData("name: a\ndescription: d\n", 1, "does not start with front matter")]
    [InlineData("---\nname: a\ndescription: d\nBody", 1, "no closing line")]
    [InlineData("---\nname: a\ndescription: [unclosed\n---\nBody", 3, "not valid YAML")]
    [InlineData("---\n- a\n---\nBody", 2, "not a set of keys")]
    [InlineData("---\ndescription: d\n---\nBody", 1, "has no name")]
    [InlineData("---\nname: b\ndescription: d\n---\nBody", 2, "not the file's name, a")]
    [InlineData("---\nname: A\ndescription: d\n---\nBody", 2, "not lower-case")]
    [InlineData("---\ndescription: d\n\nname: b\n---\nBody", 4, "not the file's name, a")]
    [InlineData("---\ndescription: d\nname: A\n---\nBody", 3, "not lower-case")]
    [InlineData("---\nname: a\n---\nBody", 1, "has no description")]
    [InlineData("---\nname: a\ndescription: d\ntools: [Read, Bash, Fetch]\n---\nBody", 4, "tools names Fetch")]
    [InlineData("---\nname: a\ndescription: d\ntools:\n  - Read\n  - Read\n---\nBody", 6, "names Read twice")]
    [InlineData("---\nname: a\ndescription: d\ntools: Read\n---\nBody", 4, "tools is not a list")]
    [InlineData("---\nname: a\ndescription: d\nskills: [Bad_Name]\n---\nBody", 4, "not a skill name")]
    [InlineData("---\nname: a\ndescription: d\nmodle: sonnet\n---\nBody", 4, "Unknown key modle")]
    [InlineData("---\nname: a\ndescription: d\n---\n\n", null, "no instructions")]
    public void A_problem_names_its_line(string text, int? line, string reason)
    {
        DefinitionFormatException problem = Should.Throw<DefinitionFormatException>(() => AgentParser.Parse(Yaml, "a.md", text));

        problem.Line.ShouldBe(line);
        problem.Message.ShouldContain(reason);
    }

    [Fact]
    public void A_key_twice_is_a_problem()
    {
        Should.Throw<DefinitionFormatException>(() => AgentParser.Parse(Yaml, "a.md", "---\nname: a\nname: a\ndescription: d\n---\nBody"))
            .Message.ShouldContain("more than once");
    }

    [Fact]
    public void A_skill_folder_name_must_match()
    {
        SkillParser.Parse(Yaml, "ci-local", "---\nname: ci-local\ndescription: d\n---\nSkill").Body.ShouldBe("Skill");
        Should.Throw<DefinitionFormatException>(() => SkillParser.Parse(Yaml, "other", "---\nname: ci-local\ndescription: d\n---\n"))
            .Message.ShouldContain("not the folder's name");
    }

    [Fact]
    public void A_skill_name_problem_names_the_name_line()
    {
        // Review 0001, 3a m-3: the line is the name's, not always line 2.
        Should.Throw<DefinitionFormatException>(() => SkillParser.Parse(Yaml, "other", "---\ndescription: d\nname: ci-local\n---\n"))
            .Line.ShouldBe(3);
    }
}
