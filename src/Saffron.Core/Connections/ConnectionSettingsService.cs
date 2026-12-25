using System.Diagnostics.CodeAnalysis;
using Saffron.Contracts.Common;
using Saffron.Contracts.Connections;
using Saffron.Core.Definitions;
using Saffron.Core.Hosting;
using Saffron.Core.Projects;
using Saffron.Core.Secrets;
using Saffron.Core.Storage;

namespace Saffron.Core.Connections;

/// <summary>
/// What the Connections page does (feature 0040), each change decided on the content the page showed. What concerns only a project's connection is
/// in <c>ConnectionSettingsService.Projects.cs</c>; the user's answer about its file is <see cref="ProjectConnectionAnswers"/>'s.
/// </summary>
internal sealed partial class ConnectionSettingsService(
    ConnectionStates states, ConnectionChanges changes, ConnectionsStore definitions, ConnectionFiles files, ProjectConnections projectFiles, ProjectService projects, IConnectionServers servers,
    ConnectionValues values, SignIns signIns, SeenConnectionTools tools, ConnectionClearing clearing, EngineLifecycle lifecycle) : IConnectionSettings
{
    public IAsyncEnumerable<ConnectionsState> ObserveAsync(CancellationToken cancellationToken) => states.ObserveAsync(cancellationToken);

    public Task<ConnectionChange> AddAsync(string version, string id, string command, IReadOnlyList<string> arguments, IReadOnlyList<ConnectionNewValue> values, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(id);
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(arguments);
        ArgumentNullException.ThrowIfNull(values);
        return AddAsync(version, new ConnectionDefinition(id, command, [.. arguments], new Dictionary<string, ConnectionSwitch>(), [], [.. values.Select(value => value.Name)]), values, cancellationToken);
    }

    public Task<ConnectionChange> AddWebAsync(string version, string id, string address, IReadOnlyList<ConnectionNewValue> values, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(id);
        ArgumentNullException.ThrowIfNull(address);
        ArgumentNullException.ThrowIfNull(values);
        return !WebAddress.TryRead(address, out WebAddress? read, out WebAddressFault fault) ? Task.FromResult(new ConnectionChange(ConnectionChangeOutcome.NotAccepted, WebAddress.Sentence(fault)))
            : AddAsync(version, ConnectionDefinition.OfWeb(id, new ConnectionWeb(read, [.. values.Select(value => value.Name)]), new Dictionary<string, ConnectionSwitch>(), []), AsSent(values), cancellationToken);
    }

    private Task<ConnectionChange> AddAsync(string version, ConnectionDefinition meant, IReadOnlyList<ConnectionNewValue> values, CancellationToken cancellationToken) =>
        changes.MakeAsync("add", async () =>
        {
            ConnectionRef connection = meant.Ref;
            (ConnectionDefinition? there, ConnectionChange refused) = await FindAsync(version, connection, cancellationToken).ConfigureAwait(false);
            if (there is not null)
            {
                return new ConnectionChange(ConnectionChangeOutcome.NotAccepted, "There is a connection with this name already.");
            }

            if (refused.Outcome != ConnectionChangeOutcome.Gone)
            {
                return refused;
            }

            if (meant.Web is null && !ConnectionStates.CanEditCommand(meant))
            {
                return NotShowable();
            }

            if (await WhyNotAsync(version, meant, [], values, cancellationToken).ConfigureAwait(false) is ConnectionChange not)
            {
                return not;
            }

            // One of the same name was taken out by hand, or its removal was cut short: what was given of it is not this one's (AC-3).
            if (!await ConnectionChanges.SavedAsync(() => clearing.ForgetAgentsAsync(connection)).ConfigureAwait(false) || !await ConnectionChanges.SavedAsync(() => clearing.ForgetToolsAsync(each => each == connection)).ConfigureAwait(false))
            {
                return ConnectionChanges.NotSaved() with { Reason = "Saffron couldn't write its own database, so the connection wasn't added." };
            }

            SecretStoreProblem left = SecretStoreProblem.None;
            if (!await ConnectionChanges.SavedAsync(async () => (left = await clearing.ForgetSignInsAsync(each => each == connection).ConfigureAwait(false)) == SecretStoreProblem.None).ConfigureAwait(false))
            {
                return left == SecretStoreProblem.None ? ConnectionChanges.NotSaved() with { Reason = "Saffron couldn't write its own database, so the connection wasn't added." }
                    : new ConnectionChange(ConnectionChangeOutcome.ValueNotDeleted, "The keychain didn't delete the sign-in of an earlier connection with this name, so nothing was added.", left);
            }

            ConnectionChange written = await KeepThenWriteAsync(meant, values, going => WriteAsync(version, meant.Id, meant, going), cancellationToken).ConfigureAwait(false);
            if (written.IsDone && !servers.CanRun)
            {
                return written with { Reason = "The connection was added, but nothing was started: " + CannotRun };
            }

            if (written.IsDone)
            {
                await servers.RestartAsync(connection, cutOffCalls: true, values.Count == 0 ? cancellationToken : CancellationToken.None).ConfigureAwait(false);
            }

            return written;
        }, cancellationToken);

    public Task<ConnectionChange> RestartAsync(string version, ConnectionRef connection, bool cutOffCalls, CancellationToken cancellationToken) => changes.MakeAsync("restart", async () =>
    {
        (ConnectionDefinition? now, ConnectionChange refused) = await FindAsync(version, connection, cancellationToken).ConfigureAwait(false);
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

    public Task<ConnectionChange> SetCommandAsync(string version, ConnectionRef connection, string command, IReadOnlyList<string> arguments, IReadOnlyList<ConnectionNewValue> values, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(arguments);
        ArgumentNullException.ThrowIfNull(values);
        return ChangeAsync("command", version, connection, now => ReplaceCommandAsync(version, now, command, arguments, values, cancellationToken), cancellationToken);
    }

    public Task<ConnectionChange> SetAddressAsync(string version, ConnectionRef connection, string address, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(address);
        return ChangeAsync("address", version, connection, async now =>
            now.Web is null ? new ConnectionChange(ConnectionChangeOutcome.FormNotChangeable, "This connection runs a command. Remove it, and add the web server as a new one.")
            : !WebAddress.TryRead(address, out WebAddress? read, out WebAddressFault fault) ? new ConnectionChange(ConnectionChangeOutcome.NotAccepted, WebAddress.Sentence(fault))
            : !read.IsEncrypted && now.Web.Headers.Count > 0 ? NoKeyOverHttp()
            : await ReplaceAsync(version, now, now with { Web = now.Web with { Address = read } }, [], cancellationToken).ConfigureAwait(false), cancellationToken);
    }

    public Task<ConnectionAddressCheck> CheckAddressAsync(string text, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(text);
        return Task.FromResult(WebAddress.TryRead(text, out WebAddress? read, out WebAddressFault fault) ? new ConnectionAddressCheck(ConnectionStates.Shown(read), null)
            : new ConnectionAddressCheck(null, WebAddress.Sentence(fault)));
    }

    /// <summary>What was typed as it will be sent (feature 0042, AC-16).</summary>
    private static ConnectionNewValue[] AsSent(IReadOnlyList<ConnectionNewValue> typed) => [.. typed.Select(each => each with { Value = HeaderValue.OfTyped(each.Name, each.Value).Value })];

    private static ConnectionChange NoKeyOverHttp() => new(ConnectionChangeOutcome.NotAccepted, "A key " + ConnectionsFile.NoKeyOverHttp);

    public Task<ConnectionChange> MoveSettingsAsync(string version, ConnectionRef connection, IReadOnlyList<ConnectionSettingPlace> settings, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(settings);
        return ChangeAsync("move settings", version, connection, async now =>
        {
            CommandSetting[] found = [.. CommandSettings.In(now.Command, now.Arguments).Where(each => settings.Contains(new ConnectionSettingPlace(each.Place, each.Name)))];
            if (found.Length == 0 || found.Length != settings.Count)
            {
                return new ConnectionChange(ConnectionChangeOutcome.Gone);
            }

            ConnectionNewValue[] values = [.. found.Select(setting => new ConnectionNewValue(setting.Name, new SecretText(setting.ValueIn(now.Arguments))))];
            return await ReplaceCommandAsync(version, now, now.Command, CommandSettings.Without(now.Arguments, found), values, cancellationToken).ConfigureAwait(false);
        }, cancellationToken);
    }

    /// <summary>
    /// Has <paramref name="now"/> run by another command. The folders were allowed for the program it was (ADR 0083, amendment 1), as the values it has were
    /// entered for it; <paramref name="given"/> are for the new one.
    /// </summary>
    private async Task<ConnectionChange> ReplaceCommandAsync(string version, ConnectionDefinition now, string command, IReadOnlyList<string> arguments, IReadOnlyList<ConnectionNewValue> given, CancellationToken cancellationToken)
    {
        if (!now.Ref.IsUsers)
        {
            return OnlyTheFile();
        }

        if (now.Web is not null)
        {
            return new ConnectionChange(ConnectionChangeOutcome.FormNotChangeable, "This connection is a web server. Remove it, and add the command as a new one.");
        }

        if (!ConnectionStates.CanEditCommand(now))
        {
            return new ConnectionChange(ConnectionChangeOutcome.FormNotChangeable, "This command has a character that can't be seen. Open the file to change it.");
        }

        ConnectionDefinition meant = now with { Command = command, Arguments = [.. arguments], ProjectFolders = [], EnvironmentNames = [.. now.EnvironmentNames, .. given.Select(value => value.Name)] };
        if (!ConnectionStates.CanEditCommand(meant))
        {
            return NotShowable();
        }

        return await ReplaceAsync(version, now, meant, given, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>The same for either kind, once what is to be there can be.</summary>
    private async Task<ConnectionChange> ReplaceAsync(string version, ConnectionDefinition now, ConnectionDefinition meant, IReadOnlyList<ConnectionNewValue> given, CancellationToken cancellationToken)
    {
        if (!now.Ref.IsUsers)
        {
            return OnlyTheFile();
        }

        if (now.RunsAs(meant))
        {
            return ConnectionChange.Done;
        }

        if (await WhyNotAsync(version, meant, now.ValueNames, given, cancellationToken).ConfigureAwait(false) is ConnectionChange not)
        {
            return not;
        }

        ConnectionChange written = await KeepThenWriteAsync(meant, given, going => tools.ReplaceAsync(meant, () => WriteAsync(version, now.Id, meant, going), going), cancellationToken).ConfigureAwait(false);
        if (written.IsDone)
        {
            servers.ValuesChanged(now.Ref);
            if (now.Web is not null)
            {
                await clearing.EndSignInAsync(each => each == now.Ref).ConfigureAwait(false);
                await signIns.ReviewAsync(now.Ref, CancellationToken.None).ConfigureAwait(false);
            }

            return await WithAgentsAsync(written, now, meant).ConfigureAwait(false);
        }

        return written;
    }

    /// <summary>Why <paramref name="meant"/> can't be written, or be given one of these values; null when it can. With no value the writing itself finds out.</summary>
    /// <param name="listed">The names the connection has already.</param>
    private async Task<ConnectionChange?> WhyNotAsync(string version, ConnectionDefinition meant, IReadOnlyList<string> listed, IReadOnlyList<ConnectionNewValue> given, CancellationToken cancellationToken)
    {
        if (given.Count == 0)
        {
            return null;
        }

        if (meant.Web is { Address.IsEncrypted: false })
        {
            return NoKeyOverHttp();
        }

        HashSet<string> names = new(listed, StringComparer.Ordinal);
        foreach (ConnectionNewValue value in given)
        {
            string? reason = WhyNotAName(meant, value.Name)
                ?? (!names.Add(meant.NameKey(value.Name)) ? "Two values can't have one name." : ConnectionValues.WhyNot(meant, value.Value));
            if (reason is not null)
            {
                return new ConnectionChange(ConnectionChangeOutcome.NotAccepted, reason);
            }
        }

        ConnectionsEdit possible = await definitions.TryChangeAsync(version, meant.Id, meant, cancellationToken).ConfigureAwait(false);
        return possible.Text is null ? ConnectionChanges.Told(possible) : null;
    }

    /// <summary>
    /// Each value into the keychain, for <paramref name="meant"/>, and then the file (issue #86, AC-44). All or nothing (AC-45): when the file isn't written, whatever
    /// the reason, those that were kept go again. Once it is, none does.
    /// </summary>
    private async Task<ConnectionChange> KeepThenWriteAsync(ConnectionDefinition meant, IReadOnlyList<ConnectionNewValue> given, Func<CancellationToken, Task<ConnectionChange>> write, CancellationToken cancellationToken)
    {
        List<string> kept = [];
        ConnectionChange? change = null;
        bool isLeft = false;
        try
        {
            foreach (ConnectionNewValue value in given)
            {
                // From the first one on nobody's going away stops the rest.
                CancellationToken going = kept.Count == 0 ? cancellationToken : CancellationToken.None;
                string name = meant.NameKey(value.Name);
                kept.Add(name);
                SecretStoreProblem problem = await values.SaveAsync(meant, name, value.Value, projectName: null, going).ConfigureAwait(false);
                if (problem != SecretStoreProblem.None)
                {
                    if (problem != SecretStoreProblem.Failed)
                    {
                        // It was never asked to take this one: what is there of that name, if anything, was there before.
                        kept.Remove(name);
                    }

                    change = new ConnectionChange(ConnectionChangeOutcome.ValueNotKept, "The keychain didn't take a value.", problem);
                    break;
                }
            }

            change ??= await write(given.Count == 0 ? cancellationToken : CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception refused) when (given.Count > 0 && changes.Written is null && ConnectionChanges.IsNotSaved(refused))
        {
            change = ConnectionChanges.NotSaved() with { Reason = "Saffron couldn't write its own database." };
        }
        finally
        {
            if (changes.Written is null)
            {
                isLeft = await TakeBackAsync(meant.Ref, kept).ConfigureAwait(false);
            }
        }

        return change with { LeavesValue = isLeft };
    }

    /// <summary>Deletes values again that nobody pressed to delete, so with no prompt.</summary>
    /// <returns>Whether one is there still, or may be. It is given to nothing, and is listed.</returns>
    private async Task<bool> TakeBackAsync(ConnectionRef connection, IReadOnlyList<string> names)
    {
        bool isLeft = false;
        foreach (string name in names)
        {
            isLeft |= !await ConnectionChanges.SavedAsync(async () =>
                await values.DeleteAsync(connection, name, CancellationToken.None, SecretPrompt.Never).ConfigureAwait(false) == SecretStoreProblem.None).ConfigureAwait(false);
        }

        return isLeft;
    }

    public Task<int> ProgramLengthAsync(string text, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(text);
        return Task.Run(() => ProgramLength.Of(text), cancellationToken);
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
            SecretText sent = now.Web is null ? value : HeaderValue.OfTyped(name, value).Value;
            if ((WhyNotAName(now, name) ?? ConnectionValues.WhyNot(now, sent)) is string reason)
            {
                return new ConnectionChange(ConnectionChangeOutcome.NotAccepted, reason);
            }

            if (now.Web is { Address.IsEncrypted: false })
            {
                return NoKeyOverHttp();
            }

            return now.ValueNames.Contains(now.NameKey(name), StringComparer.Ordinal) ? await KeepAsync(now, now.NameKey(name), sent, cancellationToken).ConfigureAwait(false)
                : !connection.IsUsers ? OnlyTheFile()
                : await KeepNewAsync(version, now, name, sent, cancellationToken).ConfigureAwait(false);
        }, cancellationToken);
    }

    private static string? WhyNotAName(ConnectionDefinition connection, string name) =>
        connection.Web is null ? ConnectionsFile.WhyNotAName(name) is null ? null : NameNotAccepted : ConnectionsFile.WhyNotAHeader(name) is null ? null : HeaderNotAccepted;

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
        ConnectionDefinition listing = now.Listing([.. now.WrittenNames, name]);
        ConnectionsEdit possible = await definitions.TryChangeAsync(version, now.Id, listing, cancellationToken).ConfigureAwait(false);
        ConnectionChange kept = possible.Text is null ? ConnectionChanges.Told(possible) : await KeepAsync(listing, now.NameKey(name), value, cancellationToken).ConfigureAwait(false);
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
                SecretStoreProblem left = await values.DeleteAsync(now.Ref, now.NameKey(name), CancellationToken.None).ConfigureAwait(false);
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

            if (!now.ValueNames.Contains(now.NameKey(name), StringComparer.Ordinal))
            {
                return new ConnectionChange(ConnectionChangeOutcome.Gone);
            }

            // The file first: it can refuse, and a value that is deleted is gone for good. One that is left is listed, as no connection has its name.
            ConnectionDefinition others = now.Listing(now.WrittenNames.Where(each => now.NameKey(each) != now.NameKey(name)));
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

            ConnectionChange deleted = await DeleteAsync(connection, now.NameKey(name), CancellationToken.None).ConfigureAwait(false);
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

    private const string HeaderNotAccepted = "A header's name has letters, digits and hyphens, at most 64, and isn't one that says how a message is read, where it goes or whom it is from.";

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
    /// Lists other names under <c>env</c> or <c>headers</c>. It is the user's own doing, so the values that were for it before are for it still, and so is what they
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

        if (servers.Statuses.Any(status => status.Definition.Ref == connection && status.Definition.ValueNames.Contains(name, StringComparer.Ordinal)))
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
