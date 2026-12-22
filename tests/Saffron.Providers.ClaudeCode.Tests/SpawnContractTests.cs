using Saffron.Contracts.Threads;
using Saffron.Core.Providers;
using Saffron.Providers.ClaudeCode.Processes;
using Shouldly;
using Xunit;

namespace Saffron.Providers.ClaudeCode.Tests;

/// <summary>
/// What the child process is started with (feature brief 0001, sections 4.1 and 4.2; AC-5, AC-6, AC-7, AC-14) and,
/// from slice 2a, the pinned program and the tools contract (feature 0002, sections 2.3, 3.1, 3.2; AC-3, AC-8, AC-9, AC-16).
/// </summary>
public sealed class SpawnContractTests : IDisposable
{
    private readonly AdapterFixture _fixture = new();

    public void Dispose() => _fixture.Dispose();

    /// <summary>The policy as section 3.1 writes it, byte for byte.</summary>
    /// <summary>
    /// The policy as section 3.1 writes it, byte for byte, with infosec F1's deny rules: every placeholder the CLI
    /// makes in the working folder (V-10), the version-manager files a shim reads from it (infosec C2 of the second
    /// round), and everything under its two placeholder folders (V-15).
    /// </summary>
    public const string Policy =
        """{"permissions":{"allow":["Edit(*)","Write(*)"],"deny":["Bash","WebFetch","WebSearch","NotebookEdit","Agent","Task","Skill","Edit(./.env)","Edit(./.env.development)","Edit(./.env.development.local)","Edit(./.env.local)","Edit(./.env.production)","Edit(./.env.production.local)","Edit(./.env.test)","Edit(./.env.test.local)","Edit(./.gitmodules)","Edit(./.npmrc)","Edit(./.yarnrc)","Edit(./.yarnrc.yml)","Edit(./bunfig.toml)","Edit(./package.json)","Edit(./package-lock.json)","Edit(./pnpm-lock.yaml)","Edit(./yarn.lock)","Edit(./.tool-versions)","Edit(./.mise.toml)","Edit(./mise.toml)","Edit(./.mise.local.toml)","Edit(./mise.local.toml)","Edit(./.node-version)","Edit(./.nvmrc)","Edit(./.python-version)","Edit(./.ruby-version)","Edit(./.claude/**)","Edit(./node_modules/**)"],"blockReadsOutsideWorkingDirectories":true,"blockWritesOutsideWorkingDirectories":true},"disableAllHooks":true}""";

    /// <summary>The policy (feature 0003, section 3.3, as slice 2e changes it: feature 0006, section 3.6) for the fixture's paths, byte for byte: no sandbox keys, no Bash, the bridge's run allowed.</summary>
    public const string Policy2b =
        """{"permissions":{"ask":["Read","Grep","Glob","Edit","Write"],"allow":["mcp__saffron-bridge__run","mcp__saffron-bridge__check_saffron_file"],"deny":["WebFetch","WebSearch","NotebookEdit","Agent","Task","Skill","Bash","mcp__saffron-bridge__approve","Edit(./.env)","Edit(./.env.development)","Edit(./.env.development.local)","Edit(./.env.local)","Edit(./.env.production)","Edit(./.env.production.local)","Edit(./.env.test)","Edit(./.env.test.local)","Edit(./.gitmodules)","Edit(./.npmrc)","Edit(./.yarnrc)","Edit(./.yarnrc.yml)","Edit(./bunfig.toml)","Edit(./package.json)","Edit(./package-lock.json)","Edit(./pnpm-lock.yaml)","Edit(./yarn.lock)","Edit(./.tool-versions)","Edit(./.mise.toml)","Edit(./mise.toml)","Edit(./.mise.local.toml)","Edit(./mise.local.toml)","Edit(./.node-version)","Edit(./.nvmrc)","Edit(./.python-version)","Edit(./.ruby-version)","Edit(./.claude/**)","Edit(./node_modules/**)"],"blockReadsOutsideWorkingDirectories":true,"blockWritesOutsideWorkingDirectories":true},"disableAllHooks":true}""";

    /// <summary>Feature 0004, section 5.5: a worktree's policy, byte for byte: the project rules. From slice 2e its git folders are read-only in Saffron's sandbox, not in the CLI's.</summary>
    public const string PolicyWorktree =
        """{"permissions":{"ask":["Read","Grep","Glob","Edit","Write"],"allow":["mcp__saffron-bridge__run","mcp__saffron-bridge__check_saffron_file"],"deny":["WebFetch","WebSearch","NotebookEdit","Agent","Task","Skill","Bash","mcp__saffron-bridge__approve","Edit(./.git)","Edit(./.git/**)","Edit(./.mcp.json)","Edit(./.vscode/**)","Edit(./.idea/**)","Edit(./.claude/**)","Edit(./node_modules/**)"],"blockReadsOutsideWorkingDirectories":true,"blockWritesOutsideWorkingDirectories":true},"disableAllHooks":true}""";

    /// <summary>Feature 0004, section 5.5: a checkout's policy with a tree hooks folder (section 5.4), byte for byte.</summary>
    public const string PolicyCheckout =
        """{"permissions":{"ask":["Read","Grep","Glob","Edit","Write"],"allow":["mcp__saffron-bridge__run","mcp__saffron-bridge__check_saffron_file"],"deny":["WebFetch","WebSearch","NotebookEdit","Agent","Task","Skill","Bash","mcp__saffron-bridge__approve","Edit(./.git)","Edit(./.git/**)","Edit(./.mcp.json)","Edit(./.vscode/**)","Edit(./.idea/**)","Edit(./.husky/**)","Edit(./.claude/**)","Edit(./node_modules/**)"],"blockReadsOutsideWorkingDirectories":true,"blockWritesOutsideWorkingDirectories":true},"disableAllHooks":true}""";

    /// <summary>Feature 0004, section 5.5: a checkout of a folder that is not a repository.</summary>
    public const string PolicyNotRepository =
        """{"permissions":{"ask":["Read","Grep","Glob","Edit","Write"],"allow":["mcp__saffron-bridge__run","mcp__saffron-bridge__check_saffron_file"],"deny":["WebFetch","WebSearch","NotebookEdit","Agent","Task","Skill","Bash","mcp__saffron-bridge__approve","Edit(./.git)","Edit(./.git/**)","Edit(./.mcp.json)","Edit(./.vscode/**)","Edit(./.idea/**)","Edit(./.claude/**)","Edit(./node_modules/**)"],"blockReadsOutsideWorkingDirectories":true,"blockWritesOutsideWorkingDirectories":true},"disableAllHooks":true}""";

    /// <summary>The inline <c>--mcp-config</c> (section 3.2), byte for byte.</summary>
    public const string McpConfig =
        """{"mcpServers":{"saffron-bridge":{"type":"stdio","command":"/opt/saffron-fixture/app/saffron-bridge","args":["serve","--progress-seconds","60"],"timeout":2147483647}}}""";

    /// <summary>Feature 0003, section 3.2: the bridge, the prompt tool, the six tools and the 2b policy; no --permission-prompts.</summary>
    /// <summary>A tool of the CLI's own with the name Core gives one of Saffron's is not it: its name on Core's side is one no turn is granted.</summary>
    [Theory]
    [InlineData("Bash")]
    [InlineData("Check")]
    public void A_tool_of_the_clis_own_never_passes_as_saffrons(string cliName)
    {
        SpawnContract.GrantedTools.ShouldContain(cliName);

        SpawnContract.CoreName(cliName).ShouldBe(cliName + " (CLI)");
        SpawnContract.GrantedTools.ShouldNotContain(SpawnContract.CoreName(cliName));
        SpawnContract.KnownTools.ShouldContain(SpawnContract.CoreName(cliName));
    }

    [Fact]
    public async Task Arguments_are_exactly_the_2b_contract()
    {
        _fixture.EnqueueBridged(Recorded.Lines("tools"));

        await _fixture.RunAsync(_fixture.ToolRequest());

        ProcessStart start = _fixture.Launcher.Starts.ShouldHaveSingleItem();
        start.FileName.ShouldBe(AdapterFixture.Executable);
        start.Arguments.ShouldBe(
        [
            "-p", "--verbose",
            "--input-format", "stream-json", "--output-format", "stream-json", "--include-partial-messages",
            "--setting-sources", "",
            "--strict-mcp-config",
            "--mcp-config", McpConfig,
            "--disable-slash-commands",
            "--tools", "Read,Grep,Glob,Edit,Write",
            "--permission-prompt-tool", "mcp__saffron-bridge__approve",
            "--settings", Policy2b,
            "--model", "sonnet",
            "--session-id", Recorded.Session,
        ]);
        start.Arguments.ShouldNotContain("--permission-mode");
        start.Arguments.ShouldNotContain("--permission-prompts");
        start.OwnSession.ShouldBeTrue();
        start.KillOnParentExit.ShouldBeTrue();
        start.Environment["SAFFRON_BRIDGE_ENDPOINT"].ShouldBe(Saffron.Engine.Testing.FakeBridgeHub.Endpoint);
        start.Environment["SAFFRON_BRIDGE_CAPABILITY"].Length.ShouldBe(43);
        start.WorkingDirectory.ShouldBe(Recorded.WorkingDirectory);
        SpawnContract.Version.ShouldBe(13);
        _fixture.Provider.RuntimeContractVersion.ShouldBe(13);
    }

    [Fact]
    public void A_project_turns_git_is_pinned_to_its_own_repository()
    {
        // Review round 3: GIT_DIR and GIT_WORK_TREE, absolute, so a persisted cd into an agent-made x/.git is not used.
        Dictionary<string, string> environment = SpawnContract.Environment(
            new Dictionary<string, string>(), "/cfg", token: null, bridge: null, new GitPin("/home/someone/src/app/.git/worktrees/t1", "/data/worktrees/p1/t1"));

        (environment["GIT_DIR"], environment["GIT_WORK_TREE"], environment["GIT_CEILING_DIRECTORIES"])
            .ShouldBe(("/home/someone/src/app/.git/worktrees/t1", "/data/worktrees/p1/t1", "/data/worktrees/p1"));
    }

    [Fact]
    public async Task A_turn_with_no_data_folder_is_refused_before_anything_starts()
    {
        // Review, last Minor: the no-repository pin needs the data folder; without one the turn fails closed.
        _fixture.Options = _fixture.Options with { DataDirectory = null };
        _fixture.EnqueueBridged(Recorded.Lines("tools"));

        List<ProviderEvent> events = await _fixture.RunAsync(_fixture.ToolRequest());

        events.ShouldBe([new TurnFailed(RunErrorKind.RuntimeIncompatible, Retryable: false, RetryAfter: null, "data_folder_missing")]);
        _fixture.Launcher.Starts.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_scratchpad_turns_git_points_at_a_repository_that_does_not_exist()
    {
        // Review round 4 (Major): no pin left an agent-made .git in the folder in use.
        _fixture.EnqueueBridged(Recorded.Lines("tools"));

        await _fixture.RunAsync(_fixture.ToolRequest());

        IReadOnlyDictionary<string, string> environment = _fixture.Launcher.Starts.ShouldHaveSingleItem().Environment;
        (environment["GIT_DIR"], environment["GIT_WORK_TREE"], environment["GIT_CEILING_DIRECTORIES"])
            .ShouldBe((Path.Combine(AdapterFixture.DataDirectory, "no-git-repository"), Recorded.WorkingDirectory, Path.GetDirectoryName(Recorded.WorkingDirectory)!));
    }

    [Fact]
    public void A_worktree_turns_policy_is_the_project_rules()
    {
        PolicyPaths paths = new(
            "/home/someone/.local/share/saffron", "/home/someone/.claude", "/home/someone/.local/share/saffron/worktrees/p1/t1", FolderKind.Worktree,
            ["/home/someone/src/app/.git/worktrees/t1", "/home/someone/src/app/.git"]);

        System.Text.Encoding.UTF8.GetBytes(SpawnContract.Policy(paths)).ShouldBe(System.Text.Encoding.UTF8.GetBytes(PolicyWorktree));
    }

    [Fact]
    public void A_checkout_turn_protects_its_git_dir_and_the_tree_hooks_folder()
    {
        PolicyPaths paths = new(
            "/home/someone/.local/share/saffron", "/home/someone/.claude", "/home/someone/src/app", FolderKind.Checkout,
            ["/home/someone/src/app/.git", "/home/someone/src/app/.husky"]);

        System.Text.Encoding.UTF8.GetBytes(SpawnContract.Policy(paths)).ShouldBe(System.Text.Encoding.UTF8.GetBytes(PolicyCheckout));
    }

    [Fact]
    public void A_folder_that_is_not_a_repository_has_the_project_rules()
    {
        PolicyPaths paths = new("/home/someone/.local/share/saffron", "/home/someone/.claude", "/home/someone/notes", FolderKind.Checkout, []);

        System.Text.Encoding.UTF8.GetBytes(SpawnContract.Policy(paths)).ShouldBe(System.Text.Encoding.UTF8.GetBytes(PolicyNotRepository));
    }

    [Fact]
    public async Task A_project_turn_passes_its_kind_and_write_protected_folders_to_the_policy()
    {
        string checkout = Path.Combine(_fixture.Root, "repo");
        string common = Path.Combine(checkout, ".git");
        _fixture.Files.Folder(common);
        _fixture.Files.Folder(checkout);
        _fixture.Files.Ancestors(checkout);
        _fixture.EnqueueBridged(Recorded.Lines("tools", cwd: checkout));

        await _fixture.RunAsync(_fixture.ToolRequest() with { WorkingDirectory = checkout, Folder = FolderKind.Checkout, WriteProtectedDirectories = [common] });

        List<string> arguments = [.. _fixture.Launcher.Starts.ShouldHaveSingleItem().Arguments];
        string policy = arguments[arguments.IndexOf("--settings") + 1];
        policy.ShouldContain("\"Edit(./.mcp.json)\"");
        policy.ShouldNotContain("\"Edit(./package.json)\"");
    }

    [Fact]
    public void In_every_kind_the_policy_denies_the_clis_bash_allows_the_bridges_run_and_has_no_sandbox_keys()
    {
        // Feature 0006, section 3.6: every command goes through Saffron's sandbox; the CLI's own is not relied on.
        foreach (FolderKind kind in Enum.GetValues<FolderKind>())
        {
            System.Text.Json.Nodes.JsonNode policy = System.Text.Json.Nodes.JsonNode.Parse(SpawnContract.Policy(new PolicyPaths("/d", "/h/.claude", "/w", kind, [])))!;
            policy["permissions"]!["deny"]!.AsArray().Select(rule => rule!.GetValue<string>()).ShouldContain("Bash", customMessage: kind.ToString());
            policy["permissions"]!["allow"]!.AsArray().Select(rule => rule!.GetValue<string>()).ShouldBe(["mcp__saffron-bridge__run", "mcp__saffron-bridge__check_saffron_file"], customMessage: kind.ToString());
            policy["permissions"]!["ask"]!.AsArray().Select(rule => rule!.GetValue<string>()).ShouldNotContain("Bash", customMessage: kind.ToString());
            policy.AsObject().ContainsKey("sandbox").ShouldBeFalse(kind.ToString());
        }
    }

    /// <summary>Departure X2b-B1: a text-only turn keeps slice 2a's contract exactly, with no bridge.</summary>
    [Fact]
    public async Task A_text_only_turn_keeps_the_2a_contract_with_no_bridge()
    {
        _fixture.Launcher.Enqueue(Recorded.Turn("completed"));

        await _fixture.RunAsync();

        ProcessStart start = _fixture.Launcher.Starts.ShouldHaveSingleItem();
        System.Text.Encoding.UTF8.GetBytes(SpawnContract.PolicySettings).ShouldBe(System.Text.Encoding.UTF8.GetBytes(Policy));
        start.Arguments.ShouldNotContain("--mcp-config");
        start.Arguments.ShouldNotContain("--permission-prompt-tool");
        start.Environment.ShouldNotContainKey("SAFFRON_BRIDGE_CAPABILITY");
        _fixture.Hub.Runs.ShouldBeEmpty();
    }

    [Fact]
    public async Task The_tools_are_passed_in_one_order_whatever_order_they_were_granted_in()
    {
        _fixture.EnqueueBridged(Recorded.Lines("tools"));

        await _fixture.RunAsync(_fixture.Request(tools: ["Check", "Bash", "Write", "Edit", "Glob", "Grep", "Read"]));

        List<string> arguments = [.. _fixture.Launcher.Starts.ShouldHaveSingleItem().Arguments];
        arguments[arguments.IndexOf("--tools") + 1].ShouldBe("Read,Grep,Glob,Edit,Write");
    }

    /// <summary>A text-only turn keeps the same contract with an empty tool list (decision: one contract, not slice 1's).</summary>
    [Fact]
    public async Task A_turn_with_no_tools_has_the_same_contract_with_an_empty_tool_list()
    {
        _fixture.Launcher.Enqueue(Recorded.Turn("completed"));

        await _fixture.RunAsync();

        List<string> arguments = [.. _fixture.Launcher.Starts.ShouldHaveSingleItem().Arguments];
        arguments[arguments.IndexOf("--tools") + 1].ShouldBe("");
        arguments[arguments.IndexOf("--settings") + 1].ShouldBe(Policy);
        arguments[arguments.IndexOf("--permission-prompts") + 1].ShouldBe("none");
    }

    [Fact]
    public async Task A_later_turn_resumes_the_session_by_its_handle_from_the_same_folders()
    {
        _fixture.EnqueueBridged(Recorded.Lines("resumed-after-kill"));

        await _fixture.RunAsync(_fixture.ToolRequest(new ResumeSession(Recorded.Session)));

        ProcessStart start = _fixture.Launcher.Starts.ShouldHaveSingleItem();
        start.FileName.ShouldBe(AdapterFixture.Executable);
        start.Arguments.TakeLast(2).ShouldBe(["--resume", Recorded.Session]);
        start.Arguments.ShouldNotContain("--session-id");
        start.Arguments.Count.ShouldBe(23);
        start.WorkingDirectory.ShouldBe(Recorded.WorkingDirectory);
        start.Environment["CLAUDE_CONFIG_DIR"].ShouldBe(_fixture.StateDirectory);
    }

    [Fact]
    public async Task Launch_refuses_a_changed_binary()
    {
        RuntimePin pin = _fixture.Pin();
        _fixture.Files.Change(AdapterFixture.Executable, identity => identity with { Inode = identity.Inode + 1 });

        // A recorded turn that ends by itself, so a check that is missed fails the assertion instead of hanging.
        _fixture.Launcher.Enqueue(Recorded.Turn("completed"));

        List<ProviderEvent> events = await _fixture.RunAsync(_fixture.Request() with { Runtime = pin });

        events.ShouldBe([new TurnFailed(RunErrorKind.RuntimeNotTrusted, Retryable: false, RetryAfter: null, "runtime_changed")]);
        _fixture.Launcher.Starts.ShouldBeEmpty();
        _fixture.PathSearches.ShouldBe(0);
    }

    /// <summary>The check is made after the credential is read, immediately before the start: a change in between is seen.</summary>
    [Fact]
    public async Task The_binary_is_checked_again_after_everything_else_and_just_before_the_start()
    {
        _fixture.Host = new StubTurnHost(onRead: () => _fixture.Files.Change(AdapterFixture.Executable, identity => identity with { ModifiedUnixMs = identity.ModifiedUnixMs + 1 }));
        _fixture.Launcher.Enqueue(Recorded.Turn("completed"));

        List<ProviderEvent> events = await _fixture.RunAsync();

        events.ShouldBe([new TurnFailed(RunErrorKind.RuntimeNotTrusted, Retryable: false, RetryAfter: null, "runtime_changed")]);
        _fixture.Launcher.Starts.ShouldBeEmpty();
    }

    public static TheoryData<string, string> UnsafePlaceholders => new()
    {
        { ".env", "a file with content" },
        { "bunfig.toml", "a file with content" },
        { ".env.local", "a link" },
        { "package.json", "not a regular file" },
        { ".npmrc", "a folder" },
        { "node_modules", "a link" },
        { ".claude", "a file" },
        { "node_modules/.bin", "a link" },
        { ".claude/agents", "a link" },
        { ".gitmodules", "unreadable" },
        { ".tool-versions", "a file" },
        { "mise.toml", "a file with content" },
        { ".nvmrc", "a link" },
        { ".python-version", "a folder" },
        { "node_modules", "unreadable" },
    };

    /// <summary>
    /// Infosec F1: the CLI makes empty placeholders in the working folder (V-10) and a runtime may read some of them
    /// from its working directory. Before every spawn each is absent or as the CLI makes it: an empty regular file
    /// that is not a link, or a folder that is not a link. Anything else and nothing is started.
    /// </summary>
    [Theory]
    [MemberData(nameof(UnsafePlaceholders))]
    public async Task A_placeholder_that_is_not_as_the_cli_makes_it_starts_nothing(string name, string how)
    {
        string path = Recorded.WorkingDirectory + "/" + name;
        switch (how)
        {
            case "a file with content":
                _fixture.Files.File(path, mode: 0x1A4, size: 38);
                break;
            case "a link":
                _fixture.Files.Link(path, "/home/someone/elsewhere");
                break;
            case "not a regular file":
                _fixture.Files.File(path, mode: 0x1A4, size: 0);
                _fixture.Files.Change(path, identity => identity with { IsRegularFile = false });
                break;
            case "a folder":
                _fixture.Files.Folder(path);
                break;
            case "a file":
                _fixture.Files.File(path, mode: 0x1A4, size: 0);
                break;
            case "unreadable":
                // Infosec N4 of the second round: only "not there" (ENOENT) passes; any other error refuses.
                _fixture.Files.Unreadable.Add(path);
                break;
        }

        // A recorded turn that ends by itself, so a missed refusal fails the assertion instead of hanging.
        _fixture.Launcher.Enqueue(Recorded.Lines("tools"));

        List<ProviderEvent> events = await _fixture.RunAsync(_fixture.ToolRequest());

        events.ShouldBe([new TurnFailed(RunErrorKind.FolderUnsafe, Retryable: false, RetryAfter: null, "folder_placeholder_unsafe")]);
        _fixture.Launcher.Starts.ShouldBeEmpty();
    }

    [Fact]
    public async Task Placeholders_as_the_cli_makes_them_let_the_turn_start()
    {
        foreach (string file in (string[])[".env", ".npmrc", "bunfig.toml", "package.json"])
        {
            _fixture.Files.File(Recorded.WorkingDirectory + "/" + file, mode: 0x1A4, size: 0);
        }

        foreach (string folder in (string[])[".claude", ".claude/agents", "node_modules", "node_modules/.bin"])
        {
            _fixture.Files.Folder(Recorded.WorkingDirectory + "/" + folder);
        }

        _fixture.EnqueueBridged(Recorded.Lines("tools"));

        List<ProviderEvent> events = await _fixture.RunAsync(_fixture.ToolRequest());

        events[^1].ShouldBe(new TurnCompleted());
        _fixture.Launcher.Starts.ShouldHaveSingleItem();
    }

    /// <summary>Infosec F9: an untested version is started only with the user's allowance, which Core sends after the preflight passed.</summary>
    [Fact]
    public async Task An_untested_version_is_not_started_without_the_users_allowance()
    {
        _fixture.Launcher.Enqueue(Recorded.Lines("tools"));

        List<ProviderEvent> events = await _fixture.RunAsync(_fixture.ToolRequest() with { Runtime = _fixture.Pin(version: "9.9.9") });

        events.ShouldBe([new TurnFailed(RunErrorKind.RuntimeNotTrusted, Retryable: false, RetryAfter: null, "runtime_untested")]);
        _fixture.Launcher.Starts.ShouldBeEmpty();
        _fixture.Host.Reads.ShouldBe(0);
    }

    /// <summary>
    /// R-055 (feature 0003, section 12): M-B6's remaining checks (V2b-6, V2b-15, V2b-16, V2b-18) passed under contract 9 on
    /// 2.1.334 and 2.1.335. 2.1.333 was not re-run and stays untested.
    /// </summary>
    [Theory]
    [InlineData("2.1.332", true)]
    [InlineData("2.1.333", false)]
    [InlineData("2.1.334", true)]
    [InlineData("2.1.335", true)]
    public void The_versions_M_B6_passed_on_are_tested_and_no_others(string version, bool tested) =>
        _fixture.Provider.IsTestedVersion(version).ShouldBe(tested);

    [Fact]
    public async Task An_untested_version_the_user_allowed_is_started()
    {
        _fixture.Launcher.Enqueue(Recorded.Lines("tools"));

        await _fixture.RunAsync(_fixture.ToolRequest() with { Runtime = _fixture.Pin(version: "9.9.9"), RuntimeUntestedAllowed = true });

        _fixture.Launcher.Starts.ShouldHaveSingleItem();
    }

    /// <summary>
    /// Infosec F11: managed settings can add hooks that init does not report. The preflight refuses them, but they
    /// can appear after it, so every spawn looks again.
    /// </summary>
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public async Task Managed_settings_that_appeared_after_the_preflight_start_nothing(int which)
    {
        string path = _fixture.Options.ManagedSettingsPaths[which];
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        if (which == 0)
        {
            File.WriteAllText(path, "{}");
        }
        else
        {
            Directory.CreateDirectory(path);
        }

        _fixture.Launcher.Enqueue(Recorded.Lines("tools"));

        List<ProviderEvent> events = await _fixture.RunAsync(_fixture.ToolRequest());

        events.ShouldBe([new TurnFailed(RunErrorKind.RuntimeManaged, Retryable: false, RetryAfter: null, "managed_settings")]);
        _fixture.Launcher.Starts.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_turn_with_nothing_pinned_starts_nothing()
    {
        List<ProviderEvent> events = await _fixture.RunAsync(_fixture.Request() with { Runtime = null });

        events.ShouldBe([new TurnFailed(RunErrorKind.RuntimeNotTrusted, Retryable: false, RetryAfter: null, "runtime_not_pinned")]);
        _fixture.Launcher.Starts.ShouldBeEmpty();
        _fixture.Host.Reads.ShouldBe(0);
        _fixture.PathSearches.ShouldBe(0);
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
            ["CLAUDE_CODE_DISABLE_GIT_INSTRUCTIONS"] = "1",
            ["CLAUDE_CODE_DISABLE_NONESSENTIAL_TRAFFIC"] = "1",
            ["CLAUDE_CODE_OAUTH_TOKEN"] = StubTurnHost.Token,
            ["CLAUDE_CODE_SUBPROCESS_ENV_SCRUB"] = "1",
            ["CLAUDE_CONFIG_DIR"] = _fixture.StateDirectory,
            ["DISABLE_ERROR_REPORTING"] = "1",
            ["DISABLE_TELEMETRY"] = "1",
            ["GIT_CEILING_DIRECTORIES"] = Path.GetDirectoryName(Recorded.WorkingDirectory)!,
            ["GIT_CONFIG_COUNT"] = "7",
            ["GIT_CONFIG_KEY_0"] = "core.hooksPath",
            ["GIT_CONFIG_KEY_1"] = "core.fsmonitor",
            ["GIT_CONFIG_KEY_2"] = "submodule.recurse",
            ["GIT_CONFIG_KEY_3"] = "gc.auto",
            ["GIT_CONFIG_KEY_4"] = "maintenance.auto",
            ["GIT_CONFIG_KEY_5"] = "protocol.allow",
            ["GIT_CONFIG_KEY_6"] = "credential.helper",
            ["GIT_CONFIG_VALUE_0"] = "/dev/null",
            ["GIT_CONFIG_VALUE_1"] = "false",
            ["GIT_CONFIG_VALUE_2"] = "false",
            ["GIT_CONFIG_VALUE_3"] = "0",
            ["GIT_CONFIG_VALUE_4"] = "false",
            ["GIT_CONFIG_VALUE_5"] = "never",
            ["GIT_CONFIG_VALUE_6"] = "",
            ["GIT_DIR"] = Path.Combine(AdapterFixture.DataDirectory, "no-git-repository"),
            ["GIT_WORK_TREE"] = Recorded.WorkingDirectory,
            ["GIT_OPTIONAL_LOCKS"] = "0",
            ["GIT_TERMINAL_PROMPT"] = "0",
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

    [Theory]
    [InlineData("Read,Grep,Glob,Edit,Write,Bash,WebFetch")]
    [InlineData("Read,Read,Glob,Edit,Write,Bash")]
    [InlineData("read,grep,glob,edit,write")]
    [InlineData("Read,Grep,Glob,Edit,NotebookEdit")]
    [InlineData("mcp__saffron-bridge__run")]
    [InlineData("mcp__saffron-bridge__check_saffron_file")]
    [InlineData("Read,Check,Check")]
    public void A_turn_that_grants_anything_but_a_subset_of_the_known_tools_is_refused_before_anything_is_started(string tools)
    {
        Should.Throw<NotSupportedException>(() => _fixture.Provider.StreamAsync(_fixture.Request(tools: tools.Split(',')), _fixture.Host, TestContext.Current.CancellationToken));

        _fixture.Launcher.Starts.ShouldBeEmpty();
        _fixture.Host.Reads.ShouldBe(0);
    }

    /// <summary>Contract 10 (feature 0007, section 4): an agent's tools, its instructions and its skills.</summary>
    [Fact]
    public void An_agents_turn_passes_only_its_tools_its_instructions_and_its_skills_folder()
    {
        PolicyPaths paths = new("/d", "/h/.claude", "/w", FolderKind.Scratchpad, [], ["/d/runs/t1/skills"]);
        BridgeLaunch bridge = new("/opt/bridge", "endpoint", "capability", paths);

        List<string> arguments = SpawnContract.Arguments("sonnet", new NewSession(Guid.Parse(Recorded.Session)), ["Grep", "Read"], bridge, "/d/runs/t1/instructions.md", "/d/runs/t1/skills");

        arguments[arguments.IndexOf("--tools") + 1].ShouldBe("Read,Grep");
        arguments[arguments.IndexOf("--add-dir") + 1].ShouldBe("/d/runs/t1/skills");
        arguments[arguments.IndexOf("--append-system-prompt-file") + 1].ShouldBe("/d/runs/t1/instructions.md");
        System.Text.Json.Nodes.JsonNode policy = System.Text.Json.Nodes.JsonNode.Parse(arguments[arguments.IndexOf("--settings") + 1])!;
        policy["permissions"]!["ask"]!.AsArray().Select(node => (string)node!).ShouldBe(["Read", "Grep"]);
        policy["permissions"]!["allow"]!.AsArray().ShouldBeEmpty();
        string[] deny = [.. policy["permissions"]!["deny"]!.AsArray().Select(node => (string)node!)];
        deny.ShouldContain("Glob");
        deny.ShouldContain("Edit");
        deny.ShouldContain("Write");
        deny.ShouldContain(SpawnContract.RunTool);
        deny.ShouldContain("Edit(//d/runs/t1/skills/**)");
        SpawnContract.CliToolsFor(["Grep", "Read"]).ShouldBe(["Read", "Grep"]);
        SpawnContract.CliToolsFor(["Bash"]).ShouldBe([SpawnContract.RunTool]);
    }

    /// <summary>Contract 13 (feature 0038, AC-6 and AC-14): the check tool is allowed by name for a turn granted it, and denied by name for any other.</summary>
    [Theory]
    [InlineData(new[] { "Read", "Check" }, new[] { "mcp__saffron-bridge__check_saffron_file" }, new[] { "Read", "mcp__saffron-bridge__check_saffron_file" })]
    [InlineData(new[] { "Read", "Bash", "Check" }, new[] { "mcp__saffron-bridge__run", "mcp__saffron-bridge__check_saffron_file" }, new[] { "Read", "mcp__saffron-bridge__run", "mcp__saffron-bridge__check_saffron_file" })]
    [InlineData(new[] { "Read", "Bash" }, new[] { "mcp__saffron-bridge__run" }, new[] { "Read", "mcp__saffron-bridge__run" })]
    [InlineData(new[] { "Read" }, new string[0], new[] { "Read" })]
    public void The_check_tool_is_listed_and_allowed_only_for_a_turn_granted_it(string[] granted, string[] allowed, string[] listed)
    {
        System.Text.Json.Nodes.JsonNode policy = System.Text.Json.Nodes.JsonNode.Parse(SpawnContract.Policy(new PolicyPaths("/d", "/h/.claude", "/w"), granted))!["permissions"]!;

        policy["allow"]!.AsArray().Select(node => (string)node!).ShouldBe(allowed);
        policy["deny"]!.AsArray().Select(node => (string)node!).Contains(SpawnContract.CheckTool).ShouldBe(!granted.Contains("Check"));
        SpawnContract.CliToolsFor(granted).ShouldBe(listed);
    }

    [Fact]
    public void A_text_only_agent_gets_its_instructions_and_no_skills_folder()
    {
        List<string> arguments = SpawnContract.Arguments("sonnet", new NewSession(Guid.Parse(Recorded.Session)), [], bridge: null, "/d/runs/t1/instructions.md", skillsDirectory: null);

        arguments[arguments.IndexOf("--tools") + 1].ShouldBe(string.Empty);
        arguments[arguments.IndexOf("--append-system-prompt-file") + 1].ShouldBe("/d/runs/t1/instructions.md");
        arguments.ShouldNotContain("--add-dir");
    }

    [Fact]
    public void The_full_set_with_no_skills_is_the_2b_policy_byte_for_byte()
    {
        PolicyPaths paths = new("/d", "/h/.claude", "/w");

        SpawnContract.Policy(paths, ["Check", "Bash", "Write", "Edit", "Glob", "Grep", "Read"]).ShouldBe(SpawnContract.Policy(paths));
    }

    [Fact]

    [System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
    public async Task The_threads_configuration_folder_is_made_for_the_owner_only()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Folder modes are checked on Unix only.");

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

    [Fact]
    public async Task A_pinned_program_that_cannot_be_started_fails_the_turn_as_runtime_missing()
    {
        _fixture.Launcher.ProgramIsMissing = true;

        List<ProviderEvent> events = await _fixture.RunAsync();

        events.ShouldBe([new TurnFailed(RunErrorKind.RuntimeMissing, Retryable: false, RetryAfter: null, "runtime_missing")]);
        _fixture.PathSearches.ShouldBe(0);
    }

    [Fact]
    public void The_login_folders_are_the_home_folders_and_the_accounts_own_when_it_differs()
    {
        // ADR 0059, infosec F-7: the app may have been started with another HOME; the password file's home holds a login too.
        SpawnContract.LoginDirectories("/home/u", "/home/u").ShouldBe(["/home/u/.claude"]);
        SpawnContract.LoginDirectories("/home/u", null).ShouldBe(["/home/u/.claude"]);
        SpawnContract.LoginDirectories("/tmp/other-home", "/home/u").ShouldBe(["/tmp/other-home/.claude", "/home/u/.claude"]);
    }
}
