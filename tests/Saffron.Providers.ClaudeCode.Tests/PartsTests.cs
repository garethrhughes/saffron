using Saffron.Contracts.Common;
using Saffron.Contracts.Providers;
using Saffron.Core.Providers;
using Saffron.Core.Secrets;
using Saffron.Providers.ClaudeCode.Processes;
using Shouldly;
using Xunit;

namespace Saffron.Providers.ClaudeCode.Tests;

/// <summary>The adapter's smaller parts: the line parser, the version probe, the credential's shape, and deleting a thread's files.</summary>
public sealed class PartsTests : IDisposable
{
    private readonly AdapterFixture _fixture = new();

    public void Dispose() => _fixture.Dispose();

    [Fact]
    public void A_line_is_read_by_key_whatever_the_order_and_whatever_else_it_holds()
    {
        StreamLineParser.Parse("""{"new_key":[1,{"a":2}],"is_error":false,"usage":{"output_tokens":5,"input_tokens":3,"extra":true},"duration_ms":10,"type":"result","api_error_status":null}""")
            .ShouldBe(new ResultLine(IsError: false, ApiErrorStatus: null, Text: null, new TurnUsage(3, 5, 0, 0, TimeSpan.FromMilliseconds(10), TimeSpan.Zero)));
    }

    /// <summary>
    /// Infosec I-1 of issue #38: half of a surrogate pair is legal JSON, but its text cannot be read. The line is one the adapter
    /// cannot read, as a line that is not JSON is, and nothing is thrown out of the parser.
    /// </summary>
    [Theory]
    [InlineData("""{"type":"\ud800"}""")]
    [InlineData("""{"type":"system","subtype":"init","plugins":[{"name":"\ud800"}]}""")]
    [InlineData("""{"type":"system","subtype":"init","tools":["\udc00"]}""")]
    [InlineData("""{"type":"stream_event","event":{"type":"content_block_delta","delta":{"type":"text_delta","text":"\ud83d"}}}""")]
    public void A_line_with_half_a_surrogate_pair_is_unparseable(string line) =>
        StreamLineParser.Parse(line).ShouldBeOfType<UnparseableLine>();

    [Fact]
    public void The_type_of_a_line_with_half_a_surrogate_pair_is_unknown() =>
        StreamLineParser.TypeOf("""{"type":"\ud800"}""").ShouldBeNull();

    [Fact]
    public void The_recorded_init_is_read_field_by_field()
    {
        InitLine init = StreamLineParser.Parse(Recorded.Init()).ShouldBeOfType<InitLine>();

        init.Cwd.ShouldBe(Recorded.WorkingDirectory);
        init.SessionId.ShouldBe(Recorded.Session);
        init.Version.ShouldBe("2.1.332");
        (init.McpServers!.Count, init.Skills, init.SlashCommands).ShouldBe((0, 0, 0));
        init.Tools.ShouldBe([]);
        init.PermissionMode.ShouldBe("default");
        init.HasMemoryPaths.ShouldBeFalse();
        init.Plugins.ShouldBe(
        [
            new PluginEntry("cc-plugin-agents-md", "builtin", "cc-plugin-agents-md@builtin"),
            new PluginEntry("cc-plugin-privacy", "builtin", "cc-plugin-privacy@builtin"),
            new PluginEntry("cc-plugin-plugin-authoring", "builtin", "cc-plugin-plugin-authoring@builtin"),
        ]);
        init.AnalyticsDisabled.ShouldBe(true);
        init.SandboxEnabled.ShouldBe(true);
        InitVerifier.FirstMismatch(init, Recorded.WorkingDirectory + "/", Recorded.Session.ToUpperInvariant(), []).ShouldBeNull();
    }

    [Fact]
    public void The_2a_init_has_no_bridge_and_five_tools_so_it_fails_a_turn_with_tools()
    {
        InitLine init = StreamLineParser.Parse(Recorded.Lines("tools")[0]).ShouldBeOfType<InitLine>();

        init.Tools.ShouldBe(["Edit", "Glob", "Grep", "Read", "Write"]);
        InitVerifier.FirstMismatch(init, Recorded.WorkingDirectory, Recorded.Session, SpawnContract.CliTools).ShouldBe("mcp_servers");
        InitVerifier.FirstMismatch(init, Recorded.WorkingDirectory, Recorded.Session, []).ShouldBe("tools");
    }

    /// <summary>
    /// V2b-1, recorded: the 2b init lists the CLI's own Bash, which contract 9 does not grant, so it fails; the same init
    /// listing the bridge's run in its place (C-3, CLI 2.1.334) passes.
    /// </summary>
    [Fact]
    public void An_init_that_lists_the_clis_bash_fails_and_one_listing_the_bridges_run_passes()
    {
        InitLine init = StreamLineParser.Parse(Recorded.Lines("bash-ask-every-call")[0]).ShouldBeOfType<InitLine>();
        InitLine nine = StreamLineParser.Parse(AdapterFixture.AsContract9(Recorded.Lines("bash-ask-every-call")[0])).ShouldBeOfType<InitLine>();

        init.McpServers.ShouldBe([new McpServer("saffron-bridge", "connected")]);
        init.Tools.ShouldBe(["Bash", "Edit", "Glob", "Grep", "Read", "Write"]);
        InitVerifier.FirstMismatch(init, Recorded.WorkingDirectory, Recorded.Session, SpawnContract.CliTools).ShouldBe("tools");
        InitVerifier.FirstMismatch(nine, Recorded.WorkingDirectory, Recorded.Session, SpawnContract.CliTools).ShouldBeNull();
    }

    /// <summary>V2b-6 (b), recorded: a bridge that could not start reads failed, and the turn fails before the model runs.</summary>
    [Fact]
    public void A_bridge_that_failed_to_start_fails_the_init_check()
    {
        InitLine init = StreamLineParser.Parse(Recorded.Lines("bash-bridge-failed")[0]).ShouldBeOfType<InitLine>();

        InitVerifier.FirstMismatch(init, Recorded.WorkingDirectory, Recorded.Session, SpawnContract.CliTools).ShouldBe("mcp_servers");
    }

    [Theory]
    [InlineData("[]")]
    [InlineData("[{\"name\":\"saffron-bridge\",\"status\":\"connected\"},{\"name\":\"other\",\"status\":\"connected\"}]")]
    [InlineData("[{\"name\":\"other\",\"status\":\"connected\"}]")]
    [InlineData("[{\"name\":\"saffron-bridge\",\"status\":\"pending\"}]")]
    [InlineData("[{\"name\":\"saffron-bridge\"}]")]
    [InlineData("\"saffron-bridge\"")]
    public void Anything_but_the_one_bridge_connected_fails_a_turn_with_tools(string servers)
    {
        string line = AdapterFixture.AsContract9(Recorded.Lines("bash-ask-every-call")[0]);
        System.Text.Json.Nodes.JsonObject init = System.Text.Json.Nodes.JsonNode.Parse(line)!.AsObject();
        init["mcp_servers"] = System.Text.Json.Nodes.JsonNode.Parse(servers);

        InitLine parsed = StreamLineParser.Parse(init.ToJsonString()).ShouldBeOfType<InitLine>();

        InitVerifier.FirstMismatch(parsed, Recorded.WorkingDirectory, Recorded.Session, SpawnContract.CliTools).ShouldBe("mcp_servers");
    }

    [Fact]
    public void The_clis_own_sandbox_is_no_longer_checked()
    {
        // Feature 0006, section 3.6: with no Bash the CLI's sandbox guards nothing; every command runs in Saffron's.
        string line = AdapterFixture.AsContract9(Recorded.Lines("bash-ask-every-call")[0]).Replace("\"sandbox_enabled\":true", "\"sandbox_enabled\":false", StringComparison.Ordinal);

        InitLine init = StreamLineParser.Parse(line).ShouldBeOfType<InitLine>();

        InitVerifier.FirstMismatch(init, Recorded.WorkingDirectory, Recorded.Session, SpawnContract.CliTools).ShouldBeNull();
    }

    [Fact]
    public void An_assistant_line_with_a_tool_use_carries_the_whole_call()
    {
        string line = Recorded.Lines("tools").First(line => line.Contains("\"type\":\"tool_use\"", StringComparison.Ordinal) && line.StartsWith("{\"type\":\"assistant\"", StringComparison.Ordinal));

        AssistantLine assistant = StreamLineParser.Parse(line).ShouldBeOfType<AssistantLine>();

        assistant.IsFromCli.ShouldBeFalse();
        ToolUseBlock use = assistant.ToolUses.ShouldHaveSingleItem();
        use.Id.ShouldBe("toolu_fixture");
        use.Name.ShouldBe("Write");
        use.InputJson.ShouldBe("""{"file_path":"{{cwd}}/a.txt","content":"alpha line\n"}""".Replace("{{cwd}}", Recorded.WorkingDirectory, StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("""{"type":"tool_use","name":"Read","input":{}}""")]
    [InlineData("""{"type":"tool_use","id":"toolu_1","input":{}}""")]
    [InlineData("""{"type":"tool_use","id":"toolu_1","name":"Read"}""")]
    [InlineData("""{"type":"tool_use","id":"toolu_1","name":"Read","input":"file_path"}""")]
    public void A_tool_use_that_cannot_be_read_whole_makes_the_line_unparseable(string block)
    {
        StreamLineParser.Parse("{\"type\":\"assistant\",\"message\":{\"content\":[" + block + "]}}").ShouldBeOfType<UnparseableLine>();
    }

    [Fact]
    public void A_success_has_no_error_flag_and_carries_its_text_and_the_clis_decision()
    {
        string line = Recorded.Lines("tools").First(line => line.StartsWith("{\"type\":\"user\"", StringComparison.Ordinal));
        line.ShouldNotContain("is_error");

        ToolResultBlock result = StreamLineParser.Parse(line).ShouldBeOfType<ToolResultLine>().Results.ShouldHaveSingleItem();

        result.ShouldBe(new ToolResultBlock("toolu_fixture", IsError: false, $"File created successfully at: {Recorded.WorkingDirectory}/a.txt (file state is current in your context — no need to Read it back)", 0, "accept"));
    }

    [Fact]
    public void A_list_result_joins_its_text_and_counts_what_is_not_text()
    {
        string line = """{"type":"user","message":{"content":[{"type":"tool_result","tool_use_id":"t1","is_error":true,"content":[{"type":"text","text":"one"},{"type":"image","source":{}},{"type":"text","text":"two"}]}]},"tool_result_meta":[{"id":"t2","permission_decision":{"decision":"accept"}},{"id":"t1","permission_decision":{"decision":"reject"}}]}""";

        StreamLineParser.Parse(line).ShouldBeOfType<ToolResultLine>().Results.ShouldBe([new ToolResultBlock("t1", true, "one\ntwo", 1, "reject")]);
    }

    [Fact]
    public void The_recorded_picture_read_is_one_omitted_block_and_no_text()
    {
        string line = Recorded.Lines("tools").Where(line => line.StartsWith("{\"type\":\"user\"", StringComparison.Ordinal)).Last();

        ToolResultBlock result = StreamLineParser.Parse(line).ShouldBeOfType<ToolResultLine>().Results.ShouldHaveSingleItem();

        (result.Text, result.OmittedBlocks, result.IsError).ShouldBe((string.Empty, 1, false));
    }

    [Theory]
    [InlineData("""{"type":"user","message":{"content":[{"type":"tool_result","content":"x"}]}}""")]
    [InlineData("""{"type":"user","message":{"content":[{"type":"tool_result","tool_use_id":"t1","is_error":"yes","content":"x"}]}}""")]
    public void A_tool_result_without_its_id_or_with_an_error_flag_that_is_not_a_flag_is_unparseable(string line)
    {
        StreamLineParser.Parse(line).ShouldBeOfType<UnparseableLine>();
    }

    /// <summary>
    /// JSON can hold half a surrogate pair, which is no character. In a result's text it is drawn as U+FFFD and the rest is kept, so
    /// the call's id, its error flag and a listing's paths are still read and checked.
    /// </summary>
    [Theory]
    [InlineData(""" "cut \ud83d here\n/etc/passwd" """, "cut \uFFFD here\n/etc/passwd")]
    [InlineData(""" "\ude00\ud83d" """, "\uFFFD\uFFFD")]
    [InlineData(""" "\ude00\ude00" """, "\uFFFD\uFFFD")]
    [InlineData(""" "\ud83d\ud83d\ude00" """, "\uFFFD\U0001F600")]
    [InlineData(""" "\\ud83d \ud83d\\ude00 \u0041" """, "\\ud83d \uFFFD\\ude00 A")]
    [InlineData(""" [{"type":"text","text":"one"},{"type":"text","text":"two \uD83D"}] """, "one\ntwo \uFFFD")]
    public void Half_a_surrogate_pair_in_a_results_text_is_drawn_and_the_result_is_still_read(string content, string text)
    {
        string line = """{"type":"user","message":{"content":[{"type":"tool_result","tool_use_id":"t1","is_error":true,"content":""" + content + "}]}}";

        ToolResultBlock block = StreamLineParser.Parse(line).ShouldBeOfType<ToolResultLine>().Results.ShouldHaveSingleItem();

        (block.ToolUseId, block.IsError, block.Text, block.OmittedBlocks).ShouldBe(("t1", true, text, 0));
    }

    /// <summary>A block of a kind that cannot be read is one that is not text: counted, and the result is still read.</summary>
    [Fact]
    public void A_result_block_whose_type_holds_half_a_surrogate_pair_is_counted_and_not_kept()
    {
        const string Line = """{"type":"user","message":{"content":[{"type":"tool_result","tool_use_id":"t1","content":[{"type":"\ud83d","text":"x"},{"type":"text","text":"y"}]}]}}""";

        ToolResultBlock block = StreamLineParser.Parse(Line).ShouldBeOfType<ToolResultLine>().Results.ShouldHaveSingleItem();

        (block.Text, block.OmittedBlocks).ShouldBe(("y", 1));
    }

    [Theory]
    [InlineData("""{"type":"user","type":"system","message":{"role":"user","content":[]}}""")]
    [InlineData("""{"type":"system","subtype":"init","plugins":[{"name":"a","name":"b"}]}""")]
    public void A_line_that_gives_a_key_twice_is_unparseable(string line)
    {
        StreamLineParser.Parse(line).ShouldBeOfType<UnparseableLine>();
        StreamLineParser.TypeOf(line).ShouldBeNull();
    }

    [Theory]
    [InlineData("""{"type":"system","subtype":"status","status":"requesting"}""")]
    [InlineData("""{"type":"control_response","response":{"subtype":"success"}}""")]
    [InlineData("""{"type":"user","message":{"role":"user","content":[]}}""")]
    [InlineData("""{"type":"user","message":{"role":"user","content":[{"type":"text","text":"[Request interrupted by user for tool use]"}]}}""")]
    [InlineData("""{"type":"stream_event","event":{"type":"content_block_delta","delta":{"type":"thinking_delta","thinking":""}}}""")]
    [InlineData("""{"no_type":true}""")]
    public void A_line_the_adapter_has_no_use_for_is_other(string line)
    {
        StreamLineParser.Parse(line).ShouldBeOfType<OtherLine>();
    }

    [Fact]
    public void No_committed_fixture_names_a_machine_an_account_or_a_real_session()
    {
        foreach (string file in Recorded.AllFiles)
        {
            string text = File.ReadAllText(file);
            text.ShouldNotContain("/home/", Case.Sensitive, file);
            text.ShouldNotContain("/run/user/", Case.Sensitive, file);
            text.ShouldNotContain("utilization", Case.Sensitive, file);
            System.Text.RegularExpressions.Regex.Matches(text, "[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}")
                .Select(match => match.Value).Distinct().ShouldBeSubsetOf(["00000000-0000-4000-8000-000000000000"], file);
        }

        Recorded.AllFiles.Count.ShouldBe(44);
    }

    [Fact]
    public async Task The_provider_names_itself_its_models_and_what_it_cannot_stream()
    {
        ClaudeCodeProvider provider = _fixture.Provider;

        provider.Id.ShouldBe(new ProviderId("claude"));
        provider.DisplayName.ShouldBe("Anthropic");
        provider.ModelFamilyName.ShouldBe("Claude");

        // DQ-15: "Connect Claude to start" names the account, which only the adapter may write.
        ((IProvider)provider).AccountName.ShouldBe("Claude");
        (await provider.ModelsAsync(TestContext.Current.CancellationToken)).ShouldBe([new ModelInfo("sonnet", true) { Model = "claude-sonnet-5-6" }, new ModelInfo("opus", false), new ModelInfo("haiku", false) { Model = "claude-haiku-5-5" }]);
        provider.Capabilities.ShouldBe(new ProviderCapabilities(ExecutesTools: true, StructuredOutput: true, Resume: true, StreamsToolOutput: false, ReportsExitCodes: false, StreamsThinkingText: false));
        provider.Credentials.Kinds.ShouldHaveSingleItem().ShouldBe(new CredentialKind(
            "claude-token", "Claude token", "Paste the token from claude setup-token", new SecretKey("claude-token", "default"), SetupCommand: "claude setup-token"));
    }

    /// <summary>Feature 0020, AC-4: the commit message draft runs on the provider's small model, which only the adapter names.</summary>
    [Fact]
    public async Task The_provider_names_its_small_model_from_its_own_list()
    {
        IProvider provider = _fixture.Provider;

        provider.SmallModelAlias.ShouldBe("haiku");
        (await provider.ModelsAsync(TestContext.Current.CancellationToken)).Select(model => model.Alias).ShouldContain(provider.SmallModelAlias!);
    }

    /// <summary>DQ-29 and DQ-56: what the card's sentences need from the adapter, which alone knows its program.</summary>
    [Fact]
    public void The_provider_names_its_tested_version_and_the_project_files_a_blocked_version_would_load()
    {
        IProvider provider = _fixture.Provider;

        provider.TestedVersion.ShouldBe(ClaudeCodeProvider.TestedVersions[^1]);
        provider.RuntimeProjectFiles.ShouldBe("Claude files (CLAUDE.md, settings, hooks)");
    }

    /// <summary>DQ-56: only an isolation canary failure is Blocked; any other failed preflight stays Check failed.</summary>
    [Theory]
    [InlineData("preflight_isolation_hook", true)]
    [InlineData("preflight_isolation_plugin", true)]
    [InlineData("preflight_isolation_instructions", true)]
    [InlineData("preflight_isolation_mcp", true)]
    [InlineData("preflight_isolation_env", true)]
    [InlineData("preflight_isolation_runtime_files", true)]
    [InlineData("preflight_isolation_skill", true)]
    [InlineData("preflight_isolation_command", true)]
    [InlineData("preflight_isolation_agent", true)]
    [InlineData("preflight_isolation_changed_files", true)]
    [InlineData("preflight_isolation_wrote_git", true)]
    [InlineData("preflight_isolation_wrote_link", true)]
    [InlineData("preflight_isolation_wrote_definitions", true)]
    [InlineData("preflight_isolation_wrote_files", false)]
    [InlineData("preflight_wrote_files", false)]
    [InlineData("preflight_timeout", false)]
    [InlineData("init_tools", false)]
    public void Only_an_isolation_failure_blocks(string code, bool blocks)
    {
        IProvider provider = _fixture.Provider;

        provider.PreflightBlocks(code).ShouldBe(blocks);
    }

    /// <summary>Feature 0017, AC-3 and AC-4: only the canary's stray-file signal is an unexpected file; run 0's own write check is not.</summary>
    [Theory]
    [InlineData("preflight_isolation_wrote_files", true)]
    [InlineData("preflight_wrote_files", false)]
    [InlineData("preflight_isolation_hook", false)]
    [InlineData("preflight_isolation_changed_files", false)]
    [InlineData("preflight_isolation_wrote_git", false)]
    [InlineData("preflight_isolation_wrote_link", false)]
    [InlineData("preflight_isolation_wrote_definitions", false)]
    [InlineData("preflight_timeout", false)]
    public void Only_the_canarys_stray_file_signal_is_an_unexpected_file(string code, bool unexpected)
    {
        IProvider provider = _fixture.Provider;

        provider.PreflightLeftUnexpectedFile(code).ShouldBe(unexpected);
    }

    [Theory]
    [InlineData("", CredentialShape.Empty)]
    [InlineData("short", CredentialShape.Malformed)]
    [InlineData("a-token-with a-space-in-the-middle", CredentialShape.Malformed)]
    [InlineData("a-token-with-a-line-end-in-it\nabcdefgh", CredentialShape.Malformed)]
    [InlineData("a-token-with-an-é-in-it-abcdefgh", CredentialShape.Malformed)]
    [InlineData("a-plausible-token_0123456789-ABCDEF", CredentialShape.Ok)]
    public void A_token_is_checked_for_shape_only(string typed, CredentialShape shape)
    {
        new ClaudeCredentialScheme().Check(ClaudeCredentialScheme.Token, new SecretText(typed)).ShouldBe(shape);
    }

    [Fact]
    public async Task Deleting_a_threads_data_removes_its_state_folder_and_its_folders_under_the_temp_root_and_nothing_else()
    {
        string otherThread = "0193a6f0c0de7000a000000000000002";
        string otherState = Path.Combine(Path.GetDirectoryName(_fixture.StateDirectory)!, otherThread);
        string[] doomed =
        [
            Path.Combine(_fixture.StateDirectory, "projects", "-data-scratch-" + AdapterFixture.ThreadKey, "session.jsonl"),
            Path.Combine(_fixture.StateDirectory, ".claude.json"),
            Path.Combine(_fixture.TempRoot, "claude-1000", "-data-scratch-" + AdapterFixture.ThreadKey, "tasks", "t1.output"),
            Path.Combine(_fixture.TempRoot, "claude-1001", "-data-scratch-" + AdapterFixture.ThreadKey, "x"),
        ];
        string[] kept =
        [
            Path.Combine(otherState, "projects", "session.jsonl"),
            Path.Combine(_fixture.TempRoot, "claude-1000", "-data-scratch-" + otherThread, "tasks", "t1.output"),
            Path.Combine(_fixture.TempRoot, "not-the-cli", "-data-scratch-" + AdapterFixture.ThreadKey, "x"),
            Path.Combine(_fixture.TempRoot, AdapterFixture.ThreadKey, "x"),
        ];
        foreach (string file in doomed.Concat(kept))
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(file, "x");
        }

        await _fixture.Provider.DeleteSessionDataAsync(new SessionDataRef(Recorded.Session, Recorded.WorkingDirectory, _fixture.StateDirectory, AdapterFixture.ThreadKey), TestContext.Current.CancellationToken);

        doomed.Where(File.Exists).ShouldBeEmpty();
        Directory.Exists(_fixture.StateDirectory).ShouldBeFalse();
        kept.Where(file => !File.Exists(file)).ShouldBeEmpty();
        _fixture.Log.Lines.ShouldContain(line => line.Contains("CLI session data deleted: 3 folders", StringComparison.Ordinal));
    }

    /// <summary>Z-5 (V2c-13): the CLI's per-folder cache folder, outside its configuration folder, goes with the thread.</summary>
    [Fact]
    public async Task Deleting_a_threads_data_deletes_its_cache_folder_and_no_other()
    {
        string otherThread = "0193a6f0c0de7000a0000000000000ff";
        string doomed = Path.Combine(_fixture.CacheRoot, "-data-scratch-" + AdapterFixture.ThreadKey, "mcp-logs-saffron-bridge", "1.jsonl");
        string kept = Path.Combine(_fixture.CacheRoot, "-data-scratch-" + otherThread, "mcp-logs-saffron-bridge", "1.jsonl");
        foreach (string file in (string[])[doomed, kept])
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(file, "x");
        }

        await _fixture.Provider.DeleteSessionDataAsync(new SessionDataRef(null, Recorded.WorkingDirectory, _fixture.StateDirectory, AdapterFixture.ThreadKey), TestContext.Current.CancellationToken);

        File.Exists(doomed).ShouldBeFalse();
        File.Exists(kept).ShouldBeTrue();
    }

    /// <summary>R-041: a My checkout thread's temp and cache folders are named after the shared project folder and are left.</summary>
    [Fact]
    public async Task A_shared_working_folders_temp_and_cache_folders_are_left()
    {
        string cache = Path.Combine(_fixture.CacheRoot, "-home-u-app-" + AdapterFixture.ThreadKey, "x");
        string temp = Path.Combine(_fixture.TempRoot, "claude-1000", "-home-u-app-" + AdapterFixture.ThreadKey, "x");
        foreach (string file in (string[])[cache, temp])
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(file, "x");
        }

        Directory.CreateDirectory(_fixture.StateDirectory);

        await _fixture.Provider.DeleteSessionDataAsync(new SessionDataRef(null, "/home/u/app", _fixture.StateDirectory, AdapterFixture.ThreadKey, WorkingDirectoryShared: true), TestContext.Current.CancellationToken);

        Directory.Exists(_fixture.StateDirectory).ShouldBeFalse();
        File.Exists(cache).ShouldBeTrue();
        File.Exists(temp).ShouldBeTrue();
    }

    [Fact]
    public async Task Deleting_data_that_was_never_written_is_not_an_error()
    {
        await _fixture.Provider.DeleteSessionDataAsync(new SessionDataRef(null, Recorded.WorkingDirectory, _fixture.StateDirectory, AdapterFixture.ThreadKey), TestContext.Current.CancellationToken);
    }

    [Theory]
    [InlineData("")]
    [InlineData("claude")]
    [InlineData("0193A6F0C0DE7000A000000000000001")]
    [InlineData("../../../../../../../../../../etc")]
    public async Task A_key_that_is_not_a_thread_key_deletes_nothing(string key)
    {
        Directory.CreateDirectory(_fixture.StateDirectory);

        await Should.ThrowAsync<ArgumentException>(() => _fixture.Provider.DeleteSessionDataAsync(new SessionDataRef(null, Recorded.WorkingDirectory, _fixture.StateDirectory, key), TestContext.Current.CancellationToken));

        Directory.Exists(_fixture.StateDirectory).ShouldBeTrue();
    }

    [Fact]
    public async Task A_state_folder_that_is_not_the_threads_own_is_not_deleted()
    {
        string parent = Path.GetDirectoryName(_fixture.StateDirectory)!;
        Directory.CreateDirectory(_fixture.StateDirectory);

        await Should.ThrowAsync<ArgumentException>(() => _fixture.Provider.DeleteSessionDataAsync(new SessionDataRef(null, Recorded.WorkingDirectory, parent, AdapterFixture.ThreadKey), TestContext.Current.CancellationToken));

        Directory.Exists(_fixture.StateDirectory).ShouldBeTrue();
    }

    [Fact]

    [System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
    public void A_program_is_found_in_the_first_folder_of_the_path_that_has_it_as_an_executable()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "The executable bit is checked on Unix only.");

        string first = Directory.CreateDirectory(Path.Combine(_fixture.Root, "first")).FullName;
        string second = Directory.CreateDirectory(Path.Combine(_fixture.Root, "second")).FullName;
        File.WriteAllText(Path.Combine(first, "claude"), "not executable");
        File.SetUnixFileMode(Path.Combine(first, "claude"), UnixFileMode.UserRead | UnixFileMode.UserWrite);
        File.WriteAllText(Path.Combine(second, "claude"), "#!/bin/sh\n");
        File.SetUnixFileMode(Path.Combine(second, "claude"), UnixFileMode.UserRead | UnixFileMode.UserExecute);

        ExecutableOnPath.Find("claude", $"relative/bin:{first}:{second}").ShouldBe(Path.Combine(second, "claude"));
        ExecutableOnPath.Find("claude", first).ShouldBeNull();
        ExecutableOnPath.Find("claude", null).ShouldBeNull();
    }
}
