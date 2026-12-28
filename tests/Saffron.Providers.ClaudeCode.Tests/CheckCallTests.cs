using System.Text.Json;
using Saffron.Contracts.Threads;
using Saffron.Core.Providers;
using Saffron.Core.Secrets;
using Saffron.Providers.ClaudeCode.Processes;
using Shouldly;
using Xunit;

namespace Saffron.Providers.ClaudeCode.Tests;

/// <summary>
/// Feature 0046, AC-9, AC-10 and AC-21 (ADR 0086, point 4): the checker's call is the title call's contract with Saffron's instructions as
/// the whole system prompt. It hands back one message, the model the CLI names, the tokens and the time; anything else is a code. Checked as
/// data against a fake process, never a live call.
/// </summary>
public sealed class CheckCallTests : IDisposable
{
    private const string Instructions = "Decide.\nReply with JSON.";

    private readonly AdapterFixture _fixture = new();

    public void Dispose() => _fixture.Dispose();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private string Folder => Path.Combine(_fixture.Root, "scratch", "check-key");

    private string State => Path.Combine(_fixture.Root, "provider", "claude", "threads", "check-key");

    private CheckRequest Request() => new()
    {
        Instructions = Instructions,
        Message = "May this command run once?",
        WorkingDirectory = Folder,
        ProviderStateDirectory = State,
        Credential = ClaudeCredentialScheme.Token,
        Runtime = _fixture.Pin(),
    };

    private void AnswersWith(Func<string[], IEnumerable<string>>? change = null, string recording = "completed") =>
        _fixture.Launcher.EnqueueFor(start =>
        {
            string session = SessionOf(start);
            string[] lines = Recorded.Lines(recording, session, start.WorkingDirectory);
            return [Recorded.Init(session, start.WorkingDirectory), .. change is null ? lines : change(lines)];
        });

    private static string SessionOf(ProcessStart start)
    {
        List<string> arguments = [.. start.Arguments];
        return arguments[arguments.IndexOf("--session-id") + 1];
    }

    private Task<CheckReply?> CallAsync(CheckRequest? request = null, ITurnHost? host = null) =>
        ((IProvider)_fixture.Provider).CheckAsync(request ?? Request(), host ?? _fixture.Host, Token);

    [Fact]
    public async Task The_arguments_are_the_title_calls_with_the_instructions_as_the_system_prompt()
    {
        AnswersWith();

        await CallAsync();

        ProcessStart start = _fixture.Launcher.Starts.ShouldHaveSingleItem();
        start.FileName.ShouldBe(AdapterFixture.Executable);
        start.Arguments.ShouldBe(
        [
            "-p", "--verbose",
            "--input-format", "stream-json", "--output-format", "stream-json", "--include-partial-messages",
            "--setting-sources", "",
            "--strict-mcp-config",
            "--disable-slash-commands",
            "--tools", "",
            "--permission-prompts", "none",
            "--settings", SpawnContractTests.Policy,
            "--system-prompt", Instructions,
            "--no-session-persistence",
            "--model", "haiku",
            "--session-id", SessionOf(start),
        ]);
    }

    /// <summary>AC-9: a check says how large a model it wants, and the adapter names it. Left out, it is the small one, which a title always is.</summary>
    [Theory]
    [InlineData(ModelSize.Small, "haiku")]
    [InlineData(ModelSize.Medium, "sonnet")]
    [InlineData(ModelSize.Large, "opus")]
    public async Task The_size_a_check_asks_for_is_a_model_of_the_adapters(ModelSize size, string alias)
    {
        Request().Size.ShouldBe(ModelSize.Small);
        AnswersWith();

        await CallAsync(Request() with { Size = size });

        List<string> arguments = [.. _fixture.Launcher.Starts.ShouldHaveSingleItem().Arguments];
        arguments[arguments.IndexOf("--model") + 1].ShouldBe(alias);
        ClaudeCodeProvider.AliasOf(size).ShouldBe(alias);
        (await _fixture.Provider.ModelsAsync(Token)).ShouldContain(model => model.Alias == alias);
    }

    [Fact]
    public async Task There_is_no_bridge_no_tool_and_no_project()
    {
        AnswersWith();

        await CallAsync();

        ProcessStart start = _fixture.Launcher.Starts.ShouldHaveSingleItem();
        foreach (string absent in (string[])["--mcp-config", "--permission-prompt-tool", "--resume", "--add-dir", "--append-system-prompt-file", "--json-schema"])
        {
            start.Arguments.ShouldNotContain(absent);
        }

        start.Environment.ShouldNotContainKey(SpawnContract.BridgeEndpointVariable);
        start.Environment.ShouldNotContainKey(SpawnContract.BridgeCapabilityVariable);
        start.Environment[SpawnContract.ConfigDirectoryVariable].ShouldBe(State);
        start.Environment[SpawnContract.TokenVariable].ShouldBe(StubTurnHost.Token);
        start.WorkingDirectory.ShouldBe(Folder);
        Directory.EnumerateFileSystemEntries(Folder).ShouldBeEmpty();
        _fixture.Hub.Runs.ShouldBeEmpty();
    }

    [Fact]
    public async Task What_is_asked_goes_in_the_message_and_never_in_an_argument()
    {
        AnswersWith();

        await CallAsync();

        _fixture.Launcher.Processes.ShouldHaveSingleItem().Input[0].ShouldBe(SpawnContract.UserLine(Request().Message));
        _fixture.Launcher.Starts.ShouldHaveSingleItem().Arguments.ShouldNotContain(argument => argument.Contains(Request().Message, StringComparison.Ordinal));
    }

    [Fact]
    public async Task The_answer_comes_with_the_model_the_tokens_and_the_time()
    {
        AnswersWith();

        CheckReply reply = (await CallAsync()).ShouldNotBeNull();

        reply.FailureCode.ShouldBeNull();
        reply.FailureKind.ShouldBeNull();
        reply.WasDeclined.ShouldBeFalse();
        reply.Text.ShouldNotBeNull().ShouldStartWith("1\n2\n3");
        reply.Model.ShouldBe("claude-haiku-5-5");
        reply.Usage.ShouldBe(new TurnUsage(2, 81, 649, 3029, TimeSpan.FromMilliseconds(1528), TimeSpan.FromMilliseconds(1214)));
    }

    [Theory]
    [InlineData("{\"a-1\":{},\"b-2\":{}}", "a-1, b-2")]
    [InlineData("{}", null)]
    [InlineData("[]", null)]
    [InlineData("null", null)]
    public async Task The_model_is_every_one_the_CLI_names_or_none(string usage, string? model)
    {
        AnswersWith(lines => [.. lines[..^1], WithModelUsage(lines[^1], usage)]);

        (await CallAsync()).ShouldNotBeNull().Model.ShouldBe(model);
    }

    [Fact]
    public async Task A_tool_call_in_the_answer_is_a_failure()
    {
        AnswersWith(lines =>
        [
            .. lines[..^1],
            """{"type":"assistant","message":{"model":"claude-haiku-5-5","role":"assistant","content":[{"type":"tool_use","id":"t1","name":"Read","input":{}}]},"parent_tool_use_id":null}""",
            lines[^1],
        ]);

        CheckReply reply = (await CallAsync()).ShouldNotBeNull();

        (reply.Text, reply.FailureCode).ShouldBe((null, "check_tool_called"));
        _fixture.Launcher.Processes.ShouldHaveSingleItem().HasExited.ShouldBeTrue();
    }

    [Fact]
    public async Task A_second_message_is_a_failure()
    {
        AnswersWith(lines => [.. lines[..^1], .. lines]);

        CheckReply reply = (await CallAsync()).ShouldNotBeNull();

        (reply.Text, reply.FailureCode).ShouldBe((null, "check_second_message"));
    }

    /// <summary>
    /// The provider's safety declined the reply, as 2.1.355 passes it on (seen against a stand-in, 2026-12-27): the program then asks the same model again, and after a second
    /// refusal another one. The call ends at the refusal: neither what was said before it nor what comes after is an answer.
    /// </summary>
    [Theory]
    [InlineData("")]
    [InlineData("""{\"does\":\"Sends""")]
    [InlineData("""{\"does\":\"d\",\"answer\":\"allow\",\"reason\":\"r\"}""")]
    public async Task A_reply_the_provider_declined_is_no_answer_nor_is_the_one_after_it(string before)
    {
        AnswersWith(lines =>
        [
            lines.Single(line => line.Contains("\"type\":\"message_start\"", StringComparison.Ordinal)),
            .. before.Length == 0 ? Array.Empty<string>() : [Delta(before)],
            """{"type":"stream_event","event":{"type":"message_delta","delta":{"stop_reason":"refusal","stop_sequence":null,"stop_details":{"type":"refusal","category":"cyber","explanation":"Made up."}},"usage":{"output_tokens":1}}}""",
            """{"type":"stream_event","event":{"type":"message_stop"}}""",
            """{"type":"system","subtype":"informational","content":"Continuing once with that noted","level":"notice"}""",
            """{"type":"user","message":{"role":"user","content":[{"type":"text","text":"Your response above was stopped."}]},"isSynthetic":true,"refused_message_id":"msg_1","refusal_retry":true}""",
            .. lines,
        ]);
        List<string> told = [];

        CheckReply reply = (await CallAsync(Request() with { TextCame = told.Add })).ShouldNotBeNull();

        (reply.Text, reply.FailureCode).ShouldBe((null, "check_declined"));
        reply.WasDeclined.ShouldBeTrue();
        told.LastOrDefault().ShouldBe(before.Length == 0 ? null : before.Replace("\\\"", "\"", StringComparison.Ordinal));
        _fixture.Launcher.Processes.ShouldHaveSingleItem().HasExited.ShouldBeTrue();
    }

    /// <summary>The program also says so in a line of its own when it goes over to another model: then no answer is the asked model's, whatever came before.</summary>
    [Theory]
    [InlineData("model_refusal_fallback")]
    [InlineData("model_refusal_no_fallback")]
    public async Task A_change_of_model_after_a_refusal_is_no_answer(string subtype)
    {
        AnswersWith(lines => ["""{"type":"system","subtype":"SUBTYPE","original_model":"claude-sonnet-5-6"}""".Replace("SUBTYPE", subtype, StringComparison.Ordinal), .. lines]);

        CheckReply reply = (await CallAsync()).ShouldNotBeNull();

        (reply.Text, reply.FailureCode).ShouldBe((null, "check_declined"));
    }

    /// <summary>No version was seen to say it only here, but a declined reply must not count as an answer if one does.</summary>
    [Theory]
    [InlineData("false")]
    [InlineData("true")]
    public async Task A_refusal_that_only_the_result_names_is_no_answer(string isError)
    {
        AnswersWith(lines =>
        [
            .. lines[..^1],
            lines[^1].Replace("\"stop_reason\":\"end_turn\"", "\"stop_reason\":\"refusal\"", StringComparison.Ordinal).Replace("\"is_error\":false", $"\"is_error\":{isError}", StringComparison.Ordinal),
        ]);

        CheckReply reply = (await CallAsync()).ShouldNotBeNull();

        (reply.Text, reply.FailureCode).ShouldBe((null, "check_declined"));
        reply.Usage.ShouldNotBeNull();
    }

    [Fact]
    public async Task An_answer_over_4096_characters_is_a_failure_and_is_not_read_to_its_end()
    {
        AnswersWith(lines => [.. lines[..4], Delta(new string('a', 4080)), Delta(new string('a', 100)), .. lines[^1..]]);

        CheckReply reply = (await CallAsync()).ShouldNotBeNull();

        (reply.Text, reply.FailureCode).ShouldBe((null, "check_answer_too_long"));
    }

    /// <summary>The limit holds for a whole message that came with no deltas, and 4096 is still an answer.</summary>
    [Theory]
    [InlineData(4096, null)]
    [InlineData(4097, "check_answer_too_long")]
    public async Task A_whole_message_is_held_to_4096_characters(int length, string? code)
    {
        AnswersWith(lines =>
        [
            lines.Single(line => line.Contains("\"type\":\"message_start\"", StringComparison.Ordinal)),
            """{"type":"assistant","message":{"model":"claude-haiku-5-5","role":"assistant","content":[{"type":"text","text":"TEXT"}]},"parent_tool_use_id":null}"""
                .Replace("TEXT", new string('a', length), StringComparison.Ordinal),
            lines.Single(line => line.Contains("\"type\":\"message_stop\"", StringComparison.Ordinal)),
            lines[^1],
        ]);

        CheckReply reply = (await CallAsync()).ShouldNotBeNull();

        reply.FailureCode.ShouldBe(code);
        reply.Text?.Length.ShouldBe(length);
        (reply.Text is null).ShouldBe(code is not null);
    }

    [Fact]
    public async Task With_no_message_there_is_no_answer()
    {
        AnswersWith(lines => lines[^1..]);

        CheckReply reply = (await CallAsync()).ShouldNotBeNull();

        (reply.Text, reply.FailureCode).ShouldBe((null, "check_no_message"));
    }

    [Theory]
    [InlineData("usage-limit-429", RunErrorKind.UsageLimit, "api_status_429")]
    [InlineData("token-rejected-401", RunErrorKind.CredentialRejected, "api_status_401")]
    [InlineData("unknown-model-404", RunErrorKind.ModelUnavailable, "api_status_404")]
    public async Task A_failed_call_is_its_kind_and_code_with_no_answer(string recording, RunErrorKind kind, string code)
    {
        AnswersWith(recording: recording);

        CheckReply reply = (await CallAsync()).ShouldNotBeNull();

        (reply.Text, reply.FailureKind, reply.FailureCode).ShouldBe((null, kind, code));
    }

    [Fact]
    public async Task A_used_up_allowance_says_when_it_returns_if_the_program_did()
    {
        AnswersWith(recording: "usage-limit-429");
        CheckReply said = (await CallAsync()).ShouldNotBeNull();
        AnswersWith(lines => lines[1..], "usage-limit-429");
        CheckReply unsaid = (await CallAsync()).ShouldNotBeNull();

        said.AllowanceReturnsAt.ShouldBe(DateTimeOffset.FromUnixTimeSeconds(1796002200));
        unsaid.AllowanceReturnsAt.ShouldBeNull();
    }

    /// <summary>
    /// The live run asks a failed call again, but never one that had any word from the model: so it is told of the words, although the reply holds none. A
    /// line of the whole message counts too, before the message's end.
    /// </summary>
    [Theory]
    [InlineData("deltas", "{\"answer\":\"al")]
    [InlineData("whole", "{\"answer\":\"allow\"")]
    [InlineData("both", "{\"answer\":\"allow\"")]
    [InlineData("empty", "")]
    [InlineData("nothing", null)]
    public async Task The_words_that_came_before_a_failure_are_told_and_are_no_answer(string came, string? words)
    {
        string error = Recorded.Lines("usage-limit-429")[^1];
        string whole = """{"type":"assistant","message":{"model":"claude-haiku-5-5","role":"assistant","content":[{"type":"text","text":"{\"answer\":\"allow\""}]},"parent_tool_use_id":null}""";
        AnswersWith(lines =>
        [
            lines.Single(line => line.Contains("\"type\":\"message_start\"", StringComparison.Ordinal)),
            .. came switch
            {
                "deltas" => (string[])[Delta("""{\"answer\":"""), Delta("""\"al""")],
                "whole" => [whole],
                "both" => [Delta("""{\"answer\":"""), Delta("\\\"allow\\\""), whole],
                "empty" => [lines.Single(line => line.Contains("\"type\":\"message_stop\"", StringComparison.Ordinal))],
                _ => [],
            },
            error,
        ]);
        List<string> told = [];

        CheckReply reply = (await CallAsync(Request() with { TextCame = told.Add })).ShouldNotBeNull();

        (reply.Text, reply.FailureCode).ShouldBe((null, "api_status_429"));
        told.LastOrDefault().ShouldBe(words);
    }

    /// <summary>A stopped call has no reply at all, so this is the only word of it: what came before the stop, and what the program still wrote after it.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task The_words_of_a_call_that_is_stopped_were_told(bool afterwards)
    {
        FakeChildProcess process = new();
        process.AnswerToInterrupt = afterwards ? [Delta("allow"), .. Recorded.Lines("interrupted")] : Recorded.Lines("interrupted");
        _fixture.Launcher.EnqueueProcess(process);
        using CancellationTokenSource stop = new();
        TaskCompletionSource said = new(TaskCreationOptions.RunContinuationsAsynchronously);
        List<string> told = [];
        Task<CheckReply?> call = ((IProvider)_fixture.Provider).CheckAsync(
            Request() with
            {
                TextCame = text =>
                {
                    told.Add(text);
                    said.TrySetResult();
                },
            }, _fixture.Host, stop.Token);
        await process.FirstInput.WaitAsync(Saffron.Engine.Testing.Patience.Limit, Token);
        if (!afterwards)
        {
            ProcessStart start = _fixture.Launcher.Starts.ShouldHaveSingleItem();
            process.Emit(Recorded.Init(SessionOf(start), start.WorkingDirectory));
            process.Emit(Recorded.Lines("completed", SessionOf(start), start.WorkingDirectory).Single(line => line.Contains("\"type\":\"message_start\"", StringComparison.Ordinal)));
            process.Emit(Delta("allow"));
            await said.Task.WaitAsync(Saffron.Engine.Testing.Patience.Limit, Token);
        }

        await stop.CancelAsync();

        await Should.ThrowAsync<OperationCanceledException>(() => call.WaitAsync(Saffron.Engine.Testing.Patience.Limit, Token));
        told[0].ShouldBe("allow");
    }

    [Fact]
    public async Task No_more_than_an_answers_length_is_told()
    {
        AnswersWith(lines => [.. lines[..2], Delta(new string('a', 4000)), Delta(new string('b', 4000)), .. lines[^1..]]);
        List<string> told = [];

        (await CallAsync(Request() with { TextCame = told.Add })).ShouldNotBeNull().FailureCode.ShouldBe("check_answer_too_long");

        told.Select(text => text.Length).ShouldBe([4000, 4096]);
    }

    private static string Delta(string text) =>
        """{"type":"stream_event","event":{"type":"content_block_delta","index":0,"delta":{"type":"text_delta","text":"TEXT"}}}""".Replace("TEXT", text, StringComparison.Ordinal);

    /// <summary>AC-21 counts what a failed call used too.</summary>
    [Fact]
    public async Task A_failed_call_still_says_its_model_and_tokens()
    {
        AnswersWith(recording: "usage-limit-429");
        CheckReply limited = (await CallAsync()).ShouldNotBeNull();
        AnswersWith(lines => lines[^1..]);
        CheckReply empty = (await CallAsync()).ShouldNotBeNull();

        limited.Model.ShouldBe("claude-haiku-5-5");
        (limited.Usage?.InputTokens, limited.Usage?.OutputTokens, limited.Usage?.CacheReadTokens, limited.Usage?.CacheWriteTokens).ShouldBe((2, 98, 2350, 3569));
        (empty.FailureCode, empty.Model).ShouldBe(("check_no_message", "claude-haiku-5-5"));
        empty.Usage.ShouldNotBeNull().OutputTokens.ShouldBe(81);
    }

    [Fact]
    public async Task With_no_pinned_program_an_untested_one_or_no_credential_nothing_is_started()
    {
        // A program that would answer, so that a call which starts one after all ends here as a failure and never waits.
        AnswersWith();
        AnswersWith();
        AnswersWith();

        (await CallAsync(Request() with { Runtime = null })).ShouldNotBeNull().FailureCode.ShouldBe("runtime_not_pinned");
        (await CallAsync(Request() with { Runtime = _fixture.Pin(version: "9.9.9") })).ShouldNotBeNull().FailureCode.ShouldBe("runtime_untested");
        (await CallAsync(host: new StubTurnHost(new SecretNotFound()))).ShouldNotBeNull().FailureCode.ShouldBe("credential_missing");
        _fixture.Launcher.Starts.ShouldBeEmpty();
    }

    /// <summary>The caller's own limits, not the default ones: the clock is moved to one of them and the call ends.</summary>
    [Theory]
    [InlineData(false, "connect_timeout")]
    [InlineData(true, "idle_timeout")]
    public async Task The_requests_time_limits_are_the_calls(bool begun, string code)
    {
        TimeSpan limit = TimeSpan.FromSeconds(7);
        TimeSpan other = TimeSpan.FromSeconds(5);
        _fixture.Launcher.EnqueueFor(start => begun ? [Recorded.Init(SessionOf(start), start.WorkingDirectory)] : []);
        Task armed = _fixture.Time.ArmedAtAsync(_fixture.Time.GetTimestamp() + limit.Ticks, Token);
        Task<CheckReply?> call = CallAsync(Request() with { Timeouts = begun ? new TurnTimeouts(other, limit) : new TurnTimeouts(limit, other) });

        await armed.WaitAsync(Saffron.Engine.Testing.Patience.Limit, Token);
        _fixture.Time.Advance(limit);

        (await call.WaitAsync(Saffron.Engine.Testing.Patience.Limit, Token)).ShouldNotBeNull().FailureCode.ShouldBe(code);
    }

    /// <summary>The contract is a code and never an exception, the folders that can't be made with it.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_folder_that_cannot_be_made_is_a_code_and_starts_nothing(bool working)
    {
        AnswersWith();
        string file = Path.Combine(_fixture.Root, "a-file");
        await File.WriteAllTextAsync(file, "x", Token);
        string blocked = Path.Combine(file, "folder");

        CheckReply reply = (await CallAsync(working ? Request() with { WorkingDirectory = blocked } : Request() with { ProviderStateDirectory = blocked })).ShouldNotBeNull();

        reply.Text.ShouldBeNull();
        reply.FailureCode.ShouldBe("check_io_failed");
        _fixture.Launcher.Starts.ShouldBeEmpty();
    }

    [Fact]
    public async Task Any_other_failure_is_a_code_too()
    {
        _fixture.Launcher.EnqueueFor(_ => throw new InvalidOperationException("not foreseen"));

        CheckReply reply = (await CallAsync()).ShouldNotBeNull();

        (reply.Text, reply.FailureCode).ShouldBe((null, "check_failed"));
        _fixture.Log.Lines.ShouldContain(line => line.Contains("4028 Warning A title or approval call failed in a way nobody foresaw: InvalidOperationException", StringComparison.Ordinal));
        _fixture.Log.Lines.ShouldNotContain(line => line.Contains("not foreseen", StringComparison.Ordinal));
    }

    /// <summary>Infosec N-13: only the caller cancels a call. Something inside that is cancelled by itself is a failure like any other.</summary>
    [Fact]
    public async Task A_cancellation_the_caller_did_not_ask_for_is_a_code()
    {
        _fixture.Launcher.EnqueueFor(_ => throw new OperationCanceledException("not the caller's"));

        CheckReply reply = (await CallAsync()).ShouldNotBeNull();

        (reply.Text, reply.FailureCode).ShouldBe((null, "check_failed"));
    }

    [Fact]
    public async Task Cancelling_stops_the_call_and_its_process()
    {
        FakeChildProcess process = new() { AnswerToInterrupt = Recorded.Lines("interrupted") };
        _fixture.Launcher.EnqueueProcess(process);
        using CancellationTokenSource stop = new();
        Task<CheckReply?> call = ((IProvider)_fixture.Provider).CheckAsync(Request(), _fixture.Host, stop.Token);
        await process.FirstInput.WaitAsync(Saffron.Engine.Testing.Patience.Limit, Token);

        await stop.CancelAsync();

        await Should.ThrowAsync<OperationCanceledException>(() => call.WaitAsync(Saffron.Engine.Testing.Patience.Limit, Token));
        process.HasExited.ShouldBeTrue();
    }

    [Fact]
    public async Task It_does_not_change_the_turn_contract_version()
    {
        AnswersWith();

        await CallAsync();

        _fixture.Provider.RuntimeContractVersion.ShouldBe(14);
    }

    /// <summary>The question holds the user's words and the reply a model's: neither may reach a log through its own text.</summary>
    [Fact]
    public async Task Neither_the_request_nor_the_reply_says_what_it_holds_in_text()
    {
        AnswersWith();

        Request().ToString().ShouldNotContain("command");
        (await CallAsync()).ShouldNotBeNull().ToString().ShouldNotContain("1\n2");
    }

    private static string WithModelUsage(string line, string usage)
    {
        using JsonDocument document = JsonDocument.Parse(line);
        return line.Replace(document.RootElement.GetProperty("modelUsage").GetRawText(), usage, StringComparison.Ordinal)
            .Replace("\"model_usage_since_last_result\":" + usage, "\"model_usage_since_last_result\":{}", StringComparison.Ordinal);
    }
}
