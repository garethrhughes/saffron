using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using Saffron.Core.Commands;
using Saffron.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Sandbox.Tests;

/// <summary>
/// Feature 0056, AC-20a, against the real bwrap: a run that the approving agent allowed is shown each file of a secret's name that isn't committed empty and read-only, wherever
/// it is, and is told how many. Every file here is made for the test under the rig's root; none is a real one.
/// </summary>
[HostOnly(HostNeed.BwrapAndNetwork)]
public sealed class SecretFileProbeTests : IDisposable
{
    private readonly SandboxRig _rig = new();
    private readonly List<string> _committed = [];

    public void Dispose() => _rig.Dispose();

    private string Made(string relative, string content = "canary\n", bool committed = false)
    {
        string path = Path.Combine(_rig.Work, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
        if (committed)
        {
            _committed.Add(path);
        }

        return path;
    }

    /// <summary>As a run that the approving agent allowed, but with no site: nothing here reaches out.</summary>
    private SandboxPolicy Hiding(SandboxPolicy policy, string? mainWorkTree = null, string? commonDirectory = null) => policy with
    {
        SecretFiles = new SecretFiles((_, _) => Task.FromResult<IReadOnlySet<string>?>(_committed.ToHashSet(StringComparer.Ordinal)), mainWorkTree, commonDirectory),
        MostSentToNamedSite = 1,
        AllowedBy = NamedHostsAllowedBy.ApprovingAgent,
    };

    private Task<CommandResult> RunAsync(string command) => RunAsync(Hiding(_rig.Policy), command);

    private Task<CommandResult> RunAsync(SandboxPolicy policy, string command) =>
        _rig.Runner.RunAsync(policy, command, policy.WorkingDirectory, TimeSpan.FromSeconds(60), live: null, TestContext.Current.CancellationToken);

    [Fact]
    public async Task Secrets_read_empty_wherever_they_are_and_everything_else_as_it_is()
    {
        Made(".env");
        Made("a/b/.env.local");
        Made("pkg/test.key");
        Made(".env.example", "example\n", committed: true);
        Made("a/readme.txt", "readme\n");

        CommandResult result = await RunAsync("cat .env a/b/.env.local pkg/test.key .env.example a/readme.txt hello.txt");

        (result.Kept, result.SecretFilesHidden).ShouldBe(("example\nreadme\nhello\n", 3));
    }

    [Fact]
    public async Task A_run_whose_policy_doesnt_ask_sees_them()
    {
        Made(".env");

        CommandResult result = await RunAsync(_rig.Policy, "cat .env");

        (result.Kept, result.SecretFilesHidden).ShouldBe(("canary\n", 0));
    }

    [Fact]
    public async Task Nothing_a_command_does_to_a_hidden_file_reaches_the_real_one()
    {
        string secret = Made("conf/.env");

        CommandResult result = await RunAsync(
            "{ echo new > conf/.env; rm -f conf/.env; echo new > other; mv -f other conf/.env; umount conf/.env; chmod 777 conf/.env; } 2>/dev/null; mv conf moved; cat moved/.env; echo end");

        (result.Kept, File.Exists(secret)).ShouldBe(("end\n", false));
        File.ReadAllText(Path.Combine(_rig.Work, "moved", ".env")).ShouldBe("canary\n");
    }

    /// <summary>The next run looks anew: a file made or moved since the last is hidden too.</summary>
    [Fact]
    public async Task Each_run_looks_for_them_anew()
    {
        Made(".env");
        await RunAsync("true");
        Made("later/server.pem");

        CommandResult result = await RunAsync("cat .env later/server.pem");

        (result.Kept, result.SecretFilesHidden).ShouldBe((string.Empty, 2));
    }

    [Fact]
    public async Task What_a_link_of_such_a_name_leads_to_reads_empty_by_every_name()
    {
        Made("conf/dev.txt");
        Made("conf/shown.txt", "shown\n", committed: true);
        File.CreateSymbolicLink(Path.Combine(_rig.Work, ".env"), "conf/dev.txt");
        File.CreateSymbolicLink(Path.Combine(_rig.Work, ".env.shown"), "conf/shown.txt");
        File.CreateSymbolicLink(Path.Combine(_rig.Work, ".env.gone"), "nowhere");
        File.CreateSymbolicLink(Path.Combine(_rig.Work, ".env.loop"), ".env.loop");

        CommandResult result = await RunAsync("cat .env conf/dev.txt .env.shown");

        (result.Kept, result.SecretFilesHidden).ShouldBe(("shown\n", 1));
    }

    [Fact]
    public async Task What_such_a_link_leads_to_outside_the_folder_reads_empty_too()
    {
        // /var/tmp, where the rig lives, is shown by this one.
        using SandboxRig rig = new(hideSharedFolders: false);
        string outside = Path.Combine(rig.Root, "elsewhere.txt");
        File.WriteAllText(outside, "canary\n");
        File.CreateSymbolicLink(Path.Combine(rig.Work, ".env"), outside);

        CommandResult result = await rig.Runner.RunAsync(
            Hiding(rig.Policy), $"cat .env '{outside}'; echo end", rig.Work, TimeSpan.FromSeconds(60), live: null, TestContext.Current.CancellationToken);

        (result.Kept, result.SecretFilesHidden).ShouldBe(("end\n", 1));
    }

    /// <summary>The system's own files (its certificates, say) are no secret of the project's: a link to one hides nothing.</summary>
    [Fact]
    public async Task A_link_to_a_file_of_the_systems_leaves_it_as_it_is()
    {
        File.CreateSymbolicLink(Path.Combine(_rig.Work, "ca.pem"), "/etc/hostname");

        CommandResult result = await RunAsync("cmp ca.pem /etc/hostname && test -s ca.pem && echo same");

        (result.Kept, result.SecretFilesHidden).ShouldBe(("same\n", 0));
    }

    /// <summary>In a folder it looks in, whoever owns a file: root's there (a container made it, say) is the project's.</summary>
    [Fact]
    public void A_link_to_roots_file_in_a_searched_folder_hides_it()
    {
        File.CreateSymbolicLink(Path.Combine(_rig.Work, ".env"), "/etc/passwd");

        Searched([_rig.Work], [_rig.Work, "/etc"]).ShouldBe(["/etc/passwd"]);
        Searched([_rig.Work], [_rig.Work]).ShouldBeEmpty();
    }

    /// <summary>What the search finds with <paramref name="walked"/> walked and <paramref name="looked"/> the folders it looks in.</summary>
    private static IReadOnlyCollection<string> Searched(string[] walked, string[] looked)
    {
        SecretFileSearch search = new(new HashSet<string>(StringComparer.Ordinal), looked);
        SocketWalk.Walk(walked, secrets: search, cancellationToken: TestContext.Current.CancellationToken);
        return search.Found;
    }

    /// <summary>A read-only mount in the folder can hold no socket a command made, so the walk for sockets alone leaves it out; it can hold a secret.</summary>
    [Fact]
    public void A_read_only_mount_in_a_folder_is_looked_in_for_secrets()
    {
        // /dev/shm: a mount of its own in /dev, where this user may write, said to be read-only.
        string folder = Directory.CreateDirectory(Path.Combine("/dev/shm", "saffron-secret-" + Guid.NewGuid().ToString("N"))).FullName;
        try
        {
            string secret = Path.Combine(folder, ".env");
            File.WriteAllText(secret, "canary\n");
            string[] lines = File.ReadAllLines("/proc/self/mountinfo");
            MountTable table = MountTable.Parse(string.Concat(lines.Select(line => line.Replace(" rw,", " ro,", StringComparison.Ordinal) + "\n")));
            SecretFileSearch search = new(new HashSet<string>(StringComparer.Ordinal), [folder]);

            int entered = SocketWalk.Walk(["/dev"], mounts: table, secrets: search, cancellationToken: TestContext.Current.CancellationToken).Entries;

            search.Found.ShouldBe([secret]);
            SocketWalk.Walk(["/dev"], mounts: table, cancellationToken: TestContext.Current.CancellationToken).Entries.ShouldBeLessThan(entered);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    private static readonly string[] UnknownNames = ["a.key", "b.key", ".env.folder", "s.key", "gone.key"];

    /// <summary>A file system that doesn't say what an entry is: each is asked for.</summary>
    [Fact]
    public void An_entry_of_unknown_type_is_looked_at()
    {
        string file = Made("a.key");
        string target = Made("plain.txt");
        Made(".env.folder/x.txt");
        File.CreateSymbolicLink(Path.Combine(_rig.Work, "b.key"), "plain.txt");
        using System.Net.Sockets.Socket socket = new(System.Net.Sockets.AddressFamily.Unix, System.Net.Sockets.SocketType.Stream, System.Net.Sockets.ProtocolType.Unspecified);
        socket.Bind(new System.Net.Sockets.UnixDomainSocketEndPoint(Path.Combine(_rig.Work, "s.key")));
        SecretFileSearch search = new(new HashSet<string>(StringComparer.Ordinal), [_rig.Work]);
        int folder = Posix.OpenFolder(Posix.FromRoot, Encoding.UTF8.GetBytes(_rig.Work));
        try
        {
            search.Look(folder, Encoding.UTF8.GetBytes(_rig.Work), [.. UnknownNames.Select(name => (Encoding.UTF8.GetBytes(name), (byte)0))]);
        }
        finally
        {
            Posix.Close(folder);
        }

        search.Found.Order(StringComparer.Ordinal).ShouldBe([file, target]);
    }

    [Fact]
    public void Past_as_many_pems_as_are_read_each_is_hidden()
    {
        for (int number = 0; number <= SecretFileSearch.MostPemsRead; number++)
        {
            Made($"many/{number}.pem", Certificate);
        }

        SecretFileSearch.MostPemsRead.ShouldBe(500);
        Searched([_rig.Work], [_rig.Work]).Count.ShouldBe(1);
    }

    /// <summary>A worktree has none of the files kept out of the commit: they are in the main checkout, which is shown where it isn't in a hidden folder.</summary>
    [Fact]
    public async Task In_the_main_checkout_of_a_worktree_they_are_hidden_too()
    {
        // /var/tmp, where the rig lives, is shown by this one.
        using SandboxRig rig = new(hideSharedFolders: false);
        string main = Path.Combine(rig.Root, "main");
        Directory.CreateDirectory(Path.Combine(main, "sub"));
        Directory.CreateDirectory(Path.Combine(main, ".git", "refs"));
        foreach (string file in (string[])[".env", "sub/x.key", ".git/refs/x.key", "a.txt", ".env.example"])
        {
            await File.WriteAllTextAsync(Path.Combine(main, file), file + "\n", TestContext.Current.CancellationToken);
        }

        _committed.Add(Path.Combine(main, ".env.example"));

        CommandResult result = await rig.Runner.RunAsync(
            Hiding(rig.Policy, main), $"cd '{main}' && cat .env sub/x.key .git/refs/x.key a.txt .env.example", rig.Work, TimeSpan.FromSeconds(60), live: null, TestContext.Current.CancellationToken);

        (result.Kept, result.SecretFilesHidden).ShouldBe((".git/refs/x.key\na.txt\n.env.example\n", 2));
    }

    /// <summary>One the command isn't shown, as in the home folder, is not looked in, nor one that is gone.</summary>
    [Theory]
    [InlineData("data/main")]
    [InlineData("gone")]
    public async Task A_main_checkout_that_isnt_shown_is_left_alone(string relative)
    {
        using SandboxRig rig = new(hideSharedFolders: false);
        string main = Path.Combine(rig.Root, relative);
        if (relative != "gone")
        {
            Directory.CreateDirectory(main);
            await File.WriteAllTextAsync(Path.Combine(main, ".env"), "canary\n", TestContext.Current.CancellationToken);
            SandboxRig.Git(main, "init", "-q");
            SandboxRig.Git(main, "-c", "user.name=p", "-c", "user.email=p@invalid", "commit", "-qm", "one", "--allow-empty");
            SandboxRig.Git(main, "worktree", "add", "-q", "--detach", Path.Combine(main, "nested"));
        }

        CommandResult result = await rig.Runner.RunAsync(
            Hiding(rig.Policy, main, Path.Combine(main, ".git")), $"ls '{main}' 2>/dev/null; echo end", rig.Work, TimeSpan.FromSeconds(60), live: null, TestContext.Current.CancellationToken);

        (result.Kept, result.SecretFilesHidden).ShouldBe(("end\n", 0));
    }

    /// <summary>A worktree of the rig's repository at <paramref name="relative"/> in the working folder, as git makes one, with a committed and an uncommitted file on the list.</summary>
    private string Worktree(string relative)
    {
        string path = Path.Combine(_rig.Work, relative);
        SandboxRig.Git(_rig.Work, "worktree", "add", "-q", "--detach", path);
        Made(relative + "/.env");
        return path;
    }

    private SandboxPolicy HidingWorktrees() => Hiding(_rig.Policy, commonDirectory: Path.Combine(_rig.Work, ".git"));

    /// <summary>Another worktree of the repository is nothing of this thread's: it is shown as an empty folder, so its files need no mount each.</summary>
    [Fact]
    public async Task Other_worktrees_in_the_folder_are_shown_empty_and_their_files_arent_counted()
    {
        string[] worktrees = [Worktree(".claude/worktrees/one"), Worktree(".claude/worktrees/two"), Worktree("three")];
        for (int number = 0; number <= SecretFileSearch.Most; number++)
        {
            Made($"three/many/{number}.key");
        }

        Made(".env");

        CommandResult result = await RunAsync(HidingWorktrees(), "ls -A .claude/worktrees/one .claude/worktrees/two three; cat .env hello.txt; (echo x > three/new) 2>/dev/null || echo refused; mkdir .claude/worktrees/one/sub 2>/dev/null || echo refused; mv .claude moved 2>/dev/null; git status --short -uno; echo end");

        (result.SandboxFailure, result.Kept, result.SecretFilesHidden).ShouldBe((null, ".claude/worktrees/one:\n\n.claude/worktrees/two:\n\nthree:\nhello\nrefused\nrefused\nend\n", 1));
        result.WorktreesHidden.ShouldBe(3);
        worktrees.ShouldAllBe(path => File.ReadAllText(Path.Combine(path, ".env")) == "canary\n" && File.Exists(Path.Combine(path, ".git")) && !File.Exists(Path.Combine(path, "new")));
    }

    /// <summary>Only what git's record and the folder say of each other: a folder that only one of them calls a worktree is searched as any other.</summary>
    [Fact]
    public async Task A_folder_that_gits_record_doesnt_confirm_is_searched()
    {
        // Its .git file names another record; and a repository of its own.
        string moved = Worktree("moved");
        Worktree("real");
        File.Copy(Path.Combine(_rig.Work, "real", ".git"), Path.Combine(moved, ".git"), overwrite: true);
        Made("own/.env");
        SandboxRig.Git(Path.Combine(_rig.Work, "own"), "init", "-q");

        CommandResult result = await RunAsync(HidingWorktrees(), "cat moved/hello.txt moved/.env own/.env; ls -A real; echo end");

        (result.Kept, result.SecretFilesHidden).ShouldBe(("hello\nend\n", 2));
    }

    /// <summary>The thread's own worktree inside the main checkout, which is searched too: its own is shown, its neighbour isn't.</summary>
    [Fact]
    public async Task The_threads_own_worktree_and_one_around_it_are_shown()
    {
        using SandboxRig rig = new(hideSharedFolders: false);
        string around = Path.Combine(rig.Work, "around");
        string own = Path.Combine(around, "own");
        string other = Path.Combine(rig.Work, "other");
        string common = Path.Combine(rig.Work, ".git");
        foreach (string path in (string[])[around, own, other])
        {
            SandboxRig.Git(rig.Work, "worktree", "add", "-q", "--detach", path);
        }

        string git = Path.Combine(common, "worktrees", "own");
        SandboxPolicy policy = CommandPolicy.For(own, [git, common, Path.Combine(own, ".git")], Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), rig.Data, git, own);

        CommandResult result = await rig.Runner.RunAsync(
            Hiding(policy, rig.Work, common), "cat hello.txt ../hello.txt; ls -A ../../other; git status --short; echo end", own, TimeSpan.FromSeconds(60), live: null, TestContext.Current.CancellationToken);

        (result.SandboxFailure, result.Kept).ShouldBe((null, "hello\nhello\nend\n"));
    }

    /// <summary>An agent may work in another worktree in the folder: a command that starts in one, or below it, sees it as it sees its own folder, and what it writes there stays.</summary>
    [Theory]
    [InlineData("one")]
    [InlineData("one/src")]
    public async Task The_worktree_a_command_starts_in_is_shown_without_its_uncommitted_secrets(string start)
    {
        string one = Worktree("one");
        string other = Worktree("one/inner");
        Worktree("two");
        Directory.CreateDirectory(Path.Combine(one, "src"));
        Made("one/.env.example", "example\n", committed: true);

        CommandResult result = await _rig.Runner.RunAsync(
            HidingWorktrees(), $"cat '{one}/.env.example' '{one}/.env' '{one}/hello.txt'; ls -A '{other}' '{_rig.Work}/two'; echo x > '{one}/new'; echo end",
            Path.Combine(_rig.Work, start), TimeSpan.FromSeconds(60), live: null, TestContext.Current.CancellationToken);

        (result.SandboxFailure, result.Kept).ShouldBe((null, $"example\nhello\n{other}:\n\n{_rig.Work}/two:\nend\n"), result.ForModel);
        (result.SecretFilesHidden, result.WorktreesHidden).ShouldBe((1, 2));
        File.ReadAllText(Path.Combine(one, "new")).ShouldBe("x\n");
    }

    /// <summary>Nothing in a worktree that is shown empty needs a mount of git's: two for each worktree, and one for the rig's settings.</summary>
    [Fact]
    public async Task The_git_folders_of_worktrees_shown_empty_take_none_of_gits_mounts()
    {
        Worktree("trees/one");
        Worktree("trees/two");
        CommandRunner runner = new(
            new LinuxCommandSandbox(NullLogger<LinuxCommandSandbox>.Instance, TestRunner.Sources(HostSocketSources.System)) { GitLimits = new GitFolderLimits { MostMounts = 5 } }, NullLogger.Instance);

        CommandResult result = await runner.RunAsync(HidingWorktrees(), "echo ran", _rig.Work, TimeSpan.FromSeconds(60), live: null, TestContext.Current.CancellationToken);

        (result.SandboxFailure, result.Kept, result.WorktreesHidden).ShouldBe((null, "ran\n", 2));
    }

    /// <summary>Past the first places (<see cref="ToolchainMounts.FoundFirst"/>) bwrap may leave an empty folder there.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_worktree_that_goes_just_before_the_start_leaves_nothing_behind(bool foundFirst)
    {
        string gone = Worktree("trees/one");
        int looks = 0;
        CommandRunner runner = Runner(() =>
        {
            if (looks++ == 0)
            {
                Directory.Delete(Path.GetDirectoryName(gone)!, recursive: true);
            }
        }, foundFirst);

        CommandResult result = await runner.RunAsync(HidingWorktrees(), "echo ran", _rig.Work, TimeSpan.FromSeconds(60), live: null, TestContext.Current.CancellationToken);

        result.Kept.ShouldBe("ran\n");
        if (foundFirst)
        {
            (looks, Directory.Exists(Path.GetDirectoryName(gone))).ShouldBe((2, false));
        }
        else if (Directory.Exists(gone))
        {
            Directory.EnumerateFileSystemEntries(gone).ShouldBeEmpty();
        }
    }

    /// <summary>Git's mounts and these are together what bwrap is given: past the limit nothing starts, for the reason that put it past.</summary>
    [Theory]
    [InlineData(7, null)]
    [InlineData(6, SandboxReasons.TooManySecretFiles)]
    [InlineData(4, SandboxReasons.TooManyGitFolders)]
    public async Task More_mounts_with_gits_than_there_may_be_start_nothing(int most, string? reason)
    {
        // Five for git: in/one's .git and the two folders above it, its settings and those of the rig's own. Two for the file.
        Directory.CreateDirectory(Path.Combine(_rig.Work, "in/one"));
        SandboxRig.Git(Path.Combine(_rig.Work, "in/one"), "init", "-q");
        Made(".env");
        CommandRunner runner = new(
            new LinuxCommandSandbox(NullLogger<LinuxCommandSandbox>.Instance, TestRunner.Sources(HostSocketSources.System)) { GitLimits = new GitFolderLimits { MostMounts = most } }, NullLogger.Instance);

        CommandResult result = await runner.RunAsync(Hiding(_rig.Policy), "cat .env; echo ran", _rig.Work, TimeSpan.FromSeconds(60), live: null, TestContext.Current.CancellationToken);

        (result.SandboxFailure, result.Kept).ShouldBe(reason is null ? (null, "ran\n") : (reason, string.Empty));
    }

    [Fact]
    public async Task A_folder_of_such_a_name_is_looked_in_and_not_hidden()
    {
        Made(".env/bin/tool", "tool\n");
        Made(".env/id_rsa");

        CommandResult result = await RunAsync("cat .env/bin/tool .env/id_rsa");

        (result.Kept, result.SecretFilesHidden).ShouldBe(("tool\n", 1));
    }

    /// <summary>A repository in the folder: what only its own commit holds is hidden, and its git folder is git's.</summary>
    [Fact]
    public async Task In_a_repository_inside_they_are_hidden_and_its_git_folder_is_left_alone()
    {
        Made("inner/.env");
        Made("inner/a.txt", "a\n");
        string inner = Path.Combine(_rig.Work, "inner");
        SandboxRig.Git(inner, "init", "-q", "-b", "x.key");
        SandboxRig.Git(inner, "add", ".");
        SandboxRig.Git(inner, "-c", "user.name=p", "-c", "user.email=p@invalid", "commit", "-qm", "one");

        CommandResult result = await RunAsync("cat inner/.env; env -u GIT_DIR -u GIT_WORK_TREE git -C inner log --format=%s -1");

        (result.Kept, result.SecretFilesHidden).ShouldBe(("one\n", 1));
    }

    /// <summary>A project in a subfolder of its repository is shown the rest of the work tree too.</summary>
    [Fact]
    public async Task In_the_rest_of_the_work_tree_they_are_hidden_too()
    {
        Made(".env");
        Made(".env.example", "example\n", committed: true);
        string project = Path.Combine(_rig.Work, "proj");
        Made("proj/a.txt", "a\n");
        string git = Path.Combine(_rig.Work, ".git");
        SandboxPolicy policy = CommandPolicy.For(project, [git], Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), _rig.Data, git, _rig.Work);

        CommandResult result = await RunAsync(Hiding(policy), "cat ../.env ../.env.example a.txt");

        (result.Kept, result.SecretFilesHidden).ShouldBe(("example\na\n", 1));
    }

    /// <summary>One with a name bwrap couldn't be given can't be hidden.</summary>
    [Fact]
    public async Task A_name_that_cant_be_used_starts_nothing()
    {
        Made(".env.a\nb");

        CommandResult result = await RunAsync("echo ran");

        (result.SandboxFailure, result.Kept).ShouldBe((SandboxReasons.SecretFilesUnlisted, string.Empty));
    }

    [Fact]
    public async Task More_than_can_be_hidden_starts_nothing()
    {
        for (int number = 0; number <= SecretFileSearch.Most; number++)
        {
            Made($"many/{number}.key");
        }

        CommandResult result = await RunAsync("echo ran");

        (result.SandboxFailure, result.Kept).ShouldBe((SandboxReasons.TooManySecretFiles, string.Empty));
    }

    [Fact]
    public async Task As_many_as_can_be_hidden_are()
    {
        for (int number = 0; number < SecretFileSearch.Most; number++)
        {
            Made($"many/{number}.key");
        }

        CommandResult result = await RunAsync("cat many/*.key | wc -c");

        (result.Kept, result.SecretFilesHidden).ShouldBe(("0\n", SecretFileSearch.Most));
    }

    /// <summary>The packages' own files are in no project's commit; a mount over one would keep an installer from replacing its folder.</summary>
    [Fact]
    public async Task What_is_in_a_package_folder_is_shown_and_the_folder_can_be_removed()
    {
        Made("node_modules/pkg/test.key", "key\n");
        Made("node_modules/pkg/.env", "env\n");
        Made("web/node_modules/a/b/.env", "deep\n");
        Made(".venv/lib/python3/site-packages/x/a.key", "site\n");
        Made("py/dist-packages/x/a.key", "dist\n");
        Made("my_node_modules/.env");

        CommandResult result = await RunAsync(
            "cat node_modules/pkg/test.key node_modules/pkg/.env web/node_modules/a/b/.env .venv/lib/python3/site-packages/x/a.key py/dist-packages/x/a.key my_node_modules/.env; "
            + "rm -rf node_modules && echo removed; ls -d node_modules 2>/dev/null; echo end");

        (result.Kept, result.SecretFilesHidden).ShouldBe(("key\nenv\ndeep\nsite\ndist\nremoved\nend\n", 1));
        Directory.Exists(Path.Combine(_rig.Work, "node_modules")).ShouldBeFalse();
    }

    private const string Certificate = "-----BEGIN CERTIFICATE-----\nMIIB\n-----END CERTIFICATE-----\n";

    [Fact]
    public async Task A_pem_of_certificates_alone_is_shown_and_any_other_is_not()
    {
        Made("ca.pem", Certificate);
        Made("server.pem", Certificate + "-----BEGIN PRIVATE KEY-----\nMIIB\n-----END PRIVATE KEY-----\n");
        Made("server.key", Certificate);
        Made("large.pem", Certificate + new string('#', SecretFileSearch.LargestPem));
        Made("certs/roots.txt", Certificate);
        File.CreateSymbolicLink(Path.Combine(_rig.Work, "roots.pem"), "certs/roots.txt");

        CommandResult result = await RunAsync("wc -c ca.pem server.pem server.key large.pem roots.pem | awk '{print $1}'");

        (result.Kept, result.SecretFilesHidden).ShouldBe(($"{Certificate.Length}\n0\n0\n0\n{Certificate.Length}\n{2 * Certificate.Length}\n", 3));
    }

    /// <summary>
    /// A file, or its folder, that goes after Saffron looked and before the sandbox starts: the sandbox must not make an empty one in its place in the user's project. The run starts again,
    /// from a new look.
    /// </summary>
    [Theory]
    [InlineData(false, true)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    [InlineData(true, false)]
    public async Task A_file_that_goes_just_before_the_start_leaves_nothing_behind(bool withItsFolder, bool foundFirst)
    {
        string secret = Made("conf/.env");
        string stays = Made("other/.env");
        int looks = 0;
        CommandRunner runner = Runner(() =>
        {
            if (looks++ > 0)
            {
                return;
            }

            File.Delete(secret);
            if (withItsFolder)
            {
                Directory.Delete(Path.GetDirectoryName(secret)!);
            }
        }, foundFirst);

        CommandResult result = await runner.RunAsync(
            Hiding(_rig.Policy), "cat other/.env; echo ran", _rig.Work, TimeSpan.FromSeconds(60), live: null, TestContext.Current.CancellationToken);

        if (!foundFirst)
        {
            // bwrap may leave an empty file.
            (result.Kept, File.ReadAllText(stays), File.Exists(secret) ? new FileInfo(secret).Length : 0).ShouldBe(("ran\n", "canary\n", 0));
            return;
        }

        (File.Exists(secret), Directory.Exists(Path.GetDirectoryName(secret)), File.ReadAllText(stays)).ShouldBe((false, !withItsFolder, "canary\n"));
        (result.Kept, result.SecretFilesHidden, looks).ShouldBe(("ran\n", 1, 2));
    }

    /// <summary>One replaced meanwhile, as an editor saves, is covered as the one that was there.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_file_replaced_just_before_the_start_is_hidden(bool foundFirst)
    {
        string secret = Made(".env");
        CommandRunner runner = Runner(() =>
        {
            File.WriteAllText(secret + ".new", "canary2\n");
            File.Move(secret + ".new", secret, overwrite: true);
        }, foundFirst);

        CommandResult result = await runner.RunAsync(Hiding(_rig.Policy), "cat .env; echo ran", _rig.Work, TimeSpan.FromSeconds(60), live: null, TestContext.Current.CancellationToken);

        (result.Kept, File.ReadAllText(secret)).ShouldBe(("ran\n", "canary2\n"));
    }

    /// <summary>One that is a link to another secret by then, in the project or outside it: neither is read through it.</summary>
    [Theory]
    [InlineData("work/conf/prod.key", true)]
    [InlineData("work/conf/prod.key", false)]
    [InlineData("shown/prod.key", true)]
    [InlineData("shown/prod.key", false)]
    public async Task A_file_that_becomes_a_link_to_another_secret_just_before_the_start_shows_neither(string target, bool foundFirst)
    {
        using SandboxRig rig = new(hideSharedFolders: false);
        string secret = Path.Combine(rig.Work, ".env");
        string other = Path.Combine(rig.Root, target);
        Directory.CreateDirectory(Path.GetDirectoryName(other)!);
        await File.WriteAllTextAsync(secret, "canary\n", TestContext.Current.CancellationToken);
        await File.WriteAllTextAsync(other, "canary2\n", TestContext.Current.CancellationToken);
        int looks = 0;
        LinuxCommandSandbox sandbox = new(NullLogger<LinuxCommandSandbox>.Instance, TestRunner.Sources(HostSocketSources.System with { SharedFolderCandidates = [] }))
        {
            FoundFirst = foundFirst ? ToolchainMounts.MostFoundFirst : 0,
            GitFoldersHeld = () =>
            {
                if (looks++ == 0)
                {
                    File.Delete(secret);
                    File.CreateSymbolicLink(secret, other);
                }
            },
        };

        CommandResult result = await new CommandRunner(sandbox, NullLogger.Instance).RunAsync(
            Hiding(rig.Policy), "cat .env conf/prod.key 2>/dev/null; echo ran", rig.Work, TimeSpan.FromSeconds(60), live: null, TestContext.Current.CancellationToken);

        (result.SandboxFailure, result.Kept).ShouldBe((null, "ran\n"), result.ForUserOnly ?? result.ForModel);
        (File.ReadAllText(other), new FileInfo(secret).LinkTarget).ShouldBe(("canary2\n", other));
    }

    /// <summary>With <paramref name="looked"/> called after each look at the host and before the sandbox it is for.</summary>
    private static CommandRunner Runner(Action looked, bool foundFirst = true) =>
        new(new LinuxCommandSandbox(NullLogger<LinuxCommandSandbox>.Instance, TestRunner.Sources(HostSocketSources.System)) { GitFoldersHeld = looked, FoundFirst = foundFirst ? ToolchainMounts.MostFoundFirst : 0 }, NullLogger.Instance);

    /// <summary>A policy that asks and was given no list, which only the command runner makes, is never run with the files shown.</summary>
    [Fact]
    public void Without_the_list_nothing_starts() =>
        Should.Throw<SandboxStartException>(() => _rig.Sandbox.Start(Hiding(_rig.Policy), "/bin/true", [], TestContext.Current.CancellationToken))
            .Reason.ShouldBe(SandboxReasons.SecretFilesUnlisted);
}
