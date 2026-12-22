using System.Text;
using Saffron.Core.Git;
using Saffron.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Git.Tests;

/// <summary>
/// Hooks of the user's configuration where git really runs them, 2.54 and later (ADR 0075, amendment 7): each leaves a marker, so what is
/// tested is that none ran, not only that Saffron refused. A test that needs such a git is skipped on an older one, and never on CI.
/// </summary>
[HostOnly(HostNeed.RealGit)]
public sealed class RunningConfigHookTests : IDisposable
{
    private const string Branch = "saffron/h-000001";
    private const string WorktreeName = "wt";

    /// <summary>Every event git 2.56 knows that a command of Saffron's could reach.</summary>
    private static readonly string[] Events =
    [
        "commit-msg", "fsmonitor-watchman", "post-checkout", "post-commit", "post-index-change", "post-merge", "post-receive", "post-rewrite", "post-update", "pre-auto-gc",
        "pre-commit", "pre-merge-commit", "pre-push", "pre-receive", "prepare-commit-msg", "proc-receive", "push-to-checkout", "reference-transaction", "update",
    ];

    private readonly GitSandbox _sandbox = new();

    public RunningConfigHookTests() => File.WriteAllText(Configuration, "[protocol \"file\"]\n\tallow = always\n[user]\n\tname = Ada Example\n\temail = ada@example.invalid\n");

    public void Dispose() => _sandbox.Dispose();

    private static CancellationToken Token => GitSandbox.Token;

    private string Configuration => Path.Combine(_sandbox.Home, ".gitconfig");

    private static CommitPlace Checkout(string repository) => new(repository, Path.Combine(repository, ".git"), Path.Combine(repository, ".git"), Branch: null);

    private static ReadOnlyMemory<byte>[] Changed => [Encoding.UTF8.GetBytes("a.txt")];

    private void NeedsConfigHooks() => _sandbox.NeedsGit(2, 54, "hooks in the configuration");

    private static string Hook(string name, string command, params string[] events) =>
        $"[hook \"{name}\"]\n\tcommand = {command}\n" + string.Concat(events.Select(each => $"\tevent = {each}\n"));

    private void Configure(string text) => File.AppendAllText(Configuration, text);

    private void ConfigureWhen(string condition, string text)
    {
        File.WriteAllText(Path.Combine(_sandbox.Home, "conditional"), text);
        Configure($"[includeIf \"{condition}\"]\n\tpath = conditional\n");
    }

    private static async Task<RepositoryFacts> FactsAsync(GitTool tool, string folder) => (await tool.ProbeAsync(folder, Token)).ShouldBeOfType<Repository>().Facts;

    private Task<WorktreeRecord> AddAsync(GitTool tool, RepositoryFacts facts) =>
        tool.AddWorktreeAsync(facts, "t1", _sandbox.Combine(WorktreeName), Branch, "refs/heads/main", Token);

    [Fact]
    public async Task No_look_of_saffrons_and_no_commit_or_push_with_hooks_skipped_runs_a_hook_of_any_event()
    {
        NeedsConfigHooks();
        string repository = _sandbox.Repository();
        string bare = _sandbox.Combine("origin.git");
        _sandbox.Git(_sandbox.Root, "init", "-q", "--bare", "-b", "main", bare);
        _sandbox.Git(repository, "remote", "add", "origin", bare);
        GitTool tool = await _sandbox.ToolAsync(change: options => options with { AllowLocalClone = true });
        WorktreeRecord made = await AddAsync(tool, await FactsAsync(tool, repository));
        string first = _sandbox.Git(repository, "rev-parse", "HEAD").Trim();
        Configure(Hook("all", _sandbox.MarkerScript("hook"), Events));

        // The control: git runs it.
        _sandbox.Commit(repository, "second");
        string marker = _sandbox.MarkersLeft().ShouldHaveSingleItem();
        File.Delete(Path.Combine(_sandbox.Markers, marker));
        string second = _sandbox.Git(repository, "rev-parse", "HEAD").Trim();
        foreach (string folder in (string[])[repository, made.Path])
        {
            // Written again as it was too: the index then has something to refresh.
            File.WriteAllText(Path.Combine(folder, "README.md"), "hello\n");
            File.WriteAllText(Path.Combine(folder, "a.txt"), "one\n");
        }

        CommitPlace place = Checkout(repository);
        SnapshotPlace snapshots = _sandbox.Place(repository);
        await tool.ListBasesAsync(await FactsAsync(tool, repository), Token);
        (await tool.ReadHooksAsync(place, Token)).WillRun.ShouldBeTrue();
        (await tool.InspectAsync(made, Token)).UncommittedChanges.ShouldBe(1);
        (await tool.BranchTipAsync(made, Token)).ShouldBe(first);
        (await tool.ReadTipMessageAsync(place, Token)).ShouldBe("second");
        (await tool.ReadNamesChangedAsync(place, first, second, Token)).ShouldBeEmpty();
        (TreeCapture _, string before) = await GitSandbox.SnapshotAsync(tool, snapshots, 1);
        File.WriteAllText(Path.Combine(repository, "a.txt"), "two\n");
        (TreeCapture _, string after) = await GitSandbox.SnapshotAsync(tool, snapshots, 2, before);
        after.ShouldNotBe(before);
        await tool.PruneSnapshotRefsAsync(snapshots, new HashSet<int>(), Token);
        (await tool.CloneCheckedAsync("file://" + repository, _sandbox.Combine("clone"), CloneLimits.Default, Token)).ShouldBe(second);
        PushDestination destination = (await tool.ReadPushDestinationAsync(place, Token)).ShouldBeOfType<PushDestinationFound>().Destination;

        (await tool.CommitAsync(place, Changed, "Change", new CommitOptions(RunHooks: false), Token)).ShouldBeOfType<GitCommitRefused>();
        (await tool.PushAsync(place, destination, new PushOptions(RunHooks: false), Token)).ShouldBeOfType<GitPushRefused>();

        _sandbox.MarkersLeft().ShouldBeEmpty();
    }

    [Theory]
    [InlineData("[hook \"tx\"]\n\tcommand = HOOK\n\tevent = reference-transaction\n\tevent = pre-commit\n\tevent = post-index-change\n\tevent = post-checkout\n")]
    // One that fails, one there is no program for, and one git itself stops at: none is a reason to block the CLI.
    [InlineData("[hook \"tx\"]\n\tcommand = false\n\tevent = reference-transaction\n")]
    [InlineData("[hook \"tx\"]\n\tcommand = ./scripts/hook.sh\n\tevent = reference-transaction\n")]
    [InlineData("[hook \"tx\"]\n\tevent = reference-transaction\n")]
    public async Task The_preflight_canary_is_made_with_no_hook_of_the_users_or_the_systems_run(string configuration)
    {
        NeedsConfigHooks();
        string written = configuration.Replace("HOOK", _sandbox.MarkerScript("hook"), StringComparison.Ordinal);
        Configure(written);
        File.WriteAllText(_sandbox.SystemConfiguration, written);
        string repository = _sandbox.Combine("canary", "repo");
        Directory.CreateDirectory(repository);
        File.WriteAllText(Path.Combine(repository, "a.txt"), "planted\n");
        GitTool tool = await _sandbox.ToolAsync();

        (await CanaryRepository.Maker(tool)(repository, _sandbox.Combine("canary", WorktreeName), "saffron-canary", Token)).ShouldBeTrue();

        File.ReadAllText(_sandbox.Combine("canary", WorktreeName, "a.txt")).ShouldBe("planted\n");
        _sandbox.MarkersLeft().ShouldBeEmpty();
    }

    /// <summary>
    /// Git makes the worktree from the project's own checkout, so a conditional include that matches there is read, and its hook runs, though
    /// the repository's common git folder alone does not show it.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_hook_only_the_projects_own_checkout_shows_refuses_the_worktree_and_does_not_run(bool linked)
    {
        if (!linked)
        {
            _sandbox.NeedsGit(2, 56, "includeIf \"worktree:\"");
        }

        string project = _sandbox.Repository();
        string gitFolder = Path.Combine(project, ".git");
        if (linked)
        {
            // The project is a linked worktree the user made: git's folder for it is not the common one.
            string own = _sandbox.Combine("own");
            _sandbox.Git(project, "worktree", "add", "-q", "-b", "own", own);
            gitFolder = Path.Combine(gitFolder, "worktrees", "own");
            project = own;
        }

        _sandbox.MarkerScript("hook", Path.Combine(project, "scripts", "hook.sh"));
        ConfigureWhen(linked ? "gitdir:" + gitFolder : "worktree:" + project, Hook("tx", "./scripts/hook.sh", "reference-transaction"));
        GitTool tool = await _sandbox.ToolAsync();
        RepositoryFacts facts = await FactsAsync(tool, project);

        (await Should.ThrowAsync<GitOperationException>(() => AddAsync(tool, facts))).Code.ShouldBe(WorktreeCodes.HooksReachTree);

        (Directory.Exists(_sandbox.Combine(WorktreeName)), _sandbox.MarkersLeft().Count).ShouldBe((false, 0));
    }

    /// <summary>
    /// The project's <c>.git</c> is a link: git matches a <c>gitdir:</c> condition against the path it found the folder by as well as the
    /// real one, and only a look that finds it as the call does sees both.
    /// </summary>
    [Fact]
    public async Task A_hook_shown_only_by_the_path_of_a_linked_git_folder_refuses_the_worktree_and_does_not_run()
    {
        string project = _sandbox.Repository();
        string real = _sandbox.Combine("kept", "repo.git");
        Directory.CreateDirectory(Path.GetDirectoryName(real)!);
        Directory.Move(Path.Combine(project, ".git"), real);
        File.CreateSymbolicLink(Path.Combine(project, ".git"), real);
        _sandbox.MarkerScript("hook", Path.Combine(project, "scripts", "hook.sh"));
        ConfigureWhen("gitdir:" + Path.Combine(project, ".git"), Hook("tx", "./scripts/hook.sh", "reference-transaction"));
        GitTool tool = await _sandbox.ToolAsync();
        RepositoryFacts facts = await FactsAsync(tool, project);

        GitOperationException? refused = await Record.ExceptionAsync(() => AddAsync(tool, facts)) as GitOperationException;

        _sandbox.MarkersLeft().ShouldBeEmpty();
        refused.ShouldNotBeNull().Code.ShouldBe(WorktreeCodes.HooksReachTree);
        Directory.Exists(_sandbox.Combine(WorktreeName)).ShouldBeFalse();
    }

    /// <summary>
    /// What such a hook runs is where no agent can write, or is no path at all, but the file that sets it is in the project: an agent could
    /// have written it, and can write it again.
    /// </summary>
    [Theory]
    [InlineData("[hook \"tx\"]\n\tcommand = HOOK\n\tevent = reference-transaction\n", "")]
    [InlineData("[hook \"tx\"]\n\tevent = reference-transaction\n", "[hook \"tx\"]\n\tcommand = HOOK\n")]
    public async Task A_hook_set_by_a_file_in_the_project_refuses_the_worktree_and_its_removal_and_does_not_run(string inProject, string own)
    {
        string project = _sandbox.Repository();
        GitTool tool = await _sandbox.ToolAsync();
        RepositoryFacts facts = await FactsAsync(tool, project);
        WorktreeRecord made = await AddAsync(tool, facts);
        string hook = _sandbox.MarkerScript("hook");
        string file = Path.Combine(project, "tools", "gitconfig");
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, inProject.Replace("HOOK", hook, StringComparison.Ordinal));
        Configure(own.Replace("HOOK", hook, StringComparison.Ordinal) + $"[include]\n\tpath = {file}\n");

        await RefusedEverywhereAsync(tool, facts, made);
    }

    /// <summary>The repository's own hooks are switched off when Saffron makes or removes a worktree; one its configuration sets git can't be told to leave out.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_hook_the_repositorys_own_configuration_sets_refuses_the_worktree_and_its_removal_and_does_not_run(bool worktreeScope)
    {
        string project = _sandbox.Repository();
        GitTool tool = await _sandbox.ToolAsync();
        RepositoryFacts facts = await FactsAsync(tool, project);
        WorktreeRecord made = await AddAsync(tool, facts);
        string hook = _sandbox.MarkerScript("hook");
        _sandbox.Git(project, "config", "extensions.worktreeConfig", "true");
        foreach ((string name, string value) in (ReadOnlySpan<(string, string)>)[("command", hook), ("event", "reference-transaction")])
        {
            _sandbox.Git(project, "config", worktreeScope ? "--worktree" : "--local", "hook.tx." + name, value);
        }

        await RefusedEverywhereAsync(tool, facts, made);

        // The work is still the user's to reach: in the worktree, as it was, and in their own checkout, where the hook they set runs on their commit.
        File.WriteAllText(Path.Combine(project, "a.txt"), "one\n");
        (await tool.CommitAsync(Checkout(project), Changed, "Change", new CommitOptions(RunHooks: true, HooksFacts.Outside), Token)).ShouldBeOfType<GitCommitMade>();
    }

    /// <summary>No worktree is made, and one that is there stays whole, whichever way it is to be removed.</summary>
    private async Task RefusedEverywhereAsync(GitTool tool, RepositoryFacts facts, WorktreeRecord made)
    {
        File.WriteAllText(Path.Combine(made.Path, "work.txt"), "work\n");
        GitOutcome kept = new(WorktreeRemoved: false, BranchDeleted: false, WorktreeCodes.HooksReachTree);

        GitOperationException? refused = await Record.ExceptionAsync(
            () => tool.AddWorktreeAsync(facts, "t2", _sandbox.Combine("second"), "saffron/h-000002", "refs/heads/main", Token)) as GitOperationException;
        GitOutcome clean = await tool.RemoveCleanAsync(made, Token);
        GitOutcome removed = await tool.RemoveAsync(made, deleteBranch: true, Token);

        _sandbox.MarkersLeft().ShouldBeEmpty();
        refused.ShouldNotBeNull().Code.ShouldBe(WorktreeCodes.HooksReachTree);
        (clean, removed).ShouldBe((kept, kept));
        Directory.Exists(_sandbox.Combine("second")).ShouldBeFalse();
        File.ReadAllText(Path.Combine(made.Path, "work.txt")).ShouldBe("work\n");
        _sandbox.Git(facts.TopLevel, "rev-parse", Branch).Trim().ShouldBe(made.BaseCommit);
        (await tool.InspectAsync(made, Token)).RemovalRefused.ShouldBeTrue();
    }

    [Theory]
    // Several for one event, the one in the project not first; and one switched off, which a later file could switch on.
    [InlineData("")]
    [InlineData("\tenabled = false\n")]
    [InlineData("[hook \"reference-transaction\"]\n\tenabled = false\n")]
    public async Task Of_several_hooks_for_one_event_one_in_the_project_refuses_and_none_runs(string more)
    {
        string repository = _sandbox.Repository();
        GitTool tool = await _sandbox.ToolAsync();
        RepositoryFacts facts = await FactsAsync(tool, repository);
        Configure(Hook("own", _sandbox.MarkerScript("own"), "reference-transaction")
            + Hook("tree", _sandbox.MarkerScript("tree", Path.Combine(repository, "scripts", "hook.sh")), "reference-transaction") + more);
        File.WriteAllText(Path.Combine(repository, "a.txt"), "one\n");

        (await Should.ThrowAsync<GitOperationException>(() => AddAsync(tool, facts))).Code.ShouldBe(WorktreeCodes.HooksReachTree);
        (await tool.CommitAsync(Checkout(repository), Changed, "Change", new CommitOptions(RunHooks: true, HooksFacts.Outside), Token)).ShouldBeOfType<GitCommitRefused>();

        _sandbox.MarkersLeft().ShouldBeEmpty();
    }

    [Fact]
    public async Task Hooks_outside_the_project_run_as_the_user_set_them_when_a_worktree_is_made_and_on_their_commit()
    {
        NeedsConfigHooks();
        string repository = _sandbox.Repository();
        Configure(Hook("one", _sandbox.MarkerScript("one"), "reference-transaction") + Hook("two", _sandbox.MarkerScript("two"), "reference-transaction")
            + Hook("off", _sandbox.MarkerScript("off"), "reference-transaction") + "\tenabled = false\n" + Hook("commit", _sandbox.MarkerScript("commit"), "pre-commit"));
        File.WriteAllText(Path.Combine(repository, "a.txt"), "one\n");
        GitTool tool = await _sandbox.ToolAsync();

        await AddAsync(tool, await FactsAsync(tool, repository));
        _sandbox.MarkersLeft().ShouldBe(["one", "two"]);

        (await tool.CommitAsync(Checkout(repository), Changed, "Change", new CommitOptions(RunHooks: true, HooksFacts.Outside), Token)).ShouldBeOfType<GitCommitMade>();
        _sandbox.MarkersLeft().ShouldBe(["commit", "one", "two"]);
    }

    /// <summary>Git 2.55 and later takes a push's name for a group of remotes before a remote: it then goes elsewhere than the panel showed.</summary>
    [Theory]
    [InlineData("other")]
    [InlineData("origin other")]
    public async Task A_group_of_remotes_with_the_remotes_name_is_no_destination_and_nothing_is_sent(string group)
    {
        string repository = _sandbox.Repository();
        foreach (string name in (string[])["origin", "other"])
        {
            _sandbox.Git(_sandbox.Root, "init", "-q", "--bare", "-b", "main", _sandbox.Combine(name + ".git"));
            _sandbox.Git(repository, "remote", "add", name, _sandbox.Combine(name + ".git"));
        }

        GitTool tool = await _sandbox.ToolAsync();
        PushDestination shown = (await tool.ReadPushDestinationAsync(Checkout(repository), Token)).ShouldBeOfType<PushDestinationFound>().Destination;
        shown.Remote.ShouldBe("origin");
        Configure($"[remotes]\n\torigin = {group}\n");

        (await tool.ReadPushDestinationAsync(Checkout(repository), Token)).ShouldBeOfType<PushDestinationUnavailable>().Code.ShouldBe(PushUnavailableCodes.RepositoryUnsupported);
        (await tool.PushAsync(Checkout(repository), shown, new PushOptions(RunHooks: false), Token)).ShouldBeOfType<GitPushRefused>().Code.ShouldBe(PushCodes.RepositoryUnsupported);

        _sandbox.Git(_sandbox.Combine("other.git"), "for-each-ref").ShouldBeEmpty();
        _sandbox.Git(_sandbox.Combine("origin.git"), "for-each-ref").ShouldBeEmpty();
    }

    [Fact]
    public async Task A_group_of_another_name_changes_nothing()
    {
        string repository = _sandbox.Repository();
        _sandbox.Git(_sandbox.Root, "init", "-q", "--bare", "-b", "main", _sandbox.Combine("origin.git"));
        _sandbox.Git(repository, "remote", "add", "origin", _sandbox.Combine("origin.git"));
        Configure("[remotes]\n\tdefault = origin\n");
        GitTool tool = await _sandbox.ToolAsync();
        PushDestination shown = (await tool.ReadPushDestinationAsync(Checkout(repository), Token)).ShouldBeOfType<PushDestinationFound>().Destination;

        (await tool.PushAsync(Checkout(repository), shown, new PushOptions(RunHooks: false), Token)).ShouldBeOfType<GitPushed>();
    }
}
