using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Saffron.Bridge.Protocol;
using Saffron.Bridge.Protocol.Mcp;
using Saffron.Contracts.Connections;
using Saffron.Core.Definitions;
using Saffron.Core.Providers;
using Saffron.Core.Text;
using Saffron.Core.Threads;

namespace Saffron.Core.Connections;

/// <summary>One tool a turn is offered: what it is called with, and its switch as the turn began: the file's, or in a table what that means for the turn (<see cref="ConnectionGrant.Effective"/>).</summary>
internal sealed record OfferedConnectionTool(ConnectionTool Tool, ConnectionSwitch Switch);

/// <summary>A tool a runtime did not take, as it was described then: described in another way, or by a changed connection, it is another.</summary>
internal sealed record ConnectionToolNotTaken(ConnectionRef Connection, string Tool, string Definition)
{
    public static ConnectionToolNotTaken Of(ConnectionTool tool) => new(tool.Connection, tool.Tool, tool.Definition);
}

/// <summary>Whose connections a turn was offered, kept with its tools: by the time a call is decided the thread may be at another agent's step.</summary>
/// <param name="FromProjectWorkflow">
/// The step is one of a workflow the project's repository wrote, so the repository wrote the agent's task too; true whenever that is not
/// known to be otherwise.
/// </param>
internal sealed record ConnectionGrant(ConnectionAgent Agent, bool FromProjectWorkflow)
{
    /// <summary>
    /// Every call of the turn asks, and none can be allowed for the thread: in a project's workflow (ADR 0083, amendment 2; owner, 2026-12-23,
    /// "Always ask me"), and by a project's agent, whose words the repository wrote (feature 0040, AC-26).
    /// </summary>
    public bool AlwaysAsks => FromProjectWorkflow || Agent.Root == DefinitionRootKind.Project;

    /// <summary>What a switch means for this turn: where every call asks, Allow is Ask. For the switch as it was offered, and for each time it is read again.</summary>
    public ConnectionSwitch Effective(ConnectionSwitch set) => set == ConnectionSwitch.Allow && AlwaysAsks ? ConnectionSwitch.Ask : set;
}

/// <summary>What a turn goes without. Holds the connection's id and nothing of its server's.</summary>
/// <param name="Connection">Null when it is a whole file, so which connection is missing is not said.</param>
/// <param name="Code">One of <see cref="ConnectionCodes"/>, or <see cref="SomeTools"/>.</param>
/// <param name="Tools">For <see cref="SomeTools"/>, how many; 0 when the server had more than were asked for.</param>
internal sealed record ConnectionLeftOut(ConnectionRef? Connection, string Code, int Tools = 0)
{
    /// <summary>The connection is there, but some of its tools are not offered: no runtime takes them, two have one name, or the turn's room is full.</summary>
    public const string SomeTools = "tools_left_out";

    /// <summary>When it is a whole file: the project whose it is, by its stored id; null for the user's own.</summary>
    public string? FileOf { get; init; }

    /// <summary>It stays until somebody changes something, so a thread says it once. What isn't so can be otherwise in the next turn, and is said each time.</summary>
    public bool Lasts => Connection is null || Code is SomeTools || IsForUsersOwn;

    /// <summary>A project's connection that is left out for one of the user's of the same id. Every turn knows whether that is so, whether or not it asked a server.</summary>
    public bool IsForUsersOwn => Code is ConnectionCodes.UsersIsUsed or ConnectionCodes.UsersHasProblem;

    public static ConnectionLeftOut Of(ConnectionLeftOutPayload payload)
    {
        ArgumentNullException.ThrowIfNull(payload);
        ConnectionRef whose = payload.Scope is string scope ? ConnectionScope.Read(scope, payload.Connection ?? string.Empty) : ConnectionRef.User(payload.Connection ?? string.Empty);
        return payload.Connection is null
            ? new ConnectionLeftOut(null, payload.Code, payload.Tools ?? 0) { FileOf = whose.ProjectId }
            : new ConnectionLeftOut(whose, payload.Code, payload.Tools ?? 0);
    }

    /// <summary>
    /// What the thread says of it, whole and in Saffron's words but for the connection's name and its project's, which comes after Saffron's words and is cut: a
    /// repository's author chose it (review 0003, answer 4). DQ-289 to DQ-291.
    /// </summary>
    /// <param name="projectName">For a project's connection or file; null for the user's own.</param>
    public string Sentence(string? projectName)
    {
        string? project = projectName is null ? null : ConnectionWords.CutProject(HiddenCharacters.Replace(projectName));
        if (Connection is null)
        {
            return (project, Code) switch
            {
                (null, _) => "The connections file has a problem, so a connection may be missing.",
                (_, ConnectionCodes.NotAccepted) => $"The connections file of the project {project} waits for your answer, so nothing in it is used.",
                _ => $"The connections file of the project {project} has a problem, so its connections aren't used.",
            };
        }

        string id = HiddenCharacters.Replace(Connection.Id);
        if (Code != SomeTools)
        {
            return project is null ? $"{id} was left out: {ConnectionCodes.Reason(Code)}." : $"{id}, from the project {project}, was left out: {ConnectionCodes.Reason(Code)}.";
        }

        string tools = Tools switch
        {
            0 => "Some tools",
            1 => "1 tool",
            _ => string.Create(CultureInfo.InvariantCulture, $"{Tools} tools"),
        };
        string arent = Tools == 1 ? "isn't offered." : "aren't offered.";
        return project is not null ? $"{tools} of {id}, from the project {project}, {arent}"
            : Tools == 0 ? $"Some of {Owner(id)} tools {arent}"
            : string.Create(CultureInfo.InvariantCulture, $"{Tools} of {Owner(id)} tools {arent}");
    }

    private static string Owner(string id) => id.EndsWith('s') ? id + "'" : id + "'s";
}

/// <summary>Which connections and which of their tools a turn is offered (feature 0039, AC-1 to AC-6). Decides only; starts and sends nothing.</summary>
internal static partial class TurnConnections
{
    private static readonly string[] Types = ["array", "boolean", "integer", "null", "number", "object", "string"];

    [GeneratedRegex(@"^[A-Za-z0-9_-]{1,107}\z", RegexOptions.CultureInvariant)]
    private static partial Regex Name();

    [GeneratedRegex(@"^[a-zA-Z0-9_.-]{1,64}\z", RegexOptions.CultureInvariant)]
    private static partial Regex PropertyName();

    /// <summary>
    /// The connections <paramref name="agent"/> was granted, in the order of the files, the user's own first; and those of a project's it goes without
    /// because it was granted one of the user's of the same id, or may have been: the user's has a mistake (feature 0040, AC-22). Null has none.
    /// </summary>
    public static (IReadOnlyList<ConnectionDefinition> Granted, IReadOnlyList<ConnectionLeftOut> LeftOut) GrantedTo(ConnectionsRead read, ConnectionAgent? agent)
    {
        ArgumentNullException.ThrowIfNull(read);
        if (agent is null)
        {
            return ([], []);
        }

        ILookup<bool, ConnectionDefinition> granted = read.Connections.Where(connection => connection.IsGivenTo(agent)).ToLookup(connection => connection.Ref.IsUsers);
        HashSet<string> users = granted[true].Select(connection => connection.Id).ToHashSet(StringComparer.Ordinal);
        HashSet<string> mistaken = read.Problems.Where(problem => problem.ProjectId is null).Select(problem => problem.Id).OfType<string>().ToHashSet(StringComparer.Ordinal);
        string? WhyNot(ConnectionDefinition projects) => users.Contains(projects.Id) ? ConnectionCodes.UsersIsUsed : mistaken.Contains(projects.Id) ? ConnectionCodes.UsersHasProblem : null;
        return ([.. granted[true], .. granted[false].Where(connection => WhyNot(connection) is null)],
            [.. granted[false].Where(connection => WhyNot(connection) is not null).Select(connection => new ConnectionLeftOut(connection.Ref, WhyNot(connection)!))]);
    }

    /// <summary>
    /// The tools of <paramref name="offers"/> the turn gets, in the file's order, and what it goes without. A tool the user turned off is
    /// not counted among those left out. A name that two tools have goes to neither, one of them turned off or not: the agent, or the
    /// user on a card, could take the one for the other. But a tool of the user's own never goes for one of a project's: the project's does, or
    /// a repository could take the user's tool away by naming one like it (feature 0040, AC-22).
    /// </summary>
    /// <param name="granted">The user's own first, as <see cref="GrantedTo"/> gives them: so they have the turn's room before a project's do.</param>
    /// <param name="notTaken">What the runtime left out of the thread's earlier turns: left out again, so that it is counted before the turn and not once more in it.</param>
    public static (IReadOnlyList<OfferedConnectionTool> Tools, IReadOnlyList<ConnectionLeftOut> LeftOut) Choose(
        IReadOnlyList<ConnectionDefinition> granted, IReadOnlyList<ConnectionOffer> offers, IReadOnlySet<ConnectionToolNotTaken>? notTaken = null)
    {
        ArgumentNullException.ThrowIfNull(granted);
        ArgumentNullException.ThrowIfNull(offers);
        ILookup<bool, string> names = offers.SelectMany(offer => offer.Tools.Select(tool => (offer.Connection.IsUsers, tool.OfferedName))).ToLookup(each => each.IsUsers, each => each.OfferedName);
        HashSet<string> users = names[true].ToHashSet(StringComparer.Ordinal);
        HashSet<string> twiceUsers = Twice(names[true]);
        HashSet<string> notProjects = [.. users, .. Twice(names[false])];
        List<OfferedConnectionTool> tools = [];
        List<ConnectionLeftOut> left = [];
        int room = ConnectionLimits.TurnBytes;
        foreach (ConnectionDefinition connection in granted)
        {
            if (offers.FirstOrDefault(offer => offer.Connection == connection.Ref) is not ConnectionOffer offer)
            {
                left.Add(new ConnectionLeftOut(connection.Ref, ConnectionCodes.Unavailable));
                continue;
            }

            if (offer.Problem is string problem)
            {
                left.Add(new ConnectionLeftOut(connection.Ref, ConnectionCodes.IsKnown(problem) ? problem : ConnectionCodes.ServerError));
                continue;
            }

            int without = offer.LeftOut;
            foreach (ConnectionTool listed in offer.Tools)
            {
                // Its Definition stays: that of what the server said.
                ConnectionTool tool = listed with { Description = Shown(listed.Description), ServerDescription = listed.Description };
                ConnectionSwitch set = connection.SwitchOf(tool.Tool);
                if (set == ConnectionSwitch.Off)
                {
                    continue;
                }

                int size = SizeOf(tool);
                if (tool.Connection != connection.Ref || (connection.Ref.IsUsers ? twiceUsers : notProjects).Contains(tool.OfferedName) || !IsTakenName(tool.OfferedName)
                    || !IsTakenSchema(tool.InputSchema) || !IsShownWhole(tool.InputSchema) || notTaken?.Contains(ConnectionToolNotTaken.Of(tool)) == true || tools.Count == ConnectionLimits.TurnTools || size > room)
                {
                    without++;
                    continue;
                }

                room -= size;
                tools.Add(new OfferedConnectionTool(tool, set));
            }

            if (without > 0 || offer.Incomplete)
            {
                left.Add(new ConnectionLeftOut(connection.Ref, ConnectionLeftOut.SomeTools, offer.Incomplete ? 0 : without));
            }
        }

        return (tools, left);
    }

    private static HashSet<string> Twice(IEnumerable<string> names) => names.GroupBy(name => name, StringComparer.Ordinal).Where(same => same.Count() > 1).Select(same => same.Key).ToHashSet(StringComparer.Ordinal);

    /// <summary>What a tool takes of the turn's room (<see cref="ConnectionLimits.TurnBytes"/>): its name, description and schema in UTF-8.</summary>
    public static int SizeOf(ConnectionTool tool)
    {
        ArgumentNullException.ThrowIfNull(tool);
        return Encoding.UTF8.GetByteCount(tool.OfferedName) + Encoding.UTF8.GetByteCount(tool.Description) + Encoding.UTF8.GetByteCount(tool.InputSchema.GetRawText());
    }

    private static bool IsTakenName(string name) => Name().IsMatch(name) && !McpResults.IsTool(name);

    /// <summary>
    /// Whether a runtime takes this schema, by V6's simple rules (spikes/v6-connections/RESULT.md, finding 1): an object whose root
    /// <c>type</c> is <c>"object"</c>, with no root <c>$ref</c> and with <c>properties</c> and <c>required</c> of the right shape. It is
    /// not a whole check of JSON Schema: what this lets through and the runtime drops is taken out once it says so (AC-5).
    /// </summary>
    public static bool IsTakenSchema(JsonElement schema)
    {
        if (schema.ValueKind != JsonValueKind.Object || !JsonText.IsReadable(schema) || !IsWithin(schema, ConnectionLimits.SchemaDepth)
            || !schema.TryGetProperty("type", out JsonElement type) || type.ValueKind != JsonValueKind.String || !type.ValueEquals("object")
            || schema.TryGetProperty("$ref", out _))
        {
            return false;
        }

        if (schema.TryGetProperty("properties", out JsonElement properties)
            && (properties.ValueKind != JsonValueKind.Object || !properties.EnumerateObject().All(property => PropertyName().IsMatch(property.Name) && IsProperty(property.Value))))
        {
            return false;
        }

        return !schema.TryGetProperty("required", out JsonElement required)
            || (required.ValueKind == JsonValueKind.Array && required.EnumerateArray().All(name => name.ValueKind == JsonValueKind.String)
                && required.EnumerateArray().Select(name => name.GetString()).Distinct(StringComparer.Ordinal).Count() == required.GetArrayLength());
    }

    /// <summary>
    /// A server's text with what the user could not see on a card, but the model would read, as U+FFFD (infosec over stream B, L-1). Line ends
    /// and tabs are text; a line end of two characters is one.
    /// </summary>
    private static string Shown(string text) => HiddenCharacters.Replace(text.Replace("\r\n", "\n", StringComparison.Ordinal), keepLineBreaksAndTabs: true);

    /// <summary>
    /// No key or text anywhere in the schema has a hidden character. One that has is left out: with the character replaced, a name or an
    /// allowed value would be another. For a schema <see cref="IsTakenSchema"/> took, whose texts can all be read.
    /// </summary>
    private static bool IsShownWhole(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.Object => value.EnumerateObject().All(property => IsShownWhole(property.Name) && IsShownWhole(property.Value)),
        JsonValueKind.Array => value.EnumerateArray().All(IsShownWhole),
        JsonValueKind.String => IsShownWhole(value.GetString()!),
        _ => true,
    };

    private static bool IsShownWhole(string text) => string.Equals(Shown(text), text.Replace("\r\n", "\n", StringComparison.Ordinal), StringComparison.Ordinal);

    private static bool IsProperty(JsonElement schema) => schema.ValueKind is JsonValueKind.True or JsonValueKind.False
        || (schema.ValueKind == JsonValueKind.Object && (!schema.TryGetProperty("type", out JsonElement type) || IsType(type)
            || (type.ValueKind == JsonValueKind.Array && type.GetArrayLength() > 0 && type.EnumerateArray().All(IsType))));

    private static bool IsType(JsonElement type) => type.ValueKind == JsonValueKind.String && Types.Contains(type.GetString(), StringComparer.Ordinal);

    private static bool IsWithin(JsonElement value, int levels) => value.ValueKind switch
    {
        JsonValueKind.Object => levels > 0 && value.EnumerateObject().All(property => IsWithin(property.Value, levels - 1)),
        JsonValueKind.Array => levels > 0 && value.EnumerateArray().All(item => IsWithin(item, levels - 1)),
        _ => true,
    };
}

/// <summary>
/// The hub's side of a turn's connection tools (AC-3): from the name the agent was given to the connection, tool and version. A name
/// that is not in it is no tool of this turn, and nothing is read out of a name.
/// </summary>
internal sealed class ConnectionToolTable
{
    private readonly Lock _gate = new();
    private readonly List<OfferedConnectionTool> _tools;
    private readonly IReadOnlyList<ConnectionLeftOut> _leftOut = [];
    private readonly IReadOnlyList<ConnectionDefinition> _connections = [];

    private ConnectionToolTable() => _tools = [];

    /// <param name="leftOut">What the turn went without as it began, for the count when the runtime leaves out more.</param>
    /// <param name="connections">The connections the tools are of, as the file had them when they were offered.</param>
    public ConnectionToolTable(
        IEnumerable<OfferedConnectionTool> tools, ConnectionGrant grant, IReadOnlyList<ConnectionLeftOut>? leftOut = null, IReadOnlyList<ConnectionDefinition>? connections = null) =>
        (_tools, Grant, _leftOut, _connections) = ([.. tools.Select(tool => tool with { Switch = grant.Effective(tool.Switch) })], grant, leftOut ?? [], connections ?? []);

    /// <summary>A new table of a turn with no connection, whose agent has no grant.</summary>
    public static ConnectionToolTable None => new();

    /// <summary>Null only for <see cref="None"/>, which finds no tool.</summary>
    public ConnectionGrant? Grant { get; }

    /// <summary>What the provider and the bridge are told, in the order offered; without those dropped since.</summary>
    public IReadOnlyList<OfferedTool> Offered
    {
        get
        {
            lock (_gate)
            {
                return [.. _tools.Select(tool => new OfferedTool(tool.Tool.OfferedName, tool.Tool.Description, tool.Tool.InputSchema))];
            }
        }
    }

    /// <summary>The connection <paramref name="tool"/> was offered by, as the file had it then.</summary>
    public ConnectionDefinition? OfferedBy(ConnectionTool tool) => _connections.FirstOrDefault(connection => connection.Ref == tool.Connection);

    public OfferedConnectionTool? Find(string name)
    {
        lock (_gate)
        {
            return _tools.Find(tool => string.Equals(tool.Tool.OfferedName, name, StringComparison.Ordinal));
        }
    }

    /// <summary>
    /// Takes out the tools the runtime did not take (AC-5), and gives them with what is now to be said of each one's connection: how many of
    /// its tools the turn goes without in all. A name that is not there is passed over.
    /// </summary>
    public (IReadOnlyList<ConnectionTool> Dropped, IReadOnlyList<ConnectionLeftOut> LeftOut) Drop(IReadOnlyCollection<string> names)
    {
        lock (_gate)
        {
            ConnectionTool[] dropped = [.. _tools.Select(tool => tool.Tool).Where(tool => names.Contains(tool.OfferedName, StringComparer.Ordinal))];
            _tools.RemoveAll(tool => dropped.Contains(tool.Tool));
            return (dropped, [.. dropped.GroupBy(tool => tool.Connection).Select(LeftOutWith)]);
        }
    }

    private ConnectionLeftOut LeftOutWith(IGrouping<ConnectionRef, ConnectionTool> dropped)
    {
        ConnectionLeftOut? before = _leftOut.FirstOrDefault(left => left.Code == ConnectionLeftOut.SomeTools && left.Connection == dropped.Key);
        return new ConnectionLeftOut(dropped.Key, ConnectionLeftOut.SomeTools, before is { Tools: 0 } ? 0 : (before?.Tools ?? 0) + dropped.Count());
    }
}
