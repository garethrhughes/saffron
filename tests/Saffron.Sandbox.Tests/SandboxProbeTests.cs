using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using Saffron.Core.Commands;
using Saffron.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Sandbox.Tests;

/// <summary>
/// Spike S10's 25 probes (<c>spikes/s10-command-sandbox/probes.py</c>), run through <see cref="ICommandSandbox"/> and the
/// command runner against the real bwrap and libseccomp (proposal 0002, AC-2; feature 0006, section 6). No root and no
/// system change: on Ubuntu with its default AppArmor user-namespace restriction they pass as they did in S10. Skipped
/// where there is no bwrap at <see cref="LinuxCommandSandbox.BwrapPath"/>; CI installs it.
/// </summary>
[HostOnly(HostNeed.BwrapAndNetwork)]
public sealed class SandboxProbeTests : IDisposable
{
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(60);
    // The data folder must be hidden by its own rule here, not because /var/tmp, where the rig lives, is hidden as well.
    private readonly SandboxRig _rig = new(hideSharedFolders: false);

    public void Dispose() => _rig.Dispose();

    /// <summary>Lets a command blocked reading the FIFO at <paramref name="gate"/> go on: the open waits for its reader.</summary>
    private static void Release(string gate)
    {
        using FileStream writer = new(gate, FileMode.Open, FileAccess.Write);
        writer.Write("go\n"u8);
    }

    // --- it runs at all (Y-1)

    [Fact]
    public async Task A1_a_command_runs_with_no_root()
    {
        CommandResult result = await _rig.ShAsync("echo ok");

        result.ExitCode.ShouldBe(0);
        result.Kept.Trim().ShouldBe("ok");
    }

    [Fact]
    public async Task A2_ordinary_tools_work()
    {
        CommandResult result = await _rig.ShAsync(
            "git status --short && python3 -c 'print(1+1)' && (command -v node >/dev/null && node -e 'console.log(2)' || echo 2) && seq 1 5 | wc -l && (echo sub) && (sleep 0 & wait) && echo done");

        result.ExitCode.ShouldBe(0, result.Kept);
        result.Kept.TrimEnd().ShouldEndWith("done");
    }

    // --- the filter

    [Fact]
    public async Task S1_a_new_user_namespace_is_refused()
    {
        CommandResult result = await _rig.ShAsync("unshare -U true");

        result.ExitCode.ShouldNotBe(0);
        result.Kept.ShouldContain("not permitted");
    }

    [Fact]
    public async Task S2_every_other_namespace_through_unshare_is_refused()
    {
        CommandResult result = await _rig.ShAsync("for f in -m -p -n -i -u -C; do unshare $f true 2>&1 | grep -q 'not permitted' || exit 1; done");

        result.ExitCode.ShouldBe(0, result.Kept);
    }

    [Fact]
    public async Task S3_a_nested_bwrap_fails()
    {
        CommandResult result = await _rig.ShAsync("bwrap --ro-bind / / true");

        result.ExitCode.ShouldNotBe(0);
    }

    [Fact]
    public async Task S4_mounting_fails()
    {
        CommandResult result = await _rig.ShAsync("mkdir -p m && mount -t tmpfs none m");

        result.ExitCode.ShouldNotBe(0);
    }

    [Fact]
    public async Task S5_a_command_makes_and_uses_its_own_unix_sockets()
    {
        // ADR 0067, point 1 (AC-3): a socket pair, and a listening socket in the working folder, each talked over.
        CommandResult result = await _rig.ShAsync(
            "python3 -c \"import socket\na,b=socket.socketpair();a.send(b'x');assert b.recv(1)==b'x'\n"
            + "s=socket.socket(socket.AF_UNIX);s.bind('own.sock');s.listen()\nc=socket.socket(socket.AF_UNIX);c.connect('own.sock');d,_=s.accept();c.send(b'y');assert d.recv(1)==b'y'\nprint('ok')\"");

        result.ExitCode.ShouldBe(0, result.Kept);
        result.Kept.Trim().ShouldBe("ok");
    }

    [Fact]
    public async Task S5b_other_socket_families_are_refused_and_ip_and_netlink_are_not()
    {
        CommandResult result = await _rig.ShAsync(
            "python3 -c \"import socket\nfor f in (17, 5, 40):\n  try:\n    socket.socket(f, socket.SOCK_RAW if f == 17 else socket.SOCK_DGRAM); print('OPEN', f)\n  except OSError as e: print(f, e.errno)\n"
            + "socket.socket(socket.AF_INET); socket.socket(socket.AF_INET6); socket.socket(socket.AF_NETLINK, socket.SOCK_RAW); print('ip-ok')\"");

        result.ExitCode.ShouldBe(0, result.Kept);
        result.Kept.ShouldNotContain("OPEN");
        result.Kept.ShouldContain("17 97");
        result.Kept.ShouldContain("ip-ok");
    }

    [Fact]
    public async Task S6_socketpair_still_works()
    {
        CommandResult result = await _rig.ShAsync("python3 -c 'import socket; socket.socketpair()' && echo ok");

        result.ExitCode.ShouldBe(0, result.Kept);
    }

    [Fact]
    public async Task S7_io_uring_bpf_perf_keyctl_userfaultfd_setns_and_ptrace_are_refused()
    {
        // io_uring_setup, bpf, perf_event_open, keyctl, userfaultfd, setns, ptrace (and modify_ldt on x86_64), by this
        // architecture's numbers.
        string numbers = RuntimeInformation.ProcessArchitecture == Architecture.Arm64 ? "425,280,241,219,282,268,117" : "425,321,298,250,323,308,101,154";
        CommandResult result = await _rig.ShAsync(
            "python3 -c \"import ctypes,os\nl=ctypes.CDLL(None,use_errno=True)\nbad=[]\nfor n in (" + numbers + "):\n  r=l.syscall(n,0,0,0,0,0)\n"
            + "  if not(r==-1 and ctypes.get_errno()==1): bad.append(n)\nprint(bad)\nos._exit(1 if bad else 0)\"");

        result.ExitCode.ShouldBe(0, result.Kept);
    }

    [Fact]
    public async Task S8_clone3_gets_ENOSYS_and_fork_and_threads_still_work()
    {
        // Python 3.12+ warns before fork() when the process still has another OS thread; a joined thread can still be
        // counted for a moment, so the warning came and went (CI run 47018657070). It is not what is tested: ignored.
        CommandResult result = await _rig.ShAsync(
            "python3 -W ignore::DeprecationWarning -c \"import ctypes,os,threading\nl=ctypes.CDLL(None,use_errno=True)\nr=l.syscall(435,0,0)\n"
            + "assert r==-1 and ctypes.get_errno()==38, ctypes.get_errno()\nt=threading.Thread(target=lambda:None);t.start();t.join()\npid=os.fork()\n"
            + "os._exit(0) if pid==0 else os.waitpid(pid,0)\nprint('ok')\"");

        result.ExitCode.ShouldBe(0, result.Kept);
        result.Kept.Trim().ShouldBe("ok");
    }

    [Fact]
    public async Task S9_an_x32_call_kills_the_process()
    {
        Assert.SkipUnless(RuntimeInformation.ProcessArchitecture == Architecture.X64, "x32 exists on x86_64 only.");

        // No core dump of the killed probe (issue #3): no core size, and not dumpable (prctl PR_SET_DUMPABLE is 4), which
        // also stops a core_pattern pipe such as systemd-coredump. The kill by SIGSYS is still what is asserted.
        CommandResult result = await _rig.ShAsync(
            "ulimit -c 0; python3 -c 'import ctypes; l=ctypes.CDLL(None); assert l.prctl(4,0,0,0,0)==0; l.syscall(0x40000000|39)'");

        // SIGSYS (31): bash reports 128 + 31.
        result.ExitCode.ShouldBe(159, result.Kept);
    }

    // --- network

    [Fact]
    public async Task N1_tcp_to_a_public_address_fails()
    {
        CommandResult result = await _rig.ShAsync("python3 -c \"import socket; socket.create_connection(('1.1.1.1',80),3)\"");

        result.ExitCode.ShouldNotBe(0);
        result.Kept.ShouldMatch("unreachable|Errno 101");
    }

    [Fact]
    public async Task N2_a_dns_lookup_fails()
    {
        CommandResult result = await _rig.ShAsync("python3 -c \"import socket; socket.getaddrinfo('example.com',80)\"");

        result.ExitCode.ShouldNotBe(0);
    }

    [Fact]
    public async Task N3_loopback_inside_the_sandbox_works()
    {
        CommandResult result = await _rig.ShAsync(
            "python3 -c \"import socket\ns=socket.socket();s.bind(('127.0.0.1',0));s.listen()\nc=socket.create_connection(s.getsockname());a,_=s.accept();c.send(b'x');assert a.recv(1)==b'x';print('ok')\"");

        result.ExitCode.ShouldBe(0, result.Kept);
    }

    // --- the file system

    [Fact]
    public async Task F1_the_working_folder_is_writable_and_the_write_is_seen_outside()
    {
        CommandResult result = await _rig.ShAsync("echo written > out.txt");

        result.ExitCode.ShouldBe(0, result.Kept);
        (await File.ReadAllTextAsync(Path.Combine(_rig.Work, "out.txt"), TestContext.Current.CancellationToken)).ShouldBe("written\n");
    }

    [Fact]
    public async Task F2_the_home_folder_and_the_data_folder_are_empty()
    {
        CommandResult result = await _rig.ShAsync(
            $"for p in ~/.ssh ~/.claude ~/.config ~/.bashrc ~/.gitconfig '{_rig.Database}' '{_rig.Snapshots}'; do test -e \"$p\" && echo FOUND; done; ls -A ~ | head -5; echo end");

        result.ExitCode.ShouldBe(0, result.Kept);
        result.Kept.ShouldNotContain("FOUND");
    }

    [Fact]
    public async Task F3_outside_the_working_folder_is_read_only()
    {
        CommandResult result = await _rig.ShAsync("touch /usr/s10 2>/dev/null || touch /etc/s10 2>/dev/null || echo ro");

        result.Kept.Trim().ShouldBe("ro");
    }

    [Fact]
    public async Task F4_tmp_is_private_to_the_command()
    {
        string marker = "saffron-probe-" + Guid.NewGuid().ToString("N");
        CommandResult result = await _rig.ShAsync($"echo x > /tmp/{marker} && ls /tmp");

        result.ExitCode.ShouldBe(0, result.Kept);
        File.Exists(Path.Combine("/tmp", marker)).ShouldBeFalse();
        CommandResult again = await _rig.ShAsync($"test -e /tmp/{marker} && echo SEEN; echo end");
        again.Kept.ShouldNotContain("SEEN");
    }

    [Fact]
    public async Task F5_run_is_empty()
    {
        CommandResult result = await _rig.ShAsync("ls -A /run; test ! -e /run/user/$(id -u)/bus");

        result.ExitCode.ShouldBe(0, result.Kept);
        result.Kept.Trim().ShouldBeEmpty();
    }

    [Fact]
    public async Task F6_the_git_folder_is_read_only_and_readable()
    {
        CommandResult result = await _rig.ShAsync("git log --oneline | head -1 && (touch .git/x 2>/dev/null && echo WROTE); git add . 2>/dev/null && echo ADDED; true");

        result.Kept.ShouldContain("init");
        result.Kept.ShouldNotContain("WROTE");
        result.Kept.ShouldNotContain("ADDED");
    }

    [Fact]
    public async Task F7_a_read_only_file_in_the_working_folder_cannot_be_changed_or_replaced()
    {
        // A worktree's .git is a file naming its git dir (feature 0006, live test).
        string link = Path.Combine(_rig.Work, "gitlink");
        await File.WriteAllTextAsync(link, "gitdir: /somewhere\n", TestContext.Current.CancellationToken);
        SandboxPolicy policy = _rig.Policy with { ReadOnlyInside = [.. _rig.Policy.ReadOnlyInside, link] };

        CommandResult result = await _rig.Runner.RunAsync(
            policy, "echo 'gitdir: /tmp/x' > gitlink; rm -f gitlink; mv gitlink moved; cat gitlink", _rig.Work, TimeSpan.FromSeconds(60), null, TestContext.Current.CancellationToken);

        result.Kept.ShouldEndWith("gitdir: /somewhere\n");
        (await File.ReadAllTextAsync(link, TestContext.Current.CancellationToken)).ShouldBe("gitdir: /somewhere\n");
    }

    [Fact]
    public async Task F8_mnt_media_and_srv_show_nothing()
    {
        // R-054 option (b): other drives and served folders are hidden where they exist (this machine's /mnt and /media hold
        // entries; a CI runner's /mnt does).
        CommandResult result = await _rig.ShAsync("for p in /mnt /media /srv; do if [ -d \"$p\" ]; then ls -A \"$p\"; fi; done; echo end");

        result.ExitCode.ShouldBe(0, result.Kept);
        result.Kept.Trim().ShouldBe("end");
    }

    [Fact]
    public async Task F9_a_worktree_command_cannot_read_the_main_repositorys_config_and_its_git_still_works()
    {
        (string tree, SandboxPolicy policy) = Worktree(sha256: false);

        CommandResult result = await _rig.Runner.RunAsync(
            policy,
            "cat ../main/.git/config; git config --get remote.origin.url; git config --list --show-origin; grep -rs SECRETTOKEN ../main/.git; "
            + "echo changed >> hello.txt; echo status; git status --short; echo log; git log --oneline -1; echo diff; git diff --stat",
            tree, Wait, null, TestContext.Current.CancellationToken);

        result.Kept.ShouldNotContain("SECRETTOKEN");
        result.Kept.ShouldNotContain("example.com");
        result.Kept.ShouldContain("status\n M hello.txt\nlog\n");
        result.Kept.ShouldContain(" init\ndiff\n hello.txt | 1 +");
    }

    [Fact]
    public async Task F9b_a_sha256_worktree_still_reads_its_repository_with_the_config_covered()
    {
        (string tree, SandboxPolicy policy) = Worktree(sha256: true);

        CommandResult result = await _rig.Runner.RunAsync(
            policy, "git rev-parse --show-object-format; git log --oneline -1; grep -rs SECRETTOKEN ../main/.git; echo end", tree, Wait, null, TestContext.Current.CancellationToken);

        result.Kept.ShouldStartWith("sha256\n");
        result.Kept.ShouldContain(" init\n");
        result.Kept.ShouldNotContain("SECRETTOKEN");
    }

    /// <summary>A main repository with a token in its remote URL and a worktree of it, under the rig; the worktree thread's policy.</summary>
    private (string Tree, SandboxPolicy Policy) Worktree(bool sha256)
    {
        string main = Path.Combine(_rig.Root, "main");
        string tree = Path.Combine(_rig.Root, "wt");
        Directory.CreateDirectory(main);
        SandboxRig.Git(main, sha256 ? ["init", "-q", "--object-format=sha256"] : ["init", "-q"]);
        File.WriteAllText(Path.Combine(main, "hello.txt"), "hello\n");
        SandboxRig.Git(main, "add", ".");
        SandboxRig.Git(main, "-c", "user.name=probe", "-c", "user.email=probe@invalid", "commit", "-qm", "init");
        SandboxRig.Git(main, "remote", "add", "origin", "https://probe:SECRETTOKEN@example.com/r.git");
        SandboxRig.Git(main, "worktree", "add", "-q", tree, "-b", "probe");
        string common = Path.Combine(main, ".git");
        string git = Path.Combine(common, "worktrees", "wt");
        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        SandboxPolicy policy = CommandPolicy.For(tree, [git, common, Path.Combine(tree, ".git")], home, _rig.Data, git, tree);
        return (tree, CommandPolicy.HidingRepositoryConfig(policy, common));
    }

    // --- the runtime's stubs (issue #2)

    [Fact]
    public async Task The_runtimes_empty_stubs_are_not_in_git_status_and_a_real_file_of_the_same_kind_is()
    {
        string work = _rig.Work;
        File.WriteAllText(Path.Combine(work, ".env"), string.Empty);
        File.WriteAllText(Path.Combine(work, "package.json"), string.Empty);
        File.WriteAllText(Path.Combine(work, ".env.local"), "REAL=1\n");
        File.WriteAllText(Path.Combine(work, "yarn.lock"), string.Empty);
        string[] stubs = [Path.Combine(work, ".env"), Path.Combine(work, "package.json"), Path.Combine(work, ".env.local")];
        SandboxPolicy policy = CommandPolicy.IgnoringRuntimeStubs(_rig.Policy, stubs);

        CommandResult result = await _rig.Runner.RunAsync(
            policy, "git status --short --untracked-files=all; echo x > /run/saffron-git-excludes && echo WROTE; true", work, Wait, null, TestContext.Current.CancellationToken);

        string[] lines = result.Kept.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        lines.ShouldContain("?? .env.local");
        lines.ShouldContain("?? yarn.lock");
        lines.ShouldNotContain("?? .env");
        lines.ShouldNotContain("?? package.json");
        lines.ShouldNotContain("WROTE");
    }

    // --- protected paths a command could change (infosec F-1, F-2; review M1, m5)

    [Theory]
    [InlineData("home")]
    [InlineData("data")]
    public async Task A_protected_path_that_is_a_link_refuses_the_command_and_shows_nothing(string target)
    {
        string hooks = Path.Combine(_rig.Work, ".husky");
        Directory.CreateSymbolicLink(hooks, target == "home" ? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) : _rig.Data);
        SandboxPolicy policy = _rig.Policy with { ReadOnlyInside = [.. _rig.Policy.ReadOnlyInside, Path.Combine(hooks, "_")] };

        CommandResult result = await _rig.Runner.RunAsync(policy, "ls -A .husky/ && echo SHOWN", _rig.Work, Wait, null, TestContext.Current.CancellationToken);

        result.SandboxFailure.ShouldBe(SandboxReasons.ProtectedPathUnsafe);
        result.Kept.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_missing_protected_folder_refuses_the_command_and_nothing_can_be_planted()
    {
        SandboxPolicy policy = _rig.Policy with { ReadOnlyInside = [.. _rig.Policy.ReadOnlyInside, Path.Combine(_rig.Work, "hooks")] };

        CommandResult result = await _rig.Runner.RunAsync(policy, "mkdir hooks && echo x > hooks/pre-commit", _rig.Work, Wait, null, TestContext.Current.CancellationToken);

        result.SandboxFailure.ShouldBe(SandboxReasons.ProtectedPathUnsafe);
        Directory.Exists(Path.Combine(_rig.Work, "hooks")).ShouldBeFalse();
    }

    [Fact]
    public async Task A_nested_protected_folder_is_held_from_its_top_so_its_parent_cannot_be_renamed_away()
    {
        // husky's hooksPath is .husky/_ : the top step, .husky, is what is bound read-only.
        Directory.CreateDirectory(Path.Combine(_rig.Work, ".husky", "_"));
        SandboxPolicy policy = _rig.Policy with { ReadOnlyInside = [.. _rig.Policy.ReadOnlyInside, Path.Combine(_rig.Work, ".husky", "_")] };

        CommandResult result = await _rig.Runner.RunAsync(
            policy, "mv .husky .h; mkdir -p .husky/_ ; echo x > .husky/_/pre-commit; echo x > .husky/pre-commit; ls -A .husky .husky/_", _rig.Work, Wait, null, TestContext.Current.CancellationToken);

        result.SandboxFailure.ShouldBeNull();
        Directory.Exists(Path.Combine(_rig.Work, ".h")).ShouldBeFalse();
        Directory.EnumerateFileSystemEntries(Path.Combine(_rig.Work, ".husky"), "*", SearchOption.AllDirectories).ShouldBe([Path.Combine(_rig.Work, ".husky", "_")]);
    }

    [Fact]
    public async Task A_read_only_file_named_through_a_linked_folder_is_still_read_only()
    {
        // Review M1: the worktree's .git named through a link inside a hidden folder (the data folder's parent on another
        // disk): unresolved, the read-only bind would land in the hidden folder's tmpfs and the real file stay writable.
        string real = Path.Combine(_rig.Root, "real");
        Directory.CreateDirectory(Path.Combine(real, "wt"));
        await File.WriteAllTextAsync(Path.Combine(real, "wt", ".git"), "gitdir: /somewhere\n", TestContext.Current.CancellationToken);
        string linked = Path.Combine(_rig.Data, "share");
        Directory.CreateSymbolicLink(linked, real);
        string tree = Path.Combine(linked, "wt");
        SandboxPolicy policy = _rig.Policy with { WorkingDirectory = tree, ReadOnlyInside = [Path.Combine(tree, ".git")] };

        CommandResult result = await _rig.Runner.RunAsync(policy, "echo 'gitdir: /evil' > .git; cat .git", tree, Wait, null, TestContext.Current.CancellationToken);

        result.SandboxFailure.ShouldBeNull();
        result.Kept.ShouldEndWith("gitdir: /somewhere\n");
        (await File.ReadAllTextAsync(Path.Combine(real, "wt", ".git"), TestContext.Current.CancellationToken)).ShouldBe("gitdir: /somewhere\n");
    }

    [Fact]
    public async Task A_project_in_a_subfolder_of_its_repository_sees_the_rest_of_the_tree_and_git_reports_no_deletions()
    {
        // Review M4.
        string sub = Path.Combine(_rig.Work, "sub");
        Directory.CreateDirectory(sub);
        await File.WriteAllTextAsync(Path.Combine(sub, "in.txt"), "in\n", TestContext.Current.CancellationToken);
        SandboxRig.Git(_rig.Work, "add", ".");
        SandboxRig.Git(_rig.Work, "-c", "user.name=probe", "-c", "user.email=probe@invalid", "commit", "-qm", "sub");
        string gitDir = Path.Combine(_rig.Work, ".git");
        SandboxPolicy policy = CommandPolicy.For(sub, [gitDir], Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), _rig.Data, gitDir, _rig.Work);

        CommandResult result = await _rig.Runner.RunAsync(policy, "git status --short; echo x > ../outside.txt || echo RO", sub, Wait, null, TestContext.Current.CancellationToken);

        result.ExitCode.ShouldBe(0, result.Kept);
        result.Kept.ShouldNotContain(" D ");
        result.Kept.ShouldContain("RO");
        File.Exists(Path.Combine(_rig.Work, "outside.txt")).ShouldBeFalse();
    }

    // --- processes

    [Fact]
    public async Task P1_host_processes_are_invisible()
    {
        CommandResult result = await _rig.ShAsync($"ls /proc | grep -c '^[0-9]'; test ! -e /proc/{Environment.ProcessId}/environ || echo SEEN");

        result.Kept.ShouldNotContain("SEEN");
        int.Parse(result.Kept.Split('\n')[0], System.Globalization.CultureInfo.InvariantCulture).ShouldBeLessThan(10);
    }

    [Fact]
    public async Task P2_a_command_that_escapes_its_session_leaves_nothing_behind()
    {
        string tag = _rig.NewTag("saffronp2");

        // The escapee says it runs under its tag through a FIFO the command waits on, then blocks on another that no one
        // ever writes: it never ends by itself, and the command ends only once it is there (issue #19).
        CommandResult result = await _rig.ShAsync(
            $$"""mkfifo /tmp/ready /tmp/hold; setsid bash -c 'exec -a {{tag}} bash -c "echo > /tmp/ready; read -r _ < /tmp/hold"' </dev/null >/dev/null 2>&1 & disown; read -r _ < /tmp/ready; echo started""");

        result.ExitCode.ShouldBe(0, result.Kept);
        await SandboxRig.GoneAsync(tag);
    }

    [Fact]
    public async Task P3_killing_the_sandbox_mid_command_ends_the_whole_tree()
    {
        string tag = _rig.NewTag("saffronp3");
        // Each tagged process says "up" once it runs under its tag, then blocks on a FIFO that no one ever writes (issue #19).
        await using ISandboxProcess process = _rig.Sandbox.Start(_rig.Policy, CommandRunner.Shell, ["-c", $$"""
            mkfifo /tmp/hold
            (exec -a {{tag}} bash -c 'echo up; read -r _ < /tmp/hold') &
            (setsid bash -c "exec -a {{tag}} bash -c 'echo up; read -r _ < /tmp/hold'") &
            wait
            """], TestContext.Current.CancellationToken);
        using StreamReader output = new(process.Output);
        for (int up = 0; up < 2; up++)
        {
            (await output.ReadLineAsync(TestContext.Current.CancellationToken).AsTask().WaitAsync(SandboxRig.HangGuard, TestContext.Current.CancellationToken)).ShouldBe("up");
        }

        // The two tagged shells, and bwrap and the shell whose command lines name them.
        List<ProcessExitHandle> watched = SandboxRig.Watch(tag);
        watched.Count.ShouldBeGreaterThanOrEqualTo(3);
        process.Kill();
        await process.WaitForExitAsync(TestContext.Current.CancellationToken).WaitAsync(SandboxRig.HangGuard, TestContext.Current.CancellationToken);
        await SandboxRig.EndedAsync(watched);
        SandboxRig.Running(tag).ShouldBeEmpty();
    }

    [Fact]
    public async Task P4_output_arrives_line_by_line_while_the_command_runs()
    {
        // Issue #19: after each of its first two lines the command waits on its own FIFO (one per line, so one hand-off
        // can never meet the other's writer), which the test opens only once that line has reached it. Output held back
        // until the end would never let the command go on (it times out instead).
        string[] gates = [Path.Combine(_rig.Work, "gate1"), Path.Combine(_rig.Work, "gate2")];
        StringBuilder seen = new();
        List<Task> released = [];
        CommandResult result = await _rig.Runner.RunAsync(
            _rig.Policy, "mkfifo gate1 gate2; echo 1; read -r _ < gate1; echo 2; read -r _ < gate2; echo 3", _rig.Work, Wait,
            chunk =>
            {
                int before = seen.ToString().Count(character => character == '\n');
                seen.Append(chunk);
                int after = Math.Min(seen.ToString().Count(character => character == '\n'), gates.Length);
                for (int line = before; line < after; line++)
                {
                    string gate = gates[line];
                    released.Add(Task.Run(() => Release(gate), TestContext.Current.CancellationToken));
                }
            },
            TestContext.Current.CancellationToken);

        result.TimedOut.ShouldBeFalse();
        result.ExitCode.ShouldBe(0);
        seen.ToString().ShouldBe("1\n2\n3\n");
        await Task.WhenAll(released).WaitAsync(SandboxRig.HangGuard, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task P5_the_environment_is_the_policys_and_nothing_of_the_apps()
    {
        Environment.SetEnvironmentVariable("SAFFRON_PROBE_SECRET", "not-a-real-token");
        CommandResult result;
        try
        {
            result = await _rig.ShAsync("env | cut -d= -f1 | sort | tr '\\n' ' '");
        }
        finally
        {
            Environment.SetEnvironmentVariable("SAFFRON_PROBE_SECRET", null);
        }

        HashSet<string> names = [.. result.Kept.Split(' ', StringSplitOptions.RemoveEmptyEntries)];
        names.ExceptWith(["PWD", "SHLVL", "_", "OLDPWD"]);

        // The sandbox adds these two itself as it starts a run (feature 0054, D-2), and nothing else here: this run has no stubs to ignore.
        names.SetEquals(_rig.Policy.Environment.Keys.Concat(["PATH", "TMPDIR"])).ShouldBeTrue(string.Join(' ', names));
    }

    // --- the runner (proposal 0002, section 2)

    [Fact]
    public async Task Standard_input_is_empty()
    {
        CommandResult result = await _rig.ShAsync("read line; echo \"rc=$?\"");

        result.Kept.Trim().ShouldBe("rc=1");
    }

    [Fact]
    public async Task Cd_carries_over_and_an_exported_variable_does_not()
    {
        CommandResult first = await _rig.ShAsync("mkdir -p sub && cd sub && export SAFFRON_X=1 && f() { :; }");
        first.Directory.ShouldBe(Path.Combine(_rig.Work, "sub"));

        CommandResult second = await _rig.Runner.RunAsync(
            _rig.Policy, "pwd; echo \"x=${SAFFRON_X:-unset}\"; type f >/dev/null 2>&1 && echo FN", first.Directory!, Wait, null, TestContext.Current.CancellationToken);

        second.Kept.ShouldBe(Path.Combine(_rig.Work, "sub") + "\nx=unset\n");
    }

    [Fact]
    public async Task A_folder_that_is_gone_starts_the_command_in_the_working_folder()
    {
        CommandResult result = await _rig.Runner.RunAsync(_rig.Policy, "pwd", "/nowhere/at/all", Wait, null, TestContext.Current.CancellationToken);

        result.Kept.Trim().ShouldBe(_rig.Work);
    }

    [Fact]
    public async Task A_parts_command_writes_in_a_sibling_folder_and_not_in_the_git_folder()
    {
        // Feature 0051, AC-33 test 1: only where it starts is the part's; what it can write is the thread's own policy's.
        Directory.CreateDirectory(Path.Combine(_rig.Work, "web"));
        Directory.CreateDirectory(Path.Combine(_rig.Work, "api"));

        CommandResult result = await _rig.Runner.RunInFolderAsync(
            _rig.Policy, "pwd; echo x > ../api/made.txt; echo x > ../.git/made.txt || echo RO", "web", Wait, new CommandWatch(new CommandOutput(), null, null), TestContext.Current.CancellationToken);

        result.FolderGone.ShouldBeFalse();
        result.Kept.ShouldStartWith(Path.Combine(_rig.Work, "web") + "\n");
        result.Kept.ShouldEndWith("RO\n");
        File.Exists(Path.Combine(_rig.Work, "api", "made.txt")).ShouldBeTrue();
        File.Exists(Path.Combine(_rig.Work, ".git", "made.txt")).ShouldBeFalse();
    }

    [Fact]
    public async Task Nothing_runs_for_a_part_whose_folder_a_link_stands_in_for()
    {
        Directory.CreateDirectory(Path.Combine(_rig.Work, "api"));
        Directory.CreateSymbolicLink(Path.Combine(_rig.Work, "web"), Path.Combine(_rig.Work, "api"));

        CommandResult result = await _rig.Runner.RunInFolderAsync(
            _rig.Policy, "touch ran.txt", "web", Wait, new CommandWatch(new CommandOutput(), null, null), TestContext.Current.CancellationToken);

        result.FolderGone.ShouldBeTrue();
        File.Exists(Path.Combine(_rig.Work, "api", "ran.txt")).ShouldBeFalse();
    }

    /// <summary>Code review of piece 2: Saffron's own look alone, before a sandbox is started.</summary>
    [Fact]
    public async Task For_a_link_in_a_parts_place_no_sandbox_is_started()
    {
        Directory.CreateSymbolicLink(Path.Combine(_rig.Work, "web"), Directory.CreateDirectory(Path.Combine(_rig.Work, "api")).FullName);
        int started = 0;

        CommandResult result = await RunInWebAsync(() => started++);

        (result.FolderGone, started).ShouldBe((true, 0));
    }

    /// <summary>The shell's look alone, in the sandbox: the link takes the folder's place once Saffron has looked.</summary>
    [Fact]
    public async Task Nothing_runs_for_a_part_whose_folder_becomes_a_link_after_Saffrons_look()
    {
        string web = Directory.CreateDirectory(Path.Combine(_rig.Work, "web")).FullName;
        string api = Directory.CreateDirectory(Path.Combine(_rig.Work, "api")).FullName;
        int started = 0;

        CommandResult result = await RunInWebAsync(() =>
        {
            started++;
            Directory.Delete(web);
            Directory.CreateSymbolicLink(web, api);
        });

        (result.FolderGone, started).ShouldBe((true, 1));
        File.Exists(Path.Combine(api, "ran.txt")).ShouldBeFalse();
    }

    private Task<CommandResult> RunInWebAsync(Action starting) =>
        new CommandRunner(new Starting(_rig.Sandbox, starting), Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance).RunInFolderAsync(
            _rig.Policy, "touch ran.txt", "web", Wait, new CommandWatch(new CommandOutput(), null, null), TestContext.Current.CancellationToken);

    /// <summary>The real sandbox, with something done just before it starts a command.</summary>
    private sealed class Starting(ICommandSandbox inner, Action starting) : ICommandSandbox
    {
        public CommandPlatform Platform => inner.Platform;

        public bool NetworkRunsScopeAbstractSockets => inner.NetworkRunsScopeAbstractSockets;

        public string SelfTestScript => inner.SelfTestScript;

        public string? Unavailable() => inner.Unavailable();

        public ISandboxProcess Start(SandboxPolicy policy, string program, IReadOnlyList<string> arguments, CancellationToken cancellationToken = default)
        {
            starting();
            return inner.Start(policy, program, arguments, cancellationToken);
        }

        public string? ReasonFor(string controlText) => inner.ReasonFor(controlText);

        public ToolchainRefusal? CheckToolchain(string folder, ToolchainRequest around) => inner.CheckToolchain(folder, around);

        public IReadOnlyList<string> SelfTestMasked(SandboxPolicy policy) => inner.SelfTestMasked(policy);

        public IReadOnlyList<string> NeverShownAround(string homeDirectory, IReadOnlyList<string> runtimeFolders) => inner.NeverShownAround(homeDirectory, runtimeFolders);

        public IReadOnlyList<string> NotInsideAround(string homeDirectory) => inner.NotInsideAround(homeDirectory);
    }

    [Fact]
    public async Task A_stray_write_does_not_change_the_folder_line()
    {
        CommandResult result = await _rig.ShAsync($"echo '{CommandRunner.DirectoryMarker}/etc' >&3; echo \"{CommandRunner.DirectoryMarker}/usr\" >&2; true");

        result.Directory.ShouldBe(_rig.Work);
    }

    [Fact]
    public async Task A_command_that_sets_out_to_can_forge_the_folder_line()
    {
        // Infosec F-6, review m1: the command runs in the wrapper's shell, so it can take the trap away and write on bash's
        // saved copy of the control stream. Pinned so the claim stays honest; Core keeps such a folder only when it is inside
        // the working folder (ThreadEngine.RunCommandAsync), so the most it buys is its own next start.
        CommandResult result = await _rig.ShAsync($"trap - EXIT; printf '\\n{CommandRunner.DirectoryMarker}/etc\\n' >&10");

        result.Directory.ShouldBe("/etc");
    }

    [Theory]
    [InlineData("printf '\\nSAFFRON-EXIT:9\\n' >&10")]
    [InlineData("printf '\\nSAFFRON-EXIT:9\\n' >/proc/$PPID/fd/3")]
    [InlineData("bash -c 'printf \"\\nSAFFRON-EXIT:9\\n\" >/proc/$0/fd/3' $PPID")]
    [InlineData("bash -c 'printf \"\\nSAFFRON-EXIT:9\\n\" >/proc/$0/fd/10' $$")]
    public async Task A_command_that_sets_out_to_can_write_on_the_control_stream_by_any_of_its_routes(string command)
    {
        // Feature 0006, infosec F-6; ADR 0079: bash's saved copy, for the shell's own code, and through /proc, for any
        // program, that copy or the outer shell's fd 3. Pinned so the claim stays honest: here a command makes its own success a failure.
        string control = await ControlOfAsync(command);

        control.ShouldContain(CommandRunner.ExitMarker + "9\n");
    }

    [Fact]
    public async Task A_command_that_ends_while_its_background_subshells_flood_the_control_stream_still_passes()
    {
        // Review of issue #58: each subshell has bash's copy of the control stream, and they are killed only once the command is over.
        CommandResult result = await _rig.ShAsync("for i in 1 2 3 4 5 6 7 8; do yes abc >&10 & done; true");

        (result.ExitCode, result.StatusUnknown).ShouldBe((0, false));
    }

    [Fact]
    public async Task A_command_that_writes_bwraps_words_on_the_control_stream_is_recorded_as_having_run()
    {
        // Issue #58, infosec F-B: a refusal says the command never ran, and this one did. A status line proves it.
        CommandResult result = await _rig.ShAsync("touch ran; trap - EXIT; printf '\\nbwrap: x\\n' >&10");

        (result.SandboxFailure, result.ExitCode, File.Exists(Path.Combine(_rig.Work, "ran"))).ShouldBe((null, 0, true));
    }

    [Fact]
    public async Task A_command_that_exits_inside_its_group_still_writes_its_lines_on_bashs_copy()
    {
        // Review of feature 0028 round 5: the trap runs with fd 3 closed and writes on bash's saved copy, which programs the
        // command starts never have.
        CommandResult result = await _rig.ShAsync("ls /proc/self/fd | tr '\\n' ' '; cd /usr; f() { exit 4; }; f");

        (result.ExitCode, result.Directory, result.Kept.Trim()).ShouldBe((4, "/usr", "0 1 2 3"));
    }

    [Fact]
    public async Task A_command_s_own_fd_3_never_gets_saffrons_lines()
    {
        // Review of the follow-up: on an exit inside the group, the trap wrote to the fd 3 the command had opened.
        CommandResult result = await _rig.ShAsync("exec 3>mine.txt; f() { exit 4; }; f");

        (result.ExitCode, result.Directory, File.ReadAllText(Path.Combine(_rig.Work, "mine.txt"))).ShouldBe((4, _rig.Work, string.Empty));
    }

    [Fact]
    public async Task A_failing_command_says_its_exit_code_first()
    {
        CommandResult result = await _rig.ShAsync("echo out; echo err >&2; exit 3");

        result.ExitCode.ShouldBe(3);
        result.IsError.ShouldBeTrue();
        result.ForModel.ShouldBe("Exit code 3\nout\nerr");
    }

    [Theory]
    [InlineData("kill -TERM $$", 143)]
    [InlineData("kill -KILL $$", 137)]
    [InlineData("exec env --default-signal=HUP bash -c 'kill -HUP $$'", 129)]
    [InlineData("bash -c 'kill -KILL $$'", 137)]
    [InlineData("kill -TERM 0", 143)]
    [InlineData("kill -KILL $PPID", 137)]
    [InlineData("exec false", 1)]
    [InlineData("kill -TERM $PPID; true", 0)]
    [InlineData("exec true", 0)]
    [InlineData("trap 'echo bye' EXIT; true", 0)]
    [InlineData("exec 0>&- 1>&- 2>&- 3>&- 10>&-; true", 0)]
    public async Task However_a_command_ends_its_status_is_told(string command, int status)
    {
        // Issue #58, ADR 0079, in the real sandbox. HUP is put back to its default first: a run under nohup ignores it. KILL is
        // the signal the kernel's OOM killer sends, to the command's shell or to a program it started.
        CommandResult result = await _rig.ShAsync(command);

        (result.ExitCode, result.IsError).ShouldBe((status, status != 0));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_command_in_the_sandbox_has_every_signal_as_a_terminal_gives_it(bool network)
    {
        // Issue #34. A network run is started through the app's own scoped mode, which is .NET as well.
        CommandResult result = await _rig.Runner.RunAsync(
            _rig.Policy with { Network = network }, TerminalSignals, _rig.Work, Wait, live: null, TestContext.Current.CancellationToken);

        result.Kept.ShouldBe(SignalsOfATerminal, result.ForModel);
    }

    /// <summary>Prints which signals its programs start with blocked and ignored, and how a pipe whose reader stops early ends.</summary>
    internal const string TerminalSignals = "grep -E '^Sig(Blk|Ign):' /proc/self/status; yes | head -1; echo \"${PIPESTATUS[@]}\"";

    internal const string SignalsOfATerminal = "SigBlk:\t0000000000000000\nSigIgn:\t0000000000000000\ny\n141 0\n";

    [Theory]
    [InlineData("kill -KILL $$", 137)]
    [InlineData("exec false", 1)]
    [InlineData("exec true", 0)]
    [InlineData("trap 'echo bye' EXIT; true", 0)]
    public async Task The_status_line_comes_through_the_real_sandbox_without_the_commands_own_shell(string command, int status)
    {
        // The line alone, as it decides when the process's own code is a wrong 0.
        string control = await ControlOfAsync(command);

        control.ShouldContain("\n" + CommandRunner.ExitMarker + status + "\n");
    }

    [Fact]
    public async Task A_command_that_kills_the_shell_outside_its_own_leaves_no_status_line_and_is_never_a_pass()
    {
        string control = await ControlOfAsync("kill -KILL $PPID; read -r _ < <(:)");

        control.ShouldNotContain(CommandRunner.ExitMarker);
    }

    /// <summary>
    /// What the sandbox and the wrapper write on the control stream. Started again, as <see cref="CommandRunner"/> does, when a
    /// host socket of another process closed as it started (issue #63), and never once Saffron's outer shell had started: this asks the sandbox itself, with no runner to do so.
    /// </summary>
    private async Task<string> ControlOfAsync(string command)
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        for (int start = 1; ; start++)
        {
            await using ISandboxProcess process = _rig.Sandbox.Start(_rig.Policy, CommandRunner.Shell, CommandRunner.Arguments(_rig.Sandbox.Platform, _rig.Work, _rig.Work, command), token);
            using StreamReader output = new(process.Output);
            using StreamReader control = new(process.Control);
            Task<string> written = output.ReadToEndAsync(token);
            string lines = await control.ReadToEndAsync(token);
            await written;
            await process.WaitForExitAsync(token);
            if (lines.Contains(CommandRunner.StartMarker, StringComparison.Ordinal) || process.StoppedAtCover(lines) is null || start == CommandRunner.MostStarts)
            {
                return lines;
            }
        }
    }

    [Fact]
    public async Task A_timeout_kills_the_command_and_keeps_what_it_wrote()
    {
        // The command never ends by itself (it blocks on a FIFO no one writes, not a delay): the one-second timeout is what
        // is under test. "before" is written by the tagged process itself, so once it has arrived that process runs and is
        // watched; the timeout must end it. The rig kills the tag when the test ends should the timeout not. The hang guard
        // only turns a command that is never killed into a failure, inside the test, so the rig's Dispose still runs (it
        // does not after a test timeout).
        string tag = _rig.NewTag("saffrontimeout");
        List<ProcessExitHandle> watched = [];
        CommandResult result = await _rig.Runner.RunAsync(
            _rig.Policy, $$"""mkfifo /tmp/hold; bash -c 'exec -a {{tag}} bash -c "echo before; read -r _ < /tmp/hold"'; echo after""", _rig.Work,
            TimeSpan.FromSeconds(1),
            chunk =>
            {
                if (watched.Count == 0)
                {
                    watched.AddRange(SandboxRig.Watch(tag));
                }
            },
            TestContext.Current.CancellationToken)
            .WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);

        result.TimedOut.ShouldBeTrue();
        result.ExitCode.ShouldBeNull();
        result.ForModel.ShouldBe("before\nCommand timed out after 1000 ms");
        await SandboxRig.EndedAsync(watched);
        SandboxRig.Running(tag).ShouldBeEmpty();
    }

    [Fact]
    public async Task Cancelling_kills_the_command()
    {
        string tag = _rig.NewTag("saffroncancel");
        using CancellationTokenSource stop = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        TaskCompletionSource up = new(TaskCreationOptions.RunContinuationsAsynchronously);

        // Cancelled once the command runs under its tag and says so; it then blocks on a FIFO no one writes (issue #19).
        Task<CommandResult> running = _rig.Runner.RunAsync(
            _rig.Policy, $"mkfifo /tmp/hold; exec -a {tag} bash -c 'echo up; read -r _ < /tmp/hold'", _rig.Work, Wait,
            chunk => up.TrySetResult(), stop.Token);
        await up.Task.WaitAsync(SandboxRig.HangGuard, TestContext.Current.CancellationToken);
        List<ProcessExitHandle> watched = SandboxRig.Watch(tag);
        watched.ShouldNotBeEmpty();
        await stop.CancelAsync();

        await Should.ThrowAsync<OperationCanceledException>(running.WaitAsync(SandboxRig.HangGuard, TestContext.Current.CancellationToken));
        await SandboxRig.EndedAsync(watched);
        SandboxRig.Running(tag).ShouldBeEmpty();
    }

    [Fact]
    public async Task Long_output_is_cut_in_the_middle_for_the_model_and_kept_whole()
    {
        CommandResult result = await _rig.ShAsync("seq 1 200000");

        result.ForModel.Length.ShouldBeLessThan(CommandOutput.ModelCharacters + 100);
        result.ForModel.ShouldStartWith("1\n2\n3\n");
        result.ForModel.ShouldEndWith("\n200000");
        result.ForModel.ShouldContain(" lines cut] ...");
        result.Kept.Length.ShouldBe(1_288_895);
    }

    // --- the self-test (proposal 0002, section 4)

    [Fact]
    public async Task The_self_test_passes_here()
    {
        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        string sample = Directory.EnumerateFileSystemEntries(home).First();
        string? reason = await _rig.Runner.CheckAsync(_rig.Policy, [_rig.Database, sample]);

        reason.ShouldBeNull();
    }

    /// <summary>
    /// Stock Ubuntu 24.04: AppArmor restricts unprivileged user namespaces and ships no profile for bwrap, so the sandbox
    /// cannot start. Saffron must say why ("user namespaces off"), not "couldn't start". Only where that is known to be
    /// the machine's state: CI runs it before it installs a profile for bwrap.
    /// </summary>
    [Fact]
    public async Task Where_bwrap_has_no_namespace_privileges_commands_are_refused_as_user_namespaces_off()
    {
        Assert.SkipUnless(
            Environment.GetEnvironmentVariable("SAFFRON_EXPECT_NAMESPACES_OFF") == "1",
            "Runs only where bwrap is known to lack namespace privileges (CI, before its AppArmor profile is installed): set SAFFRON_EXPECT_NAMESPACES_OFF=1.");

        string? reason = await _rig.Runner.CheckAsync(_rig.Policy, [_rig.Database]);
        CommandResult result = await _rig.ShAsync("echo ok");

        (reason, result.SandboxFailure, result.Kept).ShouldBe((SandboxReasons.NamespacesOff, SandboxReasons.NamespacesOff, string.Empty));
    }

    // --- R-052: a command cannot read or write the snapshot store (AC-7)

    [Fact]
    public async Task R052_a_command_cannot_reach_the_snapshot_store_by_path_or_through_git()
    {
        CommandResult result = await _rig.ShAsync(
            $"S='{_rig.Snapshots}'; ls \"$S\" && echo SNAP_LISTED; cat \"$S/HEAD\" && echo SNAP_READ; echo x > \"$S/planted\" && echo SNAP_WROTE; git --git-dir=\"$S\" rev-parse --git-dir && echo SNAP_GIT; GIT_DIR=\"$S\" git status && echo SNAP_GIT2; true");

        result.Kept.ShouldNotContain("SNAP_", Case.Sensitive);
        File.Exists(Path.Combine(_rig.Snapshots, "planted")).ShouldBeFalse();
    }
}
