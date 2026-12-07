using System.Text.Json;
using System.Text.Json.Nodes;
using Saffron.Contracts.Threads;
using Saffron.Core.Providers;
using Shouldly;
using Xunit;

namespace Saffron.Providers.ClaudeCode.Tests;

/// <summary>
/// Feature 0008, section 4 (spawn contract 11): a turn with a schema passes <c>--json-schema</c>, expects the CLI's own
/// StructuredOutput tool in <c>init</c>, and reports the result's <c>structured_output</c> (AC-6). The fixture is a turn
/// recorded on CLI 2.1.337 under the text-only contract with a schema (V3b-1).
/// </summary>
public sealed class StructuredOutputTests : IDisposable
{
    private const string Schema = """{"type":"object","properties":{"summary":{"type":"string"}},"required":["summary"],"additionalProperties":false}""";

    private const string Returned = """{"summary":"Hello there, friendly assistant here, ready."}""";

    private readonly AdapterFixture _fixture = new();

    public void Dispose() => _fixture.Dispose();

    private static TurnRequest WithSchema(TurnRequest request) => request with { OutputSchema = Schema };

    [Fact]
    public async Task A_turn_with_a_schema_reports_the_returned_json_and_no_tool_call()
    {
        _fixture.Launcher.Enqueue([WithTools(Recorded.Init(), [SpawnContract.StructuredOutputTool]), .. Recorded.Lines("structured-output")]);

        List<ProviderEvent> events = await _fixture.RunAsync(WithSchema(_fixture.Request()));

        events.OfType<ToolCallStarted>().ShouldBeEmpty();
        events.OfType<ToolResult>().ShouldBeEmpty();
        events.OfType<MessageCompleted>().ShouldHaveSingleItem().Text.ShouldBeEmpty();
        events.OfType<OutputReturned>().ShouldHaveSingleItem().Json.ShouldBe(Returned);
        events[^2].ShouldBeOfType<OutputReturned>();
        events[^1].ShouldBe(new TurnCompleted());
        _fixture.Log.Lines.ShouldNotContain(line => line.Contains("Hello there", StringComparison.Ordinal));
    }

    [Fact]
    public async Task The_text_only_contract_with_a_schema_passes_it_and_allows_the_tool_by_name()
    {
        _fixture.Launcher.Enqueue([WithTools(Recorded.Init(), [SpawnContract.StructuredOutputTool]), .. Recorded.Lines("structured-output")]);

        await _fixture.RunAsync(WithSchema(_fixture.Request()));

        List<string> arguments = [.. _fixture.Launcher.Starts.Single().Arguments];
        arguments[arguments.IndexOf("--json-schema") + 1].ShouldBe(Schema);
        arguments[arguments.IndexOf("--settings") + 1].ShouldBe(SpawnContract.StructuredPolicySettings);
        Allowed(SpawnContract.StructuredPolicySettings).ShouldBe(["Edit(*)", "Write(*)", "StructuredOutput"]);
        Allowed(SpawnContract.PolicySettings).ShouldBe(["Edit(*)", "Write(*)"]);
    }

    [Fact]
    public void A_resumed_turn_passes_the_schema_again_and_a_turn_without_one_never_does()
    {
        List<string> resumed = SpawnContract.Arguments("sonnet", new ResumeSession(Recorded.Session), [], outputSchema: Schema);
        List<string> plain = SpawnContract.Arguments("sonnet", new ResumeSession(Recorded.Session), []);

        resumed.ShouldContain("--json-schema");
        resumed[resumed.IndexOf("--settings") + 1].ShouldBe(SpawnContract.StructuredPolicySettings);
        plain.ShouldNotContain("--json-schema");
        plain[plain.IndexOf("--settings") + 1].ShouldBe(SpawnContract.PolicySettings);
    }

    [Fact]
    public void The_bridged_policy_allows_the_tool_only_with_a_schema_and_init_expects_it_only_then()
    {
        PolicyPaths paths = new(AdapterFixture.DataDirectory, "/home/someone/.claude", Recorded.WorkingDirectory);

        Allowed(SpawnContract.Policy(paths, SpawnContract.GrantedTools, structuredOutput: true)).ShouldContain(SpawnContract.StructuredOutputTool);
        Allowed(SpawnContract.Policy(paths, SpawnContract.GrantedTools)).ShouldNotContain(SpawnContract.StructuredOutputTool);
        SpawnContract.CliToolsFor(["Read"], structuredOutput: true).ShouldBe(["Read", SpawnContract.StructuredOutputTool]);
        SpawnContract.CliToolsFor([], structuredOutput: true).ShouldBe([SpawnContract.StructuredOutputTool]);
        SpawnContract.CliToolsFor(["Read"]).ShouldBe(["Read"]);
    }

    [Fact]
    public async Task A_turn_with_a_schema_whose_init_lacks_the_tool_is_refused()
    {
        _fixture.Launcher.Enqueue([Recorded.Init(), .. Recorded.Lines("structured-output")]);

        List<ProviderEvent> events = await _fixture.RunAsync(WithSchema(_fixture.Request()));

        events.ShouldBe([new TurnFailed(RunErrorKind.RuntimeIncompatible, Retryable: false, RetryAfter: null, "init_tools")]);
    }

    [Fact]
    public async Task A_turn_without_a_schema_whose_init_lists_the_tool_is_refused()
    {
        _fixture.Launcher.Enqueue([WithTools(Recorded.Init(), [SpawnContract.StructuredOutputTool]), .. Recorded.Lines("structured-output")]);

        List<ProviderEvent> events = await _fixture.RunAsync(_fixture.Request());

        events.ShouldBe([new TurnFailed(RunErrorKind.RuntimeIncompatible, Retryable: false, RetryAfter: null, "init_tools")]);
    }

    [Fact]
    public async Task A_bridged_turn_with_a_schema_never_calls_the_tool_a_breach_or_an_unasked_success()
    {
        string init = WithTools(AdapterFixture.WithBridge(Recorded.Init()), [.. SpawnContract.CliTools, SpawnContract.StructuredOutputTool]);
        // The real CLI allows the tool by name and never asks the hub (V3b-2, checked live); this one does not ask either.
        FakeChildProcess process = _fixture.EnqueueBridged([init, .. Recorded.Lines("structured-output")], ask: false, asBridged: false);

        List<ProviderEvent> events = await _fixture.RunAsync(WithSchema(_fixture.ToolRequest()));

        events.OfType<OutputReturned>().ShouldHaveSingleItem().Json.ShouldBe(Returned);
        events[^1].ShouldBe(new TurnCompleted());
        events.OfType<ToolCallStarted>().ShouldBeEmpty();
        events.OfType<SessionLost>().ShouldBeEmpty();
        process.WasKilled.ShouldBeFalse();
    }

    [Fact]
    public async Task Without_a_schema_a_structured_output_call_that_runs_is_a_breach()
    {
        // Infosec review of 3b, L-5: the skip holds only with a schema; otherwise the call is not granted.
        _fixture.Launcher.Enqueue([Recorded.Init(), .. Recorded.Lines("structured-output")]);

        List<ProviderEvent> events = await _fixture.RunAsync(_fixture.Request());

        events.OfType<ToolCallStarted>().ShouldHaveSingleItem().Verdict.ShouldNotBe(ToolVerdict.Allowed);
        events.OfType<SessionLost>().ShouldHaveSingleItem();
        events[^1].ShouldBeOfType<TurnFailed>().Kind.ShouldBe(RunErrorKind.RuntimeIncompatible);
    }

    [Fact]
    public async Task A_structured_output_result_with_no_call_is_unmatched()
    {
        string[] lines = [.. Recorded.Lines("structured-output").Where(line => !line.StartsWith("""{"type":"assistant""", StringComparison.Ordinal))];
        _fixture.Launcher.Enqueue([WithTools(Recorded.Init(), [SpawnContract.StructuredOutputTool]), .. lines]);

        List<ProviderEvent> events = await _fixture.RunAsync(WithSchema(_fixture.Request()));

        events[^1].ShouldBe(new TurnFailed(RunErrorKind.RuntimeIncompatible, Retryable: false, RetryAfter: null, "tool_result_unmatched"));
        events.OfType<OutputReturned>().ShouldBeEmpty();
    }

    [Fact]
    public async Task A_call_id_seen_twice_fails_the_turn_before_any_result_is_matched()
    {
        // Infosec review of 3b, L-1: a Read and a StructuredOutput sharing an id would let the Read's result be dropped unchecked.
        string[] lines = [.. Recorded.Lines("structured-output").Select(line => line.StartsWith("""{"type":"assistant""", StringComparison.Ordinal) ? WithReadFirst(line) : line)];
        _fixture.Launcher.Enqueue([WithTools(Recorded.Init(), [SpawnContract.StructuredOutputTool]), .. lines]);

        List<ProviderEvent> events = await _fixture.RunAsync(WithSchema(_fixture.Request()));

        events[^1].ShouldBe(new TurnFailed(RunErrorKind.RuntimeIncompatible, Retryable: false, RetryAfter: null, "tool_use_duplicate"));
        events.OfType<OutputReturned>().ShouldBeEmpty();
    }

    [Fact]
    public async Task Arguments_too_long_to_start_are_not_a_missing_cli()
    {
        // Infosec review of 3b, M-1: E2BIG is not the CLI gone or changed.
        _fixture.Launcher.OnStart = _ => throw new System.ComponentModel.Win32Exception(7, "Argument list too long");

        List<ProviderEvent> events = await _fixture.RunAsync(WithSchema(_fixture.Request()));

        events.ShouldBe([new TurnFailed(RunErrorKind.RuntimeIncompatible, Retryable: false, RetryAfter: null, "arguments_too_long")]);
    }

    [Fact]
    public async Task A_command_line_too_long_for_windows_is_not_a_missing_cli()
    {
        // Review 0001, 3b m3: CreateProcess refuses a command line over 32,767 characters with ERROR_FILENAME_EXCED_RANGE (206);
        // a schema near the 64 KiB cap passes that on Windows. Thrown here as the launcher would there.
        _fixture.Launcher.OnStart = _ => throw new System.ComponentModel.Win32Exception(206, "The filename or extension is too long.");

        List<ProviderEvent> events = await _fixture.RunAsync(WithSchema(_fixture.Request()));

        events.ShouldBe([new TurnFailed(RunErrorKind.RuntimeIncompatible, Retryable: false, RetryAfter: null, "arguments_too_long")]);
    }

    private static string WithReadFirst(string assistant)
    {
        JsonObject line = JsonNode.Parse(assistant)!.AsObject();
        JsonArray content = line["message"]!["content"]!.AsArray();
        JsonObject read = content[0]!.DeepClone().AsObject();
        read["name"] = "Read";
        read["input"] = new JsonObject { ["file_path"] = "notes.md" };
        content.Insert(0, read);
        return line.ToJsonString();
    }

    private static string WithTools(string init, IReadOnlyList<string> tools)
    {
        JsonObject line = JsonNode.Parse(init)!.AsObject();
        line["tools"] = new JsonArray([.. tools.Select(tool => (JsonNode)JsonValue.Create(tool)!)]);
        return line.ToJsonString();
    }

    private static List<string> Allowed(string policy)
    {
        using JsonDocument document = JsonDocument.Parse(policy);
        return [.. document.RootElement.GetProperty("permissions").GetProperty("allow").EnumerateArray().Select(entry => entry.GetString()!)];
    }
}
