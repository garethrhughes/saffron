using System.Diagnostics.CodeAnalysis;
using Saffron.Contracts.Connections;
using Saffron.Core.Storage;

namespace Saffron.Core.Connections;

/// <summary>How a tool on Allow differs from when it was first seen so. Both false when it differs in neither way.</summary>
internal sealed record ConnectionToolChange(bool Description, bool Schema);

/// <summary>
/// How each tool on Allow was described when it was first seen so, or as the user accepted it since (feature 0039, AC-10), in Saffron's own
/// database: never in the user's file. With another command its connection is another program, and what is there then is the first again.
/// Holds digests only.
/// </summary>
[SuppressMessage("Design", "CA1001:Types that own disposable fields should be disposable", Justification = "The semaphore's wait handle is never asked for, so there is nothing to dispose.")]
internal sealed class SeenConnectionTools(IThreadStore store, TimeProvider time)
{
    // One reader or writer at a time, so two threads that see a tool first keep one description.
    private readonly SemaphoreSlim _one = new(1, 1);
    private readonly Dictionary<ConnectionToolKey, KeptConnectionDefinition> _kept = [];
    private bool _loaded;

    /// <summary>A turn is about to be offered <paramref name="tools"/>: those on Allow are seen now, if they were not before. One taken off Allow starts again when it is put back.</summary>
    public Task OfferedAsync(IReadOnlyList<ConnectionDefinition> granted, IReadOnlyList<OfferedConnectionTool> tools, CancellationToken cancellationToken) => AloneAsync(
        async () =>
        {
            Dictionary<ConnectionRef, ConnectionDefinition> connections = granted.ToDictionary(connection => connection.Ref);
            List<WriteOp> ops = [.. _kept.Keys.Where(key => connections.GetValueOrDefault(key.Connection) is ConnectionDefinition connection && connection.SwitchOf(key.Tool) != ConnectionSwitch.Allow).Select(key => new ForgetConnectionDefinition(key))];
            ops.AddRange(tools.Where(tool => tool.Switch == ConnectionSwitch.Allow).Select(tool => FirstSeen(connections[tool.Tool.Connection], tool.Tool)).OfType<WriteOp>());
            await WriteAsync(ops).ConfigureAwait(false);
            return true;
        },
        cancellationToken);

    /// <summary>How <paramref name="tool"/>, on Allow, differs from what is kept of it; null when it does not. One not seen before is seen now, and kept before this answers.</summary>
    /// <param name="connection">The connection as it is in the file, whose command is the one the tool was offered by.</param>
    public Task<ConnectionToolChange?> ChangeAsync(ConnectionDefinition connection, ConnectionTool tool, CancellationToken cancellationToken) => AloneAsync(
        async () =>
        {
            if (FirstSeen(connection, tool) is WriteOp first)
            {
                await WriteAsync([first]).ConfigureAwait(false);
            }

            KeptConnectionDefinition kept = _kept[KeyOf(tool)];
            return string.Equals(kept.Definition, tool.Definition, StringComparison.Ordinal)
                ? null
                : new ConnectionToolChange(!string.Equals(kept.Description, tool.DescriptionDigest, StringComparison.Ordinal), !string.Equals(kept.Schema, tool.SchemaDigest, StringComparison.Ordinal));
        },
        cancellationToken);

    /// <summary>The user accepted a tool as it is now, and the store has it.</summary>
    public Task AcceptedAsync(KeptConnectionDefinition accepted) => AloneAsync(() => Task.FromResult(_kept[accepted.Key] = accepted), CancellationToken.None);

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
