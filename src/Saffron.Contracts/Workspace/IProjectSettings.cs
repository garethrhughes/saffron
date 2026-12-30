using Saffron.Contracts.Threads;

namespace Saffron.Contracts.Workspace;

/// <summary>
/// One project's settings, as Settings, Projects shows and changes them (feature 0047, round D; ADR 0074 point 10): its commands and where its new threads run. All of
/// it is Saffron's own store: nothing here writes into the project's folder, runs a command or an agent (git is asked whether it is a repository), or accepts a file or an agent's commands. A thread that has
/// started keeps its copy.
/// </summary>
/// <remarks>Each call answers with the settings as they then are, or null when the project is no longer there. A change that could not be saved throws and changes nothing.</remarks>
public interface IProjectSettings
{
    /// <summary>How long a project's folder has to answer: one on a network drive that is gone may never do.</summary>
    static readonly TimeSpan FolderLimit = TimeSpan.FromSeconds(5);

    Task<ProjectSettings?> ReadAsync(string projectId, CancellationToken cancellationToken);

    /// <summary>
    /// The user's own line for <paramref name="name"/>, used in place of any other of that name from the next thread on. A line that is empty, longer than one line, too
    /// long, or holds a character that can't be seen is refused, with <see cref="ProjectSettings.Problem"/>, and changes nothing.
    /// </summary>
    /// <param name="folder">The <see cref="ProjectPartRow.Folder"/> it belongs to; empty for the top folder.</param>
    Task<ProjectSettings?> SetCommandAsync(string projectId, string folder, string name, string line, CancellationToken cancellationToken);

    /// <summary>Takes the user's own line away: the next source by ADR 0074's order comes back, accepted or not as it was.</summary>
    Task<ProjectSettings?> ClearCommandAsync(string projectId, string folder, string name, CancellationToken cancellationToken);

    /// <summary>
    /// Leaves one of the project's parts out of the check, or takes it back, for the threads that start after (feature 0051, AC-24). Only the user's press calls it.
    /// </summary>
    Task<ProjectSettings?> SetPartLeftOutAsync(string projectId, string folder, bool leftOut, CancellationToken cancellationToken);

    /// <summary>Looks at the project's files again and replaces only what Saffron detected.</summary>
    Task<ProjectSettings?> DetectAgainAsync(string projectId, CancellationToken cancellationToken);

    /// <summary>Forgets that the user accepted the project's commands file and an agent's commands: the next thread asks again.</summary>
    Task<ProjectSettings?> WithdrawAcceptanceAsync(string projectId, CancellationToken cancellationToken);

    /// <summary>Where a new thread of the project runs unless the user chooses otherwise: a new worktree or the checkout.</summary>
    Task<ProjectSettings?> SetNewThreadsInAsync(string projectId, WorkspaceKind kind, CancellationToken cancellationToken);
}

/// <param name="Commands">One for each name that has a command, in each part, by ADR 0074's order: the one the next thread would use.</param>
/// <param name="NewThreadsIn">Where a new thread runs at first: <see cref="WorkspaceKind.Worktree"/> or <see cref="WorkspaceKind.Checkout"/>.</param>
/// <param name="FileProblem">Why the project's commands file can't be used, hidden characters replaced; null when it can, or there is none.</param>
/// <param name="HasAcceptance">The user once accepted this project's commands file or an agent's commands.</param>
/// <param name="Problem">Why the last change was refused; null otherwise.</param>
public sealed record ProjectSettings(
    string ProjectId, IReadOnlyList<ProjectCommandRow> Commands, WorkspaceKind NewThreadsIn, string? FileProblem, bool HasAcceptance, string? Problem = null)
{
    /// <summary>The project's parts in their order (feature 0051, AC-24); none when they were never looked for.</summary>
    public IReadOnlyList<ProjectPartRow> Parts { get; init; } = [];

    public ProjectPartsNotes Notes { get; init; } = ProjectPartsNotes.None;

    /// <summary>False when git says that the folder is no repository, where New worktree can't be chosen (DQ-502). True when that couldn't be told.</summary>
    public bool IsRepository { get; init; } = true;
}

/// <summary>A folder of the project with project files of its own (feature 0051, AC-24).</summary>
/// <param name="Folder">As it is, to say which part a change is for: never drawn. Empty for the top folder.</param>
/// <param name="Shown">To be drawn: on one line, each character that can't be seen as its code, with '/' at its end. Empty for the top folder.</param>
/// <param name="Kind">".NET", "Node"; empty when there is none to name.</param>
public sealed record ProjectPartRow(string Folder, string Shown, string Kind, bool IsLeftOut);

/// <summary>Why the folders below the top one were not looked through; <see cref="None"/> when they were.</summary>
public enum PartsNotLookedFor
{
    None,
    TooManyFiles,
    TookTooLong,
    CouldNotList,
}

/// <summary>What Saffron didn't take when it looked for a project's parts (feature 0051, AC-2 to AC-5): counts, and the folders not known to be covered.</summary>
/// <param name="PastCap">Folders with project files past the most Saffron takes.</param>
/// <param name="TooDeep">Folders with project files too far down.</param>
/// <param name="Skipped">Folders with project files inside a folder Saffron skips.</param>
/// <param name="NotText">File names that aren't valid text.</param>
/// <param name="KeptFromBefore">The look at a thread's start failed or took too long, so it took the parts found before.</param>
public sealed record ProjectPartsNotes(PartsNotLookedFor NotLookedFor, int PastCap, int TooDeep, int Skipped, int NotText, bool KeptFromBefore)
{
    /// <summary>Folders with project files in the last commit that aren't on the disk now, or are behind a link.</summary>
    public int NotThere { get; init; }

    /// <summary>Folders with project files that are there and couldn't be read.</summary>
    public int Unread { get; init; }

    public static ProjectPartsNotes None { get; } = new(PartsNotLookedFor.None, 0, 0, 0, 0, KeptFromBefore: false);

    /// <summary>The folders a part's workspace names, whose tests Saffron can't tell its check runs, for each such part.</summary>
    public IReadOnlyList<NotKnownCovered> NotKnown { get; init; } = [];
}

/// <param name="Folders">To be drawn in a sentence, as <see cref="ProjectPartRow.Shown"/> and in quotes where a name could be read as something else: the first few.</param>
/// <param name="More">How many others there are.</param>
/// <param name="Of">The part's, in the same way; empty for the top folder.</param>
public sealed record NotKnownCovered(IReadOnlyList<string> Folders, int More, string Of)
{
    /// <summary>They have Python tests below a part that runs pytest; otherwise they are members of the part's workspace.</summary>
    public bool IsBelowPytest { get; init; }
}

/// <param name="Line">Its one line, hidden characters replaced: to be shown, never to be run.</param>
/// <param name="IsAccepted">False for a file's or an agent's command that waits for the user's answer at a thread's start.</param>
public sealed record ProjectCommandRow(string Name, string Line, ProjectCommandOrigin Origin, bool IsAccepted)
{
    /// <summary>The <see cref="ProjectPartRow.Folder"/> it belongs to; empty for the top folder.</summary>
    public string Folder { get; init; } = string.Empty;
}
