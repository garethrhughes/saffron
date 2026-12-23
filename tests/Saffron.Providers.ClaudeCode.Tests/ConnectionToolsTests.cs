using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Saffron.Contracts.Threads;
using Saffron.Core.Bridge;
using Saffron.Core.Providers;
using Saffron.Providers.ClaudeCode.Bridge;
using Saffron.Providers.ClaudeCode.Processes;
using Shouldly;
using Xunit;

namespace Saffron.Providers.ClaudeCode.Tests;

/// <summary>
/// Spawn contract 14 (feature 0039, AC-3 and AC-5): the tools of the user's connections, allowed by name and never in <c>--tools</c>, in
/// what <c>init</c> may list, and in what the bridge's calls reach.
/// </summary>
public sealed class ConnectionToolsTests : IDisposable
{
    private const string Mark = "mark-7d1f";
    private const string Find = "mcp__saffron-bridge__notes__find";
    private const string Send = "mcp__saffron-bridge__notes__send";

    private static readonly OfferedTool[] Two = [Offered("notes__find"), Offered("notes__send")];

    private readonly AdapterFixture _fixture = new();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public void Dispose() => _fixture.Dispose();

    [Fact]
    public async Task Connection_tools_are_allowed_by_the_clis_name_and_are_nowhere_else_in_the_arguments()
    {
        _fixture.EnqueueBridged(Init(Find, Send), asBridged: false);

        List<ProviderEvent> events = await _fixture.RunAsync(Request());

        List<string> arguments = [.. _fixture.Launcher.Starts.ShouldHaveSingleItem().Arguments];
        arguments[arguments.IndexOf("--tools") + 1].ShouldBe("Read,Grep,Glob,Edit,Write");
        JsonNode permissions = JsonNode.Parse(arguments[arguments.IndexOf("--settings") + 1])!["permissions"]!;
        Names(permissions["allow"]!).ShouldBe([SpawnContract.RunTool, SpawnContract.CheckTool, Find, Send]);
        Names(permissions["ask"]!).ShouldBe(["Read", "Grep", "Glob", "Edit", "Write"]);
        arguments.Count(argument => argument.Contains("notes__", StringComparison.Ordinal)).ShouldBe(1);
        arguments.ShouldNotContain(argument => argument.Contains(Mark, StringComparison.Ordinal));
        events[^1].ShouldBe(new TurnCompleted());
        _fixture.Host.Dropped.ShouldBeEmpty();
    }

    /// <summary>An agent may have <c>tools: []</c> and a connection: the bridge is there for it, and none of the CLI's tools nor Saffron's.</summary>
    [Fact]
    public async Task An_agent_with_no_tools_of_its_own_still_reaches_its_connection()
    {
        string[] script = Call(Find, """{"q":"x"}""", isError: true, tools: [Find]);
        _fixture.EnqueueBridged(script, asBridged: false);
        TurnRequest request = Request() with { GrantedTools = [], SkillsDirectory = "/d/skills" };

        List<ProviderEvent> events = await _fixture.RunAsync(request);

        ProcessStart start = _fixture.Launcher.Starts.ShouldHaveSingleItem();
        List<string> arguments = [.. start.Arguments];
        arguments[arguments.IndexOf("--tools") + 1].ShouldBeEmpty();
        arguments.ShouldContain("--mcp-config");
        arguments.ShouldNotContain("--add-dir");
        JsonNode permissions = JsonNode.Parse(arguments[arguments.IndexOf("--settings") + 1])!["permissions"]!;
        Names(permissions["allow"]!).ShouldBe([Find, Send]);
        Names(permissions["deny"]!).ShouldContain(SpawnContract.RunTool);
        (start.OwnSession, start.KillOnParentExit).ShouldBe((true, true));
        start.Environment.ShouldContainKey(SpawnContract.BridgeCapabilityVariable);
        _fixture.Host.ConnectionCalls.ShouldHaveSingleItem().Tool.ShouldBe("notes__find");
        events[^1].ShouldBe(new TurnCompleted());
    }

    /// <summary>The policy is one argument, which Linux ends at 128 KB: the most tools with the longest names, and long folders, fit (feature 0039).</summary>
    [Fact]
    public void The_most_and_longest_names_fit_in_one_argument()
    {
        OfferedTool[] most = [.. Enumerable.Range(0, Core.Connections.ConnectionLimits.TurnTools).Select(number => Offered(number.ToString("D107", System.Globalization.CultureInfo.InvariantCulture)))];
        string folder = "/" + new string('f', 4000);

        string policy = SpawnContract.Policy(new PolicyPaths(folder, folder, folder, FolderKind.Worktree, [folder], [folder]), connections: SpawnContract.CliNamesOf(most));

        Names(JsonNode.Parse(policy)!["permissions"]!["allow"]!).Count(name => name.Length == 128).ShouldBe(most.Length);
        Encoding.UTF8.GetByteCount(policy).ShouldBeLessThan(100 * 1024);
    }

    [Theory]
    [InlineData("approve")]
    [InlineData("run")]
    [InlineData("check_saffron_file")]
    [InlineData("notes__*")]
    [InlineData("notes__find(x)")]
    [InlineData("")]
    public void A_name_of_the_bridges_own_or_one_that_is_more_than_a_name_is_never_allowed(string name) =>
        SpawnContract.CliNamesOf([Offered(name), Offered("notes__find")]).ShouldBe([Find]);

    [Fact]
    public void Init_must_list_all_of_saffrons_tools_and_nothing_that_was_not_offered()
    {
        Mismatch([.. SpawnContract.CliTools, Find, Send]).ShouldBeNull();
        Mismatch([Send, .. SpawnContract.CliTools]).ShouldBeNull();
        Mismatch([.. SpawnContract.CliTools]).ShouldBeNull();
        Mismatch([.. SpawnContract.CliTools.Skip(1), Find, Send]).ShouldBe("tools");
        Mismatch([.. SpawnContract.CliTools, Find, "mcp__saffron-bridge__notes__other"]).ShouldBe("tools");
        Mismatch([.. SpawnContract.CliTools, Find, "Bash"]).ShouldBe("tools");
        Mismatch([.. SpawnContract.CliTools, Find, Find]).ShouldBe("tools");
        Mismatch([.. SpawnContract.CliTools, Find.ToUpperInvariant()]).ShouldBe("tools");

        static string? Mismatch(string[] tools) =>
            InitVerifier.FirstMismatch(StreamLineParser.Parse(InitLine(tools)).ShouldBeOfType<InitLine>(), Recorded.WorkingDirectory, Recorded.Session, SpawnContract.CliTools, [Find, Send]);
    }

    /// <summary>AC-5: a tool the CLI did not take is no tool of the turn, not a failure; a call of it is not granted, and its success is a breach.</summary>
    [Fact]
    public async Task A_connections_tool_that_init_lacks_is_dropped_and_no_longer_granted()
    {
        _fixture.EnqueueBridged(Call(Send, "{}", isError: false, tools: [.. SpawnContract.CliTools, Find]), asBridged: false);

        List<ProviderEvent> events = await _fixture.RunAsync(Request());

        _fixture.Host.Dropped.ShouldBe(["notes__send"]);
        ToolCallStarted seen = events.OfType<ToolCallStarted>().ShouldHaveSingleItem();
        (seen.Name, seen.Verdict).ShouldBe((Send, ToolVerdict.NotGranted));
        events[^1].ShouldBe(new TurnFailed(RunErrorKind.RuntimeIncompatible, Retryable: false, RetryAfter: null, "policy_breach"));
        _fixture.Log.Lines.ShouldContain(line => line.StartsWith("4027 ", StringComparison.Ordinal) && line.Contains("Dropped=1", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_call_goes_to_core_by_its_offered_name_with_the_exact_input_and_a_refusal_is_denied()
    {
        const string Input = """{"q": "x",  "n":1.0}""";
        _fixture.EnqueueBridged(Call(Find, Input, isError: true), asBridged: false);
        _fixture.Host.CommandAnswer = new CommandReply("Not now.", IsError: true, Allowed: false);

        List<ProviderEvent> events = await _fixture.RunAsync(Request());

        PermissionRequest asked = _fixture.Host.ConnectionCalls.ShouldHaveSingleItem();
        (asked.CallId, asked.Tool, asked.Effect, asked.Target, asked.InputJson, asked.Verdict, asked.Command, asked.Flags)
            .ShouldBe(("t1", "notes__find", ToolEffect.Other, string.Empty, Input, ToolVerdict.Allowed, (string?)null, PermissionFlags.None));
        _fixture.Host.Requests.ShouldBeEmpty();
        _fixture.Replies.ShouldBe([BridgeReply.Failure("Not now.")]);
        ToolCallStarted started = events.OfType<ToolCallStarted>().ShouldHaveSingleItem();
        (started.Name, started.Effect, started.Target, started.InputJson, started.Verdict).ShouldBe(("notes__find", ToolEffect.Other, string.Empty, Input, ToolVerdict.Allowed));
        events.OfType<ToolResult>().ShouldHaveSingleItem().Outcome.ShouldBe(ToolOutcome.Denied);
        events[^1].ShouldBe(new TurnCompleted());
        _fixture.Log.Lines.ShouldNotContain(line => line.Contains("notes__", StringComparison.Ordinal) || line.Contains(Mark, StringComparison.Ordinal));
    }

    [Fact]
    public async Task An_allowed_call_is_no_breach_and_a_success_core_did_not_allow_is_one()
    {
        _fixture.EnqueueBridged(Call(Find, "{}", isError: false), asBridged: false);
        _fixture.Host.CommandAnswer = new CommandReply("found", IsError: false, Allowed: true);
        (await _fixture.RunAsync(Request()))[^1].ShouldBe(new TurnCompleted());

        _fixture.EnqueueBridged(Call(Find, "{}", isError: false), asBridged: false);
        _fixture.Host.CommandAnswer = new CommandReply("no", IsError: true, Allowed: false);
        (await _fixture.RunAsync(Request()))[^1].ShouldBe(new TurnFailed(RunErrorKind.RuntimeIncompatible, Retryable: false, RetryAfter: null, "policy_breach"));
    }

    /// <summary>The policy allows it, so the CLI has no reason to ask; one that does is refused, not let past the hub's own decision.</summary>
    [Fact]
    public async Task An_ask_of_the_permission_tool_for_a_connections_tool_is_not_granted()
    {
        await Tool().HandleAsync(new BridgeCall("approve", JsonElement.Parse($$"""{"tool_name":"{{Find}}","input":{},"tool_use_id":"t1"}"""), null), Token);

        _fixture.Host.Requests.ShouldHaveSingleItem().Verdict.ShouldBe(ToolVerdict.NotGranted);
        _fixture.Host.ConnectionCalls.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("""{"q":1,"q":2}""", """{"claudecode/toolUseId":"t1"}""")]
    [InlineData("""{"a":[{"q":1,"q":2}]}""", """{"claudecode/toolUseId":"t1"}""")]
    [InlineData("""{"q":"\ud83d"}""", """{"claudecode/toolUseId":"t1"}""")]
    [InlineData("""{"q":1}""", """{}""")]
    [InlineData("""[]""", """{"claudecode/toolUseId":"t1"}""")]
    public async Task A_call_that_cannot_be_read_is_refused_and_core_is_not_asked(string arguments, string meta)
    {
        BridgeReply reply = await Tool().HandleAsync(new BridgeCall("notes__find", JsonElement.Parse(arguments), JsonElement.Parse(meta)), Token);

        reply.ShouldBe(BridgeReply.Failure(PermissionTool.UnreadableConnectionMessage));
        _fixture.Host.ConnectionCalls.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_name_that_was_not_offered_is_no_tool()
    {
        BridgeReply reply = await Tool().HandleAsync(new BridgeCall("notes__other", JsonElement.Parse("{}"), JsonElement.Parse("""{"claudecode/toolUseId":"t1"}""")), Token);

        reply.ShouldBe(BridgeReply.Error(BridgeHub.UnknownToolCode));
        _fixture.Host.ConnectionCalls.ShouldBeEmpty();
    }

    private PermissionTool Tool() => new(_fixture.Host, Request(), new TurnClock(_fixture.Time), _fixture.Log, Token);

    private TurnRequest Request()
    {
        _fixture.Host.Offered = Two;
        return _fixture.ToolRequest() with { ConnectionTools = Two };
    }

    private static OfferedTool Offered(string name) => new(name, "Finds " + Mark, JsonElement.Parse($$"""{"type":"object","title":"{{Mark}}"}"""));

    private static IEnumerable<string> Names(JsonNode rules) => rules.AsArray().Select(rule => rule!.GetValue<string>());

    /// <summary>A turn that answers and calls nothing, whose <c>init</c> lists Saffron's tools and <paramref name="connections"/>.</summary>
    private static string[] Init(params string[] connections) => [InitLine([.. SpawnContract.CliTools, .. connections]), Recorded.Lines("tools")[^1]];

    private static string InitLine(string[] tools)
    {
        JsonObject init = JsonNode.Parse(AdapterFixture.WithBridge(Recorded.Lines("tools")[0]))!.AsObject();
        init["tools"] = new JsonArray([.. tools.Select(tool => (JsonNode)JsonValue.Create(tool)!)]);
        return init.ToJsonString();
    }

    private static string[] Call(string name, string input, bool isError, string[]? tools = null) =>
    [
        InitLine(tools ?? [.. SpawnContract.CliTools, Find, Send]),
        """{"type":"assistant","message":{"model":"m","content":[{"type":"tool_use","id":"t1","name":"NAME","input":INPUT}]}}""".Replace("NAME", name, StringComparison.Ordinal).Replace("INPUT", input, StringComparison.Ordinal),
        """{"type":"user","message":{"role":"user","content":[{"type":"tool_result","tool_use_id":"t1","is_error":ERROR,"content":"ok"}]}}""".Replace("ERROR", isError ? "true" : "false", StringComparison.Ordinal),
        Recorded.Lines("tools")[^1],
    ];
}
