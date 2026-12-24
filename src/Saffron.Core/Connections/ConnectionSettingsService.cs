using System.Diagnostics.CodeAnalysis;
using Saffron.Contracts.Common;
using Saffron.Contracts.Connections;
using Saffron.Core.Definitions;
using Saffron.Core.Hosting;
using Saffron.Core.Projects;
using Saffron.Core.Storage;

namespace Saffron.Core.Connections;

/// <summary>
/// What the Connections page does (feature 0040), each change decided on the content the page showed. What concerns only a project's connection is
/// in <c>ConnectionSettingsService.Projects.cs</c>; the user's answer about its file is <see cref="ProjectConnectionAnswers"/>'s.
/// </summary>
internal sealed partial class ConnectionSettingsService(
    ConnectionStates states, ConnectionChanges changes, ConnectionsStore definitions, ConnectionFiles files, ProjectConnections projectFiles, ProjectService projects, IConnectionServers servers,
    ConnectionValues values, SeenConnectionTools tools, ConnectionClearing clearing, EngineLifecycle lifecycle) : IConnectionSettings
{
    public IAsyncEnumerable<ConnectionsState> ObserveAsync(CancellationToken cancellationToken) => states.ObserveAsync(cancellationToken);

    public Task<ConnectionChange> AddAsync(string version, string id, string command, IReadOnlyList<string> arguments, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(id);
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(arguments);
        return changes.MakeAsync("add", async () =>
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
            if (!ConnectionStates.CanEditCommand(meant))
            {
                return NotShowable();
            }

            // One of the same name was taken out by hand, or its removal was cut short: what was given of it is not this one's (AC-3).
            if (!await ConnectionChanges.SavedAsync(() => clearing.ForgetAgentsAsync(connection)).ConfigureAwait(false) || !await ConnectionChanges.SavedAsync(() => clearing.ForgetToolsAsync(each => each == connection)).ConfigureAwait(false))
            {
                return ConnectionChanges.NotSaved() with { Reason = "Saffron couldn't write its own database, so the connection wasn't added." };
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

    public Task<ConnectionChange> RestartAsync(ConnectionRef connection, bool cutOffCalls, CancellationToken cancellationToken) => changes.MakeAsync("restart", async () =>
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
        bool agentsGone = await ConnectionChanges.SavedAsync(() => clearing.ForgetAgentsAsync(connection)).ConfigureAwait(false);
        ConnectionChange cleared = await clearing.ClearAsync(each => each == connection, deleteValues: true).ConfigureAwait(false);
        return agentsGone || !cleared.IsDone ? cleared : ConnectionChanges.NotSaved();
    }, cancellationToken);

    /// <summary>The user changed how their connection is run, on the page, and the file has it: the projects' agents they gave it to have it still (AC-25).</summary>
    /// <returns><paramref name="written"/>; or that they are without it, when the store can't say so.</returns>
    private async Task<ConnectionChange> WithAgentsAsync(ConnectionChange written, ConnectionDefinition before, ConnectionDefinition after) =>
        before.ProjectAgents.Count == 0 || await ConnectionChanges.SavedAsync(async () =>
        {
            await projectFiles.WriteAsync(new CarryConnectionAgents(before.Ref, before.RunsAsDigest(), after.RunsAsDigest())).ConfigureAwait(false);
            return true;
        }).ConfigureAwait(false)
            ? written
            : ConnectionChanges.NotSaved() with { Reason = "The file was changed, but Saffron couldn't write its own database, so the projects' agents don't have this connection any more. Give it to them again." };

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

            if (!ConnectionStates.CanEditCommand(now))
            {
                return new ConnectionChange(ConnectionChangeOutcome.FormNotChangeable, "This command has a character that can't be seen. Open the file to change it.");
            }

            // The folders were allowed for the program it was (ADR 0083, amendment 1), as the values were entered for it.
            ConnectionDefinition meant = now with { Command = command, Arguments = [.. arguments], ProjectFolders = [] };
            if (!ConnectionStates.CanEditCommand(meant))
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
            if (!ConnectionStates.FoldersToAllow(now, StatusOf(now)).Contains(folder, StringComparer.Ordinal))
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
        catch (Exception refused) when (ConnectionChanges.IsNotSaved(refused))
        {
            return ConnectionChanges.NotSaved() with { Reason = "Saffron couldn't write its own database. The value in the keychain may have been replaced all the same. Enter it again." };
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
        ConnectionChange kept = possible.Text is null ? ConnectionChanges.Told(possible) : await KeepAsync(listing, name, value, cancellationToken).ConfigureAwait(false);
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
            if (changes.Written is null)
            {
                SecretStoreProblem left = await values.DeleteAsync(now.Ref, name, CancellationToken.None).ConfigureAwait(false);
                listed = left == SecretStoreProblem.None ? listed : ConnectionChanges.NotDeleted(left);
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
        return changes.MakeAsync("delete value", () => DeleteAsync(connection, name, cancellationToken), cancellationToken);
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
            catch (Exception refused) when (changes.Written is not null && ConnectionChanges.IsNotSaved(refused))
            {
                // The name is out of the file, so its value goes all the same.
                written = ConnectionChanges.NotSaved() with { Reason = "The value was removed, but Saffron couldn't write its own database for the others. If one is asked for, press Use the kept values." };
            }

            if (changes.Written is null)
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

        states.LookAnew();
        states.Tell();
    }

    private const string NameNotAccepted = "A value's name has letters, digits and underscores, doesn't begin with a digit, and isn't one that changes how programs load or whom they talk to.";

    private static ConnectionChange NotShowable() =>
        new(ConnectionChangeOutcome.NotAccepted, "The command or an argument has a line break or a character that can't be seen. Take it out, or write it in the file.");

    private ConnectionServerStatus? StatusOf(ConnectionDefinition connection) => servers.Statuses.FirstOrDefault(status => status.Definition.Ref == connection.Ref && status.Definition.RunsAs(connection));

    /// <summary>One change of a connection the file has, when the file is right and still what the page showed.</summary>
    private Task<ConnectionChange> ChangeAsync(string what, string version, ConnectionRef connection, Func<ConnectionDefinition, Task<ConnectionChange>> work, CancellationToken cancellationToken) => changes.MakeAsync(what, async () =>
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
        ConnectionChange refused = version is not null && ConnectionsStore.NotAsShown(read, version) is ConnectionsEdit not ? ConnectionChanges.Told(not)
            : read.Explains(connection) ? new ConnectionChange(ConnectionChangeOutcome.FileHasProblem, ConnectionCodes.Sentence(ConnectionCodes.FileProblem))
            : new ConnectionChange(ConnectionChangeOutcome.Gone);
        return (refused.Outcome == ConnectionChangeOutcome.Gone ? read.Find(connection) : null, refused);
    }

    private async Task<ConnectionChange> WriteAsync(string version, string id, ConnectionDefinition? meant, CancellationToken cancellationToken)
    {
        ConnectionsEdit edit = await definitions.ChangeAsync(version, id, meant, cancellationToken).ConfigureAwait(false);
        changes.Written = edit.Version ?? changes.Written;
        return ConnectionChanges.Told(edit);
    }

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
        return problem == SecretStoreProblem.None ? ConnectionChange.Done : ConnectionChanges.NotDeleted(problem);
    }

    private async Task<ConnectionChange> StartAsync(ConnectionRef connection, bool cutOffCalls, CancellationToken cancellationToken) =>
        !servers.CanRun ? new ConnectionChange(ConnectionChangeOutcome.NotAccepted, "Nothing was started: " + CannotRun)
            : await servers.RestartAsync(connection, cutOffCalls, cancellationToken).ConfigureAwait(false) ? ConnectionChange.Done
            : new ConnectionChange(ConnectionChangeOutcome.CallsRunning, "A call is running in it, and would be cut off.");

    private const string CannotRun = "Saffron can't run connections on this system.";
}
