using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;
using System.Text;
using Saffron.Core.Definitions;
using Saffron.Core.Storage;
using Saffron.Core.Workflows;

namespace Saffron.Core.Projects;

/// <summary>Where a project command came from (feature 0034, ADR 0074 points 5 and 8).</summary>
public enum ProjectCommandSource
{
    /// <summary>Saffron found it from the project's marker files: Saffron's own text.</summary>
    Detected,

    /// <summary>An agent named it (<c>command-finder</c>, feature 0034 AC-8).</summary>
    Agent,

    /// <summary>The project's own <c>.saffron/commands.yml</c>.</summary>
    Repository,

    /// <summary>The user's own override (ADR 0074 point 10).</summary>
    User,
}

/// <summary>
/// A row of <c>project_command</c> (feature 0034, Storage): kept in Saffron's own store, never in the project. Its source is
/// <see cref="ProjectCommandSource.Detected"/>, <see cref="ProjectCommandSource.Agent"/> or <see cref="ProjectCommandSource.User"/>.
/// Internal: a line is never logged.
/// </summary>
public sealed record StoredProjectCommand(string Name, string Line, ProjectCommandSource Source);

/// <summary>A row of <c>project_commands_state</c>; every field null when the project has none yet.</summary>
/// <param name="Fingerprint">The marker files' fingerprint the detected rows were found under; null: detect at the next thread's start.</param>
/// <param name="AcceptedFileSha256">The SHA-256 of the <c>.saffron/commands.yml</c> content the user accepted for this project.</param>
/// <param name="AcceptedAgentSha256">The <see cref="ProjectCommandSets.AgentSetSha256"/> of the agent-named set the user accepted.</param>
public sealed record ProjectCommandsState(string? Fingerprint, DateTimeOffset? DetectedAt, string? AcceptedFileSha256, string? AcceptedAgentSha256)
{
    public static ProjectCommandsState None { get; } = new(null, null, null, null);
}

/// <summary>A project's stored commands and their state, as <see cref="IThreadStore.ReadProjectCommandsAsync"/> reads them.</summary>
public sealed record StoredProjectCommands(IReadOnlyList<StoredProjectCommand> Commands, ProjectCommandsState State)
{
    public static StoredProjectCommands None { get; } = new([], ProjectCommandsState.None);
}

/// <summary>
/// One command of a thread's copy (feature 0034, AC-4; ADR 0074 point 8): its name, its one line, where it came from, and
/// whether it was accepted when the thread started. Internal: a line is never logged.
/// </summary>
public sealed record ProjectCommand(string Name, string Line, ProjectCommandSource Source, bool Accepted);

/// <summary>
/// A thread's project commands as it took them at its start (feature 0034, AC-3 and AC-4): the effective set by name, each
/// with its source and acceptance, and the repository's file as it was copied. A thread never reads the project's store or
/// file again.
/// </summary>
public sealed class ProjectCommandSet
{
    private readonly Dictionary<string, ProjectCommand> _byName;

    public ProjectCommandSet(IReadOnlyList<ProjectCommand> commands, DefinitionFileCopy? repositoryFile = null)
    {
        ArgumentNullException.ThrowIfNull(commands);
        All = commands;
        RepositoryFile = repositoryFile;
        _byName = new Dictionary<string, ProjectCommand>(StringComparer.Ordinal);
        foreach (ProjectCommand command in commands)
        {
            _byName.TryAdd(command.Name, command);
        }

        OrderedDictionary<string, string> lines = new(StringComparer.Ordinal);
        OrderedDictionary<string, string> listed = new(StringComparer.Ordinal);
        List<ProjectCommand> toAccept = [];
        foreach (ProjectCommand command in _byName.Values)
        {
            lines.Add(command.Name, command.Line);
            if (IsListed(command))
            {
                listed.Add(command.Name, command.Line);
            }
            else
            {
                toAccept.Add(command);
            }
        }

        Lines = lines;
        Listed = listed;
        ToAccept = toAccept;
    }

    /// <summary>No commands: a Scratchpad thread's, or a project with none.</summary>
    public static ProjectCommandSet Empty { get; } = new([]);

    /// <summary>Every command, in order: the repository file's names in its order, then the stored ones.</summary>
    public IReadOnlyList<ProjectCommand> All { get; }

    /// <summary>Each name's line, whatever its source: what <c>project.commands.&lt;name&gt;</c> runs.</summary>
    public IReadOnlyDictionary<string, string> Lines { get; }

    /// <summary>
    /// Feature 0034, AC-5 and AC-6 (ADR 0074 point 7): each name whose command can be listed to agents and offered Allow for
    /// this thread: a detected or the user's command, or the repository file's or an agent's once accepted.
    /// </summary>
    public IReadOnlyDictionary<string, string> Listed { get; }

    /// <summary>Feature 0034, AC-7: the repository file's and an agent's commands not accepted, which the acceptance card lists.</summary>
    public IReadOnlyList<ProjectCommand> ToAccept { get; }

    /// <summary>
    /// The <see cref="ProjectCommandSets.AgentSetSha256"/> of every usable agent-named command the start read, overridden or
    /// not: what Accept stores, as <see cref="ProjectCommandSets.Effective"/> compares it. Null when there were none.
    /// </summary>
    public string? AgentSetHash { get; init; }

    /// <summary>Whether <paramref name="command"/> is listed and can be allowed for a thread (AC-5, AC-6).</summary>
    public static bool IsListed(ProjectCommand command)
    {
        ArgumentNullException.ThrowIfNull(command);
        return command.Accepted || command.Source is ProjectCommandSource.Detected or ProjectCommandSource.User;
    }

    /// <summary>AC-7: this set with the repository file's and the agent's commands accepted, the rest as they were.</summary>
    public ProjectCommandSet Accepted() =>
        new([.. All.Select(command => command.Source is ProjectCommandSource.Repository or ProjectCommandSource.Agent ? command with { Accepted = true } : command)], RepositoryFile)
        {
            AgentSetHash = AgentSetHash,
        };

    /// <summary>The project's <c>.saffron/commands.yml</c> as the thread copied it (its bytes and SHA-256), or null when it had none.</summary>
    public DefinitionFileCopy? RepositoryFile { get; }

    public ProjectCommand? Find(string name) => _byName.GetValueOrDefault(name);
}

/// <summary>
/// Feature 0034, AC-7: the content the acceptance card asks to accept for its project: the commands file's SHA-256 and the
/// agent-named set's, each null when that part is not asked about.
/// </summary>
public sealed record CommandsAsked(string? FileSha256, string? AgentSha256);

/// <summary>Feature 0034: the effective set by precedence, the rules every stored line must meet, and the agent-named set's hash.</summary>
public static class ProjectCommandSets
{
    /// <summary>
    /// Whether a stored or detected command can be used: a name as <c>commands.yml</c> allows, and one line of text, not empty,
    /// at most <see cref="CommandsFile.MaxCommandLength"/> characters (<see cref="CommandsFile"/>'s rules). Anything else is
    /// dropped, never trusted.
    /// </summary>
    public static bool IsUsable([NotNullWhen(true)] string? name, [NotNullWhen(true)] string? line) =>
        name is not null && References.StepIdPattern().IsMatch(name)
        && !string.IsNullOrWhiteSpace(line) && !line.Contains('\n', StringComparison.Ordinal) && !line.Contains('\r', StringComparison.Ordinal)
        && line.Length <= CommandsFile.MaxCommandLength;

    /// <summary>
    /// The canonical hash of an agent-named set (ADR 0074 point 7): its commands sorted by name (ordinal), each written as
    /// <c>name=line</c> and a line feed, UTF-8, SHA-256 in lower-case hex. A name holds no <c>=</c> and a line no line feed, so
    /// two sets hash alike only when they are the same. The acceptance card and <c>command-finder</c> use this one function.
    /// </summary>
    public static string AgentSetSha256(IEnumerable<ProjectCommandLine> commands)
    {
        ArgumentNullException.ThrowIfNull(commands);
        StringBuilder text = new();
        foreach (ProjectCommandLine command in commands.OrderBy(command => command.Name, StringComparer.Ordinal))
        {
            text.Append(command.Name).Append('=').Append(command.Line).Append('\n');
        }

        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString())));
    }

    /// <summary>
    /// The effective set (AC-3), by name: the user's, then the repository's file, then an agent's, then Saffron's detected.
    /// Acceptance (ADR 0074 point 7): detected and the user's always; the file's when its SHA-256 is the accepted one; an
    /// agent's when the whole agent-named set's <see cref="AgentSetSha256"/> is. A stored row that breaks the line rules is
    /// dropped.
    /// </summary>
    public static ProjectCommandSet Effective(StoredProjectCommands stored, LoadedCommands? repositoryFile)
    {
        ArgumentNullException.ThrowIfNull(stored);
        List<StoredProjectCommand> usable = [.. stored.Commands.Where(command => IsUsable(command.Name, command.Line))];
        List<ProjectCommandLine> agentSet = [.. usable.Where(command => command.Source == ProjectCommandSource.Agent).Select(command => new ProjectCommandLine(command.Name, command.Line))];
        bool fileAccepted = repositoryFile is not null && string.Equals(repositoryFile.Hash, stored.State.AcceptedFileSha256, StringComparison.Ordinal);
        bool agentAccepted = agentSet.Count > 0 && string.Equals(AgentSetSha256(agentSet), stored.State.AcceptedAgentSha256, StringComparison.Ordinal);

        List<string> names = [];
        HashSet<string> seen = new(StringComparer.Ordinal);
        foreach (string name in (repositoryFile?.Commands.Keys ?? []).Concat(usable.Select(command => command.Name)))
        {
            if (seen.Add(name))
            {
                names.Add(name);
            }
        }

        List<ProjectCommand> commands = [];
        foreach (string name in names)
        {
            if (Stored(usable, name, ProjectCommandSource.User) is StoredProjectCommand user)
            {
                commands.Add(new ProjectCommand(name, user.Line, ProjectCommandSource.User, Accepted: true));
            }
            else if (repositoryFile is not null && repositoryFile.Commands.TryGetValue(name, out string? line))
            {
                commands.Add(new ProjectCommand(name, line, ProjectCommandSource.Repository, fileAccepted));
            }
            else if (Stored(usable, name, ProjectCommandSource.Agent) is StoredProjectCommand agent)
            {
                commands.Add(new ProjectCommand(name, agent.Line, ProjectCommandSource.Agent, agentAccepted));
            }
            else if (Stored(usable, name, ProjectCommandSource.Detected) is StoredProjectCommand detected)
            {
                commands.Add(new ProjectCommand(name, detected.Line, ProjectCommandSource.Detected, Accepted: true));
            }
        }

        DefinitionFileCopy? file = repositoryFile is null ? null : new DefinitionFileCopy(CommandsFile.FileName, repositoryFile.Hash, repositoryFile.Bytes);
        return new ProjectCommandSet(commands, file) { AgentSetHash = agentSet.Count > 0 ? AgentSetSha256(agentSet) : null };
    }

    /// <summary>
    /// A thread stored before feature 0034 (AC-4): its copied file's commands, every one <see cref="ProjectCommandSource.Repository"/>,
    /// accepted only when the file's SHA-256 is now the project's accepted one.
    /// </summary>
    public static ProjectCommandSet FromFileOnly(IReadOnlyDictionary<string, string> fileCommands, DefinitionFileCopy? file, string? acceptedFileSha256)
    {
        ArgumentNullException.ThrowIfNull(fileCommands);
        bool accepted = file is not null && string.Equals(file.Hash, acceptedFileSha256, StringComparison.Ordinal);
        return new ProjectCommandSet([.. fileCommands.Select(command => new ProjectCommand(command.Key, command.Value, ProjectCommandSource.Repository, accepted))], file);
    }

    /// <summary>Feature 0034, AC-9: a source as the contracts say it, for the run row, the cards and the gate.</summary>
    public static Contracts.Threads.ProjectCommandOrigin OriginOf(ProjectCommandSource source) => source switch
    {
        ProjectCommandSource.Detected => Contracts.Threads.ProjectCommandOrigin.Detected,
        ProjectCommandSource.Agent => Contracts.Threads.ProjectCommandOrigin.Agent,
        ProjectCommandSource.User => Contracts.Threads.ProjectCommandOrigin.User,
        _ => Contracts.Threads.ProjectCommandOrigin.Repository,
    };

    /// <summary>Feature 0034, AC-9: an origin's word in a <c>tool_call</c>'s payload.</summary>
    public static string OriginName(Contracts.Threads.ProjectCommandOrigin origin) => origin switch
    {
        Contracts.Threads.ProjectCommandOrigin.Detected => "detected",
        Contracts.Threads.ProjectCommandOrigin.Agent => "agent",
        Contracts.Threads.ProjectCommandOrigin.User => "user",
        _ => "repository",
    };

    /// <summary>The origin a payload's word names; null for none, and a word this build does not know reads as the repository's.</summary>
    public static Contracts.Threads.ProjectCommandOrigin? OriginNamed(string? name) => name switch
    {
        null => null,
        "detected" => Contracts.Threads.ProjectCommandOrigin.Detected,
        "agent" => Contracts.Threads.ProjectCommandOrigin.Agent,
        "user" => Contracts.Threads.ProjectCommandOrigin.User,
        _ => Contracts.Threads.ProjectCommandOrigin.Repository,
    };

    private static StoredProjectCommand? Stored(List<StoredProjectCommand> commands, string name, ProjectCommandSource source) =>
        commands.FirstOrDefault(command => command.Source == source && command.Name == name);
}
