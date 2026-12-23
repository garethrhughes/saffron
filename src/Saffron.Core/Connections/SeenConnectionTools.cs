using System.Diagnostics.CodeAnalysis;
using Saffron.Contracts.Connections;
using Saffron.Core.Storage;

namespace Saffron.Core.Connections;

/// <summary>How a tool on Allow differs from when it was first seen so. Both false when it differs in neither way.</summary>
internal sealed record ConnectionToolChange(bool Description, bool Schema)
{
    /// <summary>Nobody has seen how it is described: it was set to Allow without that, or its connection was given another command since.</summary>
    public bool IsNew { get; init; }
}

/// <summary>
/// How each tool on Allow was described when it was first seen so, or as the user accepted it since (feature 0039, AC-10), in Saffron's own
/// database: never in the user's file. With another command its connection is another program, and what is there then is the first again.
/// Holds digests only.
/// What the user does on the page is put down here as they do it (feature 0040, AC-29 and AC-30), so that Allow is for what they saw.
/// </summary>
[SuppressMessage("Design", "CA1001:Types that own disposable fields should be disposable", Justification = "The semaphore's wait handle is never asked for, so there is nothing to dispose.")]
internal sealed class SeenConnectionTools(IThreadStore store, TimeProvider time)
{
    // One reader or writer at a time, so two threads that see a tool first keep one description.
    private readonly SemaphoreSlim _one = new(1, 1);
    private readonly Dictionary<ConnectionToolKey, KeptConnectionDefinition> _kept = [];
    private bool _loaded;

    /// <summary>In place of a digest: what this is of was not shown to the user, so it equals nothing.</summary>
    private const string NotShown = "-";

    /// <summary>
    /// A turn is about to be offered <paramref name="tools"/>: those on Allow are seen now, if they were not before. One taken off Allow starts again
    /// when it is put back in the file.
    /// </summary>
    /// <param name="read">Reads the file, which can be another since the turn read it: what the page put down here with its change is not this turn's to take away.</param>
    public Task OfferedAsync(IReadOnlyList<ConnectionDefinition> granted, IReadOnlyList<OfferedConnectionTool> tools, Func<CancellationToken, Task<ConnectionsRead>> read, CancellationToken cancellationToken) => AloneAsync(
        async () =>
        {
            ConnectionsRead file = await read(cancellationToken).ConfigureAwait(false);
            Dictionary<ConnectionRef, ConnectionDefinition> connections = granted.Select(connection => (Offered: connection, Now: file.Find(connection.Ref)))
                .Where(each => each.Now?.RunsAs(each.Offered) == true).ToDictionary(each => each.Offered.Ref, each => each.Now!);
            List<WriteOp> ops = [.. _kept.Keys.Where(key => connections.GetValueOrDefault(key.Connection) is ConnectionDefinition connection && connection.SwitchOf(key.Tool) != ConnectionSwitch.Allow).Select(key => new ForgetConnectionDefinition(key))];
            ops.AddRange(tools
                .Where(tool => tool.Switch == ConnectionSwitch.Allow && connections.GetValueOrDefault(tool.Tool.Connection)?.SwitchOf(tool.Tool.Tool) == ConnectionSwitch.Allow)
                .Select(tool => FirstSeen(connections[tool.Tool.Connection], tool.Tool)).OfType<WriteOp>());
            await WriteAsync(ops).ConfigureAwait(false);
            return true;
        },
        cancellationToken);

    /// <summary>How <paramref name="tool"/>, on Allow, differs from what is kept of it; null when it does not. One not seen before is seen now, and kept before this answers.</summary>
    /// <param name="connection">The connection as it was just read, whose command is the one the tool was offered by.</param>
    /// <param name="read">As for <see cref="OfferedAsync"/>. When the file is another by now, nothing is kept and the tool is not known.</param>
    public Task<ConnectionToolChange?> ChangeAsync(ConnectionDefinition connection, ConnectionTool tool, Func<CancellationToken, Task<ConnectionsRead>> read, CancellationToken cancellationToken) => AloneAsync(
        async () =>
        {
            if (FirstSeen(connection, tool) is WriteOp first)
            {
                if ((await read(cancellationToken).ConfigureAwait(false)).Find(connection.Ref) is not ConnectionDefinition now || !now.RunsAs(connection) || now.SwitchOf(tool.Tool) != ConnectionSwitch.Allow)
                {
                    return new ConnectionToolChange(Description: true, Schema: true) { IsNew = true };
                }

                await WriteAsync([first]).ConfigureAwait(false);
            }

            KeptConnectionDefinition kept = _kept[KeyOf(tool)];
            bool description = !string.Equals(kept.Description, tool.DescriptionDigest, StringComparison.Ordinal);
            bool schema = !string.Equals(kept.Schema, tool.SchemaDigest, StringComparison.Ordinal);
            bool same = kept.Definition.Length == 0 ? !description && !schema : string.Equals(kept.Definition, tool.Definition, StringComparison.Ordinal);
            return same ? null : new ConnectionToolChange(description, schema) { IsNew = string.Equals(kept.Description, NotShown, StringComparison.Ordinal) };
        },
        cancellationToken);

    /// <summary>
    /// The user sets a tool to Allow on the page, with <paramref name="write"/> (feature 0040, AC-30): what counts is the tool as the page showed it.
    /// </summary>
    /// <param name="shown">The tool of that definition as its server listed it; null when it is not known, or the page showed none.</param>
    public Task<ConnectionChange> AllowAsync(ConnectionDefinition connection, string tool, ConnectionTool? shown, Func<Task<ConnectionChange>> write, CancellationToken cancellationToken) =>
        ChangeAsync([shown is null ? NothingSeen(connection, tool) : Kept(shown, connection.RunsAsDigest())], write, cancellationToken);

    /// <summary>The user gives the connection another command on the page (AC-29): another program, so nothing is known of its tools. Each on Allow asks once.</summary>
    public Task<ConnectionChange> ReplaceAsync(ConnectionDefinition after, Func<Task<ConnectionChange>> write, CancellationToken cancellationToken) =>
        ChangeAsync([.. after.Tools.Where(tool => tool.Value == ConnectionSwitch.Allow).Select(tool => NothingSeen(after, tool.Key))], write, cancellationToken);

    /// <summary>
    /// The user adds or takes out a value's name on the page (AC-30). The definitions are others by that alone; how the server describes its tools
    /// is kept, and is what counts from here on.
    /// </summary>
    public Task<ConnectionChange> CarryAsync(ConnectionDefinition before, ConnectionDefinition after, Func<Task<ConnectionChange>> write, CancellationToken cancellationToken)
    {
        string old = before.RunsAsDigest();
        return ChangeAsync(
            kept => [.. kept.Where(each => each.Key.Connection == before.Ref && string.Equals(each.RunsAs, old, StringComparison.Ordinal)).Select(each => each with { RunsAs = after.RunsAsDigest(), Definition = string.Empty })],
            write, cancellationToken);
    }

    private static KeptConnectionDefinition NothingSeen(ConnectionDefinition connection, string tool) => new(new ConnectionToolKey(connection.Ref, tool), connection.RunsAsDigest(), string.Empty, NotShown, NotShown);

    private Task<ConnectionChange> ChangeAsync(IReadOnlyList<KeptConnectionDefinition> meant, Func<Task<ConnectionChange>> write, CancellationToken cancellationToken) => ChangeAsync(_ => meant, write, cancellationToken);

    /// <summary>
    /// Puts down what is known of the tools after the user's change, and then makes it: a call that comes between the two asks. No turn or call
    /// is decided meanwhile. When the file isn't written, what was known before is so again.
    /// </summary>
    private Task<ConnectionChange> ChangeAsync(Func<IEnumerable<KeptConnectionDefinition>, IReadOnlyList<KeptConnectionDefinition>> meant, Func<Task<ConnectionChange>> write, CancellationToken cancellationToken) => AloneAsync(
        async () =>
        {
            IReadOnlyList<KeptConnectionDefinition> next = meant(_kept.Values);
            List<WriteOp> back = [.. next.Select(each => _kept.TryGetValue(each.Key, out KeptConnectionDefinition? before) ? new KeepConnectionDefinition(before, time.GetUtcNow()) : (WriteOp)new ForgetConnectionDefinition(each.Key))];
            await WriteAsync([.. next.Select(each => new KeepConnectionDefinition(each, time.GetUtcNow()))]).ConfigureAwait(false);
            bool written = false;
            try
            {
                ConnectionChange change = await write().ConfigureAwait(false);
                written = change.IsDone;
                return change;
            }
            finally
            {
                if (!written)
                {
                    await WriteAsync(back).ConfigureAwait(false);
                }
            }
        },
        cancellationToken);

    /// <summary>
    /// The user accepted a tool as its card showed it, and the store has it. When the page gave its connection another command while the card was
    /// open, that says nothing of the new one: what the page put down is put back.
    /// </summary>
    public Task AcceptedAsync(KeptConnectionDefinition accepted) => AloneAsync(
        async () =>
        {
            if (_kept.TryGetValue(accepted.Key, out KeptConnectionDefinition? kept) && !string.Equals(kept.RunsAs, accepted.RunsAs, StringComparison.Ordinal))
            {
                await WriteAsync([new KeepConnectionDefinition(kept, time.GetUtcNow())]).ConfigureAwait(false);
                return false;
            }

            _kept[accepted.Key] = accepted;
            return true;
        },
        CancellationToken.None);

    /// <summary>Forgets what is kept of any connection of <paramref name="projectId"/>'s, or of the user's for null, but <paramref name="connections"/>. What is another file's stays.</summary>
    public Task KeepOnlyAsync(string? projectId, IReadOnlyCollection<ConnectionRef> connections, CancellationToken cancellationToken) => AloneAsync(
        async () =>
        {
            await WriteAsync([.. _kept.Keys.Where(key => string.Equals(key.Connection.ProjectId, projectId, StringComparison.Ordinal) && !connections.Contains(key.Connection)).Select(key => new ForgetConnectionDefinition(key))]).ConfigureAwait(false);
            return true;
        },
        cancellationToken);

    /// <summary>Forgets what is kept of <paramref name="connection"/>, which the user removed.</summary>
    public Task ForgetAsync(ConnectionRef connection, CancellationToken cancellationToken) => AloneAsync(
        async () =>
        {
            await WriteAsync([.. _kept.Keys.Where(key => key.Connection == connection).Select(key => new ForgetConnectionDefinition(key))]).ConfigureAwait(false);
            return true;
        },
        cancellationToken);

    public static ConnectionToolKey KeyOf(ConnectionTool tool) => new(tool.Connection, tool.Tool);

    /// <summary>What is kept of <paramref name="tool"/> as it is now.</summary>
    public static KeptConnectionDefinition Kept(ConnectionTool tool, string runsAs) => new(KeyOf(tool), runsAs, tool.Definition, tool.DescriptionDigest, tool.SchemaDigest);

    private KeepConnectionDefinition? FirstSeen(ConnectionDefinition connection, ConnectionTool tool)
    {
        string runsAs = connection.RunsAsDigest();
        return _kept.TryGetValue(KeyOf(tool), out KeptConnectionDefinition? kept) && string.Equals(kept.RunsAs, runsAs, StringComparison.Ordinal)
            ? null
            : new KeepConnectionDefinition(Kept(tool, runsAs), time.GetUtcNow());
    }

    /// <summary>What the store refuses is not kept here either.</summary>
    private async Task WriteAsync(List<WriteOp> ops)
    {
        if (ops.Count == 0)
        {
            return;
        }

        await store.WriteAsync(new WriteCommand([.. ops], Flush: true), CancellationToken.None).ConfigureAwait(false);
        foreach (WriteOp op in ops)
        {
            if (op is KeepConnectionDefinition { Kept: var kept })
            {
                _kept[kept.Key] = kept;
            }
            else if (op is ForgetConnectionDefinition { Key: var gone })
            {
                _kept.Remove(gone);
            }
        }
    }

    private async Task<T> AloneAsync<T>(Func<Task<T>> work, CancellationToken cancellationToken)
    {
        await _one.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (!_loaded)
            {
                foreach (KeptConnectionDefinition kept in await store.ReadConnectionDefinitionsAsync(cancellationToken).ConfigureAwait(false))
                {
                    _kept[kept.Key] = kept;
                }

                _loaded = true;
            }

            return await work().ConfigureAwait(false);
        }
        finally
        {
            _one.Release();
        }
    }
}
