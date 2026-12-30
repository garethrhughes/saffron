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
public sealed record StoredProjectCommand(string Name, string Line, ProjectCommandSource Source)
{
    /// <summary>The part it belongs to (feature 0051); an agent's is always the top folder's.</summary>
    public string Folder { get; init; } = ProjectPart.Top;
}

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

    /// <summary>How the parts were last looked for (feature 0051, AC-3); null when they never were.</summary>
    public ProjectPartsLook? Look { get; init; }
}

/// <summary>A project's stored commands and their state, as <see cref="IThreadStore.ReadProjectCommandsAsync"/> reads them.</summary>
public sealed record StoredProjectCommands(IReadOnlyList<StoredProjectCommand> Commands, ProjectCommandsState State)
{
    public static StoredProjectCommands None { get; } = new([], ProjectCommandsState.None);

    /// <summary>The parts last found, in their order (feature 0051, AC-9); none when they never were looked for.</summary>
    public IReadOnlyList<ProjectPart> Parts { get; init; } = [];

    /// <summary>The user left a folder out of the check; also one that isn't among <see cref="Parts"/> any more, whose choice is kept until it comes back.</summary>
    public bool HasLeftOut { get; init; }
}

/// <summary>A thread's copy of its project's parts, as it took them at its start (feature 0051, AC-9); a thread from before has none.</summary>
public sealed record ThreadProjectParts(IReadOnlyList<ProjectPart> Parts, ProjectPartsLook? Look)
{
    public static ThreadProjectParts None { get; } = new([], null);
}

/// <summary>
/// One command of a thread's copy (feature 0034, AC-4; ADR 0074 point 8): its name, its one line, where it came from, and
/// whether it was accepted when the thread started. Internal: a line is never logged.
/// </summary>
public sealed record ProjectCommand(string Name, string Line, ProjectCommandSource Source, bool Accepted)
{
    /// <summary>The part it belongs to: where it starts, never text in its line (feature 0051; ADR 0089, point 2).</summary>
    public string Folder { get; init; } = ProjectPart.Top;
}

/// <summary>
/// A thread's project commands as it took them at its start (feature 0034, AC-3 and AC-4): the effective set by name, each
/// with its source and acceptance, and the repository's file as it was copied. A thread never reads the project's store or
/// file again.
/// </summary>
public sealed class ProjectCommandSet
{
    private readonly Dictionary<string, ProjectCommand> _byName;

    /// <param name="parts">The project's parts (feature 0051); none for a project of one part from before, or with none looked for.</param>
    public ProjectCommandSet(IReadOnlyList<ProjectCommand> commands, DefinitionFileCopy? repositoryFile = null, ThreadProjectParts? parts = null)
    {
        ArgumentNullException.ThrowIfNull(commands);
        All = commands;
        RepositoryFile = repositoryFile;
        Parts = parts ?? ThreadProjectParts.None;
        _byName = new Dictionary<string, ProjectCommand>(StringComparer.Ordinal);
        foreach (ProjectCommand command in commands.Where(command => command.Folder == ProjectPart.Top))
        {
            _byName.TryAdd(command.Name, command);
        }

        Checks = ChecksOf();

        OrderedDictionary<string, string> lines = new(StringComparer.Ordinal);
        OrderedDictionary<string, string> listed = new(StringComparer.Ordinal);
        List<ProjectCommand> toAccept = [];
        foreach (ProjectCommand command in _byName.Values)
        {
            if (command.Name != StartingCheck.Command || (Checks.Count > 0 && ReferenceEquals(Checks[0], command)))
            {
                lines.Add(command.Name, command.Line);
            }

            if (IsListed(command))
            {
                listed.Add(command.Name, command.Line);
            }
            else
            {
                toAccept.Add(command);
            }
        }

        if (Checks.Count > 0)
        {
            // Another folder's, where the top one has none that runs.
            lines.TryAdd(StartingCheck.Command, Checks[0].Line);
        }

        Lines = lines;
        Listed = listed;
        ToAccept = toAccept;
    }

    /// <summary>No commands: a Scratchpad thread's, or a project with none.</summary>
    public static ProjectCommandSet Empty { get; } = new([]);

    /// <summary>Every command of every part, in order: the top folder's (the repository file's names in its order, then the stored ones), then each other part's.</summary>
    public IReadOnlyList<ProjectCommand> All { get; }

    /// <summary>The project's parts as the thread took them (feature 0051, AC-9).</summary>
    public ThreadProjectParts Parts { get; }

    /// <summary>
    /// The check the user wrote for the top folder, or the repository's file's: it stands for the whole repository, "this project's own check"
    /// (feature 0051, AC-11); null when there is none.
    /// </summary>
    public ProjectCommand? OwnCheck => Find(StartingCheck.Command) is { Source: ProjectCommandSource.User or ProjectCommandSource.Repository } own ? own : null;

    /// <summary>
    /// The checks a run of <c>project.commands.check</c> runs, in the parts' order (feature 0051, AC-12): the project's own alone (AC-11), or each part's that the user didn't leave
    /// out. None when every part is left out, or none has a check.
    /// </summary>
    public IReadOnlyList<ProjectCommand> Checks { get; }

    /// <summary>What <see cref="Checks"/> would run but for the folders that weren't in the thread's folder when it started: they are not covered, and never lost (AC-16).</summary>
    public IEnumerable<ProjectCommand> ChecksHere => Checks.Where(check => Parts.Look?.Absent.Contains(check.Folder, StringComparer.Ordinal) != true);

    /// <summary>Feature 0051, AC-8: whether any part has a check, one left out too; while one has, <c>command-finder</c> doesn't run.</summary>
    public bool AnyPartHasCheck => All.Any(command => command.Name == StartingCheck.Command);

    private IReadOnlyList<ProjectCommand> ChecksOf()
    {
        if (EveryPartIsLeftOut)
        {
            return [];
        }

        if (OwnCheck is ProjectCommand own)
        {
            return [own];
        }

        HashSet<string> leftOut = [.. Parts.Parts.Where(part => part.LeftOut || part.PastCap).Select(part => part.Folder)];
        List<ProjectCommand> checks = [.. All.Where(command => command.Name == StartingCheck.Command && !leftOut.Contains(command.Folder)).DistinctBy(command => command.Folder, StringComparer.Ordinal)];
        List<string> order = [.. Parts.Parts.Select(part => part.Folder)];
        return [.. checks.OrderBy(check => check.Folder == ProjectPart.Top ? -1 : order.IndexOf(check.Folder))];
    }

    /// <summary>This set for a thread whose folder doesn't have the parts <paramref name="absent"/> names, at its start.</summary>
    public ProjectCommandSet WithAbsent(IReadOnlyList<string> absent) =>
        new(All, RepositoryFile, Parts with { Look = (Parts.Look ?? ProjectPartsLook.Whole) with { Absent = absent } }) { AgentSet = AgentSet, FileCommands = FileCommands };

    /// <summary>The user left the top folder out: Saffron looks for no check there.</summary>
    public bool TopIsLeftOut => Parts.Parts.Any(part => part.Folder == ProjectPart.Top && part.LeftOut);

    /// <summary>Feature 0051, AC-24: the user left every folder out, so the project has no check, its own neither.</summary>
    public bool EveryPartIsLeftOut => Parts.Parts.Any(part => !part.PastCap) && Parts.Parts.All(part => part.PastCap || part.LeftOut);

    /// <summary>
    /// Each name's line in the top folder, whatever its source: what <c>project.commands.&lt;name&gt;</c> runs, which means the top folder
    /// (feature 0051, AC-13). <c>check</c> is here while a part's check runs, with the first one's line: a run of it runs <see cref="Checks"/>.
    /// </summary>
    public IReadOnlyDictionary<string, string> Lines { get; }

    /// <summary>
    /// Feature 0034, AC-5 and AC-6 (ADR 0074 point 7): each name whose command can be listed to agents and offered Allow for
    /// this thread: a detected or the user's command, or the repository file's or an agent's once accepted. The top folder's only.
    /// </summary>
    public IReadOnlyDictionary<string, string> Listed { get; }

    /// <summary>Feature 0034, AC-7: the repository file's and an agent's commands not accepted, which the acceptance card lists.</summary>
    public IReadOnlyList<ProjectCommand> ToAccept { get; }

    /// <summary>
    /// Every usable agent-named command the start read, overridden or not: what the agent set's hash covers, as
    /// <see cref="ProjectCommandSets.Effective"/> compares it. Empty for a copy read back from the store, which holds only the
    /// commands it used.
    /// </summary>
    public IReadOnlyList<ProjectCommandLine> AgentSet { get; init; } = [];

    /// <summary>
    /// Every command of the repository's file as copied, in its order, overridden or not: what the file's hash covers. Empty
    /// when the copy has no file, or holds it without its commands.
    /// </summary>
    public IReadOnlyList<ProjectCommandLine> FileCommands { get; init; } = [];

    /// <summary>The <see cref="ProjectCommandSets.AgentSetSha256"/> of <see cref="AgentSet"/>: what Accept stores. Null when it is empty.</summary>
    public string? AgentSetHash => AgentSet.Count == 0 ? null : ProjectCommandSets.AgentSetSha256(AgentSet);

    /// <summary>Whether <paramref name="command"/> is listed and can be allowed for a thread (AC-5, AC-6).</summary>
    public static bool IsListed(ProjectCommand command)
    {
        ArgumentNullException.ThrowIfNull(command);
        return command.Accepted || command.Source is ProjectCommandSource.Detected or ProjectCommandSource.User;
    }

    /// <summary>
    /// AC-7 (review round 2, Minor 3): this set with the commands of each source whose hash <paramref name="asked"/> accepted
    /// marked accepted, the rest as they were. The file's hash must be the copied file's; the agent set's must be this copy's
    /// when it holds the set (a copy read back from the store does not, and cannot change while its card waits).
    /// </summary>
    public ProjectCommandSet Accepted(CommandsAsked asked)
    {
        ArgumentNullException.ThrowIfNull(asked);
        bool file = asked.FileSha256 is string fileHash && string.Equals(fileHash, RepositoryFile?.Hash, StringComparison.Ordinal);
        bool agents = asked.AgentSha256 is string agentHash && (AgentSet.Count == 0 || string.Equals(agentHash, AgentSetHash, StringComparison.Ordinal));
        return new ProjectCommandSet(
            [.. All.Select(command => (command.Source == ProjectCommandSource.Repository && file) || (command.Source == ProjectCommandSource.Agent && agents) ? command with { Accepted = true } : command)],
            RepositoryFile, Parts)
        {
            AgentSet = AgentSet,
            FileCommands = FileCommands,
        };
    }

    /// <summary>The project's <c>.saffron/commands.yml</c> as the thread copied it (its bytes and SHA-256), or null when it had none.</summary>
    public DefinitionFileCopy? RepositoryFile { get; }

    /// <summary>The top folder's command of the name (feature 0051, AC-13).</summary>
    public ProjectCommand? Find(string name) => _byName.GetValueOrDefault(name);

    /// <summary>
    /// AC-7 (review round 2, Major 1): what the acceptance card asks, or null when there is nothing to ask. A source is asked
    /// about when one of its commands is to accept and the copy holds what its hash covers: the file's commands, or the whole
    /// agent set. The card shows every line each asked hash covers, a line another source overrides marked so, and the hash is
    /// taken from those same lines, so what is accepted is what was shown.
    /// </summary>
    /// <param name="askFile">
    /// False to leave the repository's file out (feature 0034, AC-8): a step mid-thread asks only about the agent set it named,
    /// as the thread's start card already asked about the file.
    /// </param>
    public CommandsAsked? ToAsk(bool askFile = true)
    {
        askFile = askFile && ToAccept.Any(command => command.Source == ProjectCommandSource.Repository) && RepositoryFile is not null && FileCommands.Count > 0;
        bool askAgents = ToAccept.Any(command => command.Source == ProjectCommandSource.Agent) && AgentSet.Count > 0;
        if (!askFile && !askAgents)
        {
            return null;
        }

        List<CommandAsked> lines = [];
        if (askFile)
        {
            lines.AddRange(FileCommands.Select(command => Asked(command, ProjectCommandSource.Repository)));
        }

        if (askAgents)
        {
            lines.AddRange(AgentSet.Select(command => Asked(command, ProjectCommandSource.Agent)));
        }

        return new CommandsAsked(askFile ? RepositoryFile!.Hash : null, askAgents ? CommandsAsked.AgentHashOf(lines) : null, lines);
    }

    private CommandAsked Asked(ProjectCommandLine command, ProjectCommandSource source) =>
        new(command.Name, command.Line, source, Find(command.Name) is ProjectCommand used && used.Source != source ? used.Source : null);
}

/// <summary>
/// Feature 0034, AC-7: the content the acceptance card asks to accept for its project: the commands file's SHA-256 and the
/// agent-named set's, each null when that part is not asked about.
/// </summary>
/// <param name="Lines">Every line the asked hashes cover, as the card shows them.</param>
public sealed record CommandsAsked(string? FileSha256, string? AgentSha256, IReadOnlyList<CommandAsked> Lines)
{
    /// <summary>The <see cref="ProjectCommandSets.AgentSetSha256"/> of the agent lines among <paramref name="lines"/>.</summary>
    internal static string AgentHashOf(IEnumerable<CommandAsked> lines) =>
        ProjectCommandSets.AgentSetSha256(lines.Where(line => line.Source == ProjectCommandSource.Agent).Select(line => new ProjectCommandLine(line.Name, line.Line)));

    /// <summary>
    /// Infosec over feature 0034, I-3: whether what is asked to be accepted is what the card shows and the thread copied. A
    /// card restored from its stored request carries hashes and lines, either of which could have been changed in the store.
    /// The agent set's hash is taken again from the agent lines held here; the file's hash, which its lines cannot give, must
    /// be the copied file's. And every command of <paramref name="copy"/> an Accept would mark (the file's, when its hash is
    /// asked; an agent's, when the set's is) must be among the lines, by name, line and source, so a line and hash rewritten
    /// together accept nothing either (review of stream E, item 3). False means nothing is accepted.
    /// </summary>
    public bool MatchesItsLines(ProjectCommandSet copy)
    {
        ArgumentNullException.ThrowIfNull(copy);
        bool hashes = (AgentSha256 is null || string.Equals(AgentSha256, AgentHashOf(Lines), StringComparison.Ordinal))
            && (FileSha256 is null || string.Equals(FileSha256, copy.RepositoryFile?.Hash, StringComparison.Ordinal));
        return hashes && copy.All
            .Where(command => (command.Source == ProjectCommandSource.Repository && FileSha256 is not null) || (command.Source == ProjectCommandSource.Agent && AgentSha256 is not null))
            .All(command => Lines.Any(line => line.Name == command.Name && line.Line == command.Line && line.Source == command.Source));
    }
}

/// <summary>
/// One line the acceptance card shows (AC-7): its name, line and source, and the source whose command of that name the
/// thread uses instead, when another overrides it (null when it is the one used). Internal: a line is never logged.
/// </summary>
public sealed record CommandAsked(string Name, string Line, ProjectCommandSource Source, ProjectCommandSource? ShadowedBy);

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
    /// The effective set (AC-3), by name, and since feature 0051 by folder and name: the user's, then the repository's file, then an agent's, then Saffron's detected.
    /// Acceptance (ADR 0074 point 7): detected and the user's always; the file's when its SHA-256 is the accepted one; an
    /// agent's when the whole agent-named set's <see cref="AgentSetSha256"/> is. A stored row that breaks the line rules is
    /// dropped.
    /// </summary>
    public static ProjectCommandSet Effective(StoredProjectCommands stored, LoadedCommands? repositoryFile)
    {
        ArgumentNullException.ThrowIfNull(stored);
        List<StoredProjectCommand> usable = [.. stored.Commands.Where(command => command.Folder == ProjectPart.Top && IsUsable(command.Name, command.Line))];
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

        // Feature 0051, AC-10: each other part's, the user's before the detected. A folder that is no part now has none, whatever is stored for it.
        foreach (ProjectPart part in stored.Parts.Where(part => part.Folder != ProjectPart.Top && !part.PastCap))
        {
            List<StoredProjectCommand> own = [.. stored.Commands.Where(command => command.Folder == part.Folder && IsUsable(command.Name, command.Line))];
            foreach (string name in own.Select(command => command.Name).Distinct(StringComparer.Ordinal))
            {
                if ((Stored(own, name, ProjectCommandSource.User) ?? Stored(own, name, ProjectCommandSource.Detected)) is StoredProjectCommand used)
                {
                    commands.Add(new ProjectCommand(name, used.Line, used.Source, Accepted: true) { Folder = part.Folder });
                }
            }
        }

        DefinitionFileCopy? file = repositoryFile is null ? null : new DefinitionFileCopy(CommandsFile.FileName, repositoryFile.Hash, repositoryFile.Bytes);
        return new ProjectCommandSet(commands, file, new ThreadProjectParts(stored.Parts, stored.State.Look))
        {
            AgentSet = agentSet,
            FileCommands = [.. (repositoryFile?.Commands ?? new Dictionary<string, string>()).Select(command => new ProjectCommandLine(command.Key, command.Value))],
        };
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
    /// repository's file it holds, are as the thread took them. Its <see cref="ProjectCommandSet.AgentSet"/> is
    /// <paramref name="named"/>, so the acceptance card can ask about it.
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
            if (command.Folder != ProjectPart.Top || command.Source is ProjectCommandSource.User or ProjectCommandSource.Repository)
            {
                // Feature 0051, AC-8: an agent names the top folder's only.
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
            if (!commands.Exists(command => command.Folder == ProjectPart.Top && command.Name == name))
            {
                commands.Add(new ProjectCommand(name, line, ProjectCommandSource.Agent, accepted));
            }
        }

        // The whole named set, overridden lines too, is what its hash covers and the card shows (AC-7); the file's commands
        // are as the thread took them.
        return new ProjectCommandSet(commands, set.RepositoryFile, set.Parts) { AgentSet = named, FileCommands = set.FileCommands };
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
