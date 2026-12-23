using System.Globalization;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Saffron.Contracts.Threads;
using Saffron.Core.Connections;
using Saffron.Core.Definitions;
using Saffron.Core.Permissions;
using Saffron.Core.Projects;
using Saffron.Core.Providers;
using Saffron.Core.Storage;

namespace Saffron.Core.Threads;

/// <summary>
/// A turn's connections (feature 0039, stream B; ADR 0083): which its agent was given, their tools as its turn starts, what it goes
/// without, and the calls it makes of them.
/// </summary>
internal sealed partial class ThreadEngine
{
    /// <summary>What the agent is told of every call of a connection's tool until calls are decided (stream C). Provisional, DQ-292.</summary>
    private const string ConnectionCallsNotYet = "Saffron can't use a connection's tools yet. Nothing was sent.";

    /// <summary>The user's connections file; null: there is no connection.</summary>
    public ConnectionsStore? ConnectionDefinitions { get; init; }

    /// <summary>The servers behind the user's connections.</summary>
    public IConnectionServers ConnectionServers { get; init; } = new UnavailableConnectionServers();

    /// <summary>
    /// The agent whose turn it is, as the connections file names one: by its name with the root its copy came from. Null for one that has
    /// no connection whatever the file says: a project's agent, which the repository wrote (ADR 0083, point 5), Saffron's own
    /// <c>command-finder</c>, and a copy that cannot be read.
    /// </summary>
    private static ConnectionAgent? ConnectionAgentOf(ThreadEntry entry) => entry switch
    {
        { UnreadableWorkflow: not null } or { UnreadableCopy: not null } => null,
        { Agent: ThreadAgent agent } when IsCommandFinder(agent) => null,
        { Agent: { Copy.AgentRoot: RootHome } agent } => new ConnectionAgent(DefinitionRootKind.Home, agent.Name),
        { Agent: { Copy.AgentRoot: RootSaffron } agent } => new ConnectionAgent(DefinitionRootKind.Saffron, agent.Name),
        { Agent: not null } or { Workflow: not null } => null,
        _ => ConnectionAgent.Assistant,
    };

    /// <summary>
    /// The tools of the agent's connections for this turn (AC-1 to AC-6), before the provider is started: the file is read, only the
    /// connections the agent was given are asked for, and the thread says what the turn goes without. A connection that cannot be used
    /// never stops the turn.
    /// </summary>
    private async Task<ConnectionToolTable> OfferConnectionsAsync(ThreadEntry entry, ActiveTurn turn, string stepExecutionId)
    {
        ConnectionGrant? grant;
        lock (entry.Gate)
        {
            grant = ConnectionAgentOf(entry) is ConnectionAgent agent ? new ConnectionGrant(agent, entry.Workflow is { From: not (AgentOrigin.EveryProject or AgentOrigin.Saffron) }) : null;
        }

        if (grant is null || ConnectionDefinitions is not ConnectionsStore definitions)
        {
            return ConnectionToolTable.None;
        }

        long started = time.GetTimestamp();
        ConnectionsRead read = await definitions.ReadAsync(turn.Token).ConfigureAwait(false);
        IReadOnlyList<ConnectionDefinition> granted = TurnConnections.GrantedTo(read, grant.Agent);
        IReadOnlyList<ConnectionOffer> offers = granted.Count == 0 ? [] : await ConnectionServers.OfferAsync([.. granted.Select(connection => connection.Id)], turn.Token).ConfigureAwait(false);
        (IReadOnlyList<OfferedConnectionTool> tools, IReadOnlyList<ConnectionLeftOut> left) = TurnConnections.Choose(granted, offers);
        if (read.Problems.Count > 0 && !read.IsMissing)
        {
            left = [new ConnectionLeftOut(null, ConnectionCodes.FileProblem), .. left];
        }

        if (granted.Count > 0)
        {
            int bytes = tools.Sum(tool => TurnConnections.SizeOf(tool.Tool));
            long took = (long)time.GetElapsedTime(started).TotalMilliseconds;
            ConnectionsOffered(logger, granted.Count, tools.Count, bytes, left.Count, took);
        }

        await NoteLeftOutAsync(entry, granted, left, stepExecutionId).ConfigureAwait(false);
        return new ConnectionToolTable(tools, grant);
    }

    /// <summary>
    /// One line in the thread for each thing the turn goes without. A connection that failed is said every turn: the next may have it. What
    /// stays until the user or the server changes something (some tools, the file) is said once in a thread, and again when it is another.
    /// </summary>
    private async Task NoteLeftOutAsync(ThreadEntry entry, IReadOnlyList<ConnectionDefinition> granted, IReadOnlyList<ConnectionLeftOut> left, string stepExecutionId)
    {
        ValueTask written;
        using (entry.Enter())
        {
            // Another step's agent has other connections, and this one's turn says nothing about them.
            IEnumerable<ConnectionLeftOut> others = entry.ConnectionsSaid.Where(each => each.Connection is not null && granted.All(connection => !string.Equals(connection.Id, each.Connection, StringComparison.Ordinal)));
            ConnectionLeftOut[] lasting = [.. others, .. left.Where(each => each.Connection is null || each.Code == ConnectionLeftOut.SomeTools)];
            ConnectionLeftOut[] said = [.. left.Where(each => !entry.ConnectionsSaid.Contains(each))];
            entry.ConnectionsSaid = lasting;
            if (said.Length == 0)
            {
                return;
            }

            List<StoredEvent> events = [];
            foreach (ConnectionLeftOut each in said)
            {
                ConnectionLeftOutPayload payload = new(each.Connection, each.Code, each.Tools == 0 ? null : each.Tools);
                events.Add(NewEvent(entry, EventKinds.ConnectionLeftOut, JsonSerializer.Serialize(payload, EventJson.Default.ConnectionLeftOutPayload), stepExecutionId));
                ConnectionLeftOutOfTurn(logger, each.Code, each.Tools);
            }

            Post(entry, new ItemsAppended([.. events.Select(EventProjection.ToItem).OfType<ThreadItem>()]));
            written = Queue(new WriteCommand([.. events.Select(stored => new AppendEvent(stored))], Flush: false, entry.Id));
        }

        await written.ConfigureAwait(false);
    }

    /// <summary>A call of a connection's tool: only by a name in this turn's table (AC-3), which says what it is; nothing is read out of the name.</summary>
    private ValueTask<CommandReply> CallConnectionToolAsync(ThreadEntry entry, ActiveTurn turn, string stepExecutionId, ConnectionToolTable table, PermissionRequest request, CancellationToken cancellationToken) =>
        table.Find(request.Tool) is OfferedConnectionTool offered && table.Grant is ConnectionGrant grant
            ? DecideConnectionCallAsync(entry, turn, stepExecutionId, grant, new ConnectionToolCall(request.CallId, offered.Tool, offered.Switch, request.InputJson), cancellationToken)
            : ValueTask.FromResult(new CommandReply(PermissionMessages.NotGranted, IsError: true, Allowed: false));

    /// <summary>
    /// The one place a connection's tool is called from: stream C puts the decision, its stored record and then
    /// <see cref="IConnectionServers.CallAsync"/> here (feature 0039, AC-7 to AC-12). Until then every call is refused, whatever its switch, and
    /// no server is asked.
    /// </summary>
    /// <param name="grant">Whose turn was offered the tool. Never <paramref name="entry"/>'s agent of the moment, which can be the next step's.</param>
    private ValueTask<CommandReply> DecideConnectionCallAsync(
        ThreadEntry entry, ActiveTurn turn, string stepExecutionId, ConnectionGrant grant, ConnectionToolCall call, CancellationToken cancellationToken)
    {
        // Stream C writes the decision with the first three: a workflow's steps share a turn, so all of them are needed.
        _ = (entry, turn, stepExecutionId);
        cancellationToken.ThrowIfCancellationRequested();
        ConnectionCallRefused(logger, call.Switch, call.InputJson.Length, grant.Agent.Root ?? (object)"Assistant", grant.FromProjectWorkflow);
        return ValueTask.FromResult(new CommandReply(ConnectionCallsNotYet, IsError: true, Allowed: false));
    }

    /// <summary>What a decision about one call is made on.</summary>
    /// <param name="Tool">The connection, the server's name for the tool, its definition and its version, as offered to this turn.</param>
    /// <param name="Switch">What the file's meant for this turn as it began (<see cref="ConnectionGrant.Effective"/>); the file can have changed since.</param>
    /// <param name="InputJson">Exactly what the agent gave and what would be sent: a JSON object with no key twice.</param>
    private sealed record ConnectionToolCall(string CallId, ConnectionTool Tool, ConnectionSwitch Switch, string InputJson)
    {
        /// <summary>Nothing of the server's or the agent's.</summary>
        public override string ToString() => string.Create(CultureInfo.InvariantCulture, $"ConnectionToolCall ({InputJson.Length} characters of input)");
    }

    // Feature 0039: numbers, codes and times. Never a connection's id, a tool's name or anything a server wrote.
    [LoggerMessage(EventId = 1310, Level = LogLevel.Information, Message = "Connections for the turn: {Granted} granted, {Tools} tools in {Bytes} bytes, {LeftOut} left out, {Milliseconds} ms")]
    private static partial void ConnectionsOffered(ILogger logger, int granted, int tools, int bytes, int leftOut, long milliseconds);

    [LoggerMessage(EventId = 1311, Level = LogLevel.Information, Message = "A connection or its tools left out of the turn: {Code}, {Tools} tools")]
    private static partial void ConnectionLeftOutOfTurn(ILogger logger, string code, int tools);

    [LoggerMessage(EventId = 1312, Level = LogLevel.Information, Message = "Connection tool call refused, switch {Switch}, input {InputCharacters} characters, granted to {Granted}, project workflow {FromProjectWorkflow}")]
    private static partial void ConnectionCallRefused(ILogger logger, ConnectionSwitch @switch, int inputCharacters, object granted, bool fromProjectWorkflow);
}
