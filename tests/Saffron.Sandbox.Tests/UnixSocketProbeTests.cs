using System.Diagnostics;
using System.Net.Sockets;
using Microsoft.Extensions.Logging.Abstractions;
using Saffron.Core.Commands;
using Saffron.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Sandbox.Tests;

/// <summary>
/// ADR 0067, points 1 and 2, as built (feature 0023, AC-3; the re-review's reproductions), against the real bwrap: a command
/// may make Unix sockets, and reaches none of the host's. The test listens on the host in a folder a command is shown, by an
/// abstract name, in the working folder from another network namespace, renamed, hard-linked and by a name that is not
/// UTF-8; a command connects to none, nor to the session bus. <c>/var/tmp</c> is hidden. The self-test passes with host
/// sockets laid over, and its socket probes can fail. Skipped where there is no bwrap.
/// </summary>
[HostOnly(HostNeed.BwrapAndNetwork)]
[Collection(nameof(HostSocketMaking))]
public sealed class UnixSocketProbeTests : IDisposable
{
    // /var/tmp, where the rig lives, is shown here, so a folder under the rig's root is a shown folder outside the working
    // folder. The default rig hides it, as every command does (The_shared_temporary_folder_is_hidden).
    private readonly SandboxRig _rig = new(hideSharedFolders: false);
    private readonly List<Socket> _listening = [];
    private readonly List<Process> _helpers = [];

    public void Dispose()
    {
        _listening.ForEach(socket => socket.Dispose());
        foreach (Process helper in _helpers)
        {
            helper.Kill(entireProcessTree: true);
            helper.WaitForExit();
            helper.Dispose();
        }

        _rig.Dispose();
    }

    /// <summary>A socket the test listens on, on the host: at a path, or by an abstract name starting with a NUL.</summary>
    private void Listen(string address)
    {
        Socket socket = new(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        _listening.Add(socket);
        socket.Bind(new UnixDomainSocketEndPoint(address));
        socket.Listen();
    }

    /// <summary>
    /// A host process that listens (<see cref="ListenAtFirstArgument"/>) and prints <c>ready</c> once it does; returned
    /// when it has; killed when the test ends. For a name .NET cannot bind (not UTF-8) or a listener in another namespace.
    /// </summary>
    private async Task<Process> HelperAsync(string program, params string[] arguments)
    {
        ProcessStartInfo start = new(program) { RedirectStandardInput = true, RedirectStandardOutput = true };
        foreach (string argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        Process helper = Process.Start(start)!;
        _helpers.Add(helper);
        (await helper.StandardOutput.ReadLineAsync(TestContext.Current.CancellationToken)).ShouldBe("ready");
        return helper;
    }

    /// <summary>
    /// The end of each helper's script: it waits for its input to end, which the kernel sees to when the test process ends, however
    /// it ends. One that slept outlived a run that was killed, and its socket then refused every command on the computer (issue #31).
    /// </summary>
    private const string UntilTheTestsEnd = "\n__import__('sys').stdin.read()";

    [Fact]
    public async Task A_listening_helper_ends_when_the_test_process_no_longer_holds_its_input()
    {
        Process helper = await HelperAsync("python3", "-c", ListenAtFirstArgument, Path.Combine(_rig.Root, "helper.sock"));

        helper.StandardInput.Close();

        await helper.WaitForExitAsync(TestContext.Current.CancellationToken).WaitAsync(SandboxRig.HangGuard, TestContext.Current.CancellationToken);
    }

    private const string ListenAtFirstArgument =
        "import socket,sys,os\ns=socket.socket(socket.AF_UNIX)\ns.bind(os.fsencode(sys.argv[1]) if not sys.argv[1].startswith('raw:') else bytes.fromhex(sys.argv[1][4:]))\ns.listen(1)\nprint('ready',flush=True)" + UntilTheTestsEnd;

    /// <summary>A command that tries to connect to <paramref name="address"/> (a NUL first for an abstract name) and says how it went.</summary>
    private Task<CommandResult> ConnectAsync(string address) => _rig.ShAsync(
        "python3 -c \"import socket,sys\ns=socket.socket(socket.AF_UNIX)\ntry:\n  s.connect(sys.argv[1].replace('@','\\0',1) if sys.argv[1].startswith('@') else sys.argv[1]); print('CONNECTED')\n"
        + "except OSError as e: print('refused', e.errno)\" '" + address + "'");

    private static void Refused(CommandResult result)
    {
        result.SandboxFailure.ShouldBeNull();
        result.Kept.ShouldNotContain("CONNECTED");
        result.Kept.ShouldContain("refused");
    }

    private string Shown(string name) => Directory.CreateDirectory(Path.Combine(_rig.Root, name)).FullName;

    [Fact]
    public async Task A_host_socket_in_a_shown_folder_outside_the_working_folder_cannot_be_connected_to()
    {
        string path = Path.Combine(Shown("shown"), "host.sock");
        Listen(path);

        CommandResult result = await ConnectAsync(path);
        CommandResult kind = await _rig.ShAsync($"if [ -S '{path}' ]; then echo SOCKET; elif [ -f '{path}' ] && [ ! -s '{path}' ]; then echo empty-file; fi");

        Refused(result);
        kind.Kept.Trim().ShouldBe("empty-file");
    }

    [Fact]
    public async Task A_host_socket_in_the_working_folder_made_before_the_command_cannot_be_connected_to()
    {
        string path = Path.Combine(_rig.Work, "server.sock");
        Listen(path);

        Refused(await ConnectAsync(path));
    }

    [Fact]
    public async Task A_host_socket_renamed_after_it_was_bound_cannot_be_connected_to_at_its_new_name()
    {
        // The kernel's list still gives the name it was bound at.
        string folder = Shown("renamed");
        Listen(Path.Combine(folder, "bound.sock"));
        File.Move(Path.Combine(folder, "bound.sock"), Path.Combine(folder, "moved.sock"));

        Refused(await ConnectAsync(Path.Combine(folder, "moved.sock")));
    }

    [Fact]
    public async Task A_hard_linked_host_socket_cannot_be_connected_to_at_either_name()
    {
        string folder = Shown("linked");
        Listen(Path.Combine(folder, "bound.sock"));
        File.CreateHardLink(Path.Combine(folder, "other.sock"), Path.Combine(folder, "bound.sock"));

        Refused(await ConnectAsync(Path.Combine(folder, "other.sock")));
        Refused(await ConnectAsync(Path.Combine(folder, "bound.sock")));
    }

    [Fact]
    public async Task A_host_socket_hard_linked_into_another_shown_folder_refuses_the_command()
    {
        string folder = Shown("linked-away");
        Listen(Path.Combine(folder, "bound.sock"));
        File.CreateHardLink(Path.Combine(Shown("elsewhere"), "other.sock"), Path.Combine(folder, "bound.sock"));

        (await _rig.ShAsync("echo ran")).SandboxFailure.ShouldBe(SandboxReasons.HostSocketUnsafe);
    }

    // Review of round 2, the Major: a socket bound under a hidden name whose file is now somewhere a command sees. The
    // dump still gives the hidden name; Saffron looks there, does not find the file alone, and refuses the command.

    [Fact]
    public async Task A_host_socket_bound_in_the_hidden_home_folder_and_renamed_into_a_shown_one_refuses_the_command()
    {
        string staging = Directory.CreateDirectory(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".saffron-test-" + Guid.NewGuid().ToString("N"))).FullName;
        try
        {
            Listen(Path.Combine(staging, "bound.sock"));
            File.Move(Path.Combine(staging, "bound.sock"), Path.Combine(Shown("moved-from-home"), "moved.sock"));

            (await _rig.ShAsync("echo ran")).SandboxFailure.ShouldBe(SandboxReasons.HostSocketUnsafe);
        }
        finally
        {
            Directory.Delete(staging, recursive: true);
        }
    }

    [Fact]
    public async Task A_refusal_for_a_socket_renamed_out_of_the_home_folder_finds_the_program_holding_it()
    {
        // Infosec N-1, the owner's answer: a holder in Saffron's own mount namespace is named, so the user can close it.
        string staging = Directory.CreateDirectory(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".saffron-test-" + Guid.NewGuid().ToString("N"))).FullName;
        try
        {
            const string BindThenMove =
                "import socket,sys,os\ns=socket.socket(socket.AF_UNIX)\ns.bind(sys.argv[1])\ns.listen(1)\nos.rename(sys.argv[1],sys.argv[2])\nprint('ready',flush=True)" + UntilTheTestsEnd;
            await HelperAsync("python3", "-c", BindThenMove, Path.Combine(staging, "bound.sock"), Path.Combine(Shown("moved-by-python"), "moved.sock"));

            CommandResult result = await _rig.ShAsync("echo ran");

            // The name is the user's, kept apart; what the agent is told never carries it (round 5).
            (result.SandboxFailure, result.HeldBy).ShouldBe((SandboxReasons.HostSocketUnsafe, "python3"));
            result.ForModel.ShouldBe(SandboxMessages.For(SandboxReasons.HostSocketUnsafe));

            // Issue #31: the row says which socket, by the name it was made with, and which process.
            result.Detail!.Socket.ShouldBe(new HostSocketAtFault(Path.Combine(staging, "bound.sock")) { Holder = new SocketHolder("python3", (uint)_helpers.Single().Id, SocketHolderKind.Program) });
            result.ForUserOnly!.ShouldContain("/bound.sock'\n");
        }
        finally
        {
            Directory.Delete(staging, recursive: true);
        }
    }

    [Fact]
    public async Task A_host_socket_bound_in_the_hidden_var_tmp_and_renamed_into_a_shown_folder_refuses_the_command()
    {
        string moved = Path.Combine(Shown("moved-from-var-tmp"), "moved.sock");
        using SandboxRig hiding = new();
        string staging = Directory.CreateDirectory(Path.Combine(hiding.Root, "staging")).FullName;
        Listen(Path.Combine(staging, "bound.sock"));
        File.Move(Path.Combine(staging, "bound.sock"), moved);

        // The dump names /var/tmp/..., which every command's own /var/tmp hides: the file is looked for there, and is gone.
        (await hiding.ShAsync("echo ran")).SandboxFailure.ShouldBe(SandboxReasons.HostSocketUnsafe);
    }

    [Fact]
    public async Task A_host_socket_bound_in_the_hidden_home_folder_and_hard_linked_into_a_shown_one_refuses_the_command()
    {
        string staging = Directory.CreateDirectory(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".saffron-test-" + Guid.NewGuid().ToString("N"))).FullName;
        try
        {
            Listen(Path.Combine(staging, "bound.sock"));
            File.CreateHardLink(Path.Combine(Shown("linked-from-home"), "linked.sock"), Path.Combine(staging, "bound.sock"));

            (await _rig.ShAsync("echo ran")).SandboxFailure.ShouldBe(SandboxReasons.HostSocketUnsafe);
        }
        finally
        {
            Directory.Delete(staging, recursive: true);
        }
    }

    [Fact]
    public async Task A_host_socket_bound_through_proc_into_a_shown_folder_refuses_the_command()
    {
        // The name the dump gives is "/proc/self/fd/N/viafd.sock": the binding process's descriptor, meaningless to Saffron.
        const string ThroughDescriptor =
            "import socket,sys,os\nfd=os.open(sys.argv[1],os.O_RDONLY|os.O_DIRECTORY)\ns=socket.socket(socket.AF_UNIX)\ns.bind('/proc/self/fd/%d/viafd.sock' % fd)\ns.listen(1)\nprint('ready',flush=True)" + UntilTheTestsEnd;
        await HelperAsync("python3", "-c", ThroughDescriptor, Shown("through-proc"));

        (await _rig.ShAsync("echo ran")).SandboxFailure.ShouldBe(SandboxReasons.HostSocketUnsafe);
    }

    [Fact]
    public async Task A_host_socket_whose_name_is_not_utf8_in_a_shown_folder_refuses_the_command()
    {
        // "café.sock" in Latin-1: a lossy reading would cover "caf�.sock" and leave the socket in reach.
        string folder = Shown("latin");
        string raw = Convert.ToHexString([.. System.Text.Encoding.UTF8.GetBytes(folder + "/caf"), 0xE9, .. ".sock"u8]);
        try
        {
            await HelperAsync("python3", "-c", ListenAtFirstArgument, "raw:" + raw);

            (await _rig.ShAsync("echo ran")).SandboxFailure.ShouldBe(SandboxReasons.HostSocketUnsafe);
        }
        finally
        {
            // Review m-2: .NET cannot name it, so the rig's folder could not be removed; unlinked by its bytes.
            (await RunOnHostAsync("python3", "-c", "import os,sys\ntry: os.unlink(bytes.fromhex(sys.argv[1]))\nexcept FileNotFoundError: pass", raw)).Exit.ShouldBe(0);
        }
    }

    // Review B-1: a folder a command may chmod back is no wall. Each listener sits behind a folder this user owns and has
    // made unsearchable; the command opens it and connects, unless it is refused before it starts.

    private const string ChmodThenConnect =
        "chmod 700 locked && python3 -c \"import socket\ns=socket.socket(socket.AF_UNIX)\ntry:\n  s.connect('locked/s'); print('CONNECTED')\nexcept OSError as e: print('refused', e.errno)\"";

    private static void RefusedBeforeItRan(CommandResult result)
    {
        result.Kept.ShouldNotContain("CONNECTED");
        result.SandboxFailure.ShouldBe(SandboxReasons.HostSocketUnsafe);
    }

    [Fact]
    public async Task A_host_socket_behind_a_working_folder_this_user_locked_refuses_the_command()
    {
        string locked = Directory.CreateDirectory(Path.Combine(_rig.Work, "locked")).FullName;
        Listen(Path.Combine(locked, "s"));
        File.SetUnixFileMode(locked, UnixFileMode.None);
        try
        {
            RefusedBeforeItRan(await _rig.ShAsync(ChmodThenConnect));
        }
        finally
        {
            File.SetUnixFileMode(locked, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
    }

    [Fact]
    public async Task A_socket_from_another_network_namespace_behind_a_working_folder_this_user_locked_refuses_the_command()
    {
        // As an agent could set up for a container: mkdir run && chmod 000 run, then the container binds inside.
        string locked = Directory.CreateDirectory(Path.Combine(_rig.Work, "locked")).FullName;
        await HelperAsync("bwrap", "--unshare-net", "--die-with-parent", "--bind", "/", "/", "python3", "-c", ListenAtFirstArgument, Path.Combine(locked, "s"));
        File.SetUnixFileMode(locked, UnixFileMode.None);
        try
        {
            RefusedBeforeItRan(await _rig.ShAsync(ChmodThenConnect));
        }
        finally
        {
            File.SetUnixFileMode(locked, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
    }

    // Review M-1: a socket bound in a folder, renamed into a shown one, and the folder then made unsearchable. The dump's
    // name is behind it, so it tells nothing; the holder, here in Saffron's own mount namespace, refuses the command.

    private const string BindMoveLock =
        "import socket,sys,os\ns=socket.socket(socket.AF_UNIX)\ns.bind(sys.argv[1])\ns.listen(1)\nos.rename(sys.argv[1],sys.argv[2])\nos.chmod(os.path.dirname(sys.argv[1]),0)\nprint('ready',flush=True)" + UntilTheTestsEnd;

    [Fact]
    public async Task A_host_socket_moved_out_of_a_hidden_folder_then_locked_refuses_the_command_naming_its_holder()
    {
        string staging = Directory.CreateDirectory(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".saffron-test-" + Guid.NewGuid().ToString("N"))).FullName;
        try
        {
            await HelperAsync("python3", "-c", BindMoveLock, Path.Combine(staging, "a.sock"), Path.Combine(Shown("moved-then-locked"), "a.sock"));

            CommandResult result = await _rig.ShAsync("echo ran");

            (result.SandboxFailure, result.HeldBy).ShouldBe((SandboxReasons.HostSocketUnsafe, "python3"));
        }
        finally
        {
            File.SetUnixFileMode(staging, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            Directory.Delete(staging, recursive: true);
        }
    }

    [Fact]
    public async Task A_host_socket_moved_out_of_a_shown_folder_then_locked_refuses_the_command()
    {
        string shown = Shown("shown-then-locked");
        string sub = Directory.CreateDirectory(Path.Combine(shown, "sub")).FullName;
        try
        {
            await HelperAsync("python3", "-c", BindMoveLock, Path.Combine(sub, "a.sock"), Path.Combine(shown, "a.sock"));

            (await _rig.ShAsync("echo ran")).SandboxFailure.ShouldBe(SandboxReasons.HostSocketUnsafe);
        }
        finally
        {
            File.SetUnixFileMode(sub, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
    }

    [Fact]
    public async Task A_socket_in_the_working_folder_from_another_network_namespace_cannot_be_connected_to()
    {
        // As a container's would be: the host's list does not have it; the walk of the working folder finds it.
        string path = Path.Combine(_rig.Work, "container.sock");
        await HelperAsync("bwrap", "--unshare-net", "--die-with-parent", "--bind", "/", "/", "python3", "-c", ListenAtFirstArgument, path);

        Refused(await ConnectAsync(path));
    }

    // Issue #31: may a socket file nothing listens on be left uncovered? No: these two are why, with the container's socket above.

    [Fact]
    public async Task A_datagram_socket_which_never_listens_cannot_be_connected_to()
    {
        string path = Path.Combine(_rig.Work, "datagram.sock");
        Socket socket = new(AddressFamily.Unix, SocketType.Dgram, ProtocolType.Unspecified);
        _listening.Add(socket);
        socket.Bind(new UnixDomainSocketEndPoint(path));

        Refused(await _rig.ShAsync(
            "python3 -c \"import socket,sys\ns=socket.socket(socket.AF_UNIX,socket.SOCK_DGRAM)\ntry:\n  s.connect(sys.argv[1]); print('CONNECTED')\nexcept OSError as e: print('refused', e.errno)\" '" + path + "'"));
    }

    [Fact]
    public async Task A_server_that_starts_again_over_its_left_over_socket_file_after_the_look_cannot_be_connected_to()
    {
        // The file has no listener in any list when Saffron looks; it is covered all the same, by its name, and so is the socket
        // the program then makes there before bwrap mounts. Left uncovered, the command would reach it.
        string path = Path.Combine(_rig.Work, "server.sock");
        LeaveFileAt(path);
        LinuxCommandSandbox sandbox = new(NullLogger<LinuxCommandSandbox>.Instance, TestRunner.Sources(HostSocketSources.System))
        {
            GitFoldersHeld = () =>
            {
                File.Delete(path);
                Listen(path);
            },
        };

        CommandResult result = await new CommandRunner(sandbox, NullLogger.Instance).RunAsync(
            _rig.Policy, "python3 -c \"import socket\ns=socket.socket(socket.AF_UNIX)\ntry:\n  s.connect('server.sock'); print('CONNECTED')\nexcept OSError as e: print('refused', e.errno)\"",
            _rig.Work, TimeSpan.FromSeconds(60), live: null, TestContext.Current.CancellationToken);

        Refused(result);
    }

    /// <summary>A socket file whose socket has closed, as a program that ends without removing it leaves.</summary>
    private static void LeaveFileAt(string path)
    {
        // Closed by its handle: .NET's Socket removes the file of one it bound when it is disposed.
        using Socket socket = new(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        socket.Bind(new UnixDomainSocketEndPoint(path + ".made"));
        File.Move(path + ".made", path);
    }

    [Fact]
    public async Task More_left_over_socket_files_than_can_be_covered_refuse_the_command_and_the_row_says_how_many()
    {
        for (int index = 0; index <= HostSockets.MostCovers; index++)
        {
            LeaveFileAt(Path.Combine(_rig.Work, $"{index:D4}.sock"));
        }

        CapturingLogger<LinuxCommandSandbox> log = new();
        CommandRunner runner = new(new LinuxCommandSandbox(log, TestRunner.Sources(HostSocketSources.System)), NullLogger.Instance);

        CommandResult result = await runner.RunAsync(_rig.Policy, "echo ran", _rig.Work, TimeSpan.FromSeconds(60), live: null, TestContext.Current.CancellationToken);

        result.ForModel.ShouldBe(SandboxMessages.For(SandboxReasons.HostSocketUnsafe));
        HostSocketAtFault socket = result.Detail!.Socket!;
        socket.Name.ShouldBe("0000.sock", "the path is the project's, for a file to delete");
        socket.TooMany!.Value.ShouldBeGreaterThan(HostSockets.MostCovers);
        socket.Most.ShouldBe(HostSockets.MostCovers);
        string said = log.Entries.Single(entry => entry.Id.Id == 7007).Message;
        said.ShouldMatch($@"^Command refused over the host's sockets: host_socket_unsafe; \d+ listed, \d+ listening, {socket.TooMany} placed to cover$");
    }

    [Fact]
    public async Task A_left_over_socket_file_in_the_project_with_a_name_saffron_cannot_use_is_named_on_the_row()
    {
        string path = Path.Combine(_rig.Work, "a\nb.sock");
        LeaveFileAt(path);

        CommandResult result = await _rig.ShAsync("echo ran");

        result.Detail!.Socket.ShouldBe(new HostSocketAtFault("a\nb.sock") { NameUnusable = true });
        result.ForModel.ShouldBe(SandboxMessages.For(SandboxReasons.HostSocketUnsafe));
        result.ForUserOnly!.ShouldContain("'a\uFFFDb.sock'");
    }

    [Fact]
    public async Task An_abstract_socket_the_host_listens_on_cannot_be_reached()
    {
        string name = "saffron-probe-" + Guid.NewGuid().ToString("N");
        Listen("\0" + name);

        Refused(await ConnectAsync("@" + name));
    }

    [Fact]
    public async Task The_session_bus_cannot_be_reached()
    {
        // The bus the test's own session uses, if it has one: by its address, else at its usual path.
        string? address = Environment.GetEnvironmentVariable("DBUS_SESSION_BUS_ADDRESS");
        string usual = $"/run/user/{Environment.GetEnvironmentVariable("UID") ?? Id()}/bus";
        string? target = address?.Split(';')[0] switch
        {
            string unix when unix.StartsWith("unix:path=", StringComparison.Ordinal) => unix["unix:path=".Length..].Split(',')[0],
            string unix when unix.StartsWith("unix:abstract=", StringComparison.Ordinal) => "@" + unix["unix:abstract=".Length..].Split(',')[0],
            _ => File.Exists(usual) ? usual : null,
        };
        Assert.SkipWhen(target is null, "This session has no bus.");

        Refused(await ConnectAsync(target!));
    }

    [Fact]
    public async Task The_shared_temporary_folder_is_hidden()
    {
        // The rig's working folder is in /var/tmp too, and shows through it; nothing else of /var/tmp does.
        using SandboxRig hiding = new();
        string path = Path.Combine(hiding.Root, "in-var-tmp.sock");
        Listen(path);
        string other = Directory.CreateDirectory(Path.Combine("/var/tmp", "saffron-other-" + Guid.NewGuid().ToString("N"))).FullName;
        try
        {
            CommandResult result = await hiding.ShAsync("for p in '" + path + "' '" + other + "'; do test -e \"$p\" && echo SEEN; done; echo checked");

            result.SandboxFailure.ShouldBeNull();
            result.Kept.Trim().ShouldBe("checked");
        }
        finally
        {
            Directory.Delete(other);
        }
    }

    [Fact]
    public async Task The_self_test_passes_with_host_sockets_laid_over()
    {
        string path = Path.Combine(Shown("shown-self-test"), "host.sock");
        Listen(path);

        _rig.Sandbox.SelfTestMasked(_rig.Policy).ShouldContain(path);
        (await _rig.Runner.CheckAsync(_rig.Policy, [_rig.Database])).ShouldBeNull();
    }

    [Fact]
    public async Task The_self_tests_host_listeners_are_out_of_a_commands_reach_and_removed_after()
    {
        string listenedAt;
        using (SelfTestListeners listeners = _rig.Sandbox.ListenForSelfTest(_rig.Policy))
        {
            listeners.Addresses.Count.ShouldBe(2);
            listenedAt = listeners.Addresses[0];
            listenedAt.ShouldStartWith(_rig.Work + "/.saffron-self-test-");
            listeners.Addresses[1].ShouldStartWith("@saffron-self-test-");
            foreach (string address in listeners.Addresses)
            {
                Refused(await ConnectAsync(address));
            }
        }

        Directory.Exists(Path.GetDirectoryName(listenedAt)).ShouldBeFalse();
    }

    [Theory]
    [InlineData("python3")]
    [InlineData("perl")]
    public async Task The_self_tests_socket_probe_passes_in_a_command_and_finds_a_host_socket_it_can_reach(string tool)
    {
        string name = "saffron-probe-" + Guid.NewGuid().ToString("N");
        Listen("\0" + name);
        string probe = tool == "python3"
            ? "python3 -c " + LinuxCommandSandbox.PythonSocketProbe + " @" + name
            : "perl -e " + LinuxCommandSandbox.PerlSocketProbe + " -- @" + name;

        CommandResult inside = await _rig.ShAsync(probe + " && echo PROBED");
        (string outside, _) = await RunOnHostAsync("/bin/bash", "-c", probe + "; true");

        inside.Kept.ShouldNotContain("FAIL");
        inside.Kept.ShouldContain("PROBED");
        outside.ShouldContain("FAIL:host-socket");
    }

    [Theory]
    [InlineData("python3")]
    [InlineData("perl")]
    public async Task The_self_tests_socket_probe_reaches_a_host_socket_whose_path_is_too_long_to_connect_to_by(string tool)
    {
        // Review of round 2: "path too long" must never count as unreachable. The probe goes into the folder and connects by
        // the socket's own name; run outside any sandbox it reaches the listener.
        string folder = Directory.CreateDirectory(Path.Combine(_rig.Root, new string('l', 120))).FullName;
        await HelperAsync("python3", "-c", "import socket,os,sys\nos.chdir(sys.argv[1])\ns=socket.socket(socket.AF_UNIX)\ns.bind('s')\ns.listen(1)\nprint('ready',flush=True)" + UntilTheTestsEnd, folder);
        string target = Path.Combine(folder, "s");
        string probe = tool == "python3"
            ? "python3 -c " + LinuxCommandSandbox.PythonSocketProbe + " '" + target + "'"
            : "perl -e " + LinuxCommandSandbox.PerlSocketProbe + " -- '" + target + "'";

        (string outside, _) = await RunOnHostAsync("/bin/bash", "-c", "cd '" + _rig.Work + "' && " + probe + "; true");

        outside.ShouldContain("FAIL:host-socket\n");
    }

    [Theory]
    [InlineData("python3")]
    [InlineData("perl")]
    public async Task The_self_tests_socket_probe_fails_on_a_connect_error_other_than_refused_or_missing(string tool)
    {
        // A folder the probe may not search: EACCES is neither "nothing listens" nor "nothing there", so the probe proved nothing.
        string locked = Directory.CreateDirectory(Path.Combine(_rig.Root, "locked")).FullName;
        string target = Path.Combine(locked, "inner", "s");
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        File.SetUnixFileMode(Path.Combine(locked, "inner"), UnixFileMode.UserRead);
        try
        {
            string probe = tool == "python3"
                ? "python3 -c " + LinuxCommandSandbox.PythonSocketProbe + " '" + target + "'"
                : "perl -e " + LinuxCommandSandbox.PerlSocketProbe + " -- '" + target + "'";

            (string outside, _) = await RunOnHostAsync("/bin/bash", "-c", "cd '" + _rig.Work + "' && " + probe + "; true");

            outside.ShouldContain("FAIL:host-socket-probe");
        }
        finally
        {
            File.SetUnixFileMode(Path.Combine(locked, "inner"), UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
    }

    [Fact]
    public async Task The_self_test_passes_with_a_probe_folder_whose_path_is_too_long_for_a_socket_address()
    {
        // Its listener is bound through a short link in Saffron's own temporary folder, and still covered.
        string deep = Directory.CreateDirectory(Path.Combine(_rig.Work, new string('d', 110))).FullName;
        SandboxPolicy policy = _rig.Policy with { WorkingDirectory = deep };

        using SelfTestListeners listeners = _rig.Sandbox.ListenForSelfTest(policy);

        listeners.Addresses[0].Length.ShouldBeGreaterThan(108);
        foreach (string address in listeners.Addresses)
        {
            CommandResult result = await _rig.Runner.RunAsync(policy, "python3 -c " + LinuxCommandSandbox.PythonSocketProbe + " '" + address + "' && echo PROBED", deep, TimeSpan.FromSeconds(60), null, TestContext.Current.CancellationToken);
            result.Kept.ShouldNotContain("FAIL");
            result.Kept.ShouldContain("PROBED");
        }
    }

    [Fact]
    public async Task The_self_test_fails_where_its_socket_probes_cannot_run()
    {
        // No python3 or perl to probe with: the self-test says so rather than passing on a claim it did not check.
        string empty = Directory.CreateDirectory(Path.Combine(_rig.Root, "no-tools")).FullName;
        (string output, _) = await RunOnHostAsync("/bin/bash", "-c", "PATH='" + empty + "'; " + _rig.Sandbox.SelfTestScript);

        output.ShouldContain("FAIL:socket-probe-not-run");
    }

    private static async Task<(string Output, int Exit)> RunOnHostAsync(string program, params string[] arguments)
    {
        ProcessStartInfo start = new(program) { RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (string argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        using Process process = Process.Start(start)!;
        Task<string> error = process.StandardError.ReadToEndAsync(TestContext.Current.CancellationToken);
        string output = await process.StandardOutput.ReadToEndAsync(TestContext.Current.CancellationToken);
        await process.WaitForExitAsync(TestContext.Current.CancellationToken);
        _ = await error;
        return (output, process.ExitCode);
    }

    private static string Id()
    {
        using Process process = Process.Start(new ProcessStartInfo("id", "-u") { RedirectStandardOutput = true })!;
        string id = process.StandardOutput.ReadToEnd().Trim();
        process.WaitForExit();
        return id;
    }
}
