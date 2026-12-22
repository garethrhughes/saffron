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
using Saffron.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Bridge.Tests;

/// <summary>
/// Integration (feature 0003, X2b-I3): the real AOT bridge, the real hub on a real socket and the adapter's real
/// <see cref="PermissionTool"/>, driven by the CLI's own recorded MCP messages (<c>bash-mcp-exchange.jsonl</c>, V2b-1). Each
/// stream built these against fakes of the others; this is the one place all three meet without a CLI. Linux only.
/// </summary>
[HostOnly(HostNeed.UnixSocket)]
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

    /// <summary>
    /// Feature 0006, section 3.6: the recorded ask is for the CLI's own Bash, which contract 9 never grants. It reaches
    /// Core as a tool that is not granted, with no command, so Core refuses it whatever the thread's rules say.
    /// </summary>
    [Fact]
    public async Task A_recorded_approve_call_for_the_clis_bash_reaches_core_as_a_tool_not_granted()
    {
        _host.Decision = new PermissionDenied("This tool is not available in this thread.");

        await ReplayAsync();

        PermissionRequest asked = _host.Requests.ShouldHaveSingleItem();
        (asked.CallId, asked.Tool, asked.Effect, asked.Verdict, asked.Command).ShouldBe(("toolu_fixture", SpawnContract.CliBash, ToolEffect.Other, ToolVerdict.NotGranted, (string?)null));
    }

    /// <summary>
    /// Feature 0006: a run call as CLI 2.1.334 sends it (C-3: its tool-use id and progress token in <c>_meta</c>) crosses the
    /// real bridge and hub to Core as a command; Core's output comes back as the tool's text, and a failure as <c>isError</c>.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_run_call_reaches_core_as_a_command_and_its_output_comes_back(bool failed)
    {
        _host.Reply = new CommandReply(failed ? "Exit code 2\nnope" : "created", IsError: failed, Allowed: true);

        JsonObject reply = await ReplayAsync(call =>
        {
            call["params"] = JsonNode.Parse("""{"name":"run","arguments":{"command":"echo created","description":"Say it","timeout":5000},"_meta":{"claudecode/toolUseId":"toolu_run","progressToken":7}}""");
            return call;
        });

        reply["result"]!["content"]![0]!["text"]!.GetValue<string>().ShouldBe(_host.Reply.Text);
        (reply["result"]!["isError"]?.GetValue<bool>() ?? false).ShouldBe(failed);
        _host.Requests.ShouldBeEmpty();
        (PermissionRequest asked, double? timeout) = _host.Commands.ShouldHaveSingleItem();
        (asked.CallId, asked.Tool, asked.Effect, asked.Verdict, asked.Command, asked.Reason, timeout)
            .ShouldBe(("toolu_run", "Bash", ToolEffect.Runs, ToolVerdict.Allowed, "echo created", "Say it", 5000d));
    }

    [Fact]
    public async Task A_deny_with_the_users_note_reaches_the_runtime_as_the_deny_message()
    {
        _host.Decision = new PermissionDenied("The user denied this. Their note: not now");

        JsonObject reply = await ReplayAsync();

        JsonNode answer = JsonNode.Parse(reply["result"]!["content"]![0]!["text"]!.GetValue<string>())!;
        (answer["behavior"]!.GetValue<string>(), answer["message"]!.GetValue<string>()).ShouldBe(("deny", "The user denied this. Their note: not now"));
    }

    /// <summary>
    /// Issue #59: JSON can hold half a surrogate pair (an emoji cut in two), which cannot be sent on to the app. A runtime that sends one
    /// (CLI 2.1.355 sends U+FFFD in its place) is told its arguments are invalid; Core is never asked and nothing runs.
    /// </summary>
    [Theory]
    [InlineData("""{"name":"approve","arguments":{"tool_name":"Read","input":{"file_path":"HALF"},"tool_use_id":"t1"}}""")]
    [InlineData("""{"name":"approve","arguments":{"tool_name":"Grep","input":{"pattern":"HALF"},"tool_use_id":"t1"}}""")]
    [InlineData("""{"name":"approve","arguments":{"tool_name":"Bash","input":{"command":"echo HALF"},"tool_use_id":"t1"}}""")]
    [InlineData("""{"name":"approve","arguments":{"tool_name":"Write","input":{"file_path":"notes.txt","content":"one HALF two"},"tool_use_id":"t1"}}""")]
    [InlineData("""{"name":"approve","arguments":{"tool_name":"Read","input":{"HALF":"x"},"tool_use_id":"t1"}}""")]
    [InlineData("""{"name":"run","arguments":{"command":"echo HALF"},"_meta":{"claudecode/toolUseId":"t1","progressToken":7}}""")]
    [InlineData("""{"name":"run","arguments":{"command":"ls","description":"HALF"},"_meta":{"claudecode/toolUseId":"t1"}}""")]
    [InlineData("""{"name":"run","arguments":{"command":"ls"},"_meta":{"claudecode/toolUseId":"HALF"}}""")]
    public async Task A_call_holding_half_a_surrogate_pair_is_answered_and_nothing_runs(string parameters)
    {
        _host.Decision = new PermissionAllowed();
        _host.Reply = new CommandReply("ran", IsError: false, Allowed: true);

        JsonObject reply = await ReplayAsync(call =>
        {
            call["params"] = JsonNode.Parse(parameters);
            return call;
        });

        (reply["error"]!["code"]!.GetValue<int>(), reply["error"]!["message"]!.GetValue<string>()).ShouldBe((McpServer.InvalidParams, "invalid_arguments"));
        _host.Requests.ShouldBeEmpty();
        _host.Commands.ShouldBeEmpty();
    }

    /// <summary>Issue #59, the other way: a command's output or a note cut inside an emoji still reaches the CLI, with the half drawn as U+FFFD.</summary>
    [Fact]
    public async Task An_answer_holding_half_a_surrogate_pair_still_reaches_the_runtime()
    {
        _host.Reply = new CommandReply("cut \ud83d here", IsError: false, Allowed: true);

        JsonObject reply = await ReplayAsync(call =>
        {
            call["params"] = JsonNode.Parse("""{"name":"run","arguments":{"command":"echo created"},"_meta":{"claudecode/toolUseId":"toolu_run"}}""");
            return call;
        });

        reply["result"]!["content"]![0]!["text"]!.GetValue<string>().ShouldBe("cut \uFFFD here");
    }

    /// <summary>Sends the CLI's three recorded messages to a real bridge on a run the permission tool handles; returns the call's answer.</summary>
    private async Task<JsonObject> ReplayAsync(Func<JsonObject, JsonObject>? rewriteCall = null)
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
            GrantedTools = SpawnContract.GrantedTools,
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

            JsonObject message = recorded["message"]!.AsObject();
            if (rewriteCall is not null && message["method"]?.GetValue<string>() == "tools/call")
            {
                message = rewriteCall(message);
            }

            await bridge.StandardInput.WriteLineAsync(message.ToJsonString().Replace("HALF", "\\ud83d", StringComparison.Ordinal));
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

        public CommandReply Reply { get; set; } = new("unset", IsError: true, Allowed: false);

        public List<(PermissionRequest Request, double? Timeout)> Commands { get; } = [];

        public ValueTask<CommandReply> RunCommandAsync(PermissionRequest request, double? timeout, CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                Commands.Add((request, timeout));
            }

            return ValueTask.FromResult(Reply);
        }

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
