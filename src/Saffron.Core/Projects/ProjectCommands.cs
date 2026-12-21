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

    /// <summary>
    /// Feature 0034, AC-8: the marker files' fingerprint <c>command-finder</c> last ran under (<see cref="CommandFinder.RanUnder"/>);
    /// null when it never ran for the project. It is not run again while the fingerprint is the same.
    /// </summary>
    public string? FinderFingerprint { get; init; }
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
        OrderedDictionary<string, string> repository = new(StringComparer.Ordinal);
        foreach (ProjectCommand command in _byName.Values)
        {
            lines.Add(command.Name, command.Line);
            if (command.Source == ProjectCommandSource.Repository)
            {
                repository.Add(command.Name, command.Line);
            }
        }

        Lines = lines;
        FromRepository = repository;
    }

    /// <summary>No commands: a Scratchpad thread's, or a project with none.</summary>
    public static ProjectCommandSet Empty { get; } = new([]);

    /// <summary>Every command, in order: the repository file's names in its order, then the stored ones.</summary>
    public IReadOnlyList<ProjectCommand> All { get; }

    /// <summary>Each name's line, whatever its source: what <c>project.commands.&lt;name&gt;</c> runs.</summary>
    public IReadOnlyDictionary<string, string> Lines { get; }

    /// <summary>
    /// The names whose effective line is the repository file's, accepted or not: what the preamble lists and Allow for this
    /// thread considers until feature 0034's stream B applies sources and acceptance to them.
    /// </summary>
    public IReadOnlyDictionary<string, string> FromRepository { get; }

    /// <summary>The project's <c>.saffron/commands.yml</c> as the thread copied it (its bytes and SHA-256), or null when it had none.</summary>
    public DefinitionFileCopy? RepositoryFile { get; }

    public ProjectCommand? Find(string name) => _byName.GetValueOrDefault(name);
}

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
        return new ProjectCommandSet(commands, file);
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

    /// <summary>
    /// Feature 0034, AC-8: a thread's copy with <c>command-finder</c>'s commands taken in, by the precedence of <see cref="Effective"/>:
    /// the user's and the repository file's are kept; an agent's command takes the place of a detected one of its name and of
    /// the earlier agent-named set, whose names not named again go, as they go from the store. The rest of the copy, and the
    /// repository's file it holds, are as the thread took them.
    /// </summary>
    /// <param name="accepted">Whether the user accepted this exact agent-named set before (ADR 0074 point 7).</param>
    public static ProjectCommandSet WithAgentNamed(ProjectCommandSet set, IReadOnlyList<ProjectCommandLine> named, bool accepted)
    {
        ArgumentNullException.ThrowIfNull(set);
        ArgumentNullException.ThrowIfNull(named);
        Dictionary<string, string> lines = new(StringComparer.Ordinal);
        foreach (ProjectCommandLine command in named)
        {
            lines.TryAdd(command.Name, command.Line);
        }

        List<ProjectCommand> commands = [];
        foreach (ProjectCommand command in set.All)
        {
            if (command.Source is ProjectCommandSource.User or ProjectCommandSource.Repository)
            {
                commands.Add(command);
            }
            else if (lines.TryGetValue(command.Name, out string? line))
            {
                commands.Add(new ProjectCommand(command.Name, line, ProjectCommandSource.Agent, accepted));
            }
            else if (command.Source == ProjectCommandSource.Detected)
            {
                commands.Add(command);
            }
        }

        foreach ((string name, string line) in lines)
        {
            if (!commands.Exists(command => command.Name == name))
            {
                commands.Add(new ProjectCommand(name, line, ProjectCommandSource.Agent, accepted));
            }
        }

        return new ProjectCommandSet(commands, set.RepositoryFile);
    }

    private static StoredProjectCommand? Stored(List<StoredProjectCommand> commands, string name, ProjectCommandSource source) =>
        commands.FirstOrDefault(command => command.Source == source && command.Name == name);
}
