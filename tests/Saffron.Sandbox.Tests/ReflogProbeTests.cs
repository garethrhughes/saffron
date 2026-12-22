using Saffron.Core.Commands;
using Saffron.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Sandbox.Tests;

/// <summary>
/// ADR 0081, against the real bwrap: a user name or password git wrote to a reflog with an address is not readable to a command,
/// and what reads the reflog still works. Throwaway repositories; the reflog lines are as git 2.53.0's pull writes them.
/// </summary>
[HostOnly(HostNeed.BwrapAndNetwork)]
public sealed class ReflogProbeTests : IDisposable
{
    private const string Token = "SECRETTOKEN";
    private const string OwnGit = "unset ${!GIT_@}; export GIT_CONFIG_GLOBAL=/dev/null; ";

    private readonly SandboxRig _rig = new();

    public void Dispose() => _rig.Dispose();

    private static string Home => Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

    /// <summary>A repository whose last move, in HEAD's reflog and its branch's, is a pull from an address with a token.</summary>
    private static string Pulled(string folder)
    {
        Directory.CreateDirectory(folder);
        if (!Directory.Exists(Path.Combine(folder, ".git")))
        {
            SandboxRig.Git(folder, "init", "-q", "-b", "main");
        }

        SandboxRig.Git(folder, "checkout", "-q", "-B", "main");
        Commit(folder, "one", "commit: one");
        Commit(folder, "two", $"pull https://probe:{Token}@example.invalid/r.git main: Fast-forward");
        File.ReadAllText(Path.Combine(folder, ".git", "logs", "HEAD")).ShouldContain(Token);
        return folder;
    }

    private static void Commit(string folder, string text, string reflog)
    {
        File.WriteAllText(Path.Combine(folder, "a.txt"), text);
        SandboxRig.Git(folder, "add", "a.txt");
        SandboxRig.Git(folder, "-c", "user.name=p", "-c", "user.email=p@invalid", "commit", "-qm", text);
        foreach (string log in (string[])["HEAD", "refs/heads/main"])
        {
            // The move itself, said as the pull says it.
            string path = Path.Combine(folder, ".git", "logs", log);
            string[] lines = File.ReadAllLines(path);
            lines[^1] = lines[^1][..(lines[^1].IndexOf('\t') + 1)] + reflog;
            File.WriteAllLines(path, lines);
        }
    }

    private Task<CommandResult> RunAsync(SandboxPolicy policy, string command) =>
        _rig.Runner.RunAsync(policy, command, policy.WorkingDirectory, TimeSpan.FromSeconds(60), live: null, TestContext.Current.CancellationToken);

    private SandboxPolicy Checkout(string project)
    {
        string git = Path.Combine(_rig.Work, ".git");
        return CommandPolicy.HidingRepositoryConfig(CommandPolicy.For(project, [git], Home, _rig.Data, git, _rig.Work), git);
    }

    [Fact]
    public async Task A_token_in_the_reflog_of_a_checkout_and_a_nested_repository_cannot_be_read_and_the_reflog_still_works()
    {
        Pulled(_rig.Work);
        string sub = Pulled(Path.Combine(_rig.Work, "sub"));
        await File.WriteAllTextAsync(Path.Combine(sub, "a.txt"), "stashed", TestContext.Current.CancellationToken);
        SandboxRig.Git(sub, "-c", "user.name=p", "-c", "user.email=p@invalid", "stash", "-q");
        string before = await File.ReadAllTextAsync(Path.Combine(_rig.Work, ".git", "logs", "HEAD"), TestContext.Current.CancellationToken);

        CommandResult result = await RunAsync(
            Checkout(_rig.Work),
            $"grep -rs {Token} .; git reflog -1 --format=%gs; git log -1 --format=%s 'HEAD@{{1}}'; echo x >> .git/logs/HEAD && echo WROTE; {OwnGit} cd sub; git reflog --format=%gs main -1; git stash list; echo end");

        result.Kept.ShouldNotContain(Token);
        result.Kept.ShouldNotContain("WROTE");
        result.Kept.ShouldContain("pull https://example.invalid/r.git main: Fast-forward\none\n");
        result.Kept.ShouldContain("pull https://example.invalid/r.git main: Fast-forward\nstash@{0}: WIP on main: ");
        result.Kept.ShouldEndWith("end\n");
        (await File.ReadAllTextAsync(Path.Combine(_rig.Work, ".git", "logs", "HEAD"), TestContext.Current.CancellationToken)).ShouldBe(before);
    }

    [Theory]
    [InlineData("")]
    [InlineData("wt")]
    public async Task A_token_in_the_reflogs_of_a_worktree_threads_repository_and_its_other_worktrees_cannot_be_read(string hidden)
    {
        // Once with the repository in the hidden home folder.
        string home = hidden.Length == 0 ? Home : Path.Combine(_rig.Root, "home");
        string main = Pulled(Path.Combine(hidden.Length == 0 ? _rig.Root : home, "main"));
        string tree = Path.Combine(_rig.Root, "wt");
        SandboxRig.Git(main, "worktree", "add", "-q", tree, "-b", "probe");
        SandboxRig.Git(main, "worktree", "add", "-q", Path.Combine(_rig.Root, "other"), "-b", "other");
        string common = Path.Combine(main, ".git");
        string git = Path.Combine(common, "worktrees", "wt");
        foreach (string log in (string[])[Path.Combine(git, "logs", "HEAD"), Path.Combine(common, "worktrees", "other", "logs", "HEAD")])
        {
            await File.AppendAllTextAsync(log, $"{new string('0', 40)} {new string('0', 40)} p <p@invalid> 1 +0000\tpull https://{Token}@example.invalid/r\n", TestContext.Current.CancellationToken);
        }

        SandboxPolicy policy = CommandPolicy.HidingRepositoryConfig(CommandPolicy.For(tree, [git, common, Path.Combine(tree, ".git")], home, _rig.Data, git, tree), common);

        CommandResult result = await RunAsync(policy, $"grep -rs {Token} {common}; git reflog main -1 --format=%gs; echo end");

        result.Kept.ShouldBe("pull https://example.invalid/r.git main: Fast-forward\nend\n");
    }

    [Fact]
    public async Task A_token_in_the_reflog_around_a_subfolder_project_and_of_a_submodule_cannot_be_read()
    {
        Pulled(_rig.Work);
        string module = Path.Combine(_rig.Work, ".git", "modules", "mod");
        Directory.CreateDirectory(Path.GetDirectoryName(module)!);
        Directory.Move(Path.Combine(Pulled(Path.Combine(_rig.Root, "mod")), ".git"), module);
        string project = Path.Combine(_rig.Work, "project");
        Directory.CreateDirectory(project);

        CommandResult result = await RunAsync(Checkout(project), $"grep -rs {Token} ..; git reflog -1 --format=%gs; wc -l < ../.git/modules/mod/logs/HEAD; echo end");

        result.Kept.ShouldBe("pull https://example.invalid/r.git main: Fast-forward\n2\nend\n");
    }

    [Fact]
    public void Only_a_reflog_with_such_an_address_is_laid_over()
    {
        Pulled(_rig.Work);
        SandboxRig.Git(_rig.Work, "branch", "plain", "HEAD");
        string logs = Path.Combine(_rig.Work, ".git", "logs");
        Directory.CreateDirectory(Path.Combine(_rig.Work, "logs"));
        File.WriteAllText(Path.Combine(_rig.Work, "logs", "HEAD"), $"a\tpull https://{Token}@h/r\n");

        GitFolderSearch search = Searched();

        search.Reflogs.Select(file => file.Path).ShouldBe([Path.Combine(logs, "HEAD"), Path.Combine(logs, "refs/heads/main")], ignoreOrder: true);
        search.EmptiedFolders.ShouldBeEmpty();
    }

    [Theory]
    [InlineData((64 * 1024) - 1)]
    [InlineData((64 * 1024) - 2)]
    [InlineData((128 * 1024) - 4)]
    public void An_address_that_lies_across_two_pieces_of_a_long_reflog_is_found(int at)
    {
        // Looked through 64 KiB at a time, the last two bytes of each piece going before the next.
        Pulled(_rig.Work);
        string log = Path.Combine(_rig.Work, ".git", "logs", "HEAD");
        File.WriteAllText(log, new string('a', at - 6) + "\thttps" + $"://{Token}@h/r\n");

        SandboxFile shown = Searched().Reflogs.Single(file => file.Path == log);

        System.Text.Encoding.UTF8.GetString(shown.Bytes!.Value.Span).ShouldEndWith("a\thttps://h/r\n");
    }

    [Fact]
    public void A_reflog_that_cannot_be_read_or_is_too_large_is_shown_empty()
    {
        Pulled(_rig.Work);
        SandboxRig.Git(_rig.Work, "branch", "locked", "HEAD");
        string locked = Path.Combine(_rig.Work, ".git", "logs", "refs", "heads", "locked");
        File.SetUnixFileMode(locked, UnixFileMode.None);

        GitFolderSearch search = Searched(new GitFolderLimits { LargestReflog = 100 });

        search.Reflogs.Count.ShouldBe(3);
        search.Reflogs.ShouldAllBe(file => file.Bytes!.Value.IsEmpty);
        search.Reflogs.ShouldContain(file => file.Path == locked);
    }

    [Fact]
    public void An_address_past_what_is_looked_through_is_not_shown()
    {
        // Looked through 64 KiB at a time: the search ends after the first with nothing found, and does not know of the rest.
        Pulled(_rig.Work);
        string log = Path.Combine(_rig.Work, ".git", "logs", "HEAD");
        File.WriteAllText(log, new string('a', 70 * 1024) + $"\tpull https://{Token}@h/r\n");

        Searched(new GitFolderLimits { LargestReflog = 1024 }).Reflogs.Single(file => file.Path == log).Bytes!.Value.IsEmpty.ShouldBeTrue();
    }

    [Fact]
    public void A_repository_in_a_hidden_folder_has_no_reflog_laid_over_or_emptied()
    {
        // Laid over, its place would be made in the empty folder that hides it.
        Pulled(Path.Combine(_rig.Work, "sub"));
        foreach (GitFolderLimits limits in (GitFolderLimits[])[new(), new() { MostReflogs = 0 }])
        {
            GitFolderSearch search = new(_rig.Work, [], [Path.Combine(_rig.Work, "sub")], [], limits);
            SocketWalk.Walk([Path.Combine(_rig.Work, "sub")], git: search, cancellationToken: TestContext.Current.CancellationToken);

            search.Reflogs.ShouldBeEmpty();
            search.EmptiedFolders.ShouldBeEmpty();
        }
    }

    [Fact]
    public void Past_the_most_bytes_copied_the_whole_reflog_is_shown_empty()
    {
        // The address is in the first 64 KiB, so that is all that is looked through; the copy is of all of it.
        Pulled(_rig.Work);
        File.WriteAllText(Path.Combine(_rig.Work, ".git", "logs", "HEAD"), $"a\tpull https://{Token}@h/r\n" + new string('a', 200 * 1024));

        GitFolderSearch search = Searched(new GitFolderLimits { MostReflogBytes = 100 * 1024 });

        search.EmptiedFolders.ShouldBe([Path.Combine(_rig.Work, ".git", "logs")]);
        search.Reflogs.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("git reflog", 1, true)]
    [InlineData("git stash list", 1, true)]
    [InlineData("git log -1 'HEAD@{1}'", 1, true)]
    [InlineData("git status --short", 1, false)]
    [InlineData("git stash list", 20_000, false)]
    public async Task A_command_that_asks_for_a_history_log_shown_empty_is_told_so(string command, int most, bool told)
    {
        Pulled(_rig.Work);
        CommandRunner runner = new(
            new LinuxCommandSandbox(Microsoft.Extensions.Logging.Abstractions.NullLogger<LinuxCommandSandbox>.Instance, TestRunner.Sources(HostSocketSources.System)) { GitLimits = new GitFolderLimits { MostReflogs = most } },
            Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance);

        CommandResult result = await runner.RunAsync(Checkout(_rig.Work), command, _rig.Work, TimeSpan.FromSeconds(60), live: null, TestContext.Current.CancellationToken);

        result.SandboxFailure.ShouldBeNull();
        result.ForModel.Split('\n').Count(line => line == CommandRunner.HistoryHiddenNote).ShouldBe(told ? 1 : 0);
        result.Kept.ShouldNotContain(CommandRunner.HistoryHiddenNote);
    }

    [Fact]
    public async Task A_stash_log_too_large_to_look_through_is_told_too()
    {
        Pulled(_rig.Work);
        CommandRunner runner = new(
            new LinuxCommandSandbox(Microsoft.Extensions.Logging.Abstractions.NullLogger<LinuxCommandSandbox>.Instance, TestRunner.Sources(HostSocketSources.System)) { GitLimits = new GitFolderLimits { LargestReflog = 10 } },
            Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance);

        CommandResult result = await runner.RunAsync(Checkout(_rig.Work), "git reflog; echo end", _rig.Work, TimeSpan.FromSeconds(60), live: null, TestContext.Current.CancellationToken);

        result.ForModel.ShouldBe(CommandRunner.HistoryHiddenNote + "\nend");
    }

    [Theory]
    [InlineData("files")]
    [InlineData("bytes")]
    [InlineData("covers")]
    public void Past_a_limit_the_whole_reflog_of_a_repository_is_shown_empty(string limit)
    {
        Pulled(_rig.Work);
        GitFolderLimits limits = limit switch
        {
            "files" => new GitFolderLimits { MostReflogs = 1 },
            "bytes" => new GitFolderLimits { MostReflogBytes = 100 },
            _ => new GitFolderLimits { MostReflogCovers = 1 },
        };

        GitFolderSearch search = Searched(limits);

        search.EmptiedFolders.ShouldBe([Path.Combine(_rig.Work, ".git", "logs")]);
        search.Reflogs.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_reflog_whose_name_is_not_plain_text_has_its_folder_shown_empty()
    {
        Pulled(_rig.Work);
        string odd = Path.Combine(_rig.Work, ".git", "logs", "refs", "heads", "a\nb");
        await File.WriteAllTextAsync(odd, $"a\tpull https://{Token}@h/r\n", TestContext.Current.CancellationToken);

        CommandResult result = await RunAsync(Checkout(_rig.Work), $"grep -rs {Token} .; ls -A .git/logs; git status --short; git log --format=%s; echo end");

        result.Kept.ShouldBe("two\none\ninit\nend\n");
    }

    private GitFolderSearch Searched(GitFolderLimits? limits = null)
    {
        GitFolderSearch search = new(_rig.Work, [], [], [], limits);
        SocketWalk.Walk([_rig.Work], git: search);
        return search;
    }
}
