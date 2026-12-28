using Saffron.Core.Providers;
using Saffron.Core.Secrets;
using Saffron.Providers.ClaudeCode.Processes;
using Shouldly;
using Xunit;

namespace Saffron.Providers.ClaudeCode.Tests;

/// <summary>
/// Feature 0029, AC-3 and AC-8 (ADR 0070): the title call is the text-only turn's contract on the small model, with no tools, no
/// bridge, no session kept or resumed, no project files and an empty folder of Saffron's own; it uses the turns' credential and
/// pinned CLI, and does not start anything when either is missing. Checked as data against a fake process, never a live call.
/// </summary>
public sealed class TitleCallTests : IDisposable
{
    private readonly AdapterFixture _fixture = new();

    public void Dispose() => _fixture.Dispose();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private string Folder => Path.Combine(_fixture.Root, "scratch", "title-key");

    private string State => Path.Combine(_fixture.Root, "provider", "claude", "threads", "title-key");

    private TitleRequest Request() => new()
    {
        Message = "Write a short title for the task below.\n\n```text\nFix the login redirect\n```\n",
        WorkingDirectory = Folder,
        ProviderStateDirectory = State,
        Credential = ClaudeCredentialScheme.Token,
        Runtime = _fixture.Pin(),
    };

    /// <summary>The next CLI answers with the recorded completed turn, under the session id and folder it was started with.</summary>
    private void AnswersWith(string recording = "completed") =>
        _fixture.Launcher.EnqueueFor(start =>
        {
            string session = SessionOf(start);
            return [Recorded.Init(session, start.WorkingDirectory), .. Recorded.Lines(recording, session, start.WorkingDirectory)];
        });

    private static string SessionOf(ProcessStart start)
    {
        List<string> arguments = [.. start.Arguments];
        return arguments[arguments.IndexOf("--session-id") + 1];
    }

    private Task<TitleReply?> CallAsync(TitleRequest? request = null, ITurnHost? host = null) =>
        ((IProvider)_fixture.Provider).TitleAsync(request ?? Request(), host ?? _fixture.Host, Token);

    [Fact]
    public async Task The_arguments_are_the_text_only_contract_on_haiku_with_no_session_kept()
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
            "--no-session-persistence",
            "--model", "haiku",
            "--session-id", SessionOf(start),
        ]);
        Guid.TryParse(SessionOf(start), out _).ShouldBeTrue();
    }

    /// <summary>Only a check stops at the provider's refusal: a title runs nothing, so the one the program goes on to give will do.</summary>
    [Fact]
    public async Task A_refusal_by_the_provider_does_not_end_a_title_call()
    {
        _fixture.Launcher.EnqueueFor(start =>
        {
            string session = SessionOf(start);
            string[] lines = Recorded.Lines("completed", session, start.WorkingDirectory);
            return
            [
                Recorded.Init(session, start.WorkingDirectory),
                lines.Single(line => line.Contains("\"type\":\"message_start\"", StringComparison.Ordinal)),
                """{"type":"stream_event","event":{"type":"message_delta","delta":{"stop_reason":"refusal"}}}""",
                .. lines[..^1],
                lines[^1].Replace("\"stop_reason\":\"end_turn\"", "\"stop_reason\":\"refusal\"", StringComparison.Ordinal),
            ];
        });

        TitleReply reply = (await CallAsync()).ShouldNotBeNull();

        reply.FailureCode.ShouldBeNull();
        reply.Text.ShouldNotBeNullOrEmpty();
    }

    [Fact]
    public async Task There_is_no_bridge_no_tool_no_resume_and_no_project()
    {
        AnswersWith();

        await CallAsync();

        ProcessStart start = _fixture.Launcher.Starts.ShouldHaveSingleItem();
        start.Arguments.ShouldNotContain("--mcp-config");
        start.Arguments.ShouldNotContain("--permission-prompt-tool");
        start.Arguments.ShouldNotContain("--resume");
        start.Arguments.ShouldNotContain("--add-dir");
        start.Arguments.ShouldNotContain("--append-system-prompt-file");
        start.Arguments.ShouldNotContain("--json-schema");
        start.Environment.ShouldNotContainKey(SpawnContract.BridgeEndpointVariable);
        start.Environment.ShouldNotContainKey(SpawnContract.BridgeCapabilityVariable);
        _fixture.Hub.Runs.ShouldBeEmpty();
    }

    [Fact]
    public async Task It_runs_in_the_empty_folder_it_was_given_with_its_own_state_folder_and_the_turns_token()
    {
        AnswersWith();

        await CallAsync();

        ProcessStart start = _fixture.Launcher.Starts.ShouldHaveSingleItem();
        start.WorkingDirectory.ShouldBe(Folder);
        Directory.Exists(Folder).ShouldBeTrue();
        Directory.EnumerateFileSystemEntries(Folder).ShouldBeEmpty();
        start.Environment[SpawnContract.ConfigDirectoryVariable].ShouldBe(State);
        start.Environment[SpawnContract.TokenVariable].ShouldBe(StubTurnHost.Token);
        (start.Environment["GIT_DIR"], start.Environment["GIT_WORK_TREE"]).ShouldBe((Path.Combine(AdapterFixture.DataDirectory, SpawnContract.NoRepositoryFolder), Folder));
    }

    [Fact]
    public async Task The_message_is_written_as_the_one_user_line()
    {
        AnswersWith();

        await CallAsync();

        _fixture.Launcher.Processes.ShouldHaveSingleItem().Input[0].ShouldBe(SpawnContract.UserLine(Request().Message));
    }

    [Fact]
    public async Task The_answer_is_handed_back_raw_for_Core_to_clean()
    {
        AnswersWith();

        TitleReply? reply = await CallAsync();

        reply.ShouldNotBeNull();
        reply.FailureCode.ShouldBeNull();
        reply.Text.ShouldNotBeNull();
        reply.Text.ShouldStartWith("1\n2\n3");
    }

    [Fact]
    public async Task A_failed_call_is_a_code_with_no_answer()
    {
        AnswersWith("token-rejected-401");

        TitleReply? reply = await CallAsync();

        reply.ShouldNotBeNull();
        reply.Text.ShouldBeNull();
        reply.FailureCode.ShouldNotBeNullOrEmpty();
    }

    [Fact]
    public async Task With_no_pinned_program_nothing_is_started()
    {
        AnswersWith();

        TitleReply? reply = await CallAsync(Request() with { Runtime = null });

        reply.ShouldBe(new TitleReply(null, "runtime_not_pinned"));
        _fixture.Launcher.Starts.ShouldBeEmpty();
    }

    [Fact]
    public async Task An_untested_version_the_user_did_not_allow_is_not_started()
    {
        AnswersWith();

        TitleReply? reply = await CallAsync(Request() with { Runtime = _fixture.Pin(version: "9.9.9") });

        reply.ShouldBe(new TitleReply(null, "runtime_untested"));
        _fixture.Launcher.Starts.ShouldBeEmpty();
    }

    [Fact]
    public async Task With_no_credential_nothing_is_started()
    {
        AnswersWith();

        TitleReply? reply = await CallAsync(host: new StubTurnHost(new SecretNotFound()));

        reply.ShouldBe(new TitleReply(null, "credential_missing"));
        _fixture.Launcher.Starts.ShouldBeEmpty();
    }

    /// <summary>Issue #38: the title call's init is held to the same check as a turn's, so a plugin that is not the CLI's own ends it.</summary>
    [Fact]
    public async Task A_plugin_that_is_not_the_clis_own_ends_the_title_call()
    {
        _fixture.Launcher.EnqueueFor(start =>
        {
            string session = SessionOf(start);
            string init = Recorded.Init(session, start.WorkingDirectory).Replace("\"source\":\"cc-plugin-privacy@builtin\"", "\"source\":\"cc-plugin-privacy@market\"", StringComparison.Ordinal);
            return [init, .. Recorded.Lines("completed", session, start.WorkingDirectory)];
        });

        (await CallAsync()).ShouldBe(new TitleReply(null, "init_plugins"));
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
        Task<TitleReply?> call = CallAsync(Request() with { Timeouts = begun ? new TurnTimeouts(other, limit) : new TurnTimeouts(limit, other) });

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

        TitleReply reply = (await CallAsync(working ? Request() with { WorkingDirectory = blocked } : Request() with { ProviderStateDirectory = blocked })).ShouldNotBeNull();

        reply.Text.ShouldBeNull();
        reply.FailureCode.ShouldBe("title_io_failed");
        _fixture.Launcher.Starts.ShouldBeEmpty();
    }

    [Fact]
    public async Task Any_other_failure_is_a_code_too()
    {
        _fixture.Launcher.EnqueueFor(_ => throw new InvalidOperationException("not foreseen"));

        (await CallAsync()).ShouldNotBeNull().FailureCode.ShouldBe("title_failed");
        FailureIsLoggedByItsTypeAlone();
    }

    private void FailureIsLoggedByItsTypeAlone()
    {
        _fixture.Log.Lines.ShouldContain(line => line.Contains("4028 Warning A title or approval call failed in a way nobody foresaw: InvalidOperationException", StringComparison.Ordinal));
        _fixture.Log.Lines.ShouldNotContain(line => line.Contains("not foreseen", StringComparison.Ordinal));
    }

    /// <summary>Infosec N-13: only the caller cancels a call. Something inside that is cancelled by itself is a failure like any other.</summary>
    [Fact]
    public async Task A_cancellation_the_caller_did_not_ask_for_is_a_code()
    {
        _fixture.Launcher.EnqueueFor(_ => throw new OperationCanceledException("not the caller's"));

        TitleReply reply = (await CallAsync()).ShouldNotBeNull();

        (reply.Text, reply.FailureCode).ShouldBe((null, "title_failed"));
    }

    [Fact]
    public async Task Cancelling_stops_the_call_and_its_process()
    {
        FakeChildProcess process = new() { AnswerToInterrupt = Recorded.Lines("interrupted") };
        _fixture.Launcher.EnqueueProcess(process);
        using CancellationTokenSource stop = new();
        Task<TitleReply?> call = ((IProvider)_fixture.Provider).TitleAsync(Request(), _fixture.Host, stop.Token);
        await process.FirstInput.WaitAsync(Saffron.Engine.Testing.Patience.Limit, Token);

        await stop.CancelAsync();

        await Should.ThrowAsync<OperationCanceledException>(() => call.WaitAsync(Saffron.Engine.Testing.Patience.Limit, Token));
        process.HasExited.ShouldBeTrue();
    }

    [Fact]
    public async Task The_title_call_does_not_change_the_turn_contract_version()
    {
        AnswersWith();

        await CallAsync();

        _fixture.Provider.RuntimeContractVersion.ShouldBe(14);
    }
}
