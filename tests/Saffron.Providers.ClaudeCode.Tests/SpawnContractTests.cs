using Saffron.Contracts.Threads;
using Saffron.Core.Providers;
using Saffron.Providers.ClaudeCode.Processes;
using Shouldly;
using Xunit;

namespace Saffron.Providers.ClaudeCode.Tests;

/// <summary>What the child process is started with (feature brief 0001, sections 4.1 and 4.2; AC-5, AC-6, AC-7, AC-14).</summary>
public sealed class SpawnContractTests : IDisposable
{
    private readonly AdapterFixture _fixture = new();

    public void Dispose() => _fixture.Dispose();

    [Fact]
    public async Task Arguments_are_exactly_the_contract()
    {
        _fixture.Launcher.Enqueue(Recorded.Turn("completed"));

        await _fixture.RunAsync();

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
            "--model", "sonnet",
            "--session-id", Recorded.Session,
        ]);
        start.WorkingDirectory.ShouldBe(Recorded.WorkingDirectory);
    }

    [Fact]
    public async Task A_later_turn_resumes_the_session_by_its_handle_from_the_same_folders()
    {
        _fixture.Launcher.Enqueue(Recorded.Turn("completed"));

        await _fixture.RunAsync(_fixture.Request(new ResumeSession(Recorded.Session)));

        ProcessStart start = _fixture.Launcher.Starts.ShouldHaveSingleItem();
        start.Arguments.TakeLast(2).ShouldBe(["--resume", Recorded.Session]);
        start.Arguments.ShouldNotContain("--session-id");
        start.Arguments.Count.ShouldBe(17);
        start.WorkingDirectory.ShouldBe(Recorded.WorkingDirectory);
        start.Environment["CLAUDE_CONFIG_DIR"].ShouldBe(_fixture.StateDirectory);
    }

    [Fact]
    public async Task Environment_is_built_from_the_list_only()
    {
        _fixture.Options = _fixture.Options with
        {
            PassThroughEnvironment = new Dictionary<string, string>
            {
                ["PATH"] = "/opt/tools/bin:/usr/bin",
                ["HOME"] = "/home/someone",
                ["https_proxy"] = "http://proxy.example.test:3128",
                ["TZ"] = "",
                ["CLAUDE_CODE_USE_BEDROCK"] = "1",
                ["CLAUDE_CONFIG_DIR"] = "/home/someone/.claude",
                ["ANTHROPIC_API_KEY"] = "inherited-key",
                ["DBUS_SESSION_BUS_ADDRESS"] = "unix:path=/run/user/1000/bus",
                ["XDG_RUNTIME_DIR"] = "/run/user/1000",
                ["GITHUB_TOKEN"] = "inherited-token",
            },
        };
        _fixture.Launcher.Enqueue(Recorded.Turn("completed"));

        await _fixture.RunAsync();

        _fixture.Launcher.Starts.ShouldHaveSingleItem().Environment.OrderBy(pair => pair.Key, StringComparer.Ordinal).ShouldBe(new Dictionary<string, string>
        {
            ["CLAUDE_CODE_DISABLE_AUTO_MEMORY"] = "1",
            ["CLAUDE_CODE_DISABLE_CLAUDE_MDS"] = "1",
            ["CLAUDE_CODE_DISABLE_NONESSENTIAL_TRAFFIC"] = "1",
            ["CLAUDE_CODE_OAUTH_TOKEN"] = StubTurnHost.Token,
            ["CLAUDE_CODE_SUBPROCESS_ENV_SCRUB"] = "1",
            ["CLAUDE_CONFIG_DIR"] = _fixture.StateDirectory,
            ["DISABLE_ERROR_REPORTING"] = "1",
            ["DISABLE_TELEMETRY"] = "1",
            ["HOME"] = "/home/someone",
            ["PATH"] = "/opt/tools/bin:/usr/bin",
            ["https_proxy"] = "http://proxy.example.test:3128",
        }.OrderBy(pair => pair.Key, StringComparer.Ordinal));
    }

    [Fact]
    public void Only_the_named_variables_are_captured_from_the_apps_environment()
    {
        Dictionary<string, string?> process = new()
        {
            ["PATH"] = "/usr/bin",
            ["LANG"] = "",
            ["NO_PROXY"] = "localhost",
            ["CLAUDE_CODE_OAUTH_TOKEN"] = "the-owners-own-token",
            ["ANTHROPIC_BASE_URL"] = "https://example.test",
            ["SSH_AUTH_SOCK"] = "/run/user/1000/ssh",
        };
        List<string> asked = [];

        IReadOnlyDictionary<string, string> captured = SpawnContract.CapturePassThrough(name =>
        {
            asked.Add(name);
            return process.GetValueOrDefault(name);
        });

        captured.OrderBy(pair => pair.Key, StringComparer.Ordinal).ShouldBe(new Dictionary<string, string> { ["NO_PROXY"] = "localhost", ["PATH"] = "/usr/bin" }.OrderBy(pair => pair.Key, StringComparer.Ordinal));
        asked.ShouldBe(SpawnContract.PassThroughNames);
        asked.ShouldBe(
        [
            "PATH", "HOME", "USER", "LOGNAME", "LANG", "LC_ALL", "LC_CTYPE", "TZ", "TMPDIR", "SSL_CERT_FILE", "SSL_CERT_DIR", "NODE_EXTRA_CA_CERTS",
            "HTTPS_PROXY", "HTTP_PROXY", "ALL_PROXY", "NO_PROXY", "https_proxy", "http_proxy", "all_proxy", "no_proxy",
        ]);
    }

    [Fact]
    public async Task The_one_line_written_to_standard_input_is_the_users_message()
    {
        FakeChildProcess process = _fixture.Launcher.Enqueue(Recorded.Turn("completed"));

        await _fixture.RunAsync(_fixture.Request(message: "Say \"hi\"\nplease"));

        string line = process.Input.ShouldHaveSingleItem();
        line.ShouldNotContain('\n');
        using System.Text.Json.JsonDocument written = System.Text.Json.JsonDocument.Parse(line);
        written.RootElement.GetProperty("message").GetProperty("content")[0].GetProperty("text").GetString().ShouldBe("Say \"hi\"\nplease");
        string shape = System.Text.RegularExpressions.Regex.Replace(line, "\"text\":\"Say.*please\"", "\"text\":\"…\"");
        shape.ShouldBe("""{"type":"user","message":{"role":"user","content":[{"type":"text","text":"…"}]}}""");
    }

    [Fact]
    public async Task A_seeded_token_is_found_nowhere_but_the_child_environment()
    {
        FakeChildProcess process = _fixture.Launcher.Enqueue(Recorded.Turn("completed"));
        process.EmitError("[claude-code:some_tag] a diagnostic that happens to hold " + StubTurnHost.Token);

        await _fixture.RunAsync(_fixture.Request(message: "A message with the canary-phrase-marmot"));

        ProcessStart start = _fixture.Launcher.Starts.ShouldHaveSingleItem();
        start.Environment.Where(pair => pair.Value.Contains(StubTurnHost.Token, StringComparison.Ordinal)).Select(pair => pair.Key).ShouldBe(["CLAUDE_CODE_OAUTH_TOKEN"]);
        start.Arguments.ShouldNotContain(argument => argument.Contains(StubTurnHost.Token, StringComparison.Ordinal));
        start.FileName.ShouldNotContain(StubTurnHost.Token);
        process.Input.ShouldNotContain(line => line.Contains(StubTurnHost.Token, StringComparison.Ordinal));
        string log = string.Join('\n', _fixture.Log.Lines);
        log.ShouldNotContain(StubTurnHost.Token);
        log.ShouldNotContain("canary-phrase-marmot");
        log.ShouldNotContain("a diagnostic");
        log.ShouldNotContain(_fixture.Root);
        log.ShouldNotContain(AdapterFixture.Executable);
        log.ShouldNotContain("1\n2\n3");
        log.ShouldContain("tag some_tag");
        Directory.EnumerateFiles(_fixture.Root, "*", SearchOption.AllDirectories).ShouldBeEmpty();
        _fixture.Host.Reads.ShouldBe(1);
    }

    [Fact]
    public void A_turn_that_grants_a_tool_is_refused_before_anything_is_started()
    {
        Should.Throw<NotSupportedException>(() => _fixture.Provider.StreamAsync(_fixture.Request(tools: ["Bash"]), _fixture.Host, TestContext.Current.CancellationToken));

        _fixture.Launcher.Starts.ShouldBeEmpty();
        _fixture.Host.Reads.ShouldBe(0);
    }

    [Fact]
    public async Task The_threads_configuration_folder_is_made_for_the_owner_only()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        _fixture.Launcher.Enqueue(Recorded.Turn("completed"));

        await _fixture.RunAsync();

        File.GetUnixFileMode(_fixture.StateDirectory).ShouldBe(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
    }

    [Fact]
    public async Task With_no_token_nothing_is_started()
    {
        _fixture.Host = new StubTurnHost(new Saffron.Core.Secrets.SecretNotFound());

        List<ProviderEvent> events = await _fixture.RunAsync();

        events.ShouldBe([new TurnFailed(RunErrorKind.CredentialMissing, Retryable: false, RetryAfter: null, "credential_missing")]);
        _fixture.Launcher.Starts.ShouldBeEmpty();
    }

    [Fact]
    public async Task With_the_keychain_locked_nothing_is_started()
    {
        _fixture.Host = new StubTurnHost(new Saffron.Core.Secrets.SecretUnavailable(Saffron.Contracts.Common.SecretStoreProblem.Locked));

        List<ProviderEvent> events = await _fixture.RunAsync();

        events.ShouldBe([new TurnFailed(RunErrorKind.SecretStoreUnavailable, Retryable: false, RetryAfter: null, "secret_store_locked")]);
        _fixture.Launcher.Starts.ShouldBeEmpty();
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public async Task With_the_cli_not_installed_the_turn_fails_as_runtime_missing(bool onPath, bool startFails)
    {
        _fixture.ExecutableIsOnPath = onPath;
        _fixture.Launcher.ProgramIsMissing = startFails;

        List<ProviderEvent> events = await _fixture.RunAsync();

        events.ShouldBe([new TurnFailed(RunErrorKind.RuntimeMissing, Retryable: false, RetryAfter: null, "runtime_missing")]);
    }
}
