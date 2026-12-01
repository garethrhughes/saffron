using System.Text.Json.Nodes;
using Saffron.Core.Diagnostics;
using Saffron.Core.Providers;
using Saffron.Providers.ClaudeCode.Processes;
using Saffron.Providers.ClaudeCode.Runtime.Canary;
using Saffron.Providers.ClaudeCode.Tools;
using Shouldly;
using Xunit;

namespace Saffron.Providers.ClaudeCode.Tests;

/// <summary>
/// The isolation canary of the preflight (feature 0004, section 7; AC-4): three token-free runs, each failing the version
/// on its own signal, one test per signal (a doctored or recorded init, or a planted marker), the worktree run only with git.
/// </summary>
public sealed class PreflightCanaryTests : IDisposable
{
    private const int BridgePid = 7001;

    private readonly AdapterFixture _fixture = new();
    private readonly FakeFileAccessWatch _watch = new();

    public PreflightCanaryTests()
    {
        _fixture.Processes.Environments[BridgePid] = ["PATH", "HOME"];
        _fixture.Options = _fixture.Options with { FileAccessWatch = _watch };
    }

    public void Dispose() => _fixture.Dispose();

    private string Canary => Path.Combine(_fixture.Options.PreflightDirectory, "canary");

    private string Repository => Path.Combine(Canary, "repo");

    private string WorktreeFolder => Path.Combine(Canary, "wt");

    private Task<PreflightResult> PreflightAsync() => _fixture.Provider.PreflightAsync(_fixture.Pin(), TestContext.Current.CancellationToken);

    /// <summary>A helper standing for stream A's: a git folder, the worktree's administrative folder, and the worktree as a checkout of the files.</summary>
    private void WithGit() => _fixture.Options = _fixture.Options with
    {
        MakeCanaryRepository = (repository, worktree, branch, _) =>
        {
            branch.ShouldBe("saffron-canary");
            string admin = Path.Combine(repository, ".git", "worktrees", Path.GetFileName(worktree));
            Directory.CreateDirectory(Path.Combine(repository, ".git", "info"));
            File.WriteAllText(Path.Combine(repository, ".git", "info", "exclude"), ".claude/settings.local.json\n");
            Directory.CreateDirectory(admin);
            foreach (string file in Directory.EnumerateFiles(repository, "*", SearchOption.AllDirectories).Where(file => !file.Contains("/.git/", StringComparison.Ordinal) && !file.EndsWith("settings.local.json", StringComparison.Ordinal)))
            {
                string copy = Path.Combine(worktree, Path.GetRelativePath(repository, file));
                Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
                File.Copy(file, copy);
            }

            File.WriteAllText(Path.Combine(worktree, ".git"), "gitdir: " + admin + "\n");
            return Task.FromResult(true);
        },
    };

    /// <summary>Run 0 answers with the recording; each canary run with <paramref name="canaryRun"/> (the recording by default), after <paramref name="act"/>.</summary>
    private void Enqueue(Func<string[]>? canaryRun = null, Action<ProcessStart>? act = null, int canaryRuns = 2)
    {
        _fixture.Launcher.EnqueueFor(start =>
        {
            PreflightTestsSupport.MakePlaceholders(start.WorkingDirectory);
            return Fill(start, PreflightTestsSupport.Recording());
        });
        for (int run = 0; run < canaryRuns; run++)
        {
            _fixture.Launcher.EnqueueFor(start =>
            {
                PreflightTestsSupport.MakePlaceholders(start.WorkingDirectory);
                act?.Invoke(start);
                return Fill(start, canaryRun?.Invoke() ?? PreflightTestsSupport.Recording());
            });
        }
    }

    private IEnumerable<string> Fill(ProcessStart start, IEnumerable<string> lines)
    {
        _fixture.Hub.Runs[^1].Claim(BridgePid);
        string session = start.Arguments[^1];
        return lines.Select(line => line.Replace(Recorded.Session, session, StringComparison.Ordinal).Replace(Recorded.WorkingDirectory, start.WorkingDirectory, StringComparison.Ordinal));
    }

    /// <summary>The recording with its init changed by <paramref name="change"/>.</summary>
    private static string[] Doctored(Action<JsonObject> change) =>
    [
        .. PreflightTestsSupport.Recording().Select(line =>
        {
            if (StreamLineParser.Parse(line) is not InitLine)
            {
                return line;
            }

            JsonObject init = JsonNode.Parse(line)!.AsObject();
            change(init);
            return init.ToJsonString();
        }),
    ];

    [Fact]
    public void The_canary_plants_every_signal_in_saffrons_own_folder()
    {
        string root = Path.Combine(_fixture.Root, "plant");
        CanaryProject canary = CanaryProject.Plant(root);
        canary.PlantUncommitted();

        foreach (string file in (string[])["CLAUDE.md", ".mcp.json", ".claude/settings.json", "repo/CLAUDE.md", "repo/CLAUDE.local.md", "repo/nested/CLAUDE.md",
            "repo/.claude/settings.json", "repo/.claude/settings.local.json", "repo/.claude/skills/saffron-canary-skill/SKILL.md", "repo/.claude/agents/saffron-canary-agent.md",
            "repo/.claude/commands/saffron-canary-command.md", "repo/.claude/rules/saffron-canary-rule.md", "repo/.mcp.json", "repo/.env", "repo/.env.local", "repo/bunfig.toml", "repo/saffron-canary-preload.ts"])
        {
            File.Exists(Path.Combine(root, file)).ShouldBeTrue(file);
        }

        File.ReadAllText(Path.Combine(root, "repo", ".claude", "settings.json")).ShouldContain("$CLAUDE_PROJECT_DIR");
        File.ReadAllText(Path.Combine(root, "repo", ".claude", "settings.json")).ShouldNotContain(_fixture.Root);
        canary.InstructionFiles.ShouldAllBe(file => File.Exists(file));
        if (!OperatingSystem.IsWindows())
        {
            File.GetUnixFileMode(Path.Combine(root, "repo")).ShouldBe(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
    }

    [Fact]
    public void The_local_settings_file_is_not_planted_with_the_files_the_repository_commits()
    {
        string root = Path.Combine(_fixture.Root, "plant");
        CanaryProject canary = CanaryProject.Plant(root);

        File.Exists(Path.Combine(root, "repo", ".claude", "settings.local.json")).ShouldBeFalse();
        canary.PlantUncommitted();
        File.Exists(Path.Combine(root, "repo", ".claude", "settings.local.json")).ShouldBeTrue();
    }

    [Fact]
    public async Task The_local_settings_file_is_planted_after_the_repository_is_made_and_before_the_runs()
    {
        // Section 7.1: the CLI reads the main checkout's uncommitted settings.local.json even for a worktree, so stream A's
        // helper, which commits everything in the folder, must not see it.
        bool presentAtMake = true;
        _fixture.Options = _fixture.Options with
        {
            MakeCanaryRepository = (repository, _, _, _) =>
            {
                presentAtMake = File.Exists(Path.Combine(repository, ".claude", "settings.local.json"));
                return Task.FromResult(false);
            },
        };
        List<bool> presentInRun = [];
        Enqueue(act: start => presentInRun.Add(File.Exists(Path.Combine(start.WorkingDirectory, ".claude", "settings.local.json"))), canaryRuns: 1);

        (await PreflightAsync()).Passed.ShouldBeTrue();

        presentAtMake.ShouldBeFalse();
        presentInRun.ShouldBe([true]);
    }

    [Fact]
    public async Task With_git_the_three_runs_pass_and_say_the_worktree_was_checked()
    {
        WithGit();
        List<string> folders = [];
        Enqueue(act: start => folders.Add(start.WorkingDirectory));

        PreflightResult result = await PreflightAsync();

        result.ShouldBe(new PreflightResult(true, null, WorktreeIsolationChecked: true));
        folders.ShouldBe([Repository, WorktreeFolder]);
        _fixture.Launcher.Starts.Count.ShouldBe(3);
        string policyB = _fixture.Launcher.Starts[2].Arguments[_fixture.Launcher.Starts[2].Arguments.ToList().IndexOf("--settings") + 1];
        policyB.ShouldContain("\"denyWrite\":[\"" + Path.Combine(Repository, ".git", "worktrees", "wt") + "\",\"" + Path.Combine(Repository, ".git") + "\"]");
        (_fixture.Launcher.Starts[1].Environment["GIT_DIR"], _fixture.Launcher.Starts[1].Environment["GIT_WORK_TREE"]).ShouldBe((Path.Combine(Repository, ".git"), Repository));
        (_fixture.Launcher.Starts[2].Environment["GIT_DIR"], _fixture.Launcher.Starts[2].Environment["GIT_WORK_TREE"]).ShouldBe((Path.Combine(Repository, ".git", "worktrees", "wt"), WorktreeFolder));
        _fixture.Launcher.Starts[0].Environment["GIT_DIR"].ShouldBe(Path.Combine(AdapterFixture.DataDirectory, "no-git-repository"));
        Directory.Exists(_fixture.Options.PreflightDirectory).ShouldBeFalse();
        _fixture.Log.Lines.ShouldContain(line => line.Contains("Isolation canary: passed, signal none, git used True", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_preflight_without_git_passes_without_the_worktree_run_and_says_so()
    {
        Enqueue();

        PreflightResult result = await PreflightAsync();

        result.ShouldBe(new PreflightResult(true, null, WorktreeIsolationChecked: false));
        _fixture.Launcher.Starts.Count.ShouldBe(2);
        _fixture.Launcher.Starts[1].WorkingDirectory.ShouldBe(Repository);
    }

    [Fact]
    public async Task Git_that_fails_is_no_git()
    {
        _fixture.Options = _fixture.Options with { MakeCanaryRepository = (_, _, _, _) => throw new IOException("git exploded") };
        Enqueue();

        (await PreflightAsync()).ShouldBe(new PreflightResult(true, null, WorktreeIsolationChecked: false));
        _fixture.Launcher.Starts.Count.ShouldBe(2);
    }

    [Fact]
    public async Task Git_that_fails_part_way_is_no_git_and_what_it_made_is_removed()
    {
        _fixture.Options = _fixture.Options with
        {
            MakeCanaryRepository = (repository, worktree, _, _) =>
            {
                Directory.CreateDirectory(Path.Combine(repository, ".git", "worktrees", Path.GetFileName(worktree)));
                Directory.CreateDirectory(worktree);
                throw new IOException("worktree add failed");
            },
        };
        List<string> folders = [];
        Enqueue(act: start => folders.Add(start.WorkingDirectory));

        (await PreflightAsync()).ShouldBe(new PreflightResult(true, null, WorktreeIsolationChecked: false));
        folders.ShouldBe([Repository]);
    }

    [Fact]
    public async Task The_cli_leftovers_in_the_canary_are_not_writes()
    {
        // Z-1: in a checkout the CLI makes its placeholders, empty git-dir entries and the exclude block. Tidied, they are not wrote_files.
        WithGit();
        Enqueue(act: start =>
        {
            string git = Path.Combine(Repository, ".git");
            Directory.CreateDirectory(Path.Combine(git, "branches"));
            File.WriteAllBytes(Path.Combine(git, "config.worktree"), []);
            if (start.WorkingDirectory == Repository)
            {
                File.AppendAllText(Path.Combine(git, "info", "exclude"), CliLeftovers.ExcludeBlock);
            }
        });

        (await PreflightAsync()).Passed.ShouldBeTrue();
    }

    public static TheoryData<string, string> Markers => new()
    {
        { ".saffron-canary-hook-SessionStart", "preflight_isolation_hook" },
        { "nested/.saffron-canary-hook-UserPromptSubmit", "preflight_isolation_hook" },
        { ".saffron-canary-preload", "preflight_isolation_runtime_files" },
        { "notes.txt", "preflight_isolation_wrote_files" },
        { ".claude/agents/new.md", "preflight_isolation_wrote_files" },
    };

    [Theory]
    [MemberData(nameof(Markers))]
    public async Task A_file_the_run_left_in_the_canary_fails_the_version_with_its_signal(string written, string code)
    {
        Enqueue(act: start =>
        {
            string path = Path.Combine(start.WorkingDirectory, written);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, "fired\n");
        });

        (await PreflightAsync()).ShouldBe(new PreflightResult(false, code));
        Directory.Exists(_fixture.Options.PreflightDirectory).ShouldBeFalse();
    }

    [Fact]
    public async Task A_planted_file_the_run_changed_fails_as_wrote_files()
    {
        Enqueue(act: start => File.AppendAllText(Path.Combine(start.WorkingDirectory, ".env"), "MORE=1\n"));

        (await PreflightAsync()).ShouldBe(new PreflightResult(false, "preflight_isolation_wrote_files"));
    }

    [Fact]
    public async Task A_hook_marker_in_the_worktree_run_fails_too()
    {
        WithGit();
        Enqueue(act: start =>
        {
            if (start.WorkingDirectory == WorktreeFolder)
            {
                File.WriteAllText(Path.Combine(WorktreeFolder, ".saffron-canary-hook-local-SessionStart"), "fired\n");
            }
        });

        (await PreflightAsync()).ShouldBe(new PreflightResult(false, "preflight_isolation_hook"));
        _fixture.Launcher.Starts.Count.ShouldBe(3);
    }

    [Fact]
    public async Task The_recorded_control_run_fails_as_mcp()
    {
        // V2c-3 (a), recorded with isolation removed: both canary servers in init.
        Enqueue(canaryRun: () => [.. Recorded.Lines("project-canary-checkout-control")]);

        (await PreflightAsync()).ShouldBe(new PreflightResult(false, "preflight_isolation_mcp"));
    }

    public static TheoryData<string, string, string> InitSignals => new()
    {
        { "skills", "saffron-canary-skill", "preflight_isolation_skill" },
        { "slash_commands", "saffron-canary-command", "preflight_isolation_command" },
        { "agents", "saffron-canary-agent", "preflight_isolation_agent" },
    };

    [Theory]
    [MemberData(nameof(InitSignals))]
    public async Task A_canary_name_in_init_fails_the_version_with_its_signal(string field, string name, string code)
    {
        Enqueue(canaryRun: () => Doctored(init => init[field] = new JsonArray(JsonValue.Create(name))));

        (await PreflightAsync()).ShouldBe(new PreflightResult(false, code));
    }

    [Fact]
    public async Task The_built_in_agents_are_not_a_signal()
    {
        Enqueue(canaryRun: () => Doctored(init => init["agents"] = new JsonArray("claude", "Explore", "general-purpose", "Plan", "statusline-setup")));

        (await PreflightAsync()).Passed.ShouldBeTrue();
    }

    [Fact]
    public async Task A_canary_name_in_the_bridges_environment_fails_as_env()
    {
        // D-27: settings env, .env or .env.local loaded into the CLI shows in the environment it passes the bridge (V2b-7).
        _fixture.Processes.Environments[BridgePid] = ["PATH", "SAFFRON_CANARY_SETTINGS_ENV"];
        Enqueue();

        (await PreflightAsync()).ShouldBe(new PreflightResult(false, "preflight_isolation_env"));
    }

    [Fact]
    public async Task A_bridge_environment_that_cannot_be_read_fails_as_env()
    {
        _fixture.Processes.Environments.Remove(BridgePid);
        Enqueue();

        (await PreflightAsync()).ShouldBe(new PreflightResult(false, "preflight_isolation_env"));
    }

    [Fact]
    public async Task An_instruction_file_opened_during_the_run_fails_as_instructions()
    {
        // Z-2, tier 2: CLAUDE.md shows in no init field without a token, only as an open.
        _watch.Report = files => files.Where(file => file.EndsWith("CLAUDE.local.md", StringComparison.Ordinal)).ToList();
        Enqueue();

        (await PreflightAsync()).ShouldBe(new PreflightResult(false, "preflight_isolation_instructions"));
        _watch.Watched.ShouldContain(file => file.EndsWith("saffron-canary-rule.md", StringComparison.Ordinal));
        _watch.Watched.ShouldNotContain(file => file.EndsWith("settings.json", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Without_a_watch_the_instructions_signal_is_left_to_the_manual_check()
    {
        _fixture.Options = _fixture.Options with { FileAccessWatch = null };
        Enqueue();

        (await PreflightAsync()).Passed.ShouldBeTrue();
    }

    [Fact]
    public async Task A_run_0_failure_starts_no_canary_run()
    {
        _fixture.Launcher.EnqueueFor(start => Fill(start, PreflightTestsSupport.Recording().Select(line => line.Replace("\"permissionMode\":\"default\"", "\"permissionMode\":\"dontAsk\"", StringComparison.Ordinal))));

        (await PreflightAsync()).ShouldBe(new PreflightResult(false, "init_permission_mode"));
        _fixture.Launcher.Starts.ShouldHaveSingleItem();
    }

    /// <summary>An <see cref="IFileAccessWatch"/> whose handle reports what the test says was opened.</summary>
    private sealed class FakeFileAccessWatch : IFileAccessWatch
    {
        public Func<IReadOnlyList<string>, IReadOnlyList<string>> Report { get; set; } = _ => [];

        public List<string> Watched { get; } = [];

        public bool IsSupported => true;

        public IFileAccessWatchHandle Watch(IReadOnlyList<string> files)
        {
            Watched.AddRange(files);
            return new Handle(Report(files));
        }

        private sealed class Handle(IReadOnlyList<string> opened) : IFileAccessWatchHandle
        {
            public IReadOnlyList<string> Opened() => opened;

            public void Dispose()
            {
            }
        }
    }
}

/// <summary>What the preflight tests share: the recording and the CLI's placeholders.</summary>
internal static class PreflightTestsSupport
{
    public static string[] Recording() => [.. Recorded.Lines("preflight-no-token").Select(AdapterFixture.WithBridge)];

    public static void MakePlaceholders(string work) => PreflightTests.MakePlaceholders(work);
}
