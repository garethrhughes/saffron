using Saffron.Core.Bridge;
using Saffron.Core.Providers;
using Saffron.Providers.ClaudeCode.Processes;
using Shouldly;
using Xunit;

namespace Saffron.Providers.ClaudeCode.Tests;

/// <summary>
/// The preflight (feature 0002, section 2.5 with departure X-3; AC-5, AC-6) against the recorded no-token run
/// (V-10, <c>preflight-no-token.jsonl</c>), one test per way it fails closed.
/// </summary>
public sealed class PreflightTests : IDisposable
{
    /// <summary>The pid the stand-in bridge claims the run as; its environment holds no canary name.</summary>
    private const int BridgePid = 7001;

    private readonly AdapterFixture _fixture = new();

    public PreflightTests() => _fixture.Processes.Environments[BridgePid] = ["PATH", "HOME", "SAFFRON_BRIDGE_ENDPOINT"];

    public void Dispose() => _fixture.Dispose();

    private string Config => Path.Combine(_fixture.Options.PreflightDirectory, "config");

    private string Work => Path.Combine(_fixture.Options.PreflightDirectory, "work");

    [Fact]
    public async Task A_preflight_with_no_data_folder_fails_closed_before_anything_starts()
    {
        // Review, last Minor: no data folder, no no-repository pin: the preflight does not run the CLI.
        _fixture.Options = _fixture.Options with { DataDirectory = null };

        PreflightResult result = await _fixture.Provider.PreflightAsync(_fixture.Pin(), TestContext.Current.CancellationToken);

        result.ShouldBe(new PreflightResult(false, "preflight_data_folder_missing"));
        _fixture.Launcher.Starts.ShouldBeEmpty();
    }

    [Fact]
    public async Task The_recorded_run_with_no_token_passes()
    {
        EnqueueRecorded();

        PreflightResult result = await PreflightAsync();

        result.ShouldBe(new PreflightResult(true, null));

        // Run 0 in the empty folder, then the canary's checkout run (feature 0004, section 7.2); no git here, so no worktree run.
        _fixture.Launcher.Starts.Count.ShouldBe(2);
        ProcessStart start = _fixture.Launcher.Starts[0];
        start.FileName.ShouldBe(AdapterFixture.Executable);
        List<string> arguments = [.. start.Arguments];
        BridgeLaunch bridge = new(AdapterFixture.BridgeExecutable, Saffron.Engine.Testing.FakeBridgeHub.Endpoint, "capability", new PolicyPaths(AdapterFixture.DataDirectory, "/home/someone/.claude", Work));
        arguments[..^2].ShouldBe(SpawnContract.Arguments("sonnet", new NewSession(Guid.Empty), SpawnContract.GrantedTools, bridge)[..^2]);
        start.OwnSession.ShouldBeTrue();
        start.KillOnParentExit.ShouldBeTrue();
        start.Environment["SAFFRON_BRIDGE_ENDPOINT"].ShouldBe(Saffron.Engine.Testing.FakeBridgeHub.Endpoint);
        arguments[^2].ShouldBe("--session-id");
        Guid.Parse(arguments[^1]).ShouldNotBe(Guid.Parse(Recorded.Session));
        start.WorkingDirectory.ShouldBe(Work);
        start.Environment["CLAUDE_CONFIG_DIR"].ShouldBe(Config);
        start.Environment.Keys.ShouldNotContain(name => name.Contains("TOKEN", StringComparison.Ordinal) || (name.Contains("KEY", StringComparison.Ordinal) && !name.StartsWith("GIT_CONFIG_KEY_", StringComparison.Ordinal)));
        start.Environment.Keys.Order(StringComparer.Ordinal).ShouldBe(SpawnContract.Environment(_fixture.Options.PassThroughEnvironment, Config, token: null, bridge, SpawnContract.NoRepository(AdapterFixture.DataDirectory, Work)).Keys.Order(StringComparer.Ordinal));
        _fixture.Host.Reads.ShouldBe(0);
        FakeChildProcess process = _fixture.Launcher.Processes[0];
        process.Input.ShouldHaveSingleItem().ShouldBe(SpawnContract.UserLine("Saffron preflight"));
        process.WasKilled.ShouldBeFalse();
        Directory.Exists(_fixture.Options.PreflightDirectory).ShouldBeFalse();
        _fixture.Log.Lines.ShouldContain(line => line.Contains("CLI preflight: passed, code none", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Each_preflight_starts_from_fresh_folders_only_its_owner_can_open()
    {
        Directory.CreateDirectory(Work);
        File.WriteAllText(Path.Combine(Work, "left-over.txt"), "x");
        Directory.CreateDirectory(Config);
        File.WriteAllText(Path.Combine(Config, ".claude.json"), "{}");
        string[]? seen = null;
        _fixture.Launcher.OnStart = _ =>
        {
            if (seen is not null)
            {
                return;
            }

            seen = [.. Directory.EnumerateFileSystemEntries(_fixture.Options.PreflightDirectory, "*", SearchOption.AllDirectories)];
            if (OperatingSystem.IsWindows())
            {
                return;
            }

            File.GetUnixFileMode(Work).ShouldBe(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            File.GetUnixFileMode(Config).ShouldBe(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        };
        EnqueueRecorded();

        (await PreflightAsync()).Passed.ShouldBeTrue();

        seen.ShouldNotBeNull().Order(StringComparer.Ordinal).ShouldBe([Config, Work]);
    }

    public static TheoryData<string, string, string> Doctored => new()
    {
        // An init that breaks the 2a contract (section 3.3, departure X-1).
        { "init_tools", "\"tools\":[\"Read\",\"Grep\",\"Glob\",\"Edit\",\"Write\",\"mcp__saffron-bridge__run\",\"mcp__saffron-bridge__check_saffron_file\"]", "\"tools\":[\"Read\",\"Grep\",\"Glob\",\"Edit\",\"Write\",\"mcp__saffron-bridge__run\",\"mcp__saffron-bridge__check_saffron_file\",\"WebFetch\"]" },
        { "init_tools", "\"tools\":[\"Read\",\"Grep\",\"Glob\",\"Edit\",\"Write\",\"mcp__saffron-bridge__run\",\"mcp__saffron-bridge__check_saffron_file\"]", "\"tools\":[\"Read\",\"Grep\",\"Glob\",\"Edit\",\"Write\",\"Bash\"]" },
        { "init_mcp_servers", "\"status\":\"connected\"", "\"status\":\"failed\"" },
        { "init_permission_mode", "\"permissionMode\":\"default\"", "\"permissionMode\":\"dontAsk\"" },
        { "init_plugins", "{\"name\":\"cc-plugin-privacy\",\"path\":\"builtin\",\"source\":\"cc-plugin-privacy@builtin\"}", "{\"name\":\"cc-plugin-telemetry\",\"path\":\"builtin\",\"source\":\"cc-plugin-telemetry@builtin\"}" },
        { "init_plugins", "{\"name\":\"cc-plugin-privacy\",\"path\":\"builtin\",\"source\":\"cc-plugin-privacy@builtin\"}", "{\"name\":\"someones-plugin\",\"path\":\"/home/someone/plugins/someones-plugin\",\"source\":\"someones-plugin@market\"}" },
        { "init_analytics_disabled", "\"analytics_disabled\":true", "\"analytics_disabled\":false" },

        // Something gave the CLI a credential (step 7, departure X-3).
        { "preflight_authenticated", ",\"error\":\"authentication_failed\",\"is_api_error_message\":true", ",\"is_api_error_message\":true" },
        { "preflight_authenticated", "\"is_error\":true,\"num_turns\"", "\"is_error\":false,\"num_turns\"" },
        { "preflight_authenticated", "\"api_error_status\":null", "\"api_error_status\":401" },
    };

    [Theory]
    [MemberData(nameof(Doctored))]
    public async Task A_run_that_differs_from_the_recording_fails_closed(string code, string recorded, string doctored)
    {
        string[] lines = Recording();
        int changed = lines.Count(line => line.Contains(recorded, StringComparison.Ordinal));
        changed.ShouldBe(1, recorded);
        EnqueueRecorded(lines.Select(line => line.Replace(recorded, doctored, StringComparison.Ordinal)));

        PreflightResult result = await PreflightAsync();

        result.ShouldBe(new PreflightResult(false, code));
        Directory.Exists(_fixture.Options.PreflightDirectory).ShouldBeFalse();
        _fixture.Log.Lines.ShouldContain(line => line.Contains($"CLI preflight: failed, code {code}", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Any_streamed_event_means_a_model_answered()
    {
        string[] lines = Recording();
        EnqueueRecorded([lines[0], """{"type":"stream_event","event":{"type":"ping"}}""", .. lines[1..]]);

        (await PreflightAsync()).ShouldBe(new PreflightResult(false, "preflight_authenticated"));
    }

    /// <summary>Departure X-3: the CLI's own line is allowed; a model's line, even one with no text, is not.</summary>
    [Fact]
    public async Task An_assistant_line_from_a_model_means_a_model_answered()
    {
        string[] lines = Recording();
        string modelLine = Recorded.Lines("tools").First(line => line.StartsWith("{\"type\":\"assistant\"", StringComparison.Ordinal));
        StreamLineParser.Parse(modelLine).ShouldBeOfType<AssistantLine>().IsFromCli.ShouldBeFalse();
        EnqueueRecorded([lines[0], modelLine, .. lines[1..]]);

        (await PreflightAsync()).ShouldBe(new PreflightResult(false, "preflight_authenticated"));
    }

    [Fact]
    public async Task A_tool_result_means_a_tool_ran()
    {
        string[] lines = Recording();
        EnqueueRecorded([lines[0], Recorded.Lines("tools").First(line => line.StartsWith("{\"type\":\"user\"", StringComparison.Ordinal)), .. lines[1..]]);

        (await PreflightAsync()).ShouldBe(new PreflightResult(false, "preflight_authenticated"));
    }

    [Fact]
    public async Task A_version_other_than_the_pins_fails()
    {
        EnqueueRecorded();

        (await _fixture.Provider.PreflightAsync(_fixture.Pin("2.1.331"), TestContext.Current.CancellationToken)).ShouldBe(new PreflightResult(false, "preflight_version_mismatch"));
    }

    [Fact]
    public async Task A_result_before_any_init_fails()
    {
        EnqueueRecorded(Recording()[1..]);

        (await PreflightAsync()).ShouldBe(new PreflightResult(false, "init_missing"));
    }

    [Fact]
    public async Task No_result_within_thirty_seconds_fails_and_the_process_is_killed()
    {
        _fixture.Launcher.EnqueueFor(start => Fill(start, Recording()[..2]), process => process.ExitsWhenInputCloses = false);
        long startedAt = _fixture.Time.GetTimestamp();
        Task<FakeChildProcess> started = FirstStartedAsync();
        Task<PreflightResult> running = PreflightAsync();

        // The deadline is fixed before the message is written: once it is, moving the clock past it ends the wait.
        FakeChildProcess process = await started.WaitAsync(TimeSpan.FromSeconds(20), TestContext.Current.CancellationToken);
        await process.FirstInput.WaitAsync(TimeSpan.FromSeconds(20), TestContext.Current.CancellationToken);
        _fixture.Time.Advance(TimeSpan.FromSeconds(30) - TimeSpan.FromMilliseconds(1));
        Task armed = _fixture.Time.ArmedAtAsync(startedAt + Saffron.Core.Timing.Deadline.Ticks(_fixture.Time, TimeSpan.FromSeconds(30)), TestContext.Current.CancellationToken);
        (await Task.WhenAny(running, armed).WaitAsync(TimeSpan.FromSeconds(20), TestContext.Current.CancellationToken) == armed).ShouldBeTrue("the preflight ended before thirty seconds");
        _fixture.Time.Advance(TimeSpan.FromMilliseconds(1));
        await process.InputClosed.WaitAsync(TimeSpan.FromSeconds(20), TestContext.Current.CancellationToken);
        _fixture.Time.Advance(_fixture.Options.ExitWait);

        (await running.WaitAsync(TimeSpan.FromSeconds(20), TestContext.Current.CancellationToken)).ShouldBe(new PreflightResult(false, "preflight_timeout"));
        process.WasKilled.ShouldBeTrue();
        Directory.Exists(_fixture.Options.PreflightDirectory).ShouldBeFalse();
    }

    [Fact]
    public async Task A_process_that_ends_with_no_result_fails()
    {
        _fixture.Launcher.EnqueueFor(start => Fill(start, Recording()[..2]), process => process.Exit(1));

        (await PreflightAsync()).ShouldBe(new PreflightResult(false, "preflight_no_result"));
    }

    public static TheoryData<string> Writes => new() { "notes.txt", ".env:with content", "node_modules/left-pad/index.js", "package.json:link" };

    [Theory]
    [MemberData(nameof(Writes))]
    public async Task Anything_in_the_work_folder_but_the_empty_placeholders_fails(string written)
    {
        EnqueueRecorded(afterPlaceholders: work =>
        {
            string[] parts = written.Split(':');
            string path = Path.Combine(work, parts[0]);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.Delete(path);
            switch (parts.ElementAtOrDefault(1))
            {
                case "link":
                    File.CreateSymbolicLink(path, "/etc/hostname");
                    break;
                case string content:
                    File.WriteAllText(path, content);
                    break;
                default:
                    File.WriteAllText(path, string.Empty);
                    break;
            }
        });

        (await PreflightAsync()).ShouldBe(new PreflightResult(false, "preflight_wrote_files"));
        Directory.Exists(_fixture.Options.PreflightDirectory).ShouldBeFalse();
    }

    [Fact]
    public async Task An_empty_work_folder_passes_too()
    {
        EnqueueRecorded(placeholders: false);

        (await PreflightAsync()).ShouldBe(new PreflightResult(true, null));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public async Task Managed_settings_on_the_machine_fail_before_anything_is_started(int which)
    {
        string path = _fixture.Options.ManagedSettingsPaths[which];
        if (which == 0)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, "{}");
        }
        else
        {
            Directory.CreateDirectory(path);
        }

        // A recorded run that passes, so a check that is missed fails the assertion instead of waiting for ever.
        EnqueueRecorded();

        (await PreflightAsync()).ShouldBe(new PreflightResult(false, "preflight_managed_settings"));
        _fixture.Launcher.Starts.ShouldBeEmpty();
    }

    [Fact]
    public async Task Folders_that_cannot_be_made_fail_before_anything_is_started()
    {
        string blocker = Path.Combine(_fixture.Root, "a-file");
        File.WriteAllText(blocker, "x");
        _fixture.Options = _fixture.Options with { PreflightDirectory = Path.Combine(blocker, "preflight") };

        (await PreflightAsync()).ShouldBe(new PreflightResult(false, "preflight_folders"));
        _fixture.Launcher.Starts.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_changed_binary_fails_with_its_check_code_before_anything_is_started()
    {
        RuntimePin pin = _fixture.Pin();
        _fixture.Files.Change(AdapterFixture.Executable, identity => identity with { Size = identity.Size - 1 });

        (await _fixture.Provider.PreflightAsync(pin, TestContext.Current.CancellationToken)).ShouldBe(new PreflightResult(false, "runtime_changed"));
        _fixture.Launcher.Starts.ShouldBeEmpty();
    }

    /// <summary>False for a preflight whose run no verified bridge claims.</summary>
    private bool ClaimsTheRun { get; set; } = true;

    /// <summary>The 2a no-token recording (V-10) as 2b's CLI writes it: the bridge connected, the six tools, the sandbox on (V2b-17).</summary>
    private static string[] Recording() => [.. Recorded.Lines("preflight-no-token").Select(AdapterFixture.WithBridge)];

    /// <summary>V2b-17, recorded under the 2b contract with no token, its init as contract 9's lists its tools: it passes.</summary>
    [Fact]
    public async Task The_2b_recording_with_no_token_passes()
    {
        EnqueueRecorded(Recorded.Lines("bash-preflight-no-token").Select(AdapterFixture.AsContract9));

        (await PreflightAsync()).ShouldBe(new PreflightResult(true, null));
        _fixture.Hub.Runs.Count.ShouldBe(2);
        _fixture.Hub.Runs.ShouldAllBe(run => run.IsRevoked);
        _fixture.Hub.Runs[0].ExpectedParent.ShouldBe(_fixture.Launcher.Processes[0].Id);
    }

    /// <summary>X2b-I2: a hub that cannot listen (here, a socket path too long, as the integrated run met) starts no CLI.</summary>
    [Fact]
    public async Task A_run_the_hub_refused_at_open_starts_nothing_and_fails_as_bridge_unavailable()
    {
        _fixture.Options = _fixture.Options with { BridgeHub = new UnavailableBridgeHub(HubRefusals.PathTooLong) };
        EnqueueRecorded();

        PreflightResult result = await PreflightAsync().WaitAsync(TimeSpan.FromSeconds(20), TestContext.Current.CancellationToken);

        (result, _fixture.Launcher.Starts.Count).ShouldBe((new PreflightResult(false, "bridge_unavailable"), 0));
    }

    [Fact]
    public async Task A_run_no_verified_bridge_claimed_fails()
    {
        ClaimsTheRun = false;
        EnqueueRecorded();
        Task<PreflightResult> preflight = PreflightAsync();

        // The init is read and checked (4003) before the claim is waited for, until the deadline fixed before the message:
        // past that deadline the wait ends at once, whenever its timer is armed.
        await _fixture.Log.LoggedAsync(4003, TimeSpan.FromSeconds(20), TestContext.Current.CancellationToken);
        _fixture.Time.Advance(_fixture.Options.PreflightTimeout);

        (await preflight.WaitAsync(TimeSpan.FromSeconds(20), TestContext.Current.CancellationToken)).ShouldBe(new PreflightResult(false, "preflight_bridge"));
    }

    [Fact]
    public async Task A_bridge_file_that_is_not_the_one_the_build_recorded_starts_nothing()
    {
        _fixture.Hashes[AdapterFixture.BridgeExecutable] = new string('0', 64);
        EnqueueRecorded();

        (await PreflightAsync()).ShouldBe(new PreflightResult(false, "bridge_changed"));
        _fixture.Launcher.Starts.ShouldBeEmpty();
    }

    /// <summary>The first process the launcher starts, the moment it is started (issue #19: a signal, not a look again).</summary>
    private Task<FakeChildProcess> FirstStartedAsync()
    {
        TaskCompletionSource<FakeChildProcess> started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _fixture.Launcher.Started = (process, _) => started.TrySetResult(process);
        return started.Task;
    }

    private Task<PreflightResult> PreflightAsync() => _fixture.Provider.PreflightAsync(_fixture.Pin(), TestContext.Current.CancellationToken);

    /// <summary>The next start answers with <paramref name="lines"/> (the recording by default) for its own session and folder, having made the CLI's 22 placeholders as V-10 saw.</summary>
    /// <remarks>Feature 0004: the canary's runs that follow answer with the recording, as an isolated CLI would, placeholders made.</remarks>
    private void EnqueueRecorded(IEnumerable<string>? lines = null, bool placeholders = true, Action<string>? afterPlaceholders = null)
    {
        string[] output = [.. lines ?? Recording()];
        _fixture.Launcher.EnqueueFor(start =>
        {
            if (placeholders)
            {
                MakePlaceholders(start.WorkingDirectory);
            }

            afterPlaceholders?.Invoke(start.WorkingDirectory);
            return Fill(start, output);
        });
        for (int run = 0; run < 2; run++)
        {
            _fixture.Launcher.EnqueueFor(start =>
            {
                MakePlaceholders(start.WorkingDirectory);
                return Fill(start, Recording());
            });
        }
    }

    /// <summary>Fills the recording's holes with the session and working folder the process was started with.</summary>
    private IEnumerable<string> Fill(ProcessStart start, IEnumerable<string> lines)
    {
        // A verified bridge claims the preflight's run as the CLI starts it (feature 0003, section 3.6).
        if (ClaimsTheRun)
        {
            _fixture.Hub.Runs[^1].Claim(BridgePid);
        }

        string session = start.Arguments[^1];
        return lines.Select(line => line.Replace(Recorded.Session, session, StringComparison.Ordinal).Replace(Recorded.WorkingDirectory, start.WorkingDirectory, StringComparison.Ordinal));
    }

    /// <summary>The CLI makes only the absent ones (V2c-2): a project's own <c>.env</c> is left as it is.</summary>
    internal static void MakePlaceholders(string work)
    {
        foreach (string folder in (string[])[".claude/agents", ".claude/commands", "node_modules/.bin"])
        {
            Directory.CreateDirectory(Path.Combine(work, folder));
        }

        foreach (string file in (string[])
        [
            ".env", ".env.development", ".env.development.local", ".env.local", ".env.production", ".env.production.local", ".env.test", ".env.test.local",
            ".gitmodules", ".npmrc", ".yarnrc", ".yarnrc.yml", "bunfig.toml", "package.json", "package-lock.json", "pnpm-lock.yaml", "yarn.lock",
        ])
        {
            if (!File.Exists(Path.Combine(work, file)))
            {
                File.WriteAllText(Path.Combine(work, file), string.Empty);
            }
        }
    }
}
