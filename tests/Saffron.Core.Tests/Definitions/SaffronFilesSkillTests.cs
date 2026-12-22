using System.Text.RegularExpressions;
using Saffron.Core.Definitions;
using Saffron.Core.Projects;
using Saffron.Core.Workflows;
using Saffron.Yaml;
using Shouldly;
using Xunit;

namespace Saffron.Core.Tests.Definitions;

/// <summary>
/// Feature 0038, AC-1 (ADR 0082, point 1): what the shipped <c>saffron-files</c> skill says of keys, limits, folders and names is
/// what the loaders do. These fail when the code moves on and the skill does not. Its snippets: <c>SkillSnippetTests</c> (Saffron.Engine.Tests).
/// </summary>
public sealed partial class SaffronFilesSkillTests
{
    private const string Agent = "---\nname: a\ndescription: A.\n{0}---\n\nDo it.\n";

    private static readonly YamlDotNetReader Yaml = new();

    /// <summary>The skill as the build ships it, each run of white space one space.</summary>
    private static string Words => Space().Replace(Text, " ");

    private static string Text => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "defaults", "skills", "saffron-files", "SKILL.md")).ReplaceLineEndings("\n");

    [Fact]
    public void It_names_every_tool_an_agent_may_list_and_the_keys_no_build_uses_yet()
    {
        Words.ShouldContain(string.Join(", ", AgentParser.KnownTools.Select(tool => $"`{tool}`")));
        Words.ShouldContain(string.Join(", ", AgentParser.ReservedKeys.Select(key => $"`{key}`")));
    }

    [Fact]
    public void Every_key_it_lists_for_an_agent_or_a_skill_is_one_the_parser_accepts()
    {
        Dictionary<string, string> agent = new(StringComparer.Ordinal)
        {
            ["name"] = string.Empty,
            ["description"] = string.Empty,
            ["model"] = "model: m\n",
            ["tools"] = "tools: [Read]\n",
            ["skills"] = "skills: [s]\n",
            ["returns"] = "returns:\n  summary: { type: text }\n",
        };
        Keys("## Agents").ShouldBe(agent.Keys);
        foreach (string lines in agent.Values)
        {
            AgentParser.Parse(Yaml, "a.md", Agent.Replace("{0}", lines, StringComparison.Ordinal)).Name.ShouldBe("a");
        }

        Keys("## Skills").ShouldBe(["name", "description", SkillParser.ScriptsKey]);
    }

    [Fact]
    public void Its_limits_are_the_codes()
    {
        Words.ShouldSatisfyAllConditions(
            words => words.ShouldContain($"at most {AgentParser.MaxDescriptionLength:N0} characters"),
            words => words.ShouldContain($"An agent file is at most {DefinitionStore.MaxAgentBytes / 1024} KiB"),
            words => words.ShouldContain($"at most {DefinitionStore.MaxSkillFiles} files, {DefinitionStore.MaxSkillBytes / (1024 * 1024)} MiB together, and at most {DefinitionStore.MaxSkillFolders} folders, in folders at most {DefinitionStore.MaxSkillDepth} deep"),
            words => words.ShouldContain($"at most {CommandsFile.MaxCommands} commands, each at most {CommandsFile.MaxCommandLength:N0} characters, and {CommandsFile.MaxBytes / 1024} KiB in all"),
            words => words.ShouldContain("up to 32 skills"));
        AgentParser.Parse(Yaml, "a.md", WithSkills(32)).Skills.Count.ShouldBe(32);
        Should.Throw<DefinitionFormatException>(() => AgentParser.Parse(Yaml, "a.md", WithSkills(33)));

        static string WithSkills(int count) => Agent.Replace("{0}", $"skills: [{string.Join(", ", Enumerable.Range(1, count).Select(index => $"s{index}"))}]\n", StringComparison.Ordinal);
    }

    [Fact]
    public void It_names_the_commands_Saffron_finds_itself()
    {
        Words.ShouldContain($"`{CommandDetection.Install}`, `{CommandDetection.Build}`, `{CommandDetection.Lint}`, `{CommandDetection.Test}` and `{CommandDetection.Check}`");
    }

    /// <summary>The key each item of a section's first list starts with.</summary>
    private static List<string> Keys(string heading)
    {
        string section = Text[Text.IndexOf(heading + "\n", StringComparison.Ordinal)..];
        int end = section.IndexOf("\n## ", 1, StringComparison.Ordinal);
        return [.. ListedKey().Matches(end < 0 ? section : section[..end]).Select(match => match.Groups[1].Value)];
    }

    [GeneratedRegex("^- `([a-z]+)`:", RegexOptions.Multiline | RegexOptions.CultureInvariant)]
    private static partial Regex ListedKey();

    [GeneratedRegex(@"\s+", RegexOptions.CultureInvariant)]
    private static partial Regex Space();
}
