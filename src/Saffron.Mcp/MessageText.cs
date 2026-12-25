using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization.Metadata;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;

namespace Saffron.Mcp;

/// <summary>One message as text, for either kind of server: what Saffron writes, and what it makes of what came.</summary>
internal static class MessageText
{
    public const string CancelledMethod = "notifications/cancelled";

    private static readonly JsonTypeInfo<JsonRpcMessage> Message = McpJsonUtilities.DefaultOptions.GetTypeInfo<JsonRpcMessage>();

    public static byte[] Of(JsonRpcMessage message) => JsonSerializer.SerializeToUtf8Bytes(message, Message);

    /// <summary>A request's number, which can be a text too, as JSON.</summary>
    public static JsonNode NumberOf(RequestId id) => JsonSerializer.SerializeToNode(id, McpJsonUtilities.DefaultOptions.GetTypeInfo<RequestId>())!;

    /// <summary>
    /// The message in <paramref name="line"/>; null when there is none, as in a line a server prints by mistake. A cancel of the server's
    /// is passed over too: Saffron's only replies are refusals made at once, and each request read has exactly one.
    /// </summary>
    public static JsonRpcMessage? Read(string line)
    {
        if (string.IsNullOrWhiteSpace(line))
        {
            return null;
        }

        string whole = HalfCharacters.Replaced(line);
        try
        {
            return JsonSerializer.Deserialize(whole, Message) is { } message and not JsonRpcNotification { Method: CancelledMethod } ? message : null;
        }
        catch (Exception failure) when (ServerMessages.IsUnreadable(failure))
        {
            return IsTooDeep(whole) ? throw new TooDeepException() : null;
        }
    }

    /// <summary>Whether <paramref name="line"/> is JSON whose one fault is that it is nested deeper than the library reads.</summary>
    private static bool IsTooDeep(string line)
    {
        Utf8JsonReader reader = new(Encoding.UTF8.GetBytes(line), new JsonReaderOptions { MaxDepth = int.MaxValue });
        int limit = McpJsonUtilities.DefaultOptions.MaxDepth is > 0 and int set ? set : DefaultDepth;
        bool deep = false;
        try
        {
            while (reader.Read())
            {
                deep |= reader.CurrentDepth >= limit;
            }

            return deep;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    /// <summary>What <see cref="JsonSerializerOptions.MaxDepth"/> means by 0.</summary>
    private const int DefaultDepth = 64;
}
