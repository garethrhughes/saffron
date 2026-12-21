using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Saffron.Core.Text;

namespace Saffron.Core.Definitions;

/// <summary>The types a returned field may have (feature 0007, section 1.2).</summary>
public enum ReturnFieldType
{
    Text,
    Number,
    Boolean,
    OneOf,
    Path,
    Paths,
    List,
    Objects,
}

/// <summary>
/// One field an agent returns. <see cref="Values"/> only for <see cref="ReturnFieldType.OneOf"/>; <see cref="Fields"/>
/// only for <see cref="ReturnFieldType.Objects"/>, one level deep.
/// </summary>
public sealed record ReturnField(string Name, ReturnFieldType Type, string? Shows, IReadOnlyList<string> Values, IReadOnlyList<ReturnField> Fields)
{
    /// <summary>
    /// A <see cref="ReturnFieldType.Text"/> field that may be empty, to say "not found". Only Saffron's own agents declare one
    /// (feature 0034, AC-8: <c>command-finder</c>); no file can.
    /// </summary>
    public bool MayBeEmpty { get; init; }
}

/// <summary>
/// The JSON an agent declares it returns (ADR 0010; feature 0007, section 1.2). Parsed and checked in 3a; asked for and
/// checked against a reply in 3b. No <c>returns:</c> block is <see cref="Default"/>: <c>{ summary: text }</c>.
/// </summary>
public sealed partial record ReturnsDeclaration(IReadOnlyList<ReturnField> Fields)
{
    public const int MaxFields = 32;

    /// <summary>The most the JSON Schema may be, in UTF-8 bytes (it is one command-line argument).</summary>
    public const int MaxSchemaBytes = 64 * 1024;

    private const int MaxValues = 32;
    private const int MaxShowsLength = 200;

    private const string PathHint = "A path relative to the working folder, never absolute.";
    private const string PathsHint = "Paths relative to the working folder, never absolute.";

    /// <summary>The <c>type:</c> words a field may have, each to its type (the shipped skill's drift tests read it, feature 0019, AC-6).</summary>
    public static IReadOnlyDictionary<string, ReturnFieldType> TypeNames { get; } = new Dictionary<string, ReturnFieldType>(StringComparer.Ordinal)
    {
        ["text"] = ReturnFieldType.Text,
        ["number"] = ReturnFieldType.Number,
        ["boolean"] = ReturnFieldType.Boolean,
        ["one_of"] = ReturnFieldType.OneOf,
        ["path"] = ReturnFieldType.Path,
        ["paths"] = ReturnFieldType.Paths,
        ["list"] = ReturnFieldType.List,
        ["objects"] = ReturnFieldType.Objects,
    };

    public static ReturnsDeclaration Default { get; } =
        new([new ReturnField("summary", ReturnFieldType.Text, "The step's one-line summary", [], [])]);

    /// <summary>
    /// Ends at <c>\z</c>, not <c>$</c>, which matches before a final line break (infosec I-B, third re-review of 4a). A name
    /// read here has already been refused for a line break by <see cref="FrontMatter.Text"/>, so no test reaches it.
    /// </summary>
    [GeneratedRegex("^[a-z][a-z0-9_]{0,63}\\z", RegexOptions.CultureInvariant)]
    private static partial Regex FieldNamePattern();

    /// <summary>Reads a <c>returns:</c> mapping. Throws <see cref="DefinitionFormatException"/> with the file's line.</summary>
    internal static ReturnsDeclaration Parse(YamlMap mapping)
    {
        ReturnsDeclaration declaration = new(ParseFields(mapping, nested: false));
        if (Encoding.UTF8.GetByteCount(declaration.ToJsonSchema()) > MaxSchemaBytes)
        {
            // Infosec review of 3b, M-1: the schema goes on the CLI's command line, where one argument may be 128 KiB.
            throw new DefinitionFormatException(FrontMatter.FileLine(mapping), $"returns is larger than {MaxSchemaBytes / 1024} KiB as a JSON Schema.");
        }

        return declaration;
    }

    /// <summary>
    /// The JSON Schema: an object with every field required and no others (section 1.2), but the reserved <c>blocked</c>,
    /// which any agent may add (feature 0028, AC-5).
    /// </summary>
    public string ToJsonSchema()
    {
        using MemoryStream buffer = new();
        using (Utf8JsonWriter writer = new(buffer))
        {
            WriteObject(writer, Fields, blocked: true);
        }

        return Encoding.UTF8.GetString(buffer.ToArray());
    }

    private static List<ReturnField> ParseFields(YamlMap mapping, bool nested)
    {
        if (mapping.Entries.Count == 0)
        {
            throw new DefinitionFormatException(FrontMatter.FileLine(mapping), "returns has no fields.");
        }

        if (mapping.Entries.Count > MaxFields)
        {
            throw new DefinitionFormatException(FrontMatter.FileLine(mapping), $"returns has more than {MaxFields} fields.");
        }

        List<ReturnField> fields = [];
        foreach ((YamlScalar keyNode, YamlNode valueNode) in mapping.Entries)
        {
            string name = FrontMatter.Text(keyNode, "A field name", 64);
            if (!FieldNamePattern().IsMatch(name))
            {
                throw new DefinitionFormatException(FrontMatter.FileLine(keyNode), $"The field name {name} is not lower-case letters, digits and underscores.");
            }

            if (!nested && name == BlockedField.Name)
            {
                // Feature 0028, AC-5: every agent may return it, so none declares it.
                throw new DefinitionFormatException(FrontMatter.FileLine(keyNode), "The field name blocked is reserved: every agent may return it to say it is stuck.");
            }

            fields.Add(ParseField(name, valueNode, nested));
        }

        return fields;
    }

    private static ReturnField ParseField(string name, YamlNode node, bool nested)
    {
        int line = FrontMatter.FileLine(node);
        if (node is not YamlMap map)
        {
            throw new DefinitionFormatException(line, $"The field {name} is not a set of keys and values (type, shows).");
        }

        string? typeName = null;
        string? shows = null;
        IReadOnlyList<string> values = [];
        IReadOnlyList<ReturnField> fields = [];
        YamlNode? valuesNode = null;
        YamlNode? fieldsNode = null;
        foreach ((YamlScalar keyNode, YamlNode valueNode) in map.Entries)
        {
            string key = keyNode.Value;
            switch (key)
            {
                case "type":
                    typeName = FrontMatter.Text(valueNode, $"The type of {name}", 32);
                    break;
                case "shows":
                    shows = FrontMatter.Text(valueNode, $"shows of {name}", MaxShowsLength);
                    break;
                case "values":
                    valuesNode = valueNode;
                    break;
                case "fields":
                    fieldsNode = valueNode;
                    break;
                default:
                    throw new DefinitionFormatException(FrontMatter.FileLine(keyNode), $"The field {name} has an unknown key {key}.");
            }
        }

        if (typeName is null)
        {
            throw new DefinitionFormatException(line, $"The field {name} has no type.");
        }

        if (!TypeNames.TryGetValue(typeName, out ReturnFieldType type))
        {
            throw new DefinitionFormatException(line, $"The field {name} has an unknown type {typeName}.");
        }

        if (type == ReturnFieldType.OneOf)
        {
            values = ParseValues(name, valuesNode ?? throw new DefinitionFormatException(line, $"The field {name} is one_of with no values."));
        }
        else if (valuesNode is not null)
        {
            throw new DefinitionFormatException(FrontMatter.FileLine(valuesNode), $"The field {name} has values but is not one_of.");
        }

        if (type == ReturnFieldType.Objects)
        {
            if (nested)
            {
                throw new DefinitionFormatException(line, $"The field {name} is objects inside objects; one level only.");
            }

            fields = fieldsNode is YamlMap fieldMap
                ? ParseFields(fieldMap, nested: true)
                : throw new DefinitionFormatException(line, $"The field {name} is objects with no fields.");
        }
        else if (fieldsNode is not null)
        {
            throw new DefinitionFormatException(FrontMatter.FileLine(fieldsNode), $"The field {name} has fields but is not objects.");
        }

        return new ReturnField(name, type, shows, values, fields);
    }

    private static List<string> ParseValues(string name, YamlNode node)
    {
        if (node is not YamlList sequence || sequence.Items.Count == 0)
        {
            throw new DefinitionFormatException(FrontMatter.FileLine(node), $"The values of {name} are not a list.");
        }

        if (sequence.Items.Count > MaxValues)
        {
            throw new DefinitionFormatException(FrontMatter.FileLine(node), $"{name} has more than {MaxValues} values.");
        }

        List<string> values = [];
        foreach (YamlNode child in sequence.Items)
        {
            string value = FrontMatter.Text(child, $"A value of {name}", 64);
            if (!string.Equals(HiddenCharacters.Replace(value), value, StringComparison.Ordinal))
            {
                // Infosec's final review of 4c, L-1: a value is drawn as a row's label and the returned block's status.
                throw new DefinitionFormatException(FrontMatter.FileLine(child), $"A value of {name} has a character that draws as nothing or moves its neighbours.");
            }

            if (values.Contains(value, StringComparer.Ordinal))
            {
                throw new DefinitionFormatException(FrontMatter.FileLine(child), $"{name} has the value {value} twice.");
            }

            values.Add(value);
        }

        return values;
    }

    private static void WriteObject(Utf8JsonWriter writer, IReadOnlyList<ReturnField> fields, bool blocked = false)
    {
        writer.WriteStartObject();
        writer.WriteString("type", "object");
        writer.WriteStartObject("properties");
        foreach (ReturnField field in fields)
        {
            writer.WritePropertyName(field.Name);
            WriteField(writer, field);
        }

        if (blocked)
        {
            writer.WriteStartObject(BlockedField.Name);
            writer.WriteString("type", "string");
            writer.WriteString("description", BlockedField.Description);
            writer.WriteEndObject();
        }

        writer.WriteEndObject();
        writer.WriteStartArray("required");
        foreach (ReturnField field in fields)
        {
            writer.WriteStringValue(field.Name);
        }

        writer.WriteEndArray();
        writer.WriteBoolean("additionalProperties", false);
        writer.WriteEndObject();
    }

    private static void WriteField(Utf8JsonWriter writer, ReturnField field)
    {
        if (field.Type == ReturnFieldType.Objects)
        {
            writer.WriteStartObject();
            writer.WriteString("type", "array");
            WriteDescription(writer, field);
            writer.WritePropertyName("items");
            WriteObject(writer, field.Fields);
            writer.WriteEndObject();
            return;
        }

        writer.WriteStartObject();
        switch (field.Type)
        {
            case ReturnFieldType.Text:
            case ReturnFieldType.Path:
                writer.WriteString("type", "string");
                break;
            case ReturnFieldType.Number:
                writer.WriteString("type", "number");
                break;
            case ReturnFieldType.Boolean:
                writer.WriteString("type", "boolean");
                break;
            case ReturnFieldType.OneOf:
                writer.WriteString("type", "string");
                writer.WriteStartArray("enum");
                foreach (string value in field.Values)
                {
                    writer.WriteStringValue(value);
                }

                writer.WriteEndArray();
                break;
            case ReturnFieldType.Paths:
            case ReturnFieldType.List:
                writer.WriteString("type", "array");
                writer.WriteStartObject("items");
                writer.WriteString("type", "string");
                writer.WriteEndObject();
                break;
            default:
                throw new InvalidOperationException("Unknown field type.");
        }

        WriteDescription(writer, field);
        writer.WriteEndObject();
    }

    /// <summary>
    /// The field's <c>shows</c>; for a path, also that it is relative to the working folder (feature 0008: on CLI 2.1.337
    /// a model copied a tool's absolute paths into its reply, which the check refuses).
    /// </summary>
    private static void WriteDescription(Utf8JsonWriter writer, ReturnField field)
    {
        string? relative = field.Type switch
        {
            ReturnFieldType.Path => PathHint,
            ReturnFieldType.Paths => PathsHint,
            _ => null,
        };
        string? description = (field.Shows, relative) switch
        {
            (null, null) => null,
            (string shows, null) => shows,
            (null, string hint) => hint,
            (string shows, string hint) => shows.TrimEnd().TrimEnd('.') + ". " + hint,
        };
        if (description is not null)
        {
            writer.WriteString("description", description);
        }
    }
}
