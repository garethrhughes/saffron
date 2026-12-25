using System.Security.Cryptography;
using Saffron.Contracts.Common;
using Saffron.Contracts.Connections;
using Saffron.Core.Definitions;
using Saffron.Core.Diagnostics;
using Saffron.Core.Hosting;

namespace Saffron.Core.Connections;

/// <inheritdoc cref="IConnectionImport"/>
/// <remarks>
/// What was read is in memory only, for one list at a time. Nothing of it is logged: the log has that an import was made and how it ended
/// (<see cref="ConnectionChanges"/>).
/// </remarks>
/// <param name="openRegular">As <see cref="DefinitionStore"/>'s: null where there is no such opener.</param>
internal sealed class ConnectionImportService(
    ConnectionChanges changes, ConnectionsStore definitions, IYamlReader yaml, IConnectionServers servers, ConnectionValues values, ConnectionClearing clearing, AgentFolders agents,
    Func<string, string, FileOpening>? openRegular, EngineLifecycle lifecycle) : IConnectionImport
{
    private const string NotRead = "The file couldn't be read.";

    private readonly Lock _gate = new();
    private Held? _held;
    private long _latest;

    private sealed record Held(string Id, IReadOnlyList<ImportCandidates> Rows)
    {
        public override string ToString() => nameof(Held);
    }

    public async Task<ConnectionImportRead> ReadAsync(string path, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(path);
        lifecycle.EnsureReady();
        long number = Begin();
        try
        {
            if (!Path.IsPathFullyQualified(path) || FolderPaths.Resolved(path) is not string real || Path.GetDirectoryName(real) is not string folder)
            {
                return new ConnectionImportRead(null, NotRead);
            }

            // Asked before and after: who can change a link on the way can do so in between.
            bool agentsCanWrite = agents.Reach(path) || agents.Reach(real);
            byte[] bytes = await DefinitionStore.ReadFileAsync(real, ImportFile.MaxBytes, cancellationToken, openRegular, inside: folder).ConfigureAwait(false);
            agentsCanWrite |= agents.Reach(path) || agents.Reach(real);
            IReadOnlyList<ImportedServer> found;
            try
            {
                found = ImportFile.Read(bytes);
            }
            finally
            {
                CryptographicOperations.ZeroMemory(bytes);
            }

            ConnectionsRead now = await definitions.ReadAsync(cancellationToken).ConfigureAwait(false);
            string[] taken = [.. now.Connections.Select(each => each.Id), .. now.Problems.Select(problem => problem.Id).OfType<string>()];
            Held held = new(Guid.NewGuid().ToString("N"), ImportRows.Of(yaml, found, taken, cancellationToken));
            if (!TryHold(held, number, cancellationToken))
            {
                return new ConnectionImportRead(null, "Another file was picked after this one.");
            }

            return new ConnectionImportRead(new ConnectionImport(held.Id, Text.ServerText.OnOneLine(Path.GetFileName(path)), [.. held.Rows.Select(row => row.Shown)], Math.Max(0, ConnectionsFile.MaxConnections - taken.Length))
            {
                AgentsCanWrite = agentsCanWrite,
            });
        }
        catch (DefinitionFormatException refused)
        {
            return new ConnectionImportRead(null, refused.Message, refused.Line);
        }
        catch (Exception failure) when (failure is FileNotFoundException or DirectoryNotFoundException)
        {
            return new ConnectionImportRead(null, "The file isn't there any more.");
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return new ConnectionImportRead(null, NotRead);
        }
    }

    public string? Show(string import, int row, ImportFormKind form, int hidden) =>
        Of(import)?.Rows.ElementAtOrDefault(row)?.Of(form) is { Definition: not null } candidate ? candidate.Hidden.ElementAtOrDefault(hidden) : null;

    public void Close(string import)
    {
        lock (_gate)
        {
            _held = _held?.Id == import ? null : _held;
        }
    }

    public async Task<ConnectionImportResult> AddAsync(string import, string version, IReadOnlyList<ImportChoice> choices, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(import);
        ArgumentNullException.ThrowIfNull(version);
        ArgumentNullException.ThrowIfNull(choices);
        ConnectionImportResult result = new(ConnectionChange.Done);
        ConnectionChange change = await changes.MakeAsync("import", async () =>
        {
            result = await AddAloneAsync(import, version, choices, cancellationToken).ConfigureAwait(false);
            return result.Change;
        }, cancellationToken).ConfigureAwait(false);
        return result with { Change = change };
    }

    private async Task<ConnectionImportResult> AddAloneAsync(string import, string version, IReadOnlyList<ImportChoice> choices, CancellationToken cancellationToken)
    {
        if (Of(import) is not Held held)
        {
            return new ConnectionImportResult(new ConnectionChange(ConnectionChangeOutcome.Gone, "This list was closed. Pick the file again."));
        }

        if (choices.Count == 0)
        {
            return Refused("Nothing is chosen.", null);
        }

        List<Meant> meant = [];
        foreach (ImportChoice choice in choices)
        {
            (Meant? one, string? reason) = MeantBy(held, choice, meant);
            if (one is null)
            {
                return Refused(reason, choice.Row);
            }

            meant.Add(one);
        }

        ConnectionDefinition[] added = [.. meant.Select(each => each.Definition)];
        (ConnectionsEdit possible, int? stopped) = await definitions.TryAddAsync(version, added, cancellationToken).ConfigureAwait(false);
        if (possible.Text is null)
        {
            return new ConnectionImportResult(ConnectionChanges.Told(possible), stopped is int at ? meant[at].Row : null);
        }

        // From here on nobody's going away stops the rest.
        if (await ClearLeftAsync([.. added.Select(each => each.Ref)]).ConfigureAwait(false) is ConnectionChange not)
        {
            return new ConnectionImportResult(not);
        }

        ConnectionsEdit written = await definitions.AddAsync(version, added, CancellationToken.None).ConfigureAwait(false);
        if (written.Outcome != ConnectionChangeOutcome.Done)
        {
            return new ConnectionImportResult(ConnectionChanges.Told(written));
        }

        changes.Written = written.Version;
        Close(import);
        (List<ImportedConnection> done, SecretStoreProblem keychain, bool isStopped) = await KeepAsync(meant).ConfigureAwait(false);
        return new ConnectionImportResult(ConnectionChange.Done) { Added = done, Keychain = keychain, IsDatabaseStopped = isStopped };
    }

    private static ConnectionImportResult Refused(string? reason, int? row) => new(new ConnectionChange(ConnectionChangeOutcome.NotAccepted, reason), row);

    /// <param name="Given">The values to keep, by their names as written.</param>
    private sealed record Meant(int Row, ConnectionDefinition Definition, IReadOnlyDictionary<string, SecretText> Given)
    {
        public override string ToString() => nameof(Meant);
    }

    private static (Meant? Meant, string? Reason) MeantBy(Held held, ImportChoice choice, IReadOnlyList<Meant> before)
    {
        if (held.Rows.ElementAtOrDefault(choice.Row)?.Of(choice.Form) is not { Definition: ConnectionDefinition definition } candidate)
        {
            return (null, "This server can't be added in this form.");
        }

        if (before.Any(each => each.Row == choice.Row))
        {
            return (null, "One server is chosen twice.");
        }

        if (!ConnectionToolNames.IsId(choice.Id))
        {
            return (null, ConnectionsFile.NotAName(choice.Id));
        }

        if (before.Any(each => each.Definition.Id == choice.Id))
        {
            return (null, "Two servers can't have one name.");
        }

        IReadOnlyList<ImportKey> keys = candidate.Shown.Keys;
        if (choice.Move.Any(hidden => keys.ElementAtOrDefault(hidden) is not { CanMove: true }) || choice.Move.Distinct().Count() != choice.Move.Count)
        {
            return (null, "A key can't be moved to the keychain from there.");
        }

        if (!choice.AsItIs && keys.Any(key => !choice.Move.Contains(key.Hidden)))
        {
            return (null, "It has what looks like a key. Move it to the keychain, or say that it is added as it is.");
        }

        CommandSetting[] moved = [.. choice.Move.Order().Select(hidden => candidate.Keys[hidden].Setting!)];
        Dictionary<string, SecretText> given = new(candidate.Values, StringComparer.Ordinal);
        foreach (CommandSetting setting in moved)
        {
            given[setting.Name] = new SecretText(setting.ValueIn(definition.Arguments));
        }

        ConnectionDefinition meant = definition with { Id = choice.Id };
        if (moved.Length > 0)
        {
            meant = meant with { Arguments = CommandSettings.Without(definition.Arguments, moved), EnvironmentNames = [.. definition.EnvironmentNames, .. moved.Select(setting => setting.Name)] };
        }

        return (new Meant(choice.Row, meant, given), null);
    }

    /// <summary>
    /// Connections of these names were taken out by hand, or their removal was cut short: their servers end, and what was given or allowed of them is not the new
    /// ones'. The values first (AC-32).
    /// </summary>
    /// <returns>Why nothing can be added; null when it can.</returns>
    private async Task<ConnectionChange?> ClearLeftAsync(IReadOnlyList<ConnectionRef> connections)
    {
        foreach (ConnectionRef connection in connections)
        {
            await servers.EndAsync(connection, forget: true, CancellationToken.None).ConfigureAwait(false);
        }

        SecretStoreProblem kept = SecretStoreProblem.None;
        bool saved = await ConnectionChanges.SavedAsync(async () =>
        {
            SecretStoreProblem access = await clearing.ForgetSignInsAsync(connections.Contains).ConfigureAwait(false);
            kept = await clearing.DeleteValuesAsync(connections.Contains).ConfigureAwait(false);
            kept = access == SecretStoreProblem.None ? kept : access;
            return true;
        }).ConfigureAwait(false);
        if (kept != SecretStoreProblem.None)
        {
            return new ConnectionChange(ConnectionChangeOutcome.ValueNotDeleted, "The keychain didn't delete a value or a sign-in of an earlier connection with one of these names, so nothing was added.", kept);
        }

        foreach (ConnectionRef connection in connections)
        {
            saved = saved && await ConnectionChanges.SavedAsync(() => clearing.ForgetAgentsAsync(connection)).ConfigureAwait(false);
        }

        saved = saved && await ConnectionChanges.SavedAsync(() => clearing.ForgetToolsAsync(connections.Contains)).ConfigureAwait(false);
        return saved ? null : ConnectionChanges.NotSaved() with { Reason = "Saffron couldn't write its own database, so nothing was added." };
    }

    /// <summary>
    /// Each value into the keychain, now that its connection is in the file. One that isn't taken is needed still. After a prompt that was closed, or a keychain that
    /// can't be reached, no other is asked for.
    /// </summary>
    private async Task<(List<ImportedConnection> Added, SecretStoreProblem Keychain, bool IsStopped)> KeepAsync(IReadOnlyList<Meant> meant)
    {
        List<ImportedConnection> added = [];
        SecretStoreProblem keychain = SecretStoreProblem.None;
        bool goesOn = true;
        bool isStopped = false;
        foreach (Meant each in meant)
        {
            List<string> needed = [];
            foreach (string name in each.Definition.WrittenNames)
            {
                bool isKept = false;
                if (goesOn && each.Given.TryGetValue(name, out SecretText? value))
                {
                    try
                    {
                        SecretStoreProblem problem = await values.SaveAsync(each.Definition, each.Definition.NameKey(name), value, projectName: null, CancellationToken.None).ConfigureAwait(false);
                        isKept = problem == SecretStoreProblem.None;
                        keychain = isKept ? keychain : problem;
                        goesOn = isKept || problem == SecretStoreProblem.Failed;
                    }
                    catch (Exception refused) when (ConnectionChanges.IsNotSaved(refused))
                    {
                        // The database takes nothing any more, so no other value can be kept either.
                        goesOn = false;
                        isStopped = true;
                    }
                }

                if (!isKept)
                {
                    needed.Add(name);
                }
            }

            added.Add(new ImportedConnection(each.Row, each.Definition.Ref, needed));
        }

        return (added, keychain, isStopped);
    }

    /// <summary>For tests.</summary>
    internal bool HoldsList
    {
        get
        {
            lock (_gate)
            {
                return _held is not null;
            }
        }
    }

    private Held? Of(string import)
    {
        lock (_gate)
        {
            return _held?.Id == import ? _held : null;
        }
    }

    /// <summary>One list at a time: what was held goes as soon as another file is picked.</summary>
    /// <returns>This reading's number.</returns>
    private long Begin()
    {
        lock (_gate)
        {
            _held = null;
            return ++_latest;
        }
    }

    /// <summary>Only for the file picked last, and for someone who still waits for it: nobody else could close it.</summary>
    private bool TryHold(Held held, long number, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (number != _latest)
            {
                return false;
            }

            _held = held;
            return true;
        }
    }
}
