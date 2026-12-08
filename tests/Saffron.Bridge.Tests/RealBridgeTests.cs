using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Saffron.Bridge.Tests.Support;
using Saffron.Core.Bridge;
using Saffron.Core.Providers;
using Saffron.Platform.Linux.Bridge;
using Saffron.Platform.Linux.Files;
using Saffron.Platform.Linux.Processes;
using Shouldly;
using Xunit;

namespace Saffron.Bridge.Tests;

/// <summary>
/// Feature 0003, section 12: the real AOT bridge against the real hub, with the real peer, process and file readers.
/// Every bridge is started in its own session, so its watchdog can only ever reach its own group.
/// </summary>
// Needs the host: a Unix socket, which Saffron's command sandbox refuses. The sandboxed check in .saffron/commands.yml leaves it out
// (-trait- Category=Host); CI runs it.
[Trait("Category", "Host")]
public sealed class RealBridgeTests : IAsyncLifetime
{
    private const string Arguments = """{"tool_name":"Bash","input":{"command":"ls"},"tool_use_id":"toolu_1"}""";

    private static readonly string BridgePath = Path.Combine(AppContext.BaseDirectory, "bridge", "saffron-bridge");

    private readonly TempFolder _folder = new();
    private readonly CapturingLogger<BridgeHub> _log = new();
    private readonly RecordingHandler _handler = new();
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
            new SoPeerCredReader(), new ProcFsProcessInspector(), new StatxFileIdentityReader(), _log);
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
    public async Task A_real_bridge_claims_its_run_and_forwards_a_call()
    {
        using BridgeRun run = _hub.Open(new RunId("run-1"), _handler);
        run.ExpectParent(Environment.ProcessId);
        Process bridge = Start(BridgePath, ["serve", "--progress-seconds", "60"], run);

        await run.Claimed.WaitAsync(McpSession.Patience, TestContext.Current.CancellationToken);
        await SendAsync(bridge, McpSession.ApproveCall("1", Arguments));
        JsonObject reply = await ReceiveAsync(bridge);

        reply["result"]!["content"]![0]!["text"]!.GetValue<string>().ShouldBe("""{"behavior":"allow"}""");
        _handler.Calls.ShouldBe([Arguments]);
    }

    [Fact]
    public async Task The_bridge_sends_progress_while_a_call_waits()
    {
        using BridgeRun run = _hub.Open(new RunId("run-1"), _handler);
        run.ExpectParent(Environment.ProcessId);
        _handler.Gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Process bridge = Start(BridgePath, ["serve", "--progress-seconds", "1"], run);
        await run.Claimed.WaitAsync(McpSession.Patience, TestContext.Current.CancellationToken);

        await SendAsync(bridge, McpSession.ApproveCall("1", Arguments, progressToken: 3));
        JsonObject first = await ReceiveAsync(bridge);
        JsonObject second = await ReceiveAsync(bridge);
        _handler.Gate.SetResult();
        JsonObject answer = await ReceiveAsync(bridge);

        first["method"]!.GetValue<string>().ShouldBe("notifications/progress");
        second["params"]!["progress"]!.GetValue<int>().ShouldBe(2);
        answer["id"]!.GetValue<int>().ShouldBe(1);
    }

    [Fact]
    public async Task A_bridge_whose_hub_goes_away_kills_its_group()
    {
        BridgeRun run = _hub.Open(new RunId("run-1"), _handler);

        // The runtime's stand-in: a session leader whose child is the bridge, holding the bridge's input open (a
        // background job's own standard input would be /dev/null, hence fd 3).
        Process runtime = Start("/bin/sh", ["-c", "exec 3<&0; \"$0\" serve --progress-seconds 60 <&3 & wait", BridgePath], run);
        run.ExpectParent(runtime.Id);
        await run.Claimed.WaitAsync(McpSession.Patience, TestContext.Current.CancellationToken);

        await _hub.DisposeAsync();

        runtime.WaitForExit(McpSession.Patience).ShouldBeTrue();
        runtime.ExitCode.ShouldBe(128 + 9);
        run.Dispose();
    }

    [Fact]
    public async Task A_bridge_started_with_a_preloaded_library_the_user_owns_is_refused()
    {
        string preload = Path.Combine(_folder.Path, "libm.so.6");
        File.Copy(LibraryMappedBySelf("libm.so.6"), preload);
        using BridgeRun run = _hub.Open(new RunId("run-1"), _handler);
        run.ExpectParent(Environment.ProcessId);
        Process bridge = Start(BridgePath, ["serve"], run, ("LD_PRELOAD", preload));

        await SendAsync(bridge, McpSession.ApproveCall("1", Arguments));
        JsonObject reply = await ReceiveAsync(bridge);

        reply["error"]!["message"]!.GetValue<string>().ShouldBe("hub_refused");
        (await _log.WaitForAsync(1052)).ShouldContain("Code=peer_image");
        run.Claimed.IsCompletedSuccessfully.ShouldBeFalse();
        _handler.Calls.ShouldBeEmpty();
    }

    private Process Start(string file, string[] arguments, BridgeRun run, params (string Name, string Value)[] environment)
    {
        ProcessStartInfo start = new(file, arguments)
        {
            StartDetached = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        start.Environment["SAFFRON_BRIDGE_ENDPOINT"] = run.Endpoint;
        start.Environment["SAFFRON_BRIDGE_CAPABILITY"] = run.FormatCapability();
        foreach ((string name, string value) in environment)
        {
            start.Environment[name] = value;
        }

        Process process = Process.Start(start)!;
        _started.Add(process);
        return process;
    }

    private static async Task SendAsync(Process bridge, string line)
    {
        await bridge.StandardInput.WriteLineAsync(line);
        await bridge.StandardInput.FlushAsync();
    }

    private static async Task<JsonObject> ReceiveAsync(Process bridge)
    {
        using CancellationTokenSource timeout = new(McpSession.Patience);
        string? line = await bridge.StandardOutput.ReadLineAsync(timeout.Token);
        return JsonNode.Parse(line ?? throw new EndOfStreamException("The bridge closed its output."))!.AsObject();
    }

    private static string LibraryMappedBySelf(string name) =>
        File.ReadLines("/proc/self/maps").Select(line => line[(line.IndexOf('/', StringComparison.Ordinal) is var at and >= 0 ? at : line.Length)..])
            .First(path => path.EndsWith("/" + name, StringComparison.Ordinal));
}
