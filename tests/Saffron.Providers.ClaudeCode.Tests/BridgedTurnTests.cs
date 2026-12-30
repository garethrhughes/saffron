using System.Text.Json;
using Saffron.Contracts.Threads;
using Saffron.Core.Bridge;
using Saffron.Core.Diagnostics;
using Saffron.Core.Providers;
using Saffron.Engine.Testing;
using Saffron.Providers.ClaudeCode.Bridge;
using Saffron.Providers.ClaudeCode.Tools;
using Shouldly;
using Xunit;

namespace Saffron.Providers.ClaudeCode.Tests;

/// <summary>
/// A turn with tools under the 2b contract (feature 0003, sections 3 to 5 and 7), on the V2b recordings: the bridge, the
/// permission tool's answers, the tripwire as backstop, the image hash, the timers and the process tree.
/// </summary>
public sealed class BridgedTurnTests : IDisposable
{
    private readonly AdapterFixture _fixture = new();

    public void Dispose() => _fixture.Dispose();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>The recording up to and including the first line that calls a tool.</summary>
    private static string[] UpToTheFirstCall(string name)
    {
        string[] lines = Recorded.Lines(name);
        return lines[..(Array.FindIndex(lines, line => AdapterFixture.Calls(line).Any()) + 1)];
    }

    [Fact]
    public async Task An_allow_is_returned_as_behavior_allow_without_updated_input()
    {
        _fixture.EnqueueBridged(Recorded.Lines("tools"));

        List<ProviderEvent> events = await _fixture.RunAsync(_fixture.ToolRequest());

        _fixture.PumpFailures.ShouldBeEmpty();
        _fixture.Replies.Count.ShouldBe(6);
        _fixture.Replies.ShouldAllBe(reply => reply.Text == "{\"behavior\":\"allow\"}");
        _fixture.Host.Requests.Select(request => request.Tool).ShouldBe(["Write", "Read", "Grep", "Glob", "Edit", "Read"]);
        events.OfType<ToolResult>().ShouldAllBe(result => result.Outcome == ToolOutcome.Succeeded);
        events[^1].ShouldBe(new TurnCompleted());
    }

    /// <summary>ADR 0081: the filter a Grep runs with leaves git folders out; Core decides, the CLI is answered with and the row shows that input.</summary>
    [Fact]
    public async Task A_grep_with_a_filter_is_allowed_with_git_folders_left_out_and_shown_so()
    {
        _fixture.EnqueueBridged(WithFilter(Recorded.Lines("tools")));

        List<ProviderEvent> events = await _fixture.RunAsync(_fixture.ToolRequest());

        PermissionRequest asked = _fixture.Host.Requests.Single(request => request.Tool == "Grep");
        ToolCallStarted row = events.OfType<ToolCallStarted>().Single(call => call.Name == "Grep");
        using JsonDocument reply = JsonDocument.Parse(_fixture.Replies[2].Text!);
        reply.RootElement.GetProperty("updatedInput").GetRawText().ShouldBe(asked.InputJson);
        JsonElement.Parse(asked.InputJson).GetProperty("glob").GetString().ShouldBe("* !.git");
        JsonElement.Parse(asked.InputJson).GetProperty("output_mode").GetString().ShouldBe("content");
        (row.InputJson, row.Target, row.Verdict).ShouldBe((asked.InputJson, "alpha in * !.git", ToolVerdict.Allowed));
        asked.Target.ShouldBe(row.Target);
        (row.Filter, asked.Filter).ShouldBe((new SearchFilter("alpha".Length, " !.git".Length), row.Filter));
        _fixture.Replies.Count(static each => each.Text == "{\"behavior\":\"allow\"}").ShouldBe(5);
        events[^1].ShouldBe(new TurnCompleted());
    }

    /// <summary>ADR 0081: a CLI that searched with its own input after all is a breach, and what it printed is not passed on.</summary>
    [Fact]
    public async Task A_cli_that_searched_a_git_folder_with_the_input_unchanged_is_a_breach()
    {
        string folder = Path.Combine(_fixture.Root, "searched");
        Directory.CreateDirectory(Path.Combine(folder, ".git"));
        await File.WriteAllTextAsync(Path.Combine(folder, ".git", "config"), "alpha line", Token);
        FakeChildProcess process = _fixture.EnqueueBridged(WithFilter(Recorded.Lines("tools", cwd: folder)).Select(line => line.Replace("a.txt:1:alpha line", ".git/config:1:alpha line", StringComparison.Ordinal)));

        List<ProviderEvent> events = await _fixture.RunAsync(_fixture.ToolRequest() with { WorkingDirectory = folder });

        events[^1].ShouldBe(new TurnFailed(RunErrorKind.RuntimeIncompatible, Retryable: false, RetryAfter: null, "policy_breach"));
        events.OfType<SessionLost>().ShouldHaveSingleItem();
        events.OfType<ToolResult>().ShouldNotContain(result => result.Text.Contains(".git/config", StringComparison.Ordinal));
        process.WasKilled.ShouldBeTrue();
        _fixture.Log.Lines.ShouldContain(line => line.Contains("Tool policy breach: Grep succeeded with verdict Repository", StringComparison.Ordinal));
    }

    /// <summary>ADR 0081: a version Saffron has not seen take the changed filter is asked for file types instead.</summary>
    [Fact]
    public async Task A_grep_with_a_wide_filter_is_refused_on_a_version_not_seen_to_take_the_change()
    {
        _fixture.EnqueueBridged(WithFilter(Recorded.Lines("tools")).Select(line => line.Replace("2.1.332", "2.1.999", StringComparison.Ordinal)));

        List<ProviderEvent> events = await _fixture.RunAsync(_fixture.ToolRequest() with { Runtime = _fixture.Pin("2.1.999"), RuntimeUntestedAllowed = true });

        _fixture.Host.Requests.Single(request => request.Tool == "Grep").Verdict.ShouldBe(ToolVerdict.SearchUnproven);
        events.OfType<ToolCallStarted>().Single(call => call.Name == "Grep").Verdict.ShouldBe(ToolVerdict.SearchUnproven);
    }

    private static IEnumerable<string> WithFilter(IEnumerable<string> lines) =>
        lines.Select(line => line.Replace("\"output_mode\":\"content\"", "\"output_mode\":\"content\",\"glob\":\"*\"", StringComparison.Ordinal));

    /// <summary>X2b-I4: the turn-end kill of a completed turn is logged as completed, not as a failure (found in the integrated run).</summary>
    [Fact]
    public async Task The_turn_end_kill_of_a_completed_turn_is_logged_as_completed()
    {
        _fixture.EnqueueBridged(Recorded.Lines("tools"));

        await _fixture.RunAsync(_fixture.ToolRequest());

        _fixture.Log.Lines.ShouldContain(line => line.Contains("Process group killed: completed", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_command_request_carries_the_command_its_description_and_the_folder_verdict()
    {
        _fixture.EnqueueBridged(Recorded.Lines("bash-denied").Select(AdapterFixture.AsContract9));
        _fixture.Host.Decision = new PermissionDenied("The user denied this. Their note: not this one");

        await _fixture.RunAsync(_fixture.ToolRequest());

        _fixture.Host.Requests.ShouldBeEmpty();
        PermissionRequest asked = _fixture.Host.Commands.ShouldHaveSingleItem().Request;
        (asked.CallId, asked.Tool, asked.Effect, asked.Verdict, asked.Flags).ShouldBe(("toolu_fixture", "Bash", ToolEffect.Runs, ToolVerdict.Allowed, PermissionFlags.None));
        asked.Command.ShouldBe("touch v1.txt && echo created");
        asked.Reason.ShouldBe("Create v1.txt file and echo confirmation");
    }

    /// <summary>V2b-3, recorded: the deny's message is the agent's, and the CLI's error result for the call is Denied.</summary>
    [Fact]
    public async Task A_deny_is_behavior_deny_with_the_message()
    {
        _fixture.EnqueueBridged(Recorded.Lines("bash-denied"));
        _fixture.Host.Decision = new PermissionDenied("The user denied this. Their note: not this one");

        List<ProviderEvent> events = await _fixture.RunAsync(_fixture.ToolRequest());

        using JsonDocument reply = JsonDocument.Parse(_fixture.Replies.ShouldHaveSingleItem().Text!);
        reply.RootElement.GetProperty("behavior").GetString().ShouldBe("deny");
        reply.RootElement.GetProperty("message").GetString().ShouldBe("The user denied this. Their note: not this one");
        events.OfType<ToolResult>().ShouldHaveSingleItem().Outcome.ShouldBe(ToolOutcome.Denied);
        events[^1].ShouldBe(new TurnCompleted());
    }

    /// <summary>V2b-10 (f), recorded: the model asked for no sandbox; the request says so, for Core's fixed rule.</summary>
    [Fact]
    public async Task A_request_for_no_sandbox_is_flagged()
    {
        _fixture.EnqueueBridged(Recorded.Lines("bash-unsandboxed-requested"));
        _fixture.Host.Decision = new PermissionDenied("Commands cannot run outside the sandbox in this thread.");

        await _fixture.RunAsync(_fixture.ToolRequest());

        _fixture.Host.Requests.ShouldHaveSingleItem().Flags.ShouldBe(PermissionFlags.UnsandboxedRequested);
    }

    /// <summary>Feature 0055, AC-3: the bridge's text for the command tool goes by the tools the turn was granted.</summary>
    [Theory]
    [InlineData("Read Grep Glob Edit Write Bash", true)]
    [InlineData("Read Edit Bash", true)]
    [InlineData("Read Grep Glob Bash Check", false)]
    public void The_hub_is_told_whether_the_turns_agent_may_change_files(string tools, bool changes)
    {
        IBridgeHandler tool = new PermissionTool(_fixture.Host, _fixture.ToolRequest() with { GrantedTools = tools.Split(' ') }, new TurnClock(_fixture.Time), _fixture.Log, Token);

        tool.ChangesFiles.ShouldBe(changes);
    }

    [Theory]
    [InlineData("""{"dangerouslyDisableSandbox":true}""", PermissionFlags.UnsandboxedRequested)]
    [InlineData("""{"dangerouslyDisableSandbox":"yes"}""", PermissionFlags.UnsandboxedRequested)]
    [InlineData("""{"dangerouslyDisableSandbox":null}""", PermissionFlags.UnsandboxedRequested)]
    [InlineData("""{"dangerouslyDisableSandbox":false}""", PermissionFlags.None)]
    [InlineData("""{"run_in_background":true}""", PermissionFlags.Background)]
    [InlineData("""{"run_in_background":1,"dangerouslyDisableSandbox":{}}""", PermissionFlags.Background | PermissionFlags.UnsandboxedRequested)]
    [InlineData("""{}""", PermissionFlags.None)]
    public void A_flag_is_set_by_any_value_but_false(string extra, PermissionFlags flags)
    {
        string input = extra.Insert(1, "\"command\":\"ls\"" + (extra == "{}" ? string.Empty : ","));
        using JsonDocument arguments = JsonDocument.Parse($$"""{"tool_name":"Bash","input":{{input}},"tool_use_id":"t1"}""");

        PermissionTool.Parse(arguments.RootElement, FolderPolicy.Scratchpad(Recorded.WorkingDirectory), SpawnContract.GrantedTools)!.Flags.ShouldBe(flags);
    }

    [Theory]
    [InlineData("""[]""")]
    [InlineData("""{"input":{},"tool_use_id":"t1"}""")]
    [InlineData("""{"tool_name":"Bash","input":"ls","tool_use_id":"t1"}""")]
    [InlineData("""{"tool_name":"Bash","input":{}}""")]
    [InlineData("""{"tool_name":"","input":{},"tool_use_id":"t1"}""")]
    [InlineData("""{"tool_name":"Bash","input":{},"tool_use_id":7}""")]
    public async Task Arguments_that_cannot_be_read_are_denied_without_asking(string arguments)
    {
        PermissionTool tool = new(_fixture.Host, _fixture.ToolRequest(), new TurnClock(_fixture.Time), _fixture.Log, Token);
        using JsonDocument parsed = JsonDocument.Parse(arguments);

        BridgeReply reply = await tool.HandleAsync(parsed.RootElement, Token);

        reply.Text.ShouldBe(PermissionTool.DenyText(PermissionTool.UnreadableMessage));
        _fixture.Host.Requests.ShouldBeEmpty();
    }

    [Fact]
    public void A_path_outside_the_folder_is_the_requests_verdict()
    {
        using JsonDocument arguments = JsonDocument.Parse("""{"tool_name":"Edit","input":{"file_path":"/etc/hosts","old_string":"a","new_string":"b"},"tool_use_id":"t1"}""");

        PermissionRequest request = PermissionTool.Parse(arguments.RootElement, FolderPolicy.Scratchpad(Recorded.WorkingDirectory), SpawnContract.GrantedTools)!;

        (request.Effect, request.Verdict, request.Command).ShouldBe((ToolEffect.Writes, ToolVerdict.OutsideFolder, (string?)null));
    }

    /// <summary>Section 4.5: a CLI that ran a call without asking is caught by the tripwire.</summary>
    [Fact]
    public async Task A_success_the_hub_never_allowed_is_a_breach()
    {
        FakeChildProcess process = _fixture.EnqueueBridged(Recorded.Lines("tools"), ask: false);

        List<ProviderEvent> events = await _fixture.RunAsync(_fixture.ToolRequest());

        events[^1].ShouldBe(new TurnFailed(RunErrorKind.RuntimeIncompatible, Retryable: false, RetryAfter: null, "policy_breach"));
        process.WasKilled.ShouldBeTrue();
        _fixture.Log.Lines.ShouldContain(line => line.Contains("Tool policy breach: Write succeeded with verdict Undecided", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_success_the_hub_denied_is_a_breach()
    {
        _fixture.EnqueueBridged(Recorded.Lines("tools"));
        _fixture.Host.Decision = new PermissionDenied("The user denied this.");

        List<ProviderEvent> events = await _fixture.RunAsync(_fixture.ToolRequest());

        events[^1].ShouldBe(new TurnFailed(RunErrorKind.RuntimeIncompatible, Retryable: false, RetryAfter: null, "policy_breach"));
    }

    /// <summary>
    /// Feature 0006, section 3.6: the model's command arrives as the bridge's run; Core decides and runs it (the CLI asks
    /// no permission tool for it), and the adapter passes the call on as Core's command tool.
    /// </summary>
    [Fact]
    public async Task A_run_call_is_decided_and_run_by_core_and_passes_on_as_a_command()
    {
        _fixture.EnqueueBridged(CommandsSucceed(Recorded.Lines("bash-ask-every-call")).Select(AdapterFixture.AsContract9));
        _fixture.Host.Decision = new PermissionAllowed();

        List<ProviderEvent> events = await _fixture.RunAsync(_fixture.ToolRequest());

        events[^1].ShouldBe(new TurnCompleted());
        List<ToolCallStarted> started = [.. events.OfType<ToolCallStarted>()];
        List<ToolCallStarted> commands = [.. started.Where(call => call.Effect == ToolEffect.Runs)];
        commands.ShouldNotBeEmpty();
        commands.ShouldAllBe(call => call.Name == "Bash" && call.Verdict == ToolVerdict.Allowed);
        _fixture.Host.Requests.ShouldAllBe(request => request.Effect != ToolEffect.Runs);
        _fixture.Host.Commands.Select(command => command.Request.CallId).ShouldBe(commands.Select(call => call.CallId));
        _fixture.Host.Commands.ShouldAllBe(command => command.Request.Tool == "Bash" && command.Request.Command != null);
        _fixture.Replies.ShouldContain(reply => reply.Text == "ok" && !reply.IsError);
    }

    /// <summary>bash-ask-every-call with its two commands' results made successes (the recording's failed on Y-1): what a command that ran returns.</summary>
    private static IEnumerable<string> CommandsSucceed(IEnumerable<string> lines) =>
        lines.Select(line => line.Contains("tool_result", StringComparison.Ordinal) && line.Contains("apply-seccomp", StringComparison.Ordinal)
            ? line.Replace("\"is_error\":true", "\"is_error\":false", StringComparison.Ordinal)
            : line);

    /// <summary>The tripwire holds for run as for any call: a success Core never allowed ran without Saffron.</summary>
    [Fact]
    public async Task A_run_success_core_refused_is_a_breach()
    {
        _fixture.EnqueueBridged(CommandsSucceed(Recorded.Lines("bash-ask-every-call")).Select(AdapterFixture.AsContract9));
        _fixture.Host.Decision = new PermissionAllowed();
        _fixture.Host.CommandAnswer = new CommandReply("The user denied this.", IsError: true, Allowed: false);

        List<ProviderEvent> events = await _fixture.RunAsync(_fixture.ToolRequest());

        _fixture.Replies.ShouldContain(reply => reply.IsError && reply.Text == "The user denied this.");
        _fixture.Log.Lines.ShouldContain(line => line.Contains("Tool policy breach: Bash", StringComparison.Ordinal));
        events[^1].ShouldBe(new TurnFailed(RunErrorKind.RuntimeIncompatible, Retryable: false, RetryAfter: null, "policy_breach"));
    }

    /// <summary>The CLI's own Bash is never granted: asked for, it is refused; run anyway, it is a breach (feature 0006, section 3.6).</summary>
    [Fact]
    public async Task The_clis_own_bash_is_refused_when_asked_and_a_breach_when_it_runs()
    {
        _fixture.EnqueueBridged(CommandsSucceed(Recorded.Lines("bash-ask-every-call")));
        _fixture.Host.Decide = (request, _) => Task.FromResult<PermissionDecision>(request.Verdict == ToolVerdict.Allowed ? new PermissionAllowed() : new PermissionDenied("no"));

        List<ProviderEvent> events = await _fixture.RunAsync(_fixture.ToolRequest());

        List<PermissionRequest> bash = [.. _fixture.Host.Requests.Where(request => request.Tool == SpawnContract.CliBash)];
        bash.ShouldNotBeEmpty();
        bash.ShouldAllBe(request => request.Verdict == ToolVerdict.NotGranted && request.Effect != ToolEffect.Runs && request.Command == null);
        _fixture.Host.Requests.ShouldNotContain(request => request.Tool == "Bash");
        events.OfType<ToolCallStarted>().ShouldContain(call => call.Name == SpawnContract.CliBash);
        events[^1].ShouldBe(new TurnFailed(RunErrorKind.RuntimeIncompatible, Retryable: false, RetryAfter: null, "policy_breach"));
    }

    [Fact]
    public void A_run_call_without_a_tool_use_id_or_a_command_is_not_read()
    {
        FolderPolicy folder = FolderPolicy.Scratchpad(Recorded.WorkingDirectory);
        JsonElement meta = JsonElement.Parse("""{"claudecode/toolUseId":"toolu_1"}""");

        PermissionTool.ParseCommand(new BridgeCall("run", JsonElement.Parse("""{"command":"ls"}"""), null), folder, SpawnContract.GrantedTools).ShouldBeNull();
        PermissionTool.ParseCommand(new BridgeCall("run", JsonElement.Parse("""{"command":""}"""), meta), folder, SpawnContract.GrantedTools).ShouldBeNull();
        PermissionTool.ParseCommand(new BridgeCall("run", JsonElement.Parse("""{"cmd":"ls"}"""), meta), folder, SpawnContract.GrantedTools).ShouldBeNull();
    }

    [Fact]
    public void A_run_call_is_a_command_request_with_its_description_timeout_and_flags()
    {
        BridgeCall call = new(
            "run", JsonElement.Parse("""{"command":"npm test","description":"Run the tests","timeout":90000,"run_in_background":true}"""),
            JsonElement.Parse("""{"claudecode/toolUseId":"toolu_7"}"""));

        (PermissionRequest request, double? timeout) = PermissionTool.ParseCommand(call, FolderPolicy.Scratchpad(Recorded.WorkingDirectory), SpawnContract.GrantedTools)!.Value;

        (request.CallId, request.Tool, request.Effect, request.Verdict, request.Command, request.Reason, request.Flags)
            .ShouldBe(("toolu_7", "Bash", ToolEffect.Runs, ToolVerdict.Allowed, "npm test", "Run the tests", PermissionFlags.Background));
        timeout.ShouldBe(90000);
    }

    [Theory]
    [InlineData("""{"command":"npm ci","network":true}""", PermissionFlags.Network)]
    [InlineData("""{"command":"npm ci","network":false}""", PermissionFlags.None)]
    [InlineData("""{"command":"npm ci"}""", PermissionFlags.None)]
    public void A_run_call_asks_for_the_network_only_with_network_true(string arguments, PermissionFlags flags)
    {
        // Feature 0024, AC-1: an optional boolean; a call without it is unchanged.
        BridgeCall call = new("run", JsonElement.Parse(arguments), JsonElement.Parse("""{"claudecode/toolUseId":"toolu_8"}"""));

        PermissionTool.ParseCommand(call, FolderPolicy.Scratchpad(Recorded.WorkingDirectory), SpawnContract.GrantedTools)!.Value.Request.Flags.ShouldBe(flags);
    }

    [Theory]
    [InlineData("\"true\"")]
    [InlineData("1")]
    [InlineData("null")]
    [InlineData("{}")]
    public async Task A_network_that_is_not_true_or_false_is_refused_and_nothing_is_asked(string network)
    {
        // Feature 0024 review, suggestion: the agent is told what it got wrong, rather than the call running without the network.
        PermissionTool tool = new(_fixture.Host, _fixture.ToolRequest(), new TurnClock(_fixture.Time), _fixture.Log, Token);
        BridgeCall call = new("run", JsonElement.Parse($$"""{"command":"npm ci","network":{{network}}}"""), JsonElement.Parse("""{"claudecode/toolUseId":"toolu_8"}"""));

        BridgeReply reply = await tool.HandleAsync(call, Token);

        (reply.Text, reply.IsError, _fixture.Host.Commands.Count).ShouldBe((PermissionTool.NetworkNotBooleanMessage, true, 0));
    }

    [Theory]
    [InlineData("""{"command":"npm ci","network":false,"network":true}""")]
    [InlineData("""{"command":"npm ci","network":true,"network":false}""")]
    [InlineData("""{"command":"ls","command":"npm ci"}""")]
    public async Task A_run_input_with_a_repeated_key_is_refused_and_nothing_is_asked(string input)
    {
        // Feature 0026's review: a reader that takes the last of a repeated key and one that takes the first must never
        // disagree about whether a run has the network, so no such input is read at all.
        PermissionTool tool = new(_fixture.Host, _fixture.ToolRequest(), new TurnClock(_fixture.Time), _fixture.Log, Token);
        BridgeCall call = new("run", JsonElement.Parse(input), JsonElement.Parse("""{"claudecode/toolUseId":"toolu_9"}"""));

        BridgeReply reply = await tool.HandleAsync(call, Token);

        (reply.Text, reply.IsError, _fixture.Host.Commands.Count).ShouldBe((PermissionTool.RepeatedKeyMessage, true, 0));
    }

    /// <summary>Feature 0038, AC-6: the CLI's call reaches Core as its own check, never as an ask; its answer is what the agent is told.</summary>
    [Fact]
    public async Task A_check_call_goes_to_Core_as_a_read_of_the_path_and_is_no_breach()
    {
        _fixture.EnqueueBridged(CallAndResult(SpawnContract.CheckTool, """{"path":".saffron/commands.yml"}""", isError: false));

        List<ProviderEvent> events = await _fixture.RunAsync(_fixture.ToolRequest());

        (PermissionRequest asked, string path) = _fixture.Host.Checks.ShouldHaveSingleItem();
        (asked.Tool, asked.Effect, asked.Verdict, asked.Target, path).ShouldBe(("Check", ToolEffect.Reads, ToolVerdict.Allowed, ".saffron/commands.yml", ".saffron/commands.yml"));
        _fixture.Host.Requests.ShouldBeEmpty();
        ToolCallStarted started = events.OfType<ToolCallStarted>().ShouldHaveSingleItem();
        (started.Name, started.Effect, started.Target).ShouldBe(("Check", ToolEffect.Reads, ".saffron/commands.yml"));
        events.OfType<ToolResult>().ShouldHaveSingleItem().Outcome.ShouldBe(ToolOutcome.Succeeded);
        events[^1].ShouldBe(new TurnCompleted());
        _fixture.Log.Lines.ShouldNotContain(line => line.Contains("commands.yml", StringComparison.Ordinal));
    }

    /// <summary>AC-6: a turn not granted the tool: the call is not granted, and a success of it is a breach as any ungranted tool's is.</summary>
    [Fact]
    public async Task A_check_call_in_a_turn_not_granted_it_is_not_granted_and_its_success_is_a_breach()
    {
        string[] lines = CallAndResult(SpawnContract.CheckTool, """{"path":".saffron/commands.yml"}""", isError: false);
        lines[0] = AdapterFixture.WithBridge(lines[0]).Replace(",\"" + SpawnContract.CheckTool + "\"]", "]", StringComparison.Ordinal);
        _fixture.EnqueueBridged(lines, asBridged: false);

        List<ProviderEvent> events = await _fixture.RunAsync(_fixture.Request(tools: ["Read", "Grep", "Glob", "Edit", "Write", "Bash"]));

        _fixture.Host.Checks.ShouldHaveSingleItem().Request.Verdict.ShouldBe(ToolVerdict.NotGranted);
        events[^1].ShouldBe(new TurnFailed(RunErrorKind.RuntimeIncompatible, Retryable: false, RetryAfter: null, "policy_breach"));
    }

    [Theory]
    [InlineData("""{}""", """{"claudecode/toolUseId":"t1"}""")]
    [InlineData("""{"path":""}""", """{"claudecode/toolUseId":"t1"}""")]
    [InlineData("""{"path":7}""", """{"claudecode/toolUseId":"t1"}""")]
    [InlineData("""{"path":".saffron/commands.yml","path":"/etc/passwd"}""", """{"claudecode/toolUseId":"t1"}""")]
    [InlineData("""{"path":".saffron/\ud83d"}""", """{"claudecode/toolUseId":"t1"}""")]
    [InlineData("""{"path":".saffron/commands.yml"}""", """{}""")]
    [InlineData("""[]""", """{"claudecode/toolUseId":"t1"}""")]
    public async Task A_check_call_that_cannot_be_read_is_refused_and_nothing_is_checked(string arguments, string meta)
    {
        PermissionTool tool = new(_fixture.Host, _fixture.ToolRequest(), new TurnClock(_fixture.Time), _fixture.Log, Token);

        BridgeReply reply = await tool.HandleAsync(new BridgeCall("check_saffron_file", JsonElement.Parse(arguments), JsonElement.Parse(meta)), Token);

        reply.ShouldBe(BridgeReply.Failure(PermissionTool.UnreadableCheckMessage));
        _fixture.Host.Checks.ShouldBeEmpty();
    }

    /// <summary>Issue #59: a call holding half a surrogate pair is refused as arguments that cannot be read, by an answer and not an exception.</summary>
    [Theory]
    [InlineData("approve", """{"tool_name":"Read","input":{"file_path":"\ud83d"},"tool_use_id":"t1"}""")]
    [InlineData("approve", """{"tool_name":"Glob","input":{"pattern":"\ud83d"},"tool_use_id":"t1"}""")]
    [InlineData("approve", """{"tool_name":"Write","input":{"file_path":"notes.txt","content":"\ud83d"},"tool_use_id":"t1"}""")]
    [InlineData("approve", """{"tool_name":"\ud83d","input":{},"tool_use_id":"t1"}""")]
    [InlineData("approve", """{"tool_name":"Read","input":{},"tool_use_id":"\ud83d"}""")]
    [InlineData("run", """{"command":"echo \ud83d"}""")]
    [InlineData("run", """{"command":"ls","\ud83d":1}""")]
    [InlineData("run", """{"command":"ls","\ud83d is a longer key than any looked for":1}""")]
    [InlineData("run", """{"command":"ls"}""", """{"claudecode/toolUseId":"\ud83d"}""")]
    public async Task A_call_holding_half_a_surrogate_pair_is_refused_as_unreadable(string called, string arguments, string meta = """{"claudecode/toolUseId":"t1"}""")
    {
        PermissionTool tool = new(_fixture.Host, _fixture.ToolRequest(), new TurnClock(_fixture.Time), _fixture.Log, Token);

        BridgeReply reply = await tool.HandleAsync(new BridgeCall(called, JsonElement.Parse(arguments), JsonElement.Parse(meta)), Token);

        reply.ShouldBe(called == "run" ? BridgeReply.Failure(PermissionTool.UnreadableCommandMessage) : BridgeReply.Answer(PermissionTool.DenyText(PermissionTool.UnreadableMessage)));
        (_fixture.Host.Requests.Count, _fixture.Host.Commands.Count).ShouldBe((0, 0));
    }

    /// <summary>
    /// Issue #59: the CLI acts on, and sends the bridge, U+FFFD where the model wrote half a surrogate pair, but writes the half itself
    /// in its own output. The call is judged by the text the CLI acts on: allowed and run, it is no breach; refused, the turn goes on.
    /// </summary>
    [Theory]
    [InlineData("Read", """{"file_path":"a\ud83d.txt"}""")]
    [InlineData("Write", """{"file_path":"a\ud83d.txt","content":"x"}""")]
    [InlineData("Write", """{"file_path":"notes.txt","content":"\ud83d"}""")]
    [InlineData("Glob", """{"pattern":"a\ud83d*"}""")]
    [InlineData("Glob", """{"pattern":"*.txt","path":"a\ud83d"}""")]
    [InlineData("Grep", """{"pattern":"\ud83d","output_mode":"\ud83d"}""")]
    [InlineData("mcp__saffron-bridge__run", """{"command":"echo \ud83d"}""")]
    public async Task A_turn_whose_call_holds_half_a_surrogate_pair_goes_on(string name, string input)
    {
        foreach (bool allowed in (bool[])[true, false])
        {
            using AdapterFixture fixture = new();
            fixture.Host.Decision = allowed ? new PermissionAllowed() : new PermissionDenied("no");
            fixture.EnqueueBridged(CallAndResult(name, input, isError: !allowed));

            List<ProviderEvent> events = await fixture.RunAsync(fixture.ToolRequest());

            ToolCallStarted started = events.OfType<ToolCallStarted>().ShouldHaveSingleItem();
            started.Verdict.ShouldBe(ToolVerdict.Allowed);
            started.Target.ShouldNotStartWith("{");
            events.OfType<ToolResult>().ShouldHaveSingleItem().Outcome.ShouldBe(allowed ? ToolOutcome.Succeeded : ToolOutcome.Denied);
            events[^1].ShouldBe(new TurnCompleted());
            PermissionRequest asked = fixture.Host.Requests.Concat(fixture.Host.Commands.Select(command => command.Request)).ShouldHaveSingleItem();
            (asked.Target, asked.Verdict).ShouldBe((started.Target, ToolVerdict.Allowed));
        }
    }

    /// <summary>Issue #59: half a surrogate pair hides nothing: a path or pattern that leaves the folder is a breach, whatever the hub answered.</summary>
    [Theory]
    [InlineData("Read", """{"file_path":"/etc/a\ud83d.txt"}""")]
    [InlineData("Write", """{"file_path":"../a\ud83d.txt","content":"x"}""")]
    [InlineData("Glob", """{"pattern":"/etc/\ud83d*"}""")]
    [InlineData("Glob", """{"pattern":"*","path":"/etc/\ud83d"}""")]
    public async Task A_call_outside_the_folder_that_holds_half_a_surrogate_pair_is_still_a_breach(string name, string input)
    {
        _fixture.Host.Decision = new PermissionAllowed();
        _fixture.EnqueueBridged(CallAndResult(name, input, isError: false));

        List<ProviderEvent> events = await _fixture.RunAsync(_fixture.ToolRequest());

        events.OfType<ToolCallStarted>().ShouldHaveSingleItem().Verdict.ShouldBe(ToolVerdict.OutsideFolder);
        events[^1].ShouldBe(new TurnFailed(RunErrorKind.RuntimeIncompatible, Retryable: false, RetryAfter: null, "policy_breach"));
    }

    /// <summary>A turn of one call and its result, between a recorded init and a recorded end.</summary>
    private static string[] CallAndResult(string name, string input, bool isError)
    {
        string call = """{"type":"assistant","message":{"model":"m","content":[{"type":"tool_use","id":"t1","name":"NAME","input":INPUT}]}}"""
            .Replace("NAME", name, StringComparison.Ordinal).Replace("INPUT", input, StringComparison.Ordinal);
        string result = """{"type":"user","message":{"role":"user","content":[{"type":"tool_result","tool_use_id":"t1","is_error":ERROR,"content":"ok"}]}}"""
            .Replace("ERROR", isError ? "true" : "false", StringComparison.Ordinal);
        string[] recorded = Recorded.Lines("tools");
        return [recorded[0], call, result, recorded[^1]];
    }

    /// <summary>Y-4: the claimed bridge's connection ended; the turn fails at once.</summary>
    [Fact]
    public async Task A_lost_bridge_fails_the_turn_as_bridge_lost()
    {
        FakeChildProcess process = _fixture.EnqueueBridged(UpToTheFirstCall("bash-ask-every-call"));
        process.ExitsWhenInputCloses = false;
        TaskCompletionSource<PermissionDecision> never = new();
        TaskCompletionSource asked = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _fixture.Host.Decide = (_, _) =>
        {
            asked.TrySetResult();
            return never.Task;
        };
        Task<List<ProviderEvent>> turn = _fixture.RunAsync(_fixture.ToolRequest());
        await asked.Task.WaitAsync(TimeSpan.FromSeconds(20), Token);

        _fixture.Hub.Runs[^1].LoseBridge();

        List<ProviderEvent> events = await turn.WaitAsync(TimeSpan.FromSeconds(20), Token);
        events[^1].ShouldBe(new TurnFailed(RunErrorKind.RuntimeIncompatible, Retryable: false, RetryAfter: null, "bridge_lost"));
        process.WasKilled.ShouldBeTrue();
    }

    /// <summary>Section 3.4: init with the bridge connected but no verified claim of the run: whatever answers is not Saffron's.</summary>
    [Fact]
    public async Task An_init_with_no_verified_claim_fails_the_turn_as_bridge_unverified()
    {
        FakeChildProcess process = _fixture.EnqueueBridged(Recorded.Lines("bash-ask-every-call"), claim: false, ask: false);
        Task<List<ProviderEvent>> turn = _fixture.RunAsync(_fixture.ToolRequest());

        // The init is read and checked (4003) before the claim is waited for, until the connect deadline fixed at the
        // spawn: past that deadline the wait ends at once, whenever its timer is armed.
        await _fixture.Log.LoggedAsync(4003, TimeSpan.FromSeconds(20), Token);
        _fixture.Time.Advance(TurnTimeouts.Default.Connect);

        List<ProviderEvent> events = await turn.WaitAsync(TimeSpan.FromSeconds(20), Token);
        events.ShouldBe([new TurnFailed(RunErrorKind.RuntimeNotTrusted, Retryable: false, RetryAfter: null, "bridge_unverified")]);
        _fixture.Host.Requests.ShouldBeEmpty();
    }

    /// <summary>X2b-A3 with X2b-I2: a hub that cannot listen hands out a run already refused; nothing is started for it.</summary>
    [Fact]
    public async Task A_run_the_hub_refused_at_open_starts_nothing_and_fails_as_bridge_unavailable()
    {
        _fixture.Host.OpenOn = new UnavailableBridgeHub(HubRefusals.InUse);
        _fixture.EnqueueBridged(Recorded.Lines("bash-ask-every-call"));

        List<ProviderEvent> events = await _fixture.RunAsync(_fixture.ToolRequest());

        events.ShouldBe([new TurnFailed(RunErrorKind.RuntimeNotTrusted, Retryable: false, RetryAfter: null, "bridge_unavailable")]);
        _fixture.Launcher.Starts.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_bridge_file_that_is_not_the_one_the_build_recorded_starts_nothing()
    {
        _fixture.Hashes[AdapterFixture.BridgeExecutable] = new string('0', 64);
        _fixture.EnqueueBridged(Recorded.Lines("bash-ask-every-call"));

        List<ProviderEvent> events = await _fixture.RunAsync(_fixture.ToolRequest());

        events.ShouldBe([new TurnFailed(RunErrorKind.RuntimeNotTrusted, Retryable: false, RetryAfter: null, "bridge_changed")]);
        _fixture.Launcher.Starts.ShouldBeEmpty();
        _fixture.Hub.Runs.ShouldBeEmpty();
    }

    [Fact]
    public async Task With_no_bridge_configured_a_turn_with_tools_starts_nothing()
    {
        _fixture.Options = _fixture.Options with { Bridge = null };

        List<ProviderEvent> events = await _fixture.RunAsync(_fixture.ToolRequest());

        events.ShouldBe([new TurnFailed(RunErrorKind.RuntimeNotTrusted, Retryable: false, RetryAfter: null, "bridge_unavailable")]);
        _fixture.Launcher.Starts.ShouldBeEmpty();
    }

    /// <summary>R-024, AC-10: the image the kernel runs is hashed after the spawn; a different one is killed before it is given the message.</summary>
    [Fact]
    public async Task A_running_image_that_differs_from_the_pin_is_killed_before_the_message()
    {
        _fixture.RunningImage = [.. AdapterFixture.ElfStart, .. "swapped in"u8];
        FakeChildProcess process = _fixture.EnqueueBridged(Recorded.Lines("bash-ask-every-call"));

        List<ProviderEvent> events = await _fixture.RunAsync(_fixture.ToolRequest());

        events.ShouldBe([new TurnFailed(RunErrorKind.RuntimeNotTrusted, Retryable: false, RetryAfter: null, "runtime_changed")]);
        process.WasKilled.ShouldBeTrue();
        process.Input.ShouldBeEmpty();
        _fixture.Host.Marks.ShouldHaveSingleItem();
        _fixture.Host.Forgotten.ShouldBe([new RunId("run-1")]);
        _fixture.Log.Lines.ShouldContain(line => line.Contains("4019 Information Running image hashed: runtime_changed", StringComparison.Ordinal));
    }

    /// <summary>Section 3.5 and 7.4: the tree is recorded before the message, the hub told the parent, and at the end the group is killed and the record forgotten.</summary>
    [Fact]
    public async Task The_tree_is_recorded_before_the_message_and_killed_and_forgotten_at_the_end()
    {
        FakeChildProcess process = _fixture.EnqueueBridged(Recorded.Lines("bash-denied"));
        _fixture.Host.Decision = new PermissionDenied("no");

        List<ProviderEvent> events = await _fixture.RunAsync(_fixture.ToolRequest());

        ProcessMark mark = _fixture.Host.Marks.ShouldHaveSingleItem();
        mark.ShouldBe(new ProcessMark(new RunId("run-1"), process.Id, process.Id, 7_700, "boot-0001"));
        _fixture.Hub.Runs.ShouldHaveSingleItem().ExpectedParent.ShouldBe(process.Id);
        _fixture.Hub.Runs[0].IsRevoked.ShouldBeTrue();
        _fixture.Processes.Kills.ShouldContain("group:" + process.Id);
        _fixture.Host.Forgotten.ShouldBe([new RunId("run-1")]);
        events[^1].ShouldBe(new TurnCompleted());
    }

    /// <summary>Y-3: a command leads its own session; stopping kills the CLI's group, that session and the command itself.</summary>
    [Fact]
    public async Task Stopping_kills_the_group_and_every_session_a_descendant_leads()
    {
        FakeChildProcess process = _fixture.EnqueueBridged(UpToTheFirstCall("bash-ask-every-call"));
        process.ExitsWhenInputCloses = false;
        TaskCompletionSource asked = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _fixture.Host.Decide = async (_, cancellation) =>
        {
            asked.TrySetResult();

            // Held until the stop cancels it: a wait that never ends by itself, not a pause.
            await new TaskCompletionSource().Task.WaitAsync(cancellation);
            return new PermissionAllowed();
        };
        using CancellationTokenSource stop = new();
        Task turn = Task.Run(
            async () =>
            {
                await foreach (ProviderEvent _ in _fixture.Provider.StreamAsync(_fixture.ToolRequest(), _fixture.Host, stop.Token))
                {
                }
            },
            Token);
        await asked.Task.WaitAsync(TimeSpan.FromSeconds(20), Token);
        int cli = process.Id;
        _fixture.Processes.Add(new ProcessFacts(cli + 1, cli, cli + 1, cli + 1, AdapterFixture.User, 7_800));
        _fixture.Processes.Add(new ProcessFacts(cli + 2, cli + 1, cli + 1, cli + 1, AdapterFixture.User, 7_801));

        await stop.CancelAsync();

        // The interrupt and exit waits run on the fixture's clock. Each deadline is fixed before the act the test sees
        // (the interrupt written, the input closed), so moving the clock past it ends that wait whenever its timer is armed.
        await process.Interrupted.WaitAsync(TimeSpan.FromSeconds(20), Token);
        _fixture.Time.Advance(_fixture.Options.InterruptWait);
        await process.InputClosed.WaitAsync(TimeSpan.FromSeconds(20), Token);
        _fixture.Time.Advance(_fixture.Options.ExitWait);

        await Should.ThrowAsync<OperationCanceledException>(() => turn.WaitAsync(TimeSpan.FromSeconds(20), Token));

        _fixture.Processes.Kills.ShouldContain("group:" + cli);
        _fixture.Processes.Kills.ShouldContain("group:" + (cli + 1));
        _fixture.Processes.IsAlive(cli + 2).ShouldBeFalse();
        _fixture.Processes.IsAlive(cli).ShouldBeFalse();
    }

    [Fact]
    public async Task A_control_request_from_the_cli_ends_the_turn()
    {
        string[] lines = Recorded.Lines("bash-ask-every-call");
        string control = """{"type":"control_request","request_id":"r1","request":{"subtype":"can_use_tool","tool_name":"Bash"}}""";
        _fixture.EnqueueBridged([lines[0], control, .. lines[1..]]);

        List<ProviderEvent> events = await _fixture.RunAsync(_fixture.ToolRequest());

        events[^1].ShouldBe(new TurnFailed(RunErrorKind.RuntimeIncompatible, Retryable: false, RetryAfter: null, "stream_unexpected_control"));
        _fixture.Log.Lines.ShouldContain(line => line.Contains("Unexpected control request from the CLI: can_use_tool", StringComparison.Ordinal));
    }

    /// <summary>
    /// AC-5: while a request waits there is no idle or tool timer at all, for a day; the ceiling then runs from the allow.
    /// Every step waits on a definite signal: the test reads the stream itself and makes the CLI's call itself, so the
    /// order is fixed (CI runs 47789864042 and 47792803214 failed on a timer armed before the request, fired after it).
    /// </summary>
    [Fact]
    public async Task A_pending_request_suspends_idle_and_the_tool_ceiling_and_the_ceiling_runs_from_the_allow()
    {
        string[] script = UpToTheFirstCall("bash-ask-every-call");
        FakeChildProcess process = _fixture.EnqueueBridged(script, ask: false);
        process.ExitsWhenInputCloses = false;
        TaskCompletionSource<PermissionDecision> answer = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource asked = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _fixture.Host.Decide = (_, _) =>
        {
            asked.TrySetResult();
            return answer.Task;
        };
        TimeSpan ceiling = TurnTimeouts.Default.ToolCeiling;
        long openedAt = _fixture.Time.GetTimestamp();
        IAsyncEnumerator<ProviderEvent> stream = _fixture.Provider.StreamAsync(_fixture.ToolRequest(), _fixture.Host, Token).GetAsyncEnumerator(Token);
        Task<List<ProviderEvent>>? turn = null;
        try
        {
            List<ProviderEvent> events = [];
            while (events.LastOrDefault() is not ToolCallStarted && await stream.MoveNextAsync())
            {
                events.Add(stream.Current);
            }

            // The call is open and the CLI has not asked yet: the loop waits for the ceiling counted from the open.
            turn = RestAsync(stream, events);
            await _fixture.Time.ArmedAtAsync(openedAt + Core.Timing.Deadline.Ticks(_fixture.Time, ceiling), Token).WaitAsync(TimeSpan.FromSeconds(20), Token);
            (string tool, string arguments, string? meta) = AdapterFixture.BridgeCalls(script[^1]).ShouldHaveSingleItem();
            Task<BridgeReply> reply = _fixture.Hub.Runs[^1].CallAsync(tool, arguments, meta, CancellationToken.None);
            await asked.Task.WaitAsync(TimeSpan.FromSeconds(20), Token);

            // At once: that timer fires now, as the loop may still be on its way to see the request.
            _fixture.Time.Advance(TimeSpan.FromHours(24));
            long allowedAt = _fixture.Time.GetTimestamp();
            answer.SetResult(new PermissionAllowed());

            // A turn that ended first (a stale timer taken as the ceiling) is shown by its last event, not a timeout.
            if (await Task.WhenAny(reply, turn).WaitAsync(TimeSpan.FromSeconds(20), Token) == turn)
            {
                (await turn)[^1].ShouldBeOfType<ToolCallStarted>("the turn ended before the CLI was answered");
            }

            (await reply).Text.ShouldBe("{\"behavior\":\"allow\"}");
            await _fixture.Time.ArmedAtAsync(allowedAt + Core.Timing.Deadline.Ticks(_fixture.Time, ceiling), Token).WaitAsync(TimeSpan.FromSeconds(20), Token);
            turn.IsCompleted.ShouldBeFalse();
            _fixture.Time.Advance(ceiling);

            events = await turn.WaitAsync(TimeSpan.FromSeconds(20), Token);
            events[^1].ShouldBe(new TurnFailed(RunErrorKind.TimedOut, Retryable: true, RetryAfter: null, "tool_timeout"));
        }
        finally
        {
            // An enumerator disposed while the turn still reads it throws NotSupportedException over the real failure.
            if (turn is null || turn.IsCompleted)
            {
                await stream.DisposeAsync();
            }
        }
    }

    public static TheoryData<string, string> LongWaits()
    {
        TheoryData<string, string> data = [];
        foreach (string answeredBy in (string[])["allow", "deny", "agent allows", "agent refuses"])
        {
            foreach (string shape in (string[])["alone", "one in line", "one allowed before"])
            {
                data.Add(answeredBy, shape);
            }
        }

        return data;
    }

    /// <summary>
    /// Feature 0049, AC-2: a call waits far past the ceiling for its answer, and the turn goes on after it: the call alone, its
    /// result ten minutes late; with a second still in line, which Core has not seen, and which then runs; and with another allowed
    /// before the wait and still open. The approving agent answers through a call of its own to the same provider while the request
    /// is open, as Core has it do.
    /// </summary>
    [Theory]
    [MemberData(nameof(LongWaits))]
    public async Task A_turn_goes_on_after_a_wait_longer_than_the_ceiling(string answeredBy, string shape)
    {
        string[] recorded = Recorded.Lines("tools");
        string calling = shape == "alone" ? Runs("t1") : Runs("t1", "t2");
        (string Tool, string Arguments, string? Meta)[] calls = [.. AdapterFixture.BridgeCalls(calling)];
        FakeChildProcess process = _fixture.EnqueueBridged([recorded[0], calling], ask: false);
        TaskCompletionSource asked = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource answer = new(TaskCreationOptions.RunContinuationsAsynchronously);
        bool allows = answeredBy is "allow" or "agent allows";
        _fixture.Host.Decide = async (request, _) =>
        {
            if (request.CallId != "t1")
            {
                return new PermissionAllowed();
            }

            asked.TrySetResult();
            await answer.Task;
            if (answeredBy.StartsWith("agent", StringComparison.Ordinal))
            {
                (await AskApprovingAgentAsync()).ShouldNotBeNull();
            }

            return allows ? new PermissionAllowed() : new PermissionDenied("no");
        };
        long ceiling = Core.Timing.Deadline.Ticks(_fixture.Time, TurnTimeouts.Default.ToolCeiling);
        Task<List<ProviderEvent>> turn = _fixture.RunAsync(_fixture.ToolRequest());
        await _fixture.Time.ArmedAtAsync(ceiling, Token).WaitAsync(TimeSpan.FromSeconds(20), Token);
        if (shape == "one allowed before")
        {
            await CallAsync(calls[1]);
        }

        Task<BridgeReply> first = CallAsync(calls[0]);
        await asked.Task.WaitAsync(TimeSpan.FromSeconds(20), Token);
        _fixture.Time.Advance(5 * TurnTimeouts.Default.ToolCeiling);
        long answeredAt = _fixture.Time.GetTimestamp();

        answer.SetResult();

        await GoesOnAsync(answeredAt + ceiling);
        await first;
        _fixture.Time.Advance(TimeSpan.FromMinutes(10));
        process.Emit(ResultOf("t1", isError: !allows));
        if (shape == "one in line")
        {
            (await CallAsync(calls[1])).Text.ShouldNotBe(PermissionTool.UndecidedCode);
        }

        if (shape != "alone")
        {
            process.Emit(ResultOf("t2", isError: false));
        }

        process.Emit(recorded[^1]);

        List<ProviderEvent> events = await turn.WaitAsync(TimeSpan.FromSeconds(20), Token);
        events[^1].ShouldBe(new TurnCompleted());
        events.OfType<ToolResult>().First().Outcome.ShouldBe(allows ? ToolOutcome.Succeeded : ToolOutcome.Denied);
        events.OfType<ToolResult>().Skip(1).ShouldAllBe(result => result.Outcome == ToolOutcome.Succeeded);
        _fixture.Host.Commands.Count.ShouldBe(calls.Length);
    }

    /// <summary>AC-3: a call in line that is never handed over, once the one before it has ended: its time goes on from there and still ends the turn.</summary>
    [Fact]
    public async Task A_call_in_line_that_is_never_handed_over_ends_the_turn_at_the_ceiling()
    {
        string calling = Runs("t1", "t2");
        FakeChildProcess process = _fixture.EnqueueBridged([Recorded.Lines("tools")[0], calling], ask: false);
        process.ExitsWhenInputCloses = false;
        long ceiling = Core.Timing.Deadline.Ticks(_fixture.Time, TurnTimeouts.Default.ToolCeiling);
        Task<List<ProviderEvent>> turn = _fixture.RunAsync(_fixture.ToolRequest());
        await _fixture.Time.ArmedAtAsync(ceiling, Token).WaitAsync(TimeSpan.FromSeconds(20), Token);
        await CallAsync(AdapterFixture.BridgeCalls(calling).First());

        // The first runs for ten minutes after it was allowed: the second's time does not count.
        _fixture.Time.Advance(TimeSpan.FromMinutes(10));
        long endedAt = _fixture.Time.GetTimestamp();
        process.Emit(ResultOf("t1", isError: false));
        await GoesOnAsync(endedAt + ceiling);
        _fixture.Time.Advance(TurnTimeouts.Default.ToolCeiling);

        (await turn.WaitAsync(TimeSpan.FromSeconds(20), Token))[^1].ShouldBe(new TurnFailed(RunErrorKind.TimedOut, Retryable: true, RetryAfter: null, "tool_timeout"));
    }

    private Task<BridgeReply> CallAsync((string Tool, string Arguments, string? Meta) call) => _fixture.Hub.Runs[^1].CallAsync(call.Tool, call.Arguments, call.Meta, CancellationToken.None);

    /// <summary>The loop waits for a line until <paramref name="deadline"/>; a turn that ended instead says so with log 4016, the ceiling reached.</summary>
    private async Task GoesOnAsync(long deadline)
    {
        Task armed = _fixture.Time.ArmedAtAsync(deadline, Token);
        await Task.WhenAny(armed, _fixture.Log.LoggedAsync(4016, TimeSpan.FromSeconds(20), Token)).WaitAsync(TimeSpan.FromSeconds(20), Token);
        _fixture.Log.Lines.ShouldNotContain(line => line.StartsWith("4016 ", StringComparison.Ordinal), "the turn ended where it should have gone on");
        await armed;
    }

    /// <summary>The approving agent's own call, as Core makes it while the thread's turn waits.</summary>
    private Task<CheckReply?> AskApprovingAgentAsync()
    {
        _fixture.Launcher.EnqueueFor(start =>
        {
            List<string> arguments = [.. start.Arguments];
            string session = arguments[arguments.IndexOf("--session-id") + 1];
            return [Recorded.Init(session, start.WorkingDirectory), .. Recorded.Lines("completed", session, start.WorkingDirectory)];
        });
        CheckRequest check = new()
        {
            Instructions = "Decide.",
            Message = "May this command run once?",
            WorkingDirectory = Path.Combine(_fixture.Root, "scratch", "check-key"),
            ProviderStateDirectory = Path.Combine(_fixture.Root, "provider", "claude", "threads", "check-key"),
            Credential = ClaudeCredentialScheme.Token,
            Runtime = _fixture.Pin(),
        };
        return ((IProvider)_fixture.Provider).CheckAsync(check, new StubTurnHost(), Token);
    }

    /// <summary>One message that calls Saffron's command tool once for each id: the CLI asks for one after the other.</summary>
    private static string Runs(params string[] ids) =>
        """{"type":"assistant","message":{"model":"m","content":[CALLS]}}""".Replace(
            "CALLS",
            string.Join(',', ids.Select(id => $$$"""{"type":"tool_use","id":"{{{id}}}","name":"{{{SpawnContract.RunTool}}}","input":{"command":"ls"}}""")),
            StringComparison.Ordinal);

    private static string ResultOf(string id, bool isError) =>
        """{"type":"user","message":{"role":"user","content":[{"type":"tool_result","tool_use_id":"ID","is_error":ERROR,"content":"ok"}]}}"""
            .Replace("ID", id, StringComparison.Ordinal).Replace("ERROR", isError ? "true" : "false", StringComparison.Ordinal);

    private static async Task<List<ProviderEvent>> RestAsync(IAsyncEnumerator<ProviderEvent> stream, List<ProviderEvent> events)
    {
        while (await stream.MoveNextAsync())
        {
            events.Add(stream.Current);
        }

        return events;
    }

    [Fact]
    public async Task A_text_only_turn_records_no_tree_and_opens_no_run()
    {
        _fixture.Launcher.Enqueue(Recorded.Turn("completed"));

        await _fixture.RunAsync();

        _fixture.Host.Marks.ShouldBeEmpty();
        _fixture.Hub.Runs.ShouldBeEmpty();
        _fixture.Launcher.Starts.ShouldHaveSingleItem().OwnSession.ShouldBeFalse();
    }

    /// <summary>
    /// Infosec of 360bd11 (L): a CLI that keeps writing after the bridge is lost never leaves a read pending; the loss
    /// still ends the turn before the next line is taken.
    /// </summary>
    [Fact]
    public async Task A_lost_bridge_ends_the_turn_though_every_line_is_already_waiting()
    {
        FakeChildProcess process = new();
        foreach (string line in Recorded.Turn("completed"))
        {
            process.Emit(AdapterFixture.WithBridge(line));
        }

        _fixture.Launcher.EnqueueProcess(process);
        _fixture.Host.OpenOn = new ClaimedThenLostHub(_fixture.Hub);

        List<ProviderEvent> events = await _fixture.RunAsync(_fixture.ToolRequest());

        events.ShouldBe([new TurnFailed(RunErrorKind.RuntimeIncompatible, Retryable: false, RetryAfter: null, "bridge_lost")]);
    }

    /// <summary>Opens on the fake hub, then plays a bridge that claimed the run and was lost before the CLI wrote a line.</summary>
    private sealed class ClaimedThenLostHub(FakeBridgeHub hub) : IBridgeHub
    {
        public BridgeRun Open(RunId run, IBridgeHandler handler, IReadOnlyList<OfferedTool>? tools = null)
        {
            FakeBridgeRun opened = (FakeBridgeRun)hub.Open(run, handler, tools);
            opened.Claim();
            opened.LoseBridge();
            return opened;
        }
    }
}
