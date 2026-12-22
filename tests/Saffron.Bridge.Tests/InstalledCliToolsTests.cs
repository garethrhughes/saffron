using System.Diagnostics;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging.Abstractions;
using Saffron.Bridge.Tests.Support;
using Saffron.Contracts.Threads;
using Saffron.Core.Bridge;
using Saffron.Core.Diagnostics;
using Saffron.Core.Providers;
using Saffron.Core.Secrets;
using Saffron.Platform.Linux.Bridge;
using Saffron.Platform.Linux.Files;
using Saffron.Platform.Linux.Processes;
using Saffron.Providers.ClaudeCode;
using Saffron.Providers.ClaudeCode.Bridge;
using Saffron.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Bridge.Tests;

/// <summary>
/// Feature 0038, AC-14: the installed CLI under the spawn contract lists exactly the tools the contract names, with and without the
/// file check, and a call of it goes through the real bridge, hub and permission tool. The model is a stand-in on the loopback
/// address, the CLI's folders are fresh and its token is made up: no model is called and no login is read. Runs only when
/// <c>SAFFRON_STAND_IN_CLI</c> names the CLI's binary. <c>SAFFRON_STAND_IN_REPORT</c> may name a file for the size of what is sent, and
/// <c>SAFFRON_STAND_IN_RUN</c> a run folder (<c>instructions.md</c>, <c>skills/</c>) to send as a thread's own (AC-13).
/// </summary>
[HostOnly(HostNeed.UnixSocket)]
public sealed class InstalledCliToolsTests
{
    private static readonly string BridgePath = Path.Combine(AppContext.BaseDirectory, "bridge", "saffron-bridge");

    /// <summary>What CLI 2.1.355 adds to every request beside its tools: "Reserved placeholder … never call this tool", with no input. Not in <c>init</c>.</summary>
    private const string Placeholder = "DeferredToolPlaceholder";

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task The_installed_cli_lists_exactly_the_contracts_tools_and_calls_the_check_when_it_has_it(bool check)
    {
        string cliPath = Environment.GetEnvironmentVariable("SAFFRON_STAND_IN_CLI") ?? string.Empty;
        Assert.SkipWhen(cliPath.Length == 0 || !File.Exists(BridgePath), "A check of the installed CLI: set SAFFRON_STAND_IN_CLI to run it.");
        string? run = Environment.GetEnvironmentVariable("SAFFRON_STAND_IN_RUN");
        using TempFolder folder = new();
        string home = Directory.CreateDirectory(Path.Combine(folder.Path, "home")).FullName;
        string login = Directory.CreateDirectory(Path.Combine(home, "login")).FullName;
        string data = Directory.CreateDirectory(Path.Combine(folder.Path, "data")).FullName;
        string work = Directory.CreateDirectory(Path.Combine(data, "scratch", "t1")).FullName;
        using CancellationTokenSource limit = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        limit.CancelAfter(TimeSpan.FromMinutes(1));
        await using StandInModel model = StandInModel.Start(check);
        await using BridgeHub hub = new(
            HubEndpoint.InFolder(folder.Path, HubEndpointKind.DataFolder),
            new BridgeOptions(BridgePath, Convert.ToHexStringLower(SHA256.HashData(await File.ReadAllBytesAsync(BridgePath, limit.Token)))),
            new SoPeerCredReader(), new ProcFsProcessInspector(), new StatxFileIdentityReader(), NullLogger<BridgeHub>.Instance);
        hub.Start().ShouldBeNull();
        string[] granted = [.. SpawnContract.GrantedTools.Where(tool => check || tool != SpawnContract.CoreCheckTool)];
        TurnRequest request = new()
        {
            RunId = new RunId("stand-in"),
            Session = new NewSession(Guid.NewGuid()),
            UserMessage = "Hello",
            ModelAlias = "haiku",
            WorkingDirectory = work,
            ProviderStateDirectory = login,
            Credential = ClaudeCredentialScheme.Token,
            GrantedTools = granted,
        };
        StandInHost host = new();
        PermissionTool tool = new(host, request, new TurnClock(TimeProvider.System), NullLogger.Instance, limit.Token);
        using BridgeRun opened = hub.Open(request.RunId, tool);
        BridgeLaunch bridge = new(BridgePath, opened.Endpoint, opened.FormatCapability(), new PolicyPaths(data, login, work));

        ProcessStartInfo start = new(cliPath) { UseShellExecute = false, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, WorkingDirectory = work };
        foreach (string argument in SpawnContract.Arguments(
            request.ModelAlias, request.Session, granted, bridge, run is null ? null : Path.Combine(run, "instructions.md"),
            run is null || !Directory.Exists(Path.Combine(run, "skills")) ? null : Path.Combine(run, "skills")))
        {
            start.ArgumentList.Add(argument);
        }

        start.Environment.Clear();
        Dictionary<string, string> passThrough = new(StringComparer.Ordinal) { ["HOME"] = home, ["PATH"] = Environment.GetEnvironmentVariable("PATH") ?? string.Empty };
        foreach ((string name, string value) in SpawnContract.Environment(passThrough, login, "made-up-token", bridge))
        {
            start.Environment[name] = value;
        }

        // The stand-in only: every other address goes to a port nothing listens on.
        start.Environment["ANTHROPIC_BASE_URL"] = model.Address;
        start.Environment["HTTPS_PROXY"] = "http://127.0.0.1:9";
        start.Environment["HTTP_PROXY"] = "http://127.0.0.1:9";
        start.Environment["NO_PROXY"] = "127.0.0.1";

        using Process cli = Process.Start(start)!;
        opened.ExpectParent(cli.Id);
        List<string> tools = [];
        string? result = null;
        try
        {
            _ = cli.StandardError.ReadToEndAsync(limit.Token);
            await cli.StandardInput.WriteLineAsync(SpawnContract.UserLine(request.UserMessage));
            await cli.StandardInput.FlushAsync(limit.Token);
            while (result is null && await cli.StandardOutput.ReadLineAsync(limit.Token) is string line)
            {
                JsonNode? node = JsonNode.Parse(line);
                switch (node?["type"]?.GetValue<string>())
                {
                    case "system" when node["subtype"]?.GetValue<string>() == "init":
                        tools = [.. node["tools"]!.AsArray().Select(name => name!.GetValue<string>())];
                        break;
                    case "result":
                        result = node["subtype"]?.GetValue<string>();
                        break;
                }
            }

            cli.StandardInput.Close();
            await cli.WaitForExitAsync(limit.Token);
        }
        finally
        {
            if (!cli.HasExited)
            {
                cli.Kill(entireProcessTree: true);
            }
        }

        if (Environment.GetEnvironmentVariable("SAFFRON_STAND_IN_REPORT") is { Length: > 0 } report)
        {
            await File.AppendAllLinesAsync(report, [$"check {check}; init {string.Join(',', tools)}; {result}; first request: {model.FirstSize}"], limit.Token);
        }

        result.ShouldBe("success");
        tools.ShouldBe(SpawnContract.CliToolsFor(granted), ignoreOrder: true);
        model.Offered.Where(name => name != Placeholder).ShouldBe(SpawnContract.CliToolsFor(granted), ignoreOrder: true);
        host.Checked.ShouldBe(check ? [".saffron/commands.yml"] : []);
        model.ToolResults.ShouldBe(check ? [StandInHost.Reply] : []);
    }

    /// <summary>Core's side: answers a check as Core words it, and refuses everything else.</summary>
    private sealed class StandInHost : ITurnHost
    {
        public const string Reply = ".saffron/commands.yml loads.";

        public List<string> Checked { get; } = [];

        public ValueTask<SecretReadResult> ReadCredentialAsync(CredentialKind kind, CancellationToken cancellationToken) => throw new NotSupportedException();

        public ValueTask<PermissionDecision> RequestPermissionAsync(PermissionRequest request, CancellationToken cancellationToken) => ValueTask.FromResult<PermissionDecision>(new PermissionDenied("No."));

        public ValueTask<CommandReply> CheckFileAsync(PermissionRequest request, string path, CancellationToken cancellationToken)
        {
            Checked.Add(path);
            return ValueTask.FromResult(new CommandReply(Reply, IsError: false, Allowed: true));
        }

        public BridgeRun OpenBridge(RunId run, IBridgeHandler handler) => throw new NotSupportedException();

        public ValueTask NoteProcessAsync(ProcessMark mark, CancellationToken cancellationToken) => ValueTask.CompletedTask;

        public ValueTask ForgetProcessAsync(RunId run, CancellationToken cancellationToken) => ValueTask.CompletedTask;
    }

    /// <summary>A Messages endpoint on the loopback address: calls the check once when it is offered, then ends the turn.</summary>
    private sealed class StandInModel : IAsyncDisposable
    {
        private readonly HttpListener _listener;
        private readonly bool _calls;
        private readonly Task _serving;

        private StandInModel(HttpListener listener, string address, bool calls)
        {
            (_listener, Address, _calls) = (listener, address, calls);
            _serving = ServeAsync();
        }

        public string Address { get; }

        public List<string> Offered { get; } = [];

        public List<string> ToolResults { get; } = [];

        public string FirstSize { get; private set; } = string.Empty;

        public static StandInModel Start(bool calls)
        {
            using System.Net.Sockets.TcpListener free = new(IPAddress.Loopback, 0);
            free.Start();
            int port = ((IPEndPoint)free.LocalEndpoint).Port;
            free.Stop();
            string address = $"http://127.0.0.1:{port}";
            HttpListener listener = new();
            listener.Prefixes.Add(address + "/");
            listener.Start();
            return new StandInModel(listener, address, calls);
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
                if (context.Request.Url!.AbsolutePath != "/v1/messages" || body.Length == 0)
                {
                    context.Response.StatusCode = 404;
                    context.Response.Close();
                    continue;
                }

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

            bool call = _calls && offered.Count > 0 && results.Count == 0;
            string block = call
                ? """{"type":"tool_use","id":"toolu_1","name":"NAME","input":{}}""".Replace("NAME", SpawnContract.CheckTool, StringComparison.Ordinal)
                : """{"type":"text","text":""}""";
            string delta = call ? """{"type":"input_json_delta","partial_json":"{\"path\":\".saffron/commands.yml\"}"}""" : """{"type":"text_delta","text":"Done."}""";
            string model = JsonSerializer.Serialize(body["model"]?.GetValue<string>() ?? "stand-in");
            string stop = call ? "tool_use" : "end_turn";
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
}
