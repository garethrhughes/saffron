namespace Saffron.Core.Definitions;

/// <summary>
/// Which root a definition came from (feature 0007, section 2): the project's <c>.saffron/</c>, the home one, or Saffron's
/// own read-only root shipped with the app, listed last (feature 0016, section 9).
/// </summary>
public enum DefinitionRootKind
{
    Project,
    Home,
    Saffron,
}

/// <summary>A folder definitions are read from: a project's <c>.saffron/</c> or <c>~/.saffron/</c> (the channel's).</summary>
public sealed record DefinitionRoot(DefinitionRootKind Kind, string Path)
{
    /// <summary>
    /// For a project's root: the commands Saffron keeps for the project in its own store (feature 0034, AC-3), which a
    /// workflow's project commands are read from after the project's own file. Null reads only the file.
    /// </summary>
    public Projects.StoredProjectCommands? StoredCommands { get; init; }
}

/// <summary>Why a definition cannot be used: the file, the line when there is one, and one line of reason (AC-7).</summary>
public sealed record DefinitionProblem(string File, int? Line, string Reason)
{
    /// <summary>The file, with each hidden character drawn as U+FFFD: a file name is the folder owner's to choose (infosec L-1, feature 0015).</summary>
    public string File { get; init; } = Text.HiddenCharacters.Replace(File);

    /// <summary>
    /// Why, with each hidden character drawn as U+FFFD: a reason can echo the file's text (a model's name, a tool's), and a
    /// direction mark in it would reorder the sentence (review of the 0001 fixes, item 8; infosec L-4).
    /// </summary>
    public string Reason { get; init; } = Text.HiddenCharacters.Replace(Reason);

    public override string ToString() => Line is int line ? $"{File}, line {line}: {Reason}" : $"{File}: {Reason}";
}

/// <summary>
/// An agent file as parsed (feature 0007, section 1.2). <see cref="Tools"/> are Saffron's tool names; an empty list is
/// no tools (D-4, the owner's). <see cref="ReservedKeys"/> are keys a later slice uses: the file loads, with a notice.
/// </summary>
public sealed record AgentDefinition(
    string Name,
    string Description,
    string? Model,
    IReadOnlyList<string> Tools,
    IReadOnlyList<string> Skills,
    ReturnsDeclaration Returns,
    string Instructions,
    IReadOnlyList<string> ReservedKeys)
{
    /// <summary>The line of <c>model:</c>, for a problem with it; null when there is none.</summary>
    public int? ModelLine { get; init; }

    /// <summary>The line of <c>tools:</c>'s value, for a problem with the list as a whole; null when there is none.</summary>
    public int? ToolsLine { get; init; }

    /// <summary>The line of <c>skills:</c>'s value, for a problem with the list as a whole; null when there is none.</summary>
    public int? SkillsLine { get; init; }

    /// <summary>Each of <see cref="Skills"/>' own lines, in order (review 0001, 3a m-4); empty for an agent made in code.</summary>
    public IReadOnlyList<int> SkillLines { get; init; } = [];
}

/// <summary>A skill's <c>SKILL.md</c> as parsed (section 1.3).</summary>
/// <param name="AsksBeforeScripts">Safety's "Ask before running its scripts" (feature 0012, section 8): true for <c>scripts: ask</c> or no line, false for <c>scripts: run</c>.</param>
public sealed record SkillDefinition(string Name, string Description, string Body, bool AsksBeforeScripts = true);

/// <summary>One file of a skill: its path inside the skill folder ('/'-separated), its bytes and their SHA-256.</summary>
public sealed record SkillFile(string Path, byte[] Bytes, string Hash);

/// <summary>A skill with every file in its folder, and the hash of its manifest (section 3).</summary>
public sealed record LoadedSkill(SkillDefinition Skill, DefinitionRootKind Root, IReadOnlyList<SkillFile> Files, string ManifestHash);

/// <summary>An agent ready to copy into a thread: the file's bytes and hash, read in the same pass as what was parsed.</summary>
public sealed record LoadedAgent(AgentDefinition Agent, DefinitionRootKind Root, byte[] Bytes, string Hash, IReadOnlyList<LoadedSkill> Skills);

/// <summary>A workflow ready to copy into a thread (feature 0013, section 3): the file's bytes and hash, and each agent it names, loaded.</summary>
/// <param name="Commands">The project's <c>.saffron/commands.yml</c> when a run step names one of its commands (feature 0016, section 6); else null.</param>
public sealed record LoadedWorkflow(
    Workflows.WorkflowDefinition Workflow, DefinitionRootKind Root, byte[] Bytes, string Hash, IReadOnlyList<LoadedAgent> Agents, LoadedCommands? Commands = null)
{
    /// <summary>
    /// The project's effective commands when a run step names one (feature 0034, AC-3): the user's, the file's, an agent's and
    /// the detected, by name; null when it names none.
    /// </summary>
    public Projects.ProjectCommandSet? ProjectCommands { get; init; }

    /// <summary>
    /// Feature 0034, AC-8: the workflow needs the project's check, the project has none, and <c>command-finder</c> may run for
    /// it: a thread started with it runs that step first.
    /// </summary>
    public bool FindsCommands { get; init; }
}

/// <summary>A project's commands file as read (feature 0016, section 6): its bytes and hash, copied into a thread, and its commands by name. Never logged.</summary>
public sealed record LoadedCommands(byte[] Bytes, string Hash, IReadOnlyDictionary<string, string> Commands);

/// <summary>Whether a workflow in the list can be chosen.</summary>
public enum WorkflowListingState
{
    Ready,

    /// <summary>The same file name is in the project's root, which wins.</summary>
    Hidden,

    /// <summary>Valid, and uses a block this build does not run yet (AC-3).</summary>
    NotYet,

    /// <summary>The file, or an agent it names, has a problem (AC-2).</summary>
    Problem,

    /// <summary>It loads, and the start would refuse it whatever the task is (feature 0047, DQ-284).</summary>
    NeverStarts,
}

/// <summary>A workflow as the chip's menu lists it. <see cref="File"/> is its file name without <c>.yml</c>; <see cref="Title"/> its <c>name:</c>, null when it did not parse.</summary>
/// <param name="StepAgents">Each step's agent in order, a repeated agent each time, when it is ready; null otherwise (DQ-124).</param>
/// <param name="StepCount">How many steps it has, when it could be read; 0 otherwise.</param>
public sealed record WorkflowListing(
    string File, DefinitionRootKind Root, string? Title, string? Description, WorkflowListingState State, DefinitionProblem? Problem,
    IReadOnlyList<string>? StepAgents = null, IReadOnlyList<string>? MissingCommands = null, int StepCount = 0);

/// <summary>Whether an agent in the list can be chosen.</summary>
public enum AgentListingState
{
    Ready,

    /// <summary>The same name is in the project's root, which wins (AC-8).</summary>
    Hidden,

    /// <summary>The file, or a skill it carries, has a problem (AC-7).</summary>
    Problem,
}

/// <summary>An agent as the chip's menu lists it. <see cref="Description"/> is null when the file could not be read that far.</summary>
/// <param name="Model">The agent's <c>model:</c>, when it is ready and has one.</param>
/// <param name="Skills">The skills a ready agent carries, each with the root it is found in (feature 0011: "Agents that carry it"); null when none.</param>
public sealed record AgentListing(
    string Name, DefinitionRootKind Root, string? Description, AgentListingState State, DefinitionProblem? Problem, string? Model = null,
    IReadOnlyList<SkillUse>? Skills = null)
{
    /// <summary>A ready agent lists Read, so it can carry a skill (review 0001, 3a m-1).</summary>
    public bool ReadsSkills { get; init; }
}

/// <summary>A skill an agent carries, and the root it was found in (a project's agent finds the project's first).</summary>
public sealed record SkillUse(string Name, DefinitionRootKind Root);

/// <summary>Thrown by the parsers for a file Saffron cannot use. <see cref="Line"/> is the file's line, 1-based, when known.</summary>
public sealed class DefinitionFormatException : Exception
{
    public DefinitionFormatException()
    {
    }

    public DefinitionFormatException(string message)
        : base(message)
    {
    }

    public DefinitionFormatException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    public DefinitionFormatException(int? line, string message)
        : base(message)
    {
        Line = line;
    }

    public DefinitionFormatException(int? line, string message, Exception innerException)
        : base(message, innerException)
    {
        Line = line;
    }

    public int? Line { get; }

    /// <summary>
    /// What an agent may be told of it (feature 0038, AC-8): words with nothing in them from outside the file they are about. Null for a
    /// problem nobody has said that of, which is then told as one sentence that says nothing of why.
    /// </summary>
    public string? Told { get; internal set; }
}
