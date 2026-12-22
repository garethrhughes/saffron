using Saffron.Core.Commands;
using Shouldly;
using Xunit;

namespace Saffron.Sandbox.Tests;

/// <summary>
/// Who holds a socket (infosec N-1, C-1, C-2): <see cref="SystemProcessTable"/> read over a <c>/proc</c> laid out for the
/// test (links to <c>socket:[N]</c>, mount namespace links, <c>comm</c> files), so each failure can be made.
/// </summary>
public sealed class ProcessTableTests : IDisposable
{
    private const string Ours = "mnt:[4026531841]";
    private const string Theirs = "mnt:[4026532999]";

    private readonly string _proc = Directory.CreateTempSubdirectory("saffron-proc-").FullName;

    public void Dispose()
    {
        foreach (string folder in Directory.EnumerateDirectories(_proc, "*", SearchOption.AllDirectories))
        {
            File.SetUnixFileMode(folder, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        Directory.Delete(_proc, recursive: true);
    }

    [Fact]
    public void Each_holder_is_found_with_its_program_and_whether_it_shares_saffrons_mount_namespace()
    {
        Self(Ours);
        Process(100, Ours, "python3", 9001);
        Process(200, Theirs, "chromium", 9001, 9002);

        new SystemProcessTable(_proc).OwnersOf(9001).ShouldBe([new SocketOwner(true, "python3", 100), new SocketOwner(false, "chromium", 200)], ignoreOrder: true);
    }

    [Fact]
    public void A_process_whose_descriptors_cannot_be_read_is_passed_over()
    {
        // Another user's or root's: its fd folder may not be listed.
        Self(Ours);
        Process(100, Ours, "python3", 9001);
        File.SetUnixFileMode(Path.Combine(_proc, "100", "fd"), UnixFileMode.None);

        new SystemProcessTable(_proc).OwnersOf(9001).ShouldBeEmpty();
    }

    [Fact]
    public void Saffrons_own_mount_namespace_that_cannot_be_read_refuses_the_command()
    {
        Process(100, Ours, "python3", 9001);

        Refuses(new SystemProcessTable(_proc));
    }

    [Fact]
    public void A_proc_that_cannot_be_listed_refuses_the_command()
    {
        Self(Ours);

        Refuses(new SystemProcessTable(_proc, list: _ => throw new DirectoryNotFoundException()));
    }

    [Fact]
    public void A_proc_whose_listing_fails_part_way_refuses_the_command()
    {
        Self(Ours);
        Process(100, Ours, "python3", 9001);

        Refuses(new SystemProcessTable(_proc, list: folder => PartWay(folder)));
    }

    [Fact]
    public void The_processes_are_read_once_however_many_sockets_are_looked_up()
    {
        Self(Ours);
        Process(100, Ours, "python3", 9001, 9002);
        int listed = 0;
        SystemProcessTable table = new(_proc, list: folder =>
        {
            listed++;
            return Directory.EnumerateDirectories(folder);
        });

        _ = table.OwnersOf(9001);
        _ = table.OwnersOf(9002);
        _ = table.OwnersOf(9003);

        listed.ShouldBe(1);
    }

    // --- what a holder is, for the user's row (issue #31)

    public static TheoryData<SocketHolderKind, string[]> CommandLines => new()
    {
        // As seen on this machine, SDK 11.0.101.
        { SocketHolderKind.DotnetBuildServer, ["/home/u/.dotnet/sdk/11.0.101/MSBuild", "/nologo", "/nodemode:8"] },
        { SocketHolderKind.DotnetBuildServer, ["/home/u/.dotnet/sdk/11.0.101/Roslyn/bincore/VBCSCompiler", "-pipename:atyd"] },
        { SocketHolderKind.DotnetBuildServer, ["/usr/bin/dotnet", "/usr/lib/dotnet/sdk/9.0.1/MSBuild.dll", "/nologo", "/nodemode:1", "/nodeReuse:true"] },
        { SocketHolderKind.DotnetBuildServer, ["dotnet", "exec", "/usr/lib/dotnet/sdk/9.0.1/Roslyn/bincore/VBCSCompiler.dll", "-pipename:x"] },
        { SocketHolderKind.DotnetBuildServer, ["dotnet", "exec", "--depsfile", "/x/rzc.deps.json", "/x/rzc.dll", "server", "-p", "x"] },
        { SocketHolderKind.DotnetTestRun, ["dotnet", "test", "--solution", "/w/a.slnx"] },
        { SocketHolderKind.DotnetTestRun, ["/usr/bin/dotnet", "exec", "--runtimeconfig", "/w/a.json", "/w/testhost.dll", "--port", "1"] },
        { SocketHolderKind.DotnetTestRun, ["/w/bin/A.Tests", "--server", "dotnettestcli", "--dotnet-test-pipe", "/tmp/x"] },

        // Not a server: no such command ends it, or it is only named in what another program was given.
        { SocketHolderKind.Program, ["/home/u/.dotnet/sdk/11.0.101/MSBuild", "a.slnx", "/nodemode:2"] },
        { SocketHolderKind.Program, ["dotnet", "/usr/lib/dotnet/sdk/9.0.1/MSBuild.dll", "a.slnx"] },
        { SocketHolderKind.Program, ["dotnet", "run", "MSBuild.dll", "/nodemode:1"] },
        { SocketHolderKind.Program, ["dotnet", "/w/server.dll", "test"] },
        { SocketHolderKind.Program, ["vim", "/x/VBCSCompiler.dll"] },
        { SocketHolderKind.Program, ["dotnet"] },
        { SocketHolderKind.Program, [""] },
        { SocketHolderKind.Program, [] },
    };

    [Theory]
    [MemberData(nameof(CommandLines))]
    public void A_dotnet_build_server_and_test_run_are_known_by_their_command_line(SocketHolderKind kind, string[] arguments)
    {
        Self(Ours);
        Process(100, Ours, "any", 9001);
        File.WriteAllText(Path.Combine(_proc, "100", "cmdline"), string.Concat(arguments.Select(argument => argument + "\0")));

        new SystemProcessTable(_proc).KindOf(new SocketOwner(true, "any", 100)).ShouldBe(kind);
    }

    [Fact]
    public void A_process_whose_command_line_cannot_be_read_is_only_a_program()
    {
        new SystemProcessTable(_proc).KindOf(new SocketOwner(true, "any", 100)).ShouldBe(SocketHolderKind.Program);
    }

    private const string User = "/user.slice/user-1000.slice/user@1000.service";

    [Theory]
    [InlineData(true, "0::" + User + "/session.slice/dbus.service")]
    [InlineData(true, "0::" + User + "/session.slice/org.gnome.Shell@wayland.service")]
    [InlineData(true, "0::" + User + "/init.scope")]
    [InlineData(true, "12:pids:/x\n1:name=systemd:" + User + "/session.slice/dbus.service")]
    [InlineData(false, "0::" + User + "/app.slice/kitty-1.scope")]
    [InlineData(false, "0::" + User + "/app.slice/a.scope/session.slice/x.service")]
    [InlineData(false, "0::" + User + "/session.slice")]
    [InlineData(false, "0::/user.slice/user-1000.slice/session-3.scope")]
    [InlineData(false, "0::/user.slice/user-1000.slice/user@1001.service/session.slice/x.service")]
    [InlineData(false, "3:pids:" + User + "/session.slice/dbus.service")]
    [InlineData(false, "0::/")]
    public void The_users_session_is_known_by_its_control_group(bool session, string groups)
    {
        Process(100, Ours, "dbus-daemon", 9001);
        File.WriteAllText(Path.Combine(_proc, "100", "cgroup"), groups + "\n");

        SystemProcessTable table = new(_proc);

        table.KindOf(new SocketOwner(true, "dbus-daemon", 100)).ShouldBe(session ? SocketHolderKind.UserSession : SocketHolderKind.Program);
        table.KindOf(new SocketOwner(false, "dbus-daemon", 100)).ShouldBe(SocketHolderKind.Program, "not in another mount namespace");
    }

    [Fact]
    public void A_name_alone_is_never_the_users_session()
    {
        Process(100, Ours, "systemd", 9001);

        new SystemProcessTable(_proc).KindOf(new SocketOwner(true, "systemd", 100)).ShouldBe(SocketHolderKind.Program);
    }

    [Theory]
    [InlineData(50, SocketHolderKind.SaffronCommand)]
    [InlineData(51, SocketHolderKind.Program)]
    public void A_process_in_a_sandbox_is_saffrons_when_saffron_is_among_its_parents(int saffron, SocketHolderKind kind)
    {
        Parent(100, 90);
        Parent(90, 50);
        Parent(50, 1);

        // What it says of itself counts for nothing.
        File.WriteAllText(Path.Combine(_proc, "100", "cmdline"), "VBCSCompiler\0");

        new SystemProcessTable(_proc, self: (uint)saffron).KindOf(new SocketOwner(false, "node", 100)).ShouldBe(kind);
    }

    [Fact]
    public void Parents_that_go_round_end()
    {
        Parent(100, 90);
        Parent(90, 100);

        new SystemProcessTable(_proc, self: 50).KindOf(new SocketOwner(false, "node", 100)).ShouldBe(SocketHolderKind.Program);
    }

    [Fact]
    public void A_stop_while_the_processes_are_read_ends_it()
    {
        Self(Ours);
        using CancellationTokenSource stop = new();
        int given = 0;

        Should.Throw<OperationCanceledException>(() => new SystemProcessTable(_proc, list: _ => Listing(), stop: stop.Token).OwnersOf(9001));

        given.ShouldBe(2);

        IEnumerable<string> Listing()
        {
            for (int pid = 100; pid < 110; pid++)
            {
                if (++given == 2)
                {
                    stop.Cancel();
                }

                yield return Path.Combine(_proc, pid.ToString(System.Globalization.CultureInfo.InvariantCulture));
            }
        }
    }

    private void Parent(int pid, int parent) =>
        File.WriteAllText(
            Path.Combine(Directory.CreateDirectory(Path.Combine(_proc, pid.ToString(System.Globalization.CultureInfo.InvariantCulture))).FullName, "status"),
            $"Name:\tx\nPid:\t{pid}\nPPid:\t{parent}\n");

    private static IEnumerable<string> PartWay(string folder)
    {
        yield return Path.Combine(folder, "100");
        throw new IOException("gone part way");
    }

    private static void Refuses(SystemProcessTable table) =>
        Should.Throw<SandboxStartException>(() => table.OwnersOf(9001)).Reason.ShouldBe(SandboxReasons.HostSocketUnsafe);

    private void Self(string namespaceLink)
    {
        string ns = Directory.CreateDirectory(Path.Combine(_proc, "self", "ns")).FullName;
        File.CreateSymbolicLink(Path.Combine(ns, "mnt"), namespaceLink);
    }

    private void Process(int pid, string namespaceLink, string command, params uint[] sockets)
    {
        string folder = Directory.CreateDirectory(Path.Combine(_proc, pid.ToString(System.Globalization.CultureInfo.InvariantCulture))).FullName;
        string fd = Directory.CreateDirectory(Path.Combine(folder, "fd")).FullName;
        string ns = Directory.CreateDirectory(Path.Combine(folder, "ns")).FullName;
        File.CreateSymbolicLink(Path.Combine(ns, "mnt"), namespaceLink);
        File.WriteAllText(Path.Combine(folder, "comm"), command + "\n");
        File.CreateSymbolicLink(Path.Combine(fd, "0"), "/dev/null");
        for (int index = 0; index < sockets.Length; index++)
        {
            File.CreateSymbolicLink(Path.Combine(fd, (index + 3).ToString(System.Globalization.CultureInfo.InvariantCulture)), $"socket:[{sockets[index]}]");
        }
    }
}
