using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging.Abstractions;
using Saffron.Bridge.Tests.Support;
using Saffron.Core.Bridge;
using Saffron.Core.Diagnostics;
using Saffron.Core.Providers;
using Saffron.Core.Secrets;
using Saffron.Platform.Linux.Bridge;
using Saffron.Platform.Linux.Files;
using Saffron.Platform.Linux.Processes;
using Saffron.Providers.ClaudeCode;
using Saffron.Providers.ClaudeCode.Bridge;
using Shouldly;
using Xunit;

namespace Saffron.Bridge.Tests;

/// <summary>
/// Integration (feature 0003, X2b-I3): the real AOT bridge, the real hub on a real socket and the adapter's real
/// <see cref="PermissionTool"/>, driven by the CLI's own recorded MCP messages (<c>bash-mcp-exchange.jsonl</c>, V2b-1). Each
/// stream built these against fakes of the others; this is the one place all three meet without a CLI. Linux only.
/// </summary>
public sealed class RealBridgeWithPermissionToolTests : IAsyncLifetime
{
    private static readonly string BridgePath = Path.Combine(AppContext.BaseDirectory, "bridge", "saffron-bridge");

    private static readonly string Recording = Path.Combine(AppContext.BaseDirectory, "Fixtures", "bash-mcp-exchange.jsonl");

    private readonly TempFolder _folder = new();
    private readonly AnsweringHost _host = new();
    private readonly List<Process> _started = [];
    private BridgeHub _hub = null!;

    public ValueTask InitializeAsync()
    {
        if (!File.Exists(BridgePath))
        {
            Assert.Skip("The AOT bridge is published on Linux only.");
        }

        _hub = new BridgeHub(
            HubEndpoint.InFolder(_folder.Path, HubEndpointKind.DataFolder),
            new BridgeOptions(BridgePath, Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(BridgePath)))),
            new SoPeerCredReader(), new ProcFsProcessInspector(), new StatxFileIdentityReader(), NullLogger<BridgeHub>.Instance);
        _hub.Start().ShouldBeNull();
        return ValueTask.CompletedTask;
    }

    public async ValueTask DisposeAsync()
    {
        foreach (Process process in _started)
        {
            try
            {
                process.Kill(entireProcessTree: true);
            }
            catch (InvalidOperationException)
            {
                // Gone already.
            }

            process.Dispose();
        }

        if (_hub is not null)
        {
            await _hub.DisposeAsync();
        }

        _folder.Dispose();
    }

    [Fact]
    public async Task A_recorded_approve_call_reaches_core_as_a_command_request_and_its_allow_comes_back()
    {
        _host.Decision = new PermissionAllowed();

        JsonObject reply = await ReplayAsync();

        reply["result"]!["content"]![0]!["text"]!.GetValue<string>().ShouldBe("""{"behavior":"allow"}""");
        PermissionRequest asked = _host.Requests.ShouldHaveSingleItem();
        (asked.CallId, asked.Tool, asked.Effect, asked.Command).ShouldBe(("toolu_fixture", "Bash", ToolEffect.Runs, "echo created"));
    }

    [Fact]
    public async Task A_deny_with_the_users_note_reaches_the_runtime_as_the_deny_message()
    {
        _host.Decision = new PermissionDenied("The user denied this. Their note: not now");

        JsonObject reply = await ReplayAsync();

        JsonNode answer = JsonNode.Parse(reply["result"]!["content"]![0]!["text"]!.GetValue<string>())!;
        (answer["behavior"]!.GetValue<string>(), answer["message"]!.GetValue<string>()).ShouldBe(("deny", "The user denied this. Their note: not now"));
    }

    /// <summary>Sends the CLI's three recorded messages to a real bridge on a run the permission tool handles; returns the call's answer.</summary>
    private async Task<JsonObject> ReplayAsync()
    {
        TurnRequest request = new()
        {
            RunId = new RunId("run-1"),
            Session = new NewSession(Guid.NewGuid()),
            UserMessage = "Hello",
            ModelAlias = "sonnet",
            WorkingDirectory = _folder.Path,
            ProviderStateDirectory = _folder.Path,
            Credential = ClaudeCredentialScheme.Token,
            GrantedTools = SpawnContract.Tools,
        };
        PermissionTool tool = new(_host, request, new TurnClock(TimeProvider.System), NullLogger.Instance, TestContext.Current.CancellationToken);
        using BridgeRun run = _hub.Open(request.RunId, tool);
        run.ExpectParent(Environment.ProcessId);
        Process bridge = Start(run);
        await run.Claimed.WaitAsync(McpSession.Patience, TestContext.Current.CancellationToken);

        JsonObject? last = null;
        foreach (string line in File.ReadLines(Recording))
        {
            JsonObject recorded = JsonNode.Parse(line)!.AsObject();
            if (recorded["direction"]!.GetValue<string>() != "to_server")
            {
                continue;
            }

            await bridge.StandardInput.WriteLineAsync(recorded["message"]!.ToJsonString());
            await bridge.StandardInput.FlushAsync();
            last = await ReceiveAsync(bridge);
            last["id"]!.ToJsonString().ShouldBe(recorded["message"]!["id"]!.ToJsonString());
        }

        return last!;
    }

    private Process Start(BridgeRun run)
    {
        ProcessStartInfo start = new(BridgePath, ["serve", "--progress-seconds", "60"])
        {
            StartDetached = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        start.Environment["SAFFRON_BRIDGE_ENDPOINT"] = run.Endpoint;
        start.Environment["SAFFRON_BRIDGE_CAPABILITY"] = run.FormatCapability();
        Process process = Process.Start(start)!;
        _started.Add(process);
        return process;
    }

    private static async Task<JsonObject> ReceiveAsync(Process bridge)
    {
        using CancellationTokenSource timeout = new(McpSession.Patience);
        string? line = await bridge.StandardOutput.ReadLineAsync(timeout.Token);
        return JsonNode.Parse(line ?? throw new EndOfStreamException("The bridge closed its output."))!.AsObject();
    }

    /// <summary>Core's side of the turn, reduced to the answer: it records each request and gives the set decision.</summary>
    private sealed class AnsweringHost : ITurnHost
    {
        private readonly Lock _gate = new();
        private readonly List<PermissionRequest> _requests = [];

        public PermissionDecision Decision { get; set; } = new PermissionDenied("unset");

        public IReadOnlyList<PermissionRequest> Requests
        {
            get
            {
                lock (_gate)
                {
                    return [.. _requests];
                }
            }
        }

        public ValueTask<SecretReadResult> ReadCredentialAsync(CredentialKind kind, CancellationToken cancellationToken) =>
            throw new NotSupportedException("No credential is read in this test.");

        public ValueTask<PermissionDecision> RequestPermissionAsync(PermissionRequest request, CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                _requests.Add(request);
            }

            return ValueTask.FromResult(Decision);
        }

        public BridgeRun OpenBridge(RunId run, IBridgeHandler handler) => throw new NotSupportedException("The test opens its run on the hub itself.");

        public ValueTask NoteProcessAsync(ProcessMark mark, CancellationToken cancellationToken) => ValueTask.CompletedTask;

        public ValueTask ForgetProcessAsync(RunId run, CancellationToken cancellationToken) => ValueTask.CompletedTask;
    }
}
