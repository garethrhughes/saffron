using System.Collections.Concurrent;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Threading.Channels;
using Microsoft.Extensions.Logging;
using Saffron.Contracts.Common;
using Saffron.Contracts.Connections;
using Saffron.Contracts.Hosting;
using Saffron.Core.Definitions;
using Saffron.Core.Git;
using Saffron.Core.Hosting;
using Saffron.Core.Projects;
using Saffron.Core.Secrets;
using Saffron.Core.Storage;
using Saffron.Core.Text;

namespace Saffron.Core.Connections;

/// <summary>
/// What the Connections page shows and does (feature 0040): the user's file and those of projects, how their servers stand and which values are
/// kept, put together anew each time one of them changes. What concerns only a project's file is in <c>ConnectionSettingsService.Projects.cs</c>. Nothing is read, watched or asked while nobody looks. One change at a time, each decided on
/// the content the page showed. The log has which change it was and how it ended.
/// </summary>
/// <param name="forget">Forgets what Saffron keeps of these connections' tools and what threads allow of them; false when the store did not take all of it.</param>
[SuppressMessage("Design", "CA1001:Types that own disposable fields should be disposable", Justification = "The semaphore's wait handle is never asked for, so there is nothing to dispose.")]
internal sealed partial class ConnectionSettingsService(
    ConnectionsStore definitions, ConnectionFiles files, ProjectConnections projectFiles, ProjectService projects, IGitTool git, IConnectionServers servers, ConnectionValues values,
    AgentFolders agents, SeenConnectionTools tools, Func<Func<ConnectionRef, bool>, CancellationToken, Task<bool>> forget,
    string? homeDirectory, EngineLifecycle lifecycle, ILogger<ConnectionSettingsService> logger) : IConnectionSettings, IProjectConnections
{
    private const string ShownPath = $"~/{AppIdentity.GlobalFolderName}/{ConnectionsFile.FileName}";

    private readonly SemaphoreSlim _one = new(1, 1);

    /// <summary>The version the change that has its turn gave the file; null while it gave it none.</summary>
    private string? _written;

    /// <summary>The connections last seen without a value they need: when they have them all, why they didn't start before is no longer so.</summary>
    private readonly ConcurrentDictionary<ConnectionRef, bool> _lacking = new();

    /// <summary>What the keychain said is there, by value and way of running. Another one from each change on, so that an answer from before it is not kept.</summary>
    private volatile ConcurrentPresence _presence = new();

    private event Action? Pulsed;

    public async IAsyncEnumerable<ConnectionsState> ObserveAsync([EnumeratorCancellation] CancellationToken cancellationToken)
    {
        lifecycle.EnsureReady();
        Channel<bool> pulse = Channel.CreateBounded<bool>(new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropWrite });
        void Pulse() => pulse.Writer.TryWrite(true);

        // Before the first read, so nothing changes unseen between the two.
        servers.Changed += Pulse;
        agents.Changed += Pulse;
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
            agents.Changed -= Pulse;
            servers.Changed -= Pulse;
        }
    }

    public Task<ConnectionChange> AddAsync(string version, string id, string command, IReadOnlyList<string> arguments, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(id);
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(arguments);
        return ChangeAsync("add", async () =>
        {
            ConnectionRef connection = ConnectionRef.User(id);
            (ConnectionDefinition? there, ConnectionChange refused) = await FindAsync(version, connection, cancellationToken).ConfigureAwait(false);
            if (there is not null)
            {
                return new ConnectionChange(ConnectionChangeOutcome.NotAccepted, "There is a connection with this name already.");
            }

            if (refused.Outcome != ConnectionChangeOutcome.Gone)
            {
                return refused;
            }

            ConnectionDefinition meant = new(id, command, [.. arguments], new Dictionary<string, ConnectionSwitch>(), [], []);
            if (!CanEditCommand(meant))
            {
                return NotShowable();
            }

            // One of the same name was taken out by hand, or its removal was cut short: what was given of it is not this one's (AC-3).
            if (!await SavedAsync(() => ForgetAgentsAsync(connection)).ConfigureAwait(false) || !await SavedAsync(() => forget(each => each == connection, CancellationToken.None)).ConfigureAwait(false))
            {
                return NotSaved() with { Reason = "Saffron couldn't write its own database, so the connection wasn't added." };
            }

            ConnectionChange written = await WriteAsync(version, id, meant, cancellationToken).ConfigureAwait(false);
            if (written.IsDone && !servers.CanRun)
            {
                return written with { Reason = "The connection was added, but nothing was started: " + CannotRun };
            }

            if (written.IsDone)
            {
                await servers.RestartAsync(connection, cutOffCalls: true, cancellationToken).ConfigureAwait(false);
            }

            return written;
        }, cancellationToken);
    }

    public Task<ConnectionChange> RestartAsync(ConnectionRef connection, bool cutOffCalls, CancellationToken cancellationToken) => ChangeAsync("restart", async () =>
    {
        (ConnectionDefinition? now, ConnectionChange refused) = await FindAsync(version: null, connection, cancellationToken).ConfigureAwait(false);
        return now is null ? refused : await StartAsync(connection, cutOffCalls, cancellationToken).ConfigureAwait(false);
    }, cancellationToken);

    /// <summary>The file first: if that can't be written nothing is done, and with the connection out of it nothing starts its server again.</summary>
    public Task<ConnectionChange> RemoveAsync(string version, ConnectionRef connection, CancellationToken cancellationToken) => ChangeAsync("remove", version, connection, async _ =>
    {
        if (!connection.IsUsers)
        {
            return OnlyTheFile();
        }

        ConnectionChange written = await WriteAsync(version, connection.Id, null, cancellationToken).ConfigureAwait(false);
        if (!written.IsDone)
        {
            return written;
        }

        // The connection is gone from here on, so what is left of it goes too, whoever stops waiting.
        await servers.EndAsync(connection, forget: true, CancellationToken.None).ConfigureAwait(false);
        bool agentsGone = await SavedAsync(() => ForgetAgentsAsync(connection)).ConfigureAwait(false);
        ConnectionChange cleared = await ClearAsync(each => each == connection, deleteValues: true).ConfigureAwait(false);
        return agentsGone || !cleared.IsDone ? cleared : NotSaved();
    }, cancellationToken);

    /// <summary>Clears what is left of connections that are gone. Values that can't be deleted don't stop the rest.</summary>
    private async Task<ConnectionChange> ClearAsync(Func<ConnectionRef, bool> gone, bool deleteValues)
    {
        SecretStoreProblem kept = SecretStoreProblem.None;
        bool saved = !deleteValues || await SavedAsync(async () =>
        {
            kept = await DeleteValuesAsync(gone).ConfigureAwait(false);
            return true;
        }).ConfigureAwait(false);
        saved &= await SavedAsync(() => forget(gone, CancellationToken.None)).ConfigureAwait(false);
        return kept != SecretStoreProblem.None ? NotDeleted(kept)
            : saved ? ConnectionChange.Done : NotSaved();
    }

    private static async Task<bool> SavedAsync(Func<Task<bool>> write)
    {
        try
        {
            return await write().ConfigureAwait(false);
        }
        catch (Exception refused) when (IsNotSaved(refused))
        {
            return false;
        }
    }

    private async Task<bool> ForgetAgentsAsync(ConnectionRef connection)
    {
        await projectFiles.WriteAsync(new ForgetConnectionAgents(connection)).ConfigureAwait(false);
        return true;
    }

    /// <summary>The user changed how their connection is run, on the page, and the file has it: the projects' agents they gave it to have it still (AC-25).</summary>
    /// <returns><paramref name="written"/>; or that they are without it, when the store can't say so.</returns>
    private async Task<ConnectionChange> WithAgentsAsync(ConnectionChange written, ConnectionDefinition before, ConnectionDefinition after) =>
        before.ProjectAgents.Count == 0 || await SavedAsync(async () =>
        {
            await projectFiles.WriteAsync(new CarryConnectionAgents(before.Ref, before.RunsAsDigest(), after.RunsAsDigest())).ConfigureAwait(false);
            return true;
        }).ConfigureAwait(false)
            ? written
            : NotSaved() with { Reason = "The file was changed, but Saffron couldn't write its own database, so the projects' agents don't have this connection any more. Give it to them again." };

    /// <summary>Deletes every value of these connections that the keychain lets go.</summary>
    /// <returns>Why one is still there.</returns>
    private async Task<SecretStoreProblem> DeleteValuesAsync(Func<ConnectionRef, bool> of)
    {
        SecretStoreProblem kept = SecretStoreProblem.None;
        foreach (KeptConnectionValue value in values.All.Where(value => of(value.Connection)))
        {
            SecretStoreProblem problem = await values.DeleteAsync(value.Connection, value.Name, CancellationToken.None).ConfigureAwait(false);
            kept = problem == SecretStoreProblem.None ? kept : problem;
        }

        return kept;
    }

    public Task<ConnectionChange> SetToolAsync(string version, ConnectionRef connection, string tool, ConnectionSwitch choice, string? definition, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(tool);
        return ChangeAsync("tool", version, connection, async now =>
        {
            bool named = now.Tools.ContainsKey(tool);
            ConnectionTool? listed = StatusOf(now)?.Listed?.Tools.FirstOrDefault(each => string.Equals(each.Tool, tool, StringComparison.Ordinal));
            if (!named && listed is null)
            {
                return new ConnectionChange(ConnectionChangeOutcome.Gone);
            }

            // Ask is what a tool is without a word in the file, so none is written for it.
            ConnectionDefinition meant = !named && choice == ConnectionSwitch.Ask ? now : now with { Tools = new Dictionary<string, ConnectionSwitch>(now.Tools, StringComparer.Ordinal) { [tool] = choice } };
            Task<ConnectionChange> WriteThisAsync() => PutAsync(version, now, meant, cancellationToken);
            return choice != ConnectionSwitch.Allow ? await WriteThisAsync().ConfigureAwait(false)
                : await tools.AllowAsync(now, tool, string.Equals(listed?.Definition, definition, StringComparison.Ordinal) ? listed : null, WriteThisAsync, cancellationToken).ConfigureAwait(false);
        }, cancellationToken);
    }

    public Task<ConnectionChange> SetCommandAsync(string version, ConnectionRef connection, string command, IReadOnlyList<string> arguments, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(arguments);
        return ChangeAsync("command", version, connection, async now =>
        {
            if (!connection.IsUsers)
            {
                return OnlyTheFile();
            }

            if (!CanEditCommand(now))
            {
                return new ConnectionChange(ConnectionChangeOutcome.FormNotChangeable, "This command has a character that can't be seen. Open the file to change it.");
            }

            // The folders were allowed for the program it was (ADR 0083, amendment 1), as the values were entered for it.
            ConnectionDefinition meant = now with { Command = command, Arguments = [.. arguments], ProjectFolders = [] };
            if (!CanEditCommand(meant))
            {
                return NotShowable();
            }

            if (now.RunsAs(meant))
            {
                return ConnectionChange.Done;
            }

            ConnectionChange written = await tools.ReplaceAsync(meant, () => WriteAsync(version, connection.Id, meant, cancellationToken), cancellationToken).ConfigureAwait(false);
            if (written.IsDone)
            {
                servers.ValuesChanged(connection);
                return await WithAgentsAsync(written, now, meant).ConfigureAwait(false);
            }

            return written;
        }, cancellationToken);
    }

    public Task<ConnectionChange> TakeBackFolderAsync(string version, ConnectionRef connection, string folder, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(folder);
        return ChangeAsync("take back folder", version, connection, async now =>
        {
            if (!now.ProjectFolders.Contains(folder, StringComparer.Ordinal))
            {
                return new ConnectionChange(ConnectionChangeOutcome.Gone);
            }

            ConnectionChange written = await PutAsync(version, now, now with { ProjectFolders = [.. now.ProjectFolders.Where(each => !string.Equals(each, folder, StringComparison.Ordinal))] }, cancellationToken).ConfigureAwait(false);
            if (written.IsDone && servers.Statuses.Any(status => status.Definition.Ref == connection && status.Stage != ConnectionServerStage.Gone && status.Definition.ProjectFolders.Contains(folder, StringComparer.Ordinal)))
            {
                await servers.EndAsync(connection, forget: false, CancellationToken.None).ConfigureAwait(false);
                servers.Excuse(connection, ConnectionCodes.Ended);
            }

            return written;
        }, cancellationToken);
    }

    public Task<ConnectionChange> SetAgentAsync(string version, ConnectionRef connection, ConnectionAgentRef agent, bool given, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(agent);
        ConnectionAgent meant = agent.Root switch
        {
            ConnectionAgentRoot.Assistant => ConnectionAgent.Assistant,
            ConnectionAgentRoot.Saffron => new ConnectionAgent(DefinitionRootKind.Saffron, agent.Name),
            ConnectionAgentRoot.Home => new ConnectionAgent(DefinitionRootKind.Home, agent.Name),
            ConnectionAgentRoot.Project when agent.ProjectId is string project => ConnectionAgent.OfProject(project, agent.Name),
            _ => throw new ArgumentOutOfRangeException(nameof(agent)),
        };
        return ChangeAsync("agent", version, connection, now =>
            !connection.IsUsers || meant.Root == DefinitionRootKind.Project ? KeepAgentAsync(now, meant, given)
            : WriteAsync(version, connection.Id, given == now.Agents.Contains(meant) ? now
                : now with { Agents = given ? [.. now.Agents, meant] : [.. now.Agents.Where(each => each != meant)] }, cancellationToken), cancellationToken);
    }

    public Task<ConnectionChange> AllowFolderAsync(string version, ConnectionRef connection, string folder, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(folder);
        return ChangeAsync("folder", version, connection, async now =>
        {
            // Only what a start was refused for: the user answers a question, and the page can't be made to ask for another folder.
            if (!FoldersToAllow(now, StatusOf(now)).Contains(folder, StringComparer.Ordinal))
            {
                return new ConnectionChange(ConnectionChangeOutcome.Gone);
            }

            ConnectionChange written = await PutAsync(version, now, now with { ProjectFolders = [.. now.ProjectFolders, folder] }, cancellationToken).ConfigureAwait(false);
            return written.IsDone ? await StartAsync(connection, cutOffCalls: false, cancellationToken).ConfigureAwait(false) : written;
        }, cancellationToken);
    }

    public Task<ConnectionChange> SaveValueAsync(string version, ConnectionRef connection, string name, SecretText value, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(value);
        return ChangeAsync("save value", version, connection, async now =>
        {
            if ((ConnectionsFile.WhyNotAName(name) is not null ? NameNotAccepted : ConnectionValues.WhyNot(value)) is string reason)
            {
                return new ConnectionChange(ConnectionChangeOutcome.NotAccepted, reason);
            }

            return now.EnvironmentNames.Contains(name, StringComparer.Ordinal) ? await KeepAsync(now, name, value, cancellationToken).ConfigureAwait(false)
                : !connection.IsUsers ? OnlyTheFile()
                : await KeepNewAsync(version, now, name, value, cancellationToken).ConfigureAwait(false);
        }, cancellationToken);
    }

    /// <summary>Whatever comes of it the servers are told: from the moment the keychain is asked, the value a server has can be the old one.</summary>
    private async Task<ConnectionChange> KeepAsync(ConnectionDefinition connection, string name, SecretText value, CancellationToken cancellationToken)
    {
        try
        {
            SecretStoreProblem problem = await values.SaveAsync(connection, name, value, connection.ProjectId is string project ? projects.Find(project)?.Name : null, cancellationToken).ConfigureAwait(false);
            return problem == SecretStoreProblem.None ? ConnectionChange.Done
                : new ConnectionChange(ConnectionChangeOutcome.ValueNotKept, "The keychain didn't take the value, so it isn't kept.", problem);
        }
        catch (Exception refused) when (IsNotSaved(refused))
        {
            return NotSaved() with { Reason = "Saffron couldn't write its own database. The value in the keychain may have been replaced all the same. Enter it again." };
        }
        finally
        {
            servers.ValuesChanged(connection.Ref);
        }
    }

    /// <summary>
    /// The value first, as a name in the file with no value stops the connection; and before that, whether the file can take the name at all. When the
    /// name isn't written after all, the value goes again.
    /// </summary>
    private async Task<ConnectionChange> KeepNewAsync(string version, ConnectionDefinition now, string name, SecretText value, CancellationToken cancellationToken)
    {
        ConnectionDefinition listing = now with { EnvironmentNames = [.. now.EnvironmentNames, name] };
        ConnectionsEdit possible = await definitions.TryChangeAsync(version, now.Id, listing, cancellationToken).ConfigureAwait(false);
        ConnectionChange kept = possible.Text is null ? Told(possible) : await KeepAsync(listing, name, value, cancellationToken).ConfigureAwait(false);
        if (!kept.IsDone)
        {
            return kept;
        }

        ConnectionChange? listed = null;
        try
        {
            // The keychain has it, so nobody's going away stops the rest.
            listed = await WithNamesAsync(version, now, listing, CancellationToken.None).ConfigureAwait(false);
        }
        finally
        {
            if (_written is null)
            {
                SecretStoreProblem left = await values.DeleteAsync(now.Ref, name, CancellationToken.None).ConfigureAwait(false);
                listed = left == SecretStoreProblem.None ? listed : NotDeleted(left);
            }
        }

        return listed!;
    }

    public Task<ConnectionChange> UseKeptValuesAsync(string version, ConnectionRef connection, CancellationToken cancellationToken) => ChangeAsync("use kept values", version, connection, async now =>
    {
        await values.UseKeptAsync(now, cancellationToken).ConfigureAwait(false);
        servers.ValuesChanged(connection);
        return ConnectionChange.Done;
    }, cancellationToken);

    public Task<ConnectionChange> DeleteValueAsync(ConnectionRef connection, string name, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(name);
        return ChangeAsync("delete value", () => DeleteAsync(connection, name, cancellationToken), cancellationToken);
    }

    public Task<ConnectionChange> RemoveValueNameAsync(string version, ConnectionRef connection, string name, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(name);
        return ChangeAsync("remove value", version, connection, async now =>
        {
            if (!connection.IsUsers)
            {
                return OnlyTheFile();
            }

            if (!now.EnvironmentNames.Contains(name, StringComparer.Ordinal))
            {
                return new ConnectionChange(ConnectionChangeOutcome.Gone);
            }

            // The file first: it can refuse, and a value that is deleted is gone for good. One that is left is listed, as no connection has its name.
            ConnectionDefinition others = now with { EnvironmentNames = [.. now.EnvironmentNames.Where(each => !string.Equals(each, name, StringComparison.Ordinal))] };
            ConnectionChange written;
            try
            {
                written = await WithNamesAsync(version, now, others, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception refused) when (_written is not null && IsNotSaved(refused))
            {
                // The name is out of the file, so its value goes all the same.
                written = NotSaved() with { Reason = "The value was removed, but Saffron couldn't write its own database for the others. If one is asked for, press Use the kept values." };
            }

            if (_written is null)
            {
                return written;
            }

            ConnectionChange deleted = await DeleteAsync(connection, name, CancellationToken.None).ConfigureAwait(false);
            return deleted.Outcome is ConnectionChangeOutcome.Done or ConnectionChangeOutcome.Gone ? written : deleted;
        }, cancellationToken);
    }

    public async Task LookAgainAsync(bool mayPrompt, CancellationToken cancellationToken)
    {
        lifecycle.EnsureReady();
        if (mayPrompt)
        {
            await values.UnlockAsync(cancellationToken).ConfigureAwait(false);
        }

        LookAnew();
        Pulsed?.Invoke();
    }

    /// <summary>
    /// The keychain is asked again, and what a start that lacked a value said of it is forgotten: it may have been unlocked since. A value that is
    /// there and still isn't given has the next start say so again.
    /// </summary>
    private void LookAnew()
    {
        _presence = new ConcurrentPresence();
        foreach (ConnectionServerStatus status in servers.Statuses.Where(LacksValues))
        {
            servers.Excuse(status.Definition.Ref, ConnectionCodes.NeedsValues);
        }
    }

    private static bool LacksValues(ConnectionServerStatus status) => status is { Stage: ConnectionServerStage.Gone, Problem: ConnectionCodes.NeedsValues };

    private const string NameNotAccepted = "A value's name has letters, digits and underscores, doesn't begin with a digit, and isn't one that changes how programs load or whom they talk to.";

    // --- the state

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
        { CanRun = servers.CanRun };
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
            foreach (string name in connection.EnvironmentNames)
            {
                (ConnectionValueState state, SecretStoreProblem problem) = await PresenceAsync(looked.Presence, connection, name, cancellationToken).ConfigureAwait(false);
                looked.Keychain = looked.Keychain == SecretStoreProblem.None ? problem : looked.Keychain;
                shown.Add(new ConnectionValueRow(name, state));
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

            rows.Add(Row(connection, status, shown));
        }

        return rows;
    }

    /// <summary>
    /// Nothing uses it: its deletion failed, or the user's file has neither the connection nor the name any more, which only a file without a
    /// mistake there can say. Of a project's, the content accepted last has not, or there is none: also once the project is gone.
    /// </summary>
    private bool IsLeft(KeptConnectionValue value, ConnectionsRead read) =>
        value.Owed || (value.Connection.ProjectId is string project ? !IsInAccepted(project, value) : !read.Explains(value.Connection) && read.Find(value.Connection)?.EnvironmentNames.Contains(value.Name, StringComparer.Ordinal) != true);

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
            ProblemCode = code,
            CanEditCommand = connection.Ref.IsUsers && CanEditCommand(connection),
            CallsRunning = status?.Calls ?? 0,
            ToolsListed = listed is not null,
            Tools =
            [
                .. listed?.Tools.Select(tool => new ConnectionToolRow(tool.Tool, Drawn(tool.Tool), HiddenCharacters.Replace(tool.ServerDescription, keepLineBreaksAndTabs: true), connection.SwitchOf(tool.Tool), IsOffered: true) { Definition = tool.Definition }) ?? [],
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

    /// <summary>What is drawn of it is what is there. A line end counts too, as the page has one argument on each line.</summary>
    private static bool CanEditCommand(ConnectionDefinition connection) => connection.Arguments.Prepend(connection.Command).All(text => string.Equals(Drawn(text), text, StringComparison.Ordinal));

    private static ConnectionChange NotShowable() =>
        new(ConnectionChangeOutcome.NotAccepted, "The command or an argument has a line break or a character that can't be seen. Take it out, or write it in the file.");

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
    private static IReadOnlyList<string> FoldersToAllow(ConnectionDefinition now, ConnectionServerStatus? status) =>
        status is { Stage: ConnectionServerStage.Gone, Problem: ConnectionCodes.FolderNotAllowed } && status.Definition.RunsAs(now) ? [.. status.Folders.Except(now.ProjectFolders, StringComparer.Ordinal)] : [];

    private ConnectionServerStatus? StatusOf(ConnectionDefinition connection) => servers.Statuses.FirstOrDefault(status => status.Definition.Ref == connection.Ref && status.Definition.RunsAs(connection));

    // --- a change

    /// <summary>One change, alone. Whatever comes of it, the page is told to look again.</summary>
    private async Task<ConnectionChange> ChangeAsync(string what, Func<Task<ConnectionChange>> work, CancellationToken cancellationToken)
    {
        lifecycle.EnsureReady();
        await _one.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            _written = null;
            ConnectionChange change;
            try
            {
                change = await work().ConfigureAwait(false);
            }
            catch (Exception refused) when (IsNotSaved(refused))
            {
                change = NotSaved();
            }

            change = change with { Version = _written };
            Changed(logger, what, change.Outcome, change.Keychain);
            return change;
        }
        finally
        {
            _presence = new ConcurrentPresence();
            _one.Release();
            Pulsed?.Invoke();
        }
    }

    /// <summary>The database didn't take a write, or is closed.</summary>
    internal static bool IsNotSaved(Exception refused) => refused is StoreWriteException or InvalidOperationException or ChannelClosedException;

    /// <summary>One change of a connection the file has, when the file is right and still what the page showed.</summary>
    private Task<ConnectionChange> ChangeAsync(string what, string version, ConnectionRef connection, Func<ConnectionDefinition, Task<ConnectionChange>> work, CancellationToken cancellationToken) => ChangeAsync(what, async () =>
    {
        (ConnectionDefinition? now, ConnectionChange refused) = await FindAsync(version, connection, cancellationToken).ConfigureAwait(false);
        return now is null ? refused : await work(now).ConfigureAwait(false);
    }, cancellationToken);

    /// <summary>The connection as the file has it, when the file is right and still what the page showed.</summary>
    /// <param name="version">Null for a change that does not write the file.</param>
    /// <returns>The connection, or why there is none to change.</returns>
    private async Task<(ConnectionDefinition? Now, ConnectionChange Refused)> FindAsync(string? version, ConnectionRef connection, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);
        if (connection.ProjectId is string project)
        {
            return await FindOfProjectAsync(version, project, connection, cancellationToken).ConfigureAwait(false);
        }

        ConnectionsRead read = await files.ReadAsync(projectId: null, cancellationToken).ConfigureAwait(false);
        ConnectionChange refused = version is not null && ConnectionsStore.NotAsShown(read, version) is ConnectionsEdit not ? Told(not)
            : read.Explains(connection) ? new ConnectionChange(ConnectionChangeOutcome.FileHasProblem, ConnectionCodes.Sentence(ConnectionCodes.FileProblem))
            : new ConnectionChange(ConnectionChangeOutcome.Gone);
        return (refused.Outcome == ConnectionChangeOutcome.Gone ? read.Find(connection) : null, refused);
    }

    private async Task<ConnectionChange> WriteAsync(string version, string id, ConnectionDefinition? meant, CancellationToken cancellationToken)
    {
        ConnectionsEdit edit = await definitions.ChangeAsync(version, id, meant, cancellationToken).ConfigureAwait(false);
        _written = edit.Version ?? _written;
        return Told(edit);
    }

    private static ConnectionChange Told(ConnectionsEdit edit) =>
        edit.Outcome == ConnectionChangeOutcome.Done ? ConnectionChange.Done : new ConnectionChange(edit.Outcome, edit.Reason) { Line = edit.Line };

    /// <summary>
    /// Lists other names under <c>env</c>. It is the user's own doing, so the values that were for it before are for it still, and so is what they
    /// know of its tools.
    /// </summary>
    private async Task<ConnectionChange> WithNamesAsync(string version, ConnectionDefinition before, ConnectionDefinition after, CancellationToken cancellationToken)
    {
        ConnectionChange written = await tools.CarryAsync(before, after, () => WriteAsync(version, before.Id, after, cancellationToken), cancellationToken).ConfigureAwait(false);
        if (!written.IsDone)
        {
            return written;
        }

        written = await WithAgentsAsync(written, before, after).ConfigureAwait(false);
        await values.FollowAsync(before, after, CancellationToken.None).ConfigureAwait(false);
        return written;
    }

    /// <summary>In this order: given to nothing more, gone from the server that has it, gone from the keychain.</summary>
    private async Task<ConnectionChange> DeleteAsync(ConnectionRef connection, string name, CancellationToken cancellationToken)
    {
        if (!await values.WithdrawAsync(connection, name, cancellationToken).ConfigureAwait(false))
        {
            return new ConnectionChange(ConnectionChangeOutcome.Gone);
        }

        if (servers.Statuses.Any(status => status.Definition.Ref == connection && status.Definition.EnvironmentNames.Contains(name, StringComparer.Ordinal)))
        {
            await servers.EndAsync(connection, forget: false, cancellationToken).ConfigureAwait(false);
        }

        SecretStoreProblem problem = await values.DeleteAsync(connection, name, cancellationToken).ConfigureAwait(false);
        return problem == SecretStoreProblem.None ? ConnectionChange.Done : NotDeleted(problem);
    }

    private async Task<ConnectionChange> StartAsync(ConnectionRef connection, bool cutOffCalls, CancellationToken cancellationToken) =>
        !servers.CanRun ? new ConnectionChange(ConnectionChangeOutcome.NotAccepted, "Nothing was started: " + CannotRun)
            : await servers.RestartAsync(connection, cutOffCalls, cancellationToken).ConfigureAwait(false) ? ConnectionChange.Done
            : new ConnectionChange(ConnectionChangeOutcome.CallsRunning, "A call is running in it, and would be cut off.");

    private const string CannotRun = "Saffron can't run connections on this system.";

    private static ConnectionChange NotDeleted(SecretStoreProblem problem) =>
        new(ConnectionChangeOutcome.ValueNotDeleted, "The keychain didn't delete a value, so it is still there. No server is given it.", problem);

    private static ConnectionChange NotSaved() => new(ConnectionChangeOutcome.NotSaved, "Saffron couldn't write its own database, so not all of this was done.");

    [LoggerMessage(EventId = 9020, Level = LogLevel.Information, Message = "Connections page: {What}, {Outcome} ({Keychain})")]
    private static partial void Changed(ILogger logger, string what, ConnectionChangeOutcome outcome, SecretStoreProblem keychain);

    private sealed class ConcurrentPresence : ConcurrentDictionary<(SecretKey Key, string RunsAs), ConnectionValueState>;
}
