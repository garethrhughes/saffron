using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Threading.Channels;
using Microsoft.Extensions.Logging;
using Saffron.Contracts.Common;
using Saffron.Contracts.Connections;
using Saffron.Contracts.Hosting;
using Saffron.Core.Definitions;
using Saffron.Core.Hosting;
using Saffron.Core.Secrets;
using Saffron.Core.Storage;
using Saffron.Core.Text;

namespace Saffron.Core.Connections;

/// <summary>
/// What the Connections page shows and does (feature 0040, stream A): the user's file, how its servers stand and which values are kept, put
/// together anew each time one of them changes. Nothing is read, watched or asked while nobody looks. One change at a time, each decided on
/// the content the page showed. The log has which change it was and how it ended.
/// </summary>
/// <param name="forget">Forgets what Saffron keeps of a connection's tools and what threads allow of them; false when the store did not take all of it.</param>
[SuppressMessage("Design", "CA1001:Types that own disposable fields should be disposable", Justification = "The semaphore's wait handle is never asked for, so there is nothing to dispose.")]
internal sealed partial class ConnectionSettingsService(
    ConnectionsStore definitions, IConnectionServers servers, ConnectionValues values, AgentFolders agents, Func<ConnectionRef, CancellationToken, Task<bool>> forget,
    string? homeDirectory, EngineLifecycle lifecycle, ILogger<ConnectionSettingsService> logger) : IConnectionSettings
{
    private const string ShownPath = $"~/{AppIdentity.GlobalFolderName}/{ConnectionsFile.FileName}";

    private readonly SemaphoreSlim _one = new(1, 1);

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
        IDisposable? watch = definitions.Watch(Pulse);
        try
        {
            _presence = new ConcurrentPresence();
            while (true)
            {
                yield return await StateAsync(cancellationToken).ConfigureAwait(false);
                await pulse.Reader.ReadAsync(cancellationToken).ConfigureAwait(false);
            }
        }
        finally
        {
            watch?.Dispose();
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
            ConnectionChange written = await WriteAsync(version, id, meant, cancellationToken).ConfigureAwait(false);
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
    public Task<ConnectionChange> RemoveAsync(string version, ConnectionRef connection, CancellationToken cancellationToken) => ChangeAsync("remove", async () =>
    {
        (ConnectionDefinition? now, ConnectionChange refused) = await FindAsync(version, connection, cancellationToken).ConfigureAwait(false);
        if (now is null)
        {
            return refused;
        }

        ConnectionChange written = await WriteAsync(version, connection.Id, null, cancellationToken).ConfigureAwait(false);
        if (!written.IsDone)
        {
            return written;
        }

        // The connection is gone from here on, so what is left of it goes too, whoever stops waiting.
        await servers.EndAsync(connection, forget: true, CancellationToken.None).ConfigureAwait(false);
        SecretStoreProblem kept = SecretStoreProblem.None;
        foreach (KeptConnectionValue value in values.All.Where(value => value.Connection == connection))
        {
            SecretStoreProblem problem = await values.DeleteAsync(connection, value.Name, CancellationToken.None).ConfigureAwait(false);
            kept = problem == SecretStoreProblem.None ? kept : problem;
        }

        bool forgotten = await forget(connection, CancellationToken.None).ConfigureAwait(false);
        return kept != SecretStoreProblem.None ? NotDeleted(kept)
            : forgotten ? ConnectionChange.Done : NotSaved();
    }, cancellationToken);

    public Task<ConnectionChange> SetToolAsync(string version, ConnectionRef connection, string tool, ConnectionSwitch choice, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(tool);
        return EditAsync("tool", version, connection, now =>
        {
            bool named = now.Tools.ContainsKey(tool);
            if (!named && StatusOf(now)?.Listed?.Tools.Any(each => string.Equals(each.Tool, tool, StringComparison.Ordinal)) != true)
            {
                return null;
            }

            // Ask is what a tool is without a word in the file, so none is written for it.
            return !named && choice == ConnectionSwitch.Ask ? now : now with { Tools = new Dictionary<string, ConnectionSwitch>(now.Tools, StringComparer.Ordinal) { [tool] = choice } };
        }, cancellationToken);
    }

    public Task<ConnectionChange> SetAgentAsync(string version, ConnectionRef connection, ConnectionAgentRef agent, bool given, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(agent);
        ConnectionAgent meant = agent.Root switch
        {
            ConnectionAgentRoot.Assistant => ConnectionAgent.Assistant,
            ConnectionAgentRoot.Saffron => new ConnectionAgent(DefinitionRootKind.Saffron, agent.Name),
            _ => new ConnectionAgent(DefinitionRootKind.Home, agent.Name),
        };
        return EditAsync("agent", version, connection, now => given == now.Agents.Contains(meant) ? now
            : now with { Agents = given ? [.. now.Agents, meant] : [.. now.Agents.Where(each => each != meant)] }, cancellationToken);
    }

    public Task<ConnectionChange> AllowFolderAsync(string version, ConnectionRef connection, string folder, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(folder);
        return ChangeAsync("folder", async () =>
        {
            (ConnectionDefinition? now, ConnectionChange refused) = await FindAsync(version, connection, cancellationToken).ConfigureAwait(false);
            if (now is null)
            {
                return refused;
            }

            // Only what a start was refused for: the user answers a question, and the page can't be made to ask for another folder.
            if (!FoldersToAllow(now, StatusOf(now)).Contains(folder, StringComparer.Ordinal))
            {
                return new ConnectionChange(ConnectionChangeOutcome.Gone);
            }

            ConnectionChange written = await WriteAsync(version, connection.Id, now with { ProjectFolders = [.. now.ProjectFolders, folder] }, cancellationToken).ConfigureAwait(false);
            return written.IsDone ? await StartAsync(connection, cutOffCalls: false, cancellationToken).ConfigureAwait(false) : written;
        }, cancellationToken);
    }

    public Task<ConnectionChange> SaveValueAsync(string version, ConnectionRef connection, string name, SecretText value, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(value);
        return ChangeAsync("save value", async () =>
        {
            (ConnectionDefinition? now, ConnectionChange refused) = await FindAsync(version, connection, cancellationToken).ConfigureAwait(false);
            if (now is null)
            {
                return refused;
            }

            if ((ConnectionsFile.WhyNotAName(name) is not null ? NameNotAccepted : ConnectionValues.WhyNot(value)) is string reason)
            {
                return new ConnectionChange(ConnectionChangeOutcome.NotAccepted, reason);
            }

            if (!now.EnvironmentNames.Contains(name, StringComparer.Ordinal))
            {
                (ConnectionDefinition listing, ConnectionChange written) = await WithNamesAsync(version, now, [.. now.EnvironmentNames, name], cancellationToken).ConfigureAwait(false);
                if (!written.IsDone)
                {
                    return written;
                }

                now = listing;
            }

            SecretStoreProblem problem = await values.SaveAsync(now, name, value, cancellationToken).ConfigureAwait(false);
            servers.ValuesChanged(connection);
            return problem == SecretStoreProblem.None ? ConnectionChange.Done
                : new ConnectionChange(ConnectionChangeOutcome.ValueNotKept, "The keychain didn't take the value, so it isn't kept.", problem);
        }, cancellationToken);
    }

    public Task<ConnectionChange> UseKeptValuesAsync(string version, ConnectionRef connection, CancellationToken cancellationToken) => ChangeAsync("use kept values", async () =>
    {
        (ConnectionDefinition? now, ConnectionChange refused) = await FindAsync(version, connection, cancellationToken).ConfigureAwait(false);
        if (now is null)
        {
            return refused;
        }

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
        return ChangeAsync("remove value", async () =>
        {
            (ConnectionDefinition? now, ConnectionChange refused) = await FindAsync(version, connection, cancellationToken).ConfigureAwait(false);
            if (now is null)
            {
                return refused;
            }

            if (!now.EnvironmentNames.Contains(name, StringComparer.Ordinal))
            {
                return new ConnectionChange(ConnectionChangeOutcome.Gone);
            }

            // Whether the file can be changed at all, before a value is gone for good.
            string[] others = [.. now.EnvironmentNames.Where(each => !string.Equals(each, name, StringComparison.Ordinal))];
            ConnectionChange possible = Told(await definitions.TryChangeAsync(version, connection.Id, now with { EnvironmentNames = others }, cancellationToken).ConfigureAwait(false));
            if (!possible.IsDone)
            {
                return possible;
            }

            ConnectionChange deleted = await DeleteAsync(connection, name, cancellationToken).ConfigureAwait(false);
            return deleted.Outcome is ConnectionChangeOutcome.Done or ConnectionChangeOutcome.Gone
                ? (await WithNamesAsync(version, now, others, cancellationToken).ConfigureAwait(false)).Written
                : deleted;
        }, cancellationToken);
    }

    public async Task LookAgainAsync(bool mayPrompt, CancellationToken cancellationToken)
    {
        lifecycle.EnsureReady();
        if (mayPrompt)
        {
            await values.UnlockAsync(cancellationToken).ConfigureAwait(false);
        }

        _presence = new ConcurrentPresence();
        Pulsed?.Invoke();
    }

    private const string NameNotAccepted = "A value's name has letters, digits and underscores, doesn't begin with a digit, and isn't one that changes how programs load or whom they talk to.";

    // --- the state

    private async Task<ConnectionsState> StateAsync(CancellationToken cancellationToken)
    {
        ConcurrentPresence presence = _presence;
        ConnectionsRead read = await definitions.ReadAsync(cancellationToken).ConfigureAwait(false);
        Dictionary<ConnectionRef, ConnectionServerStatus> standing = servers.Statuses.ToDictionary(status => status.Definition.Ref);
        SecretStoreProblem keychain = SecretStoreProblem.None;
        List<ConnectionRow> rows = [];
        foreach (ConnectionDefinition connection in read.Connections)
        {
            List<ConnectionValueRow> shown = [];
            foreach (string name in connection.EnvironmentNames)
            {
                (ConnectionValueState state, SecretStoreProblem problem) = await PresenceAsync(presence, connection, name, cancellationToken).ConfigureAwait(false);
                keychain = keychain == SecretStoreProblem.None ? problem : keychain;
                shown.Add(new ConnectionValueRow(name, state));
            }

            rows.Add(Row(connection, standing.GetValueOrDefault(connection.Ref), shown));
        }

        ConnectionGroup users = new(
            null, ShownPath, homeDirectory is null ? null : Path.Combine(homeDirectory, AppIdentity.GlobalFolderName, ConnectionsFile.FileName), read.Version, rows,
            [.. read.Problems.Select(problem => new ConnectionFileProblem(problem.Id, problem.Line, problem.Reason))]);
        return new ConnectionsState([users], [.. values.All.Where(value => IsLeft(value, read)).Select(value => new ConnectionLeftover(value.Connection, value.Name)).OrderBy(left => left.Connection.Id, StringComparer.Ordinal).ThenBy(left => left.Name, StringComparer.Ordinal)], keychain);
    }

    /// <summary>
    /// Nothing uses it: its deletion failed, or the user's file has neither the connection nor the name any more, which only a file without a
    /// mistake there can say. Of a project's values only those whose deletion failed: whether a project's connection is there is stream C's to tell.
    /// </summary>
    private static bool IsLeft(KeptConnectionValue value, ConnectionsRead read) =>
        value.Owed || (value.Connection.IsUsers && !read.Explains(value.Connection) && read.Find(value.Connection)?.EnvironmentNames.Contains(value.Name, StringComparer.Ordinal) != true);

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
            null or { Problem: null or ConnectionCodes.Changed or ConnectionCodes.Unavailable } => (ConnectionRunState.NotRunning, null),
            { Problem: ConnectionCodes.FolderNotAllowed } => folders.Count > 0 ? (ConnectionRunState.NeedsAnswer, ConnectionCodes.FolderNotAllowed) : (ConnectionRunState.NotRunning, null),
            { Problem: string problem } => (ConnectionRunState.Failed, problem),
        };
        ConnectionOffer? listed = same?.Listed;
        HashSet<string> offered = [.. listed?.Tools.Select(tool => tool.Tool) ?? []];
        return new ConnectionRow(connection.Ref, Drawn(connection.Command), [.. connection.Arguments.Select(Drawn)], state)
        {
            Problem = code is null ? null : ConnectionCodes.Sentence(code),
            ProblemCode = code,
            CallsRunning = status?.Calls ?? 0,
            ToolsListed = listed is not null,
            Tools =
            [
                .. listed?.Tools.Select(tool => new ConnectionToolRow(tool.Tool, Drawn(tool.Tool), HiddenCharacters.Replace(tool.ServerDescription, keepLineBreaksAndTabs: true), connection.SwitchOf(tool.Tool), IsOffered: true)) ?? [],
                .. connection.Tools.Where(tool => !offered.Contains(tool.Key)).Select(tool => new ConnectionToolRow(tool.Key, Drawn(tool.Key), string.Empty, tool.Value, IsOffered: listed is null)),
            ],
            ToolsLeftOut = listed?.LeftOut ?? 0,
            HasMoreTools = listed?.Incomplete == true,
            Agents = [.. connection.Agents.Select(Shown)],
            Values = shown,
            FoldersToAllow = [.. folders.Select(Folder)],
            AllowedFolders = [.. connection.ProjectFolders.Select(Folder)],
        };
    }

    private static string Drawn(string text) => HiddenCharacters.Replace(text);

    private static ConnectionFolder Folder(string path) => new(path, Drawn(path));

    private static ConnectionAgentRef Shown(ConnectionAgent agent) => agent.Root switch
    {
        null => ConnectionAgentRef.Assistant,
        DefinitionRootKind.Saffron => new ConnectionAgentRef(ConnectionAgentRoot.Saffron, agent.Name ?? string.Empty),
        _ => new ConnectionAgentRef(ConnectionAgentRoot.Home, agent.Name ?? string.Empty),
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
            ConnectionChange change;
            try
            {
                change = await work().ConfigureAwait(false);
            }
            catch (Exception refused) when (refused is StoreWriteException or InvalidOperationException or ChannelClosedException)
            {
                change = NotSaved();
            }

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

    /// <param name="meant">The connection as it is to be; null when what was asked for is not there.</param>
    private Task<ConnectionChange> EditAsync(string what, string version, ConnectionRef connection, Func<ConnectionDefinition, ConnectionDefinition?> meant, CancellationToken cancellationToken) => ChangeAsync(what, async () =>
    {
        (ConnectionDefinition? now, ConnectionChange refused) = await FindAsync(version, connection, cancellationToken).ConfigureAwait(false);
        return now is null ? refused
            : meant(now) is ConnectionDefinition next ? await WriteAsync(version, connection.Id, next, cancellationToken).ConfigureAwait(false)
            : new ConnectionChange(ConnectionChangeOutcome.Gone);
    }, cancellationToken);

    /// <summary>The connection as the file has it, when the file is right and still what the page showed.</summary>
    /// <param name="version">Null for a change that does not write the file.</param>
    /// <returns>The connection, or why there is none to change.</returns>
    private async Task<(ConnectionDefinition? Now, ConnectionChange Refused)> FindAsync(string? version, ConnectionRef connection, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ConnectionsRead read = await definitions.ReadAsync(cancellationToken).ConfigureAwait(false);
        ConnectionChange refused = !connection.IsUsers ? new ConnectionChange(ConnectionChangeOutcome.Gone)
            : version is not null && ConnectionsStore.NotAsShown(read, version) is ConnectionsEdit not ? Told(not)
            : read.Explains(connection) ? new ConnectionChange(ConnectionChangeOutcome.FileHasProblem, ConnectionCodes.Sentence(ConnectionCodes.FileProblem))
            : new ConnectionChange(ConnectionChangeOutcome.Gone);
        return (refused.Outcome == ConnectionChangeOutcome.Gone ? read.Find(connection) : null, refused);
    }

    private async Task<ConnectionChange> WriteAsync(string version, string id, ConnectionDefinition? meant, CancellationToken cancellationToken) =>
        Told(await definitions.ChangeAsync(version, id, meant, cancellationToken).ConfigureAwait(false));

    private static ConnectionChange Told(ConnectionsEdit edit) =>
        edit.Outcome == ConnectionChangeOutcome.Done ? ConnectionChange.Done : new ConnectionChange(edit.Outcome, edit.Reason) { Line = edit.Line };

    /// <summary>Lists other names under <c>env</c>. It is the user's own doing, so the values that were for it before are for it still.</summary>
    private async Task<(ConnectionDefinition Now, ConnectionChange Written)> WithNamesAsync(string version, ConnectionDefinition before, IReadOnlyList<string> names, CancellationToken cancellationToken)
    {
        ConnectionDefinition after = before with { EnvironmentNames = names };
        ConnectionChange written = await WriteAsync(version, before.Id, after, cancellationToken).ConfigureAwait(false);
        if (written.IsDone)
        {
            await values.FollowAsync(before, after, CancellationToken.None).ConfigureAwait(false);
        }

        return (after, written);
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
        await servers.RestartAsync(connection, cutOffCalls, cancellationToken).ConfigureAwait(false) ? ConnectionChange.Done
            : new ConnectionChange(ConnectionChangeOutcome.CallsRunning, "A call is running in it, and would be cut off.");

    private static ConnectionChange NotDeleted(SecretStoreProblem problem) =>
        new(ConnectionChangeOutcome.ValueNotDeleted, "The keychain didn't delete a value, so it is still there. No server is given it.", problem);

    private static ConnectionChange NotSaved() => new(ConnectionChangeOutcome.NotSaved, "Saffron couldn't write its own database, so not all of this was done.");

    [LoggerMessage(EventId = 9020, Level = LogLevel.Information, Message = "Connections page: {What}, {Outcome} ({Keychain})")]
    private static partial void Changed(ILogger logger, string what, ConnectionChangeOutcome outcome, SecretStoreProblem keychain);

    private sealed class ConcurrentPresence : System.Collections.Concurrent.ConcurrentDictionary<(SecretKey Key, string RunsAs), ConnectionValueState>;
}
