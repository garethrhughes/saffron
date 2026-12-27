using Microsoft.Extensions.Logging.Abstractions;
using Saffron.Core.Commands;
using Saffron.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Sandbox.Tests;

/// <summary>
/// ADR 0081, against the real bwrap: every git folder that is below the working folder when a command starts is read-only to
/// it, and the settings of the repositories it can see are shown only as those git needs. Throwaway repositories, no remote.
/// </summary>
[HostOnly(HostNeed.BwrapAndNetwork)]
public sealed class NestedRepositoryProbeTests : IDisposable
{
    /// <summary>A script's own git: the thread's pin taken away, as a tool that works in a nested repository does.</summary>
    private const string OwnGit = "unset ${!GIT_@}; export GIT_CONFIG_GLOBAL=/dev/null; g() { git " + TestGit.NoUpkeep + " -c user.name=p -c user.email=p@invalid \"$@\"; }; ";

    private const string Token = "SECRETTOKEN";

    private readonly SandboxRig _rig = new();

    public void Dispose() => _rig.Dispose();

    private string Repository(string relative, params string[] options)
    {
        string folder = Path.Combine(_rig.Work, relative);
        Directory.CreateDirectory(folder);
        SandboxRig.Git(folder, ["init", "-q", .. options]);
        File.WriteAllText(Path.Combine(folder, "a.txt"), "a\n");
        SandboxRig.Git(folder, "add", "a.txt");
        SandboxRig.Git(folder, "-c", "user.name=probe", "-c", "user.email=probe@invalid", "commit", "-qm", "first");
        SandboxRig.Git(folder, "remote", "add", "origin", $"https://probe:{Token}@example.invalid/r.git");
        return folder;
    }

    private Task<CommandResult> RunAsync(SandboxPolicy policy, string command) =>
        _rig.Runner.RunAsync(policy, command, policy.WorkingDirectory, TimeSpan.FromSeconds(60), live: null, TestContext.Current.CancellationToken);

    // --- M-2: no git folder there at the start can be written

    [Fact]
    public async Task A_nested_repository_cannot_be_committed_to_or_given_a_hook_or_a_setting()
    {
        string sub = Repository("sub");
        string head = File.ReadAllText(Path.Combine(sub, ".git", "HEAD"));
        string config = File.ReadAllText(Path.Combine(sub, ".git", "config"));

        CommandResult result = await _rig.ShAsync(
            OwnGit + "cd sub; echo b > b.txt; g add b.txt && echo ADDED; g commit -qam second && echo COMMITTED; "
            + "echo x > .git/hooks/post-checkout && echo HOOKED; git config core.fsmonitor ./x && echo SET; echo wrote; cat b.txt");

        result.Kept.ShouldEndWith("wrote\nb\n");
        result.Kept.ShouldContain("Read-only file system");
        foreach (string done in (string[])["ADDED", "COMMITTED", "HOOKED", "SET"])
        {
            result.Kept.ShouldNotContain(done);
        }

        File.Exists(Path.Combine(sub, ".git", "hooks", "post-checkout")).ShouldBeFalse();
        File.ReadAllText(Path.Combine(sub, ".git", "config")).ShouldBe(config);
        File.ReadAllText(Path.Combine(sub, ".git", "HEAD")).ShouldBe(head);
        File.ReadAllText(Path.Combine(sub, "b.txt")).ShouldBe("b\n");
    }

    [Fact]
    public async Task A_nested_repository_cannot_be_moved_away_and_another_put_in_its_place()
    {
        Repository("deep/er/sub");

        CommandResult result = await _rig.ShAsync(
            "mv deep/er/sub/.git gone; mv deep/er/sub gone; mv deep/er gone; mv deep gone; rm -rf deep/er/sub/.git; test -f deep/er/sub/.git/HEAD && echo there");

        result.Kept.ShouldEndWith("there\n");
        File.Exists(Path.Combine(_rig.Work, "deep/er/sub/.git/HEAD")).ShouldBeTrue();
    }

    [Fact]
    public async Task A_git_file_and_the_folder_it_names_in_the_working_folder_are_read_only()
    {
        // As a submodule's, whose git folder is kept somewhere else in the tree.
        string sub = Path.Combine(_rig.Work, "sub");
        Directory.CreateDirectory(Path.Combine(_rig.Work, "kept"));
        SandboxRig.Git(_rig.Work, "init", "-q", "--separate-git-dir", Path.Combine(_rig.Work, "kept", "sub-git"), sub);
        string pointer = File.ReadAllText(Path.Combine(sub, ".git"));

        CommandResult result = await _rig.ShAsync(
            "echo 'gitdir: /tmp/x' > sub/.git; rm -f sub/.git; mv kept/sub-git kept/gone; echo x > kept/sub-git/hooks/post-checkout && echo HOOKED; echo x > sub/b.txt && echo wrote");

        result.Kept.ShouldEndWith("wrote\n");
        result.Kept.ShouldNotContain("HOOKED");
        File.ReadAllText(Path.Combine(sub, ".git")).ShouldBe(pointer);
        File.Exists(Path.Combine(_rig.Work, "kept", "sub-git", "HEAD")).ShouldBeTrue();
    }

    [Theory]
    [InlineData("gitdir: ../odd")]
    [InlineData("gitdir: ../odd/\n")]
    [InlineData("gitdir: {work}/odd\r\n")]
    public async Task A_folder_a_git_file_names_is_read_only_whatever_is_in_it(string written)
    {
        Directory.CreateDirectory(Path.Combine(_rig.Work, "sub"));
        Directory.CreateDirectory(Path.Combine(_rig.Work, "odd"));
        await File.WriteAllTextAsync(Path.Combine(_rig.Work, "sub", ".git"), written.Replace("{work}", _rig.Work, StringComparison.Ordinal), TestContext.Current.CancellationToken);

        CommandResult result = await _rig.ShAsync("touch odd/HEAD && echo WROTE; echo end");

        result.Kept.ShouldEndWith("end\n");
        result.Kept.ShouldNotContain("WROTE");
    }

    [Fact]
    public async Task A_linked_worktree_and_its_repository_in_the_working_folder_are_read_only()
    {
        string main = Repository("main");
        SandboxRig.Git(main, "worktree", "add", "-q", Path.Combine(_rig.Work, "linked"), "-b", "probe");

        CommandResult result = await _rig.ShAsync(
            OwnGit + "cd linked; echo b > a.txt; g commit -qam second && echo COMMITTED; rm -f .git && echo REMOVED; git status --short; git log --oneline -1");

        result.Kept.ShouldContain(" M a.txt\n");
        result.Kept.ShouldEndWith(" first\n");
        result.Kept.ShouldNotContain("COMMITTED");
        result.Kept.ShouldNotContain("REMOVED");
    }

    [Fact]
    public async Task A_bare_repository_in_the_working_folder_is_read_only()
    {
        Directory.CreateDirectory(Path.Combine(_rig.Work, "repos"));
        SandboxRig.Git(_rig.Work, "init", "-q", "--bare", "repos/bare.git");

        CommandResult result = await _rig.ShAsync("echo x > repos/bare.git/hooks/post-receive && echo HOOKED; mv repos/bare.git repos/gone; echo x > repos/plain && echo wrote");

        result.Kept.ShouldEndWith("wrote\n");
        result.Kept.ShouldNotContain("HOOKED");
        File.Exists(Path.Combine(_rig.Work, "repos", "bare.git", "HEAD")).ShouldBeTrue();
    }

    [Fact]
    public async Task A_bare_repository_that_also_holds_a_git_folder_is_read_only_with_it()
    {
        Directory.CreateDirectory(Path.Combine(_rig.Work, "both"));
        SandboxRig.Git(_rig.Work, "init", "-q", "--bare", "both");
        SandboxRig.Git(Path.Combine(_rig.Work, "both"), "init", "-q");

        CommandResult result = await _rig.ShAsync("for p in both/hooks/h both/config both/.git/hooks/h both/.git/config; do echo x >> $p && echo WROTE; done; echo end");

        result.Kept.ShouldEndWith("end\n");
        result.Kept.ShouldContain("Read-only file system");
        result.Kept.ShouldNotContain("WROTE");
    }

    [Fact]
    public async Task A_working_folder_whose_own_git_folder_is_protected_stays_writable_whatever_else_it_holds()
    {
        // Git reads its .git first, never the folder itself as a repository.
        foreach (string name in (string[])["objects", "refs"])
        {
            Directory.CreateDirectory(Path.Combine(_rig.Work, name));
        }

        await File.WriteAllTextAsync(Path.Combine(_rig.Work, "HEAD"), "ref: refs/heads/main\n", TestContext.Current.CancellationToken);

        (await RunAsync(Checkout(_rig.Work), "echo x > new && echo wrote")).Kept.ShouldBe("wrote\n");
    }

    [Fact]
    public async Task Every_repository_under_a_folder_that_is_not_one_is_read_only()
    {
        string projects = Path.Combine(_rig.Root, "projects");
        foreach (string name in (string[])["one", "two", "in/three"])
        {
            Directory.CreateDirectory(Path.Combine(projects, name));
            SandboxRig.Git(Path.Combine(projects, name), "init", "-q");
        }

        SandboxPolicy policy = CommandPolicy.For(projects, [], Home, _rig.Data, null, null);

        CommandResult result = await RunAsync(policy, "for r in one two in/three; do echo x > $r/.git/config && echo WROTE; echo x > $r/file && echo ok; done");

        result.Kept.Split('\n').Count(line => line == "ok").ShouldBe(3);
        result.Kept.ShouldNotContain("WROTE");
    }

    [Fact]
    public async Task A_repository_made_during_the_run_can_be_committed_to_moved_and_removed()
    {
        CommandResult result = await _rig.ShAsync(
            OwnGit + "set -e; mkdir -p t; cd t; git init -q made; cd made; echo a > a; g add a; g commit -qm one; echo x > .git/hooks/h; git config a.b c; git config a.b; "
            + "git log --format=%s; cd ..; git clone -q made copy; git -C copy log --format=%s; mv made moved; rm -rf moved copy; ls -A | wc -l");

        result.Kept.ShouldBe("c\none\none\n0\n");
        result.ExitCode.ShouldBe(0);
    }

    [Fact]
    public async Task A_repository_an_earlier_command_left_is_read_only_to_the_next()
    {
        (await _rig.ShAsync(OwnGit + "git init -q left && echo made")).Kept.ShouldBe("made\n");

        CommandResult result = await _rig.ShAsync("rm -rf left; test -f left/.git/HEAD && echo there");

        result.Kept.ShouldContain("Read-only file system");
        result.Kept.ShouldEndWith("there\n");
    }

    [Fact]
    public async Task A_git_link_in_the_working_folder_refuses_the_command_and_says_so()
    {
        Repository("sub");
        Directory.CreateDirectory(Path.Combine(_rig.Work, "other"));
        Directory.CreateSymbolicLink(Path.Combine(_rig.Work, "other", ".git"), Path.Combine(_rig.Work, "sub", ".git"));

        CommandResult result = await _rig.ShAsync("echo ran");

        (result.SandboxFailure, result.Kept).ShouldBe((SandboxReasons.GitFolderUnsafe, string.Empty));
        result.ForModel.ShouldBe(SandboxMessages.For(SandboxReasons.GitFolderUnsafe));
        result.HeldBy.ShouldBe("other/.git");
    }

    [Fact]
    public async Task A_git_file_that_leads_through_a_link_in_the_working_folder_refuses_the_command()
    {
        Directory.CreateDirectory(Path.Combine(_rig.Work, "sub"));
        Directory.CreateDirectory(Path.Combine(_rig.Work, "real", "g"));
        Directory.CreateSymbolicLink(Path.Combine(_rig.Work, "way"), Path.Combine(_rig.Work, "real"));
        await File.WriteAllTextAsync(Path.Combine(_rig.Work, "sub", ".git"), "gitdir: ../way/g\n", TestContext.Current.CancellationToken);

        CommandResult result = await _rig.ShAsync("echo ran");

        (result.SandboxFailure, result.HeldBy).ShouldBe((SandboxReasons.GitFolderUnsafe, "sub/.git"));
    }

    [Fact]
    public async Task A_git_file_that_cannot_be_read_refuses_the_command()
    {
        string pointer = Path.Combine(_rig.Work, "sub", ".git");
        Directory.CreateDirectory(Path.Combine(_rig.Work, "sub"));
        await File.WriteAllTextAsync(pointer, "gitdir: ../odd\n", TestContext.Current.CancellationToken);
        File.SetUnixFileMode(pointer, UnixFileMode.None);

        CommandResult result = await _rig.ShAsync("echo ran");

        (result.SandboxFailure, result.HeldBy).ShouldBe((SandboxReasons.GitFolderUnsafe, "sub/.git"));
    }

    [Fact]
    public async Task A_repository_whose_name_is_not_plain_text_refuses_the_command_and_is_named()
    {
        Directory.CreateDirectory(Path.Combine(_rig.Work, "a\nb", ".git"));

        CommandResult result = await _rig.ShAsync("echo ran");

        (result.SandboxFailure, result.HeldBy).ShouldBe((SandboxReasons.GitFolderUnsafe, "a\nb/.git"));
    }

    [Fact]
    public async Task A_link_to_a_repository_outside_is_not_followed()
    {
        string outside = Path.Combine(_rig.Root, "outside");
        Directory.CreateDirectory(outside);
        SandboxRig.Git(outside, "init", "-q");
        Directory.CreateSymbolicLink(Path.Combine(_rig.Work, "way"), outside);

        (await _rig.ShAsync("echo ran")).Kept.ShouldBe("ran\n");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_git_folder_swapped_for_a_link_as_the_command_starts_shows_nothing_of_where_it_leads(bool byDescriptor)
    {
        // Swapped once Saffron has found and holds it, and before bwrap starts: told by the sandbox itself, never by a delay.
        string git = Path.Combine(Repository("sub"), ".git");
        string secret = Path.Combine(_rig.Data, "secret");
        Directory.CreateDirectory(secret);
        await File.WriteAllTextAsync(Path.Combine(secret, "s"), "canary\n", TestContext.Current.CancellationToken);
        int swaps = 0;
        CommandRunner runner = Runner(byDescriptor, () =>
        {
            if (swaps++ == 0)
            {
                Directory.Move(git, Path.Combine(_rig.Root, "moved"));
                Directory.CreateSymbolicLink(git, secret);
            }
        });

        CommandResult result = await runner.RunAsync(_rig.Policy, "cat sub/.git/s; echo ran", _rig.Work, TimeSpan.FromSeconds(60), live: null, TestContext.Current.CancellationToken);

        swaps.ShouldBe(1);
        result.Kept.ShouldBeEmpty();
        result.SandboxFailure.ShouldBe(SandboxReasons.GitFolderUnsafe);
    }

    [Theory]
    [InlineData("deep/sub/.git", true)]
    [InlineData("deep/sub/.git", false)]
    [InlineData("deep/sub", true)]
    [InlineData("deep/sub", false)]
    [InlineData("deep", true)]
    [InlineData("deep", false)]
    [InlineData("deep/sub/.git/config", true)]
    [InlineData("deep/sub/.git/logs/HEAD", true)]
    [InlineData("deep/sub/.git/logs", true)]
    [InlineData(".git/config", true)]
    public async Task A_repository_or_a_file_of_it_removed_as_the_command_starts_is_looked_for_again(string gone, bool byDescriptor)
    {
        // M-1 of the code review: removed once Saffron has found and holds it, told by the sandbox itself. Nothing ran at the first start.
        string logs = Path.Combine(Repository("deep/sub"), ".git", "logs", "HEAD");
        await File.WriteAllTextAsync(logs, $"a\tpull https://{Token}@h/r\n", TestContext.Current.CancellationToken);
        string place = Path.Combine(_rig.Work, gone);
        int starts = 0;
        CommandRunner runner = Runner(byDescriptor, () =>
        {
            if (starts++ == 0)
            {
                Remove(place);
            }
        });

        CommandResult result = await runner.RunAsync(Checkout(_rig.Work), "echo ran >> count; cat count", _rig.Work, TimeSpan.FromSeconds(60), live: null, TestContext.Current.CancellationToken);

        (result.SandboxFailure, result.Kept, starts).ShouldBe((null, "ran\n", 2));
    }

    [Theory]
    [InlineData("beside/.git/config")]
    [InlineData("beside")]
    [InlineData("project/in/.git")]
    [InlineData(".git/modules/mod/config")]
    public async Task The_same_in_a_subfolder_projects_work_tree(string gone)
    {
        Repository("beside");
        Repository("project/in");
        Directory.CreateDirectory(Path.Combine(_rig.Work, ".git", "modules"));
        Directory.Move(Path.Combine(Repository("mod"), ".git"), Path.Combine(_rig.Work, ".git", "modules", "mod"));
        string place = Path.Combine(_rig.Work, gone);
        int starts = 0;
        CommandRunner runner = Runner(byDescriptor: true, () =>
        {
            if (starts++ == 0)
            {
                Remove(place);
            }
        });
        string project = Path.Combine(_rig.Work, "project");

        CommandResult result = await runner.RunAsync(Checkout(project), "echo ran", project, TimeSpan.FromSeconds(60), live: null, TestContext.Current.CancellationToken);

        (result.SandboxFailure, result.Kept, starts).ShouldBe((null, "ran\n", 2));
    }

    private static void Remove(string place)
    {
        if (File.Exists(place))
        {
            File.Delete(place);
        }
        else
        {
            Directory.Delete(place, recursive: true);
        }
    }

    [Fact]
    public async Task A_git_folder_is_known_in_any_case()
    {
        // A folder may be on a file system that does not tell the cases apart, where git takes it for its own.
        Directory.CreateDirectory(Path.Combine(_rig.Work, "sub", ".GIT"));

        (await _rig.ShAsync("echo x > sub/.GIT/x && echo WROTE; echo end")).Kept.ShouldEndWith("Read-only file system\nend\n");
    }

    [Fact]
    public async Task A_repository_whose_name_is_not_utf_8_refuses_the_command_and_is_named()
    {
        (await _rig.ShAsync("mkdir -p \"$(printf 'a\\377b')/.git\" && echo made")).Kept.ShouldBe("made\n");

        CommandResult result = await _rig.ShAsync("echo ran");

        (result.SandboxFailure, result.HeldBy).ShouldBe((SandboxReasons.GitFolderUnsafe, "a\uFFFDb/.git"));
    }

    [Fact]
    public void Settings_that_cannot_be_read_are_laid_over_with_none()
    {
        string config = Path.Combine(Repository("sub"), ".git", "config");
        File.SetUnixFileMode(config, UnixFileMode.None);

        Searched(new GitFolderLimits()).Settings.Single(file => file.Path == config).Content.ShouldBe("[core]\n\trepositoryformatversion = 0\n");
    }

    [Theory]
    [InlineData("../plain")]
    [InlineData("../gone")]
    public async Task A_git_file_that_names_no_folder_protects_only_itself(string named)
    {
        Directory.CreateDirectory(Path.Combine(_rig.Work, "sub"));
        await File.WriteAllTextAsync(Path.Combine(_rig.Work, "plain"), "x", TestContext.Current.CancellationToken);
        await File.WriteAllTextAsync(Path.Combine(_rig.Work, "sub", ".git"), $"gitdir: {named}\n", TestContext.Current.CancellationToken);

        (await _rig.ShAsync("echo y > plain; cat plain; echo x > gone; cat gone; echo x > sub/.git && echo WROTE; echo end")).Kept
            .ShouldEndWith("Read-only file system\nend\n");
        (await File.ReadAllTextAsync(Path.Combine(_rig.Work, "plain"), TestContext.Current.CancellationToken)).ShouldBe("y\n");
    }

    [Fact]
    public void More_settings_than_there_may_be_mounts_refuse_the_command()
    {
        Repository("one");

        Should.Throw<SandboxStartException>(() => Searched(new GitFolderLimits { MostMounts = 1 })).Reason.ShouldBe(SandboxReasons.TooManyGitFolders);
        Searched(new GitFolderLimits { MostMounts = 2 }).Settings.Count.ShouldBe(2);
    }

    [Theory]
    [InlineData(5, null)]
    [InlineData(4, SandboxReasons.TooManyGitFolders)]
    public async Task More_mounts_for_git_in_all_than_there_may_be_refuse_the_command(int most, string? reason)
    {
        // in/one's .git and the two folders above it, its settings and those of the rig's own.
        Repository("in/one");
        CommandRunner runner = new(
            new LinuxCommandSandbox(NullLogger<LinuxCommandSandbox>.Instance, TestRunner.Sources(HostSocketSources.System)) { GitLimits = new GitFolderLimits { MostMounts = most } }, NullLogger.Instance);

        (await runner.RunAsync(_rig.Policy, "echo ran", _rig.Work, TimeSpan.FromSeconds(60), live: null, TestContext.Current.CancellationToken)).SandboxFailure.ShouldBe(reason);
    }

    private GitFolderSearch Searched(GitFolderLimits limits)
    {
        GitFolderSearch search = new(_rig.Work, [], [], [], limits);
        SocketWalk.Walk([_rig.Work], git: search);
        return search;
    }

    [Theory]
    [InlineData("deep/sub/.git")]
    [InlineData("deep")]
    public void A_folder_that_is_a_link_by_the_time_it_is_held_refuses_the_command(string swapped)
    {
        string git = Path.Combine(Repository("deep/sub"), ".git");
        string place = Path.Combine(_rig.Work, swapped);
        Directory.Move(place, Path.Combine(_rig.Root, "moved"));
        Directory.CreateSymbolicLink(place, Path.Combine(_rig.Root, "moved"));

        SandboxStartException refusal = Should.Throw<SandboxStartException>(() => HeldGitFolders.Open(_rig.Work, [git]));

        (refusal.Reason, refusal.HeldBy).ShouldBe((SandboxReasons.GitFolderUnsafe, swapped));
    }

    [Fact]
    public void A_git_folder_gone_by_the_time_it_is_held_is_left_out()
    {
        using HeldGitFolders held = HeldGitFolders.Open(_rig.Work, [Path.Combine(_rig.Work, "gone", ".git"), Path.Combine(_rig.Work, ".git")]);

        held.Folders.ShouldBe([Path.Combine(_rig.Work, ".git")]);
    }

    [Fact]
    public async Task A_folder_above_a_repository_swapped_for_a_link_as_the_command_starts_is_not_followed()
    {
        Repository("deep/sub");
        string deep = Path.Combine(_rig.Work, "deep");
        string secret = Path.Combine(_rig.Data, "secret");
        Directory.CreateDirectory(Path.Combine(secret, "sub", ".git"));
        await File.WriteAllTextAsync(Path.Combine(secret, "s"), "canary\n", TestContext.Current.CancellationToken);
        CommandRunner runner = Runner(byDescriptor: true, () =>
        {
            if (!Directory.Exists(Path.Combine(_rig.Root, "moved")))
            {
                Directory.Move(deep, Path.Combine(_rig.Root, "moved"));
                Directory.CreateSymbolicLink(deep, secret);
            }
        });

        CommandResult result = await runner.RunAsync(_rig.Policy, "cat deep/s; echo x > deep/new", _rig.Work, TimeSpan.FromSeconds(60), live: null, TestContext.Current.CancellationToken);

        result.Kept.ShouldNotContain("canary");
        File.Exists(Path.Combine(secret, "new")).ShouldBeFalse();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_command_is_given_none_of_the_descriptors_its_git_folders_are_mounted_from(bool byDescriptor)
    {
        Repository("deep/sub");
        CommandRunner runner = Runner(byDescriptor, () => { });

        CommandResult result = await runner.RunAsync(
            _rig.Policy, "ls -l /proc/self/fd /proc/1/fd /proc/$PPID/fd 2>/dev/null | grep -c deep; echo x > deep/sub/.git/x || echo refused", _rig.Work, TimeSpan.FromSeconds(60), live: null, TestContext.Current.CancellationToken);

        result.Kept.ShouldStartWith("0\n");
        result.Kept.ShouldEndWith("refused\n");
    }

    [Fact]
    public async Task A_run_with_the_network_has_the_same_read_only_git_folders_and_filtered_settings()
    {
        Assert.SkipUnless(SandboxRig.BuiltAppWrapper.Value is not null, "The app head is not built.");
        Repository("sub");
        SandboxPolicy policy = Checkout(_rig.Work) with { Network = true };

        CommandResult result = await RunAsync(policy, "grep -rs " + Token + " .; echo x > sub/.git/x && echo WROTE; echo end");

        result.SandboxFailure.ShouldBeNull();
        result.Kept.ShouldEndWith("end\n");
        result.Kept.ShouldNotContain(Token);
        result.Kept.ShouldNotContain("WROTE");
    }

    [Fact]
    public async Task A_repository_in_a_folder_hidden_inside_the_working_folder_stays_hidden()
    {
        // Saffron's own data folder inside the project: its snapshot stores are bare repositories.
        SandboxPolicy policy = CommandPolicy.For(_rig.Root, [], Home, _rig.Data, null, null);

        CommandResult result = await RunAsync(policy, "ls -A data; echo x > work/.git/x && echo WROTE; echo end");

        result.Kept.ShouldEndWith("end\n");
        result.Kept.ShouldNotContain("snapshots");
        result.Kept.ShouldNotContain("WROTE");
    }

    [Fact]
    public void More_git_folders_than_can_be_protected_refuse_the_command()
    {
        Repository("one");
        Repository("two");

        Should.Throw<SandboxStartException>(() => Found(most: 2)).Reason.ShouldBe(SandboxReasons.TooManyGitFolders);
        Found(most: 3).ShouldBe([Path.Combine(_rig.Work, ".git"), Path.Combine(_rig.Work, "one", ".git"), Path.Combine(_rig.Work, "two", ".git")]);
    }

    private IReadOnlyList<string> Found(int most)
    {
        GitFolderSearch search = new(_rig.Work, [], [], [], new GitFolderLimits { MostFolders = most });
        SocketWalk.Walk([_rig.Work], git: search);
        return search.Folders();
    }

    [Fact]
    public async Task A_real_submodule_is_read_only_and_its_settings_are_filtered()
    {
        string source = Path.Combine(_rig.Root, "source");
        Directory.CreateDirectory(source);
        SandboxRig.Git(source, "init", "-q");
        SandboxRig.Git(source, "-c", "user.name=p", "-c", "user.email=p@invalid", "commit", "-q", "--allow-empty", "-m", "first");
        SandboxRig.Git(_rig.Work, "-c", "protocol.file.allow=always", "submodule", "--quiet", "add", source, "mod");
        SandboxRig.Git(Path.Combine(_rig.Work, "mod"), "remote", "set-url", "origin", $"https://probe:{Token}@example.invalid/r.git");

        CommandResult result = await RunAsync(
            Checkout(_rig.Work), "git status --short; git submodule status; grep -rs " + Token + " .; " + OwnGit + "cd mod; git status --short; git log --format=%s; echo x > .git && echo WROTE; git config a.b c && echo SET; echo end");

        result.Kept.ShouldContain("A  mod\n ");
        result.Kept.ShouldContain(" mod (heads/");
        result.Kept.ShouldContain("first\n");
        result.Kept.ShouldEndWith("end\n");
        result.Kept.ShouldNotContain(Token);
        result.Kept.ShouldNotContain("WROTE");
        result.Kept.ShouldNotContain("SET");
    }

    // --- Point 11: a repository whose references are kept outside its git folder

    public enum Placed
    {
        Plain,
        Bare,
        ThroughALinkedConfig,
        AsASubmodule,
        TheWorkingFoldersOwn,
    }

    [Theory]
    [InlineData(Placed.Plain, "sub/.git/config")]
    [InlineData(Placed.Bare, "sub.git/config")]
    [InlineData(Placed.ThroughALinkedConfig, "sub/.git/config")]
    [InlineData(Placed.AsASubmodule, "kept/sub-git/config")]
    [InlineData(Placed.TheWorkingFoldersOwn, null)]
    public async Task A_repository_that_keeps_its_references_elsewhere_refuses_the_command_and_is_named(Placed placed, string? named)
    {
        string kept = Path.Combine(_rig.Work, "kept");
        Directory.CreateDirectory(kept);
        string config = Path.Combine(_rig.Work, named ?? ".git/config");
        switch (placed)
        {
            case Placed.Bare:
                SandboxRig.Git(_rig.Work, "init", "-q", "--bare", "sub.git");
                break;
            case Placed.AsASubmodule:
                SandboxRig.Git(_rig.Work, "init", "-q", "--separate-git-dir", Path.Combine(kept, "sub-git"), Path.Combine(_rig.Work, "sub"));
                break;
            case Placed.TheWorkingFoldersOwn:
                break;
            default:
                Repository("sub");
                break;
        }

        if (placed == Placed.ThroughALinkedConfig)
        {
            File.Move(config, Path.Combine(kept, "settings"));
            File.CreateSymbolicLink(config, Path.Combine(kept, "settings"));
        }

        // Written by hand, as an older git makes no such repository. Relative, and so in the working folder, where a command could write.
        await File.AppendAllTextAsync(config, "[extensions]\n\trefStorage = files://../kept\n", TestContext.Current.CancellationToken);

        CommandResult result = await RunAsync(placed == Placed.TheWorkingFoldersOwn ? Checkout(_rig.Work) : _rig.Policy, "echo RAN > ran");

        result.SandboxFailure.ShouldBe(SandboxReasons.ReferencesElsewhere);
        result.HeldBy.ShouldBe(named);
        File.Exists(Path.Combine(_rig.Work, "ran")).ShouldBeFalse();
    }

    [Theory]
    [InlineData((1024 * 1024) + 1, true, SandboxReasons.GitFolderUnsafe)]
    [InlineData(1024 * 1024, true, null)]
    [InlineData((1024 * 1024) + 1, false, SandboxReasons.GitFolderUnsafe)]
    public async Task Settings_too_large_to_look_through_refuse_the_command_through_a_link_too(int length, bool linked, string? refusal)
    {
        string config = Path.Combine(Repository("sub"), ".git", "config");
        string file = linked ? Path.Combine(_rig.Work, "settings") : config;
        if (linked)
        {
            File.Move(config, file);
            File.CreateSymbolicLink(config, file);
        }

        await File.AppendAllTextAsync(file, new string('#', length - (int)new FileInfo(file).Length), TestContext.Current.CancellationToken);

        CommandResult result = await _rig.ShAsync("echo ran");

        (result.SandboxFailure, result.HeldBy).ShouldBe((refusal, refusal is null ? null : "sub/.git/config"));
    }

    [Fact]
    public async Task Reftables_in_their_repositorys_own_folder_refuse_nothing_and_are_read_only()
    {
        string sub = Repository("sub", "--ref-format=reftable");
        SandboxRig.Git(sub, "worktree", "add", "-q", Path.Combine(_rig.Work, "linked"), "-b", "probe");

        CommandResult result = await _rig.ShAsync(
            OwnGit + "for r in sub linked; do cd $r; git log --format=%s; git branch gone && echo BRANCHED; cd ..; done; touch sub/.git/reftable/x && echo WROTE; echo end");

        result.Kept.ShouldStartWith("first\n");
        result.Kept.Split('\n').Count(line => line == "first").ShouldBe(2);
        result.Kept.ShouldEndWith("end\n");
        result.Kept.ShouldNotContain("BRANCHED");
        result.Kept.ShouldNotContain("WROTE");
    }

    // --- M-1: the repository's own settings, in a My checkout and in a subfolder of a repository

    [Fact]
    public async Task A_my_checkout_command_cannot_read_a_token_in_a_remotes_address_and_its_git_still_works()
    {
        SandboxRig.Git(_rig.Work, "remote", "add", "origin", $"https://probe:{Token}@example.invalid/r.git");

        CommandResult result = await RunAsync(Checkout(_rig.Work), Reading);

        result.Kept.ShouldNotContain(Token);
        result.Kept.ShouldNotContain("example.invalid");
        result.Kept.ShouldContain("status\n M hello.txt\nlog\n");
        result.Kept.ShouldContain(" init\ndiff\n hello.txt | 1 +");
    }

    [Theory]
    [InlineData(false, "main")]
    [InlineData(false, "wt")]
    [InlineData(false, "other")]
    [InlineData(true, "main")]
    public async Task A_worktree_threads_command_cannot_read_a_token_in_the_settings_of_a_submodule(bool hiddenHome, string madeIn)
    {
        // Submodules named by relative addresses, one inside the other, take the superproject's address, token and all. The
        // addresses lead nowhere: the clones come from beside, as the user's own settings for this run say.
        string remotes = Path.Combine(_rig.Root, "remotes");
        foreach ((string name, string? inner) in ((string, string?)[])[("inner", null), ("mod", "inner"), ("super", "mod")])
        {
            string folder = Path.Combine(remotes, name + ".git");
            Directory.CreateDirectory(folder);
            SandboxRig.Git(folder, "init", "-q", "-b", "main");
            await File.WriteAllTextAsync(Path.Combine(folder, "a.txt"), "a\n", TestContext.Current.CancellationToken);
            if (inner is not null)
            {
                SandboxRig.Git(folder, "-c", "protocol.file.allow=always", "clone", "-q", Path.Combine(remotes, inner + ".git"), inner);
                await File.WriteAllTextAsync(Path.Combine(folder, ".gitmodules"), $"[submodule \"{inner}\"]\n\tpath = {inner}\n\turl = ../{inner}.git\n", TestContext.Current.CancellationToken);
            }

            SandboxRig.Git(folder, "-c", "advice.addEmbeddedRepo=false", "add", ".");
            SandboxRig.Git(folder, "-c", "user.name=p", "-c", "user.email=p@invalid", "commit", "-qm", "first");
        }

        string home = hiddenHome ? Path.Combine(_rig.Root, "home") : Home;
        string main = Path.Combine(hiddenHome ? home : _rig.Root, "main");
        string tree = Path.Combine(_rig.Root, "wt");
        string address = $"https://probe:{Token}@example.invalid/";
        string[] beside = ["-c", $"url.{remotes}/.insteadOf={address}", "-c", "protocol.file.allow=always"];
        Directory.CreateDirectory(Path.GetDirectoryName(main)!);
        SandboxRig.Git(_rig.Root, [.. beside, "clone", "-q", address + "super.git", main]);
        SandboxRig.Git(main, "worktree", "add", "-q", tree, "-b", "probe");
        SandboxRig.Git(main, "worktree", "add", "-q", Path.Combine(_rig.Root, "other"), "-b", "other");
        SandboxRig.Git(madeIn == "main" ? main : Path.Combine(_rig.Root, madeIn), [.. beside, "submodule", "--quiet", "update", "--init", "--recursive"]);
        string common = Path.Combine(main, ".git");
        string git = Path.Combine(common, "worktrees", "wt");
        string modules = Path.Combine(madeIn == "main" ? common : Path.Combine(common, "worktrees", madeIn), "modules", "mod");
        foreach (string settings in (string[])[modules, Path.Combine(modules, "modules", "inner")])
        {
            File.ReadAllText(Path.Combine(settings, "config")).ShouldContain(Token);
        }

        SandboxPolicy policy = CommandPolicy.HidingRepositoryConfig(CommandPolicy.For(tree, [git, common, Path.Combine(tree, ".git")], home, _rig.Data, git, tree), common);

        CommandResult result = await RunAsync(
            policy, $"grep -rs {Token} {common}; {OwnGit} git --git-dir={modules} --work-tree=/tmp log --format=%s; git --git-dir={modules}/modules/inner --work-tree=/tmp log --format=%s; echo end");

        result.Kept.ShouldBe("first\nfirst\nend\n");
    }

    [Fact]
    public async Task A_subfolder_projects_command_cannot_read_its_repositorys_settings_and_its_git_still_works()
    {
        SandboxRig.Git(_rig.Work, "remote", "add", "origin", $"https://probe:{Token}@example.invalid/r.git");
        Repository("beside");
        string project = Path.Combine(_rig.Work, "project");
        Directory.CreateDirectory(project);
        await File.WriteAllTextAsync(Path.Combine(project, "own.txt"), "own\n", TestContext.Current.CancellationToken);
        SandboxRig.Git(_rig.Work, "add", "project");

        CommandResult result = await RunAsync(Checkout(project), "grep -rs " + Token + " ..; git remote -v; echo changed >> own.txt; git status --short; git log --format=%s; git diff --stat");

        result.Kept.ShouldNotContain(Token);
        result.Kept.ShouldContain("AM own.txt\n");
        result.Kept.ShouldContain("init\n");
        result.Kept.ShouldContain("own.txt | 1 +");
    }

    [Fact]
    public async Task A_nested_repositorys_token_cannot_be_read_and_its_git_still_works()
    {
        Repository("sub");
        string config = File.ReadAllText(Path.Combine(_rig.Work, "sub", ".git", "config"));

        CommandResult result = await _rig.ShAsync("grep -rs " + Token + " .; " + OwnGit + "cd sub; git remote -v; echo b >> a.txt; git status --short; git log --format=%s; git diff --stat");

        result.Kept.ShouldBe(" M a.txt\nfirst\n a.txt | 1 +\n 1 file changed, 1 insertion(+)\n");
        File.ReadAllText(Path.Combine(_rig.Work, "sub", ".git", "config")).ShouldBe(config);
    }

    [Fact]
    public async Task A_repository_with_a_sparse_checkout_still_reads_as_clean()
    {
        Directory.CreateDirectory(Path.Combine(_rig.Work, "in"));
        Directory.CreateDirectory(Path.Combine(_rig.Work, "out"));
        await File.WriteAllTextAsync(Path.Combine(_rig.Work, "in", "a"), "a\n", TestContext.Current.CancellationToken);
        await File.WriteAllTextAsync(Path.Combine(_rig.Work, "out", "b"), "b\n", TestContext.Current.CancellationToken);
        SandboxRig.Git(_rig.Work, "add", ".");
        SandboxRig.Git(_rig.Work, "-c", "user.name=p", "-c", "user.email=p@invalid", "commit", "-qm", "both");
        SandboxRig.Git(_rig.Work, "sparse-checkout", "set", "--cone", "--sparse-index", "in");
        Directory.Exists(Path.Combine(_rig.Work, "out")).ShouldBeFalse();

        CommandResult result = await RunAsync(Checkout(_rig.Work), "git status --short; git diff --stat; git log --format=%s -1; echo end");

        result.Kept.ShouldBe("both\nend\n");
    }

    private const string Reading =
        "cat .git/config ../.git/config 2>/dev/null; git config --list --show-origin; git remote -v; grep -rs " + Token + " . ..; "
        + "echo changed >> hello.txt; echo status; git status --short; echo log; git log --oneline -1; echo diff; git diff --stat";

    /// <summary>As the engine builds a My checkout thread's policy.</summary>
    private SandboxPolicy Checkout(string project)
    {
        string git = Path.Combine(_rig.Work, ".git");
        return CommandPolicy.HidingRepositoryConfig(CommandPolicy.For(project, [git], Home, _rig.Data, git, _rig.Work), git);
    }

    private static string Home => Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

    private static CommandRunner Runner(bool byDescriptor, Action held) =>
        new(
            new LinuxCommandSandbox(NullLogger<LinuxCommandSandbox>.Instance, TestRunner.Sources(HostSocketSources.System)) { BindsDescriptors = byDescriptor, GitFoldersHeld = held },
            NullLogger.Instance);
}
