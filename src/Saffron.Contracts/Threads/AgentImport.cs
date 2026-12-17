namespace Saffron.Contracts.Threads;

/// <summary>Where an import writes (feature 0009, section 6): the project's <c>.saffron/</c>, or the home one.</summary>
public enum ImportTarget
{
    Project,
    EveryProject,
}

/// <summary>Something the preview tells the user before anything is written (feature 0009, section 7).</summary>
public enum ImportNoticeKind
{
    /// <summary>An agent that drives other agents (<c>create-feature</c>, <c>jira-feature</c>): not imported.</summary>
    Orchestrator,

    /// <summary>A source file that cannot be converted; <see cref="ImportNotice.Detail"/> is the reason.</summary>
    Problem,

    /// <summary>A file of the same name is in the target and was changed since an import wrote it: kept.</summary>
    KeptChanged,

    /// <summary>A file of the same name is in the target and no import wrote it: kept.</summary>
    KeptNotImported,

    /// <summary>Tools Saffron does not offer, left out; <see cref="ImportNotice.Detail"/> names them.</summary>
    ToolsLeftOut,

    /// <summary>A model the provider does not list, left out; <see cref="ImportNotice.Detail"/> names it.</summary>
    ModelLeftOut,

    /// <summary>No role in the table: the agent returns only a summary.</summary>
    SummaryOnly,

    /// <summary>The description was longer than 1,024 characters (the Agent Skills standard's limit) and was cut.</summary>
    DescriptionShortened,

    /// <summary>Relative links to files the import does not bring; <see cref="ImportNotice.Detail"/> is the count.</summary>
    LinksNotBrought,

    /// <summary>Tools the source forbids (<c>disallowedTools</c>, or it only plans) are left out; <see cref="ImportNotice.Detail"/> lists them.</summary>
    ToolsNarrowed,

    /// <summary>An agent or skill with lines that conflict with Saffron (section 5); <see cref="ImportNotice.Detail"/> is the count.</summary>
    ConflictingLines,

    /// <summary>A skill's git folder, left out: Saffron never imports or copies one (infosec 3e, M-2).</summary>
    GitFolderLeftOut,

    /// <summary>
    /// The shared skill, left off an agent that has no Read: a skill is read with it, and Read is never added (review of
    /// the 0001 fixes, item 1).
    /// </summary>
    SharedSkillLeftOut,

    /// <summary>
    /// An agent that can write or edit files but has no Read: it is written as it is and does not load until Read is added
    /// to its tools; Saffron never adds Read (feature 0032, ADR 0073).
    /// </summary>
    WritesWithoutRead,
}

/// <param name="Name">The agent or skill the notice is about.</param>
public sealed record ImportNotice(ImportNoticeKind Kind, string Name, string? Detail = null);

public abstract record ImportPreviewResult;

/// <summary>
/// What an import would do. <see cref="From"/> is the chosen folder's own name, never its full path; <see cref="ConflictLines"/>
/// counts the lines that conflict with Saffron (section 5). <see cref="SharedSkill"/> is the skill made from the shared files,
/// when it is among <see cref="Skills"/>. Nothing is written until <c>ImportAsync</c> with <see cref="Id"/>.
/// </summary>
public sealed record ImportPreview(
    string Id, string From, ImportTarget Into, string? ProjectName, IReadOnlyList<string> Agents, IReadOnlyList<string> Skills,
    IReadOnlyList<ImportNotice> Notices, int ConflictLines, string? SharedSkill = null) : ImportPreviewResult
{
    public bool HasAnything => Agents.Count > 0 || Skills.Count > 0;
}

/// <summary>Why an import cannot be previewed or done.</summary>
public enum ImportRefusal
{
    /// <summary>
    /// The folder has no agent and no skill to import; <see cref="ImportRefused.Detail"/> is where Saffron looked: the picked
    /// folder's whole path with the home folder as <c>~</c> (DQ-106), or the package or address a skill came from.
    /// </summary>
    NothingToImport,

    /// <summary>The folder cannot be read (gone, not a folder, a link, over a limit); <see cref="ImportRefused.Detail"/> says which.</summary>
    FolderUnreadable,

    /// <summary>The target <c>.saffron</c>, <c>agents</c> or <c>skills</c> is a link, or cannot be written.</summary>
    TargetUnwritable,

    /// <summary>The source changed between the preview and the import; nothing was written.</summary>
    SourceChanged,

    /// <summary>The preview is no longer held (ten minutes, or a restart).</summary>
    PreviewExpired,

    /// <summary>The folder is Saffron's own <c>.saffron</c> folder: its agents are already Saffron's.</summary>
    AlreadySaffron,
}

public sealed record ImportRefused(ImportRefusal Reason, string? Detail = null) : ImportPreviewResult;

public abstract record ImportResult;

public sealed record ImportDone(IReadOnlyList<string> Agents, IReadOnlyList<string> Skills) : ImportResult;

public sealed record ImportFailed(ImportRefusal Reason, string? Detail = null) : ImportResult;

/// <summary>
/// The import stopped part way: a file could not be written (review 0001, 3c m-2). <see cref="Agents"/> and
/// <see cref="Skills"/> are what was written, and kept; the rest was not.
/// </summary>
public sealed record ImportPartial(IReadOnlyList<string> Agents, IReadOnlyList<string> Skills) : ImportResult;
