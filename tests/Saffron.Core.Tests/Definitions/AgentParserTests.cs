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

    [Theory]
    [InlineData("name: a\ndescription: d\n", 1, "does not start with front matter")]
    [InlineData("---\nname: a\ndescription: d\nBody", 1, "no closing line")]
    [InlineData("---\nname: a\ndescription: [unclosed\n---\nBody", 3, "not valid YAML")]
    [InlineData("---\n- a\n---\nBody", 2, "not a set of keys")]
    [InlineData("---\ndescription: d\n---\nBody", 1, "has no name")]
    [InlineData("---\nname: b\ndescription: d\n---\nBody", 2, "not the file's name, a")]
    [InlineData("---\nname: A\ndescription: d\n---\nBody", 2, "not lower-case")]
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
}
