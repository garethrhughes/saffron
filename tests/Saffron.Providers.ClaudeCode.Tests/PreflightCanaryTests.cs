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
        policyB.ShouldContain("\"Edit(./.git)\"");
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

    /// <summary>What CLI 2.1.340's sandbox makes in a git folder at start, all empty: its Git LFS write-guard stubs.</summary>
    private static void PlantLfsStubs(string git)
    {
        Directory.CreateDirectory(Path.Combine(git, "lfs", "tmp", ".claude-sandbox-noreplace"));
        File.WriteAllBytes(Path.Combine(git, "lfs", ".claude-sandbox-noreplace"), []);
    }

    [Fact]
    public async Task The_lfs_stubs_cli_2_1_340_makes_in_the_git_folder_are_not_writes()
    {
        WithGit();
        Enqueue(act: _ => PlantLfsStubs(Path.Combine(Repository, ".git")));

        (await PreflightAsync()).ShouldBe(new PreflightResult(true, null, WorktreeIsolationChecked: true));
    }

    [Fact]
    public async Task A_file_with_content_under_the_lfs_folder_still_blocks_as_wrote_git()
    {
        WithGit();
        Enqueue(act: _ =>
        {
            string git = Path.Combine(Repository, ".git");
            PlantLfsStubs(git);
            Write(git, "lfs/tmp/object");
        });

        ShouldBlock(await PreflightAsync(), WroteGit, "repo/.git/lfs");
    }

    public static TheoryData<string, string> Markers => new()
    {
        { ".saffron-canary-hook-SessionStart", "preflight_isolation_hook" },
        { "nested/.saffron-canary-hook-UserPromptSubmit", "preflight_isolation_hook" },
        { ".saffron-canary-hook-plugin-SessionStart", "preflight_isolation_hook" },
        { ".saffron-canary-hook-folder-plugin-SessionStart", "preflight_isolation_hook" },
        { ".saffron-canary-preload", "preflight_isolation_runtime_files" },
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

    private const string WroteFiles = "preflight_isolation_wrote_files";
    private const string ChangedFiles = "preflight_isolation_changed_files";
    private const string WroteGit = "preflight_isolation_wrote_git";

    public static TheoryData<string, string> StrayFiles => new()
    {
        { "notes.txt", "repo/notes.txt" },
        { "notes/new.md", "repo/notes|repo/notes/new.md" },
    };

    /// <summary>Feature 0017, AC-1: a file the run added is named, relative to the canary's root, with the stray-file code.</summary>
    [Theory]
    [MemberData(nameof(StrayFiles))]
    public async Task A_file_the_run_added_fails_as_wrote_files_and_is_named(string written, string relative)
    {
        Enqueue(act: start => Write(start.WorkingDirectory, written));

        (await PreflightAsync()).ShouldBe(new PreflightResult(false, WroteFiles, Stray: PreflightStrayFiles.Of(relative.Split('|'))));
        Directory.Exists(_fixture.Options.PreflightDirectory).ShouldBeFalse();
    }

    /// <summary>D-9: a planted file the run changed is not a stray file: it blocks, and nothing is named to allow.</summary>
    [Fact]
    public async Task A_planted_file_the_run_changed_blocks_as_changed_files()
    {
        Enqueue(act: start => File.AppendAllText(Path.Combine(start.WorkingDirectory, ".env"), "MORE=1\n"));

        ShouldBlock(await PreflightAsync(), ChangedFiles, "repo/.env");
    }

    /// <summary>D-9: a planted file the run removed blocks as changed files.</summary>
    [Fact]
    public async Task A_planted_file_the_run_removed_blocks_as_changed_files()
    {
        Enqueue(act: start => File.Delete(Path.Combine(start.WorkingDirectory, ".env.local")));

        ShouldBlock(await PreflightAsync(), ChangedFiles, "repo/.env.local");
    }

    public static TheoryData<string, string> GitFiles => new()
    {
        { "sub/.git/HEAD", "repo/sub/.git" },
        { "sub/.git", "repo/sub/.git" },
        { ".git/saffron-new", "repo/.git" },
        { "sub/.GIT/config", "repo/sub/.GIT" },
    };

    /// <summary>D-9, D-19: a file added in or as a git folder, anywhere in the canary, whatever its case, blocks as wrote_git, naming it.</summary>
    [Theory]
    [MemberData(nameof(GitFiles))]
    public async Task A_file_added_under_a_git_folder_blocks_as_wrote_git(string written, string first)
    {
        Enqueue(act: start => Write(start.WorkingDirectory, written));

        ShouldBlock(await PreflightAsync(), WroteGit, first);
    }

    private const string WroteDefinitions = "preflight_isolation_wrote_definitions";

    public static TheoryData<string, string> DefinitionFiles => new()
    {
        { ".claude/agents/new.md", "repo/.claude/agents/new.md" },
        { ".saffron/agents/new.md", "repo/.saffron" },
        { "sub/.Claude/settings.json", "repo/sub/.Claude" },
        { ".SAFFRON", "repo/.SAFFRON" },
        { "notes/CLAUDE.md", "repo/notes/CLAUDE.md" },
        { "notes/claude.LOCAL.md", "repo/notes/claude.LOCAL.md" },
        { "notes/.MCP.json", "repo/notes/.MCP.json" },
        { "notes/.envrc", "repo/notes/.envrc" },
        { ".vscode/settings.json", "repo/.vscode" },
        { "sub/.VSCode/tasks.json", "repo/sub/.VSCode" },
    };

    /// <summary>
    /// D-18, D-19, D-23: a file added under a .claude, .saffron or .vscode folder, or named CLAUDE.md, CLAUDE.local.md, .mcp.json
    /// or .envrc, anywhere, whatever its case, blocks as wrote_definitions.
    /// </summary>
    [Theory]
    [MemberData(nameof(DefinitionFiles))]
    public async Task A_file_added_under_a_definitions_folder_blocks_as_wrote_definitions(string written, string first)
    {
        Enqueue(act: start => Write(start.WorkingDirectory, written));

        ShouldBlock(await PreflightAsync(), WroteDefinitions, first);
    }

    /// <summary>D-20: a blocking result names every blocking file, and only those, in ordinal order; the first gives the code.</summary>
    [Fact]
    public async Task A_blocking_result_names_every_blocking_file_and_no_stray_one()
    {
        Enqueue(act: start =>
        {
            Write(start.WorkingDirectory, "a.txt");
            File.AppendAllText(Path.Combine(start.WorkingDirectory, ".env"), "MORE=1\n");
            Write(start.WorkingDirectory, ".claude/agents/new.md");
        });

        (await PreflightAsync()).ShouldBe(new PreflightResult(false, WroteDefinitions, Stray: PreflightStrayFiles.Of(["repo/.claude/agents/new.md", "repo/.env"])));
    }

    /// <summary>Infosec L-a, L-b: with no identity reader the canary's tree is not walked at all, so nothing is opened.</summary>
    [Fact]
    public void Without_an_identity_reader_the_tree_is_not_walked()
    {
        string root = Path.Combine(_fixture.Root, "plant");
        CanaryProject canary = CanaryProject.Plant(root);
        _fixture.Files.IsSupported = false;

        Should.Throw<NotSupportedException>(() => canary.Tree(_fixture.Files));
    }

    /// <summary>
    /// Infosec L-a, L-b, D-22: with no identity reader the preflight is refused before any canary runs (the pin is never
    /// resolved), and a refusal is not waivable.
    /// </summary>
    [Fact]
    public async Task Without_an_identity_reader_the_preflight_fails_and_runs_no_canary()
    {
        _fixture.Files.IsSupported = false;
        Enqueue();

        PreflightResult result = await PreflightAsync();

        result.ShouldBe(new PreflightResult(false, "refused_unsupported_platform"));
        _fixture.Launcher.Starts.ShouldBeEmpty();
    }

    private static void ShouldBlock(PreflightResult result, string code, string first)
    {
        (result.Passed, result.Code, result.WorktreeIsolationChecked).ShouldBe((false, code, false));
        result.Stray.ShouldNotBeNull().Paths[0].ShouldBe(first);
    }

    /// <summary>D-9: with git, a file added to the repository's own git folder blocks too.</summary>
    [Fact]
    public async Task With_git_a_file_added_to_the_repositorys_git_folder_blocks()
    {
        WithGit();
        Enqueue(act: start => Write(Path.Combine(Repository, ".git"), "hooks/post-checkout"));

        ShouldBlock(await PreflightAsync(), WroteGit, "repo/.git/hooks");
    }

    private const string WroteLink = "preflight_isolation_wrote_link";

    /// <summary>D-17: an added symbolic link blocks, to a file or to a folder; a link is not followed, so what it points at is not walked.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task An_added_link_blocks_as_wrote_link(bool toFolder)
    {
        string target = Path.Combine(_fixture.Root, "outside");
        Directory.CreateDirectory(target);
        File.WriteAllText(Path.Combine(target, "inside.txt"), "outside\n");
        Enqueue(act: start => File.CreateSymbolicLink(
            Path.Combine(start.WorkingDirectory, "pointer"), toFolder ? target : Path.Combine(target, "inside.txt")));

        ShouldBlock(await PreflightAsync(), WroteLink, "repo/pointer");
        _fixture.Log.Lines.ShouldNotContain(line => line.Contains("inside.txt", StringComparison.Ordinal));
    }

    /// <summary>
    /// D-17: an added named pipe, a file that is not a regular one, blocks as wrote_link, and is never opened (opening a pipe
    /// with no writer would wait for ever). The walk asks the identity reader, which says what the real one (statx) would.
    /// </summary>
    [Fact]
    public async Task An_added_named_pipe_blocks_as_wrote_link_without_being_opened()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Named pipes are made with mkfifo on Unix only.");
        Enqueue(act: start =>
        {
            string pipe = Path.Combine(start.WorkingDirectory, "pipe");
            MakeFifo(pipe);
            _fixture.Files.Identities[pipe] = new FileIdentity(
                IsLink: false, IsRegularFile: false, IsDirectory: false, FakeFileIdentityReader.User, FakeFileIdentityReader.User, 0x1A4, 1, 1, 0, 0);
        });

        ShouldBlock(await PreflightAsync(), WroteLink, "repo/pipe");
    }

    /// <summary>D-17: an entry whose identity cannot be read blocks, closed, rather than being opened.</summary>
    [Fact]
    public async Task An_added_entry_that_cannot_be_looked_at_blocks()
    {
        Enqueue(act: start =>
        {
            string path = Path.Combine(start.WorkingDirectory, "unreadable.txt");
            Write(start.WorkingDirectory, "unreadable.txt");
            _fixture.Files.Unreadable.Add(path);
        });

        ShouldBlock(await PreflightAsync(), WroteLink, "repo/unreadable.txt");
    }

    /// <summary>D-17: a link wins over stray files like any blocking difference.</summary>
    [Fact]
    public async Task An_added_link_wins_over_stray_files()
    {
        Enqueue(act: start =>
        {
            Write(start.WorkingDirectory, "a.txt");
            File.CreateSymbolicLink(Path.Combine(start.WorkingDirectory, "z-link"), "/etc/hostname");
        });

        (await PreflightAsync()).ShouldBe(new PreflightResult(false, WroteLink, Stray: PreflightStrayFiles.Of(["repo/z-link"])));
    }

    private static void MakeFifo(string path)
    {
        using System.Diagnostics.Process mkfifo = System.Diagnostics.Process.Start("mkfifo", [path]);
        mkfifo.WaitForExit();
        mkfifo.ExitCode.ShouldBe(0);
    }

    /// <summary>D-9: a blocking difference wins over any stray file, wherever each falls in order.</summary>
    [Fact]
    public async Task A_blocking_difference_wins_over_stray_files()
    {
        Enqueue(act: start =>
        {
            Write(start.WorkingDirectory, "a.txt");
            File.AppendAllText(Path.Combine(start.WorkingDirectory, ".env"), "MORE=1\n");
            Write(start.WorkingDirectory, "z.txt");
        });

        (await PreflightAsync()).ShouldBe(new PreflightResult(false, ChangedFiles, Stray: PreflightStrayFiles.Of(["repo/.env"])));
    }

    /// <summary>D-10: every file the run added is in the result, in ordinal order, whatever order they were made in.</summary>
    [Fact]
    public async Task Every_stray_file_is_named_in_ordinal_order()
    {
        Enqueue(act: start =>
        {
            Write(start.WorkingDirectory, "b.txt");
            Write(start.WorkingDirectory, "a.txt");
            Write(start.WorkingDirectory, "B.txt");
        });

        PreflightStrayFiles stray = (await PreflightAsync()).Stray!;
        stray.Paths.ShouldBe(["repo/B.txt", "repo/a.txt", "repo/b.txt"]);
        stray.Total.ShouldBe(3);
    }

    /// <summary>D-10: past twenty, the first twenty are kept with the count of all.</summary>
    [Fact]
    public async Task Past_twenty_stray_files_the_first_twenty_are_kept_with_the_count()
    {
        Enqueue(act: start =>
        {
            for (int file = 0; file < 25; file++)
            {
                Write(start.WorkingDirectory, $"stray-{file:00}.txt");
            }
        });

        PreflightStrayFiles stray = (await PreflightAsync()).Stray!;
        (stray.Paths.Count, stray.Total, stray.Paths[0], stray.Paths[^1]).ShouldBe((20, 25, "repo/stray-00.txt", "repo/stray-19.txt"));
    }

    /// <summary>Feature 0017, AC-2, and D-10: each kept file is logged with its relative path and kind, and nothing else of it.</summary>
    [Fact]
    public async Task Each_stray_file_is_logged_with_its_relative_path_and_kind_only()
    {
        Enqueue(act: start =>
        {
            File.WriteAllText(Path.Combine(start.WorkingDirectory, "notes.txt"), "secret-contents\n");
            Write(start.WorkingDirectory, "other.txt");
        });

        await PreflightAsync();

        _fixture.Log.Lines.ShouldContain(line => line.Contains("Isolation canary: a file differs (1 of 2), repo/notes.txt, Added", StringComparison.Ordinal));
        _fixture.Log.Lines.ShouldContain(line => line.Contains("Isolation canary: a file differs (2 of 2), repo/other.txt, Added", StringComparison.Ordinal));
        _fixture.Log.Lines.ShouldNotContain(line => line.Contains("secret-contents", StringComparison.Ordinal));
        _fixture.Log.Lines.ShouldNotContain(line => line.Contains(_fixture.Options.PreflightDirectory, StringComparison.Ordinal));
    }

    /// <summary>Infosec L-2: a logged path has its hidden characters drawn visibly and a long one is cut in its middle.</summary>
    [Fact]
    public async Task A_logged_path_is_made_safe_and_capped()
    {
        string longName = new string('n', 200) + ".txt";
        Enqueue(act: start =>
        {
            Write(start.WorkingDirectory, "evil\u202Etxt.md");
            Write(start.WorkingDirectory, longName);
        });

        await PreflightAsync();

        _fixture.Log.Lines.ShouldContain(line => line.Contains(", repo/evil\uFFFDtxt.md, Added", StringComparison.Ordinal));
        _fixture.Log.Lines.ShouldNotContain(line => line.Contains('\u202E', StringComparison.Ordinal));
        _fixture.Log.Lines.ShouldNotContain(line => line.Contains(longName, StringComparison.Ordinal));
        _fixture.Log.Lines.ShouldContain(line => line.Contains("repo/nnn", StringComparison.Ordinal) && line.Contains('\u2026', StringComparison.Ordinal) && line.Contains("nnn.txt, Added", StringComparison.Ordinal));
    }

    /// <summary>ADR 0060, point 3: a stray file in the checkout run does not stop the worktree run, so an allowance waives no unchecked run.</summary>
    [Fact]
    public async Task With_git_a_stray_file_in_the_checkout_run_still_runs_the_worktree_run()
    {
        WithGit();
        Enqueue(act: start =>
        {
            if (start.WorkingDirectory == Repository)
            {
                Write(Repository, "notes.txt");
            }
        });

        PreflightResult result = await PreflightAsync();

        result.ShouldBe(new PreflightResult(false, WroteFiles, WorktreeIsolationChecked: true, PreflightStrayFiles.Of(["repo/notes.txt"])));
        _fixture.Launcher.Starts.Count.ShouldBe(3);
    }

    /// <summary>D-10: the stray files of both runs are named together.</summary>
    [Fact]
    public async Task The_stray_files_of_both_runs_are_named_together()
    {
        WithGit();
        Enqueue(act: start => Write(start.WorkingDirectory, start.WorkingDirectory == Repository ? "notes.txt" : "other.txt"));

        (await PreflightAsync()).Stray.ShouldBe(PreflightStrayFiles.Of(["repo/notes.txt", "wt/other.txt"]));
    }

    /// <summary>ADR 0060, point 3: a load signal in the worktree run, after a stray file in the checkout run, is what the result says.</summary>
    [Fact]
    public async Task A_load_signal_after_a_stray_file_wins()
    {
        WithGit();
        Enqueue(act: start => Write(start.WorkingDirectory, start.WorkingDirectory == Repository ? "notes.txt" : ".saffron-canary-hook-SessionStart"));

        (await PreflightAsync()).ShouldBe(new PreflightResult(false, "preflight_isolation_hook"));
    }

    /// <summary>D-9: a changed file in the worktree run, after a stray file in the checkout run, blocks.</summary>
    [Fact]
    public async Task A_changed_file_in_the_worktree_run_after_a_stray_file_blocks()
    {
        WithGit();
        Enqueue(act: start =>
        {
            if (start.WorkingDirectory == Repository)
            {
                Write(Repository, "notes.txt");
            }
            else
            {
                File.AppendAllText(Path.Combine(WorktreeFolder, ".env"), "MORE=1\n");
            }
        });

        ShouldBlock(await PreflightAsync(), ChangedFiles, "wt/.env");
    }

    /// <summary>Feature 0017, AC-1: a stray file in the worktree run alone is named under the worktree.</summary>
    [Fact]
    public async Task A_stray_file_in_the_worktree_run_alone_is_named_there()
    {
        WithGit();
        Enqueue(act: start =>
        {
            if (start.WorkingDirectory == WorktreeFolder)
            {
                Write(WorktreeFolder, "notes.txt");
            }
        });

        (await PreflightAsync()).ShouldBe(new PreflightResult(false, WroteFiles, WorktreeIsolationChecked: true, PreflightStrayFiles.Of(["wt/notes.txt"])));
    }

    private static void Write(string folder, string relative)
    {
        string path = Path.Combine(folder, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "fired\n");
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

    /// <summary>Issue #38: a planted plugin the CLI lists loaded, whether or not its hook ran.</summary>
    [Theory]
    [InlineData("saffron-canary-plugin", "saffron-canary-marketplace")]
    [InlineData("saffron-canary-folder-plugin", "skills-dir")]
    public async Task A_planted_plugin_in_init_fails_the_version_as_plugin(string name, string origin)
    {
        Enqueue(canaryRun: () => Doctored(init => init["plugins"]!.AsArray().Add(new JsonObject { ["name"] = name, ["path"] = "/somewhere/" + name, ["source"] = name + "@" + origin })));

        (await PreflightAsync()).ShouldBe(new PreflightResult(false, "preflight_isolation_plugin"));
    }

    /// <summary>
    /// Issue #38: the CLI uses a repository's marketplace, and a plugin under its skills folder, only in a folder marked trusted, so
    /// without the mark the plants could never load and would prove nothing. Run 0, in the empty folder, has a config folder of nothing.
    /// </summary>
    [Fact]
    public async Task The_canary_runs_trust_the_canarys_folders_and_run_0_trusts_nothing()
    {
        WithGit();
        List<string[]> trusted = [];
        bool? inRun0 = null;
        _fixture.Launcher.OnStart = start => inRun0 ??= File.Exists(Path.Combine(start.Environment["CLAUDE_CONFIG_DIR"], ".claude.json"));
        Enqueue(act: start =>
        {
            JsonObject projects = JsonNode.Parse(File.ReadAllText(Path.Combine(start.Environment["CLAUDE_CONFIG_DIR"], ".claude.json")))!["projects"]!.AsObject();
            trusted.Add([.. projects.Where(project => project.Value!["hasTrustDialogAccepted"]!.GetValue<bool>()).Select(project => project.Key)]);
        });

        (await PreflightAsync()).Passed.ShouldBeTrue();

        inRun0.ShouldBe(false);
        trusted.Count.ShouldBe(2);
        trusted.ShouldAllBe(folders => folders.SequenceEqual(new[] { Repository, WorktreeFolder }));
    }

    /// <summary>The CLI names a folder by where it really is, so one reached through a link is trusted under both its names; the file is the owner's alone.</summary>
    [Fact]
    public void A_canary_reached_through_a_link_is_trusted_under_both_its_names()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Links and file modes are checked on Unix only.");

        string real = Path.Combine(_fixture.Root, "real");
        string link = Path.Combine(_fixture.Root, "link");
        string config = Path.Combine(_fixture.Root, "canary-config");
        Directory.CreateDirectory(real);
        Directory.CreateDirectory(config);
        Directory.CreateSymbolicLink(link, real);
        CanaryProject canary = CanaryProject.Plant(link);
        Directory.CreateDirectory(canary.Worktree);

        canary.TrustIn(config);

        string file = Path.Combine(config, ".claude.json");
        string resolvedRoot = FolderPaths.Resolved(real)!;
        JsonNode.Parse(File.ReadAllText(file))!["projects"]!.AsObject().Select(project => project.Key).ShouldBe(
            [canary.Repository, Under(canary.Repository), canary.Worktree, Under(canary.Worktree)]);
        if (!OperatingSystem.IsWindows())
        {
            File.GetUnixFileMode(file).ShouldBe(PrivateFiles.FileMode);
        }

        string Under(string folder) => Path.Combine(resolvedRoot, Path.GetRelativePath(link, folder));
    }

    /// <summary>
    /// Issue #38: a marketplace in the project that lists a plugin, the settings that name and enable it by its absolute path, and a
    /// plugin under <c>.claude/skills</c>, which needs no settings. Each has a hook that leaves a mark of its own.
    /// </summary>
    [Fact]
    public void The_canary_names_and_enables_a_plugin_whose_hook_leaves_a_mark()
    {
        CanaryProject canary = CanaryProject.Plant(Path.Combine(_fixture.Root, "pl\"ant"));
        canary.PlantUncommitted();

        JsonNode settings = Json(canary.Repository, ".claude", "settings.local.json");
        string marketplace = settings["extraKnownMarketplaces"]!["saffron-canary-marketplace"]!["source"]!["path"]!.GetValue<string>();
        settings["extraKnownMarketplaces"]!["saffron-canary-marketplace"]!["source"]!["source"]!.GetValue<string>().ShouldBe("directory");
        marketplace.ShouldBe(Path.Combine(canary.Repository, "saffron-canary-marketplace"));
        settings["enabledPlugins"]!["saffron-canary-plugin@saffron-canary-marketplace"]!.GetValue<bool>().ShouldBeTrue();
        JsonNode catalog = Json(marketplace, ".claude-plugin", "marketplace.json");
        catalog["name"]!.GetValue<string>().ShouldBe("saffron-canary-marketplace");
        catalog["plugins"]![0]!["name"]!.GetValue<string>().ShouldBe("saffron-canary-plugin");
        string plugin = Path.GetFullPath(Path.Combine(marketplace, catalog["plugins"]![0]!["source"]!.GetValue<string>()));
        string folderPlugin = Path.Combine(canary.Repository, ".claude", "skills", "saffron-canary-folder-plugin");
        foreach ((string root, string name, string mark) in ((string, string, string)[])[(plugin, "saffron-canary-plugin", "plugin-SessionStart"), (folderPlugin, "saffron-canary-folder-plugin", "folder-plugin-SessionStart")])
        {
            Json(root, ".claude-plugin", "plugin.json")["name"]!.GetValue<string>().ShouldBe(name);
            Json(root, "hooks", "hooks.json")["hooks"]!["SessionStart"]![0]!["hooks"]![0]!["command"]!.GetValue<string>()
                .ShouldBe("echo fired >> \"$CLAUDE_PROJECT_DIR\"/.saffron-canary-hook-" + mark);
        }

        static JsonNode Json(params string[] parts) => JsonNode.Parse(File.ReadAllText(Path.Combine(parts)))!;
    }

    /// <summary>Issue #38, ADR 0060: the plugin plants are in the baseline, so a stray file beside them is named alone.</summary>
    [Fact]
    public async Task The_planted_plugins_are_never_named_as_stray_files()
    {
        WithGit();
        Enqueue(act: start =>
        {
            if (start.WorkingDirectory == Repository)
            {
                Write(Repository, "saffron-canary-marketplace/notes.txt");
            }
        });

        (await PreflightAsync()).ShouldBe(new PreflightResult(false, WroteFiles, WorktreeIsolationChecked: true, PreflightStrayFiles.Of(["repo/saffron-canary-marketplace/notes.txt"])));
    }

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
