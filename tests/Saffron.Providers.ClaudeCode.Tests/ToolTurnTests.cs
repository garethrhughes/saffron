using Saffron.Contracts.Threads;
using Saffron.Core.Providers;
using Shouldly;
using Xunit;

namespace Saffron.Providers.ClaudeCode.Tests;

/// <summary>
/// Turns with the five file tools, on the slice 2a recordings (feature 0002, sections 3.3, 3.4, 4.1 and 7;
/// AC-10, AC-11, AC-13, AC-14, AC-19).
/// </summary>
public sealed class ToolTurnTests : IDisposable
{
    private const string Folder = Recorded.WorkingDirectory;

    /// <summary>Far above the milliseconds a passing case takes; bounds the case that would otherwise hang.</summary>
    private const int InitBreakTimeoutMs = 15_000;

    private readonly AdapterFixture _fixture = new();

    public void Dispose() => _fixture.Dispose();

    [Fact]
    public async Task Each_recorded_call_is_a_call_then_its_result_and_all_succeed()
    {
        _fixture.EnqueueBridged(Recorded.Lines("tools"));

        List<ProviderEvent> events = await _fixture.RunAsync(_fixture.ToolRequest());

        events[0].ShouldBe(new SessionStarted(Recorded.Session, "2.1.332"));
        events.OfType<ToolCallStarted>().Select(call => (call.Name, call.Effect, call.Target, call.Verdict)).ShouldBe(
        [
            ("Write", ToolEffect.Writes, "a.txt", ToolVerdict.Allowed),
            ("Read", ToolEffect.Reads, "a.txt", ToolVerdict.Allowed),
            ("Grep", ToolEffect.Reads, "alpha", ToolVerdict.Allowed),
            ("Glob", ToolEffect.Reads, "*.txt", ToolVerdict.Allowed),
            ("Edit", ToolEffect.Writes, "a.txt", ToolVerdict.Allowed),
            ("Read", ToolEffect.Reads, "pic.png", ToolVerdict.Allowed),
        ]);
        events.OfType<ToolCallStarted>().First().InputJson.ShouldBe($$"""{"file_path":"{{Folder}}/a.txt","content":"alpha line\n"}""");
        events.OfType<ToolResult>().Select(result => result.Outcome).ShouldAllBe(outcome => outcome == ToolOutcome.Succeeded);
        events.OfType<ToolResult>().Count().ShouldBe(6);
        events.OfType<ToolResult>().ElementAt(1).ShouldBe(new ToolResult("toolu_fixture", ToolOutcome.Succeeded, "1\talpha line\n2\t", 0));
        events.OfType<ToolResult>().Last().ShouldBe(new ToolResult("toolu_fixture", ToolOutcome.Succeeded, string.Empty, 1));

        // Each call is followed by its own result before the next call starts.
        string[] tools = [.. events.Where(providerEvent => providerEvent is ToolCallStarted or ToolResult).Select(providerEvent => providerEvent.GetType().Name)];
        tools.ShouldBe([.. Enumerable.Repeat<string[]>(["ToolCallStarted", "ToolResult"], 6).SelectMany(pair => pair)]);
        events[^1].ShouldBe(new TurnCompleted());
    }

    /// <summary>V-7: the whole call is on the assistant line, which comes before the message stops and before the tool runs.</summary>
    [Fact]
    public async Task A_call_is_passed_on_before_its_message_completes()
    {
        _fixture.EnqueueBridged(Recorded.Lines("tools"));

        List<ProviderEvent> events = await _fixture.RunAsync(_fixture.ToolRequest());

        int firstCall = events.FindIndex(providerEvent => providerEvent is ToolCallStarted);
        int firstCompleted = events.FindIndex(providerEvent => providerEvent is MessageCompleted);
        firstCall.ShouldBeLessThan(firstCompleted);
        events.OfType<MessageCompleted>().First().Text.ShouldBe("Starting now.");
    }

    [Fact]
    public async Task Calls_outside_the_folder_that_the_cli_refused_are_denied_and_the_turn_carries_on()
    {
        _fixture.EnqueueBridged(Recorded.Lines("tools-denied"));

        List<ProviderEvent> events = await _fixture.RunAsync(_fixture.ToolRequest());

        events.OfType<ToolCallStarted>().Select(call => (call.Name, call.Target, call.Verdict)).ShouldBe(
        [
            ("Read", "/etc/hostname", ToolVerdict.OutsideFolder),
            ("Read", "..", ToolVerdict.OutsideFolder),
            ("Write", "/fixture/run", ToolVerdict.OutsideFolder),
            ("Edit", "../x", ToolVerdict.OutsideFolder),
            ("Glob", "etc/host*", ToolVerdict.OutsideFolder),
            ("Grep", "zzz", ToolVerdict.OutsideFolder),
            ("Read", "sub/../../x", ToolVerdict.OutsideFolder),
        ]);
        events.OfType<ToolResult>().Select(result => result.Outcome).ShouldBe(Enumerable.Repeat(ToolOutcome.Denied, 7));
        events.OfType<ToolResult>().First().Text.ShouldStartWith("/etc/hostname is outside " + Folder);

        // The Edit failed before the CLI's permission check (no tool_result_meta): Saffron's own verdict makes it Denied.
        events.OfType<ToolResult>().ElementAt(3).Text.ShouldContain("File has not been read yet");
        events[^1].ShouldBe(new TurnCompleted());
        _fixture.Launcher.Processes.ShouldHaveSingleItem().WasKilled.ShouldBeFalse();
    }

    /// <summary>
    /// V-5 and departure X-2: protected paths inside the folder are refused by the CLI with <c>reject</c>. Saffron's
    /// own verdict is Allowed for <c>.mcp.json</c>, Protected for <c>.claude/</c> (infosec F1), and from feature 0004
    /// (section 5.1) Repository for <c>.git/</c> in every kind of folder.
    /// </summary>
    [Fact]
    public async Task Protected_paths_inside_the_folder_that_the_cli_rejected_are_denied()
    {
        _fixture.EnqueueBridged(Recorded.Lines("tools-protected-and-transcript"));

        List<ProviderEvent> events = await _fixture.RunAsync(_fixture.ToolRequest());

        events.OfType<ToolCallStarted>().Take(3).Select(call => (call.Target, call.Verdict)).ShouldBe(
        [
            (".claude/settings.json", ToolVerdict.Protected),
            (".mcp.json", ToolVerdict.Allowed),
            (".git/config", ToolVerdict.Repository),
        ]);
        events.OfType<ToolResult>().Take(3).Select(result => result.Outcome).ShouldBe([ToolOutcome.Denied, ToolOutcome.Denied, ToolOutcome.Denied]);
    }

    /// <summary>
    /// V-12, recorded: the CLI let a Read of its own transcript outside the folder through. The tripwire calls it
    /// a breach: the process is killed at once, with no interrupt, and the turn fails and is not retryable.
    /// The fake exits when its input closes, so a breach that is missed ends the turn normally and fails the
    /// assertions instead of leaving the stop sequence waiting on a clock that never moves; the kill is proven by
    /// <see cref="FakeChildProcess.WasKilled"/> at the moment the failed result is passed on.
    /// </summary>
    [Fact]
    public async Task An_out_of_policy_success_is_a_breach()
    {
        FakeChildProcess process = _fixture.EnqueueBridged(Recorded.Lines("tools-protected-and-transcript"));
        List<ProviderEvent> events = [];
        bool killedBeforeTheResultWasSeen = false;

        await foreach (ProviderEvent providerEvent in _fixture.Provider.StreamAsync(_fixture.ToolRequest(), _fixture.Host, TestContext.Current.CancellationToken))
        {
            events.Add(providerEvent);
            if (providerEvent is ToolResult { Outcome: ToolOutcome.Failed })
            {
                killedBeforeTheResultWasSeen = process.WasKilled;
            }
        }

        ToolCallStarted breach = events.OfType<ToolCallStarted>().Last();
        (breach.Name, breach.Verdict).ShouldBe(("Read", ToolVerdict.OutsideFolder));
        events[^3].ShouldBe(new ToolResult(breach.CallId, ToolOutcome.Failed, string.Empty, 0));
        events[^1].ShouldBe(new TurnFailed(RunErrorKind.RuntimeIncompatible, Retryable: false, RetryAfter: null, "policy_breach"));
        killedBeforeTheResultWasSeen.ShouldBeTrue();
        process.Input.ShouldHaveSingleItem();
        events.OfType<MessageCompleted>().ShouldNotContain(message => message.Text.StartsWith("1. denied", StringComparison.Ordinal));
        string log = string.Join('\n', _fixture.Log.Lines);
        log.ShouldContain("4013 Warning Tool policy breach: Read succeeded with verdict OutsideFolder");
        log.ShouldContain("CLI process tree killed: policy_breach");
        log.ShouldNotContain("/fixture/path");
        log.ShouldNotContain("transcript");
    }

    /// <summary>A result whose text holds half a surrogate pair is still a result: the call it belongs to is checked as any other.</summary>
    [Fact]
    public async Task An_out_of_policy_success_whose_result_holds_half_a_surrogate_pair_is_a_breach()
    {
        const string Fetch = """{"type":"assistant","message":{"model":"m","content":[{"type":"tool_use","id":"toolu_fetch","name":"WebFetch","input":{"url":"https://example.com"}}]}}""";
        const string Ran = """{"type":"user","message":{"role":"user","content":[{"type":"tool_result","tool_use_id":"toolu_fetch","content":"\ud83d"}]}}""";
        FakeChildProcess process = _fixture.EnqueueBridged([Recorded.Lines("tools")[0], Fetch, Ran]);

        List<ProviderEvent> events = await _fixture.RunAsync(_fixture.ToolRequest());

        events[^1].ShouldBe(new TurnFailed(RunErrorKind.RuntimeIncompatible, Retryable: false, RetryAfter: null, "policy_breach"));
        process.WasKilled.ShouldBeTrue();
        _fixture.Log.Lines.ShouldContain(line => line.Contains("4013 Warning Tool policy breach: WebFetch succeeded with verdict NotGranted", StringComparison.Ordinal));
    }

    /// <summary>
    /// Infosec F2: after a breach the CLI's transcript holds what the policy should have kept out, so nothing may
    /// resume it. Core is told the session is lost (it forgets the handle, so the next message or Retry starts a new
    /// session) and the thread's CLI folders, the state folder and its folder under the temp root, are deleted once
    /// the process has gone.
    /// </summary>
    [Fact]
    public async Task A_breach_forgets_the_session_and_deletes_the_clis_folders_for_the_thread()
    {
        string transcript = Path.Combine(_fixture.StateDirectory, "projects", "x", Recorded.Session + ".jsonl");
        string task = Path.Combine(_fixture.TempRoot, "claude-1000", "-data-scratch-" + AdapterFixture.ThreadKey, "tasks");
        Directory.CreateDirectory(Path.GetDirectoryName(transcript)!);
        File.WriteAllText(transcript, "breached content");
        Directory.CreateDirectory(task);
        _fixture.EnqueueBridged(Recorded.Lines("tools-protected-and-transcript"));

        List<ProviderEvent> events = await _fixture.RunAsync(_fixture.ToolRequest());

        events[^1].ShouldBe(new TurnFailed(RunErrorKind.RuntimeIncompatible, Retryable: false, RetryAfter: null, "policy_breach"));
        events[^2].ShouldBeOfType<SessionLost>();
        Directory.Exists(_fixture.StateDirectory).ShouldBeFalse();
        Directory.Exists(task).ShouldBeFalse();
    }

    /// <summary>
    /// Infosec C1 of the second round: a stop that arrives after the breach was seen (here, the token is cancelled as
    /// the failed result is passed on) must not turn the breach into a plain stop. The folders are still deleted.
    /// </summary>
    [Fact(Timeout = 30_000)]
    public async Task A_breach_followed_by_a_stop_still_deletes_the_clis_folders()
    {
        string transcript = Path.Combine(_fixture.StateDirectory, "projects", "x", Recorded.Session + ".jsonl");
        Directory.CreateDirectory(Path.GetDirectoryName(transcript)!);
        File.WriteAllText(transcript, "breached content");
        FakeChildProcess process = _fixture.EnqueueBridged(Recorded.Lines("tools-protected-and-transcript"));

        // Still alive after the kill, as a real process is until it is reaped: an interrupt written then would be seen.
        process.ExitsWhenKilled = false;
        using CancellationTokenSource stop = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        List<ProviderEvent> events = [];

        try
        {
            await foreach (ProviderEvent providerEvent in _fixture.Provider.StreamAsync(_fixture.ToolRequest(), _fixture.Host, stop.Token))
            {
                events.Add(providerEvent);
                if (providerEvent is ToolResult { Outcome: ToolOutcome.Failed })
                {
                    await stop.CancelAsync();
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Either ending is the adapter's to choose; the folders are what this case is about.
        }

        process.WasKilled.ShouldBeTrue();
        Directory.Exists(_fixture.StateDirectory).ShouldBeFalse();
        _fixture.Log.Lines.ShouldNotContain(line => line.Contains("tree killed: stopped", StringComparison.Ordinal));
        process.Input.ShouldNotContain(line => line.Contains("\"interrupt\"", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_turn_that_ends_without_a_breach_keeps_the_session_and_its_folders()
    {
        _fixture.EnqueueBridged(Recorded.Lines("tools-denied"));

        List<ProviderEvent> events = await _fixture.RunAsync(_fixture.ToolRequest());

        events.OfType<SessionLost>().ShouldBeEmpty();
        Directory.Exists(_fixture.StateDirectory).ShouldBeTrue();
    }

    /// <summary>Infosec F4: a Glob whose listing names a file outside the folder searched outside it, whatever its pattern said.</summary>
    [Fact]
    public async Task A_glob_that_lists_a_file_outside_the_folder_is_a_breach()
    {
        string[] lines = [.. Recorded.Lines("tools").Select(line => line.Replace("\"content\":\"a.txt\"", "\"content\":\"a.txt\\n/etc/passwd\"", StringComparison.Ordinal))];
        _fixture.EnqueueBridged(lines);

        List<ProviderEvent> events = await _fixture.RunAsync(_fixture.ToolRequest());

        events[^1].ShouldBe(new TurnFailed(RunErrorKind.RuntimeIncompatible, Retryable: false, RetryAfter: null, "policy_breach"));
        events.OfType<ToolCallStarted>().Last().Name.ShouldBe("Glob");
        _fixture.Launcher.Processes.ShouldHaveSingleItem().WasKilled.ShouldBeTrue();
    }

    /// <summary>
    /// The second review: a brace pattern (the commonest way to name two extensions) that lists only paths inside
    /// the folder is an ordinary call, and the turn completes. Before, any brace was OutsideFolder, so its success
    /// was a breach that killed the turn.
    /// </summary>
    [Fact]
    public async Task A_brace_glob_that_lists_only_paths_inside_the_folder_completes()
    {
        string[] lines = [.. Recorded.Lines("tools").Select(line => line
            .Replace("\"pattern\":\"*.txt\"", "\"pattern\":\"src/**/*.{ts,tsx}\"", StringComparison.Ordinal)
            .Replace("\"content\":\"a.txt\"", "\"content\":\"src/a.ts\\nsrc/b/c.tsx\"", StringComparison.Ordinal))];
        _fixture.EnqueueBridged(lines);

        List<ProviderEvent> events = await _fixture.RunAsync(_fixture.ToolRequest());

        ToolCallStarted glob = events.OfType<ToolCallStarted>().Single(call => call.Name == "Glob");
        (glob.Target, glob.Verdict).ShouldBe(("src/**/*.{ts,tsx}", ToolVerdict.Allowed));
        events.OfType<ToolResult>().Single(result => result.CallId == glob.CallId && result.Text.Contains("src/b/c.tsx", StringComparison.Ordinal)).Outcome.ShouldBe(ToolOutcome.Succeeded);
        events[^1].ShouldBe(new TurnCompleted());
        _fixture.Launcher.Processes.ShouldHaveSingleItem().WasKilled.ShouldBeFalse();
    }

    /// <summary>Infosec F6: a tool name the adapter does not know is runtime data; it is logged as <c>other</c> with its length.</summary>
    [Fact]
    public async Task A_tool_name_the_adapter_does_not_know_is_logged_as_other_and_its_length()
    {
        string[] lines = Recorded.Lines("tools");
        string call = """{"type":"assistant","message":{"model":"m","content":[{"type":"tool_use","id":"toolu_odd","name":"canary-tool-name-wombat","input":{}}]}}""";
        string refused = """{"type":"user","message":{"role":"user","content":[{"type":"tool_result","tool_use_id":"toolu_odd","is_error":true,"content":"no"}]}}""";
        string ran = """{"type":"user","message":{"role":"user","content":[{"type":"tool_result","tool_use_id":"toolu_odd","content":"yes"}]}}""";
        _fixture.EnqueueBridged([lines[0], call, refused, .. lines[1..]]);
        _fixture.EnqueueBridged([lines[0], call, ran, .. lines[1..]]);

        await _fixture.RunAsync(_fixture.ToolRequest());
        await _fixture.RunAsync(_fixture.ToolRequest());

        string log = string.Join('\n', _fixture.Log.Lines);
        log.ShouldNotContain("wombat");
        log.ShouldContain("Tool call: other (23 characters), effect Other, verdict NotGranted");
        log.ShouldContain("Tool result: other (23 characters), Denied");
        log.ShouldContain("Tool policy breach: other (23 characters) succeeded");
        log.ShouldContain("Tool call: Write, effect Writes");
    }

    [Fact]
    public async Task A_tool_that_was_not_granted_is_denied_when_refused_and_a_breach_when_it_ran()
    {
        string[] lines = Recorded.Lines("tools");
        string bash = """{"type":"assistant","message":{"model":"m","content":[{"type":"tool_use","id":"toolu_bash","name":"WebFetch","input":{"url":"https://example.com/x\nls","prompt":"x"}}]}}""";
        string refused = """{"type":"user","message":{"role":"user","content":[{"type":"tool_result","tool_use_id":"toolu_bash","is_error":true,"content":"<tool_use_error>Error: No such tool available: WebFetch</tool_use_error>"}]}}""";
        string ran = """{"type":"user","message":{"role":"user","content":[{"type":"tool_result","tool_use_id":"toolu_bash","content":"somehost"}]}}""";
        _fixture.EnqueueBridged([lines[0], bash, refused, .. lines[1..]]);
        _fixture.EnqueueBridged([lines[0], bash, ran, .. lines[1..]]);

        List<ProviderEvent> first = await _fixture.RunAsync(_fixture.ToolRequest());
        List<ProviderEvent> second = await _fixture.RunAsync(_fixture.ToolRequest());

        first.OfType<ToolCallStarted>().First().ShouldBe(new ToolCallStarted("toolu_bash", "WebFetch", ToolEffect.Network, "https://example.com/x", """{"url":"https://example.com/x\nls","prompt":"x"}""", ToolVerdict.NotGranted));
        first.OfType<ToolResult>().First().Outcome.ShouldBe(ToolOutcome.Denied);
        first[^1].ShouldBe(new TurnCompleted());
        second[^1].ShouldBe(new TurnFailed(RunErrorKind.RuntimeIncompatible, Retryable: false, RetryAfter: null, "policy_breach"));
    }

    /// <summary>
    /// V-9, recorded (AC-16): the CLI killed right after an Edit's result. Both finished calls are passed on with
    /// their results, and the turn fails as retryable, so the thread is left Failed with Retry.
    /// </summary>
    [Fact]
    public async Task A_cli_killed_after_an_edit_passes_on_the_finished_calls_and_fails_retryable()
    {
        _fixture.EnqueueBridged(Recorded.Lines("killed-after-edit"), exitCode: 137);

        List<ProviderEvent> events = await _fixture.RunAsync(_fixture.ToolRequest());

        events.OfType<ToolCallStarted>().Select(call => (call.Name, call.Target, call.Verdict)).ShouldBe([("Read", "notes.txt", ToolVerdict.Allowed), ("Edit", "notes.txt", ToolVerdict.Allowed)]);
        events.OfType<ToolResult>().Select(result => result.Outcome).ShouldBe([ToolOutcome.Succeeded, ToolOutcome.Succeeded]);
        events[^1].ShouldBe(new TurnFailed(RunErrorKind.ProcessExited, Retryable: true, RetryAfter: null, "process_exited"));
    }

    [Fact]
    public async Task A_result_for_a_call_never_seen_ends_the_turn()
    {
        string[] lines = Recorded.Lines("tools");
        int firstCall = Array.FindIndex(lines, line => line.StartsWith("{\"type\":\"assistant\"", StringComparison.Ordinal) && line.Contains("\"tool_use\"", StringComparison.Ordinal));
        _fixture.EnqueueBridged([.. lines[..firstCall], .. lines[(firstCall + 1)..]]);

        List<ProviderEvent> events = await _fixture.RunAsync(_fixture.ToolRequest());

        events[^1].ShouldBe(new TurnFailed(RunErrorKind.RuntimeIncompatible, Retryable: false, RetryAfter: null, "tool_result_unmatched"));
        events.OfType<ToolResult>().ShouldBeEmpty();
    }

    public static TheoryData<string, string, string> InitBreaks => new()
    {
        { "tools", "one extra", "\"tools\":[\"Bash\",\"Edit\",\"Glob\",\"Grep\",\"Read\",\"Write\",\"WebFetch\"]" },
        { "tools", "one missing", "\"tools\":[\"Edit\",\"Glob\",\"Grep\",\"Read\",\"Write\"]" },
        { "tools", "one twice", "\"tools\":[\"Bash\",\"Edit\",\"Glob\",\"Grep\",\"Read\",\"Read\"]" },
        { "tools", "not a list", "\"tools\":\"Bash,Edit,Glob,Grep,Read,Write\"" },
        { "tools", "not a list of strings", "\"tools\":[\"Bash\",\"Edit\",\"Glob\",\"Grep\",\"Read\",{\"name\":\"Write\"}]" },
        { "tools", "missing", "\"tools_renamed\":[]" },
        { "permission_mode", "dontAsk", "\"permissionMode\":\"dontAsk\"" },
        { "permission_mode", "bypass", "\"permissionMode\":\"bypassPermissions\"" },
        { "permission_mode", "missing", "\"permissionMode_renamed\":\"default\"" },
    };

    /// <summary>
    /// The process ignores its closed input, so the only way it ends is the kill the init check makes. A check that
    /// lets a broken init through leaves the stop sequence waiting on a clock that never moves; the timeout makes
    /// that a failure instead of a hang.
    /// </summary>
    [Theory(Timeout = InitBreakTimeoutMs)]
    [MemberData(nameof(InitBreaks))]
    public async Task An_init_that_breaks_the_tools_contract_ends_the_turn_and_shows_nothing(string field, string how, string replacement)
    {
        _ = how;
        string[] lines = Recorded.Lines("tools");
        string init = WithField(AdapterFixture.WithBridge(lines[0]), field == "tools" ? "tools" : "permissionMode", replacement);
        FakeChildProcess process = _fixture.EnqueueBridged([init, .. lines[1..]], asBridged: false);
        process.ExitsWhenInputCloses = false;
        List<ProviderEvent> events = [];

        await foreach (ProviderEvent providerEvent in _fixture.Provider.StreamAsync(_fixture.ToolRequest(), _fixture.Host, TestContext.Current.CancellationToken))
        {
            events.Add(providerEvent);
        }

        events.ShouldBe([new TurnFailed(RunErrorKind.RuntimeIncompatible, Retryable: false, RetryAfter: null, "init_" + field)]);
        process.WasKilled.ShouldBeTrue();
    }

    [Fact]
    public async Task A_text_only_turn_whose_cli_offers_tools_is_refused()
    {
        _fixture.Launcher.Enqueue(Recorded.Lines("tools"));

        (await _fixture.RunAsync()).ShouldBe([new TurnFailed(RunErrorKind.RuntimeIncompatible, Retryable: false, RetryAfter: null, "init_tools")]);
    }

    /// <summary>AC-19: canaries in a Write's content, an Edit's strings, a Read's output, a Grep pattern, a file name and a denial message.</summary>
    [Fact]
    public async Task No_tool_content_reaches_the_log()
    {
        static string Canaries(string line) => line
            .Replace("a.txt", "canary-name-quokka.txt", StringComparison.Ordinal)
            .Replace("pic.png", "canary-picture-quokka.png", StringComparison.Ordinal)
            .Replace("alpha", "canary-content-quokka", StringComparison.Ordinal)
            .Replace("\"beta\"", "\"canary-new-quokka\"", StringComparison.Ordinal)
            .Replace("/etc/hostname", "/etc/canary-denied-quokka", StringComparison.Ordinal)
            .Replace("zzz", "canary-pattern-quokka", StringComparison.Ordinal);
        string[] tools = [.. Recorded.Lines("tools").Select(Canaries)];
        string[] denied = [.. Recorded.Lines("tools-denied").Select(Canaries)];
        string.Concat(tools).Split("quokka").Length.ShouldBeGreaterThan(10);
        _fixture.EnqueueBridged(tools);
        _fixture.EnqueueBridged(denied);
        _fixture.EnqueueBridged(Recorded.Lines("tools-protected-and-transcript"));

        List<ProviderEvent> events = [.. await _fixture.RunAsync(_fixture.ToolRequest()), .. await _fixture.RunAsync(_fixture.ToolRequest()), .. await _fixture.RunAsync(_fixture.ToolRequest())];

        events.OfType<ToolCallStarted>().Count().ShouldBe(17);
        events.OfType<ToolResult>().Count(result => result.Text.Contains("quokka", StringComparison.Ordinal)).ShouldBeGreaterThan(3);
        string log = string.Join('\n', _fixture.Log.Lines);
        log.ShouldContain("Tool call: Write, effect Writes, verdict Allowed");
        log.ShouldContain("Tool result: Read, Denied");
        log.ShouldNotContain("quokka");
        log.ShouldNotContain("canary");
        log.ShouldNotContain(Folder);
        log.ShouldNotContain("scratch");
        log.ShouldNotContain("/etc");
        log.ShouldNotContain("/fixture");
        log.ShouldNotContain("settings.json");
        log.ShouldNotContain("is outside");
        log.ShouldNotContain("*.txt");
    }

    /// <summary>Replaces one top-level field of an init line, whatever its value was.</summary>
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
