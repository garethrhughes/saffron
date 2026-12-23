using System.Buffers;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Saffron.Core.Connections;

namespace Saffron.Mcp;

/// <summary>One page of a server's tools: those that can be offered, and how many others there were.</summary>
/// <param name="Next">The cursor of the next page; null on the last.</param>
internal sealed record ToolPage(IReadOnlyList<ReadTool> Tools, int LeftOut, string? Next);

/// <summary>A tool that can be offered, by the server's own name.</summary>
/// <param name="Definition">A digest of the connection's own part and the tool as the server gave it, before its description was cut.</param>
/// <param name="DescriptionDigest">One of the whole description, and <paramref name="SchemaDigest"/> one of the schema.</param>
internal sealed record ReadTool(string Name, string Description, bool DescriptionIsCut, JsonElement InputSchema, string Definition, string DescriptionDigest, string SchemaDigest);

/// <summary>
/// Reads what a server answers (feature 0039, AC-6, AC-16 and AC-17) from the JSON itself and not through the library's own types, which
/// refuse a whole page for one odd tool. Only what is named here is taken: a tool's <c>_meta</c>, <c>annotations</c>, title and icons, and
/// anything else a server adds, go no further, as the runtime acts on some of them (spike V6, finding 4).
/// </summary>
internal static partial class ServerMessages
{
    // \z, not $: $ also matches before a final newline.
    [GeneratedRegex(@"^[A-Za-z0-9_./-]+\z", RegexOptions.CultureInvariant)]
    private static partial Regex PlainName();

    private const int NamedLength = 200;

    /// <summary>What <see cref="HalfCharacters"/> left, or a byte that was no text.</summary>
    private const char Broken = '\uFFFD';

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

    /// <summary>The page in <paramref name="result"/>, a <c>tools/list</c> result; null when it is not one. Past <paramref name="room"/> tools the rest are only counted.</summary>
    /// <param name="definedBy">What a definition is made with besides the tool itself.</param>
    public static ToolPage? Page(JsonElement result, int room, string definedBy)
    {
        if (result.ValueKind != JsonValueKind.Object || !result.TryGetProperty("tools", out JsonElement tools) || tools.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        List<ReadTool> read = [];
        int leftOut = 0;
        foreach (JsonElement one in tools.EnumerateArray())
        {
            if (read.Count < room && Tool(one, definedBy) is ReadTool tool)
            {
                read.Add(tool);
            }
            else
            {
                leftOut++;
            }
        }

        return new ToolPage(read, leftOut, Text(result, "nextCursor"));
    }

    /// <summary>
    /// One tool, its description cut to the limit; null when its name, its description or its schema is not what the protocol says, or
    /// the schema is past its limit or holds a broken character: a call would be made to another schema. A name has to be plain (security over
    /// stream C, L-2): the user reads it on a card, beside Saffron's own words, and writes it in the file.
    /// </summary>
    private static ReadTool? Tool(JsonElement tool, string definedBy)
    {
        try
        {
            if (tool.ValueKind != JsonValueKind.Object
                || Text(tool, "name") is not { Length: > 0 and <= ConnectionLimits.ToolNameLength } name
                || !tool.TryGetProperty("inputSchema", out JsonElement schema) || schema.ValueKind != JsonValueKind.Object
                || JsonMarshal.GetRawUtf8Value(schema).Length > ConnectionLimits.SchemaBytes
                || !PlainName().IsMatch(name) || schema.GetRawText().Contains(Broken))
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

                description = described.GetString()!;
            }

            return new ReadTool(
                name, Cut(description, ConnectionLimits.DescriptionLength), description.Length > ConnectionLimits.DescriptionLength, schema.Clone(),
                Digest.Of([definedBy, name, description, schema.GetRawText()]), Digest.Of([description]), Digest.Of([schema.GetRawText()]));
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

        StringBuilder shown = new();
        int parts = 0;
        long length = 0;
        void Add(string text)
        {
            length += text.Length + (parts > 0 ? 1 : 0);
            if (parts < ConnectionLimits.ResultParts && shown.Length <= ConnectionLimits.ResultLength)
            {
                shown.Append(parts > 0 ? "\n" : string.Empty).Append(text, 0, Math.Min(text.Length, ConnectionLimits.ResultLength + 1));
            }

            parts++;
        }

        if (result.TryGetProperty("content", out JsonElement content))
        {
            if (content.ValueKind != JsonValueKind.Array)
            {
                return null;
            }

            foreach (JsonElement block in content.EnumerateArray())
            {
                Add(Part(block));
            }
        }

        if (parts == 0 && result.TryGetProperty("structuredContent", out JsonElement structured) && structured.ValueKind != JsonValueKind.Null)
        {
            // The protocol asks a server to give the same as text too; where it did not, this is all there is.
            Add(structured.GetRawText());
        }

        bool isError = result.TryGetProperty("isError", out JsonElement error) && error.ValueKind == JsonValueKind.True;
        return new ConnectionAnswer(Cut(shown.ToString(), ConnectionLimits.ResultLength), isError, (int)length);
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
