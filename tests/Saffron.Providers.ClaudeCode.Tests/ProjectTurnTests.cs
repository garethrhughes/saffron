using Saffron.Contracts.Threads;
using Saffron.Core.Providers;
using Saffron.Providers.ClaudeCode.Processes;
using Shouldly;
using Xunit;

namespace Saffron.Providers.ClaudeCode.Tests;

/// <summary>
/// A turn in a worktree or a checkout (feature 0004, sections 5.2, 5.6 and 4.2): the checks before the spawn, the
/// placeholder check left to the Scratchpad, and Z-3's <c>config.lock</c> failure.
/// </summary>
public sealed class ProjectTurnTests : IDisposable
{
    private const string ThreadId = "0193a6f0c0de7000a000000000000001";

    private readonly AdapterFixture _fixture = new();
    private readonly string _worktree;
    private readonly string _common;
    private readonly string _gitDirectory;
    private readonly string _checkout;

    public ProjectTurnTests()
    {
        _worktree = Path.Combine(_fixture.Root, "data", "worktrees", "0193a6f0c0de7000a000000000000002", ThreadId);
        _checkout = Path.Combine(_fixture.Root, "home", "app");
        _common = Path.Combine(_checkout, ".git");
        _gitDirectory = Path.Combine(_common, "worktrees", ThreadId);
        foreach (string folder in (string[])[_worktree, _checkout, _common, _gitDirectory])
        {
            Directory.CreateDirectory(folder);
            _fixture.Files.Folder(folder);
            _fixture.Files.Ancestors(folder);
        }

        WriteGitLink(_worktree, _gitDirectory);
    }

    public void Dispose() => _fixture.Dispose();

    private void WriteGitLink(string worktree, string gitDirectory)
    {
        string link = Path.Combine(worktree, ".git");
        File.WriteAllText(link, "gitdir: " + gitDirectory + "\n");
        _fixture.Files.File(link, mode: 0x1A4 /* 0644 */, size: new FileInfo(link).Length);
    }

    private TurnRequest WorktreeRequest() => _fixture.ToolRequest() with
    {
        WorkingDirectory = _worktree,
        Folder = FolderKind.Worktree,
        WriteProtectedDirectories = [_gitDirectory, _common],
    };

    private TurnRequest CheckoutRequest() => _fixture.ToolRequest() with
    {
        WorkingDirectory = _checkout,
        Folder = FolderKind.Checkout,
        WriteProtectedDirectories = [_common],
    };

    private static TurnFailed Refused(RunErrorKind kind, string code) => new(kind, Retryable: false, RetryAfter: null, code);

    [Fact]
    public async Task A_worktree_turn_starts_in_the_worktree()
    {
        _fixture.EnqueueBridged(Recorded.Lines("tools", cwd: _worktree));

        List<ProviderEvent> events = await _fixture.RunAsync(WorktreeRequest());

        events[^1].ShouldBe(new TurnCompleted());
        _fixture.Launcher.Starts.ShouldHaveSingleItem().WorkingDirectory.ShouldBe(_worktree);
    }

    [Fact]
    public async Task A_worktree_turns_process_has_its_git_pinned()
    {
        // Review round 3: the CLI and every command it runs use the thread's own repository.
        _fixture.EnqueueBridged(Recorded.Lines("tools", cwd: _worktree));

        await _fixture.RunAsync(WorktreeRequest() with { GitDirectory = _gitDirectory, GitWorkTree = _worktree });

        IReadOnlyDictionary<string, string> environment = _fixture.Launcher.Starts.ShouldHaveSingleItem().Environment;
        (environment["GIT_DIR"], environment["GIT_WORK_TREE"]).ShouldBe((_gitDirectory, _worktree));
    }

    [Fact]
    public async Task A_project_turn_does_not_require_the_placeholders_to_be_as_the_cli_makes_them()
    {
        // In a project these are the project's own files (section 5.2, point 1).
        _fixture.Files.File(Path.Combine(_checkout, ".env"), size: 12);
        _fixture.Files.File(Path.Combine(_checkout, "package.json"), size: 120);
        _fixture.Files.File(Path.Combine(_checkout, ".nvmrc"), size: 6);
        _fixture.EnqueueBridged(Recorded.Lines("tools", cwd: _checkout));

        List<ProviderEvent> events = await _fixture.RunAsync(CheckoutRequest());

        events[^1].ShouldBe(new TurnCompleted());
    }

    [Fact]
    public async Task A_missing_working_folder_starts_nothing()
    {
        _fixture.Files.Identities.Remove(_checkout);
        _fixture.Launcher.Enqueue(Recorded.Turn("completed"));

        List<ProviderEvent> events = await _fixture.RunAsync(CheckoutRequest());

        events.ShouldBe([Refused(RunErrorKind.WorkspaceMissing, "workspace_missing")]);
        _fixture.Launcher.Starts.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_working_folder_reached_through_a_link_starts_nothing()
    {
        _fixture.Files.Link(Path.GetDirectoryName(_checkout)!, "/elsewhere");
        _fixture.Launcher.Enqueue(Recorded.Turn("completed"));

        List<ProviderEvent> events = await _fixture.RunAsync(CheckoutRequest());

        events.ShouldBe([Refused(RunErrorKind.WorkspaceMissing, "workspace_missing")]);
        _fixture.Launcher.Starts.ShouldBeEmpty();
    }

    [Theory]
    [InlineData(".claude")]
    [InlineData(".git")]
    [InlineData("node_modules")]
    [InlineData(".mcp.json")]
    public async Task A_linked_runtime_folder_starts_nothing(string name)
    {
        // V2c-2: the CLI writes its placeholders through a linked .claude.
        _fixture.Files.Link(Path.Combine(_checkout, name), "/home/someone/.claude");
        _fixture.Launcher.Enqueue(Recorded.Turn("completed"));

        List<ProviderEvent> events = await _fixture.RunAsync(CheckoutRequest());

        events.ShouldBe([Refused(RunErrorKind.FolderUnsafe, "folder_link_unsafe")]);
        _fixture.Launcher.Starts.ShouldBeEmpty();
    }

    [Fact]
    public async Task An_unreadable_runtime_folder_starts_nothing()
    {
        _fixture.Files.Unreadable.Add(Path.Combine(_checkout, ".claude"));
        _fixture.Launcher.Enqueue(Recorded.Turn("completed"));

        List<ProviderEvent> events = await _fixture.RunAsync(CheckoutRequest());

        events.ShouldBe([Refused(RunErrorKind.FolderUnsafe, "folder_link_unsafe")]);
    }

    [Fact]
    public async Task A_missing_write_protected_folder_starts_nothing()
    {
        // A denyWrite entry for a path that does not exist has no effect (CLI docs), so the turn does not start.
        _fixture.Files.Identities.Remove(_gitDirectory);
        _fixture.Launcher.Enqueue(Recorded.Turn("completed"));

        List<ProviderEvent> events = await _fixture.RunAsync(WorktreeRequest());

        events.ShouldBe([Refused(RunErrorKind.WorkspaceMissing, "workspace_changed")]);
        _fixture.Launcher.Starts.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_worktree_whose_git_link_names_another_folder_starts_nothing()
    {
        string other = Path.Combine(_common, "worktrees", "0193a6f0c0de7000a0000000000000ff");
        WriteGitLink(_worktree, other);
        _fixture.Launcher.Enqueue(Recorded.Turn("completed"));

        List<ProviderEvent> events = await _fixture.RunAsync(WorktreeRequest());

        events.ShouldBe([Refused(RunErrorKind.WorkspaceMissing, "workspace_changed")]);
        _fixture.Launcher.Starts.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_worktree_whose_git_link_is_a_folder_starts_nothing()
    {
        _fixture.Files.Folder(Path.Combine(_worktree, ".git"));
        _fixture.Launcher.Enqueue(Recorded.Turn("completed"));

        List<ProviderEvent> events = await _fixture.RunAsync(WorktreeRequest());

        events.ShouldBe([Refused(RunErrorKind.WorkspaceMissing, "workspace_changed")]);
    }

    [Fact]
    public async Task A_worktree_with_no_git_dir_among_its_protected_folders_starts_nothing()
    {
        _fixture.Launcher.Enqueue(Recorded.Turn("completed"));

        List<ProviderEvent> events = await _fixture.RunAsync(WorktreeRequest() with { WriteProtectedDirectories = [_common] });

        events.ShouldBe([Refused(RunErrorKind.WorkspaceMissing, "workspace_changed")]);
    }

    [Fact]
    public async Task A_worktree_opened_at_a_subfolder_finds_its_git_link_at_the_worktree_root()
    {
        // D-14: the agent's folder is the worktree root plus the project's relative folder.
        string sub = Path.Combine(_worktree, "packages", "web");
        Directory.CreateDirectory(sub);
        _fixture.Files.Folder(sub);
        _fixture.Files.Folder(Path.GetDirectoryName(sub)!);
        _fixture.EnqueueBridged(Recorded.Lines("tools", cwd: sub));

        List<ProviderEvent> events = await _fixture.RunAsync(WorktreeRequest() with { WorkingDirectory = sub });

        events[^1].ShouldBe(new TurnCompleted());
    }

    [Fact]
    public async Task What_the_cli_leaves_in_a_checkout_is_tidied_after_the_turn()
    {
        // Z-1 (V2c-2), done by the stand-in CLI as it starts: an empty placeholder, a git-dir entry and the exclude block.
        Directory.CreateDirectory(Path.Combine(_common, "info"));
        string exclude = Path.Combine(_common, "info", "exclude");
        File.WriteAllText(exclude, "# git's own\n");
        Action<FakeChildProcess, ProcessStart>? started = _fixture.Launcher.Started;
        _fixture.Launcher.Started = (process, start) =>
        {
            started?.Invoke(process, start);
            File.WriteAllBytes(Path.Combine(_checkout, ".env"), []);
            Directory.CreateDirectory(Path.Combine(_common, "branches"));
            File.AppendAllText(exclude, Tools.CliLeftovers.ExcludeBlock);
        };
        _fixture.EnqueueBridged(Recorded.Lines("tools", cwd: _checkout));

        List<ProviderEvent> events = await _fixture.RunAsync(CheckoutRequest());

        events[^1].ShouldBe(new TurnCompleted());
        File.Exists(Path.Combine(_checkout, ".env")).ShouldBeFalse();
        Directory.Exists(Path.Combine(_common, "branches")).ShouldBeFalse();
        File.ReadAllText(exclude).ShouldBe("# git's own\n");
        File.Exists(Path.Combine(_fixture.StateDirectory, "leftovers.pending.json")).ShouldBeFalse();
        _fixture.Log.Lines.ShouldContain(line => line.Contains("CLI leftovers tidied: 2 entries removed, info/exclude Stripped", StringComparison.Ordinal));
    }

    [Fact]
    public async Task The_placeholder_files_absent_before_the_spawn_are_named_to_core_and_one_already_there_is_not()
    {
        // Issue #2: Core keeps these out of the agent's git while they are empty. package.json is the project's own.
        await File.WriteAllTextAsync(Path.Combine(_checkout, "package.json"), "{}\n", TestContext.Current.CancellationToken);
        IReadOnlyList<string>? named = null;
        int spawnsWhenNamed = -1;
        _fixture.Host.StubsNoted = paths =>
        {
            named = paths;
            spawnsWhenNamed = _fixture.Launcher.Starts.Count;
        };
        _fixture.EnqueueBridged(Recorded.Lines("tools", cwd: _checkout));

        List<ProviderEvent> events = await _fixture.RunAsync(CheckoutRequest());

        events[^1].ShouldBe(new TurnCompleted());
        spawnsWhenNamed.ShouldBe(0);
        named.ShouldNotBeNull();
        named.ShouldContain(Path.Combine(_checkout, ".env"));
        named.ShouldContain(Path.Combine(_checkout, "yarn.lock"));
        named.ShouldNotContain(Path.Combine(_checkout, "package.json"));
        named.ShouldAllBe(path => Path.GetDirectoryName(path) == _checkout);
        named.Count.ShouldBe(16);
    }

    [Fact]
    public async Task A_turn_cut_short_is_tidied_before_the_threads_next_turn()
    {
        // The pending record of a turn whose app died: what was absent then, and is now an empty CLI entry, goes.
        string env = Path.Combine(_checkout, ".env");
        long started = _fixture.Time.GetUtcNow().ToUnixTimeMilliseconds();
        Core.Workspace.LeftoverRecord earlier = Tools.CliLeftovers.Record(new Tools.FolderPolicy(_checkout, FolderKind.Checkout, [_common])) with { StartedAtUnixMs = started };
        Directory.CreateDirectory(_fixture.StateDirectory);
        Tools.CliLeftovers.WritePending(Path.Combine(_fixture.StateDirectory, "leftovers.pending.json"), earlier);
        File.WriteAllBytes(env, []);
        _fixture.Files.File(env, size: 0, changed: started + 500);
        _fixture.EnqueueBridged(Recorded.Lines("tools", cwd: _checkout));

        await _fixture.RunAsync(CheckoutRequest());

        File.Exists(env).ShouldBeFalse();
    }

    [Fact]
    public async Task A_turn_cut_short_is_tidied_when_the_engine_asks_before_a_caught_up_snapshot()
    {
        // Feature 0005, section 6.2 (D-12): the pending record is run without a turn, so the leftovers are not recorded as changes.
        string env = Path.Combine(_checkout, ".env");
        string pending = Path.Combine(_fixture.StateDirectory, "leftovers.pending.json");
        long started = _fixture.Time.GetUtcNow().ToUnixTimeMilliseconds();
        Core.Workspace.LeftoverRecord earlier = Tools.CliLeftovers.Record(new Tools.FolderPolicy(_checkout, FolderKind.Checkout, [_common])) with { StartedAtUnixMs = started };
        Directory.CreateDirectory(_fixture.StateDirectory);
        Tools.CliLeftovers.WritePending(pending, earlier);
        File.WriteAllBytes(env, []);
        _fixture.Files.File(env, size: 0, changed: started + 500);
        string made = Path.Combine(_checkout, ".env.local");
        File.WriteAllBytes(made, []);
        _fixture.Files.File(made, size: 0, changed: started + 3_600_000);

        await ((IProvider)_fixture.Provider).TidyAsync(new SessionDataRef(null, _checkout, _fixture.StateDirectory, AdapterFixture.ThreadKey, WorkingDirectoryShared: true), TestContext.Current.CancellationToken);

        File.Exists(env).ShouldBeFalse();

        // Review G still holds: an empty listed file made long after that turn started is the user's, and is left.
        File.Exists(made).ShouldBeTrue();

        // The record is spent: the thread's next turn does not replay it.
        File.Exists(pending).ShouldBeFalse();
        _fixture.Launcher.Starts.ShouldBeEmpty();
        _fixture.Log.Lines.ShouldContain(line => line.Contains("CLI leftovers tidied: 1 entries removed", StringComparison.Ordinal));
    }

    [Fact]
    public async Task With_no_turn_cut_short_there_is_nothing_to_tidy()
    {
        string env = Path.Combine(_checkout, ".env");
        File.WriteAllBytes(env, []);

        await ((IProvider)_fixture.Provider).TidyAsync(new SessionDataRef(null, _checkout, _fixture.StateDirectory, AdapterFixture.ThreadKey), TestContext.Current.CancellationToken);

        File.Exists(env).ShouldBeTrue();
        _fixture.Log.Lines.ShouldNotContain(line => line.Contains("CLI leftovers tidied", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_listed_entry_made_after_a_cut_short_turns_start_up_is_left()
    {
        // Review G (F6): an empty .env the user made after the app died is not the CLI's.
        string env = Path.Combine(_checkout, ".env");
        long started = _fixture.Time.GetUtcNow().ToUnixTimeMilliseconds();
        Core.Workspace.LeftoverRecord earlier = Tools.CliLeftovers.Record(new Tools.FolderPolicy(_checkout, FolderKind.Checkout, [_common])) with { StartedAtUnixMs = started };
        Directory.CreateDirectory(_fixture.StateDirectory);
        Tools.CliLeftovers.WritePending(Path.Combine(_fixture.StateDirectory, "leftovers.pending.json"), earlier);
        File.WriteAllBytes(env, []);
        _fixture.Files.File(env, size: 0, changed: started + 3_600_000);
        _fixture.EnqueueBridged(Recorded.Lines("tools", cwd: _checkout));

        await _fixture.RunAsync(CheckoutRequest());

        File.Exists(env).ShouldBeTrue();
    }

    [Fact]
    public async Task A_glob_in_a_checkout_that_lists_names_in_its_git_folder_is_not_a_breach()
    {
        // Recorded (V2c-15): Glob **/config, allowed at the hub, listed .git/config. Z-4 made it a breach; X2c-I8 lets a Glob's
        // names in the checkout's own git folder through. Reads of its contents stay refused (Repository verdict).
        FakeChildProcess process = _fixture.EnqueueBridged(Recorded.Lines("project-glob-lists-git-config", cwd: _checkout));

        List<ProviderEvent> events = await _fixture.RunAsync(CheckoutRequest());

        events.OfType<ToolResult>().ShouldHaveSingleItem().Outcome.ShouldBe(ToolOutcome.Succeeded);
        events[^1].ShouldBe(new TurnCompleted());
        process.WasKilled.ShouldBeFalse();
    }

    [Fact]
    public async Task A_glob_in_a_worktree_that_lists_its_own_git_link_file_is_not_a_breach()
    {
        // X2c-I4, from the integrated run: Glob **/* in a worktree lists the worktree's .git file, names only.
        FakeChildProcess process = _fixture.EnqueueBridged(Recorded.Lines("project-worktree-glob-lists-git-link", cwd: _worktree));

        List<ProviderEvent> events = await _fixture.RunAsync(WorktreeRequest());

        events.OfType<ToolResult>().ShouldHaveSingleItem().Outcome.ShouldBe(ToolOutcome.Succeeded);
        events[^1].ShouldBe(new TurnCompleted());
        process.WasKilled.ShouldBeFalse();
    }

    [Fact]
    public async Task A_glob_in_a_scratchpad_that_lists_a_git_folder_is_still_a_breach()
    {
        // X2c-I4 and X2c-I8 are for project folders only; X2c-B8 holds in the Scratchpad.
        FakeChildProcess process = _fixture.EnqueueBridged(Recorded.Lines("project-glob-lists-git-config", cwd: Recorded.WorkingDirectory));

        List<ProviderEvent> events = await _fixture.RunAsync(_fixture.ToolRequest());

        events[^1].ShouldBe(Refused(RunErrorKind.RuntimeIncompatible, "policy_breach"));
        process.WasKilled.ShouldBeTrue();
    }

    [Fact]
    public async Task A_scratchpad_turn_keeps_the_placeholder_check()
    {
        _fixture.Files.File(Path.Combine(Recorded.WorkingDirectory, ".env"), size: 12);
        _fixture.Launcher.Enqueue(Recorded.Turn("completed"));

        List<ProviderEvent> events = await _fixture.RunAsync(_fixture.ToolRequest());

        events.ShouldBe([Refused(RunErrorKind.FolderUnsafe, "folder_placeholder_unsafe")]);
    }
}
