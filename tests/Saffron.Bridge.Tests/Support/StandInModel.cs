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

    /// <summary>What it says when it makes no call.</summary>
    public string Says { get; init; } = "Done.";

    /// <summary>How many requests, from the first, end as when the provider's safety declines them: with <c>stop_reason</c> <c>refusal</c>.</summary>
    public int Declines { get; init; }

    /// <summary>What such a one says before it is declined; empty when it was declined before any output, and then it has no block at all.</summary>
    public string BeforeItDeclines { get; init; } = string.Empty;

    /// <summary>How often the CLI asked how many tokens something is.</summary>
    public int Counted { get; private set; }

    public string FirstSize { get; private set; } = string.Empty;

    public static StandInModel Start((string Name, string Input)? call, string says = "Done.", int declines = 0, string beforeItDeclines = "")
    {
        using System.Net.Sockets.TcpListener free = new(IPAddress.Loopback, 0);
        free.Start();
        int port = ((IPEndPoint)free.LocalEndpoint).Port;
        free.Stop();
        string address = $"http://127.0.0.1:{port}";
        HttpListener listener = new();
        listener.Prefixes.Add(address + "/");
        listener.Start();
        return new StandInModel(listener, address, call) { Says = says, Declines = declines, BeforeItDeclines = beforeItDeclines };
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

            byte[] answer = Encoding.UTF8.GetBytes(Reply(body));
            context.Response.ContentType = "text/event-stream";
            await context.Response.OutputStream.WriteAsync(answer);
            context.Response.Close();
        }
    }

    /// <summary>What it answers to a request for a message, as the event stream.</summary>
    public string Reply(string body)
    {
        Requests.Add(body);
        return Answer(JsonNode.Parse(body)!);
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
        bool declined = Requests.Count <= Declines;
        string block = call is (string name, _)
            ? """{"type":"tool_use","id":"toolu_1","name":"NAME","input":{}}""".Replace("NAME", name, StringComparison.Ordinal)
            : """{"type":"text","text":""}""";
        string delta = call is (_, string input) ? """{"type":"input_json_delta","partial_json":INPUT}""".Replace("INPUT", JsonSerializer.Serialize(input), StringComparison.Ordinal) : "{\"type\":\"text_delta\",\"text\":" + JsonSerializer.Serialize(declined ? BeforeItDeclines : Says) + "}";
        string model = JsonSerializer.Serialize(body["model"]?.GetValue<string>() ?? "stand-in");
        string stop = declined
            ? """{"stop_reason":"refusal","stop_sequence":null,"stop_details":{"type":"refusal","category":"cyber","explanation":"Made up."}}"""
            : "{\"stop_reason\":\"" + (call is not null ? "tool_use" : "end_turn") + "\",\"stop_sequence\":null}";
        (string Event, string Data)[] events =
        [
            ("message_start", "{\"type\":\"message_start\",\"message\":{\"id\":\"msg_1\",\"type\":\"message\",\"role\":\"assistant\",\"model\":" + model + ",\"content\":[],\"stop_reason\":null,\"stop_sequence\":null,\"usage\":{\"input_tokens\":1,\"output_tokens\":1}}}"),
            ("content_block_start", "{\"type\":\"content_block_start\",\"index\":0,\"content_block\":" + block + "}"),
            ("content_block_delta", "{\"type\":\"content_block_delta\",\"index\":0,\"delta\":" + delta + "}"),
            ("content_block_stop", """{"type":"content_block_stop","index":0}"""),
            ("message_delta", "{\"type\":\"message_delta\",\"delta\":" + stop + ",\"usage\":{\"output_tokens\":1}}"),
            ("message_stop", """{"type":"message_stop"}"""),
        ];
        return string.Concat(events.Where(sent => !declined || BeforeItDeclines.Length > 0 || !sent.Event.StartsWith("content_block", StringComparison.Ordinal)).Select(sent => $"event: {sent.Event}\ndata: {sent.Data}\n\n"));
    }
}
