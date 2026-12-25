using System.Text;
using System.Text.RegularExpressions;
using Saffron.Contracts.Connections;
using Saffron.Core.Definitions;

namespace Saffron.Core.Connections;

/// <summary>
/// The user's <c>~/.saffron/connections.yml</c> (feature 0039, "The file"; ADR 0083). Read over the tree <see cref="IYamlReader"/> builds,
/// which refuses anchors, tags, a repeated key and too much nesting. A connection that is wrong is a problem with its line and the others
/// are read; what is wrong with the file as a whole gives no connection. Pure: <see cref="ConnectionsStore"/> reads the bytes. No problem
/// repeats what is written under <c>env</c>, <c>headers</c> or <c>url</c>, where a value may have been put by mistake.
/// </summary>
public static partial class ConnectionsFile
{
    public const string FileName = "connections.yml";
    public const int MaxBytes = 256 * 1024;
    public const int MaxConnections = 64;
    public const int MaxCommandLength = 4096;
    public const int MaxArguments = 128;
    public const int MaxArgumentLength = 8192;
    public const int MaxTools = 500;
    public const int MaxAgents = 200;
    public const int MaxEnvironmentNames = ConnectionValueNames.MostOfAConnection;
    public const int MaxProjectFolders = 64;

    private const int ShownLength = 64;
    internal const string ConnectionsKey = "connections";
    internal const string CommandKey = "command";
    internal const string ArgumentsKey = "args";
    internal const string ToolsKey = "tools";
    internal const string AgentsKey = "agents";
    internal const string EnvironmentKey = "env";
    internal const string AddressKey = "url";
    internal const string HeadersKey = "headers";
    internal const string ProjectFoldersKey = "project_folders";
    private const string AssistantName = "assistant";
    private const string SaffronPrefix = "saffron:";
    private const string HomePrefix = "home:";

    public static ConnectionsRead Parse(IYamlReader reader, string text) => Parse(reader, text, ofProject: false);

    /// <summary>
    /// A project's file (feature 0040, AC-21). What it says under tools, agents and project_folders is not even read, so a mistake there is none:
    /// the keys are in <see cref="ConnectionDefinition.Ignored"/>.
    /// </summary>
    public static ConnectionsRead ParseProjects(IYamlReader reader, string text) => Parse(reader, text, ofProject: true);

    private static ConnectionsRead Parse(IYamlReader reader, string text, bool ofProject)
    {
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(text);
        try
        {
            return ParseFile(reader, text, ofProject);
        }
        catch (DefinitionFormatException refused)
        {
            return Refused(refused);
        }
    }

    /// <summary>The whole file refused, for one reason.</summary>
    internal static ConnectionsRead Refused(DefinitionFormatException refused) => new([], [new ConnectionProblem(null, refused.Line, refused.Message)]);

    private static ConnectionsRead ParseFile(IYamlReader reader, string text, bool ofProject)
    {
        if (Encoding.UTF8.GetByteCount(text) > MaxBytes)
        {
            throw new DefinitionFormatException(null, $"The file is larger than {MaxBytes / 1024} KiB.");
        }

        YamlNode root;
        try
        {
            root = reader.Read(text);
        }
        catch (YamlReadException failure)
        {
            throw new DefinitionFormatException(failure.Line, failure.DuplicateKey ? "A key appears twice." : failure.Message, failure);
        }

        if (root is not YamlMap file)
        {
            throw new DefinitionFormatException(root.Line, "The file does not start with connections:.");
        }

        foreach ((YamlScalar key, YamlNode _) in file.Entries)
        {
            if (key.Value != ConnectionsKey)
            {
                throw new DefinitionFormatException(key.Line, $"{Shown(key.Value)} is not known here: the file holds connections: only.");
            }
        }

        YamlNode? listed = file.Find(ConnectionsKey);
        if (listed is null or YamlScalar { Value: "" })
        {
            return ConnectionsRead.Nothing;
        }

        if (listed is not YamlMap connections)
        {
            throw new DefinitionFormatException(listed.Line, "connections: is not a set of names, each with its settings under it.");
        }

        if (connections.Entries.Count > MaxConnections)
        {
            throw new DefinitionFormatException(connections.Line, $"The file has more than {MaxConnections} connections.");
        }

        List<ConnectionDefinition> read = [];
        List<ConnectionProblem> problems = [];
        foreach ((YamlScalar id, YamlNode settings) in connections.Entries)
        {
            if (!ConnectionToolNames.IsId(id.Value))
            {
                problems.Add(new ConnectionProblem(null, id.Line, NotAName(id.Value)) { IsBadName = true });
                continue;
            }

            try
            {
                read.Add(ParseConnection(id, settings, ofProject));
            }
            catch (DefinitionFormatException refused)
            {
                problems.Add(new ConnectionProblem(id.Value, refused.Line, refused.Message));
            }
        }

        return new ConnectionsRead(read, problems);
    }

    private static ConnectionDefinition ParseConnection(YamlScalar id, YamlNode settings, bool ofProject)
    {
        if (settings is not YamlMap map)
        {
            throw new DefinitionFormatException(settings.Line, "The connection has no settings under it: it needs at least command: or url:.");
        }

        bool isWeb = map.Find(AddressKey) is not null;
        if (map.Find(AddressKey) is YamlNode there && map.Find(CommandKey) is YamlNode program)
        {
            throw new DefinitionFormatException(Math.Max(there.Line, program.Line), "The connection has both command: and url:. It is either a program Saffron starts or a web server.");
        }

        string? command = null;
        WebAddress? address = null;
        List<string> headers = [];
        IReadOnlyList<string> arguments = [];
        IReadOnlyDictionary<string, ConnectionSwitch> tools = new Dictionary<string, ConnectionSwitch>();
        IReadOnlyList<ConnectionAgent> agents = [];
        IReadOnlyList<string> environment = [];
        IReadOnlyList<string> folders = [];
        List<string> ignored = [];
        foreach ((YamlScalar key, YamlNode value) in map.Entries)
        {
            switch (key.Value)
            {
                case ArgumentsKey or EnvironmentKey or ProjectFoldersKey when isWeb:
                    throw new DefinitionFormatException(key.Line, $"{key.Value}: is for a program Saffron starts, and this connection is a web server. What it is sent is under headers:.");
                case ToolsKey or AgentsKey or ProjectFoldersKey when ofProject:
                    ignored.Add(key.Value);
                    break;
                case HeadersKey when !isWeb:
                    throw new DefinitionFormatException(key.Line, "headers: is for a web server, which has url:. A program's values are under env:.");
                case CommandKey:
                    command = Command(value);
                    break;
                case AddressKey:
                    address = Address(value);
                    break;
                case HeadersKey:
                    headers = HeadersOf(value);
                    break;
                case ArgumentsKey:
                    arguments = [.. Texts(value, ArgumentsKey, MaxArguments).Select(Argument)];
                    break;
                case ToolsKey:
                    tools = Switches(value);
                    break;
                case AgentsKey:
                    agents = [.. Texts(value, AgentsKey, MaxAgents).Select(Agent).Distinct()];
                    break;
                case EnvironmentKey:
                    environment = [.. Texts(value, EnvironmentKey, MaxEnvironmentNames).Select(Environment).Distinct(StringComparer.Ordinal)];
                    break;
                case ProjectFoldersKey:
                    folders = [.. Texts(value, ProjectFoldersKey, MaxProjectFolders).Select(ProjectFolder).Distinct(StringComparer.Ordinal)];
                    break;
                default:
                    throw new DefinitionFormatException(key.Line, $"{Shown(key.Value)} is not known: a connection has command, args, env and project_folders, or url and headers, and tools and agents.");
            }
        }

        if (address is not null)
        {
            // Whatever listens on the port would be sent the key, with nothing to see (AC-17).
            return !address.IsEncrypted && headers.Count > 0
                ? throw new DefinitionFormatException(map.Find(HeadersKey)!.Line, "headers: " + NoKeyOverHttp)
                : ConnectionDefinition.OfWeb(id.Value, new ConnectionWeb(address, headers), tools, agents) with { Ignored = ignored };
        }

        return command is null
            ? throw new DefinitionFormatException(map.Line, "The connection has no command: and no url:.")
            : new ConnectionDefinition(id.Value, command, arguments, tools, agents, environment) { ProjectFolders = folders, Ignored = ignored };
    }

    /// <summary>Why a connection over http has no key (AC-17).</summary>
    internal const string NoKeyOverHttp = "can't be sent over http, where whatever listens on that port would get the key. A program on this computer that needs a key can be added as a command.";

    private static WebAddress Address(YamlNode value)
    {
        if (value is not YamlScalar { Value: string written } || string.IsNullOrWhiteSpace(written))
        {
            throw new DefinitionFormatException(value.Line, "url: is not one address.");
        }

        return WebAddress.TryRead(written, out WebAddress? address, out WebAddressFault fault) ? address
            : throw new DefinitionFormatException(value.Line, "url: " + WebAddress.Sentence(fault));
    }

    private static List<string> HeadersOf(YamlNode value)
    {
        List<string> headers = [];
        foreach (YamlScalar header in Texts(value, HeadersKey, ConnectionHeaderNames.MostOfAConnection))
        {
            string? reason = WhyNotAHeader(header.Value)
                ?? (headers.Contains(header.Value, StringComparer.OrdinalIgnoreCase) ? "names a header twice. Upper and lower case are the same." : null);
            headers.Add(reason is null ? header.Value : throw new DefinitionFormatException(header.Line, "headers: " + reason));
        }

        return headers;
    }

    /// <summary>Why <paramref name="name"/> can't be a header's, without repeating it; null when it can.</summary>
    internal static string? WhyNotAHeader(string name) =>
        !ConnectionHeaderNames.HasForm(name) ? "lists the names of headers, never their values: letters, digits and hyphens."
        : ConnectionHeaderNames.IsRefused(name) ? "lists a header that isn't a key's: one that says how a message is read, where it goes or whom it is from."
        : null;

    private static string Command(YamlNode value)
    {
        if (value is not YamlScalar { Value: string command } || string.IsNullOrWhiteSpace(command))
        {
            throw new DefinitionFormatException(value.Line, "command: is not one program.");
        }

        if (command.Length > MaxCommandLength || command.Any(char.IsControl))
        {
            throw new DefinitionFormatException(value.Line, "command: is too long, or holds a control character.");
        }

        return Path.IsPathRooted(command) || (!command.Contains('/', StringComparison.Ordinal) && command is not "." and not "..")
            ? command
            : throw new DefinitionFormatException(value.Line, "command: is neither an absolute path nor a program's name. There is no shell, so ~ and a relative path are not understood.");
    }

    private static string Argument(YamlScalar argument) =>
        argument.Value.Length > MaxArgumentLength || argument.Value.Contains('\0', StringComparison.Ordinal)
            ? throw new DefinitionFormatException(argument.Line, "An argument is too long, or holds a character no program can be given.")
            : argument.Value;

    private static Dictionary<string, ConnectionSwitch> Switches(YamlNode value)
    {
        if (value is not YamlMap map)
        {
            throw new DefinitionFormatException(value.Line, "tools: is not a set of names, each off, ask or allow.");
        }

        if (map.Entries.Count > MaxTools)
        {
            throw new DefinitionFormatException(map.Line, $"tools: names more than {MaxTools} tools.");
        }

        Dictionary<string, ConnectionSwitch> switches = new(StringComparer.Ordinal);
        foreach ((YamlScalar tool, YamlNode set) in map.Entries)
        {
            if (tool.Value.Length is 0 or > ConnectionLimits.ToolNameLength)
            {
                throw new DefinitionFormatException(tool.Line, $"A tool's name is empty or longer than {ConnectionLimits.ToolNameLength} characters.");
            }

            switches[tool.Value] = set switch
            {
                YamlScalar { Value: "off" } => ConnectionSwitch.Off,
                YamlScalar { Value: "ask" } => ConnectionSwitch.Ask,
                YamlScalar { Value: "allow" } => ConnectionSwitch.Allow,
                _ => throw new DefinitionFormatException(set.Line, $"The tool {Shown(tool.Value)} is not set to off, ask or allow."),
            };
        }

        return switches;
    }

    private static ConnectionAgent Agent(YamlScalar agent)
    {
        string named = agent.Value;
        ConnectionAgent? read = named == AssistantName ? ConnectionAgent.Assistant
            : From(named, SaffronPrefix, DefinitionRootKind.Saffron) ?? From(named, HomePrefix, DefinitionRootKind.Home);
        return read ?? throw new DefinitionFormatException(agent.Line,
            $"{Shown(named)} is not assistant, nor saffron: or home: and an agent's name.");
    }

    /// <summary>The agent as the file names it: what <see cref="Agent"/> reads.</summary>
    internal static string NameOf(ConnectionAgent agent) => agent.Root switch
    {
        null => AssistantName,
        DefinitionRootKind.Saffron => SaffronPrefix + agent.Name,
        DefinitionRootKind.Home => HomePrefix + agent.Name,
        _ => throw new ArgumentException("No file can name this agent.", nameof(agent)),
    };

    internal static string NotAName(string id) => $"The name {Shown(id)} is not 1 to 32 lower-case letters, digits and hyphens, starting and ending with a letter or digit.";

    private static ConnectionAgent? From(string named, string prefix, DefinitionRootKind root) =>
        named.StartsWith(prefix, StringComparison.Ordinal) && FrontMatter.NamePattern().IsMatch(named[prefix.Length..])
            ? new ConnectionAgent(root, named[prefix.Length..])
            : null;

    private static string Environment(YamlScalar name) =>
        WhyNotAName(name.Value) is string reason ? throw new DefinitionFormatException(name.Line, "env: " + reason) : name.Value;

    /// <summary>Why <paramref name="name"/> can't be a value's, without repeating it; null when it can.</summary>
    internal static string? WhyNotAName(string name) =>
        !ConnectionValueNames.HasForm(name) ? "lists the names of values, never the values: letters, digits and underscores."
        : ConnectionValueNames.IsRefused(name) ? "lists a name that can change how programs load or whom they talk to. Saffron gives a server no value of that name."
        : null;

    private static string ProjectFolder(YamlScalar folder) =>
        folder.Value.Length <= MaxCommandLength && Path.IsPathFullyQualified(folder.Value) && !folder.Value.Any(char.IsControl)
            ? folder.Value
            : throw new DefinitionFormatException(folder.Line, "project_folders: holds something that is not a folder's full path. There is no shell, so ~ and a relative path are not understood.");

    /// <summary>A list of plain texts. The problem never repeats one: under <c>env</c> or <c>headers</c> it may be a value.</summary>
    private static IEnumerable<YamlScalar> Texts(YamlNode value, string key, int most)
    {
        if (value is not YamlList list)
        {
            throw new DefinitionFormatException(value.Line, $"{key}: is not a list.");
        }

        if (list.Items.Count > most)
        {
            throw new DefinitionFormatException(list.Line, $"{key}: lists more than {most}.");
        }

        return list.Items.Select(item => item as YamlScalar ?? throw new DefinitionFormatException(item.Line, $"{key}: holds something that is not a plain text."));
    }

    /// <summary>A little of the file's text as a problem shows it, so a file cannot fill the line.</summary>
    private static string Shown(string text) => text.Length <= ShownLength ? text : text[..ShownLength] + "…";
}
