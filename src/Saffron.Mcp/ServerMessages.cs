using System.Buffers;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using Saffron.Core.Connections;

namespace Saffron.Mcp;

/// <summary>One page of a server's tools.</summary>
/// <param name="Next">The cursor of the next page; null on the last.</param>
internal sealed record ToolPage(IReadOnlyList<ReadTool?> Tools, string? Next);

/// <summary>A tool that can be offered, by the server's own name. Null in a page's list where one cannot.</summary>
internal sealed record ReadTool(string Name, string Description, JsonElement InputSchema);

/// <summary>
/// Reads what a server answers (feature 0039, AC-6, AC-16 and AC-17) from the JSON itself and not through the library's own types, which
/// refuse a whole page for one odd tool. Only what is named here is taken: a tool's <c>_meta</c>, <c>annotations</c>, title and icons, and
/// anything else a server adds, go no further, as the runtime acts on some of them (spike V6, finding 4).
/// </summary>
internal static class ServerMessages
{
    private const int NamedLength = 200;

    private static readonly JsonWriterOptions AsWritten = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>
    /// <paramref name="node"/> as an element with memory of its own, in compact form. Throws what <see cref="IsUnreadable"/> names for
    /// JSON that cannot be used, such as a key that appears twice.
    /// </summary>
    public static JsonElement Element(JsonNode? node)
    {
        ArrayBufferWriter<byte> bytes = new();
        using (Utf8JsonWriter writer = new(bytes, AsWritten))
        {
            if (node is null)
            {
                writer.WriteNullValue();
            }
            else
            {
                node.WriteTo(writer);
            }
        }

        using JsonDocument document = JsonDocument.Parse(bytes.WrittenMemory);
        return document.RootElement.Clone();
    }

    /// <summary>What reading a server's JSON can throw: its text is then in the message, so only that it happened is kept.</summary>
    public static bool IsUnreadable(Exception failure) => failure is JsonException or InvalidOperationException or ArgumentException or FormatException;

    /// <summary>The page in <paramref name="result"/>, a <c>tools/list</c> result; null when it is not one.</summary>
    public static ToolPage? Page(JsonElement result)
    {
        if (result.ValueKind != JsonValueKind.Object || !result.TryGetProperty("tools", out JsonElement tools) || tools.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        return new ToolPage([.. tools.EnumerateArray().Select(Tool)], Text(result, "nextCursor"));
    }

    /// <summary>
    /// One tool, its description cut to the limit; null when its name, its description or its schema is not what the protocol says, or
    /// the name or the schema is past its limit.
    /// </summary>
    private static ReadTool? Tool(JsonElement tool)
    {
        try
        {
            if (tool.ValueKind != JsonValueKind.Object
                || Text(tool, "name") is not { Length: > 0 and <= ConnectionLimits.ToolNameLength } name
                || !tool.TryGetProperty("inputSchema", out JsonElement schema) || schema.ValueKind != JsonValueKind.Object
                || Encoding.UTF8.GetByteCount(schema.GetRawText()) > ConnectionLimits.SchemaBytes)
            {
                return null;
            }

            string description = string.Empty;
            if (tool.TryGetProperty("description", out JsonElement described))
            {
                if (described.ValueKind != JsonValueKind.String)
                {
                    return null;
                }

                description = Cut(described.GetString()!, ConnectionLimits.DescriptionLength);
            }

            return new ReadTool(name, description, schema.Clone());
        }
        catch (Exception failure) when (IsUnreadable(failure))
        {
            // A text of half a character, which cannot be a .NET string.
            return null;
        }
    }

    /// <summary>The answer in <paramref name="result"/>, a <c>tools/call</c> result; null when it is not one.</summary>
    public static ConnectionAnswer? Answer(JsonElement result)
    {
        if (result.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        List<string> parts = [];
        if (result.TryGetProperty("content", out JsonElement content))
        {
            if (content.ValueKind != JsonValueKind.Array)
            {
                return null;
            }

            parts.AddRange(content.EnumerateArray().Select(Part));
        }

        if (parts.Count == 0 && result.TryGetProperty("structuredContent", out JsonElement structured) && structured.ValueKind != JsonValueKind.Null)
        {
            // The protocol asks a server to give the same as text too; where it did not, this is all there is.
            parts.Add(structured.GetRawText());
        }

        string text = string.Join('\n', parts);
        bool isError = result.TryGetProperty("isError", out JsonElement error) && error.ValueKind == JsonValueKind.True;
        return new ConnectionAnswer(Cut(text, ConnectionLimits.ResultLength), isError, text.Length);
    }

    private static string Part(JsonElement block)
    {
        string? kind = block.ValueKind == JsonValueKind.Object ? Text(block, "type") : null;
        return kind switch
        {
            "text" => Text(block, "text") ?? string.Empty,
            "image" => $"[An image, not shown{Named(Text(block, "mimeType"))}]",
            "audio" => $"[A sound, not passed on{Named(Text(block, "mimeType"))}]",
            "resource_link" => $"[A link to a file, not opened{Named(Text(block, "uri") ?? Text(block, "name"))}]",
            "resource" => $"[A file, not passed on{Named(block.TryGetProperty("resource", out JsonElement file) && file.ValueKind == JsonValueKind.Object ? Text(file, "uri") : null)}]",
            _ => "[Something Saffron does not know, not passed on]",
        };
    }

    private static string Named(string? name) => string.IsNullOrEmpty(name) ? string.Empty : ": " + Cut(name, NamedLength);

    private static string? Text(JsonElement parent, string name) =>
        parent.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    /// <summary>The first <paramref name="most"/> characters, one fewer where that would be half of one.</summary>
    public static string Cut(string text, int most)
    {
        if (text.Length <= most)
        {
            return text;
        }

        return text[..(char.IsHighSurrogate(text[most - 1]) ? most - 1 : most)];
    }
}
