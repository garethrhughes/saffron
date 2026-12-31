using System.Text;
using Saffron.Core.Git;
using Saffron.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Git.Tests;

/// <summary>
/// Feature 0020, AC-6: Saffron's commit against a real repository in a temporary folder. Exactly the listed files, the user's
/// own identity, hooks and signing from their configuration, and a refusal that changes nothing: the branch, the index and
/// the work tree are as they were, and git's reason comes back in one line.
/// </summary>
[HostOnly(HostNeed.RealGit)]
public sealed class CommitTests : IDisposable
{
    private const string UserName = "Ada Example";
    private const string UserEmail = "ada@example.invalid";
    private const string Message = "Change a and add b\n\nThe body says why.";

    private readonly GitSandbox _sandbox = new();

    public void Dispose() => _sandbox.Dispose();

    private static CancellationToken Token => GitSandbox.Token;

    /// <summary>The user's own configuration in the sandbox's home, with <paramref name="more"/> after the identity.</summary>
    private void UserConfig(string more = "", bool identity = true) =>
        File.WriteAllText(Path.Combine(_sandbox.Home, ".gitconfig"), (identity ? $"[user]\n\tname = {UserName}\n\temail = {UserEmail}\n" : string.Empty) + more);

    /// <summary>A repository with <c>README.md</c>, <c>a.txt</c> and <c>c.txt</c> committed on <c>main</c>.</summary>
    private string Repository()
    {
        string repository = _sandbox.Repository();
        File.WriteAllText(Path.Combine(repository, "a.txt"), "one\n");
        File.WriteAllText(Path.Combine(repository, "c.txt"), "see\n");
        _sandbox.Commit(repository, "second");
        return repository;
    }

    /// <summary>The user said yes to their hooks, and none is inside the work tree.</summary>
    private static readonly CommitOptions Hooked = new(RunHooks: true, HooksFacts.Outside);

    private static CommitPlace Checkout(string repository) => new(repository, Path.Combine(repository, ".git"), Path.Combine(repository, ".git"), Branch: null);

    private static IReadOnlyList<ReadOnlyMemory<byte>> Paths(params string[] paths) => [.. paths.Select(path => (ReadOnlyMemory<byte>)Encoding.UTF8.GetBytes(path))];

    private string Head(string repository) => _sandbox.Git(repository, "rev-parse", "HEAD").Trim();

    private string Staged(string repository) => _sandbox.Git(repository, "diff", "--cached", "--name-only");

    /// <summary>The usual change: <c>a.txt</c> edited, <c>b.txt</c> new, <c>c.txt</c> edited too but not listed.</summary>
    private static void Change(string repository)
    {
        File.WriteAllText(Path.Combine(repository, "a.txt"), "one\ntwo\n");
        File.WriteAllText(Path.Combine(repository, "b.txt"), "bee\n");
        File.WriteAllText(Path.Combine(repository, "c.txt"), "see more\n");
    }

    [Fact]
    public async Task A_file_that_is_there_after_all_is_never_staged_as_one_that_goes()
    {
        // Feature 0057: what is in it was never shown.
        string repository = _sandbox.Repository();
        File.WriteAllText(Path.Combine(repository, ".env"), "KEY=\n");
        _sandbox.Commit(repository, "env");
        File.WriteAllText(Path.Combine(repository, ".env"), "KEY=secret\n");
        GitTool tool = await _sandbox.ToolAsync();

        GitCommitOutcome outcome = await tool.CommitAsync(Checkout(repository), Paths(".env"), Message, new CommitOptions(RunHooks: false) { Deleted = Paths(".env") }, Token);

        outcome.ShouldBeOfType<GitCommitRefused>().Code.ShouldBe(CommitCodes.TreeChanged);
        _sandbox.Git(repository, "diff", "--cached", "--name-only").ShouldBeEmpty();
        _sandbox.Git(repository, "show", "HEAD:.env").ShouldBe("KEY=\n");
    }

    [Fact]
    public async Task Exactly_the_listed_files_are_committed_with_the_users_identity_and_the_message_as_written()
    {
        UserConfig();
        string repository = Repository();
        Change(repository);
        GitTool tool = await _sandbox.ToolAsync();

        GitCommitOutcome outcome = await tool.CommitAsync(Checkout(repository), Paths("a.txt", "b.txt"), Message, Hooked, Token);

        GitCommitMade made = outcome.ShouldBeOfType<GitCommitMade>();
        made.Commit.ShouldBe(Head(repository));
        made.Branch.ShouldBe("main");
        _sandbox.Git(repository, "show", "--name-only", "--format=", "HEAD").Split('\n', StringSplitOptions.RemoveEmptyEntries).ShouldBe(["a.txt", "b.txt"]);
        _sandbox.Git(repository, "show", "-s", "--format=%an <%ae>|%cn <%ce>", "HEAD").Trim().ShouldBe($"{UserName} <{UserEmail}>|{UserName} <{UserEmail}>");
        _sandbox.Git(repository, "show", "-s", "--format=%B", "HEAD").ShouldBe(Message + "\n");
        File.ReadAllText(Path.Combine(repository, "c.txt")).ShouldBe("see more\n");
        _sandbox.Git(repository, "status", "--porcelain").ShouldBe(" M c.txt\n");
    }

    [Fact]
    public async Task A_listed_file_that_was_deleted_is_committed_as_deleted_and_one_git_never_had_is_passed_over()
    {
        UserConfig();
        string repository = Repository();
        File.Delete(Path.Combine(repository, "a.txt"));
        File.WriteAllText(Path.Combine(repository, "b.txt"), "bee\n");
        GitTool tool = await _sandbox.ToolAsync();

        // never.txt: in a My checkout baseline as an untracked file, then deleted by the agent.
        GitCommitOutcome outcome = await tool.CommitAsync(Checkout(repository), Paths("a.txt", "b.txt", "never.txt"), Message, Hooked, Token);

        outcome.ShouldBeOfType<GitCommitMade>();
        _sandbox.Git(repository, "show", "--name-status", "--format=", "HEAD").Split('\n', StringSplitOptions.RemoveEmptyEntries).ShouldBe(["D\ta.txt", "A\tb.txt"]);
    }

    [Fact]
    public async Task A_message_line_starting_with_a_hash_is_kept()
    {
        UserConfig();
        string repository = Repository();
        Change(repository);
        GitTool tool = await _sandbox.ToolAsync();

        await tool.CommitAsync(Checkout(repository), Paths("a.txt"), "Fix #12\n\n# not a comment", Hooked, Token);

        _sandbox.Git(repository, "show", "-s", "--format=%B", "HEAD").ShouldBe("Fix #12\n\n# not a comment\n");
    }

    [Fact]
    public async Task With_no_identity_nothing_is_committed_and_git_says_why()
    {
        UserConfig(identity: false);
        string repository = Repository();
        Change(repository);
        string before = Head(repository);
        GitTool tool = await _sandbox.ToolAsync();

        GitCommitOutcome outcome = await tool.CommitAsync(Checkout(repository), Paths("a.txt", "b.txt"), Message, Hooked, Token);

        GitCommitRefused refused = outcome.ShouldBeOfType<GitCommitRefused>();
        refused.Code.ShouldBe(CommitCodes.NoIdentity);
        refused.Reason.ShouldNotBeNullOrWhiteSpace();
        refused.Reason!.ShouldNotContain("\n");
        Head(repository).ShouldBe(before);
        Staged(repository).ShouldBeEmpty();
    }

    [Fact]
    public async Task A_hook_that_refuses_commits_nothing_and_its_last_line_is_the_reason()
    {
        UserConfig();
        string repository = Repository();
        Change(repository);
        GitSandbox.WriteExecutable(Path.Combine(repository, ".git", "hooks", "pre-commit"), "#!/bin/sh\necho 'checking'\necho 'lint failed: a.txt' >&2\nexit 1\n");
        string before = Head(repository);
        GitTool tool = await _sandbox.ToolAsync();

        GitCommitOutcome outcome = await tool.CommitAsync(Checkout(repository), Paths("a.txt", "b.txt"), Message, Hooked, Token);

        GitCommitRefused refused = outcome.ShouldBeOfType<GitCommitRefused>();
        refused.Code.ShouldBe(CommitCodes.CommitFailed);
        refused.Reason.ShouldBe("lint failed: a.txt");
        Head(repository).ShouldBe(before);
        Staged(repository).ShouldBeEmpty();
        File.ReadAllText(Path.Combine(repository, "b.txt")).ShouldBe("bee\n");
    }

    [Fact]
    public async Task The_users_hooks_run()
    {
        UserConfig();
        string repository = Repository();
        Change(repository);
        _sandbox.MarkerScript("pre-commit", Path.Combine(repository, ".git", "hooks", "pre-commit"));
        _sandbox.MarkerScript("commit-msg", Path.Combine(repository, ".git", "hooks", "commit-msg"));
        GitTool tool = await _sandbox.ToolAsync();

        GitCommitOutcome outcome = await tool.CommitAsync(Checkout(repository), Paths("a.txt"), Message, Hooked, Token);

        outcome.ShouldBeOfType<GitCommitMade>();
        _sandbox.MarkersLeft().ShouldBe(["commit-msg", "pre-commit"]);
    }

    [Fact]
    public async Task Signing_follows_the_users_configuration_and_a_failure_to_sign_commits_nothing()
    {
        string signer = _sandbox.Combine("bin", "fake-gpg");
        Directory.CreateDirectory(Path.GetDirectoryName(signer)!);
        GitSandbox.WriteExecutable(signer, $"#!/bin/sh\ntouch '{Path.Combine(_sandbox.Markers, "signer")}'\nexit 1\n");
        string repository = Repository();
        UserConfig($"[commit]\n\tgpgSign = true\n[gpg]\n\tprogram = {signer}\n");
        Change(repository);
        string before = Head(repository);
        GitTool tool = await _sandbox.ToolAsync();

        GitCommitOutcome outcome = await tool.CommitAsync(Checkout(repository), Paths("a.txt"), Message, Hooked, Token);

        outcome.ShouldBeOfType<GitCommitRefused>().Code.ShouldBe(CommitCodes.SigningFailed);
        _sandbox.MarkersLeft().ShouldBe(["signer"]);
        Head(repository).ShouldBe(before);
        Staged(repository).ShouldBeEmpty();
    }

    [Fact]
    public async Task A_locked_index_commits_nothing_and_the_lock_is_left_to_its_owner()
    {
        UserConfig();
        string repository = Repository();
        Change(repository);
        string lockFile = Path.Combine(repository, ".git", "index.lock");
        File.WriteAllText(lockFile, string.Empty);
        string before = Head(repository);
        GitTool tool = await _sandbox.ToolAsync();

        GitCommitOutcome outcome = await tool.CommitAsync(Checkout(repository), Paths("a.txt"), Message, Hooked, Token);

        GitCommitRefused refused = outcome.ShouldBeOfType<GitCommitRefused>();
        refused.Code.ShouldBe(CommitCodes.IndexLocked);
        refused.Reason.ShouldNotBeNull().ShouldContain("index.lock");
        File.Exists(lockFile).ShouldBeTrue();
        Head(repository).ShouldBe(before);
    }

    [Fact]
    public async Task Something_the_user_already_staged_refuses_the_commit_and_stays_staged()
    {
        UserConfig();
        string repository = Repository();
        Change(repository);
        _sandbox.Git(repository, "add", "c.txt");
        string before = Head(repository);
        GitTool tool = await _sandbox.ToolAsync();

        GitCommitOutcome outcome = await tool.CommitAsync(Checkout(repository), Paths("a.txt"), Message, Hooked, Token);

        outcome.ShouldBeOfType<GitCommitRefused>().Code.ShouldBe(CommitCodes.AlreadyStaged);
        Head(repository).ShouldBe(before);
        Staged(repository).ShouldBe("c.txt\n");
    }

    [Fact]
    public async Task Listed_files_with_no_change_are_nothing_to_commit()
    {
        UserConfig();
        string repository = Repository();
        GitTool tool = await _sandbox.ToolAsync();

        GitCommitOutcome outcome = await tool.CommitAsync(Checkout(repository), Paths("a.txt"), Message, Hooked, Token);

        outcome.ShouldBeOfType<GitCommitRefused>().Code.ShouldBe(CommitCodes.NothingToCommit);
    }

    [Fact]
    public async Task A_detached_head_is_not_a_branch_to_commit_on()
    {
        UserConfig();
        string repository = Repository();
        _sandbox.Git(repository, "checkout", "-q", "--detach");
        Change(repository);
        GitTool tool = await _sandbox.ToolAsync();

        GitCommitOutcome outcome = await tool.CommitAsync(Checkout(repository), Paths("a.txt"), Message, Hooked, Token);

        outcome.ShouldBeOfType<GitCommitRefused>().Code.ShouldBe(CommitCodes.NotOnBranch);
    }

    [Fact]
    public async Task A_worktree_commits_on_its_own_branch_and_refuses_when_another_is_checked_out()
    {
        UserConfig();
        string repository = Repository();
        string worktree = _sandbox.Combine("wt");
        _sandbox.Git(repository, "worktree", "add", "-q", "-b", "saffron/t1", worktree);
        File.WriteAllText(Path.Combine(worktree, "a.txt"), "changed in the worktree\n");
        CommitPlace place = new(worktree, Path.Combine(repository, ".git", "worktrees", "wt"), Path.Combine(repository, ".git"), "saffron/t1");
        GitTool tool = await _sandbox.ToolAsync();

        GitCommitMade made = (await tool.CommitAsync(place, Paths("a.txt"), Message, Hooked, Token)).ShouldBeOfType<GitCommitMade>();

        made.Branch.ShouldBe("saffron/t1");
        _sandbox.Git(repository, "rev-parse", "saffron/t1").Trim().ShouldBe(made.Commit);
        _sandbox.Git(repository, "rev-parse", "main").Trim().ShouldNotBe(made.Commit);

        _sandbox.Git(worktree, "checkout", "-q", "-b", "elsewhere");
        File.WriteAllText(Path.Combine(worktree, "a.txt"), "changed again\n");
        GitCommitOutcome again = await tool.CommitAsync(place, Paths("a.txt"), Message, Hooked, Token);
        again.ShouldBeOfType<GitCommitRefused>().Code.ShouldBe(CommitCodes.NotOnBranch);
    }

    [Fact]
    public async Task A_worktree_whose_link_was_rewritten_is_refused_before_git_runs_there()
    {
        UserConfig();
        string repository = Repository();
        string worktree = _sandbox.Combine("wt");
        _sandbox.Git(repository, "worktree", "add", "-q", "-b", "saffron/t1", worktree);
        File.WriteAllText(Path.Combine(worktree, ".git"), "gitdir: " + Path.Combine(repository, ".git") + "\n");
        CommitPlace place = new(worktree, Path.Combine(repository, ".git", "worktrees", "wt"), Path.Combine(repository, ".git"), "saffron/t1");
        GitTool tool = await _sandbox.ToolAsync();

        GitCommitOutcome outcome = await tool.CommitAsync(place, Paths("a.txt"), Message, Hooked, Token);

        outcome.ShouldBeOfType<GitCommitRefused>().Code.ShouldBe(CommitCodes.RepositoryUnsupported);
    }

    [Fact]
    public async Task A_hooks_folder_inside_the_work_tree_runs_only_as_it_was_when_the_thread_started()
    {
        UserConfig();
        string repository = Repository();
        _sandbox.MarkerScript("tracked-hook", Path.Combine(repository, ".githooks", "pre-commit"));
        _sandbox.Commit(repository, "hooks");
        _sandbox.Git(repository, "config", "core.hooksPath", ".githooks");
        GitTool tool = await _sandbox.ToolAsync();
        HooksFacts started = await tool.ReadHooksAsync(Checkout(repository), Token);
        CommitOptions options = new(RunHooks: true, started.Fingerprint);
        Change(repository);

        (await tool.CommitAsync(Checkout(repository), Paths("a.txt"), Message, options, Token)).ShouldBeOfType<GitCommitMade>();
        _sandbox.MarkersLeft().ShouldBe(["tracked-hook"]);

        // An agent's new hook, hidden from git status by an ignore file it wrote too.
        _sandbox.MarkerScript("planted-hook", Path.Combine(repository, ".githooks", "commit-msg"));
        File.WriteAllText(Path.Combine(repository, ".githooks", ".gitignore"), "commit-msg\n");
        string before = Head(repository);
        GitCommitOutcome outcome = await tool.CommitAsync(Checkout(repository), Paths("b.txt"), Message, options, Token);

        outcome.ShouldBeOfType<GitCommitRefused>().Code.ShouldBe(CommitCodes.HooksChanged);
        _sandbox.MarkersLeft().ShouldBe(["tracked-hook"]);
        Head(repository).ShouldBe(before);
    }

    // ADR 0075, amendment 8 (issue #72): "Commit without hooks".

    [Fact]
    public async Task Changed_hooks_are_left_out_of_the_one_commit_asked_for_and_the_next_is_refused_again()
    {
        (string repository, GitTool tool, CommitOptions options) = await ChangedHooksAsync();

        GitCommitOutcome refused = await tool.CommitAsync(Checkout(repository), Paths("a.txt"), Message, options, Token);
        GitCommitOutcome made = await tool.CommitAsync(Checkout(repository), Paths("a.txt"), Message, options with { WithoutChangedHooks = true }, Token);
        GitCommitOutcome next = await tool.CommitAsync(Checkout(repository), Paths("b.txt"), Message, options, Token);

        refused.ShouldBe(new GitCommitRefused(CommitCodes.HooksChanged, Reason: null) { CanLeaveHooksOut = true });
        made.ShouldBeOfType<GitCommitMade>().HooksRan.ShouldBeFalse();
        next.ShouldBeOfType<GitCommitRefused>().Code.ShouldBe(CommitCodes.HooksChanged);
        _sandbox.MarkersLeft().ShouldBeEmpty();
    }

    [Fact]
    public async Task Hooks_as_they_were_are_never_left_out()
    {
        (string repository, GitTool tool, _) = await ChangedHooksAsync();
        HooksFacts now = await tool.ReadHooksAsync(Checkout(repository), Token);
        string before = Head(repository);

        GitCommitOutcome outcome = await tool.CommitAsync(
            Checkout(repository), Paths("a.txt"), Message, new CommitOptions(RunHooks: true, now.Fingerprint) { WithoutChangedHooks = true }, Token);

        outcome.ShouldBe(new GitCommitRefused(CommitCodes.HooksNotChanged, Reason: null));
        (Head(repository) == before, _sandbox.MarkersLeft().Count).ShouldBe((true, 0));
    }

    /// <summary>H-S7: in the user's settings and in the repository's.</summary>
    [Theory]
    [InlineData("--global")]
    [InlineData("--local")]
    public async Task A_hook_in_the_configuration_cannot_be_left_out_so_it_is_not_offered_and_refuses(string where)
    {
        (string repository, GitTool tool, CommitOptions options) = await ChangedHooksAsync();
        _sandbox.MarkerScript("configured", _sandbox.Combine("configured-hook"));
        _sandbox.Git(repository, "config", where, "hook.mark.command", _sandbox.Combine("configured-hook"));
        _sandbox.Git(repository, "config", where, "hook.mark.event", "pre-commit");

        GitCommitOutcome refused = await tool.CommitAsync(Checkout(repository), Paths("a.txt"), Message, options, Token);
        GitCommitOutcome asked = await tool.CommitAsync(Checkout(repository), Paths("a.txt"), Message, options with { WithoutChangedHooks = true }, Token);

        refused.ShouldBe(new GitCommitRefused(CommitCodes.HooksChanged, Reason: null));
        asked.ShouldBeOfType<GitCommitRefused>().Code.ShouldBe(CommitCodes.RepositoryUnsupported);
        _sandbox.MarkersLeft().ShouldBeEmpty();
    }

    [Fact]
    public async Task Without_changed_hooks_a_program_an_agent_could_change_still_refuses_the_commit()
    {
        (string repository, GitTool tool, CommitOptions options) = await ChangedHooksAsync();
        _sandbox.Git(repository, "config", "--file", _sandbox.Combine("home", ".gitconfig"), "filter.x.clean", Path.Combine(repository, "clean.sh"));

        GitCommitOutcome outcome = await tool.CommitAsync(Checkout(repository), Paths("a.txt"), Message, options with { WithoutChangedHooks = true }, Token);

        GitCommitRefused refused = outcome.ShouldBeOfType<GitCommitRefused>();
        (refused.Code, refused.Setting, refused.CanLeaveHooksOut).ShouldBe((CommitCodes.ProgramInTree, "filter.x.clean", false));
    }

    /// <summary>A repository with its own hooks folder, a hook planted there since the options' fingerprint, and two files changed.</summary>
    private async Task<(string Repository, GitTool Tool, CommitOptions Options)> ChangedHooksAsync()
    {
        UserConfig();
        string repository = Repository();
        _sandbox.MarkerScript("tracked-hook", Path.Combine(repository, ".githooks", "pre-commit"));
        _sandbox.Commit(repository, "hooks");
        _sandbox.Git(repository, "config", "core.hooksPath", ".githooks");
        GitTool tool = await _sandbox.ToolAsync();
        HooksFacts started = await tool.ReadHooksAsync(Checkout(repository), Token);
        foreach (string name in new[] { "commit-msg", "post-index-change", "reference-transaction", "post-commit" })
        {
            _sandbox.MarkerScript("planted-" + name, Path.Combine(repository, ".githooks", name));
        }

        Change(repository);
        return (repository, tool, new CommitOptions(RunHooks: true, started.Fingerprint));
    }

    [Fact]
    public async Task Huskys_ignored_hook_folder_as_it_was_when_the_thread_started_runs()
    {
        // Review of stream A: husky's .husky/_ is ignored by its own .gitignore, so comparing with the branch refused every commit.
        UserConfig();
        string repository = Repository();
        _sandbox.MarkerScript("husky-hook", Path.Combine(repository, ".husky", "_", "pre-commit"));
        File.WriteAllText(Path.Combine(repository, ".husky", "_", ".gitignore"), "*\n");
        _sandbox.Git(repository, "config", "core.hooksPath", ".husky/_");
        GitTool tool = await _sandbox.ToolAsync();
        HooksFacts started = await tool.ReadHooksAsync(Checkout(repository), Token);
        Change(repository);

        GitCommitOutcome outcome = await tool.CommitAsync(Checkout(repository), Paths("a.txt"), Message, new CommitOptions(RunHooks: true, started.Fingerprint), Token);

        outcome.ShouldBeOfType<GitCommitMade>().HooksRan.ShouldBeTrue();
        started.WillRun.ShouldBeTrue();
        _sandbox.MarkersLeft().ShouldBe(["husky-hook"]);
    }

    [Fact]
    public async Task A_hooks_folder_inside_the_work_tree_with_no_baseline_runs_nothing()
    {
        UserConfig();
        string repository = Repository();
        _sandbox.MarkerScript("tracked-hook", Path.Combine(repository, ".githooks", "pre-commit"));
        _sandbox.Git(repository, "config", "core.hooksPath", ".githooks");
        Change(repository);
        GitTool tool = await _sandbox.ToolAsync();

        GitCommitOutcome outcome = await tool.CommitAsync(Checkout(repository), Paths("a.txt"), Message, new CommitOptions(RunHooks: true, HooksBaseline: null), Token);

        outcome.ShouldBeOfType<GitCommitRefused>().Code.ShouldBe(CommitCodes.HooksChanged);
        _sandbox.MarkersLeft().ShouldBeEmpty();
    }

    [Theory]
    [InlineData(".")]
    [InlineData("./")]
    [InlineData("whole")]
    public async Task A_hooks_path_that_is_the_work_trees_root_is_refused(string hooksPath)
    {
        UserConfig();
        string repository = Repository();
        _sandbox.Git(repository, "config", "core.hooksPath", hooksPath == "whole" ? repository : hooksPath);
        Change(repository);
        GitTool tool = await _sandbox.ToolAsync();

        HooksFacts facts = await tool.ReadHooksAsync(Checkout(repository), Token);
        GitCommitOutcome outcome = await tool.CommitAsync(Checkout(repository), Paths("a.txt"), Message, new CommitOptions(RunHooks: false), Token);

        facts.WholeTree.ShouldBeTrue();
        outcome.ShouldBeOfType<GitCommitRefused>().Code.ShouldBe(CommitCodes.RepositoryUnsupported);
    }

    /// <summary>
    /// Git finds the folder where Saffron, reading the path as text, does not: its fingerprint would be the same "missing" before and after an agent
    /// wrote a hook there.
    /// </summary>
    [Theory]
    [InlineData("user")]
    [InlineData("optional")]
    [InlineData("prefix")]
    [InlineData("link")]
    public async Task A_hooks_path_git_reads_in_a_way_of_its_own_is_refused_and_a_hook_planted_there_does_not_run(string how)
    {
        UserConfig();
        string repository = Repository();
        string hooks = Path.Combine(repository, ".githooks");
        Directory.CreateDirectory(Path.Combine(repository, "deep", "down"));
        File.CreateSymbolicLink(_sandbox.Combine("link"), Path.Combine(repository, "deep"));
        _sandbox.Git(repository, "config", "core.hooksPath", how switch
        {
            "user" => GitSandbox.ByUserName(hooks),
            "optional" => ":(optional)" + hooks,
            "prefix" => "%(prefix)/../../../../../../../.." + hooks,
            _ => _sandbox.Combine("link") + "/../.githooks",
        });
        GitTool tool = await _sandbox.ToolAsync();
        HooksFacts started = await tool.ReadHooksAsync(Checkout(repository), Token);
        _sandbox.MarkerScript("planted-hook", Path.Combine(hooks, "pre-commit"));
        Change(repository);

        GitCommitOutcome outcome = await tool.CommitAsync(Checkout(repository), Paths("a.txt"), Message, new CommitOptions(RunHooks: true, started.Fingerprint), Token);

        _sandbox.MarkersLeft().ShouldBeEmpty();
        outcome.ShouldBeOfType<GitCommitRefused>().Code.ShouldBe(CommitCodes.RepositoryUnsupported);
        (started.WillRun, started.Fingerprint).ShouldBe((true, null));
    }

    [Fact]
    public async Task A_hooks_path_through_a_link_into_the_work_tree_is_inside_it()
    {
        UserConfig();
        string repository = Repository();
        string link = _sandbox.Combine("link-to-repository");
        Directory.CreateSymbolicLink(link, repository);
        Directory.CreateDirectory(Path.Combine(repository, ".githooks"));
        _sandbox.Git(repository, "config", "core.hooksPath", Path.Combine(link, ".githooks"));
        GitTool tool = await _sandbox.ToolAsync();
        HooksFacts started = await tool.ReadHooksAsync(Checkout(repository), Token);
        _sandbox.MarkerScript("planted-hook", Path.Combine(repository, ".githooks", "pre-commit"));
        Change(repository);

        GitCommitOutcome outcome = await tool.CommitAsync(Checkout(repository), Paths("a.txt"), Message, new CommitOptions(RunHooks: true, started.Fingerprint), Token);

        started.Fingerprint.ShouldNotBe(HooksFacts.Outside);
        outcome.ShouldBeOfType<GitCommitRefused>().Code.ShouldBe(CommitCodes.HooksChanged);
        _sandbox.MarkersLeft().ShouldBeEmpty();
    }

    [Fact]
    public async Task Answered_no_no_hook_runs_and_the_commit_is_made()
    {
        // ADR 0063, point 9: a pre-commit that refuses, a commit-msg and a post-commit, none run.
        UserConfig();
        string repository = Repository();
        GitSandbox.WriteExecutable(Path.Combine(repository, ".git", "hooks", "pre-commit"), "#!/bin/sh\nexit 1\n");
        _sandbox.MarkerScript("commit-msg", Path.Combine(repository, ".git", "hooks", "commit-msg"));
        _sandbox.MarkerScript("post-commit", Path.Combine(repository, ".git", "hooks", "post-commit"));
        _sandbox.MarkerScript("reference-transaction", Path.Combine(repository, ".git", "hooks", "reference-transaction"));
        Change(repository);
        GitTool tool = await _sandbox.ToolAsync();

        GitCommitMade made = (await tool.CommitAsync(Checkout(repository), Paths("a.txt"), Message, new CommitOptions(RunHooks: false), Token)).ShouldBeOfType<GitCommitMade>();

        made.HooksRan.ShouldBeFalse();
        made.Commit.ShouldBe(Head(repository));
        _sandbox.MarkersLeft().ShouldBeEmpty();
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData("pre-commit", true)]
    [InlineData("prepare-commit-msg", true)]
    [InlineData("commit-msg", true)]
    [InlineData("post-commit", true)]
    [InlineData("reference-transaction", true)]
    [InlineData("post-index-change", true)]
    [InlineData("post-checkout", false)]
    [InlineData("pre-push", true)]
    public async Task Hooks_will_run_names_only_an_executable_commit_or_push_hook(string? hook, bool willRun)
    {
        UserConfig();
        string repository = Repository();
        foreach (string sample in Directory.GetFiles(Path.Combine(repository, ".git", "hooks")))
        {
            File.Delete(sample);
        }

        if (hook is not null)
        {
            GitSandbox.WriteExecutable(Path.Combine(repository, ".git", "hooks", hook), "#!/bin/sh\nexit 0\n");
        }

        File.WriteAllText(Path.Combine(repository, ".git", "hooks", "pre-commit.sample"), "#!/bin/sh\n");
        GitTool tool = await _sandbox.ToolAsync();

        HooksFacts facts = await tool.ReadHooksAsync(Checkout(repository), Token);

        (facts.WillRun, facts.Fingerprint, facts.PrePushWillRun).ShouldBe((willRun, HooksFacts.Outside, hook == "pre-push"));
    }

    [Fact]
    public async Task A_commit_hook_that_is_not_executable_does_not_run_and_is_not_named()
    {
        UserConfig();
        string repository = Repository();
        File.WriteAllText(Path.Combine(repository, ".git", "hooks", "pre-commit"), "#!/bin/sh\nexit 1\n");
        GitTool tool = await _sandbox.ToolAsync();

        (await tool.ReadHooksAsync(Checkout(repository), Token)).WillRun.ShouldBeFalse();
    }

    [Fact]
    public async Task A_folder_changed_once_staged_is_not_committed_and_is_unstaged()
    {
        // Risk R-073: the second look comes after staging and before git commits.
        UserConfig();
        string repository = Repository();
        Change(repository);
        string before = Head(repository);
        GitTool tool = await _sandbox.ToolAsync();
        CommitOptions options = Hooked with { StillTheTree = _ => Task.FromResult(false) };

        GitCommitOutcome outcome = await tool.CommitAsync(Checkout(repository), Paths("a.txt", "b.txt"), Message, options, Token);

        outcome.ShouldBeOfType<GitCommitRefused>().Code.ShouldBe(CommitCodes.TreeChanged);
        Head(repository).ShouldBe(before);
        Staged(repository).ShouldBeEmpty();
    }

    [Fact]
    public async Task The_second_look_comes_after_the_paths_are_staged()
    {
        UserConfig();
        string repository = Repository();
        Change(repository);
        string? stagedThen = null;
        GitTool tool = await _sandbox.ToolAsync();
        CommitOptions options = Hooked with
        {
            StillTheTree = _ =>
            {
                stagedThen = Staged(repository);
                return Task.FromResult(true);
            },
        };

        (await tool.CommitAsync(Checkout(repository), Paths("a.txt"), Message, options, Token)).ShouldBeOfType<GitCommitMade>().ChangedByHooks.ShouldBeFalse();

        stagedThen.ShouldBe("a.txt\n");
    }

    [Fact]
    public async Task A_hook_that_stages_more_is_said_to_have_changed_the_commit()
    {
        UserConfig();
        string repository = Repository();
        Change(repository);
        GitSandbox.WriteExecutable(Path.Combine(repository, ".git", "hooks", "pre-commit"), "#!/bin/sh\ngit add c.txt\n");
        GitTool tool = await _sandbox.ToolAsync();

        GitCommitMade made = (await tool.CommitAsync(Checkout(repository), Paths("a.txt"), Message, Hooked, Token)).ShouldBeOfType<GitCommitMade>();

        made.ChangedByHooks.ShouldBeTrue();
        made.Tree.ShouldBe(_sandbox.Git(repository, "rev-parse", "HEAD^{tree}").Trim());
        _sandbox.Git(repository, "show", "--name-only", "--format=", "HEAD").Split('\n', StringSplitOptions.RemoveEmptyEntries).ShouldBe(["a.txt", "c.txt"]);
    }

    [Fact]
    public async Task Unmerged_entries_are_a_conflict()
    {
        // Review of stream A, m3.
        UserConfig();
        string repository = Repository();
        _sandbox.Git(repository, "checkout", "-q", "-b", "other");
        File.WriteAllText(Path.Combine(repository, "a.txt"), "theirs\n");
        _sandbox.Commit(repository, "theirs");
        _sandbox.Git(repository, "checkout", "-q", "main");
        File.WriteAllText(Path.Combine(repository, "a.txt"), "ours\n");
        _sandbox.Commit(repository, "ours");
        _sandbox.PlainGit(repository, "merge", "-q", "other").Exit.ShouldNotBe(0);
        string before = Head(repository);
        GitTool tool = await _sandbox.ToolAsync();

        GitCommitOutcome outcome = await tool.CommitAsync(Checkout(repository), Paths("a.txt"), Message, Hooked, Token);

        outcome.ShouldBeOfType<GitCommitRefused>().Code.ShouldBe(CommitCodes.Conflict);
        Head(repository).ShouldBe(before);
    }

    [Fact]
    public async Task A_repository_whose_configuration_includes_a_file_is_refused()
    {
        UserConfig();
        string repository = Repository();
        _sandbox.Git(repository, "config", "include.path", _sandbox.Combine("elsewhere.cfg"));
        Change(repository);
        GitTool tool = await _sandbox.ToolAsync();

        GitCommitOutcome outcome = await tool.CommitAsync(Checkout(repository), Paths("a.txt"), Message, Hooked, Token);

        outcome.ShouldBeOfType<GitCommitRefused>().Code.ShouldBe(CommitCodes.RepositoryUnsupported);
    }

    [Fact]
    public async Task Neither_the_message_nor_a_path_nor_gits_reason_reaches_the_log()
    {
        UserConfig();
        string repository = Repository();
        File.WriteAllText(Path.Combine(repository, "secret-name.txt"), "x\n");
        GitSandbox.WriteExecutable(Path.Combine(repository, ".git", "hooks", "pre-commit"), "#!/bin/sh\necho 'hook says private-words' >&2\nexit 1\n");
        GitTool tool = await _sandbox.ToolAsync();

        await tool.CommitAsync(Checkout(repository), Paths("secret-name.txt"), "message-words here", Hooked, Token);

        string logged = string.Join('\n', _sandbox.Logger.Lines.Select(line => line.Text));
        logged.ShouldContain("Git commit refused: commit_failed");
        logged.ShouldNotContain("secret-name");
        logged.ShouldNotContain("message-words");
        logged.ShouldNotContain("private-words");
        logged.ShouldNotContain(repository);
    }

    [Theory]
    [InlineData("fatal: Unable to create '/r/.git/index.lock': File exists.\n\nAnother git process seems to be running", "Unable to create '/r/.git/index.lock': File exists.")]
    [InlineData("checking\nlint failed\n", "lint failed")]
    [InlineData("error: gpg failed to sign the data\nfatal: failed to write commit object\n", "gpg failed to sign the data")]
    [InlineData("  \n\n", null)]
    [InlineData("hidden‮word\n", "hiddenword")]
    public void Gits_reason_is_one_plain_line(string said, string? reason) => GitTool.ReasonOf(said).ShouldBe(reason);

    [Fact]
    public void A_long_reason_is_cut_to_the_bound() =>
        GitTool.ReasonOf(new string('x', 1000))!.Length.ShouldBe(CommitCodes.MostReasonCharacters);
}
