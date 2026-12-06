using System.Text.Json;

namespace Saffron.Core.Definitions;

/// <summary>
/// A reply that matched its declaration, as the step keeps it (feature 0008, section 5): its fields in declaration order,
/// and each top-level field's declared type by name, so the thread can draw it without the agent's file.
/// </summary>
public static class ReturnedJson
{
    /// <summary>The type's name as an agent file writes it: <c>text</c>, <c>one_of</c>, <c>paths</c> and so on.</summary>
    public static string TypeName(ReturnFieldType type) => JsonNamingPolicy.SnakeCaseLower.ConvertName(type.ToString());

    public static Dictionary<string, string> TypesOf(ReturnsDeclaration declaration)
    {
        ArgumentNullException.ThrowIfNull(declaration);
        return declaration.Fields.ToDictionary(field => field.Name, field => TypeName(field.Type), StringComparer.Ordinal);
    }

    /// <summary>The checked object rewritten with its fields, and each object's in a list, in declaration order.</summary>
    public static JsonElement Ordered(ReturnsDeclaration declaration, JsonElement output)
    {
        ArgumentNullException.ThrowIfNull(declaration);
        using MemoryStream buffer = new();
        using (Utf8JsonWriter writer = new(buffer))
        {
            WriteObject(writer, declaration.Fields, output);
        }

        using JsonDocument document = JsonDocument.Parse(buffer.ToArray());
        return document.RootElement.Clone();
    }

    private static void WriteObject(Utf8JsonWriter writer, IReadOnlyList<ReturnField> fields, JsonElement value)
    {
        writer.WriteStartObject();
        foreach (ReturnField field in fields)
        {
            if (!value.TryGetProperty(field.Name, out JsonElement member))
            {
                continue;
            }

            writer.WritePropertyName(field.Name);
            if (field.Type == ReturnFieldType.Objects && member.ValueKind == JsonValueKind.Array)
            {
                writer.WriteStartArray();
                foreach (JsonElement item in member.EnumerateArray())
                {
                    WriteObject(writer, field.Fields, item);
                }

                writer.WriteEndArray();
            }
            else
            {
                member.WriteTo(writer);
            }
        }

        writer.WriteEndObject();
    }
}
