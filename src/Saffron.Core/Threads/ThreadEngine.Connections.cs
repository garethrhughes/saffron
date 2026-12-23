using System.Globalization;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Saffron.Contracts.Connections;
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
/// without; its calls are in <c>ThreadEngine.ConnectionCalls.cs</c>.
/// </summary>
internal sealed partial class ThreadEngine
{
    /// <summary>The connections that count now, the user's own and projects'; null: there is no connection.</summary>
    public ConnectionFiles? ConnectionDefinitions { get; init; }

    /// <summary>The servers behind the user's connections.</summary>
    public IConnectionServers ConnectionServers { get; init; } = new UnavailableConnectionServers();

    /// <summary>
    /// The agent whose turn it is, as the user gives one a connection: by its name with the root its copy came from. A project's agent has the
    /// project's stored id with it, and one whose root can't be read counts as one (feature 0040, AC-25 and AC-26). Null for one that has no
    /// connection whatever was given: Saffron's own <c>command-finder</c>, and a copy that cannot be read.
    /// </summary>
    private static ConnectionAgent? ConnectionAgentOf(ThreadEntry entry) => entry switch
    {
        { UnreadableWorkflow: not null } or { UnreadableCopy: not null } => null,
        { Agent: ThreadAgent agent } when IsCommandFinder(agent) => null,
        { Agent: { Copy.AgentRoot: RootHome } agent } => new ConnectionAgent(DefinitionRootKind.Home, agent.Name),
        { Agent: { Copy.AgentRoot: RootSaffron } agent } => new ConnectionAgent(DefinitionRootKind.Saffron, agent.Name),
        { Agent: ThreadAgent agent, ProjectId: string project } => ConnectionAgent.OfProject(project, agent.Name),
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
        HashSet<ConnectionToolNotTaken> notTaken;
        lock (entry.Gate)
        {
            grant = ConnectionAgentOf(entry) is ConnectionAgent agent ? new ConnectionGrant(agent, entry.Workflow is { From: not (AgentOrigin.EveryProject or AgentOrigin.Saffron) }) : null;
            notTaken = [.. entry.ConnectionToolsNotTaken];
        }

        if (grant is null || ConnectionDefinitions is not ConnectionFiles definitions)
        {
            return ConnectionToolTable.None;
        }

        long started = time.GetTimestamp();
        ConnectionsRead read = await definitions.ReadAsync(entry.ProjectId, turn.Token).ConfigureAwait(false);
        (IReadOnlyList<ConnectionDefinition> granted, IReadOnlyList<ConnectionLeftOut> notUsed) = TurnConnections.GrantedTo(read, grant.Agent);
        IReadOnlyList<ConnectionOffer> offers = granted.Count == 0 ? [] : await AskServersAsync(granted, turn.Token).ConfigureAwait(false);
        (IReadOnlyList<OfferedConnectionTool> tools, IReadOnlyList<ConnectionLeftOut> left) = TurnConnections.Choose(granted, offers, notTaken);
        left = [.. WholeFiles(read), .. notUsed, .. left];

        if (granted.Count > 0)
        {
            int bytes = tools.Sum(tool => TurnConnections.SizeOf(tool.Tool));
            long took = (long)time.GetElapsedTime(started).TotalMilliseconds;
            ConnectionsOffered(logger, granted.Count, tools.Count, bytes, left.Count, took);
        }

        // What was said of a connection's tools stands when the turn learned nothing of them: it was not asked, or it failed.
        HashSet<ConnectionRef> learned = [.. granted.Select(connection => connection.Ref).Except(left.Where(each => each.Code != ConnectionLeftOut.SomeTools).Select(each => each.Connection).OfType<ConnectionRef>())];
        await NoteLeftOutAsync(entry, said => said.Connection is null || said.Code == ConnectionCodes.UsersIsUsed || learned.Contains(said.Connection), left, stepExecutionId).ConfigureAwait(false);
        await DropStaleAllowancesAsync(entry, read, tools).ConfigureAwait(false);
        if (!grant.AlwaysAsks)
        {
            await _seenTools.OfferedAsync(granted, tools, token => definitions.ReadAsync(entry.ProjectId, token), turn.Token).ConfigureAwait(false);
        }

        return new ConnectionToolTable(tools, grant, left, granted);
    }

    /// <summary>The files nothing, or not all, of is used: the user's own with a mistake, and the project's with one or without the user's answer.</summary>
    private static IEnumerable<ConnectionLeftOut> WholeFiles(ConnectionsRead read) =>
    [
        .. read.Problems.Where(problem => problem.ProjectId is not null || !read.IsMissing).Select(problem => problem.ProjectId).Distinct().Select(project => new ConnectionLeftOut(null, ConnectionCodes.FileProblem) { FileOf = project }),
        .. read.Waiting.Select(project => new ConnectionLeftOut(null, ConnectionCodes.NotAccepted) { FileOf = project }),
    ];

    /// <summary>The servers' answer; when they fail as a whole, which is Saffron's fault and no server's, each connection is unavailable and the turn goes on.</summary>
    private async Task<IReadOnlyList<ConnectionOffer>> AskServersAsync(IReadOnlyList<ConnectionDefinition> granted, CancellationToken stop)
    {
        try
        {
            return await ConnectionServers.OfferAsync([.. granted.Select(connection => connection.Ref)], stop).ConfigureAwait(false);
        }
#pragma warning disable CA1031 // Whatever it was, a connection that cannot be used never stops a turn (AC-4); only the turn's own end does.
        catch (Exception failure) when (failure is not OperationCanceledException || !stop.IsCancellationRequested)
#pragma warning restore CA1031
        {
            ConnectionServersThrew(logger, failure.GetType().Name);
            return [.. granted.Select(connection => new ConnectionOffer(connection.Ref, [], ConnectionCodes.Unavailable))];
        }
    }

    /// <summary>
    /// The runtime left these out as the turn began (AC-5). They are no tools of the turn from here on, nor of the thread's later turns, and
    /// the thread says how many of each connection's it goes without in all.
    /// </summary>
    private async ValueTask DropConnectionToolsAsync(ThreadEntry entry, ConnectionToolTable table, IReadOnlyCollection<string> names, string stepExecutionId, CancellationToken cancellationToken)
    {
        (IReadOnlyList<ConnectionTool> dropped, IReadOnlyList<ConnectionLeftOut> left) = table.Drop(names);
        cancellationToken.ThrowIfCancellationRequested();
        lock (entry.Gate)
        {
            entry.ConnectionToolsNotTaken.UnionWith(dropped.Select(ConnectionToolNotTaken.Of));
        }

        await NoteLeftOutAsync(entry, said => left.Any(each => each.Connection == said.Connection), left, stepExecutionId).ConfigureAwait(false);
    }

    /// <summary>What Saffron's database holds of the tools on Allow, for the page's changes too (feature 0040, AC-29 and AC-30).</summary>
    internal SeenConnectionTools SeenTools => _seenTools;

    /// <summary>What Saffron's database holds of the tools on Allow (AC-10).</summary>
    private readonly SeenConnectionTools _seenTools = new(store, time);

    private ConnectionAllowance ShownAllowance(ConnectionToolKey key) => new(key.Connection.Id, key.Tool, ShownName(key)) { ProjectId = key.Connection.ProjectId };

    /// <summary>The connection and its tool as every row, card and list names them: hidden characters drawn as codes, on one line.</summary>
    private string ShownName(ConnectionToolKey key) => ShownName(key.Connection) + " · " + OnOneLine(key.Tool);

    /// <summary>The connection, a project's with the project's name (feature 0040, AC-22).</summary>
    private string ShownName(ConnectionRef connection) => ConnectionWords.Named(OnOneLine(connection.Id), ProjectNameOf(connection.ProjectId) is string name ? OnOneLine(name) : null);

    /// <summary>The project's name; null for the user's own. One that isn't known is said to be a project's all the same.</summary>
    private string? ProjectNameOf(string? projectId) => projectId is null ? null : projects.Find(projectId)?.Name ?? "(removed)";

    private static string OnOneLine(string name) => CommandRules.ForDisplay(name).Replace("\n", "\\u{A}", StringComparison.Ordinal).Replace("\t", "\\u{9}", StringComparison.Ordinal);

    /// <summary>Whether the user allowed the tool in the thread, described as it is now. Called under the thread's lock.</summary>
    private static bool IsAllowedInThread(ThreadEntry entry, ConnectionToolKey key, string definition) =>
        entry.ConnectionAllowances.TryGetValue(key, out string? allowed) && string.Equals(allowed, definition, StringComparison.Ordinal);

    /// <summary>
    /// One line in the thread for each thing the turn goes without. A connection that failed is said every turn: the next may have it. What
    /// stays until the user or the server changes something (some tools, the file) is said once in a thread, and again when it is another.
    /// </summary>
    /// <param name="settled">Of what was said before: what <paramref name="left"/> takes the place of. The rest stands.</param>
    private async Task NoteLeftOutAsync(ThreadEntry entry, Func<ConnectionLeftOut, bool> settled, IReadOnlyList<ConnectionLeftOut> left, string stepExecutionId)
    {
        ValueTask written;
        using (entry.Enter())
        {
            ConnectionLeftOut[] lasting = [.. entry.ConnectionsSaid.Where(each => !settled(each)), .. left.Where(each => each.Lasts)];
            ConnectionLeftOut[] said = [.. left.Where(each => !entry.ConnectionsSaid.Contains(each))];
            entry.ConnectionsSaid = lasting;
            if (said.Length == 0)
            {
                return;
            }

            List<StoredEvent> events = [];
            foreach (ConnectionLeftOut each in said)
            {
                ConnectionRef? whose = each.Connection ?? (each.FileOf is string project ? new ConnectionRef(project, string.Empty) : null);
                ConnectionLeftOutPayload payload = new(
                    each.Connection?.Id, each.Code, each.Tools == 0 ? null : each.Tools, whose is null ? null : ConnectionScope.OfEvent(whose), ProjectNameOf(whose?.ProjectId));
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
        table.Find(request.Tool) is OfferedConnectionTool offered && table.Grant is not null
            ? DecideConnectionCallAsync(entry, turn, stepExecutionId, table, new ConnectionToolCall(request.CallId, offered.Tool, request.InputJson), cancellationToken)
            : ValueTask.FromResult(new CommandReply(PermissionMessages.NotGranted, IsError: true, Allowed: false));

    /// <summary>What a decision about one call is made on.</summary>
    /// <param name="Tool">The connection, the server's name for the tool, its definition and its version, as offered to this turn.</param>
    /// <param name="InputJson">Exactly what the agent gave and what would be sent: a JSON object with no key twice.</param>
    private sealed record ConnectionToolCall(string CallId, ConnectionTool Tool, string InputJson)
    {
        /// <summary>Nothing of the server's or the agent's.</summary>
        public override string ToString() => string.Create(CultureInfo.InvariantCulture, $"ConnectionToolCall ({InputJson.Length} characters of input)");
    }

    // Feature 0039: numbers, codes and times. Never a connection's id, a tool's name or anything a server wrote.
    [LoggerMessage(EventId = 1310, Level = LogLevel.Information, Message = "Connections for the turn: {Granted} granted, {Tools} tools in {Bytes} bytes, {LeftOut} left out, {Milliseconds} ms")]
    private static partial void ConnectionsOffered(ILogger logger, int granted, int tools, int bytes, int leftOut, long milliseconds);

    [LoggerMessage(EventId = 1311, Level = LogLevel.Information, Message = "A connection or its tools left out of the turn: {Code}, {Tools} tools")]
    private static partial void ConnectionLeftOutOfTurn(ILogger logger, string code, int tools);

    [LoggerMessage(EventId = 1313, Level = LogLevel.Warning, Message = "The connections' servers could not be asked: {ExceptionType}")]
    private static partial void ConnectionServersThrew(ILogger logger, string exceptionType);
}
