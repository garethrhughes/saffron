using Saffron.Core.Providers;

namespace Saffron.Core.Definitions;

/// <summary>Reads an agent file (feature 0007, section 1.2). Pure: the store reads the bytes.</summary>
public static class AgentParser
{
    /// <summary>The Agent Skills standard's limit, for agents and skills (500 until 2026-12-07; ADR 0049).</summary>
    public const int MaxDescriptionLength = 1024;

    /// <summary>Keys a later slice uses (section 1.2): a file that has one loads, and the key is not used yet.</summary>
    public static IReadOnlyList<string> ReservedKeys { get; } = ["allow", "connections", "provider"];

    /// <summary>Saffron's tool names an agent may list: Core's full set (<see cref="ScratchpadPolicy.Tools"/>).</summary>
    public static IReadOnlyList<string> KnownTools => ScratchpadPolicy.Tools;

    /// <summary>Parses <paramref name="text"/>, the file <c>&lt;name&gt;.md</c>. Throws <see cref="DefinitionFormatException"/>.</summary>
    public static AgentDefinition Parse(IYamlReader reader, string fileName, string text)
    {
        ArgumentNullException.ThrowIfNull(fileName);
        FrontMatter front = FrontMatter.Parse(reader, text);
        string name = front.RequiredText("name", 64);
        CheckName(name, front.LineOf("name"), Path.GetFileNameWithoutExtension(fileName), "file");
        string description = front.RequiredText("description", MaxDescriptionLength);
        string? model = front.OptionalText("model", 64);
        IReadOnlyList<string> tools = front.OptionalNames("tools", KnownTools.Count, tool =>
            KnownTools.Contains(tool, StringComparer.Ordinal) ? null : $"tools names {tool}, which is not one of {string.Join(", ", KnownTools)}.");
        IReadOnlyList<string> skills = front.OptionalNames("skills", 32, skill =>
            FrontMatter.NamePattern().IsMatch(skill) ? null : $"skills names {skill}, which is not a skill name.");

        YamlMap? returns = front.OptionalMapping("returns");
        ReturnsDeclaration declaration = returns is null ? ReturnsDeclaration.Default : ReturnsDeclaration.Parse(returns);
        List<string> reserved = [.. ReservedKeys.Where(front.Reserve)];
        front.RefuseUnknownKeys();
        if (string.IsNullOrWhiteSpace(front.Body))
        {
            throw new DefinitionFormatException(null, "The file has no instructions after the front matter.");
        }

        return new AgentDefinition(name, description, model, tools, skills, declaration, front.Body, reserved)
        {
            ModelLine = front.LineOf("model"),
            ToolsLine = front.LineOf("tools"),
            SkillsLine = front.LineOf("skills"),
            SkillLines = front.Value("skills") is YamlList listed ? [.. listed.Items.Select(FrontMatter.FileLine)] : [],
        };
    }

    /// <summary>The tool an agent reads its skills with (review 0001, 3a m-1).</summary>
    public const string ReadTool = "Read";

    /// <summary>Whether an agent with <paramref name="tools"/> can read a skill: it lists Read.</summary>
    public static bool CanReadSkills(IEnumerable<string> tools) => tools.Contains(ReadTool, StringComparer.Ordinal);

    /// <summary>
    /// Refuses an agent that lists skills but not Read (review 0001, 3a m-1): it would be told of a <c>SKILL.md</c> it
    /// cannot reach. The store's load and the import's self-check (feature 0009, AC-2) share it. Throws
    /// <see cref="DefinitionFormatException"/> on the skills line.
    /// </summary>
    public static void CheckSkillsReadable(AgentDefinition agent)
    {
        ArgumentNullException.ThrowIfNull(agent);
        if (agent.Skills.Count > 0 && !CanReadSkills(agent.Tools))
        {
            throw new DefinitionFormatException(agent.SkillsLine, "Add Read to tools: the agent needs it to read its skills.");
        }
    }

    /// <summary>The tools that write or edit files: each needs Read beside it (feature 0032, D-1: Edit cannot work without reading).</summary>
    public static IReadOnlyList<string> WritingTools { get; } = ["Write", "Edit"];

    /// <summary>What an agent that writes or edits without Read is told (feature 0032, AC-1).</summary>
    public const string WritesWithoutReadReason = "An agent that can write or edit files needs Read too: add Read to tools.";

    /// <summary>Whether an agent with <paramref name="tools"/> can write or edit files but not read them (feature 0032, ADR 0073).</summary>
    public static bool WritesWithoutRead(IReadOnlyCollection<string> tools)
    {
        ArgumentNullException.ThrowIfNull(tools);
        return !CanReadSkills(tools) && tools.Any(tool => WritingTools.Contains(tool, StringComparer.Ordinal));
    }

    /// <summary>
    /// Refuses an agent that lists Write or Edit but not Read (feature 0032, AC-1; ADR 0073): a CLI may refuse its writes, and
    /// an agent that writes blind cannot check what it wrote. Beside <see cref="CheckSkillsReadable"/>; the store's load uses
    /// both, so the chip, Agents and skills, the skills manager's Add and a workflow's step all honour it. Saffron never adds
    /// Read. Throws <see cref="DefinitionFormatException"/> on the tools line.
    /// </summary>
    public static void CheckWritesReadable(AgentDefinition agent)
    {
        ArgumentNullException.ThrowIfNull(agent);
        if (WritesWithoutRead([.. agent.Tools]))
        {
            throw new DefinitionFormatException(agent.ToolsLine, WritesWithoutReadReason);
        }
    }

    /// <param name="line">The name's line in the file (review 0001, 3a m-3).</param>
    internal static void CheckName(string name, int? line, string expected, string what)
    {
        if (!FrontMatter.NamePattern().IsMatch(name))
        {
            throw new DefinitionFormatException(line, $"The name {name} is not lower-case letters, digits and hyphens.");
        }

        if (!string.Equals(name, expected, StringComparison.Ordinal))
        {
            throw new DefinitionFormatException(line, $"The name {name} is not the {what}'s name, {expected}.");
        }
    }
}

/// <summary>Reads a skill's <c>SKILL.md</c> (feature 0007, section 1.3).</summary>
public static class SkillParser
{
    public const string FileName = "SKILL.md";

    /// <summary>Safety's line (feature 0012, section 8): <c>scripts: ask</c>, the default, or <c>scripts: run</c>.</summary>
    public const string ScriptsKey = "scripts";

    public const string ScriptsAsk = "ask";

    public const string ScriptsRun = "run";

    /// <summary>Parses the <c>SKILL.md</c> of the folder <paramref name="folderName"/>. Throws <see cref="DefinitionFormatException"/>.</summary>
    public static SkillDefinition Parse(IYamlReader reader, string folderName, string text)
    {
        FrontMatter front = FrontMatter.Parse(reader, text);
        string name = front.RequiredText("name", 64);
        AgentParser.CheckName(name, front.LineOf("name"), folderName, "folder");
        string description = front.RequiredText("description", AgentParser.MaxDescriptionLength);
        bool asks = true;
        if (front.Value(ScriptsKey) is { } scripts)
        {
            asks = FrontMatter.Text(scripts, ScriptsKey, 8) switch
            {
                ScriptsAsk => true,
                ScriptsRun => false,
                _ => throw new DefinitionFormatException(FrontMatter.FileLine(scripts), $"{ScriptsKey} is {ScriptsAsk} or {ScriptsRun}."),
            };
        }

        front.RefuseUnknownKeys();
        return new SkillDefinition(name, description, front.Body, asks);
    }
}
