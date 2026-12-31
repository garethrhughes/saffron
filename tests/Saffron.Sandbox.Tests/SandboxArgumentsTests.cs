using Microsoft.Extensions.Logging.Abstractions;
using Saffron.Core.Commands;
using Shouldly;
using Xunit;

namespace Saffron.Sandbox.Tests;

/// <summary>
/// The bwrap arguments and the rule list Saffron hands libseccomp, text for text (proposal 0002, section 4; feature 0006,
/// section 3.2), as <c>GitArgumentsTests</c> holds git's. A change to either fails here first, and is a change to the
/// sandbox that needs an infosec review (R-054).
/// </summary>
public sealed class SandboxArgumentsTests
{
    private static readonly SandboxPolicy Worktree = new(
        "/home/u/.local/share/saffron/worktrees/p/t",
        ["/home/u/code/proj/.git", "/home/u/code/proj/.git/worktrees/t"],
        ["/home/u/.local/share/saffron", "/home/u"],
        new Dictionary<string, string>(StringComparer.Ordinal) { ["PATH"] = "/usr/bin", ["HOME"] = "/home/u", ["GIT_DIR"] = "/home/u/code/proj/.git/worktrees/t" });

    [Fact]
    public void The_bwrap_arguments_are_exactly_these()
    {
        IReadOnlyList<string> arguments = BwrapArguments.For(Worktree, 42, "/bin/bash", ["-c", "echo hi"]);

        string.Join('\n', arguments).ShouldBe(string.Join('\n', (string[])
        [
            "--unshare-all", "--die-with-parent", "--new-session",
            "--ro-bind", "/", "/",
            "--dev", "/dev",
            "--proc", "/proc",
            "--tmpfs", "/tmp",
            "--tmpfs", "/run",
            "--tmpfs", "/home/u",
            "--tmpfs", "/home/u/.local/share/saffron",
            "--bind", "/home/u/.local/share/saffron/worktrees/p/t", "/home/u/.local/share/saffron/worktrees/p/t",
            "--ro-bind", "/home/u/code/proj/.git", "/home/u/code/proj/.git",
            "--ro-bind", "/home/u/code/proj/.git/worktrees/t", "/home/u/code/proj/.git/worktrees/t",
            "--chdir", "/home/u/.local/share/saffron/worktrees/p/t",
            "--clearenv",
            "--setenv", "GIT_DIR", "/home/u/code/proj/.git/worktrees/t",
            "--setenv", "HOME", "/home/u",
            "--setenv", "PATH", "/usr/bin",
            "--seccomp", "42",
            "--", "/bin/bash", "-c", "echo hi",
        ]));
    }

    [Fact]
    public void Git_folders_are_bound_from_their_descriptors_after_the_folders_above_them()
    {
        // ADR 0081: each folder above first, writable; then the read-only folders, the policy's own by path.
        SandboxPolicy policy = new("/w", ["/w/.git"], [], new Dictionary<string, string>());
        ToolchainMounts mounts = new([], [], [], [])
        {
            Pinned = ["/w/a"],
            GitFolders = ["/w/a/.git", "/w/b.git"],
            Held = new Dictionary<string, int> { ["/w/a"] = 7, ["/w/a/.git"] = 8, ["/w/b.git"] = 9 },
        };

        string Binds(ToolchainMounts laid) => string.Join(' ', BwrapArguments.For(policy, 42, [], laid, "/bin/true", []).SkipWhile(each => each != "--bind").TakeWhile(each => each != "--chdir"));

        Binds(mounts).ShouldBe("--bind /w /w --bind-fd 7 /w/a --ro-bind /w/.git /w/.git --ro-bind-fd 9 /w/b.git --ro-bind-fd 8 /w/a/.git");
        Binds(mounts with { Held = new Dictionary<string, int>() }).ShouldBe(
            "--bind /w /w --bind /w/a /w/a --ro-bind /w/.git /w/.git --ro-bind /w/b.git /w/b.git --ro-bind /w/a/.git /w/a/.git");
    }

    private static string Laid(IReadOnlyList<string> arguments) =>
        string.Join(' ', arguments.SkipWhile(each => each != "--bind").Skip(3).TakeWhile(each => each != "--chdir"));

    /// <summary>What is written to another worktree would be lost with the run, so nothing can be; a key store keeps an empty folder of its own to write in.</summary>
    [Fact]
    public void A_folder_shown_empty_is_read_only_when_it_is_said_to_be()
    {
        SandboxPolicy policy = new("/w", [], [], new Dictionary<string, string>());
        ToolchainMounts mounts = new([], ["/w/.aws", "/w/two"], [], []) { ReadOnlyMasks = ["/w/two"] };

        IReadOnlyList<string> arguments = BwrapArguments.For(policy, 42, [], mounts, "/bin/true", []);

        Laid(arguments).ShouldBe("--ro-bind /w/.aws /w/.aws --tmpfs /w/.aws --ro-bind /w/two /w/two --tmpfs /w/two --remount-ro /w/two");
        HostSockets.SeenAt(arguments, "/w/two/a").ShouldBeEmpty();
    }

    /// <summary>Each such mount makes the next slower, so the first places only: the folders and files masked, then the files that may hold secrets, then the sockets.</summary>
    [Fact]
    public void Only_the_first_places_are_bound_onto_themselves_first()
    {
        SandboxPolicy policy = new("/w", [], [], new Dictionary<string, string>()) { Files = [new SandboxFile("/w/.env", string.Empty) { Over = "/w/.env" }, new SandboxFile("/w/.git/config", "x")] };
        ToolchainMounts mounts = new([], ["/w/.aws"], [], []) { CoveredSockets = [new MaskedFile("/w/a", 8), new MaskedFile("/w/b", 9)], FoundFirst = 3 };

        Laid(BwrapArguments.For(policy, 42, [6, 7], mounts, "/bin/true", [])).ShouldBe(
            "--ro-bind /w/.aws /w/.aws --tmpfs /w/.aws --ro-bind /w/.env /w/.env --ro-bind-data 6 /w/.env --ro-bind-data 7 /w/.git/config --ro-bind /w/a /w/a --ro-bind-data 8 /w/a --ro-bind-data 9 /w/b");
    }

    /// <summary>As many of git's mounts and as many sockets as there may be stay within what bwrap takes, whatever it needs besides.</summary>
    [Theory]
    [InlineData(1024, 484, 0)]
    [InlineData(1024, 100, 100)]
    [InlineData(1024, 409, 25)]
    [InlineData(50, 484, 50)]
    public void Fewer_are_when_bwrap_would_be_given_too_many_arguments(int sockets, int ofTheCommand, int first)
    {
        SandboxPolicy policy = new("/w", [], [], new Dictionary<string, string>());
        HostFindings found = new(
            [.. Enumerable.Range(0, sockets).Select(number => $"/w/s{number}")], [], [.. Enumerable.Range(0, new GitFolderLimits().MostMounts).Select(number => $"/w/g{number}")], [],
            new Dictionary<string, int>());
        LinuxCommandSandbox sandbox = new(NullLogger<LinuxCommandSandbox>.Instance, TestRunner.Sources(HostSocketSources.System));

        IReadOnlyList<string> arguments = sandbox.Composed(
            new PlannedRun(policy, ToolchainPlan.None, [], [], 0), [], found, new RunDescriptors(42, [], [.. Enumerable.Repeat(9, sockets)]), "/bin/true", [.. Enumerable.Repeat("x", ofTheCommand)]).Arguments;

        arguments.Count.ShouldBeLessThanOrEqualTo(BwrapArguments.MostArguments - BwrapArguments.KeptForStart);
        Enumerable.Range(0, arguments.Count - 1).Count(at => arguments[at] == "--ro-bind" && arguments[at + 1].StartsWith("/w/s", StringComparison.Ordinal)).ShouldBe(first);
    }

    [Fact]
    public void A_network_runs_arguments_are_the_ordinary_ones_with_the_network_namespace_shared()
    {
        // Feature 0024, AC-4: --share-net after --unshare-all, and nothing else changes: every bind, mask and the filter.
        SandboxPolicy policy = Worktree with { Network = true };

        IReadOnlyList<string> arguments = BwrapArguments.For(policy, 42, "/bin/bash", ["-c", "echo hi"]);

        string.Join('\n', arguments).ShouldBe(string.Join('\n', (string[])
        [
            "--unshare-all", "--share-net", "--die-with-parent", "--new-session",
            "--ro-bind", "/", "/",
            "--dev", "/dev",
            "--proc", "/proc",
            "--tmpfs", "/tmp",
            "--tmpfs", "/run",
            "--tmpfs", "/home/u",
            "--tmpfs", "/home/u/.local/share/saffron",
            "--bind", "/home/u/.local/share/saffron/worktrees/p/t", "/home/u/.local/share/saffron/worktrees/p/t",
            "--ro-bind", "/home/u/code/proj/.git", "/home/u/code/proj/.git",
            "--ro-bind", "/home/u/code/proj/.git/worktrees/t", "/home/u/code/proj/.git/worktrees/t",
            "--chdir", "/home/u/.local/share/saffron/worktrees/p/t",
            "--clearenv",
            "--setenv", "GIT_DIR", "/home/u/code/proj/.git/worktrees/t",
            "--setenv", "HOME", "/home/u",
            "--setenv", "PATH", "/usr/bin",
            "--seccomp", "42",
            "--", "/bin/bash", "-c", "echo hi",
        ]));
    }

    /// <summary>Feature 0055, AC-17: the one mount apart, a command given the thread's kept folder is started as any other; without one nothing is changed.</summary>
    [Fact]
    public void A_kept_tmp_takes_the_place_of_the_empty_one_and_changes_nothing_else()
    {
        ToolchainMounts mounts = new([], [], [], []) { SharedHidden = ["/var/tmp"] };

        string[] empty = [.. BwrapArguments.For(Worktree, 42, [], mounts, "/bin/bash", [])];
        string[] kept = [.. BwrapArguments.For(Worktree, 42, [], mounts with { Temporary = "/data/tmp/t1" }, "/bin/bash", [])];

        int at = Array.IndexOf(empty, "/tmp") - 1;
        string.Join(' ', empty[..(at + 4)]).ShouldBe("--unshare-all --die-with-parent --new-session --ro-bind / / --dev /dev --proc /proc --tmpfs /tmp --tmpfs /run");
        kept.ShouldBe([.. empty[..at], "--bind", "/data/tmp/t1", "/tmp", .. empty[(at + 2)..]]);
    }

    [Fact]
    public void A_network_runs_arguments_differ_from_an_ordinary_runs_by_the_one_option_alone()
    {
        SandboxPolicy policy = Worktree with { Files = [new SandboxFile("/run/systemd/resolve/stub-resolv.conf", "nameserver 127.0.0.53\n")] };
        ToolchainMounts mounts = new([new ToolchainBind("/home/u/.dotnet", "/home/u/.dotnet")], ["/home/u/.dotnet/x"], [new MaskedFile("/home/u/.dotnet/c", 9)], ["/run/r"])
        {
            CoveredSockets = [new MaskedFile("/var/lib/s.sock", 11)],
            SharedHidden = ["/var/tmp"],
        };

        List<string> ordinary = [.. BwrapArguments.For(policy, 42, [7], mounts, "/bin/bash", [])];
        List<string> network = [.. BwrapArguments.For(policy with { Network = true }, 42, [7], mounts, "/bin/bash", [])];

        network.Remove("--share-net").ShouldBeTrue();
        network.ShouldBe(ordinary);
    }

    [Fact]
    public void The_socket_cover_reads_a_network_runs_mounts_as_an_ordinary_runs()
    {
        // AC-4: the cover's reader of the arguments fails closed on an option it does not know; --share-net changes no mount.
        const string Socket = "/home/u/.local/share/saffron/worktrees/p/t/s.sock";
        IReadOnlyList<string> ordinary = BwrapArguments.For(Worktree, 42, "/bin/bash", []);
        IReadOnlyList<string> network = BwrapArguments.For(Worktree with { Network = true }, 42, "/bin/bash", []);

        HostSockets.SeenAt(network, Socket).ShouldBe(HostSockets.SeenAt(ordinary, Socket));
    }

    [Fact]
    public void A_hidden_folder_inside_the_working_folder_is_hidden_after_the_bind_and_the_working_folder_never()
    {
        SandboxPolicy policy = new("/srv/w", [], ["/srv/w/data", "/srv/w", "/home/u"], new Dictionary<string, string>(StringComparer.Ordinal));

        IReadOnlyList<string> arguments = BwrapArguments.For(policy, 3, "/bin/true", []);

        string text = string.Join(' ', arguments);
        text.ShouldContain("--tmpfs /home/u --bind /srv/w /srv/w --tmpfs /srv/w/data --chdir /srv/w");
        text.ShouldNotContain("--tmpfs /srv/w ");
    }

    [Fact]
    public void Each_file_is_laid_read_only_from_its_own_descriptor_after_every_bind_and_hidden_folder()
    {
        SandboxPolicy policy = Worktree with
        {
            Files = [new SandboxFile("/home/u/code/proj/.git/config", "x"), new SandboxFile("/run/saffron-git-excludes", "y")],
        };

        IReadOnlyList<string> arguments = BwrapArguments.For(policy, 42, [7, 8], "/bin/bash", ["-c", "echo hi"]);

        string.Join(' ', arguments).ShouldContain(
            "--ro-bind /home/u/code/proj/.git/worktrees/t /home/u/code/proj/.git/worktrees/t "
            + "--ro-bind-data 7 /home/u/code/proj/.git/config --ro-bind-data 8 /run/saffron-git-excludes --chdir ");
    }

    [Fact]
    public void Each_toolchain_folder_is_bound_read_only_parents_first_after_the_hidden_home_folder_and_before_the_working_folder()
    {
        IReadOnlyList<string> arguments = BwrapArguments.For(
            Worktree, 42, [], [new ToolchainBind("/home/u/.dotnet", "/home/u/.dotnet"), new ToolchainBind("/opt/asdf", "/home/u/.asdf")], "/bin/bash", ["-c", "echo hi"]);

        string.Join(' ', arguments).ShouldContain(
            "--tmpfs /home/u --tmpfs /home/u/.local/share/saffron --ro-bind /opt/asdf /home/u/.asdf --ro-bind /home/u/.dotnet /home/u/.dotnet "
            + "--bind /home/u/.local/share/saffron/worktrees/p/t ");
    }

    [Fact]
    public void The_tool_home_and_the_runtime_folder_are_made_private_before_the_working_folder_and_each_mask_is_laid_after_every_bind_and_before_the_policys_files()
    {
        ToolchainMounts mounts = new(
            [new ToolchainBind("/home/u/.dotnet", "/home/u/.dotnet"), new ToolchainBind("/home/u/.cargo", "/home/u/.cargo")],
            ["/home/u/.dotnet/corefx"],
            [new MaskedFile("/home/u/.cargo/credentials.toml", 9)],
            ["/run/saffron/home", "/run/saffron/runtime"]);
        SandboxPolicy policy = Worktree with { Files = [new SandboxFile("/home/u/code/proj/.git/config", "x")] };

        IReadOnlyList<string> arguments = BwrapArguments.For(policy, 42, [7], mounts, "/bin/bash", ["-c", "echo hi"]);

        string.Join(' ', arguments).ShouldContain(
            "--ro-bind /home/u/.cargo /home/u/.cargo --ro-bind /home/u/.dotnet /home/u/.dotnet --perms 0700 --dir /run/saffron/home --perms 0700 --dir /run/saffron/runtime "
            + "--bind /home/u/.local/share/saffron/worktrees/p/t /home/u/.local/share/saffron/worktrees/p/t "
            + "--ro-bind /home/u/code/proj/.git /home/u/code/proj/.git --ro-bind /home/u/code/proj/.git/worktrees/t /home/u/code/proj/.git/worktrees/t "
            + "--tmpfs /home/u/.dotnet/corefx --ro-bind-data 9 /home/u/.cargo/credentials.toml "
            + "--ro-bind-data 7 /home/u/code/proj/.git/config --chdir ");
    }

    [Fact]
    public void Each_host_socket_is_laid_over_last_after_the_policys_files()
    {
        // ADR 0067, point 2 (AC-2): after every other bind, so no bind can show a host socket again.
        SandboxPolicy policy = Worktree with { Files = [new SandboxFile("/home/u/code/proj/.git/config", "[core]\n")] };
        ToolchainMounts mounts = new([], [], [], []) { CoveredSockets = [new MaskedFile("/var/lib/thing/s.sock", 11), new MaskedFile("/srv/a b.sock", 12)] };

        IReadOnlyList<string> arguments = BwrapArguments.For(policy, 42, [7], mounts, "/bin/bash", []);

        string.Join(' ', arguments).ShouldContain(
            "--ro-bind-data 7 /home/u/code/proj/.git/config --ro-bind-data 11 /var/lib/thing/s.sock --ro-bind-data 12 /srv/a b.sock --chdir ");
    }

    [Fact]
    public void Each_folder_above_a_mask_in_the_working_folder_is_bound_onto_itself_writable_after_the_working_folder_and_before_the_masks()
    {
        SandboxPolicy policy = new("/home/u/.local", [], ["/home/u", "/data"], new Dictionary<string, string>(StringComparer.Ordinal));
        ToolchainMounts mounts = new([], ["/home/u/.local/share/keyrings"], [], []) { Pinned = ["/home/u/.local/share"] };

        IReadOnlyList<string> arguments = BwrapArguments.For(policy, 42, [], mounts, "/bin/bash", []);

        string.Join(' ', arguments).ShouldContain(
            "--bind /home/u/.local /home/u/.local --bind /home/u/.local/share /home/u/.local/share --ro-bind /home/u/.local/share/keyrings /home/u/.local/share/keyrings --tmpfs /home/u/.local/share/keyrings --chdir ");
    }

    [Fact]
    public void A_mask_in_a_listed_folder_that_the_rest_of_the_work_tree_holds_is_laid_after_the_work_tree_is_bound()
    {
        SandboxPolicy policy = new("/home/u/.cargo/proj", ["/home/u/.cargo/.git"], ["/home/u", "/data"], new Dictionary<string, string>(StringComparer.Ordinal))
        {
            ReadOnlyAround = ["/home/u/.cargo"],
        };
        ToolchainMounts mounts = new([new ToolchainBind("/home/u/.cargo", "/home/u/.cargo")], [], [new MaskedFile("/home/u/.cargo/credentials.toml", 9)], ["/run/saffron/home", "/run/saffron/runtime"]);

        IReadOnlyList<string> arguments = BwrapArguments.For(policy, 42, [], mounts, "/bin/bash", []);

        string.Join(' ', arguments).ShouldContain(
            "--ro-bind /home/u/.cargo /home/u/.cargo --bind /home/u/.cargo/proj /home/u/.cargo/proj --ro-bind /home/u/.cargo/.git /home/u/.cargo/.git "
            + "--ro-bind-data 9 /home/u/.cargo/credentials.toml --chdir ");
    }

    [Fact]
    public void The_seccomp_rules_are_exactly_these()
    {
        // ADR 0067, point 1: no rule refuses AF_UNIX (1); every other family is as Flatpak's list has it.
        SeccompRules.Describe(SeccompRules.All).ShouldBe(
            """
            syslog 1
            uselib 1
            acct 1
            quotactl 1
            add_key 1
            keyctl 1
            request_key 1
            move_pages 1
            mbind 1
            get_mempolicy 1
            set_mempolicy 1
            migrate_pages 1
            unshare 1
            setns 1
            mount 1
            umount 1
            umount2 1
            pivot_root 1
            chroot 1
            clone 1 arg0 MaskedEqual 0x10000000 0x10000000
            ioctl 1 arg1 MaskedEqual 0xFFFFFFFF 0x5412
            ioctl 1 arg1 MaskedEqual 0xFFFFFFFF 0x541C
            clone3 38
            open_tree 38
            move_mount 38
            fsopen 38
            fsconfig 38
            fsmount 38
            fspick 38
            mount_setattr 38
            modify_ldt 1
            perf_event_open 1
            personality 1 arg0 NotEqual 0x0
            ptrace 1
            clone 1 arg0 MaskedEqual 0x20000 0x20000
            clone 1 arg0 MaskedEqual 0x2000000 0x2000000
            clone 1 arg0 MaskedEqual 0x4000000 0x4000000
            clone 1 arg0 MaskedEqual 0x8000000 0x8000000
            clone 1 arg0 MaskedEqual 0x20000000 0x20000000
            clone 1 arg0 MaskedEqual 0x40000000 0x40000000
            bpf 1
            userfaultfd 1
            io_uring_setup 1
            io_uring_enter 1
            io_uring_register 1
            socket 97 arg0 Equal 0x3
            socket 97 arg0 Equal 0x4
            socket 97 arg0 Equal 0x5
            socket 97 arg0 Equal 0x6
            socket 97 arg0 Equal 0x7
            socket 97 arg0 Equal 0x8
            socket 97 arg0 Equal 0x9
            socket 97 arg0 Equal 0xB
            socket 97 arg0 Equal 0xC
            socket 97 arg0 Equal 0xD
            socket 97 arg0 Equal 0xE
            socket 97 arg0 Equal 0xF
            socket 97 arg0 GreaterOrEqual 0x11

            """);
    }

    [Fact]
    public void Libseccomp_takes_every_rule()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux() && SeccompProgram.InstalledVersion() is not null, "libseccomp is not installed.");

        byte[] program = SeccompProgram.Compile(SeccompRules.All);

        // A classic BPF program is a whole number of 8-byte instructions.
        program.Length.ShouldBeGreaterThan(8 * SeccompRules.All.Count / 2);
        (program.Length % 8).ShouldBe(0);
    }

    [Fact]
    public void A_name_libseccomp_does_not_know_refuses_the_whole_filter()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux() && SeccompProgram.InstalledVersion() is not null, "libseccomp is not installed.");

        Should.Throw<SandboxStartException>(() => SeccompProgram.Compile([new SeccompRule("not_a_syscall_at_all", SeccompRules.EPERM)]))
            .Reason.ShouldBe(SandboxReasons.SeccompMissing);
    }

    [Fact]
    public void A_project_in_a_subfolder_sees_its_work_tree_read_only_under_its_own_bind_and_hidden_folders_inside_it_stay_hidden()
    {
        SandboxPolicy policy = new("/home/u/code/repo/sub", ["/home/u/code/repo/.git"], ["/home/u", "/home/u/code/repo/sub/../cache"], new Dictionary<string, string>())
        {
            ReadOnlyAround = ["/home/u/code/repo"],
        };
        SandboxPolicy hiding = policy with { Hidden = ["/home/u", "/home/u/code/repo/cache"] };

        IReadOnlyList<string> list = BwrapArguments.For(hiding, 9, "/bin/bash", []);

        string joined = string.Join(' ', list);
        joined.ShouldContain("--tmpfs /home/u --ro-bind /home/u/code/repo /home/u/code/repo --bind /home/u/code/repo/sub /home/u/code/repo/sub --ro-bind /home/u/code/repo/.git /home/u/code/repo/.git --tmpfs /home/u/code/repo/cache --chdir");
    }
}
