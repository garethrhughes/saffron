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
    public async Task Exactly_the_listed_files_are_committed_with_the_users_identity_and_the_message_as_written()
    {
        UserConfig();
        string repository = Repository();
        Change(repository);
        GitTool tool = await _sandbox.ToolAsync();

        GitCommitOutcome outcome = await tool.CommitAsync(Checkout(repository), Paths("a.txt", "b.txt"), Message, Token);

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
        GitCommitOutcome outcome = await tool.CommitAsync(Checkout(repository), Paths("a.txt", "b.txt", "never.txt"), Message, Token);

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

        await tool.CommitAsync(Checkout(repository), Paths("a.txt"), "Fix #12\n\n# not a comment", Token);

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

        GitCommitOutcome outcome = await tool.CommitAsync(Checkout(repository), Paths("a.txt", "b.txt"), Message, Token);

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

        GitCommitOutcome outcome = await tool.CommitAsync(Checkout(repository), Paths("a.txt", "b.txt"), Message, Token);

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

        GitCommitOutcome outcome = await tool.CommitAsync(Checkout(repository), Paths("a.txt"), Message, Token);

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

        GitCommitOutcome outcome = await tool.CommitAsync(Checkout(repository), Paths("a.txt"), Message, Token);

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

        GitCommitOutcome outcome = await tool.CommitAsync(Checkout(repository), Paths("a.txt"), Message, Token);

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

        GitCommitOutcome outcome = await tool.CommitAsync(Checkout(repository), Paths("a.txt"), Message, Token);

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

        GitCommitOutcome outcome = await tool.CommitAsync(Checkout(repository), Paths("a.txt"), Message, Token);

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

        GitCommitOutcome outcome = await tool.CommitAsync(Checkout(repository), Paths("a.txt"), Message, Token);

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

        GitCommitMade made = (await tool.CommitAsync(place, Paths("a.txt"), Message, Token)).ShouldBeOfType<GitCommitMade>();

        made.Branch.ShouldBe("saffron/t1");
        _sandbox.Git(repository, "rev-parse", "saffron/t1").Trim().ShouldBe(made.Commit);
        _sandbox.Git(repository, "rev-parse", "main").Trim().ShouldNotBe(made.Commit);

        _sandbox.Git(worktree, "checkout", "-q", "-b", "elsewhere");
        File.WriteAllText(Path.Combine(worktree, "a.txt"), "changed again\n");
        GitCommitOutcome again = await tool.CommitAsync(place, Paths("a.txt"), Message, Token);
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

        GitCommitOutcome outcome = await tool.CommitAsync(place, Paths("a.txt"), Message, Token);

        outcome.ShouldBeOfType<GitCommitRefused>().Code.ShouldBe(CommitCodes.RepositoryUnsupported);
    }

    [Fact]
    public async Task A_hooks_folder_inside_the_work_tree_runs_only_as_the_branch_has_it()
    {
        UserConfig();
        string repository = Repository();
        _sandbox.MarkerScript("tracked-hook", Path.Combine(repository, ".githooks", "pre-commit"));
        _sandbox.Commit(repository, "hooks");
        _sandbox.Git(repository, "config", "core.hooksPath", ".githooks");
        Change(repository);
        GitTool tool = await _sandbox.ToolAsync();

        (await tool.CommitAsync(Checkout(repository), Paths("a.txt"), Message, Token)).ShouldBeOfType<GitCommitMade>();
        _sandbox.MarkersLeft().ShouldBe(["tracked-hook"]);

        // An agent's new hook, hidden from git status by an ignore file it wrote too.
        _sandbox.MarkerScript("planted-hook", Path.Combine(repository, ".githooks", "commit-msg"));
        File.WriteAllText(Path.Combine(repository, ".githooks", ".gitignore"), "commit-msg\n");
        string before = Head(repository);
        GitCommitOutcome outcome = await tool.CommitAsync(Checkout(repository), Paths("b.txt"), Message, Token);

        outcome.ShouldBeOfType<GitCommitRefused>().Code.ShouldBe(CommitCodes.HooksChanged);
        _sandbox.MarkersLeft().ShouldBe(["tracked-hook"]);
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

        GitCommitOutcome outcome = await tool.CommitAsync(Checkout(repository), Paths("a.txt"), Message, Token);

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

        await tool.CommitAsync(Checkout(repository), Paths("secret-name.txt"), "message-words here", Token);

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
