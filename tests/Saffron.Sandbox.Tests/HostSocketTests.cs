using Saffron.Core.Commands;
using Shouldly;
using Xunit;

namespace Saffron.Sandbox.Tests;

/// <summary>
/// ADR 0067, point 2 (feature 0023, AC-2): the host's path sockets read from <c>/proc/net/unix</c>, and which of them a command
/// could see through its mounts, each laid over with an empty file after every other bind. Pure, or on folders made for the
/// test: no socket is opened here (the probes in <see cref="UnixSocketProbeTests"/> do that against the real bwrap).
/// </summary>
[Collection(nameof(HostSocketMaking))]
public sealed class HostSocketTests : IDisposable
{
    private const string Header = "Num       RefCount Protocol Flags    Type St Inode Path\n";

    // Not under /tmp, which every command's mounts replace: a socket here is one a command could see.
    private readonly string _root = Directory.CreateDirectory(Path.Combine("/var/tmp", "saffron-sockets-" + Guid.NewGuid().ToString("N"))).FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private static string Line(string? path, string inode = "12345") =>
        "0000000000000000: 00000002 00000000 00010000 0001 01 " + inode + (path is null ? string.Empty : " " + path) + "\n";

    [Fact]
    public void Each_path_socket_is_read_and_abstract_and_unnamed_ones_are_left_out()
    {
        string text = Header + Line("/run/user/1000/bus") + Line(null) + Line("@/tmp/.X11-unix/X0") + Line("/var/lib/thing/s.sock", "  123");

        HostSockets.PathsIn(text).ShouldBe(["/run/user/1000/bus", "/var/lib/thing/s.sock"]);
    }

    [Fact]
    public void A_path_with_spaces_is_read_whole()
    {
        HostSockets.PathsIn(Header + Line("/run/user/1000/Sublime Merge.abc.socket")).ShouldBe(["/run/user/1000/Sublime Merge.abc.socket"]);
    }

    [Fact]
    public void A_path_holding_a_line_break_makes_the_list_unreadable()
    {
        // The kernel prints a name as it is: the rest of it lands on a line of its own, which is not a record.
        HostSockets.PathsIn(Header + Line("/var/lib/a\nb.sock") + Line("/run/x")).ShouldBeNull();
    }

    [Fact]
    public void A_relative_name_makes_the_list_unreadable()
    {
        HostSockets.PathsIn(Header + Line("relative.sock")).ShouldBeNull();
    }

    [Fact]
    public void A_path_holding_a_control_character_makes_the_list_unreadable()
    {
        HostSockets.PathsIn(Header + Line("/var/lib/a\tb.sock")).ShouldBeNull();
    }

    [Fact]
    public void A_list_without_its_header_is_unreadable()
    {
        HostSockets.PathsIn(Line("/var/lib/a.sock")).ShouldBeNull();
    }

    private static readonly IReadOnlyList<string> Mounts =
    [
        "--unshare-all", "--die-with-parent", "--new-session", "--ro-bind", "/", "/", "--dev", "/dev", "--proc", "/proc", "--tmpfs", "/tmp", "--tmpfs", "/run",
        "--tmpfs", "/home/u", "--ro-bind", "/home/u/.dotnet", "/home/u/.dotnet", "--perms", "0700", "--dir", "/tmp/saffron-runtime",
        "--bind", "/srv/work", "/srv/work", "--ro-bind", "/srv/work/.git", "/srv/work/.git", "--tmpfs", "/home/u/.dotnet/corefx",
        "--ro-bind-data", "9", "/etc/masked.sock", "--chdir", "/srv/work", "--clearenv", "--setenv", "PATH", "/usr/bin", "--seccomp", "7", "--", "/bin/bash", "-c", "--tmpfs",
    ];

    [Theory]
    [InlineData("/var/lib/thing/s.sock", "/var/lib/thing/s.sock")]
    [InlineData("/srv/work/dev.sock", "/srv/work/dev.sock")]
    [InlineData("/home/u/.dotnet/build.sock", "/home/u/.dotnet/build.sock")]
    [InlineData("/run/docker.sock", null)]
    [InlineData("/tmp/.X11-unix/X0", null)]
    [InlineData("/home/u/.ssh/agent.sock", null)]
    [InlineData("/home/u/.dotnet/corefx/key.sock", null)]
    [InlineData("/etc/masked.sock", null)]
    [InlineData("/proc/self/x.sock", null)]
    public void A_socket_is_seen_where_the_last_mount_over_it_shows_the_host(string host, string? seen)
    {
        HostSockets.SeenAt(Mounts, host).ShouldBe(seen is null ? [] : [seen]);
    }

    [Fact]
    public void A_socket_under_a_folder_bound_elsewhere_is_seen_at_the_folders_place()
    {
        IReadOnlyList<string> mounts = ["--ro-bind", "/", "/", "--tmpfs", "/home/u", "--ro-bind", "/opt/sdk", "/home/u/.dotnet", "--chdir", "/w"];

        HostSockets.SeenAt(mounts, "/opt/sdk/s.sock").ShouldBe(["/opt/sdk/s.sock", "/home/u/.dotnet/s.sock"]);
    }

    [Fact]
    public void An_option_the_reader_does_not_know_makes_the_mounts_unreadable()
    {
        Should.Throw<SandboxStartException>(() => HostSockets.SeenAt(["--ro-bind", "/", "/", "--overlay-src", "/x", "--chdir", "/w"], "/var/a.sock"))
            .Reason.ShouldBe(SandboxReasons.HostSocketUnsafe);
    }

    [Fact]
    public void A_socket_that_is_there_is_covered_where_it_is_seen()
    {
        string folder = Path.Combine(_root, "shown");
        Directory.CreateDirectory(folder);
        string socket = Path.Combine(folder, "s.sock");
        File.WriteAllText(socket, string.Empty);
        IReadOnlyList<string> mounts = ["--ro-bind", "/", "/", "--tmpfs", "/tmp", "--chdir", "/w"];

        HostSockets.Covers(mounts, [socket, Path.Combine(folder, "gone.sock")]).ShouldBe([socket]);
    }

    [Fact]
    public void A_socket_reached_through_a_link_is_covered_at_the_path_it_resolves_to()
    {
        string real = Path.Combine(_root, "real");
        Directory.CreateDirectory(real);
        File.WriteAllText(Path.Combine(real, "s.sock"), string.Empty);
        string link = Path.Combine(_root, "link");
        File.CreateSymbolicLink(link, real);
        IReadOnlyList<string> mounts = ["--ro-bind", "/", "/", "--chdir", "/w"];

        HostSockets.Covers(mounts, [Path.Combine(link, "s.sock")]).ShouldBe([Path.Combine(real, "s.sock")]);
    }

    [Fact]
    public void A_socket_in_a_folder_this_user_cannot_search_is_out_of_every_commands_reach_and_not_covered()
    {
        // A command runs as the same user, with no capability over the host's files: the kernel refuses it the way too.
        string locked = Path.Combine(_root, "locked");
        Directory.CreateDirectory(Path.Combine(locked, "inner"));
        IReadOnlyList<string> mounts = ["--ro-bind", "/", "/", "--chdir", "/w"];
        File.SetUnixFileMode(locked, UnixFileMode.None);
        try
        {
            HostSockets.Covers(mounts, [Path.Combine(locked, "inner", "s.sock")]).ShouldBeEmpty();
        }
        finally
        {
            File.SetUnixFileMode(locked, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
    }

    [Fact]
    public void A_socket_whose_folder_cannot_be_resolved_for_another_reason_fails_the_command_closed()
    {
        // Two links that name each other: no walk ends, and the kernel's refusal is not a permission one.
        File.CreateSymbolicLink(Path.Combine(_root, "a"), Path.Combine(_root, "b"));
        File.CreateSymbolicLink(Path.Combine(_root, "b"), Path.Combine(_root, "a"));
        IReadOnlyList<string> mounts = ["--ro-bind", "/", "/", "--chdir", "/w"];

        Should.Throw<SandboxStartException>(() => HostSockets.Covers(mounts, [Path.Combine(_root, "a", "s.sock")])).Reason.ShouldBe(SandboxReasons.HostSocketUnsafe);
    }

    [Theory]
    [InlineData("no header\n")]
    [InlineData(Header + "0000000000000000: 00000002 00000000 00010000 0001 01 1 /var/lib/a\nb.sock\n")]
    public async Task A_host_socket_list_that_cannot_be_read_refuses_the_command_before_it_starts(string listed)
    {
        // Fail closed (AC-2): nothing runs, and the agent is told why; bwrap is never started.
        string work = Directory.CreateDirectory(Path.Combine(_root, "work")).FullName;
        string home = Directory.CreateDirectory(Path.Combine(_root, "home")).FullName;
        string data = Directory.CreateDirectory(Path.Combine(_root, "data")).FullName;
        CommandRunner runner = new(new LinuxCommandSandbox(Microsoft.Extensions.Logging.Abstractions.NullLogger<LinuxCommandSandbox>.Instance, () => listed), Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance);

        CommandResult result = await runner.RunAsync(CommandPolicy.For(work, [], home, data, null, null), "touch ran", work, TimeSpan.FromSeconds(10), null, TestContext.Current.CancellationToken);

        result.SandboxFailure.ShouldBe(SandboxReasons.HostSocketUnsafe);
        File.Exists(Path.Combine(work, "ran")).ShouldBeFalse();
    }

    [Fact]
    public void A_folder_or_a_link_where_a_socket_was_is_not_covered()
    {
        string folder = Path.Combine(_root, "was");
        Directory.CreateDirectory(Path.Combine(folder, "now-a-folder"));
        File.CreateSymbolicLink(Path.Combine(folder, "now-a-link"), "/etc/hostname");
        IReadOnlyList<string> mounts = ["--ro-bind", "/", "/", "--chdir", "/w"];

        HostSockets.Covers(mounts, [Path.Combine(folder, "now-a-folder"), Path.Combine(folder, "now-a-link")]).ShouldBeEmpty();
    }
}
