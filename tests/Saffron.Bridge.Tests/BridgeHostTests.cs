using System.IO.Pipelines;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Saffron.Bridge.Protocol;
using Saffron.Bridge.Protocol.Mcp;
using Saffron.Bridge.Tests.Support;
using Saffron.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Bridge.Tests;

/// <summary>
/// Feature 0003, section 2.4 from the bridge's side: the hello, forwarding calls to the hub, failing closed when the
/// hub is gone, and the watchdog that kills the bridge's group when the app has died while the runtime still runs.
/// </summary>
[HostOnly(HostNeed.UnixSocket)]
public sealed class BridgeHostTests
{
    private const string Capability = "Y2FwYWJpbGl0eS1mb3ItdGhlLXRlc3Qtb25seS0xMjM0NTY";
    private const string Arguments = """{"tool_name":"Bash","input":{"command":"ls"},"tool_use_id":"toolu_1"}""";

    [Fact]
    public async Task The_bridge_says_hello_with_the_capability_and_forwards_a_call_after_the_welcome()
    {
        await using FakeHubSocket hub = new();
        await using HostSession bridge = new(hub.Endpoint, Capability, new RecordingWatchdog(ownsSessionGroup: true));

        await hub.AcceptAsync();
        HelloFrame hello = (await hub.ReadAsync()).ShouldBeOfType<HelloFrame>();
        await hub.WriteAsync(new WelcomeFrame(FrameCodec.Version));
        await hub.WriteAsync(new ToolsFrame([]));
        await bridge.SendAsync(McpSession.ApproveCall("1", Arguments));
        CallFrame call = (await hub.ReadAsync()).ShouldBeOfType<CallFrame>();
        await hub.WriteAsync(new AnswerFrame(call.Id, """{"behavior":"allow"}""", null));
        JsonObject reply = await bridge.ReceiveAsync();

        hello.V.ShouldBe(FrameCodec.Version);
        hello.Capability.ShouldBe(Capability);
        call.Arguments.GetRawText().ShouldBe(Arguments);
        reply["result"]!["content"]![0]!["text"]!.GetValue<string>().ShouldBe("""{"behavior":"allow"}""");
    }

    /// <summary>Feature 0054, AC-3.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task The_run_tools_text_speaks_of_changing_files_only_when_the_hub_says_the_agent_may(bool changes)
    {
        await using FakeHubSocket hub = new();
        await using HostSession bridge = new(hub.Endpoint, Capability, new RecordingWatchdog(ownsSessionGroup: true));
        await hub.AcceptAsync();
        await hub.ReadAsync();
        await hub.WriteAsync(new WelcomeFrame(FrameCodec.Version));
        await hub.WriteAsync(new ToolsFrame([]) { ChangesFiles = changes });

        await bridge.SendAsync("""{"jsonrpc":"2.0","id":1,"method":"tools/list"}""");

        (await bridge.ReceiveAsync())["result"]!["tools"]![1]!["description"]!.GetValue<string>().Contains("with your file tools", StringComparison.Ordinal).ShouldBe(changes);
    }

    [Fact]
    public async Task A_hub_error_answer_becomes_the_calls_error()
    {
        await using FakeHubSocket hub = new();
        await using HostSession bridge = new(hub.Endpoint, Capability, new RecordingWatchdog(ownsSessionGroup: true));
        await WelcomeAsync(hub);

        await bridge.SendAsync(McpSession.ApproveCall("1", Arguments));
        CallFrame call = (await hub.ReadAsync()).ShouldBeOfType<CallFrame>();
        await hub.WriteAsync(new AnswerFrame(call.Id, null, "hub_revoked"));

        (await bridge.ReceiveAsync())["error"]!["message"]!.GetValue<string>().ShouldBe("hub_revoked");
    }

    [Fact]
    public async Task A_cancelled_call_is_sent_to_the_hub_as_cancel()
    {
        await using FakeHubSocket hub = new();
        await using HostSession bridge = new(hub.Endpoint, Capability, new RecordingWatchdog(ownsSessionGroup: true));
        await WelcomeAsync(hub);

        await bridge.SendAsync(McpSession.ApproveCall("5", Arguments));
        CallFrame call = (await hub.ReadAsync()).ShouldBeOfType<CallFrame>();
        await bridge.SendAsync(McpSession.Notification("notifications/cancelled", """{"requestId":5}"""));

        (await hub.ReadAsync()).ShouldBeOfType<CancelFrame>().Id.ShouldBe(call.Id);
    }

    [Fact]
    public async Task A_hub_that_closes_before_the_welcome_refuses_every_call_and_the_watchdog_stays_still()
    {
        await using FakeHubSocket hub = new();
        RecordingWatchdog watchdog = new(ownsSessionGroup: true);
        await using HostSession bridge = new(hub.Endpoint, Capability, watchdog);

        await hub.AcceptAsync();
        await hub.ReadAsync();
        await hub.CloseConnectionAsync();
        await bridge.SendAsync(McpSession.ApproveCall("1", Arguments));

        (await bridge.ReceiveAsync())["error"]!["message"]!.GetValue<string>().ShouldBe("hub_refused");
        watchdog.HasFired.ShouldBeFalse();
    }

    /// <summary>Feature 0039, AC-3: the hub's list, larger than a hello may be, is whole before the runtime is answered.</summary>
    [Fact]
    public async Task The_runs_connection_tools_are_listed_from_the_first_answer()
    {
        await using FakeHubSocket hub = new();
        await using HostSession bridge = new(hub.Endpoint, Capability, new RecordingWatchdog(ownsSessionGroup: true));
        await bridge.SendAsync(McpSession.Request("0", "tools/list"));

        await WelcomeAsync(hub, new ToolDefinition("notes__find", new string('d', FrameCodec.MaxHelloBytes), JsonElement.Parse("""{"type":"object"}""")));

        (await bridge.ReceiveAsync())["result"]!["tools"]!.AsArray().Select(tool => tool!["name"]!.GetValue<string>()).ShouldBe(["approve", "run", "check_saffron_file", "notes__find"]);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_hub_that_sends_anything_but_the_tools_after_the_welcome_is_refused(bool noList)
    {
        await using FakeHubSocket hub = new();
        await using HostSession bridge = new(hub.Endpoint, Capability, new RecordingWatchdog(ownsSessionGroup: true));
        await hub.AcceptAsync();
        await hub.ReadAsync();
        await hub.WriteAsync(new WelcomeFrame(FrameCodec.Version));
        await hub.WriteAsync(noList ? new ToolsFrame(null!) : new WelcomeFrame(FrameCodec.Version));
        await bridge.SendAsync(McpSession.ApproveCall("1", Arguments));

        (await bridge.ReceiveAsync())["error"]!["message"]!.GetValue<string>().ShouldBe("hub_refused");
    }

    /// <summary>A hub of an earlier build, which would send no tools: the bridge does not guess.</summary>
    [Fact]
    public async Task A_hub_of_another_version_is_refused()
    {
        await using FakeHubSocket hub = new();
        await using HostSession bridge = new(hub.Endpoint, Capability, new RecordingWatchdog(ownsSessionGroup: true));
        await hub.AcceptAsync();
        await hub.ReadAsync();
        await hub.WriteAsync(new WelcomeFrame(FrameCodec.Version - 1));
        await bridge.SendAsync(McpSession.ApproveCall("1", Arguments));

        (await bridge.ReceiveAsync())["error"]!["message"]!.GetValue<string>().ShouldBe("hub_refused");
    }

    [Fact]
    public async Task An_unreachable_hub_fails_every_call_and_fires_the_watchdog()
    {
        using TempFolder folder = new();
        RecordingWatchdog watchdog = new(ownsSessionGroup: true);
        await using HostSession bridge = new(Path.Combine(folder.Path, "nobody.sock"), Capability, watchdog);

        await bridge.SendAsync(McpSession.ApproveCall("1", Arguments));

        (await bridge.ReceiveAsync())["error"]!["message"]!.GetValue<string>().ShouldBe("hub_unreachable");
        await watchdog.Fired.WaitAsync(McpSession.Patience, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task No_endpoint_in_the_environment_is_an_unreachable_hub()
    {
        RecordingWatchdog watchdog = new(ownsSessionGroup: true);
        await using HostSession bridge = new(null, null, watchdog);

        await bridge.SendAsync(McpSession.ApproveCall("1", Arguments));

        (await bridge.ReceiveAsync())["error"]!["message"]!.GetValue<string>().ShouldBe("hub_unreachable");
    }

    [Fact]
    public async Task A_hub_lost_while_a_call_waits_answers_it_with_an_error_and_fires_the_watchdog()
    {
        await using FakeHubSocket hub = new();
        RecordingWatchdog watchdog = new(ownsSessionGroup: true);
        await using HostSession bridge = new(hub.Endpoint, Capability, watchdog);
        await WelcomeAsync(hub);

        await bridge.SendAsync(McpSession.ApproveCall("1", Arguments));
        await hub.ReadAsync();
        await hub.CloseConnectionAsync();

        (await bridge.ReceiveAsync())["error"]!["message"]!.GetValue<string>().ShouldBe("hub_lost");
        await watchdog.Fired.WaitAsync(McpSession.Patience, TestContext.Current.CancellationToken);
        bridge.Error.ToString().ShouldContain("hub_lost");
    }

    [Fact]
    public async Task A_watchdog_that_throws_when_it_fires_does_not_fault_the_bridges_exit()
    {
        await using FakeHubSocket hub = new();
        RecordingWatchdog watchdog = new(ownsSessionGroup: true, killFails: new InvalidOperationException("kill failed"));
        HostSession bridge = new(hub.Endpoint, Capability, watchdog);
        await WelcomeAsync(hub);

        await hub.CloseConnectionAsync();
        await watchdog.Fired.WaitAsync(McpSession.Patience, TestContext.Current.CancellationToken);

        (await bridge.CloseInputAsync()).ShouldBe(0);
        // Said on standard error as a code, never the exception's message.
        string[] said = bridge.Error.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries);
        said.ShouldBe(["hub_lost", "watchdog_failed"]);
        await bridge.DisposeAsync();
    }

    [Fact]
    public async Task A_standard_error_that_is_gone_does_not_fault_the_bridges_exit_and_the_watchdog_still_fires()
    {
        await using FakeHubSocket hub = new();
        RecordingWatchdog watchdog = new(ownsSessionGroup: true);
        StringWriter closed = new();
        closed.Dispose();
        HostSession bridge = new(hub.Endpoint, Capability, watchdog, closed);
        await WelcomeAsync(hub);

        await hub.CloseConnectionAsync();
        await watchdog.Fired.WaitAsync(McpSession.Patience, TestContext.Current.CancellationToken);

        (await bridge.CloseInputAsync()).ShouldBe(0);
        await bridge.DisposeAsync();
    }

    [Fact]
    public async Task The_watchdog_stays_still_when_the_bridge_is_not_in_its_sessions_group()
    {
        await using FakeHubSocket hub = new();
        RecordingWatchdog watchdog = new(ownsSessionGroup: false);
        await using HostSession bridge = new(hub.Endpoint, Capability, watchdog);
        await WelcomeAsync(hub);

        await hub.CloseConnectionAsync();
        await bridge.SendAsync(McpSession.ApproveCall("1", Arguments));
        await bridge.ReceiveAsync();

        // The watch found the input open and asked about the group; the bridge's end waits for the watch's decision.
        await watchdog.Asked.WaitAsync(McpSession.Patience, TestContext.Current.CancellationToken);
        await bridge.CloseInputAsync();

        watchdog.HasFired.ShouldBeFalse();
    }

    [Fact]
    public async Task The_watchdog_stays_still_when_the_runtime_closed_the_bridges_input_first()
    {
        await using FakeHubSocket hub = new();
        RecordingWatchdog watchdog = new(ownsSessionGroup: true);
        HostSession bridge = new(hub.Endpoint, Capability, watchdog);
        await WelcomeAsync(hub);

        // The bridge ends only once its watch has decided (issue #19): closing its client ended the hub's connection.
        int exitCode = await bridge.CloseInputAsync();
        await hub.CloseConnectionAsync();

        exitCode.ShouldBe(0);
        watchdog.HasFired.ShouldBeFalse();
        bridge.Error.ToString().ShouldNotContain("hub_lost");
        await bridge.DisposeAsync();
    }

    [Fact]
    public async Task The_capability_never_reaches_standard_error_or_output()
    {
        await using FakeHubSocket hub = new();
        await using HostSession bridge = new(hub.Endpoint, Capability, new RecordingWatchdog(ownsSessionGroup: true));
        await hub.AcceptAsync();
        await hub.ReadAsync();
        await hub.CloseConnectionAsync();

        await bridge.SendAsync(McpSession.ApproveCall("1", Arguments));
        JsonObject reply = await bridge.ReceiveAsync();

        bridge.Error.ToString().ShouldNotContain(Capability);
        reply.ToJsonString().ShouldNotContain(Capability);
    }

    [Theory]
    [InlineData("serve --progress-seconds 60", 60)]
    [InlineData("serve --progress-seconds 1", 1)]
    [InlineData("serve", 60)]
    public void The_arguments_name_the_progress_interval(string args, int seconds)
    {
        BridgeArguments.TryParse(Split(args), out TimeSpan interval).ShouldBeTrue();
        interval.ShouldBe(TimeSpan.FromSeconds(seconds));
    }

    [Theory]
    [InlineData("serve --progress-seconds 0")]
    [InlineData("serve --progress-seconds -5")]
    [InlineData("serve --progress-seconds x")]
    [InlineData("serve --progress-seconds")]
    [InlineData("serve --other")]
    [InlineData("")]
    public void Other_arguments_are_refused(string args)
    {
        BridgeArguments.TryParse(Split(args), out _).ShouldBeFalse();
    }

    private static string[] Split(string args) => args.Split(' ', StringSplitOptions.RemoveEmptyEntries);

    private static async Task WelcomeAsync(FakeHubSocket hub, params ToolDefinition[] tools)
    {
        await hub.AcceptAsync();
        await hub.ReadAsync();
        await hub.WriteAsync(new WelcomeFrame(FrameCodec.Version));
        await hub.WriteAsync(new ToolsFrame(tools));
    }

    /// <summary>The whole bridge in process: the host on two pipes, as the runtime would see it.</summary>
    private sealed class HostSession : IAsyncDisposable
    {
        private readonly Pipe _input = new();
        private readonly Pipe _output = new();
        private readonly StreamReader _reader;
        private readonly Stream _inputWriter;

        public HostSession(string? endpoint, string? capability, IGroupWatchdog watchdog, StringWriter? error = null)
        {
            Error = error ?? new StringWriter();
            _inputWriter = _input.Writer.AsStream();
            _reader = new StreamReader(_output.Reader.AsStream(), Encoding.UTF8);
            Running = BridgeHost.RunAsync(
                new BridgeSettings(endpoint, capability, TimeSpan.FromMinutes(1)),
                _input.Reader.AsStream(), _output.Writer.AsStream(), Error, watchdog, CancellationToken.None);
        }

        public StringWriter Error { get; }

        public Task<int> Running { get; }

        public async Task SendAsync(string line)
        {
            await _inputWriter.WriteAsync(Encoding.UTF8.GetBytes(line + "\n"));
            await _inputWriter.FlushAsync();
        }

        public async Task<JsonObject> ReceiveAsync()
        {
            using CancellationTokenSource timeout = new(McpSession.Patience);
            string? line = await _reader.ReadLineAsync(timeout.Token);
            return JsonNode.Parse(line ?? throw new EndOfStreamException())!.AsObject();
        }

        public async Task<int> CloseInputAsync()
        {
            await _input.Writer.CompleteAsync();
            return await Running.WaitAsync(McpSession.Patience);
        }

        public async ValueTask DisposeAsync()
        {
            await _input.Writer.CompleteAsync();
            try
            {
                await Running.WaitAsync(McpSession.Patience);
            }
            finally
            {
                _reader.Dispose();
            }
        }
    }
}
