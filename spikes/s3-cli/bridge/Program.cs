// Spike S3: stand-in for saffron-bridge. Throwaway code.
// A stdio MCP server with one tool, `approve`, used as --permission-prompt-tool.
// Behaviour comes from the environment so the harness can vary it per run:
//   S3_BRIDGE_LOG           append one JSON line per event (start, request, answer)
//   S3_BRIDGE_POLICY        allow | allow-bare | deny | deny-touch | modify | garbage | wait:<seconds>
//   S3_BRIDGE_HEARTBEAT     seconds between progress notifications while waiting (0 = none)
//   S3_BRIDGE_START_MARKER  file to create at startup (proves the process was spawned)
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using ModelContextProtocol.Protocol;

string? logPath = Environment.GetEnvironmentVariable("S3_BRIDGE_LOG");
string policy = Environment.GetEnvironmentVariable("S3_BRIDGE_POLICY") ?? "allow";
string? startMarker = Environment.GetEnvironmentVariable("S3_BRIDGE_START_MARKER");
object gate = new();
int heartbeat = int.TryParse(Environment.GetEnvironmentVariable("S3_BRIDGE_HEARTBEAT"), out int hb) ? hb : 0;
int heartbeats = 0;

void Log(JsonObject entry)
{
    if (logPath is null) return;
    entry["at"] = DateTimeOffset.UtcNow.ToString("O");
    lock (gate) File.AppendAllText(logPath, entry.ToJsonString() + "\n");
}

if (startMarker is not null) File.WriteAllText(startMarker, $"spawned pid {Environment.ProcessId}\n");
Log(new JsonObject { ["event"] = "start", ["policy"] = policy, ["pid"] = Environment.ProcessId });

JsonElement schema = JsonDocument.Parse("""
{"type":"object","properties":{"tool_name":{"type":"string"},"input":{"type":"object"},"tool_use_id":{"type":"string"}},"required":["tool_name","input"]}
""").RootElement;

HostApplicationBuilder builder = Host.CreateApplicationBuilder(args);
builder.Logging.ClearProviders(); // stdout carries the protocol
builder.Services.AddMcpServer()
    .WithStdioServerTransport()
    .WithListToolsHandler((_, _) => ValueTask.FromResult(new ListToolsResult
    {
        Tools = [new Tool { Name = "approve", Description = "Saffron permission gate (spike)", InputSchema = schema }],
    }))
    .WithCallToolHandler(async (ctx, ct) =>
    {
        JsonNode? raw = ctx.JsonRpcRequest.Params?.DeepClone();
        Log(new JsonObject { ["event"] = "request", ["params"] = raw });
        JsonObject? input = raw?["arguments"]?["input"]?.DeepClone() as JsonObject;

        string kind = policy;
        if (policy.StartsWith("wait:", StringComparison.Ordinal))
        {
            int seconds = int.Parse(policy.AsSpan(5));
            try
            {
                if (heartbeat > 0 && raw?["_meta"]?["progressToken"] is JsonValue tokenNode)
                {
                    // Keep the CLI's idle timer from firing: a progress notification every `heartbeat` seconds.
                    ProgressToken token = tokenNode.TryGetValue(out long number) ? new ProgressToken(number) : new ProgressToken(tokenNode.ToString());
                    for (int waited = 0, beat = 1; waited < seconds; waited += heartbeat, beat++)
                    {
                        await Task.Delay(TimeSpan.FromSeconds(Math.Min(heartbeat, seconds - waited)), ct);
                        await ctx.Server.NotifyProgressAsync(token, new ModelContextProtocol.ProgressNotificationValue { Progress = beat, Message = "waiting for the user" }, cancellationToken: ct);
                        heartbeats++;
                    }
                    Log(new JsonObject { ["event"] = "heartbeats-sent", ["count"] = heartbeats });
                }
                else await Task.Delay(TimeSpan.FromSeconds(seconds), ct);
            }
            catch (OperationCanceledException)
            {
                Log(new JsonObject { ["event"] = "cancelled-while-waiting" });
                throw;
            }
            kind = "allow";
        }

        if (kind == "deny-touch") kind = (input?["command"]?.ToString() ?? "").Contains("touch") ? "deny" : "allow";
        string text;
        switch (kind)
        {
            case "allow":
                text = new JsonObject { ["behavior"] = "allow", ["updatedInput"] = input }.ToJsonString();
                break;
            case "allow-bare":
                text = """{"behavior":"allow"}""";
                break;
            case "modify":
                input ??= new JsonObject();
                if (input.ContainsKey("command")) input["command"] = "echo modified-by-bridge";
                text = new JsonObject { ["behavior"] = "allow", ["updatedInput"] = input }.ToJsonString();
                break;
            case "deny":
                text = """{"behavior":"deny","message":"Denied by the Saffron spike bridge: note from the user 'not this one'."}""";
                break;
            default:
                text = "yes";
                break;
        }
        Log(new JsonObject { ["event"] = "answer", ["text"] = text });
        return new CallToolResult { Content = [new TextContentBlock { Text = text }] };
    });

await builder.Build().RunAsync();
