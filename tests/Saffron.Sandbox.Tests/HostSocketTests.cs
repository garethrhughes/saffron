using System.Buffers.Binary;
using System.Net.Sockets;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using Saffron.Core.Commands;
using Shouldly;
using Xunit;

namespace Saffron.Sandbox.Tests;

/// <summary>
/// ADR 0067, point 2, as built (feature 0023, AC-2; the re-review's Blocker and Majors, infosec H-1, M-1, L-1): the host's
/// sockets read from a <c>NETLINK_SOCK_DIAG</c> dump, raw; which of them a command could reach, by their files; where each
/// is covered; and the walk of the working folder. Raw dump messages and the host's files are given through seams; the walk
/// runs on folders made for the test. The probes in <see cref="UnixSocketProbeTests"/> run the same against the real bwrap.
/// </summary>
[Collection(nameof(HostSocketMaking))]
public sealed class HostSocketTests : IDisposable
{
    private const uint Sequence = 7;
    private static readonly HostDevice Root = new(259, 2);
    private static readonly HostDevice RunTmpfs = new(0, 25);

    // Not under /tmp: the walk tests make real socket files here.
    private readonly string _root = Directory.CreateDirectory(Path.Combine("/var/tmp", "saffron-sockets-" + Guid.NewGuid().ToString("N"))).FullName;
    private readonly List<Socket> _listening = [];

    public void Dispose()
    {
        _listening.ForEach(socket => socket.Dispose());
        Directory.Delete(_root, recursive: true);
    }

    private static readonly IReadOnlyList<string> Mounts =
    [
        "--unshare-all", "--die-with-parent", "--new-session", "--ro-bind", "/", "/", "--dev", "/dev", "--proc", "/proc", "--tmpfs", "/tmp", "--tmpfs", "/run",
        "--tmpfs", "/var/tmp", "--tmpfs", "/home/u", "--ro-bind", "/home/u/.dotnet", "/home/u/.dotnet", "--perms", "0700", "--dir", "/tmp/saffron-runtime",
        "--bind", "/srv/work", "/srv/work", "--ro-bind", "/srv/work/.git", "/srv/work/.git", "--tmpfs", "/home/u/.dotnet/corefx",
        "--ro-bind-data", "9", "/etc/masked.sock", "--chdir", "/srv/work", "--clearenv", "--setenv", "PATH", "/usr/bin", "--seccomp", "7", "--", "/bin/bash", "-c", "--tmpfs",
    ];

    // --- the dump

    [Fact]
    public void A_dump_gives_each_sockets_raw_name_and_file_and_tells_abstract_unnamed_and_accepted_ones_apart()
    {
        byte[] latin = [.. "/srv/caf"u8, 0xE9, .. ".sock"u8];
        IReadOnlyList<DiagSocket> sockets = UnixDiag.Parse(
            [Dump(PathSocket(latin, 11, Root), Abstract("bus"), Unnamed(), Named("/srv/a.sock"))], Sequence);

        sockets.Count.ShouldBe(4);
        sockets[0].Name.ShouldBe(latin);
        (sockets[0].IsAbstract, sockets[0].FileInode, sockets[0].FileDevice).ShouldBe((false, (uint?)11, (HostDevice?)Root));
        sockets[1].Name.ShouldBe("bus"u8.ToArray());
        (sockets[1].IsAbstract, sockets[1].FileInode).ShouldBe((true, (uint?)null));
        (sockets[2].Name, sockets[2].FileInode).ShouldBe(((byte[]?)null, (uint?)null));
        sockets[3].Name.ShouldBe("/srv/a.sock"u8.ToArray());
        sockets[3].FileInode.ShouldBeNull();
    }

    [Fact]
    public void A_name_holding_a_line_break_is_one_name_not_two_records()
    {
        IReadOnlyList<DiagSocket> sockets = UnixDiag.Parse([Dump(PathSocket("/srv/a\nb.sock"u8.ToArray(), 3, Root))], Sequence);

        sockets.Single().Name.ShouldBe("/srv/a\nb.sock"u8.ToArray());
    }

    [Fact]
    public void A_dump_split_over_datagrams_is_read_whole()
    {
        byte[] first = Dump(PathSocket("/srv/a.sock"u8.ToArray(), 1, Root));
        byte[] withoutEnd = first[..^20];

        UnixDiag.Parse([withoutEnd, Done()], Sequence).Count.ShouldBe(1);
        UnixDiag.Ends(withoutEnd).ShouldBeFalse();
        UnixDiag.Ends(Done()).ShouldBeTrue();
    }

    public static TheoryData<string, byte[][]> Unreadable => new()
    {
        { "no end", [Dump(PathSocket("/srv/a.sock"u8.ToArray(), 1, Root))[..^20]] },
        { "an error", [Message(2, new byte[20])] },
        { "another dump's number", [Dump(sequence: 8, PathSocket("/srv/a.sock"u8.ToArray(), 1, Root))] },
        { "cut short", [Dump(PathSocket("/srv/a.sock"u8.ToArray(), 1, Root))[..10]] },
        { "a length past the end", [[.. Header(200, 20), .. new byte[8]]] },
        { "interrupted", [Dump(flags: 0x10, PathSocket("/srv/a.sock"u8.ToArray(), 1, Root))] },
        { "not a Unix socket", [Dump(Socket(family: 2))] },
        { "a NUL inside a path name", [Dump(PathSocket("/srv/a\0b"u8.ToArray(), 1, Root))] },
        { "a file attribute too short", [Dump(Socket(attributes: Attribute(1, new byte[4])))] },
        { "something after the end", [[.. Done(), .. Done()]] },
    };

    [Theory]
    [MemberData(nameof(Unreadable))]
    public void A_dump_not_as_the_kernel_writes_it_refuses_the_command(string what, byte[][] datagrams)
    {
        Should.Throw<SandboxStartException>(() => UnixDiag.Parse(datagrams, Sequence), what).Reason.ShouldBe(SandboxReasons.HostSocketUnsafe);
    }

    // --- which sockets a command could reach, and where each is covered

    [Fact]
    public void A_socket_where_its_name_says_with_one_link_is_covered_there()
    {
        FakeFiles files = new FakeFiles().Socket("/var/lib/thing/s.sock", 11, Root);

        Covers(files, Socket("/var/lib/thing/s.sock", 11, Root)).ShouldBe(["/var/lib/thing/s.sock"]);
    }

    [Fact]
    public void A_socket_on_a_file_system_no_mount_shows_is_passed_over_whatever_its_name()
    {
        // The host's /run and /tmp are replaced in every command: nothing of their file systems is seen.
        FakeFiles files = new();
        byte[] latin = [.. "/var/lib/caf"u8, 0xE9];

        Covers(files, Socket(latin, 1, RunTmpfs), Socket("/srv/a\nb", 2, RunTmpfs), Socket("relative.sock", 3, RunTmpfs)).ShouldBeEmpty();
        files.Looked.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("/run/user/1000/bus")]
    [InlineData("/tmp/.X11-unix/X0")]
    [InlineData("/home/u/.ssh/agent\n.sock")]
    [InlineData("/var/tmp/s.sock")]
    public void A_socket_named_in_a_hidden_place_is_never_looked_at(string name)
    {
        // On a file system no mount shows: the name is not even resolved.
        FakeFiles files = new();

        Covers(files, Socket(name, 1, RunTmpfs)).ShouldBeEmpty();
        files.Looked.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("/home/u/.ssh/agent.sock")]
    [InlineData("/var/tmp/s.sock")]
    [InlineData("/proc/self/fd/7/s.sock")]
    [InlineData("/home/u/.ssh/agent\n.sock")]
    public void A_socket_named_in_a_hidden_place_on_a_shown_file_system_whose_folder_stays_hidden_is_passed_over(string name)
    {
        FakeFiles files = new FakeFiles().Resolves("/proc/self/fd/7", "/var/lib");

        Covers(files, Socket(name, 1, Root)).ShouldBeEmpty();
        files.Looked.ShouldNotContain("/proc/self/fd/7");
    }

    [Fact]
    public void A_socket_named_through_a_link_in_a_hidden_place_to_a_shown_folder_is_covered_where_it_is()
    {
        // A host process bound "/tmp/link/s.sock" with /tmp/link leading to /var/lib/thing: a command reaches it there.
        FakeFiles files = new FakeFiles().Resolves("/tmp/link", "/var/lib/thing").Socket("/var/lib/thing/s.sock", 11, Root);

        Covers(files, Socket("/tmp/link/s.sock", 11, Root)).ShouldBe(["/var/lib/thing/s.sock"]);
    }

    [Fact]
    public void A_socket_named_in_a_hidden_place_whose_folder_cannot_be_resolved_is_passed_over()
    {
        FakeFiles files = new FakeFiles().Resolves("/home/u/.gone", null);

        Covers(files, Socket("/home/u/.gone/s.sock", 11, Root)).ShouldBeEmpty();
    }

    [Fact]
    public void A_name_that_is_not_utf8_in_a_hidden_place_is_passed_over_and_in_a_shown_one_refuses_the_command()
    {
        byte[] hidden = [.. "/home/u/caf"u8, 0xE9, .. ".sock"u8];
        byte[] shown = [.. "/var/lib/caf"u8, 0xE9, .. ".sock"u8];

        // A lossy decoder would read the shown name as "caf\uFFFD.sock" and could cover a file of that name instead.
        FakeFiles lossy = new FakeFiles().Socket("/var/lib/caf\uFFFD.sock", 1, Root);

        Covers(new FakeFiles(), Socket(hidden, 1, Root)).ShouldBeEmpty();
        Refused(lossy, Socket(shown, 1, Root));
    }

    [Theory]
    [InlineData("/var/lib/a\nb.sock")]
    [InlineData("/var/lib/a\tb.sock")]
    [InlineData("relative.sock")]
    [InlineData("@relative.sock")]
    [InlineData("/var/lib/")]
    public void A_name_that_cannot_be_placed_on_a_shown_file_system_refuses_the_command(string name)
    {
        Refused(new FakeFiles(), Socket(name, 1, Root));
    }

    [Fact]
    public void A_name_through_a_hidden_place_that_climbs_out_of_it_is_looked_at_as_any_other()
    {
        // "/tmp/../srv/s.sock" is not in /tmp: read byte for byte it starts there, so it is resolved, not passed over.
        FakeFiles files = new FakeFiles().Socket("/srv/s.sock", 4, Root).Resolves("/tmp/../srv", "/srv");

        Covers(files, Socket("/tmp/../srv/s.sock", 4, Root)).ShouldBe(["/srv/s.sock"]);
    }

    [Fact]
    public void A_renamed_socket_is_found_in_its_folder_by_its_file_and_covered_at_its_new_name()
    {
        FakeFiles files = new FakeFiles().Socket("/var/lib/thing/moved.sock", 11, Root).Entry("/var/lib/thing/s.sock", 99, Root, socket: false);

        Covers(files, Socket("/var/lib/thing/s.sock", 11, Root)).ShouldBe(["/var/lib/thing/moved.sock"]);
    }

    [Fact]
    public void A_socket_renamed_out_of_its_folder_refuses_the_command()
    {
        FakeFiles files = new FakeFiles().Folder("/var/lib/thing");

        Refused(files, Socket("/var/lib/thing/s.sock", 11, Root));
    }

    [Fact]
    public void A_socket_gone_from_its_folder_and_closed_since_the_dump_is_passed_over()
    {
        // A second dump, taken only then, no longer lists it: nothing is left to reach.
        FakeFiles files = new FakeFiles().Folder("/var/lib/thing");

        HostSockets.Covers(Mounts, [Socket("/var/lib/thing/s.sock", 11, Root)], new HashSet<HostDevice> { Root }, files, stillListed: (_, _) => false).ShouldBeEmpty();
        Should.Throw<SandboxStartException>(() => HostSockets.Covers(Mounts, [Socket("/var/lib/thing/s.sock", 11, Root)], new HashSet<HostDevice> { Root }, files, stillListed: (_, _) => true));
    }

    [Fact]
    public void A_hard_linked_socket_is_covered_at_each_name_found()
    {
        FakeFiles files = new FakeFiles().Socket("/var/lib/thing/s.sock", 11, Root, links: 2).Socket("/var/lib/thing/other.sock", 11, Root, links: 2);

        Covers(files, Socket("/var/lib/thing/s.sock", 11, Root)).ShouldBe(["/var/lib/thing/other.sock", "/var/lib/thing/s.sock"]);
    }

    [Fact]
    public void A_hard_linked_socket_with_a_name_in_another_folder_refuses_the_command()
    {
        FakeFiles files = new FakeFiles().Socket("/var/lib/thing/s.sock", 11, Root, links: 2);

        Refused(files, Socket("/var/lib/thing/s.sock", 11, Root));
    }

    [Fact]
    public void A_name_now_holding_another_socket_is_not_taken_for_the_one_listed()
    {
        FakeFiles files = new FakeFiles().Socket("/var/lib/thing/s.sock", 12, Root);

        Refused(files, Socket("/var/lib/thing/s.sock", 11, Root));
    }

    [Fact]
    public void A_socket_in_a_folder_this_user_cannot_search_is_out_of_every_commands_reach()
    {
        FakeFiles files = new FakeFiles().Denied("/var/lib/locked/s.sock");

        Covers(files, Socket("/var/lib/locked/s.sock", 11, Root)).ShouldBeEmpty();
    }

    [Fact]
    public void A_socket_whose_folder_cannot_be_resolved_for_another_reason_refuses_the_command()
    {
        FakeFiles files = new FakeFiles().Resolves("/var/lib/loop", null);

        Refused(files, Socket("/var/lib/loop/s.sock", 11, Root));
    }

    [Fact]
    public void A_socket_reached_through_a_link_is_covered_at_the_path_it_resolves_to()
    {
        FakeFiles files = new FakeFiles().Resolves("/var/lib/link", "/opt/real").Socket("/opt/real/s.sock", 5, Root);

        Covers(files, Socket("/var/lib/link/s.sock", 5, Root)).ShouldBe(["/opt/real/s.sock"]);
    }

    [Theory]
    [InlineData("/var/lib/thing/s.sock", "/var/lib/thing/s.sock")]
    [InlineData("/srv/work/dev.sock", "/srv/work/dev.sock")]
    [InlineData("/home/u/.dotnet/build.sock", "/home/u/.dotnet/build.sock")]
    [InlineData("/run/docker.sock", null)]
    [InlineData("/tmp/.X11-unix/X0", null)]
    [InlineData("/var/tmp/x.sock", null)]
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

    // --- which file systems a command sees

    [Fact]
    public void A_file_system_is_seen_when_a_mount_point_of_it_is_shown_or_a_shown_folder_is_on_it()
    {
        string mountInfo =
            "22 1 259:2 / / rw - ext4 /dev/nvme0n1p2 rw\n"
            + "25 22 0:25 / /run rw - tmpfs tmpfs rw\n"
            + "26 22 0:26 / /tmp rw - tmpfs tmpfs rw\n"
            + "27 22 0:27 / /home/u rw - ext4 /dev/sdb1 rw\n"
            + "28 22 0:28 / /mnt/my\\040disk rw - ext4 /dev/sdc1 rw\n";
        FakeFiles files = new FakeFiles().Entry("/home/u/.dotnet", 1, new HostDevice(0, 27), socket: false, folder: true);

        IReadOnlySet<HostDevice> visible = HostSockets.VisibleDevices(Mounts, mountInfo, files);

        visible.ShouldBe([Root, new HostDevice(0, 27), new HostDevice(0, 28)], ignoreOrder: true);
    }

    [Theory]
    [InlineData("22 1 259:2 /\n")]
    [InlineData("22 1 two / / rw - ext4 /dev/x rw\n")]
    [InlineData("22 1 259:2 / /a\\04 rw - ext4 /dev/x rw\n")]
    public void A_mount_list_that_cannot_be_read_refuses_the_command(string mountInfo)
    {
        Should.Throw<SandboxStartException>(() => HostSockets.VisibleDevices(Mounts, mountInfo, new FakeFiles())).Reason.ShouldBe(SandboxReasons.HostSocketUnsafe);
    }

    [Fact]
    public void The_folders_walked_are_the_writable_ones_outermost_first()
    {
        IReadOnlyList<string> mounts = ["--ro-bind", "/", "/", "--bind", "/srv/work", "/srv/work", "--bind", "/srv/work/sub", "/srv/work/sub", "--ro-bind", "/srv/work/.git", "/srv/work/.git", "--chdir", "/srv/work", "--bind", "/x", "/x"];

        HostSockets.WritableShared(mounts).ShouldBe(["/srv/work"]);
    }

    // --- the walk of the working folder

    [Fact]
    public void Every_socket_file_in_the_working_folder_is_found_whatever_its_name()
    {
        string work = Directory.CreateDirectory(Path.Combine(_root, "work", "deep", "er")).Parent!.Parent!.FullName;
        Listen(Path.Combine(work, "deep", "er", "renamed-by-anyone"));
        Listen(Path.Combine(work, "top.sock"));
        File.WriteAllText(Path.Combine(work, "plain.txt"), "x");

        SocketWalk.Find([work]).Order(StringComparer.Ordinal).ShouldBe([Path.Combine(work, "deep", "er", "renamed-by-anyone"), Path.Combine(work, "top.sock")]);
    }

    [Fact]
    public void The_walk_does_not_follow_a_link_out_of_the_working_folder()
    {
        string outside = Directory.CreateDirectory(Path.Combine(_root, "outside")).FullName;
        Listen(Path.Combine(outside, "far.sock"));
        string work = Directory.CreateDirectory(Path.Combine(_root, "work")).FullName;
        Directory.CreateSymbolicLink(Path.Combine(work, "link"), outside);

        SocketWalk.Find([work]).ShouldBeEmpty();
    }

    [Fact]
    public void A_working_folder_with_more_entries_than_the_walk_reads_refuses_the_command()
    {
        string work = Directory.CreateDirectory(Path.Combine(_root, "work")).FullName;
        for (int index = 0; index < 5; index++)
        {
            File.WriteAllText(Path.Combine(work, "f" + index), "x");
        }

        SocketWalk.Find([work], mostEntries: 5).ShouldBeEmpty();
        Should.Throw<SandboxStartException>(() => SocketWalk.Find([work], mostEntries: 4)).Reason.ShouldBe(SandboxReasons.HostSocketUnsafe);
    }

    [Fact]
    public void The_walk_reads_a_million_entries_and_64_levels_before_it_refuses()
    {
        // Decided on record (2026-12-15): a checkout holding many worktrees (about 136,000 entries) is walked, not refused.
        (SocketWalk.MostEntries, SocketWalk.Deepest).ShouldBe((1_000_000, 64));
    }

    [Fact]
    public void The_walk_says_how_many_entries_it_read()
    {
        string work = Directory.CreateDirectory(Path.Combine(_root, "work", "sub")).Parent!.FullName;
        File.WriteAllText(Path.Combine(work, "a"), "x");
        File.WriteAllText(Path.Combine(work, "sub", "b"), "x");

        SocketWalk.Walk([work]).Entries.ShouldBe(3);
    }

    [Fact]
    public void A_working_folder_deeper_than_the_walk_goes_refuses_the_command()
    {
        string work = Directory.CreateDirectory(Path.Combine(_root, "work")).FullName;
        Directory.CreateDirectory(Path.Combine(work, "a", "b", "c"));

        SocketWalk.Find([work], deepest: 3).ShouldBeEmpty();
        Should.Throw<SandboxStartException>(() => SocketWalk.Find([work], deepest: 2)).Reason.ShouldBe(SandboxReasons.HostSocketUnsafe);
    }

    [Fact]
    public void A_folder_in_the_working_folder_this_user_cannot_search_is_passed_over()
    {
        string work = Directory.CreateDirectory(Path.Combine(_root, "work")).FullName;
        string locked = Directory.CreateDirectory(Path.Combine(work, "locked")).FullName;
        File.SetUnixFileMode(locked, UnixFileMode.None);
        try
        {
            SocketWalk.Find([work]).ShouldBeEmpty();
        }
        finally
        {
            File.SetUnixFileMode(locked, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
    }

    [Fact]
    public void A_folder_in_the_working_folder_this_user_can_search_but_not_read_refuses_the_command()
    {
        // A command could reach a socket in it by its name; the walk cannot see the name.
        string work = Directory.CreateDirectory(Path.Combine(_root, "work")).FullName;
        string blind = Directory.CreateDirectory(Path.Combine(work, "blind")).FullName;
        File.SetUnixFileMode(blind, UnixFileMode.UserExecute);
        try
        {
            Should.Throw<SandboxStartException>(() => SocketWalk.Find([work])).Reason.ShouldBe(SandboxReasons.HostSocketUnsafe);
        }
        finally
        {
            File.SetUnixFileMode(blind, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
    }

    // --- the folders anyone may write

    [Fact]
    public void Var_tmp_is_hidden_wherever_it_is_a_folder_and_another_candidate_only_when_anyone_may_write_it()
    {
        FakeFiles files = new FakeFiles()
            .Entry("/var/tmp", 1, Root, socket: false, folder: true, mode: 0x4000 | 0x1ED)
            .Entry("/var/crash", 2, Root, socket: false, folder: true, mode: 0x4000 | 0x3FF)
            .Entry("/var/metrics", 3, Root, socket: false, folder: true, mode: 0x4000 | 0x1FF);
        HostSocketSources sources = HostSocketSources.System with { Files = files };

        LinuxCommandSandbox.SharedFolders(sources).ShouldBe(["/var/tmp", "/var/crash"]);
    }

    // --- refused before the command starts

    [Fact]
    public async Task A_dump_that_cannot_be_made_refuses_the_command_before_it_starts()
    {
        // Fail closed (AC-2): nothing runs, and the agent is told why; bwrap is never started.
        string work = Directory.CreateDirectory(Path.Combine(_root, "work")).FullName;
        string home = Directory.CreateDirectory(Path.Combine(_root, "home")).FullName;
        string data = Directory.CreateDirectory(Path.Combine(_root, "data")).FullName;
        HostSocketSources sources = HostSocketSources.System with { Dump = _ => throw new IOException("no netlink") };
        CommandRunner runner = new(new LinuxCommandSandbox(NullLogger<LinuxCommandSandbox>.Instance, sources), NullLogger.Instance);

        CommandResult result = await runner.RunAsync(CommandPolicy.For(work, [], home, data, null, null), "touch ran", work, TimeSpan.FromSeconds(10), null, TestContext.Current.CancellationToken);

        result.SandboxFailure.ShouldBe(SandboxReasons.HostSocketUnsafe);
        File.Exists(Path.Combine(work, "ran")).ShouldBeFalse();
    }

    // --- helpers

    private void Listen(string path)
    {
        Socket socket = new(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        _listening.Add(socket);
        socket.Bind(new UnixDomainSocketEndPoint(path));
        socket.Listen();
    }

    private static IReadOnlyList<string> Covers(FakeFiles files, params DiagSocket[] sockets) =>
        HostSockets.Covers(Mounts, sockets, new HashSet<HostDevice> { Root }, files);

    private static void Refused(FakeFiles files, params DiagSocket[] sockets) =>
        Should.Throw<SandboxStartException>(() => Covers(files, sockets)).Reason.ShouldBe(SandboxReasons.HostSocketUnsafe);

    private static DiagSocket Socket(string name, uint inode, HostDevice device) => Socket(Encoding.UTF8.GetBytes(name), inode, device);

    private static DiagSocket Socket(byte[] name, uint inode, HostDevice device) => new(name, IsAbstract: false, inode, device);

    // Raw netlink messages, as the kernel writes them (little-endian).

    private static byte[] Header(uint length, ushort type, ushort flags = 0x2, uint sequence = Sequence)
    {
        byte[] header = new byte[16];
        BinaryPrimitives.WriteUInt32LittleEndian(header, length);
        BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(4), type);
        BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(6), flags);
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(8), sequence);
        return header;
    }

    private static byte[] Message(ushort type, byte[] body, ushort flags = 0x2, uint sequence = Sequence)
    {
        byte[] message = [.. Header((uint)(16 + body.Length), type, flags, sequence), .. body];
        return [.. message, .. new byte[Padding(message.Length)]];
    }

    private static byte[] Done() => Message(3, new byte[4]);

    private static byte[] Dump(params byte[][] sockets) => Dump(Sequence, 0x2, sockets);

    private static byte[] Dump(uint sequence, params byte[][] sockets) => Dump(sequence, 0x2, sockets);

    private static byte[] Dump(ushort flags, params byte[][] sockets) => Dump(Sequence, flags, sockets);

    private static byte[] Dump(uint sequence, ushort flags, byte[][] sockets) =>
        [.. sockets.SelectMany(body => Message(20, body, flags, sequence)), .. Message(3, new byte[4], 0x2, sequence)];

    private static byte[] Socket(byte family = 1, byte[]? attributes = null)
    {
        byte[] message = new byte[16];
        message[0] = family;
        message[1] = 1;
        return [.. message, .. attributes ?? []];
    }

    private static byte[] Attribute(ushort type, byte[] value)
    {
        byte[] attribute = new byte[4];
        BinaryPrimitives.WriteUInt16LittleEndian(attribute, (ushort)(4 + value.Length));
        BinaryPrimitives.WriteUInt16LittleEndian(attribute.AsSpan(2), type);
        byte[] whole = [.. attribute, .. value];
        return [.. whole, .. new byte[Padding(whole.Length)]];
    }

    private static byte[] FileOf(uint inode, HostDevice device)
    {
        byte[] value = new byte[8];
        BinaryPrimitives.WriteUInt32LittleEndian(value, inode);
        BinaryPrimitives.WriteUInt32LittleEndian(value.AsSpan(4), (device.Major << 20) | device.Minor);
        return value;
    }

    private static byte[] PathSocket(byte[] name, uint inode, HostDevice device) => Socket(attributes: [.. Attribute(0, [.. name, 0]), .. Attribute(1, FileOf(inode, device))]);

    private static byte[] Named(string name) => Socket(attributes: Attribute(0, [.. Encoding.UTF8.GetBytes(name), 0]));

    private static byte[] Abstract(string name) => Socket(attributes: Attribute(0, [0, .. Encoding.UTF8.GetBytes(name)]));

    private static byte[] Unnamed() => Socket();

    private static int Padding(int length) => ((length + 3) & ~3) - length;

    /// <summary>The host's files as a test lays them out; every path it is asked about is noted.</summary>
    private sealed class FakeFiles : IHostFiles
    {
        private readonly Dictionary<string, EntryStat> _entries = new(StringComparer.Ordinal);
        private readonly Dictionary<string, string?> _resolved = new(StringComparer.Ordinal);
        private readonly HashSet<string> _denied = new(StringComparer.Ordinal);
        private readonly HashSet<string> _folders = new(StringComparer.Ordinal);

        public List<string> Looked { get; } = [];

        public FakeFiles Socket(string path, ulong inode, HostDevice device, uint links = 1) => Entry(path, inode, device, socket: true, links: links);

        public FakeFiles Entry(string path, ulong inode, HostDevice device, bool socket, bool folder = false, uint links = 1, uint? mode = null)
        {
            _entries[path] = new EntryStat(device.Major, device.Minor, inode, links, mode ?? (socket ? 0xC000u | 0x1FF : folder ? 0x4000u | 0x1ED : 0x8000u | 0x1A4));
            _folders.Add(Path.GetDirectoryName(path)!);
            return this;
        }

        public FakeFiles Folder(string path)
        {
            _folders.Add(path);
            return this;
        }

        public FakeFiles Resolves(string folder, string? to)
        {
            _resolved[folder] = to;
            return this;
        }

        public FakeFiles Denied(string path)
        {
            _denied.Add(path);
            return this;
        }

        public EntryStat? Lstat(string path)
        {
            Looked.Add(path);
            return _denied.Contains(path) ? throw new UnauthorizedAccessException() : _entries.TryGetValue(path, out EntryStat entry) ? entry : null;
        }

        public string? Resolved(string folder)
        {
            Looked.Add(folder);
            return _resolved.TryGetValue(folder, out string? to) ? to : folder;
        }

        public bool OutOfReach(string path) => _denied.Contains(path);

        public IReadOnlyList<(byte[] Name, EntryStat Stat)> EntriesOf(string folder)
        {
            Looked.Add(folder);
            return _folders.Contains(folder)
                ? [.. _entries.Where(pair => string.Equals(Path.GetDirectoryName(pair.Key), folder, StringComparison.Ordinal)).Select(pair => (Encoding.UTF8.GetBytes(Path.GetFileName(pair.Key)), pair.Value))]
                : throw new DirectoryNotFoundException();
        }
    }
}
