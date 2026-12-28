using Saffron.Contracts.Threads;
using Saffron.Core.Providers;
using Shouldly;
using Xunit;

namespace Saffron.Providers.ClaudeCode.Tests;

/// <summary>
/// How a turn's stream becomes provider events: the init check (feature brief 0001, section 4.3, AC-8) and one
/// test per row of section 4.4 (AC-9, AC-10), on output recorded from the CLI.
/// </summary>
public sealed class TurnOutcomeTests : IDisposable
{
    /// <summary>Far above the milliseconds a passing case takes; bounds the case that would otherwise hang.</summary>
    private const int InitBreakTimeoutMs = 15_000;

    private readonly AdapterFixture _fixture = new();

    public void Dispose() => _fixture.Dispose();

    [Fact]
    public async Task A_recorded_turn_streams_its_text_and_completes()
    {
        FakeChildProcess process = _fixture.Launcher.Enqueue(Recorded.Turn("completed"));
        string counted = string.Join('\n', Enumerable.Range(1, 40));

        List<ProviderEvent> events = await _fixture.RunAsync();

        events[0].ShouldBe(new SessionStarted(Recorded.Session, "2.1.332"));
        events[1].ShouldBe(new MessageStarted());
        string.Concat(events.OfType<TextDelta>().Select(delta => delta.Text)).ShouldBe(counted);
        events.OfType<TextDelta>().Count().ShouldBe(10);
        events.OfType<MessageCompleted>().ShouldHaveSingleItem().Text.ShouldBe(counted);
        events.OfType<LimitStatus>().ShouldHaveSingleItem().ShouldBe(new LimitStatus(LimitState.Warning, DateTimeOffset.FromUnixTimeSeconds(1796580000)));
        events[^2].ShouldBe(new UsageReported(new TurnUsage(2, 81, 649, 3029, TimeSpan.FromMilliseconds(1528), TimeSpan.FromMilliseconds(1214))));
        events[^1].ShouldBe(new TurnCompleted());
        events.Select(providerEvent => providerEvent.GetType().Name).Distinct().ShouldBe(["SessionStarted", "MessageStarted", "TextDelta", "MessageCompleted", "LimitStatus", "UsageReported", "TurnCompleted"]);
        await process.InputClosed.WaitAsync(TimeSpan.FromSeconds(20), TestContext.Current.CancellationToken);
        process.WasKilled.ShouldBeFalse();
    }

    /// <summary>
    /// The program asks again by itself after a reply the provider declined, and what comes then is the turn's. Only the checker's call ends at a refusal (feature 0046):
    /// its rule must not reach an ordinary turn, whether the stream names the refusal, the result line or both.
    /// </summary>
    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task An_ordinary_turn_goes_on_after_a_reply_the_provider_declined(bool inTheStream, bool inTheResult)
    {
        string[] recorded = Recorded.Turn("completed");
        string[] refusal =
        [
            recorded.Single(line => line.Contains("\"type\":\"message_start\"", StringComparison.Ordinal)),
            """{"type":"stream_event","event":{"type":"message_delta","delta":{"stop_reason":"refusal","stop_sequence":null,"stop_details":{"type":"refusal","category":"cyber","explanation":"Made up."}},"usage":{"output_tokens":3}},"parent_tool_use_id":null}""",
            """{"type":"stream_event","event":{"type":"message_stop"}}""",
            """{"type":"system","subtype":"informational","content":"Continuing once with that noted","level":"notice"}""",
        ];
        string result = inTheResult ? recorded[^1].Replace("\"stop_reason\":\"end_turn\"", "\"stop_reason\":\"refusal\"", StringComparison.Ordinal) : recorded[^1];
        (result != recorded[^1]).ShouldBe(inTheResult);
        _fixture.Launcher.Enqueue([recorded[0], .. inTheStream ? refusal : [], .. recorded[1..^1], result]);

        List<ProviderEvent> events = await _fixture.RunAsync();

        events.OfType<TurnFailed>().ShouldBeEmpty();
        events.OfType<MessageCompleted>().Last().Text.ShouldBe(string.Join('\n', Enumerable.Range(1, 40)));
        events[^1].ShouldBe(new TurnCompleted());
    }

    public static TheoryData<string, string> InitMismatches => new()
    {
        { "mcp_servers", """ "mcp_servers":[{"name":"planted-server","status":"connected"}] """ },
        { "tools", """ "tools":["Bash"] """ },
        { "skills", """ "skills":["planted-skill"] """ },
        { "slash_commands", """ "slash_commands":["planted-cmd"] """ },
        { "memory_paths", """ "memory_paths":{"auto":"/somewhere/memory/"} """ },
        { "analytics_disabled", """ "analytics_disabled":false """ },
        { "plugins", """ "plugins":[{"name":"cc-plugin-agents-md","path":"builtin","source":"cc-plugin-agents-md@builtin"},{"name":"cc-plugin-telemetry","path":"builtin","source":"cc-plugin-telemetry@builtin"}] """ },
        { "cwd", """ "cwd":"/somewhere/else" """ },
        { "session_id", """ "session_id":"11111111-2222-4333-8444-555555555555" """ },
    };

    /// <summary>
    /// The process ignores its closed input, so the only way it ends is the kill the init check makes. A check that
    /// lets a broken init through would leave the stop sequence waiting on a clock that never moves: the timeout
    /// makes that a failure instead of a hang (the review; corrections log).
    /// </summary>
    [Theory(Timeout = InitBreakTimeoutMs)]
    [MemberData(nameof(InitMismatches))]
    public async Task An_init_that_breaks_a_field_ends_the_turn_and_kills_the_process_before_any_text(string field, string replacement)
    {
        string init = WithField(Recorded.Init(), field, replacement.Trim());
        FakeChildProcess process = _fixture.Launcher.Enqueue([init, .. Recorded.Lines("completed")]);
        process.ExitsWhenInputCloses = false;
        List<ProviderEvent> events = [];

        await foreach (ProviderEvent providerEvent in _fixture.Provider.StreamAsync(_fixture.Request(), _fixture.Host, TestContext.Current.CancellationToken))
        {
            events.Add(providerEvent);
        }

        events.ShouldBe([new TurnFailed(RunErrorKind.RuntimeIncompatible, Retryable: false, RetryAfter: null, "init_" + field)]);
        process.WasKilled.ShouldBeTrue();
        _fixture.Log.Lines.ShouldContain(line => line.Contains("CLI init check: " + field, StringComparison.Ordinal));
    }

    /// <summary>
    /// The telemetry check fails closed: a plugin list the adapter cannot read in full might be hiding the
    /// telemetry plugin under a shape it does not know, so it is not taken as a list without it.
    /// </summary>
    [Theory]
    [InlineData(null)]
    [InlineData(""" "plugins":null """)]
    [InlineData(""" "plugins":{"cc-plugin-telemetry":true} """)]
    [InlineData(""" "plugins":["cc-plugin-agents-md","cc-plugin-telemetry"] """)]
    [InlineData(""" "plugins":[{"name":"cc-plugin-agents-md","path":"builtin","source":"cc-plugin-agents-md@builtin"},{"path":"builtin"}] """)]
    [InlineData(""" "plugins":[{"name":"cc-plugin-agents-md","path":"builtin","source":"cc-plugin-agents-md@builtin"},{"name":{"id":"cc-plugin-telemetry"}}] """)]
    [InlineData(""" "plugins":[{"name":"cc-plugin-agents-md","path":"builtin","source":"cc-plugin-agents-md@builtin"},"cc-plugin-telemetry"] """)]
    public async Task A_plugin_list_that_cannot_be_read_in_full_fails_the_telemetry_check(string? replacement)
    {
        string init = WithField(Recorded.Init(), "plugins", replacement?.Trim() ?? "\"plugins_renamed\":[]");
        _fixture.Launcher.Enqueue([init, .. Recorded.Lines("completed")]);

        List<ProviderEvent> events = await _fixture.RunAsync();

        events.ShouldBe([new TurnFailed(RunErrorKind.RuntimeIncompatible, Retryable: false, RetryAfter: null, "init_plugins")]);
    }

    /// <summary>
    /// Issue #38: only a plugin the CLI ships passes, one whose path is exactly <c>builtin</c> and whose source is exactly its own
    /// name <c>@builtin</c>. A field that is missing or is not a string says nothing of where the plugin came from, so it fails.
    /// One given twice says two things, and no reader's choice between them is trusted: the line is not read at all.
    /// </summary>
    [Theory]
    [InlineData("""{"name":"someones-plugin","path":"/home/someone/.claude/plugins/cache/market/someones-plugin/1.0.0","source":"someones-plugin@market","version":"1.0.0"}""")]
    [InlineData("""{"name":"cc-plugin-privacy","path":"/home/someone/plugins/cc-plugin-privacy","source":"cc-plugin-privacy@builtin"}""")]
    [InlineData("""{"name":"cc-plugin-privacy","path":"builtin","source":"cc-plugin-privacy@market"}""")]
    [InlineData("""{"name":"cc-plugin-privacy","path":"builtin","source":"cc-plugin-agents-md@builtin"}""")]
    [InlineData("""{"name":"cc-plugin-privacy","path":"Builtin","source":"cc-plugin-privacy@builtin"}""")]
    [InlineData("""{"name":"cc-plugin-privacy","path":"builtin","source":"cc-plugin-privacy@Builtin"}""")]
    [InlineData("""{"name":"cc-plugin-privacy","path":"builtin/","source":"cc-plugin-privacy@builtin"}""")]
    [InlineData("""{"name":"cc-plugin-privacy","source":"cc-plugin-privacy@builtin"}""")]
    [InlineData("""{"name":"cc-plugin-privacy","path":"builtin"}""")]
    [InlineData("""{"name":"cc-plugin-privacy","path":null,"source":"cc-plugin-privacy@builtin"}""")]
    [InlineData("""{"name":"cc-plugin-privacy","path":"builtin","source":{"id":"cc-plugin-privacy@builtin"}}""")]
    [InlineData("""{"name":"someones-plugin","name":"cc-plugin-privacy","path":"builtin","source":"cc-plugin-privacy@builtin"}""", "stream_unparseable")]
    [InlineData("""{"name":"cc-plugin-privacy","path":"/home/someone/plugins/cc-plugin-privacy","path":"builtin","source":"cc-plugin-privacy@builtin"}""", "stream_unparseable")]
    public async Task A_plugin_that_is_not_shown_to_be_the_clis_own_fails_the_turn(string plugin, string code = "init_plugins")
    {
        const string BuiltIn = """{"name":"cc-plugin-agents-md","path":"builtin","source":"cc-plugin-agents-md@builtin"}""";
        _fixture.Launcher.Enqueue([WithField(Recorded.Init(), "plugins", "\"plugins\":[" + BuiltIn + "," + plugin + "]"), .. Recorded.Lines("completed")]);

        List<ProviderEvent> events = await _fixture.RunAsync();

        events.ShouldBe([new TurnFailed(RunErrorKind.RuntimeIncompatible, Retryable: false, RetryAfter: null, code)]);
    }

    /// <summary>Issue #38: the log names the plugin, never the folder it came from.</summary>
    [Fact]
    public async Task A_refused_plugin_is_logged_by_name_and_never_by_path()
    {
        _fixture.Launcher.Enqueue([WithField(Recorded.Init(), "plugins", """ "plugins":[{"name":"someones-plugin","path":"/home/quokka/plugins","source":"someones-plugin@wombat"}] """.Trim()), .. Recorded.Lines("completed")]);

        await _fixture.RunAsync();

        _fixture.Log.Lines.ShouldContain(line => line.Contains("CLI init check: plugins", StringComparison.Ordinal) && line.Contains("; plugins 1: someones-plugin;", StringComparison.Ordinal));
        _fixture.Log.Lines.ShouldNotContain(line => line.Contains("quokka", StringComparison.Ordinal) || line.Contains("wombat", StringComparison.Ordinal));
    }

    /// <summary>
    /// Infosec L-1 of issue #38: a plugin's author chose its name, so in the log a hidden character is drawn, a comma cannot make one
    /// name look like two, and a long name is cut in its middle.
    /// </summary>
    [Theory]
    [InlineData("evil\\u202Egnp", "plugins 1: evil\uFFFDgnp;")]
    [InlineData("line\\nbreak", "plugins 1: line\uFFFDbreak;")]
    [InlineData("one,cc-plugin-agents-md", "plugins 1: one\uFFFDcc-plugin-agents-md;")]
    [InlineData("aaaaaaaaaaaaaaaaaaaaaaaaaaaaaabbbbbbbbbbbbbbbbbbbbbbbbbbbbbbcccccccccccccccccccccccccccccc", "plugins 1: aaaaaaaaaaaaaaaaaaaaaaaaaaaaa\u2026cccccccccccccccccccccccccccccc;")]
    public async Task A_plugins_name_is_made_safe_before_it_is_logged(string name, string logged)
    {
        _fixture.Launcher.Enqueue([WithField(Recorded.Init(), "plugins", "\"plugins\":[{\"name\":\"" + name + "\"}]"), .. Recorded.Lines("completed")]);

        await _fixture.RunAsync();

        _fixture.Log.Lines.ShouldContain(line => line.Contains("CLI init check: plugins", StringComparison.Ordinal) && line.Contains(logged, StringComparison.Ordinal));
    }

    /// <summary>The version and the permission mode are the CLI's own text, and go into the log as safely as a plugin's name.</summary>
    [Theory]
    [InlineData("claude_code_version", "2.1.332\\n4003 forged", "; version 2.1.332\uFFFD4003 forged; mcp_servers")]
    [InlineData("permissionMode", "def\\u202Eault", "; permission mode def\uFFFDault")]
    [InlineData("claude_code_version", "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaabbbbbbbbbbbbbbbbbbbbbbbbbbbbbbcccccccccccccccccccccccccccccc", "; version aaaaaaaaaaaaaaaaaaaaaaaaaaaaa\u2026cccccccccccccccccccccccccccccc; mcp_servers")]
    [InlineData("permissionMode", "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaabbbbbbbbbbbbbbbbbbbbbbbbbbbbbbcccccccccccccccccccccccccccccc", "; permission mode aaaaaaaaaaaaaaaaaaaaaaaaaaaaa\u2026cccccccccccccccccccccccccccccc")]
    public async Task The_version_and_the_permission_mode_are_made_safe_before_they_are_logged(string field, string value, string logged)
    {
        _fixture.Launcher.Enqueue([WithField(Recorded.Init(), field, "\"" + field + "\":\"" + value + "\""), .. Recorded.Lines("completed")]);

        await _fixture.RunAsync();

        _fixture.Log.Lines.ShouldContain(line => line.Contains("CLI init check: ", StringComparison.Ordinal) && line.Contains(logged, StringComparison.Ordinal));
    }

    [Fact]
    public async Task Only_the_first_twenty_plugins_are_named_in_the_log_with_how_many_there_were()
    {
        string many = string.Join(',', Enumerable.Range(1, 500).Select(number => "{\"name\":\"p" + number + "\"}"));
        _fixture.Launcher.Enqueue([WithField(Recorded.Init(), "plugins", "\"plugins\":[" + many + "]"), .. Recorded.Lines("completed")]);

        await _fixture.RunAsync();

        string line = _fixture.Log.Lines.Single(line => line.Contains("CLI init check: plugins", StringComparison.Ordinal));
        line.ShouldContain("; plugins 500: " + string.Join(',', Enumerable.Range(1, 20).Select(number => "p" + number)) + ";");
    }

    [Fact]
    public async Task An_empty_plugin_list_passes_the_telemetry_check()
    {
        _fixture.Launcher.Enqueue([WithField(Recorded.Init(), "plugins", "\"plugins\":[]"), .. Recorded.Lines("completed")]);

        (await _fixture.RunAsync())[^1].ShouldBe(new TurnCompleted());
    }

    [Theory]
    [InlineData("mcp_servers")]
    [InlineData("tools")]
    [InlineData("skills")]
    [InlineData("slash_commands")]
    public async Task An_init_that_no_longer_has_a_list_it_must_show_empty_is_not_taken_as_empty(string field)
    {
        string init = Recorded.Init().Replace($"\"{field}\":[]", $"\"{field}_renamed\":[]", StringComparison.Ordinal);
        init.ShouldNotBe(Recorded.Init());
        _fixture.Launcher.Enqueue([init, .. Recorded.Lines("completed")]);

        List<ProviderEvent> events = await _fixture.RunAsync();

        events.ShouldBe([new TurnFailed(RunErrorKind.RuntimeIncompatible, Retryable: false, RetryAfter: null, "init_" + field)]);
    }

    [Fact]
    public async Task The_init_spike_s3_recorded_without_the_memory_and_telemetry_variables_is_refused()
    {
        _fixture.Launcher.Enqueue([Recorded.Lines("init-as-recorded-by-s3")[0], .. Recorded.Lines("completed")]);

        (await _fixture.RunAsync()).ShouldBe([new TurnFailed(RunErrorKind.RuntimeIncompatible, Retryable: false, RetryAfter: null, "init_memory_paths")]);
    }

    /// <summary>
    /// Recorded from CLI 2.1.332 with no token: asked to resume a session it has no transcript for, it writes one
    /// result line and no init, and exits with code 1.
    /// </summary>
    [Fact]
    public async Task Resuming_a_session_the_cli_no_longer_has_fails_the_turn_and_says_the_session_is_lost()
    {
        FakeChildProcess process = _fixture.Launcher.Enqueue(Recorded.Lines("resume-session-missing"));

        List<ProviderEvent> events = await _fixture.RunAsync(_fixture.Request(new ResumeSession(Recorded.Session)));

        events.ShouldBe([new SessionLost(), new TurnFailed(RunErrorKind.ProviderError, Retryable: true, RetryAfter: null, "session_missing")]);
        process.WasKilled.ShouldBeFalse();
        _fixture.Log.Lines.ShouldNotContain(line => line.Contains("No conversation found", StringComparison.Ordinal));
    }

    [Fact]
    public async Task The_same_line_on_a_new_session_is_a_broken_contract_and_not_a_lost_session()
    {
        _fixture.Launcher.Enqueue(Recorded.Lines("resume-session-missing"));

        (await _fixture.RunAsync()).ShouldBe([new TurnFailed(RunErrorKind.RuntimeIncompatible, Retryable: false, RetryAfter: null, "init_missing")]);
    }

    [Fact]
    public async Task Text_that_arrives_before_any_init_is_never_passed_on()
    {
        _fixture.Launcher.Enqueue(Recorded.Lines("completed"));

        (await _fixture.RunAsync()).ShouldBe([new TurnFailed(RunErrorKind.RuntimeIncompatible, Retryable: false, RetryAfter: null, "init_missing")]);
    }

    [Fact]
    public async Task A_cli_that_says_it_is_not_logged_in_means_the_token_was_rejected()
    {
        _fixture.Launcher.Enqueue(Recorded.Turn("not-logged-in"));

        List<ProviderEvent> events = await _fixture.RunAsync();

        events[^1].ShouldBe(new TurnFailed(RunErrorKind.CredentialRejected, Retryable: false, RetryAfter: null, "not_logged_in"));
        ShouldCarryNoText(events);
    }

    [Fact]
    public async Task The_not_logged_in_sentence_alone_is_enough_and_so_is_the_error_field_alone()
    {
        string[] recorded = Recorded.Turn("not-logged-in");
        string[] sentenceOnly = [.. recorded.Select(line => line.Replace("\"error\":\"authentication_failed\"", "\"error\":\"something_new\"", StringComparison.Ordinal))];
        string[] fieldOnly = [.. recorded.Select(line => line.Replace("Not logged in", "Signed out", StringComparison.Ordinal))];
        string[] neither = [.. sentenceOnly.Select(line => line.Replace("Not logged in", "Signed out", StringComparison.Ordinal))];
        _fixture.Launcher.Enqueue(sentenceOnly);
        _fixture.Launcher.Enqueue(fieldOnly);
        _fixture.Launcher.Enqueue(neither);

        (await _fixture.RunAsync())[^1].ShouldBeOfType<TurnFailed>().Kind.ShouldBe(RunErrorKind.CredentialRejected);
        (await _fixture.RunAsync())[^1].ShouldBeOfType<TurnFailed>().Kind.ShouldBe(RunErrorKind.CredentialRejected);
        (await _fixture.RunAsync())[^1].ShouldBe(new TurnFailed(RunErrorKind.ProviderError, Retryable: true, RetryAfter: null, "error_result"));
    }

    [Fact]
    public async Task A_401_means_the_token_was_rejected_and_is_not_retryable()
    {
        _fixture.Launcher.Enqueue(Recorded.Turn("token-rejected-401"));

        List<ProviderEvent> events = await _fixture.RunAsync();

        events[^1].ShouldBe(new TurnFailed(RunErrorKind.CredentialRejected, Retryable: false, RetryAfter: null, "api_status_401"));
        ShouldCarryNoText(events);
    }

    [Fact]
    public async Task The_usage_limit_carries_its_reset_time()
    {
        _fixture.Launcher.Enqueue(Recorded.Turn("usage-limit-429"));
        DateTimeOffset resets = DateTimeOffset.FromUnixTimeSeconds(1796002200);

        List<ProviderEvent> events = await _fixture.RunAsync();

        events.OfType<LimitStatus>().ShouldHaveSingleItem().ShouldBe(new LimitStatus(LimitState.Rejected, resets));
        events[^1].ShouldBe(new TurnFailed(RunErrorKind.UsageLimit, Retryable: true, resets, "api_status_429"));
        ShouldCarryNoText(events);
        _fixture.Log.Lines.ShouldContain(line => line.Contains("Limit state changed: Rejected", StringComparison.Ordinal));
        _fixture.Log.Lines.ShouldNotContain(line => line.Contains("utiliz", StringComparison.OrdinalIgnoreCase) || line.Contains("resets", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task A_404_means_the_model_is_not_available()
    {
        FakeChildProcess process = _fixture.Launcher.Enqueue(Recorded.Turn("unknown-model-404"));
        process.EmitError("""[claude-code:unrecognized_model] {"model":"not-a-real-model","query_source":"sdk"}""");

        List<ProviderEvent> events = await _fixture.RunAsync();

        events[^1].ShouldBe(new TurnFailed(RunErrorKind.ModelUnavailable, Retryable: false, RetryAfter: null, "api_status_404"));
        ShouldCarryNoText(events);
        _fixture.Log.Lines.ShouldContain(line => line.Contains("CLI standard error: 82 bytes, tag unrecognized_model", StringComparison.Ordinal));
        _fixture.Log.Lines.ShouldNotContain(line => line.Contains("not-a-real-model", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("\"api_error_status\":500", "api_status_500")]
    [InlineData("\"api_error_status\":null", "error_result")]
    public async Task Any_other_error_result_is_a_retryable_provider_error(string status, string code)
    {
        string result = Recorded.Lines("completed")[^1].Replace("\"is_error\":false", "\"is_error\":true", StringComparison.Ordinal).Replace("\"api_error_status\":null", status, StringComparison.Ordinal);
        result.ShouldContain("\"subtype\":\"success\"");
        result.ShouldContain("\"is_error\":true");
        _fixture.Launcher.Enqueue([Recorded.Init(), result]);

        List<ProviderEvent> events = await _fixture.RunAsync();

        events[^1].ShouldBe(new TurnFailed(RunErrorKind.ProviderError, Retryable: true, RetryAfter: null, code));
        events.ShouldNotContain(new TurnCompleted());
    }

    [Theory]
    [InlineData("not-logged-in")]
    [InlineData("token-rejected-401")]
    [InlineData("usage-limit-429")]
    [InlineData("unknown-model-404")]
    public async Task A_result_that_says_success_and_is_an_error_is_never_a_completed_turn(string recorded)
    {
        string[] lines = Recorded.Turn(recorded);
        lines[^1].ShouldContain("\"subtype\":\"success\"");
        lines[^1].ShouldContain("\"is_error\":true");
        _fixture.Launcher.Enqueue(lines);

        List<ProviderEvent> events = await _fixture.RunAsync();

        events.ShouldNotContain(new TurnCompleted());
        events[^1].ShouldBeOfType<TurnFailed>();
        events[^2].ShouldBeOfType<UsageReported>();
    }

    [Theory]
    [InlineData(1)]
    [InlineData(137)]
    public async Task A_process_that_ends_with_no_result_is_a_retryable_failure(int exitCode)
    {
        FakeChildProcess process = _fixture.Launcher.Enqueue([Recorded.Init(), .. Recorded.Lines("completed")[..6]]);
        process.Exit(exitCode);

        List<ProviderEvent> events = await _fixture.RunAsync();

        events[^1].ShouldBe(new TurnFailed(RunErrorKind.ProcessExited, Retryable: true, RetryAfter: null, "process_exited"));
        events.OfType<MessageCompleted>().ShouldBeEmpty();
        _fixture.Log.Lines.ShouldContain(line => line.Contains($"code process_exited, api_error_status 0, exit code {exitCode}", StringComparison.Ordinal));
    }

    [Fact]
    public async Task No_init_within_the_connect_time_is_a_timeout_and_the_process_is_killed()
    {
        FakeChildProcess process = _fixture.Launcher.Enqueue();
        process.ExitsWhenInputCloses = false;
        Task<List<ProviderEvent>> turn = _fixture.RunAsync();
        await process.FirstInput.WaitAsync(TimeSpan.FromSeconds(20), TestContext.Current.CancellationToken);

        _fixture.Time.Advance(TurnTimeouts.Default.Connect - TimeSpan.FromMilliseconds(1));
        turn.IsCompleted.ShouldBeFalse();
        process.WasKilled.ShouldBeFalse();
        _fixture.Time.Advance(TimeSpan.FromMilliseconds(1));

        (await turn.WaitAsync(TimeSpan.FromSeconds(20), TestContext.Current.CancellationToken)).ShouldBe([new TurnFailed(RunErrorKind.TimedOut, Retryable: true, RetryAfter: null, "connect_timeout")]);
        process.WasKilled.ShouldBeTrue();
        _fixture.Log.Lines.ShouldContain(line => line.Contains("CLI process tree killed: timeout", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Silence_longer_than_the_idle_time_is_a_timeout_and_the_process_is_killed()
    {
        FakeChildProcess process = _fixture.Launcher.Enqueue(Recorded.Init());
        process.ExitsWhenInputCloses = false;
        await using IAsyncEnumerator<ProviderEvent> events = _fixture.Provider.StreamAsync(_fixture.Request(), _fixture.Host, TestContext.Current.CancellationToken).GetAsyncEnumerator(TestContext.Current.CancellationToken);
        (await events.MoveNextAsync()).ShouldBeTrue();
        events.Current.ShouldBeOfType<SessionStarted>();
        ValueTask<bool> next = events.MoveNextAsync();

        _fixture.Time.Advance(TurnTimeouts.Default.Idle - TimeSpan.FromMilliseconds(1));
        next.IsCompleted.ShouldBeFalse();
        _fixture.Time.Advance(TimeSpan.FromMilliseconds(1));

        (await next.AsTask().WaitAsync(TimeSpan.FromSeconds(20), TestContext.Current.CancellationToken)).ShouldBeTrue();
        events.Current.ShouldBe(new TurnFailed(RunErrorKind.TimedOut, Retryable: true, RetryAfter: null, "idle_timeout"));
        (await events.MoveNextAsync()).ShouldBeFalse();
        process.WasKilled.ShouldBeTrue();
    }

    [Theory]
    [InlineData("this is not json")]
    [InlineData("[1,2,3]")]
    [InlineData("""{"type":"result","subtype":"success"}""")]
    [InlineData("""{"type":"stream_event"}""")]
    public async Task A_line_that_should_parse_and_does_not_ends_the_turn_as_incompatible(string line)
    {
        FakeChildProcess process = _fixture.Launcher.Enqueue(Recorded.Init(), line);
        process.ExitsWhenInputCloses = false;

        List<ProviderEvent> events = await _fixture.RunAsync();

        events[^1].ShouldBe(new TurnFailed(RunErrorKind.RuntimeIncompatible, Retryable: false, RetryAfter: null, "stream_unparseable"));
        process.WasKilled.ShouldBeTrue();
    }

    [Fact]
    public async Task Lines_of_a_kind_the_adapter_does_not_know_are_ignored()
    {
        string[] recorded = Recorded.Turn("completed");
        _fixture.Launcher.Enqueue([recorded[0], """{"type":"something_new","payload":{"a":1}}""", """{"type":"system","subtype":"also_new"}""", .. recorded[1..]]);

        (await _fixture.RunAsync())[^1].ShouldBe(new TurnCompleted());
    }

    [Fact]
    public async Task What_the_cli_writes_about_itself_is_never_message_text()
    {
        foreach (string recorded in (string[])["not-logged-in", "token-rejected-401", "usage-limit-429", "unknown-model-404"])
        {
            _fixture.Launcher.Enqueue(Recorded.Turn(recorded));
            ShouldCarryNoText(await _fixture.RunAsync());
        }
    }

    private static void ShouldCarryNoText(List<ProviderEvent> events)
    {
        events.OfType<TextDelta>().ShouldBeEmpty();
        events.OfType<MessageCompleted>().ShouldBeEmpty();
        events.OfType<MessageStarted>().ShouldBeEmpty();
    }

    /// <summary>Replaces one top-level field of the recorded init, whatever its value was, or adds it.</summary>
    private static string WithField(string init, string field, string replacement)
    {
        using System.Text.Json.JsonDocument document = System.Text.Json.JsonDocument.Parse(init);
        List<string> members = [];
        foreach (System.Text.Json.JsonProperty property in document.RootElement.EnumerateObject())
        {
            if (property.Name != field)
            {
                members.Add($"\"{property.Name}\":{property.Value.GetRawText()}");
            }
        }

        members.Add(replacement);
        return "{" + string.Join(',', members) + "}";
    }
}
