namespace Saffron.Contracts.Threads;

/// <summary>An agent file or a skill folder, as the Agents and skills destination lists them (feature 0010).</summary>
public enum DefinitionKind
{
    Agent,
    Skill,
}

/// <summary>One definition: its kind, its name and which root it is in (the project's or the home <c>.saffron/</c>).</summary>
public sealed record DefinitionRef(DefinitionKind Kind, string Name, AgentOrigin Origin);

/// <summary>
/// A row of the destination's side panel. <see cref="Model"/> is an agent's own model, null for the default or a skill;
/// <see cref="Problem"/> is why it cannot be used (a load problem, or hidden by the project's of the same name).
/// <see cref="Hidden"/> is true when that problem is the hiding, which a save does not clear; a load problem a save that
/// loads does clear (review 0001, 3d M1).
/// </summary>
public sealed record DefinitionRow(DefinitionRef Ref, string? Model, string? Problem, bool Hidden = false);

/// <summary>What the destination lists for a place: the project's name (null for the Scratchpad), its agents and skills.</summary>
public sealed record DefinitionCatalog(string? ProjectName, IReadOnlyList<DefinitionRow> Agents, IReadOnlyList<DefinitionRow> Skills);

/// <summary>
/// One file opened in the Markdown view. <see cref="ShownPath"/> is relative to the root's parent (<c>.saffron/agents/developer.md</c>,
/// or <c>~/.saffron/...</c>), never the full path; <see cref="Version"/> is the SHA-256 of the bytes read, which a save
/// must name. <see cref="Problem"/> is why Saffron's parser refuses the text, with its line; null when it loads.
/// <see cref="ProblemLine"/> is that line (1-based), which the editor marks; null when the problem names none.
/// </summary>
/// <param name="File">For a skill, the file's path inside the skill's folder, <c>/</c>-separated (<c>SKILL.md</c>,
/// <c>references/api.md</c>; feature 0011); null for an agent, and read as <c>SKILL.md</c> for a skill.</param>
public sealed record DefinitionDocument(DefinitionRef Ref, string ShownPath, string Text, string Version, string? Problem, string? File = null, int? ProblemLine = null);

/// <summary>Whether a file of a skill opens in the editor (feature 0011): text does; anything else says why it doesn't.</summary>
public enum SkillFileKind
{
    /// <summary>UTF-8 text within the editor's limit: it opens.</summary>
    Text,

    /// <summary>Not text: not UTF-8, or it has a NUL byte.</summary>
    Binary,

    /// <summary>Larger than the editor's limit (256 KiB).</summary>
    TooLarge,

    /// <summary>Never opened: <see cref="SkillFileRow.Reason"/> says which one reason applies (DQ-138).</summary>
    Unreadable,
}

/// <summary>Why an <see cref="SkillFileKind.Unreadable"/> file of a skill never opens: the one reason that applies (DQ-138).</summary>
public enum SkillFileUnreadableReason
{
    /// <summary>The entry is a link.</summary>
    Link,

    /// <summary>A pipe, a device or anything else that is not a regular file.</summary>
    NotRegularFile,

    /// <summary>A subfolder that cannot be read: its row is the folder.</summary>
    FolderUnreadable,

    /// <summary>A name Saffron never opens: a hidden character, a colon, a dot or a space at the end, or too long.</summary>
    Name,

    /// <summary>A regular file whose bytes cannot be read.</summary>
    CannotRead,
}

/// <summary>
/// One file of a skill. <see cref="Path"/> is <c>/</c>-separated inside the skill's folder, with each hidden character drawn
/// as U+FFFD (an <see cref="SkillFileKind.Unreadable"/> file's name may then not be its name on disk). <see cref="Reason"/> is
/// why an unreadable one never opens; null for any other kind.
/// </summary>
public sealed record SkillFileRow(string Path, SkillFileKind Kind, SkillFileUnreadableReason? Reason = null);

/// <summary>
/// A skill's page (feature 0011): its folder as shown (<c>.saffron/skills/caveman/</c>), its files (<c>SKILL.md</c> first,
/// then by path, subfolders included) and the agents of the place that carry it.
/// </summary>
/// <param name="Origin">Where an import brought it from (feature 0012, section 4); null when no import wrote it.</param>
/// <param name="AsksBeforeScripts">Safety's "Ask before running its scripts": its <c>SKILL.md</c>'s <c>scripts:</c> line, ask when absent (section 8).</param>
/// <param name="Scripts">Its files of code, by path, for Safety's sentence; null is none.</param>
/// <param name="CanCarry">The place's agents that load, could carry it and do not: what the Add chip offers (section 7); null is none.</param>
/// <param name="ScriptsUnknown">Its files could not all be read, so whether it has code is not known (review 0001, 3e step 2 m-3); <paramref name="Scripts"/> is then null.</param>
/// <param name="NoRead">The place's agents that load and would be offered by the Add chip but have no Read in their tools, so cannot carry a skill (DQ-118); null is none.</param>
public sealed record SkillFolder(
    DefinitionRef Ref, string ShownPath, IReadOnlyList<SkillFileRow> Files, IReadOnlyList<string> CarriedBy, SkillOrigin? Origin = null,
    bool AsksBeforeScripts = true, IReadOnlyList<string>? Scripts = null, IReadOnlyList<string>? CanCarry = null, bool ScriptsUnknown = false,
    IReadOnlyList<string>? NoRead = null);

/// <summary>What a skill was imported from (feature 0012, section 4).</summary>
public enum SkillSourceKind
{
    Folder,
    File,
    Git,
}

/// <summary>
/// Where an import brought a skill from: a folder or a package file (<see cref="Source"/> with the home folder as <c>~</c>), or
/// a Git address (without <c>https://</c>) with the folder inside the repository and the commit fetched. Hidden characters
/// are drawn as U+FFFD.
/// </summary>
/// <param name="CanImportAgain">Import again is offered: the record names a source that can be read as this one skill.</param>
public sealed record SkillOrigin(SkillSourceKind Kind, string Source, string? Folder, string? Commit, bool CanImportAgain);

/// <summary>What Export did (feature 0012, section 5): <see cref="Shown"/> is the file written, with the home folder as <c>~</c>; or why nothing was.</summary>
public sealed record SkillExportResult(bool Exported, string? Shown, string? Problem);

public abstract record DefinitionSaveResult;

/// <summary>Written. <see cref="Ref"/> names the file now (an agent renamed by its <c>name:</c>), <see cref="Version"/> its new hash.</summary>
public sealed record DefinitionSaved(DefinitionRef Ref, string Version) : DefinitionSaveResult;

public enum DefinitionSaveRefusal
{
    /// <summary>Saffron's parser refuses the text; <see cref="DefinitionNotSaved.Detail"/> is the reason, <see cref="DefinitionNotSaved.Line"/> its line.</summary>
    Problem,

    /// <summary>The file changed on disk since it was opened.</summary>
    ChangedOnDisk,

    /// <summary>The new name is already a file.</summary>
    NameTaken,

    /// <summary>The root, its folder or the file is a link, or cannot be written.</summary>
    Unwritable,

    /// <summary>The file is no longer there.</summary>
    Gone,
}

/// <summary>Nothing was written. <see cref="Line"/> is the line of the text a <see cref="DefinitionSaveRefusal.Problem"/> is on, when it has one (DQ-88).</summary>
public sealed record DefinitionNotSaved(DefinitionSaveRefusal Reason, string? Detail = null, int? Line = null) : DefinitionSaveResult;
