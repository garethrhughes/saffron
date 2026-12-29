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
    Task<ProjectSettings?> SetCommandAsync(string projectId, string name, string line, CancellationToken cancellationToken);

    /// <summary>Takes the user's own line away: the next source by ADR 0074's order comes back, accepted or not as it was.</summary>
    Task<ProjectSettings?> ClearCommandAsync(string projectId, string name, CancellationToken cancellationToken);

    /// <summary>Looks at the project's files again and replaces only what Saffron detected.</summary>
    Task<ProjectSettings?> DetectAgainAsync(string projectId, CancellationToken cancellationToken);

    /// <summary>Forgets that the user accepted the project's commands file and an agent's commands: the next thread asks again.</summary>
    Task<ProjectSettings?> WithdrawAcceptanceAsync(string projectId, CancellationToken cancellationToken);

    /// <summary>Where a new thread of the project runs unless the user chooses otherwise: a new worktree or the checkout.</summary>
    Task<ProjectSettings?> SetNewThreadsInAsync(string projectId, WorkspaceKind kind, CancellationToken cancellationToken);
}

/// <param name="Commands">One for each name that has a command, by ADR 0074's order: the one the next thread would use.</param>
/// <param name="NewThreadsIn">Where a new thread runs at first: <see cref="WorkspaceKind.Worktree"/> or <see cref="WorkspaceKind.Checkout"/>.</param>
/// <param name="FileProblem">Why the project's commands file can't be used, hidden characters replaced; null when it can, or there is none.</param>
/// <param name="HasAcceptance">The user once accepted this project's commands file or an agent's commands.</param>
/// <param name="Problem">Why the last change was refused; null otherwise.</param>
public sealed record ProjectSettings(
    string ProjectId, IReadOnlyList<ProjectCommandRow> Commands, WorkspaceKind NewThreadsIn, string? FileProblem, bool HasAcceptance, string? Problem = null)
{
    /// <summary>False when git says that the folder is no repository, where New worktree can't be chosen (DQ-502). True when that couldn't be told.</summary>
    public bool IsRepository { get; init; } = true;

    /// <summary>The user set this project's review rule: it isn't the default.</summary>
    public bool HasReviewRule { get; init; }

    /// <summary>The user once accepted this project's connections file.</summary>
    public bool HasAcceptedConnections { get; init; }
}

/// <param name="Line">Its one line, hidden characters replaced: to be shown, never to be run.</param>
/// <param name="IsAccepted">False for a file's or an agent's command that waits for the user's answer at a thread's start.</param>
public sealed record ProjectCommandRow(string Name, string Line, ProjectCommandOrigin Origin, bool IsAccepted);
