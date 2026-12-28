using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Threading.Channels;
using Saffron.Contracts.Common;
using Saffron.Contracts.Connections;
using Saffron.Contracts.Hosting;
using Saffron.Core.Definitions;
using Saffron.Core.Hosting;
using Saffron.Core.Projects;
using Saffron.Core.Secrets;
using Saffron.Core.Storage;
using Saffron.Core.Text;

namespace Saffron.Core.Connections;

/// <summary>
/// What the Connections page shows (feature 0040): the user's file and those of projects, how their servers stand and which values are kept, put
/// together anew each time one of them changes. Nothing is read, watched or asked while nobody looks, and no file, value or setting is changed here.
/// </summary>
internal sealed class ConnectionStates(
    ConnectionFiles files, ProjectConnections projectFiles, ProjectService projects, IConnectionServers servers, ConnectionValues values, AgentFolders agents, SignIns signIns, SignInAttempts attempts, string? homeDirectory, EngineLifecycle lifecycle)
{
    private const string ShownPath = $"~/{AppIdentity.GlobalFolderName}/{ConnectionsFile.FileName}";

    /// <summary>The connections last seen without a value they need: when they have them all, why they didn't start before is no longer so.</summary>
    private readonly ConcurrentDictionary<ConnectionRef, bool> _lacking = new();

    /// <summary>What the keychain said is there, by value and way of running. Another one from each change on, so that an answer from before it is not kept.</summary>
    private volatile ConcurrentPresence _presence = new();

    private event Action? Pulsed;

    /// <summary>Set where the page is put together, as it needs this for its changes.</summary>
    public ConnectionSignInService SignInRows { get; set; } = null!;

    public async IAsyncEnumerable<ConnectionsState> ObserveAsync([EnumeratorCancellation] CancellationToken cancellationToken)
    {
        lifecycle.EnsureReady();
        Channel<bool> pulse = Channel.CreateBounded<bool>(new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropWrite });
        void Pulse() => pulse.Writer.TryWrite(true);

        // Before the first read, so nothing changes unseen between the two.
        servers.Changed += Pulse;
        agents.Changed += Pulse;
        signIns.Changed += Pulse;
        attempts.Changed += Pulse;
        Pulsed += Pulse;
        ConnectionsFollower watch = files.Follow(Pulse);
        try
        {
            LookAnew();
            while (true)
            {
                watch.Include(ProjectsWithFiles());
                yield return await StateAsync(cancellationToken).ConfigureAwait(false);
                await pulse.Reader.ReadAsync(cancellationToken).ConfigureAwait(false);
            }
        }
        finally
        {
            watch.Dispose();
            Pulsed -= Pulse;
            attempts.Changed -= Pulse;
            signIns.Changed -= Pulse;
            agents.Changed -= Pulse;
            servers.Changed -= Pulse;
        }
    }

    /// <summary>What the keychain said before is asked again: something was changed.</summary>
    public void Forget() => _presence = new ConcurrentPresence();

    /// <summary>Who looks is shown the state anew.</summary>
    public void Tell() => Pulsed?.Invoke();

    /// <summary>
    /// The keychain is asked again, and what a start that lacked a value said of it is forgotten: it may have been unlocked since. A value that is
    /// there and still isn't given has the next start say so again.
    /// </summary>
    public void LookAnew()
    {
        _presence = new ConcurrentPresence();
        foreach (ConnectionServerStatus status in servers.Statuses.Where(LacksValues))
        {
            servers.Excuse(status.Definition.Ref, ConnectionCodes.NeedsValues);
        }
    }

    private static bool LacksValues(ConnectionServerStatus status) => status is { Stage: ConnectionServerStage.Gone, Problem: ConnectionCodes.NeedsValues };

    private async Task<ConnectionsState> StateAsync(CancellationToken cancellationToken)
    {
        Looked looked = new(_presence, servers.Statuses.ToDictionary(status => status.Definition.Ref));
        ConnectionsRead read = await files.ReadAsync(projectId: null, cancellationToken).ConfigureAwait(false);
        List<ConnectionGroup> groups =
        [
            new(null, ShownPath, homeDirectory is null ? null : Path.Combine(homeDirectory, AppIdentity.GlobalFolderName, ConnectionsFile.FileName), read.Version,
                await RowsAsync(read.Connections, looked, cancellationToken).ConfigureAwait(false), Shown(read.Problems)),
        ];
        foreach (ProjectRecord project in projects.All())
        {
            if (await GroupAsync(project, read, looked, cancellationToken).ConfigureAwait(false) is ConnectionGroup group)
            {
                groups.Add(group);
            }
        }

        return new ConnectionsState(
            groups,
            [
                .. values.All.Where(value => IsLeft(value, read))
                    .Select(value => new ConnectionLeftover(value.Connection, value.Name) { ProjectName = value.ProjectName is string name ? Drawn(name) : null })
                    .OrderBy(left => left.Connection.Id, StringComparer.Ordinal).ThenBy(left => left.Name, StringComparer.Ordinal),
            ],
            looked.Keychain)
        {
            CanRun = servers.CanRun,
            SignInsLeft = SignInRows.Left(connection => IsThere(connection, read), project => projects.Find(project)?.Name),
            Projects = [.. projects.All().Select(project => new ConnectionProject(project.Id, Drawn(project.Name)))],
        };
    }

    /// <summary>The projects whose file is worth a watch: one is there, or was accepted. Each watch is one of the few a user has.</summary>
    private IEnumerable<string> ProjectsWithFiles() => projects.All().Select(project => project.Id).Where(id => projectFiles.AcceptedOf(id) is not null || Directory.Exists(projectFiles.FolderOf(id)));

    /// <summary>Null for a project with no file and nothing accepted.</summary>
    private async Task<ConnectionGroup?> GroupAsync(ProjectRecord project, ConnectionsRead users, Looked looked, CancellationToken cancellationToken)
    {
        ProjectFileRead file = await projectFiles.ReadFileAsync(project.Id, cancellationToken).ConfigureAwait(false);
        AcceptedConnectionsFile? accepted = projectFiles.AcceptedOf(project.Id);
        if (file.Status == ProjectFileStatus.None && accepted is null)
        {
            return null;
        }

        string path = Path.Combine(project.Path, AppIdentity.ProjectFolderName, ConnectionsFile.FileName);
        return new ConnectionGroup(
            project.Id, Drawn(projects.DisplayPath(path)), path, file.Digest, await RowsAsync(file.Usable.Connections, looked, cancellationToken).ConfigureAwait(false), Shown(file.Proposed.Problems))
        {
            ProjectName = Drawn(project.Name),
            File = new ProjectConnectionsFile(file.Status switch
            {
                ProjectFileStatus.Accepted => ProjectFileState.Accepted,
                ProjectFileStatus.Waiting => ProjectFileState.Waiting,
                ProjectFileStatus.HasProblem => ProjectFileState.HasProblem,
                _ => ProjectFileState.Gone,
            })
            {
                HasAcceptance = accepted is not null,
                Question = file.Status != ProjectFileStatus.Waiting ? null
                    : ConnectionQuestions.Of(file, accepted is null ? null : projectFiles.Parse(accepted), accepted is not null, users, values.All, servers.WhereIs),
            },
        };
    }

    /// <summary>What one look at the state goes by.</summary>
    private sealed class Looked(ConcurrentPresence presence, Dictionary<ConnectionRef, ConnectionServerStatus> standing)
    {
        public ConcurrentPresence Presence { get; } = presence;

        public Dictionary<ConnectionRef, ConnectionServerStatus> Standing { get; } = standing;

        /// <summary>The first reason the keychain couldn't be asked.</summary>
        public SecretStoreProblem Keychain { get; set; } = SecretStoreProblem.None;
    }

    private static IReadOnlyList<ConnectionFileProblem> Shown(IReadOnlyList<ConnectionProblem> problems) => [.. problems.Select(problem => new ConnectionFileProblem(problem.Id, problem.Line, problem.Reason))];

    private async Task<IReadOnlyList<ConnectionRow>> RowsAsync(IReadOnlyList<ConnectionDefinition> connections, Looked looked, CancellationToken cancellationToken)
    {
        List<ConnectionRow> rows = [];
        foreach (ConnectionDefinition connection in connections)
        {
            List<ConnectionValueRow> shown = [];
            foreach ((string name, string drawn) in connection.ValueNames.Zip(connection.WrittenNames))
            {
                (ConnectionValueState state, SecretStoreProblem problem) = await PresenceAsync(looked.Presence, connection, name, cancellationToken).ConfigureAwait(false);
                looked.Keychain = looked.Keychain == SecretStoreProblem.None ? problem : looked.Keychain;
                shown.Add(new ConnectionValueRow(name, state) { WrittenAs = drawn == name ? null : drawn, EnteredFor = values.OtherAddressOf(connection, name) });
            }

            ConnectionServerStatus? status = looked.Standing.GetValueOrDefault(connection.Ref);
            if (shown.Any(value => value.State != ConnectionValueState.Kept))
            {
                _lacking[connection.Ref] = true;
            }
            else if (_lacking.TryRemove(connection.Ref, out _) && status is not null && LacksValues(status))
            {
                servers.Excuse(connection.Ref, ConnectionCodes.NeedsValues);
                status = status with { Problem = null };
            }

            // Whoever changed the address, and wherever: the access to the one before goes as soon as it is seen (feature 0043, AC-21).
            await signIns.ReviewAsync(connection.Ref, cancellationToken).ConfigureAwait(false);
            rows.Add(WithProgram(Row(connection, status, shown), connection) with { SignIn = SignInRows.RowOf(connection) });
        }

        return rows;
    }

    /// <summary>
    /// Nothing uses it: its deletion failed, or the user's file has neither the connection nor the name any more, which only a file without a
    /// mistake there can say. Of a project's, the content accepted last has not, or there is none: also once the project is gone.
    /// </summary>
    private bool IsLeft(KeptConnectionValue value, ConnectionsRead read) =>
        value.Owed || (value.Connection.ProjectId is string project ? !IsInAccepted(project, value) : !read.Explains(value.Connection) && read.Find(value.Connection)?.ValueNames.Contains(value.Name, StringComparer.Ordinal) != true);

    private bool IsThere(ConnectionRef connection, ConnectionsRead read) => connection.ProjectId is not string project ? read.Explains(connection) || read.Find(connection) is not null
        : projects.Find(project) is not null && projectFiles.AcceptedOf(project) is AcceptedConnectionsFile accepted && projectFiles.Parse(accepted)?.Connections.Any(each => each.Id == connection.Id) == true;

    private bool IsInAccepted(string projectId, KeptConnectionValue value) =>
        projects.Find(projectId) is not null && projectFiles.AcceptedOf(projectId) is AcceptedConnectionsFile accepted
        && projectFiles.Parse(accepted)?.Connections.FirstOrDefault(connection => connection.Id == value.Connection.Id)?.ValueNames.Contains(value.Name, StringComparer.Ordinal) == true;

    /// <summary>Asked once and remembered, unless the keychain could not say.</summary>
    private async Task<(ConnectionValueState State, SecretStoreProblem Problem)> PresenceAsync(ConcurrentPresence presence, ConnectionDefinition connection, string name, CancellationToken cancellationToken)
    {
        (SecretKey, string) key = (ConnectionValues.KeyOf(connection.Ref, name), connection.RunsAsDigest());
        if (presence.TryGetValue(key, out ConnectionValueState known))
        {
            return (known, SecretStoreProblem.None);
        }

        (ConnectionValueState state, SecretStoreProblem problem) = await values.StateAsync(connection, name, SecretPrompt.Never, cancellationToken).ConfigureAwait(false);
        if (state != ConnectionValueState.Unknown)
        {
            presence[key] = state;
        }

        return (state, problem);
    }

    private static ConnectionRow Row(ConnectionDefinition connection, ConnectionServerStatus? status, IReadOnlyList<ConnectionValueRow> shown)
    {
        // What is known of a server that was run in another way is not this connection's.
        ConnectionServerStatus? same = status?.Definition.RunsAs(connection) == true ? status : null;
        IReadOnlyList<string> folders = FoldersToAllow(connection, same);
        (ConnectionRunState state, string? code) = same switch
        {
            { Stage: ConnectionServerStage.Starting } => (ConnectionRunState.Starting, (string?)null),
            { Stage: ConnectionServerStage.Running } => (ConnectionRunState.Running, null),
            _ when shown.Any(value => value.State != ConnectionValueState.Kept) => (ConnectionRunState.NeedsValue, ConnectionCodes.NeedsValues),
            null or { Problem: null or ConnectionCodes.Changed or ConnectionCodes.NotAccepted or ConnectionCodes.Unavailable } => (ConnectionRunState.NotRunning, null),
            { Problem: ConnectionCodes.FolderNotAllowed } => folders.Count > 0 ? (ConnectionRunState.NeedsAnswer, ConnectionCodes.FolderNotAllowed) : (ConnectionRunState.NotRunning, null),
            { Problem: string problem } => (ConnectionRunState.Failed, problem),
        };
        ConnectionOffer? listed = same?.Listed;
        HashSet<string> offered = [.. listed?.Tools.Select(tool => tool.Tool) ?? []];
        return new ConnectionRow(connection.Ref, Drawn(connection.Command), [.. connection.Arguments.Select(Drawn)], state)
        {
            Problem = code is null ? null : ConnectionCodes.Sentence(code),
            ShortProblem = code is null ? null : ConnectionCodes.Reason(code),
            ProblemCode = code,
            CanEditCommand = connection.Ref.IsUsers && connection.Web is null && CanEditCommand(connection),
            Web = connection.Web is ConnectionWeb web ? Shown(web.Address) : null,
            CallsRunning = status?.Calls ?? 0,
            ToolsListed = listed is not null,
            Tools =
            [
                .. listed?.Tools.Select(tool => new ConnectionToolRow(tool.Tool, Drawn(tool.Tool), HiddenCharacters.Replace(tool.ServerDescription.Replace("\r\n", "\n", StringComparison.Ordinal), keepLineBreaksAndTabs: true), connection.SwitchOf(tool.Tool), IsOffered: true) { Definition = tool.Definition, DescriptionIsCut = tool.DescriptionIsCut }) ?? [],
                .. connection.Tools.Where(tool => !offered.Contains(tool.Key)).Select(tool => new ConnectionToolRow(tool.Key, Drawn(tool.Key), string.Empty, tool.Value, IsOffered: listed is null)),
            ],
            ToolsLeftOut = listed?.LeftOut ?? 0,
            HasMoreTools = listed?.Incomplete == true,
            Agents = [.. connection.Agents.Concat(connection.ProjectAgents).Select(Shown)],
            Values = shown,
            FoldersToAllow = [.. folders.Select(Folder)],
            AllowedFolders = [.. connection.ProjectFolders.Select(Folder)],
        };
    }

    /// <summary>
    /// What was looked for, when that is why it doesn't run (issue #86, AC-47, AC-48). A program elsewhere is offered only where the command can be changed on the
    /// page, and only by a path that can be drawn as it is.
    /// </summary>
    private ConnectionRow WithProgram(ConnectionRow row, ConnectionDefinition connection)
    {
        if (row.ProblemCode != ConnectionCodes.CommandNotFound)
        {
            return row;
        }

        bool isNameOnly = !connection.Command.Contains('/', StringComparison.Ordinal);
        string? there = isNameOnly && row.CanEditCommand ? servers.UsualPlaceOf(connection.Command) : null;
        return row with { MissingProgram = new ConnectionMissingProgram(isNameOnly, there is not null && string.Equals(Drawn(there), there, StringComparison.Ordinal) ? there : null) };
    }

    /// <summary>What is drawn of it is what is there. A line end counts too, as the page has one argument on each line.</summary>
    public static bool CanEditCommand(ConnectionDefinition connection) => connection.Arguments.Prepend(connection.Command).All(text => string.Equals(Drawn(text), text, StringComparison.Ordinal));

    /// <summary>A canonical address is all visible ASCII, so it is drawn as it is.</summary>
    internal static ConnectionWebRow Shown(WebAddress address) => new(address.Text, address.Host) { ReadableHost = address.ReadableHost, IsThisComputer = address.IsThisComputer, IsEncrypted = address.IsEncrypted };

    private static string Drawn(string text) => HiddenCharacters.Replace(text);

    private static ConnectionFolder Folder(string path) => new(path, Drawn(path));

    private static ConnectionAgentRef Shown(ConnectionAgent agent) => agent.Root switch
    {
        null => ConnectionAgentRef.Assistant,
        DefinitionRootKind.Saffron => new ConnectionAgentRef(ConnectionAgentRoot.Saffron, agent.Name ?? string.Empty),
        DefinitionRootKind.Home => new ConnectionAgentRef(ConnectionAgentRoot.Home, agent.Name ?? string.Empty),
        DefinitionRootKind.Project => new ConnectionAgentRef(ConnectionAgentRoot.Project, agent.Name ?? string.Empty) { ProjectId = agent.ProjectId },
        _ => throw new UnreachableException(),
    };

    /// <summary>What the last start was refused for and the file does not allow since; nothing for any other refusal.</summary>
    public static IReadOnlyList<string> FoldersToAllow(ConnectionDefinition now, ConnectionServerStatus? status) =>
        status is { Stage: ConnectionServerStage.Gone, Problem: ConnectionCodes.FolderNotAllowed } && status.Definition.RunsAs(now) ? [.. status.Folders.Except(now.ProjectFolders, StringComparer.Ordinal)] : [];

    private sealed class ConcurrentPresence : ConcurrentDictionary<(SecretKey Key, string RunsAs), ConnectionValueState>;
}
