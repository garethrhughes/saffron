using System.Text.Json;
using System.Text.Unicode;
using Saffron.Contracts.Common;
using Saffron.Core.Definitions;

namespace Saffron.Core.Connections;

/// <summary>A value of an entry's <c>env</c> or <c>headers</c> as the picked file has it.</summary>
/// <param name="Value">A number, <c>true</c> or <c>false</c> as it is written; null for <c>null</c>.</param>
internal sealed record ImportedValue(string Name, SecretText? Value)
{
    /// <summary>It is a list or a set of its own, which no value is.</summary>
    public bool IsNoValue { get; init; }

    public override string ToString() => nameof(ImportedValue);
}

/// <summary>One server as another tool's file has it (feature 0042, AC-25). All of it is text from outside, and can hold keys: never logged.</summary>
internal sealed class ImportedServer(string name)
{
    public string Name { get; } = name;

    /// <summary>It has no settings under it.</summary>
    public bool IsNoServer { get; set; }

    /// <summary>What it says of how it is reached, under <c>type</c> or <c>transport</c>; null when it says nothing.</summary>
    public string? Kind { get; set; }

    public bool HasCommand { get; set; }

    /// <summary>Null when what is there is no text.</summary>
    public string? Command { get; set; }

    /// <summary>Null when what is there is no list of texts.</summary>
    public IReadOnlyList<string>? Arguments { get; set; } = [];

    public bool HasAddress { get; set; }

    /// <summary>Null when what is there is no text.</summary>
    public string? Address { get; set; }

    /// <summary>Null when what is there is no set of names.</summary>
    public IReadOnlyList<ImportedValue>? Environment { get; set; } = [];

    /// <inheritdoc cref="Environment"/>
    public IReadOnlyList<ImportedValue>? Headers { get; set; } = [];

    /// <summary>The names of its settings that mean nothing here, in the file's order, with those that mean something only for the other kind.</summary>
    public List<string> Others { get; } = [];
}

/// <summary>
/// Reads the servers out of another tool's settings (feature 0042, AC-24 and AC-25; D-4): what is under <c>mcpServers</c> or <c>servers</c> at the top. Everything
/// else is passed over as it is read, and none of it is kept. No key may be there twice, wherever it is, as tools differ in which of the two counts. A mistake is
/// told by its line and nothing of the text. Pure.
/// </summary>
internal static class ImportFile
{
    public const int MaxBytes = 1024 * 1024;

    /// <summary>More than any person has; it keeps the list one that can be read.</summary>
    public const int MaxServers = 256;

    private const int MaxDepth = 64;

    private static ReadOnlySpan<byte> Mark => [0xEF, 0xBB, 0xBF];

    /// <exception cref="DefinitionFormatException">Why the file can't be used, with the line.</exception>
    public static IReadOnlyList<ImportedServer> Read(ReadOnlySpan<byte> file)
    {
        if (!Utf8.IsValid(file))
        {
            throw new DefinitionFormatException(null, "The file is not UTF-8.");
        }

        ReadOnlySpan<byte> json = file.StartsWith(Mark) ? file[Mark.Length..] : file;
        Utf8JsonReader reader = new(json, new JsonReaderOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true, MaxDepth = MaxDepth });
        try
        {
            return Servers(ref reader, json);
        }
        catch (JsonException mistake)
        {
            // Its own words quote the file.
            throw new DefinitionFormatException((int)(mistake.LineNumber ?? 0) + 1, "The file is not JSON that Saffron can read.");
        }
        catch (InvalidOperationException)
        {
            throw Mistake(ref reader, json, "The file has a text with half a character in it.");
        }
    }

    private static List<ImportedServer> Servers(ref Utf8JsonReader reader, ReadOnlySpan<byte> json)
    {
        reader.Read();
        if (reader.TokenType != JsonTokenType.StartObject)
        {
            throw Mistake(ref reader, json, "The file doesn't start with {.");
        }

        List<ImportedServer> servers = [];
        bool hasList = false;
        HashSet<string> names = new(StringComparer.Ordinal);
        while (NextName(ref reader, json, names) is string name)
        {
            if (name is not ("mcpServers" or "servers"))
            {
                PassOver(ref reader, json);
                continue;
            }

            if (reader.TokenType != JsonTokenType.StartObject)
            {
                throw Mistake(ref reader, json, $"{name} is not a set of names, each with its settings under it.");
            }

            hasList = true;
            HashSet<string> own = new(StringComparer.Ordinal);
            while (NextName(ref reader, json, own) is string server)
            {
                if (servers.Count == MaxServers)
                {
                    throw Mistake(ref reader, json, $"The file has more than {MaxServers} servers.");
                }

                servers.Add(Server(ref reader, json, server));
            }
        }

        // Finds what follows the end.
        reader.Read();
        return hasList ? servers : throw new DefinitionFormatException(null, "The file has no mcpServers and no servers at its top. Saffron looks nowhere else in it.");
    }

    private static ImportedServer Server(ref Utf8JsonReader reader, ReadOnlySpan<byte> json, string name)
    {
        ImportedServer server = new(name);
        if (reader.TokenType != JsonTokenType.StartObject)
        {
            PassOver(ref reader, json);
            server.IsNoServer = true;
            return server;
        }

        HashSet<string> names = new(StringComparer.Ordinal);
        while (NextName(ref reader, json, names) is string setting)
        {
            if (reader.TokenType == JsonTokenType.Null)
            {
                // Other tools write null for what isn't set.
                continue;
            }

            switch (setting)
            {
                case "command":
                    server.HasCommand = true;
                    server.Command = Text(ref reader, json);
                    break;
                case "args":
                    server.Arguments = Texts(ref reader, json);
                    server.Others.Add(setting);
                    break;
                case "url":
                    server.HasAddress = true;
                    server.Address = Text(ref reader, json);
                    break;
                case "env":
                    server.Environment = Values(ref reader, json);
                    server.Others.Add(setting);
                    break;
                case "headers":
                    server.Headers = Values(ref reader, json);
                    server.Others.Add(setting);
                    break;
                case "type" or "transport":
                    // With both, one that isn't known decides: it says so.
                    server.Kind = server.Kind is null || Kinds.IsKnown(server.Kind) ? Text(ref reader, json) ?? string.Empty : Skipped(ref reader, json, server.Kind);
                    break;
                default:
                    PassOver(ref reader, json);
                    server.Others.Add(setting);
                    break;
            }
        }

        return server;
    }

    private static string Skipped(ref Utf8JsonReader reader, ReadOnlySpan<byte> json, string kept)
    {
        PassOver(ref reader, json);
        return kept;
    }

    private static string? Text(ref Utf8JsonReader reader, ReadOnlySpan<byte> json)
    {
        if (reader.TokenType == JsonTokenType.String)
        {
            return reader.GetString();
        }

        PassOver(ref reader, json);
        return null;
    }

    private static List<string>? Texts(ref Utf8JsonReader reader, ReadOnlySpan<byte> json)
    {
        if (reader.TokenType != JsonTokenType.StartArray)
        {
            PassOver(ref reader, json);
            return null;
        }

        List<string> texts = [];
        bool areTexts = true;
        while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
        {
            if (Text(ref reader, json) is string text)
            {
                texts.Add(text);
            }
            else
            {
                areTexts = false;
            }
        }

        return areTexts ? texts : null;
    }

    private static List<ImportedValue>? Values(ref Utf8JsonReader reader, ReadOnlySpan<byte> json)
    {
        if (reader.TokenType != JsonTokenType.StartObject)
        {
            PassOver(ref reader, json);
            return null;
        }

        List<ImportedValue> values = [];
        HashSet<string> names = new(StringComparer.Ordinal);
        while (NextName(ref reader, json, names) is string name)
        {
            switch (reader.TokenType)
            {
                case JsonTokenType.String:
                    values.Add(new ImportedValue(name, new SecretText(reader.GetString()!)));
                    break;
                case JsonTokenType.Number:
                    values.Add(new ImportedValue(name, new SecretText(System.Text.Encoding.UTF8.GetString(reader.ValueSpan))));
                    break;
                case JsonTokenType.True or JsonTokenType.False:
                    values.Add(new ImportedValue(name, new SecretText(reader.TokenType == JsonTokenType.True ? "true" : "false")));
                    break;
                case JsonTokenType.Null:
                    values.Add(new ImportedValue(name, null));
                    break;
                default:
                    PassOver(ref reader, json);
                    values.Add(new ImportedValue(name, null) { IsNoValue = true });
                    break;
            }
        }

        return values;
    }

    /// <summary>The next name of the set the reader is in, with the reader on what it names; null at the set's end.</summary>
    private static string? NextName(ref Utf8JsonReader reader, ReadOnlySpan<byte> json, HashSet<string> before)
    {
        reader.Read();
        if (reader.TokenType != JsonTokenType.PropertyName)
        {
            return null;
        }

        string name = reader.GetString()!;
        if (!before.Add(name))
        {
            throw Mistake(ref reader, json, "A key appears twice in one place.");
        }

        reader.Read();
        return name;
    }

    /// <summary>Goes to the end of what the reader is on, and keeps nothing of it. A key that is there twice is found here too.</summary>
    private static void PassOver(ref Utf8JsonReader reader, ReadOnlySpan<byte> json)
    {
        if (reader.TokenType == JsonTokenType.StartArray)
        {
            while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
            {
                PassOver(ref reader, json);
            }
        }
        else if (reader.TokenType == JsonTokenType.StartObject)
        {
            HashSet<string> names = new(StringComparer.Ordinal);
            while (NextName(ref reader, json, names) is not null)
            {
                PassOver(ref reader, json);
            }
        }
    }

    private static DefinitionFormatException Mistake(ref Utf8JsonReader reader, ReadOnlySpan<byte> json, string reason) =>
        new(json[..(int)reader.TokenStartIndex].Count((byte)'\n') + 1, reason);

    /// <summary>What other tools call the two ways a server is reached that Saffron knows.</summary>
    internal static class Kinds
    {
        public static bool IsProgram(string kind) => string.Equals(kind, "stdio", StringComparison.OrdinalIgnoreCase);

        public static bool IsWeb(string kind) => kind.Replace("-", string.Empty, StringComparison.Ordinal).Replace("_", string.Empty, StringComparison.Ordinal).ToLowerInvariant() is "http" or "streamablehttp";

        public static bool IsKnown(string kind) => IsProgram(kind) || IsWeb(kind);

        public static bool IsOlder(string kind) => string.Equals(kind, "sse", StringComparison.OrdinalIgnoreCase);
    }
}
