using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Saffron.Bridge.Tests.Support;

/// <summary>A Messages endpoint on the loopback address: makes the call it is given once, then ends the turn.</summary>
internal sealed class StandInModel : IAsyncDisposable
{
    private readonly HttpListener _listener;
    private readonly (string Name, string Input)? _call;
    private readonly Task _serving;

    private StandInModel(HttpListener listener, string address, (string Name, string Input)? call)
    {
        (_listener, Address, _call) = (listener, address, call);
        _serving = ServeAsync();
    }

    public string Address { get; }

    public List<string> Offered { get; } = [];

    public List<string> ToolResults { get; } = [];

    /// <summary>The body of each request for a message, whole.</summary>
    public List<string> Requests { get; } = [];

    /// <summary>The path of every request, the ones it has no answer for with them.</summary>
    public List<string> Paths { get; } = [];

    /// <summary>What it says when it makes no call.</summary>
    public string Says { get; init; } = "Done.";

    /// <summary>How often the CLI asked how many tokens something is.</summary>
    public int Counted { get; private set; }

    public string FirstSize { get; private set; } = string.Empty;

    public static StandInModel Start((string Name, string Input)? call, string says = "Done.")
    {
        using System.Net.Sockets.TcpListener free = new(IPAddress.Loopback, 0);
        free.Start();
        int port = ((IPEndPoint)free.LocalEndpoint).Port;
        free.Stop();
        string address = $"http://127.0.0.1:{port}";
        HttpListener listener = new();
        listener.Prefixes.Add(address + "/");
        listener.Start();
        return new StandInModel(listener, address, call) { Says = says };
    }

    public async ValueTask DisposeAsync()
    {
        _listener.Close();
        await _serving;
    }

    private async Task ServeAsync()
    {
        while (true)
        {
            HttpListenerContext context;
            try
            {
                context = await _listener.GetContextAsync();
            }
            catch (Exception closed) when (closed is HttpListenerException or ObjectDisposedException)
            {
                return;
            }

            using StreamReader reader = new(context.Request.InputStream, Encoding.UTF8);
            string body = await reader.ReadToEndAsync();
            Paths.Add(context.Request.Url!.AbsolutePath);
            if (context.Request.Url!.AbsolutePath == "/v1/messages/count_tokens")
            {
                // More tokens than characters: the worst a real answer could count to.
                Counted++;
                context.Response.ContentType = "application/json";
                await context.Response.OutputStream.WriteAsync(Encoding.UTF8.GetBytes("{\"input_tokens\":" + (body.Length * 3) + "}"));
                context.Response.Close();
                continue;
            }

            if (context.Request.Url!.AbsolutePath != "/v1/messages" || body.Length == 0)
            {
                context.Response.StatusCode = 404;
                context.Response.Close();
                continue;
            }

            Requests.Add(body);
            byte[] answer = Encoding.UTF8.GetBytes(Answer(JsonNode.Parse(body)!));
            context.Response.ContentType = "text/event-stream";
            await context.Response.OutputStream.WriteAsync(answer);
            context.Response.Close();
        }
    }

    private string Answer(JsonNode body)
    {
        JsonArray offered = body["tools"] as JsonArray ?? [];
        if (offered.Count > 0 && Offered.Count == 0)
        {
            Offered.AddRange(offered.Select(tool => tool!["name"]!.GetValue<string>()));
            FirstSize = $"system {body["system"]?.ToJsonString().Length ?? 0} characters, tools {offered.ToJsonString().Length}, messages {body["messages"]!.ToJsonString().Length}";
        }

        List<JsonNode> results = [.. body["messages"]!.AsArray().Select(message => message!["content"]).OfType<JsonArray>().SelectMany(blocks => blocks).OfType<JsonNode>()
            .Where(block => block["type"]?.GetValue<string>() == "tool_result")];
        if (results.Count > 0)
        {
            ToolResults.AddRange(results.Select(result => result["content"] is JsonArray parts ? string.Concat(parts.Select(part => part!["text"]?.GetValue<string>())) : result["content"]?.GetValue<string>() ?? string.Empty));
        }

        (string Name, string Input)? call = offered.Count > 0 && results.Count == 0 ? _call : null;
        string block = call is (string name, _)
            ? """{"type":"tool_use","id":"toolu_1","name":"NAME","input":{}}""".Replace("NAME", name, StringComparison.Ordinal)
            : """{"type":"text","text":""}""";
        string delta = call is (_, string input) ? """{"type":"input_json_delta","partial_json":INPUT}""".Replace("INPUT", JsonSerializer.Serialize(input), StringComparison.Ordinal) : "{\"type\":\"text_delta\",\"text\":" + JsonSerializer.Serialize(Says) + "}";
        string model = JsonSerializer.Serialize(body["model"]?.GetValue<string>() ?? "stand-in");
        string stop = call is not null ? "tool_use" : "end_turn";
        (string Event, string Data)[] events =
        [
            ("message_start", "{\"type\":\"message_start\",\"message\":{\"id\":\"msg_1\",\"type\":\"message\",\"role\":\"assistant\",\"model\":" + model + ",\"content\":[],\"stop_reason\":null,\"stop_sequence\":null,\"usage\":{\"input_tokens\":1,\"output_tokens\":1}}}"),
            ("content_block_start", "{\"type\":\"content_block_start\",\"index\":0,\"content_block\":" + block + "}"),
            ("content_block_delta", "{\"type\":\"content_block_delta\",\"index\":0,\"delta\":" + delta + "}"),
            ("content_block_stop", """{"type":"content_block_stop","index":0}"""),
            ("message_delta", "{\"type\":\"message_delta\",\"delta\":{\"stop_reason\":\"" + stop + "\",\"stop_sequence\":null},\"usage\":{\"output_tokens\":1}}"),
            ("message_stop", """{"type":"message_stop"}"""),
        ];
        return string.Concat(events.Select(sent => $"event: {sent.Event}\ndata: {sent.Data}\n\n"));
    }
}
