using System.Text.Json;
using System.Text.Json.Nodes;
using Saffron.Bridge.Protocol.Mcp;
using Saffron.Bridge.Tests.Support;
using Shouldly;
using Xunit;

namespace Saffron.Bridge.Tests;

/// <summary>Feature 0003, section 2.3: the MCP subset the bridge speaks on standard input and output, and departure Y-2.</summary>
public sealed class McpServerTests
{
    private const string BashArguments = """{"tool_name":"Bash","input":{"command":"echo created","description":"Print"},"tool_use_id":"toolu_1"}""";

    private readonly ScriptedHub _hub = new();

    [Fact]
    public async Task Server_discover_is_answered_with_the_y2_shape_and_the_request_id()
    {
        await using McpSession session = new(_hub);

        await session.SendAsync(McpSession.Request("\"server-discover-probe-1\"", "server/discover"));
        JsonObject reply = await session.ReceiveAsync();

        reply["id"]!.GetValue<string>().ShouldBe("server-discover-probe-1");
        reply["jsonrpc"]!.GetValue<string>().ShouldBe("2.0");
        reply["result"]!["supportedVersions"]!.ToJsonString().ShouldBe("""["2026-07-28"]""");
        reply["result"]!["_meta"]!["io.modelcontextprotocol/serverInfo"]!["name"]!.GetValue<string>().ShouldBe("saffron-bridge");
    }

    [Fact]
    public async Task Initialize_answers_with_the_clients_version_when_it_is_supported()
    {
        await using McpSession session = new(_hub);

        await session.SendAsync(McpSession.Request("0", "initialize", """{"protocolVersion":"2025-06-18","capabilities":{},"clientInfo":{"name":"c","version":"1"}}"""));
        JsonObject reply = await session.ReceiveAsync();

        reply["result"]!["protocolVersion"]!.GetValue<string>().ShouldBe("2025-06-18");
        reply["result"]!["serverInfo"]!["name"]!.GetValue<string>().ShouldBe("saffron-bridge");
    }

    [Fact]
    public async Task Initialize_answers_with_the_newest_version_when_the_clients_is_unknown()
    {
        await using McpSession session = new(_hub);

        await session.SendAsync(McpSession.Request("0", "initialize", """{"protocolVersion":"1999-01-01"}"""));
        JsonObject reply = await session.ReceiveAsync();

        reply["result"]!["protocolVersion"]!.GetValue<string>().ShouldBe(McpResults.ProtocolVersion);
    }

    [Fact]
    public async Task Tools_list_offers_approve_run_and_check_saffron_file()
    {
        await using McpSession session = new(_hub);

        await session.SendAsync(McpSession.Request("0", "tools/list"));
        JsonObject reply = await session.ReceiveAsync();

        reply["result"]!["tools"]!.AsArray().Select(tool => tool!["name"]!.GetValue<string>()).ShouldBe(["approve", "run", "check_saffron_file"]);
    }

    /// <summary>Feature 0039, AC-3: the run's connection tools are listed and called by name; a name that is neither theirs nor the bridge's is not sent on.</summary>
    [Fact]
    public async Task A_connections_tool_is_listed_and_its_call_forwarded_and_no_other_name_is()
    {
        ScriptedHub hub = new() { Tools = [new ToolDefinition("notes__find", "Finds", JsonElement.Parse("""{"type":"object"}"""))] };
        await using McpSession session = new(hub);

        await session.SendAsync(McpSession.Request("0", "tools/list"));
        (await session.ReceiveAsync())["result"]!["tools"]!.AsArray().Select(tool => tool!["name"]!.GetValue<string>()).ShouldBe(["approve", "run", "check_saffron_file", "notes__find"]);

        await session.SendAsync(McpSession.Request("1", "tools/call", """{"name":"notes__Find","arguments":{}}"""));
        (await session.ReceiveAsync())["error"]!["message"]!.GetValue<string>().ShouldBe("unknown_tool");

        await session.SendAsync(McpSession.Request("2", "tools/call", """{"name":"notes__find","arguments":{"q":"x"}}"""));
        ScriptedHub.PendingCall call = await hub.NextCallAsync();
        call.Answer.SetResult(new HubAnswer("found", null));
        await session.ReceiveAsync();
        (call.Tool, call.ArgumentsJson).ShouldBe(("notes__find", """{"q":"x"}"""));
    }

    [Fact]
    public async Task Ping_is_answered_with_an_empty_result()
    {
        await using McpSession session = new(_hub);

        await session.SendAsync(McpSession.Request("7", "ping"));
        JsonObject reply = await session.ReceiveAsync();

        reply["result"]!.ToJsonString().ShouldBe("{}");
    }

    [Fact]
    public async Task An_unknown_method_is_answered_method_not_found()
    {
        await using McpSession session = new(_hub);

        await session.SendAsync(McpSession.Request("3", "resources/list"));
        JsonObject reply = await session.ReceiveAsync();

        reply["error"]!["code"]!.GetValue<int>().ShouldBe(-32601);
        reply["id"]!.GetValue<int>().ShouldBe(3);
    }

    [Fact]
    public async Task The_initialized_notification_gets_no_answer()
    {
        await using McpSession session = new(_hub);

        await session.SendAsync(McpSession.Notification("notifications/initialized"));
        await session.SendAsync(McpSession.Request("1", "ping"));

        (await session.ReceiveAsync())["id"]!.GetValue<int>().ShouldBe(1);
    }

    [Fact]
    public async Task A_call_forwards_the_arguments_exactly_and_returns_the_hubs_text()
    {
        await using McpSession session = new(_hub);

        await session.SendAsync(McpSession.ApproveCall("1", BashArguments));
        ScriptedHub.PendingCall call = await _hub.NextCallAsync();
        call.Answer.SetResult(new HubAnswer("""{"behavior":"allow"}""", null));
        JsonObject reply = await session.ReceiveAsync();

        call.ArgumentsJson.ShouldBe(BashArguments);
        reply["id"]!.GetValue<int>().ShouldBe(1);
        reply["result"]!["content"]![0]!["text"]!.GetValue<string>().ShouldBe("""{"behavior":"allow"}""");
    }

    [Fact]
    public async Task A_run_call_is_forwarded_with_its_name_and_meta_less_the_progress_token_and_a_failed_answer_is_isError()
    {
        await using McpSession session = new(_hub);

        await session.SendAsync(McpSession.RunCall("4", """{"command":"false","timeout":5000}""", "toolu_42", progressToken: 3));
        ScriptedHub.PendingCall call = await _hub.NextCallAsync();
        call.Answer.SetResult(new HubAnswer("Exit code 1", null, IsError: true));
        JsonObject reply = await session.ReceiveAsync();

        call.Tool.ShouldBe("run");
        call.ArgumentsJson.ShouldBe("""{"command":"false","timeout":5000}""");
        call.MetaJson.ShouldBe("""{"claudecode/toolUseId":"toolu_42"}""");
        reply["result"]!["content"]![0]!["text"]!.GetValue<string>().ShouldBe("Exit code 1");
        reply["result"]!["isError"]!.GetValue<bool>().ShouldBeTrue();
    }

    [Fact]
    public async Task A_check_call_is_forwarded_with_its_name_path_and_tool_use_id()
    {
        await using McpSession session = new(_hub);

        await session.SendAsync(McpSession.RunCall("4", """{"path":".saffron/commands.yml"}""", "toolu_42", progressToken: 3).Replace("\"run\"", "\"check_saffron_file\"", StringComparison.Ordinal));
        ScriptedHub.PendingCall call = await _hub.NextCallAsync();
        call.Answer.SetResult(new HubAnswer("It loads.", null));
        JsonObject reply = await session.ReceiveAsync();

        (call.Tool, call.ArgumentsJson, call.MetaJson).ShouldBe(("check_saffron_file", """{"path":".saffron/commands.yml"}""", """{"claudecode/toolUseId":"toolu_42"}"""));
        reply["result"]!["content"]![0]!["text"]!.GetValue<string>().ShouldBe("It loads.");
    }

    [Fact]
    public async Task A_hub_error_is_a_json_rpc_error_carrying_only_its_code()
    {
        await using McpSession session = new(_hub);

        await session.SendAsync(McpSession.ApproveCall("1", BashArguments));
        (await _hub.NextCallAsync()).Answer.SetResult(new HubAnswer(null, "hub_revoked"));
        JsonObject reply = await session.ReceiveAsync();

        reply["result"].ShouldBeNull();
        reply["error"]!["message"]!.GetValue<string>().ShouldBe("hub_revoked");
    }

    [Fact]
    public async Task A_hub_that_is_gone_answers_every_call_with_an_error()
    {
        await using McpSession session = new(new DeadHubLink(BridgeCodes.HubLost));

        await session.SendAsync(McpSession.ApproveCall("1", BashArguments));
        await session.SendAsync(McpSession.ApproveCall("2", BashArguments));
        JsonObject first = await session.ReceiveAsync();
        JsonObject second = await session.ReceiveAsync();

        first["error"]!["message"]!.GetValue<string>().ShouldBe("hub_lost");
        second["error"]!["message"]!.GetValue<string>().ShouldBe("hub_lost");
    }

    [Fact]
    public async Task A_call_to_another_tool_is_refused_and_never_reaches_the_hub()
    {
        await using McpSession session = new(_hub);

        await session.SendAsync(McpSession.Request("1", "tools/call", """{"name":"shell","arguments":{}}"""));
        JsonObject reply = await session.ReceiveAsync();

        reply["error"]!["code"]!.GetValue<int>().ShouldBe(-32602);
        await Should.ThrowAsync<TimeoutException>(() => WithShortPatience(_hub.NextCallAsync()));
    }

    [Fact]
    public async Task Progress_is_sent_against_the_token_while_a_call_waits()
    {
        await using McpSession session = new(_hub, progressInterval: TimeSpan.FromMilliseconds(50));

        await session.SendAsync(McpSession.ApproveCall("1", BashArguments, progressToken: 9));
        ScriptedHub.PendingCall call = await _hub.NextCallAsync();
        JsonObject first = await session.ReceiveAsync();
        JsonObject second = await session.ReceiveAsync();
        call.Answer.SetResult(new HubAnswer("ok", null));

        first["method"]!.GetValue<string>().ShouldBe("notifications/progress");
        first["params"]!["progressToken"]!.GetValue<int>().ShouldBe(9);
        second["params"]!["progress"]!.GetValue<int>().ShouldBeGreaterThan(first["params"]!["progress"]!.GetValue<int>());
    }

    [Fact]
    public async Task No_progress_is_sent_for_a_call_without_a_token()
    {
        await using McpSession session = new(_hub, progressInterval: TimeSpan.FromMilliseconds(20));

        await session.SendAsync(McpSession.ApproveCall("1", BashArguments));
        ScriptedHub.PendingCall call = await _hub.NextCallAsync();

        (await session.StaysQuietAsync(TimeSpan.FromMilliseconds(200))).ShouldBeTrue();
        call.Answer.SetResult(new HubAnswer("ok", null));
    }

    [Fact]
    public async Task A_cancelled_call_is_cancelled_at_the_hub_and_gets_no_answer()
    {
        await using McpSession session = new(_hub);

        await session.SendAsync(McpSession.ApproveCall("\"c1\"", BashArguments));
        ScriptedHub.PendingCall call = await _hub.NextCallAsync();
        await session.SendAsync(McpSession.Notification("notifications/cancelled", """{"requestId":"c1","reason":"interrupted"}"""));
        await call.Cancelled.Task.WaitAsync(McpSession.Patience, TestContext.Current.CancellationToken);
        await session.SendAsync(McpSession.Request("2", "ping"));

        (await session.ReceiveAsync())["id"]!.GetValue<int>().ShouldBe(2);
    }

    [Fact]
    public async Task Calls_wait_concurrently_and_are_answered_in_the_order_the_hub_answers()
    {
        await using McpSession session = new(_hub);

        await session.SendAsync(McpSession.ApproveCall("1", BashArguments));
        ScriptedHub.PendingCall first = await _hub.NextCallAsync();
        await session.SendAsync(McpSession.ApproveCall("2", BashArguments));
        ScriptedHub.PendingCall second = await _hub.NextCallAsync();
        second.Answer.SetResult(new HubAnswer("two", null));
        JsonObject reply = await session.ReceiveAsync();
        first.Answer.SetResult(new HubAnswer("one", null));

        reply["id"]!.GetValue<int>().ShouldBe(2);
        (await session.ReceiveAsync())["id"]!.GetValue<int>().ShouldBe(1);
    }

    [Fact]
    public async Task A_line_that_is_not_json_is_answered_parse_error()
    {
        await using McpSession session = new(_hub);

        await session.SendAsync("{not json");
        JsonObject reply = await session.ReceiveAsync();

        reply["error"]!["code"]!.GetValue<int>().ShouldBe(-32700);
    }

    /// <summary>Issue #59: whatever part of a message holds half a surrogate pair, the runtime is answered and the server goes on serving.</summary>
    [Theory]
    [InlineData("""{"jsonrpc":"2.0","id":1,"method":"tools/call","params":{"name":"\ud83d","arguments":{}}}""", "1", -32602)]
    [InlineData("""{"jsonrpc":"2.0","id":1,"method":"tools/call","params":{"name":"approve","arguments":{},"_meta":{"progressToken":"\ud83d"}}}""", "1", -32602)]
    [InlineData("""{"jsonrpc":"2.0","id":1,"method":"tools/call","params":{"name":"approve","arguments":{},"_meta":{"\ud83d":1}}}""", "1", -32602)]
    [InlineData("""{"jsonrpc":"2.0","id":1,"method":"tools/call","params":{"\ud83d":1,"name":"approve","arguments":{}}}""", "1", -32602)]
    [InlineData("""{"jsonrpc":"2.0","id":"\ud83d","method":"tools/call","params":{"name":"approve","arguments":{}}}""", null, -32600)]
    [InlineData("""{"jsonrpc":"2.0","id":"\ud83d","method":"ping"}""", null, -32600)]
    [InlineData("""{"jsonrpc":"2.0","id":1,"method":"\ud83d"}""", "1", -32600)]
    [InlineData("""{"jsonrpc":"2.0","id":1,"method":"ping","\ud83d":1}""", null, -32600)]
    [InlineData("""{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"\ud83d"}}""", "1", -32600)]
    public async Task A_message_holding_half_a_surrogate_pair_is_answered_and_the_next_one_is_served(string line, string? id, int code)
    {
        await using McpSession session = new(_hub, progressInterval: TimeSpan.FromMilliseconds(1));

        await session.SendAsync(line);
        JsonObject reply = await session.ReceiveAsync();
        await session.SendAsync(McpSession.Request("2", "ping"));
        JsonObject next = await session.ReceiveAsync();

        (reply["id"]?.ToJsonString(), reply["error"]!["code"]!.GetValue<int>()).ShouldBe((id, code));
        next["id"]!.GetValue<int>().ShouldBe(2);
    }

    /// <summary>A message that shows it has no id is a notification: it gets no answer, readable or not.</summary>
    [Theory]
    [InlineData("""{"jsonrpc":"2.0","method":"\ud83d"}""")]
    [InlineData("""{"jsonrpc":"2.0","method":"initialize","params":{"protocolVersion":"\ud83d"}}""")]
    public async Task A_notification_holding_half_a_surrogate_pair_gets_no_answer(string line)
    {
        await using McpSession session = new(_hub);

        await session.SendAsync(line);
        await session.SendAsync(McpSession.Request("2", "ping"));

        (await session.ReceiveAsync())["id"]!.GetValue<int>().ShouldBe(2);
    }

    [Fact]
    public async Task A_call_without_params_is_refused_as_an_unknown_tool()
    {
        await using McpSession session = new(_hub);

        await session.SendAsync("""{"jsonrpc":"2.0","id":1,"method":"tools/call"}""");
        JsonObject reply = await session.ReceiveAsync();

        (reply["error"]!["code"]!.GetValue<int>(), reply["error"]!["message"]!.GetValue<string>()).ShouldBe((McpServer.InvalidParams, "unknown_tool"));
    }

    /// <summary>
    /// The check in front is not the only guard: a frame that cannot be written is answered all the same. The frame writer throws
    /// <see cref="JsonException"/> (<see cref="FrameCodecTests"/> holds it), the JSON writer <see cref="InvalidOperationException"/>.
    /// </summary>
    [Theory]
    [InlineData(typeof(JsonException))]
    [InlineData(typeof(InvalidOperationException))]
    public async Task A_call_whose_frame_cannot_be_written_is_answered_invalid_arguments(Type thrown)
    {
        await using McpSession session = new(_hub);

        await session.SendAsync(McpSession.ApproveCall("1", BashArguments, progressToken: 9));
        (await _hub.NextCallAsync()).Answer.SetException((Exception)Activator.CreateInstance(thrown)!);
        JsonObject reply = await session.ReceiveAsync();

        (reply["error"]!["code"]!.GetValue<int>(), reply["error"]!["message"]!.GetValue<string>()).ShouldBe((McpServer.InvalidParams, "invalid_arguments"));
    }

    /// <summary>A notification is never answered, and one that says why in a cut text still cancels its call.</summary>
    [Fact]
    public async Task A_cancel_whose_reason_holds_half_a_surrogate_pair_still_cancels()
    {
        await using McpSession session = new(_hub);
        await session.SendAsync(McpSession.ApproveCall("\"c1\"", BashArguments));
        ScriptedHub.PendingCall call = await _hub.NextCallAsync();

        await session.SendAsync(McpSession.Notification("notifications/cancelled", """{"requestId":"c1","reason":"\ud83d"}"""));

        await call.Cancelled.Task.WaitAsync(McpSession.Patience, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task The_input_ending_ends_the_server_and_cancels_waiting_calls()
    {
        McpSession session = new(_hub);
        await session.SendAsync(McpSession.ApproveCall("1", BashArguments));
        ScriptedHub.PendingCall call = await _hub.NextCallAsync();

        await session.CloseInputAsync();

        session.Server.InputOpen.ShouldBeFalse();
        await call.Cancelled.Task.WaitAsync(McpSession.Patience, TestContext.Current.CancellationToken);
        await session.DisposeAsync();
    }

    [Fact]
    public async Task Nothing_is_written_to_standard_error_for_a_normal_exchange()
    {
        await using McpSession session = new(_hub);

        await session.SendAsync(McpSession.ApproveCall("1", BashArguments));
        (await _hub.NextCallAsync()).Answer.SetResult(new HubAnswer("ok", null));
        await session.ReceiveAsync();

        session.Error.ToString().ShouldBeEmpty();
    }

    private static Task<T> WithShortPatience<T>(Task<T> task) => task.WaitAsync(TimeSpan.FromMilliseconds(200));
}
