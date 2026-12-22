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
    public void A_dump_gives_each_sockets_raw_name_and_file_and_tells_abstract_unnamed_and_fileless_ones_apart()
    {
        byte[] latin = [.. "/srv/caf"u8, 0xE9, .. ".sock"u8];
        IReadOnlyList<DiagSocket> sockets = UnixDiag.Parse(
            [Dump(PathSocket(latin, 11, Root), Abstract("bus"), Unnamed(), Named("/srv/a.sock"))], Sequence);

        sockets.Count.ShouldBe(4);
        sockets[0].Name.ShouldBe(latin);
        (sockets[0].IsAbstract, sockets[0].FileInode, sockets[0].FileDevice).ShouldBe((false, (uint?)11, (HostDevice?)Root));
        sockets[0].SocketInode.ShouldBe(SocketInodeOf);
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
        { "an end carrying an error", [Message(3, [0xF4, 0xFF, 0xFF, 0xFF])] },
        { "an end too short for its code", [Message(3, [])] },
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
    [InlineData("/home/u/.ssh/agent\n.sock")]
    public void A_socket_named_in_a_hidden_place_on_a_shown_file_system_and_still_there_alone_is_passed_over(string name)
    {
        // Its file is where its name says, in a folder no command sees, and has no other name.
        FakeFiles files = new FakeFiles().Socket(name, 11, Root);

        Covers(files, Socket(name, 11, Root)).ShouldBeEmpty();
    }

    [Theory]
    [InlineData("from home", "/home/u/staging/s.sock")]
    [InlineData("from /var/tmp", "/var/tmp/staging/s.sock")]
    public void A_socket_bound_in_a_hidden_place_and_renamed_out_of_it_refuses_the_command(string what, string name)
    {
        // Review of round 2: the file now sits in a shown folder at a name the dump does not give.
        FakeFiles files = new FakeFiles().Folder(Path.GetDirectoryName(name)!).Socket("/var/lib/thing/moved.sock", 11, Root);

        Should.Throw<SandboxStartException>(() => Covers(files, Socket(name, 11, Root)), what).Reason.ShouldBe(SandboxReasons.HostSocketUnsafe);
    }

    [Fact]
    public void A_socket_bound_in_a_hidden_place_and_hard_linked_out_of_it_refuses_the_command()
    {
        FakeFiles files = new FakeFiles().Socket("/home/u/staging/s.sock", 11, Root, links: 2).Socket("/var/lib/thing/linked.sock", 11, Root, links: 2);

        Refused(files, Socket("/home/u/staging/s.sock", 11, Root));
    }

    [Fact]
    public void A_name_in_a_hidden_place_now_holding_another_file_refuses_the_command()
    {
        FakeFiles files = new FakeFiles().Socket("/home/u/staging/s.sock", 12, Root);

        Refused(files, Socket("/home/u/staging/s.sock", 11, Root));
    }

    [Fact]
    public void A_socket_bound_through_proc_on_a_shown_file_system_refuses_the_command_without_a_look()
    {
        // "/proc/self/fd/7" named the binding process's descriptor: it means nothing in Saffron's.
        FakeFiles files = new FakeFiles().Resolves("/proc/self/fd/7", "/var/lib/thing").Socket("/var/lib/thing/s.sock", 11, Root);

        Refused(files, Socket("/proc/self/fd/7/s.sock", 11, Root));
        files.Looked.ShouldBeEmpty();
    }

    [Fact]
    public void A_socket_bound_in_a_hidden_place_and_moved_that_has_closed_since_is_passed_over()
    {
        FakeFiles files = new FakeFiles().Folder("/home/u/staging");

        HostSockets.Covers(Mounts, [Socket("/home/u/staging/s.sock", 11, Root)], new HashSet<HostDevice> { Root }, files, stillListed: _ => false).ShouldBeEmpty();
    }

    [Fact]
    public void A_socket_named_through_a_link_in_a_hidden_place_to_a_shown_folder_is_covered_where_it_is()
    {
        // A host process bound "/tmp/link/s.sock" with /tmp/link leading to /var/lib/thing: a command reaches it there.
        FakeFiles files = new FakeFiles().Resolves("/tmp/link", "/var/lib/thing").Socket("/var/lib/thing/s.sock", 11, Root);

        Covers(files, Socket("/tmp/link/s.sock", 11, Root)).ShouldBe(["/var/lib/thing/s.sock"]);
    }

    [Fact]
    public void A_socket_named_in_a_hidden_place_whose_folder_is_gone_refuses_the_command()
    {
        FakeFiles files = new FakeFiles().Resolves("/home/u/.gone", null);

        Refused(files, Socket("/home/u/.gone/s.sock", 11, Root));
    }

    [Fact]
    public void A_socket_named_in_a_hidden_place_this_user_cannot_search_with_no_holder_here_is_passed_over()
    {
        // Root's own private sockets (postfix's, say) keep working.
        FakeFiles files = new FakeFiles().Denied("/home/u/locked/s.sock");

        Covers(files, new FakeProcesses().Holds(SocketInodeOf, inOurs: false, "master"), Socket("/home/u/locked/s.sock", 11, Root)).ShouldBeEmpty();
    }

    [Fact]
    public void A_socket_named_in_a_hidden_place_this_user_cannot_search_held_here_refuses_the_command_naming_it()
    {
        // Review M-1: bound in ~/.x, renamed into a shown folder, then ~/.x made unsearchable; its name tells nothing.
        FakeFiles files = new FakeFiles().Denied("/home/u/locked/s.sock", owner: FakeFiles.ThisUser);
        FakeProcesses processes = new FakeProcesses().Holds(SocketInodeOf, inOurs: true, "python3");

        SandboxStartException refused = Should.Throw<SandboxStartException>(() => Covers(files, processes, Socket("/home/u/locked/s.sock", 11, Root)));

        (refused.Reason, refused.HeldBy).ShouldBe((SandboxReasons.HostSocketUnsafe, "python3"));
    }

    [Fact]
    public void A_name_that_is_not_utf8_in_a_hidden_place_is_looked_at_by_its_bytes_and_in_a_shown_one_refuses_the_command()
    {
        byte[] hidden = [.. "/home/u/caf"u8, 0xE9, .. ".sock"u8];
        byte[] shown = [.. "/var/lib/caf"u8, 0xE9, .. ".sock"u8];

        // A lossy decoder would read the shown name as "caf\uFFFD.sock" and could cover a file of that name instead.
        FakeFiles lossy = new FakeFiles().Socket("/var/lib/caf\uFFFD.sock", 1, Root);
        FakeFiles there = new FakeFiles().Socket(Encoding.Latin1.GetString(hidden), 1, Root);

        Covers(there, Socket(hidden, 1, Root)).ShouldBeEmpty();
        Refused(new FakeFiles().Folder("/home/u"), Socket(hidden, 1, Root));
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

        HostSockets.Covers(Mounts, [Socket("/var/lib/thing/s.sock", 11, Root)], new HashSet<HostDevice> { Root }, files, stillListed: _ => false).ShouldBeEmpty();
        Should.Throw<SandboxStartException>(() => HostSockets.Covers(Mounts, [Socket("/var/lib/thing/s.sock", 11, Root)], new HashSet<HostDevice> { Root }, files, stillListed: _ => true));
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
    public void A_socket_in_a_folder_this_user_can_neither_search_nor_change_with_no_holder_here_is_passed_over()
    {
        FakeFiles files = new FakeFiles().Denied("/var/lib/locked/s.sock");

        Covers(files, new FakeProcesses(), Socket("/var/lib/locked/s.sock", 11, Root)).ShouldBeEmpty();
    }

    [Fact]
    public void A_socket_in_a_folder_this_user_cannot_search_but_owns_refuses_the_command()
    {
        // Review B-1: a command could chmod the folder back and connect.
        FakeFiles files = new FakeFiles().Denied("/var/lib/locked/s.sock", owner: FakeFiles.ThisUser);

        Should.Throw<SandboxStartException>(() => Covers(files, new FakeProcesses(), Socket("/var/lib/locked/s.sock", 11, Root)))
            .Reason.ShouldBe(SandboxReasons.HostSocketUnsafe);
    }

    [Fact]
    public void A_socket_in_a_folder_this_user_cannot_search_whose_folder_cannot_be_resolved_and_owns_refuses_the_command()
    {
        FakeFiles files = new FakeFiles().Resolves("/var/lib/locked", null).Denied("/var/lib/locked/s.sock", owner: FakeFiles.ThisUser);

        Should.Throw<SandboxStartException>(() => Covers(files, new FakeProcesses(), Socket("/var/lib/locked/s.sock", 11, Root)))
            .Reason.ShouldBe(SandboxReasons.HostSocketUnsafe);
    }

    [Fact]
    public void A_socket_in_a_folder_this_user_cannot_search_held_here_refuses_the_command_naming_it()
    {
        // Review M-1: bound in shown/sub, renamed to shown/, sub made unsearchable: its file is where a command reaches.
        FakeFiles files = new FakeFiles().Denied("/var/lib/locked/s.sock");
        FakeProcesses processes = new FakeProcesses().Holds(SocketInodeOf, inOurs: true, "python3");

        Should.Throw<SandboxStartException>(() => Covers(files, processes, Socket("/var/lib/locked/s.sock", 11, Root))).HeldBy.ShouldBe("python3");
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

        IReadOnlySet<HostDevice> visible = HostSockets.VisibleDevices(Mounts, MountTable.Parse(mountInfo), files);

        visible.ShouldBe([Root, new HostDevice(0, 27), new HostDevice(0, 28)], ignoreOrder: true);
    }

    [Theory]
    [InlineData("22 1 259:2 /\n")]
    [InlineData("22 1 two / / rw - ext4 /dev/x rw\n")]
    [InlineData("22 1 259:2 / /a\\04 rw - ext4 /dev/x rw\n")]
    public void A_mount_list_that_cannot_be_read_refuses_the_command(string mountInfo)
    {
        Should.Throw<SandboxStartException>(() => MountTable.Parse(mountInfo)).Reason.ShouldBe(SandboxReasons.HostSocketUnsafe);
    }

    // --- a file's device is its mount's, as the dump and mountinfo give it (infosec F-1, F-2: Btrfs, overlayfs)

    private const string BtrfsMounts =
        "22 1 259:2 / / rw - ext4 /dev/nvme0n1p2 rw\n"
        + "40 22 0:45 /@home /home rw - btrfs /dev/sdb1 rw\n"
        + "41 40 0:45 /@data /home/u/data rw - btrfs /dev/sdb1 rw\n";

    [Fact]
    public void A_files_device_is_its_mounts_by_the_mount_id_not_the_one_statx_gives()
    {
        // On Btrfs statx gives a subvolume's own anonymous device (0:52 here); the dump gives the file system's, 0:45.
        MountTable table = MountTable.Parse(BtrfsMounts);

        table.DeviceOf(mountId: 41, "/home/u/data/s.sock").ShouldBe(new HostDevice(0, 45));
        table.DeviceOf(mountId: 22, "/etc/s.sock").ShouldBe(new HostDevice(259, 2));
    }

    [Fact]
    public void A_mount_id_not_in_the_table_reads_the_mount_list_again()
    {
        // Infosec N-2: a mount made since the list was read.
        MountTable table = MountTable.Parse(BtrfsMounts, reread: () => BtrfsMounts + "50 22 0:60 / /mnt/new rw - ext4 /dev/sdd1 rw\n");

        table.DeviceOf(mountId: 50, "/mnt/new/s.sock").ShouldBe(new HostDevice(0, 60));
    }

    [Fact]
    public void A_mount_id_in_neither_reading_of_the_mount_list_refuses_the_command()
    {
        MountTable table = MountTable.Parse(BtrfsMounts, reread: () => BtrfsMounts);

        Should.Throw<SandboxStartException>(() => table.DeviceOf(mountId: 99, "/home/u/s.sock")).Reason.ShouldBe(SandboxReasons.HostSocketUnsafe);
    }

    [Fact]
    public void A_file_whose_kernel_gives_no_mount_id_refuses_the_command()
    {
        // A kernel older than 5.8 has no STATX_MNT_ID: the device cannot be told for certain (R-077).
        MountTable table = MountTable.Parse(BtrfsMounts);

        Should.Throw<SandboxStartException>(() => table.DeviceOf(mountId: 0, "/home/u/data/s.sock")).Reason.ShouldBe(SandboxReasons.HostSocketUnsafe);
    }

    [Fact]
    public void A_mount_list_whose_bytes_are_not_utf8_refuses_the_command()
    {
        // Infosec N-3: no lossy decoding, of the list or of an escaped byte in a mount point.
        byte[] raw = [.. "22 1 259:2 / /caf"u8, 0xE9, .. " rw - ext4 /dev/x rw\n"u8];

        Should.Throw<SandboxStartException>(() => MountTable.Decode(raw)).Reason.ShouldBe(SandboxReasons.HostSocketUnsafe);
        Should.Throw<SandboxStartException>(() => MountTable.Parse("22 1 259:2 / /caf\\351 rw - ext4 /dev/x rw\n")).Reason.ShouldBe(SandboxReasons.HostSocketUnsafe);
    }

    [Fact]
    public void The_folders_walked_are_the_writable_ones_outermost_first()
    {
        IReadOnlyList<string> mounts = ["--ro-bind", "/", "/", "--bind", "/srv/work", "/srv/work", "--bind", "/srv/work/sub", "/srv/work/sub", "--ro-bind", "/srv/work/.git", "/srv/work/.git", "--chdir", "/srv/work", "--bind", "/x", "/x"];

        HostSockets.WritableShared(mounts).ShouldBe(["/srv/work"]);
    }

    // --- the walk of the working folder

    [Fact]
    public void The_rest_of_the_work_tree_shown_read_only_is_walked_with_the_working_folder()
    {
        // Infosec F-3 and F-5: a project in a subfolder sees the rest of its work tree; a socket renamed there is reachable too.
        IReadOnlyList<string> mounts = ["--ro-bind", "/", "/", "--ro-bind", "/srv/tree", "/srv/tree", "--bind", "/srv/tree/a", "/srv/tree/a", "--chdir", "/srv/tree/a"];

        LinuxCommandSandbox.WalkRoots(mounts, ["/srv/tree"]).ShouldBe(["/srv/tree"]);
    }

    private const string NestedMounts =
        "22 1 259:2 / / rw - ext4 /dev/nvme0n1p2 rw\n"
        + "40 22 0:45 /@work /srv/work rw,relatime - btrfs /dev/sdb1 rw\n"
        + "41 40 0:46 / /srv/work/cache rw,nosuid - tmpfs tmpfs rw\n"
        + "42 40 0:47 / /srv/work/vendor ro,relatime - squashfs /dev/loop3 ro\n";

    [Fact]
    public void The_walk_enters_a_folder_on_the_same_mount_whatever_device_statx_gives_it()
    {
        // A Btrfs subvolume inside the working folder has a device of its own but no mount of its own: it is walked.
        SocketWalk.Enters(40, 40, MountTable.Parse(NestedMounts)).ShouldBeTrue();
    }

    [Fact]
    public void The_walk_enters_a_writable_mount_inside_the_working_folder_and_not_a_read_only_one()
    {
        MountTable table = MountTable.Parse(NestedMounts);

        (SocketWalk.Enters(40, 41, table), SocketWalk.Enters(40, 42, table)).ShouldBe((true, false));
    }

    [Theory]
    [InlineData(false, 0u, 1000u, true)]
    [InlineData(false, 1000u, 1000u, false)]
    [InlineData(true, 0u, 1000u, false)]
    public void The_walk_passes_over_only_a_folder_this_user_can_neither_search_nor_own(bool canSearch, uint owner, uint user, bool passedOver)
    {
        // Another user's folder (a container's volume, uid 999, mode 0700) is out of every command's reach: chmod needs its owner.
        SocketWalk.PassesOver(canSearch, owner, user).ShouldBe(passedOver);
    }

    [Fact]
    public void The_walk_enters_a_mount_the_table_does_not_list()
    {
        SocketWalk.Enters(40, 99, MountTable.Parse(NestedMounts)).ShouldBeTrue();
    }

    [Fact]
    public void The_walk_enters_a_folder_whose_mount_it_cannot_tell()
    {
        SocketWalk.Enters(40, 0, MountTable.Parse(NestedMounts)).ShouldBeTrue();
    }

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
        Should.Throw<SandboxStartException>(() => SocketWalk.Find([work], mostEntries: 4)).Reason.ShouldBe(SandboxReasons.FolderTooLarge);
    }

    [Fact]
    public void The_walk_reads_a_million_entries_and_256_levels_before_it_refuses()
    {
        // Decided on record (2026-12-15): a checkout holding many worktrees (about 136,000 entries) is walked, not refused.
        (SocketWalk.MostEntries, SocketWalk.Deepest).ShouldBe((1_000_000, 256));
    }

    [Fact]
    public void The_walk_says_how_many_entries_it_read()
    {
        string work = Directory.CreateDirectory(Path.Combine(_root, "work", "sub")).Parent!.FullName;
        File.WriteAllText(Path.Combine(work, "a"), "x");
        File.WriteAllText(Path.Combine(work, "sub", "b"), "x");

        SocketWalk.Walk([work], cancellationToken: TestContext.Current.CancellationToken).Entries.ShouldBe(3);
    }

    [Fact]
    public void A_walk_that_is_stopped_ends_and_does_not_refuse()
    {
        string work = Directory.CreateDirectory(Path.Combine(_root, "work")).FullName;

        Should.Throw<OperationCanceledException>(() => SocketWalk.Walk([work], cancellationToken: new CancellationToken(canceled: true)));
    }

    [Fact]
    public void A_working_folder_deeper_than_the_walk_goes_refuses_the_command()
    {
        string work = Directory.CreateDirectory(Path.Combine(_root, "work")).FullName;
        Directory.CreateDirectory(Path.Combine(work, "a", "b", "c"));

        SocketWalk.Find([work], deepest: 3).ShouldBeEmpty();
        Should.Throw<SandboxStartException>(() => SocketWalk.Find([work], deepest: 2)).Reason.ShouldBe(SandboxReasons.FolderTooLarge);
    }

    [Fact]
    public void A_folder_in_the_working_folder_this_user_cannot_search_but_owns_refuses_the_command()
    {
        // Review B-1: a command may chmod it back and connect to a socket inside.
        string work = Directory.CreateDirectory(Path.Combine(_root, "work")).FullName;
        string locked = Directory.CreateDirectory(Path.Combine(work, "locked")).FullName;
        File.SetUnixFileMode(locked, UnixFileMode.None);
        try
        {
            Should.Throw<SandboxStartException>(() => SocketWalk.Find([work])).Reason.ShouldBe(SandboxReasons.HostSocketUnsafe);
        }
        finally
        {
            File.SetUnixFileMode(locked, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
    }

    [Fact]
    public void A_folder_in_the_working_folder_this_user_may_read_but_not_search_refuses_the_command()
    {
        // Infosec D-1: mode 0400 lists its names, but nothing in it can be looked at; the walk refuses rather than throw past it.
        string work = Directory.CreateDirectory(Path.Combine(_root, "work")).FullName;
        string listed = Directory.CreateDirectory(Path.Combine(work, "listed", "inner")).Parent!.FullName;
        File.SetUnixFileMode(listed, UnixFileMode.UserRead);
        try
        {
            Should.Throw<SandboxStartException>(() => SocketWalk.Find([work])).Reason.ShouldBe(SandboxReasons.HostSocketUnsafe);
        }
        finally
        {
            File.SetUnixFileMode(listed, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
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

    // --- who holds a socket named in a hidden place that is not there (infosec N-1; the owner: "Skip other-namespace owners")

    private const string Chromium = "/tmp/.org.chromium.Chromium.X/SingletonSocket";

    [Fact]
    public void A_socket_held_only_by_a_process_in_another_mount_namespace_is_passed_over()
    {
        // A snap's Chromium, or a service with PrivateTmp: its /tmp is its own, so the name is missing here.
        FakeProcesses processes = new FakeProcesses().Holds(SocketInodeOf, inOurs: false, "chromium");

        Covers(new FakeFiles(), processes, Socket(Chromium, 11, Root)).ShouldBeEmpty();
    }

    [Fact]
    public void A_socket_held_by_a_process_in_saffrons_own_mount_namespace_refuses_the_command_naming_it()
    {
        // The reviewer's rename-from-home: the name is gone because the file was moved, maybe into a shown folder.
        FakeProcesses processes = new FakeProcesses().Holds(SocketInodeOf, inOurs: false, "chromium").Holds(SocketInodeOf, inOurs: true, "python3");

        SandboxStartException refused = Should.Throw<SandboxStartException>(() => Covers(new FakeFiles(), processes, Socket("/home/u/staging/s.sock", 11, Root)));

        (refused.Reason, refused.HeldBy).ShouldBe((SandboxReasons.HostSocketUnsafe, "python3"));
    }

    [Fact]
    public void A_socket_whose_holder_cannot_be_found_is_passed_over()
    {
        // Another user's or root's process: its descriptors cannot be read, and it cannot put a file in this user's home.
        Covers(new FakeFiles(), new FakeProcesses(), Socket(Chromium, 11, Root)).ShouldBeEmpty();
    }

    [Fact]
    public void A_socket_hard_linked_out_of_a_hidden_place_by_a_process_here_refuses_the_command()
    {
        FakeFiles files = new FakeFiles().Socket("/home/u/staging/s.sock", 11, Root, links: 2);
        FakeProcesses processes = new FakeProcesses().Holds(SocketInodeOf, inOurs: true, "python3");

        Should.Throw<SandboxStartException>(() => Covers(files, processes, Socket("/home/u/staging/s.sock", 11, Root))).HeldBy.ShouldBe("python3");
    }

    [Fact]
    public void A_socket_bound_through_proc_refuses_the_command_even_when_its_holder_cannot_be_found()
    {
        Should.Throw<SandboxStartException>(() => Covers(new FakeFiles(), new FakeProcesses(), Socket("/proc/self/fd/7/s.sock", 11, Root)))
            .Reason.ShouldBe(SandboxReasons.HostSocketUnsafe);
    }

    // --- what the refusal says of the socket, for the user's row only (issue #31)

    /// <summary>The refusal as the last listing's is told.</summary>
    private static SandboxStartException RefusalOf(FakeFiles files, FakeProcesses processes, params DiagSocket[] sockets)
    {
        SocketCounts look = new();
        SandboxStartException refused = Should.Throw<SandboxStartException>(
            () => HostSockets.Covers(Mounts, sockets, new HashSet<HostDevice> { Root }, files, processes: processes, counts: look));
        return HostSockets.Naming(refused, look.Refused, processes);
    }

    [Fact]
    public void A_refusal_that_is_the_hosts_fault_names_no_socket()
    {
        // The row then says what the agent is told: closing the program would not help.
        FakeProcesses processes = new FakeProcesses().Holds(SocketInodeOf, inOurs: true, "python3");
        DiagSocket socket = Socket("/opt/thing/s.sock", 11, Root);
        FakeFiles ownLocked = new FakeFiles().Resolves("/opt/thing", null).Denied("/opt/thing/s.sock", owner: FakeFiles.ThisUser);

        RefusalOf(ownLocked, processes, socket).Socket.ShouldBeNull("a folder of the user's own that cannot be searched");
        RefusalOf(new FakeFiles(), processes, socket).Socket.ShouldBeNull("a folder that cannot be listed");
        RefusalOf(new FakeFiles { Unsaid = true }, processes, socket).Socket.ShouldBeNull("a kernel that does not say which mount a file is on");
        RefusalOf(new FakeFiles(), new FakeProcesses { Unreadable = true }, Socket(Chromium, 11, Root)).Socket.ShouldBeNull("processes that cannot be read, which decide here");

    }

    [Fact]
    public void A_second_socket_with_a_file_already_looked_for_is_no_more_to_blame_than_the_first()
    {
        // The first has closed since, so it is the second that refuses, from what the look for the first found.
        FakeFiles ownLocked = new FakeFiles().Resolves("/opt/thing", null).Denied("/opt/thing/s.sock", owner: FakeFiles.ThisUser);
        DiagSocket socket = Socket("/opt/thing/s.sock", 11, Root);
        SocketCounts look = new();
        int asked = 0;

        Should.Throw<SandboxStartException>(() => HostSockets.Covers(
            Mounts, [socket, socket], new HashSet<HostDevice> { Root }, ownLocked, stillListed: _ => ++asked == 2, processes: new FakeProcesses(), counts: look));

        (asked, look.Refused, ownLocked.Looked.Count(path => path == "/opt/thing")).ShouldBe((2, null, 1));
    }

    [Theory]
    [InlineData("s.sock")]
    [InlineData("/proc/self/fd/7/s.sock")]
    [InlineData("/app/s.sock")]
    public void A_refusal_for_what_the_socket_is_called_names_it(string name)
    {
        // The last: a container's own path, which is no folder here (R-077).
        RefusalOf(new FakeFiles().Resolves("/app", null), new FakeProcesses(), Socket(name, 11, Root)).Socket.ShouldBe(new HostSocketAtFault(name));
    }

    [Fact]
    public void The_holder_that_must_not_be_closed_is_the_one_named()
    {
        FakeProcesses session = new FakeProcesses { Session = 102 }.Holds(SocketInodeOf, inOurs: false, "x").Holds(SocketInodeOf, inOurs: true, "app").Holds(SocketInodeOf, inOurs: true, "systemd");
        FakeProcesses own = new FakeProcesses { Saffrons = 101 }.Holds(SocketInodeOf, inOurs: false, "x").Holds(SocketInodeOf, inOurs: false, "node");
        DiagSocket relative = Socket("s.sock", 11, Root);

        RefusalOf(new FakeFiles(), session, relative).Socket!.Holder.ShouldBe(new SocketHolder("systemd", 102, SocketHolderKind.UserSession));
        RefusalOf(new FakeFiles(), own, relative).Socket!.Holder.ShouldBe(new SocketHolder("node", 101, SocketHolderKind.SaffronCommand, Elsewhere: true));
    }

    [Fact]
    public void A_refusal_says_which_socket_it_was_and_who_holds_it()
    {
        // The second of two, so it is the one at fault and not the first looked at.
        FakeFiles files = new FakeFiles().Socket("/opt/fine.sock", 5, Root).Folder("/opt/thing");
        FakeProcesses processes = new FakeProcesses { BuildServer = 101 }.Holds(SocketInodeOf, inOurs: false, "chromium").Holds(SocketInodeOf, inOurs: true, "MSBuild").Holds(7, inOurs: true, "other");

        SandboxStartException refused = RefusalOf(files, processes, Socket("/opt/fine.sock", 5, Root), Socket("/opt/thing/s.sock", 11, Root));

        refused.Socket.ShouldBe(new HostSocketAtFault("/opt/thing/s.sock") { Holder = new SocketHolder("MSBuild", 101, SocketHolderKind.DotnetBuildServer), OtherHolders = 1 });
        refused.HeldBy.ShouldBe("MSBuild");
    }

    [Theory]
    [InlineData("/w/tree/a/s.sock", "a/s.sock")]
    [InlineData("/w/tree/s.sock", "s.sock")]
    [InlineData("/w/main/.git/modules/m/s.sock", "/w/main/.git/modules/m/s.sock")]
    [InlineData("/w/tree2/s.sock", "/w/tree2/s.sock")]
    public void A_walked_files_path_is_the_projects_own_and_whole_outside_it(string path, string shown) =>
        LinuxCommandSandbox.InProject(path, ["/w/main/.git/modules", "/w/tree"], "/w/tree/sub").ShouldBe(shown);

    [Fact]
    public void A_refusal_whose_sockets_holder_is_only_in_another_mount_namespace_names_it_too()
    {
        // A command run with the network that binds a relative name (R-077): what to wait for, or stop.
        FakeProcesses processes = new FakeProcesses().Holds(SocketInodeOf, inOurs: false, "node");

        RefusalOf(new FakeFiles(), processes, Socket("s.sock", 11, Root)).Socket
            .ShouldBe(new HostSocketAtFault("s.sock") { Holder = new SocketHolder("node", 100, SocketHolderKind.Program, Elsewhere: true) });
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_refusal_whose_sockets_holder_is_not_known_still_says_which_socket(bool unreadable)
    {
        RefusalOf(new FakeFiles().Folder("/opt/thing"), new FakeProcesses { Unreadable = unreadable }, Socket("/opt/thing/s.sock", 11, Root)).Socket
            .ShouldBe(new HostSocketAtFault("/opt/thing/s.sock"));
    }

    [Fact]
    public void A_name_that_is_not_utf8_is_given_as_near_as_it_can_be_drawn()
    {
        byte[] latin = [.. "/opt/caf"u8, 0xE9, .. ".sock"u8];

        RefusalOf(new FakeFiles(), new FakeProcesses(), Socket(latin, 11, Root)).Socket!.Name.ShouldBe("/opt/caf\uFFFD.sock");
    }

    [Fact]
    public void The_dump_says_which_sockets_listen()
    {
        byte[] listening = PathSocket("/srv/a.sock"u8.ToArray(), 1, Root);
        listening[2] = 10;

        UnixDiag.Parse([Dump(listening, PathSocket("/srv/b.sock"u8.ToArray(), 2, Root))], Sequence).Select(socket => socket.Listening).ShouldBe([true, false]);
    }

    // --- the dumps (infosec F-4: one dump is not atomic across its datagrams)

    [Fact]
    public void The_sockets_listed_are_those_of_two_dumps_together()
    {
        SocketDumps dumps = Dumps([PathSocket("/srv/a.sock"u8.ToArray(), 1, Root)], [PathSocket("/srv/b.sock"u8.ToArray(), 2, Root)]);

        dumps.Listed().Select(socket => socket.FileInode).ShouldBe([1u, 2u], ignoreOrder: true);
    }

    [Fact]
    public void A_socket_listed_in_either_of_two_further_dumps_is_still_listed()
    {
        SocketDumps dumps = Dumps([], [], [], [PathSocket("/srv/a.sock"u8.ToArray(), 1, Root)]);
        _ = dumps.Listed();

        dumps.StillListed(Socket("/srv/a.sock", 1, Root)).ShouldBeTrue();
    }

    [Fact]
    public void A_socket_missing_from_both_further_dumps_has_closed()
    {
        SocketDumps dumps = Dumps([], [], [PathSocket("/srv/b.sock"u8.ToArray(), 2, Root)], []);
        _ = dumps.Listed();

        dumps.StillListed(Socket("/srv/a.sock", 1, Root)).ShouldBeFalse();
    }

    [Fact]
    public void A_closed_socket_whose_files_number_went_to_a_new_one_has_closed()
    {
        // Issue #63: ext4 gives a removed file's inode to the next file made, so another program's new socket, seconds old, was
        // taken for the closed one, whose name was gone: every command was refused as unsafe (9 of 9 such refusals under load).
        SocketDumps dumps = Dumps([], [], [PathSocket("/srv/new.sock"u8.ToArray(), 1, Root, socket: 9002)], [PathSocket("/srv/new.sock"u8.ToArray(), 1, Root, socket: 9002)]);
        _ = dumps.Listed();

        dumps.StillListed(Socket("/srv/a.sock", 1, Root)).ShouldBeFalse();
    }

    [Fact]
    public void A_socket_that_closes_after_a_further_dump_made_for_another_has_closed()
    {
        // The first question's two further dumps list both; by the second question the other has closed as well.
        byte[][] both = [PathSocket("/srv/a.sock"u8.ToArray(), 1, Root), PathSocket("/srv/b.sock"u8.ToArray(), 2, Root, socket: 9002)];
        SocketDumps dumps = Dumps([], [], both, both, [], []);
        _ = dumps.Listed();

        dumps.StillListed(Socket("/srv/a.sock", 1, Root)).ShouldBeTrue();
        dumps.StillListed(Socket("/srv/b.sock", 2, Root) with { SocketInode = 9002 }).ShouldBeFalse();
    }

    // --- several sockets of one name and file (infosec M-1 on issue #63): a listener and each connection it accepted

    private const string Service = "/var/lib/thing/s.sock";

    private static byte[] Of(uint socket) => PathSocket(Encoding.UTF8.GetBytes(Service), 11, Root, socket);

    /// <summary>The covers for what the first two of the dumps list, the rest being those made to ask whether a socket has closed.</summary>
    private static IReadOnlyList<string> CoversFrom(SocketDumps dumps, FakeFiles files, IProcessTable? processes = null) =>
        HostSockets.Covers(Mounts, dumps.Listed(), new HashSet<HostDevice> { Root }, files, dumps.StillListed, processes);

    private static void RefusedFrom(SocketDumps dumps, FakeFiles files) =>
        Should.Throw<SandboxStartException>(() => CoversFrom(dumps, files)).Reason.ShouldBe(SandboxReasons.HostSocketUnsafe);

    [Fact]
    public void A_renamed_listener_listed_after_its_connection_that_closes_refuses_the_command()
    {
        byte[][] both = [Of(9002), Of(9001)];

        RefusedFrom(Dumps(both, both, [Of(9001)], [Of(9001)], [Of(9001)], [Of(9001)]), new FakeFiles().Folder("/var/lib/thing"));
    }

    [Fact]
    public void A_renamed_listener_only_a_connection_of_which_was_listed_refuses_the_command()
    {
        // One dump is not one moment, and two may both miss a socket: the further ones name it by the connection's name and file.
        RefusedFrom(Dumps([Of(9002)], [Of(9002)], [Of(9001)], [Of(9001)]), new FakeFiles().Folder("/var/lib/thing"));
    }

    [Fact]
    public void A_socket_made_between_the_dumps_at_a_closed_ones_name_and_file_number_then_renamed_refuses_the_command()
    {
        RefusedFrom(Dumps([Of(9001)], [Of(9002)], [Of(9002)], [Of(9002)], [Of(9002)], [Of(9002)]), new FakeFiles().Folder("/var/lib/thing"));
    }

    [Fact]
    public void A_service_whose_connections_all_close_as_they_are_looked_for_and_whose_listener_is_gone_does_not_refuse()
    {
        byte[][] listed = [Of(9001), Of(9002), Of(9003)];

        CoversFrom(Dumps(listed, listed, [], []), new FakeFiles().Folder("/var/lib/thing")).ShouldBeEmpty();
    }

    [Fact]
    public void A_busy_service_at_its_own_name_is_covered_and_never_asked_about()
    {
        // Only two dumps can be made: a third would throw.
        SocketDumps dumps = Dumps([Of(9002), Of(9001), Of(9003)], [Of(9004), Of(9001), Of(9005)]);

        CoversFrom(dumps, new FakeFiles().Socket(Service, 11, Root)).ShouldBe([Service]);
    }

    [Fact]
    public void A_service_with_very_many_connections_is_looked_for_once()
    {
        byte[][] listed = [.. Enumerable.Range(1, 5000).Select(number => Of((uint)number))];
        FakeFiles files = new FakeFiles().Socket(Service, 11, Root);

        CoversFrom(Dumps(listed, listed), files).ShouldBe([Service]);

        files.Looked.Count(path => path == Service).ShouldBe(1);
    }

    [Fact]
    public void A_listener_held_here_refuses_the_command_though_its_connection_is_held_only_elsewhere()
    {
        // The connection's holder says nothing of the listener's: each is asked by its own inode.
        byte[] listener = PathSocket("/home/u/staging/s.sock"u8.ToArray(), 11, Root, 9001);
        byte[] connection = PathSocket("/home/u/staging/s.sock"u8.ToArray(), 11, Root, 9002);
        FakeProcesses processes = new FakeProcesses().Holds(9002, inOurs: false, "worker").Holds(9001, inOurs: true, "python3");
        SocketDumps dumps = Dumps([connection, listener], [connection, listener], [connection, listener], [connection, listener]);

        Should.Throw<SandboxStartException>(() => CoversFrom(dumps, new FakeFiles(), processes)).HeldBy.ShouldBe("python3");
    }

    [Fact]
    public void A_closed_connection_held_here_does_not_answer_for_its_listener_held_only_elsewhere()
    {
        // Behind a folder this user cannot search, the holders decide: the connection's answer is not kept for the listener.
        FakeProcesses processes = new FakeProcesses().Holds(9002, inOurs: true, "client").Holds(9001, inOurs: false, "service");
        FakeFiles files = new FakeFiles().Denied(Service);

        CoversFrom(Dumps([Of(9002), Of(9001)], [Of(9002), Of(9001)], [Of(9001)], [Of(9001)]), files, processes).ShouldBeEmpty();
    }

    [Fact]
    public void A_listener_held_here_is_asked_about_after_its_connection_held_only_elsewhere_was_passed_over()
    {
        // The other way round: that the connection is passed over is not kept for the listener either.
        FakeProcesses processes = new FakeProcesses().Holds(9002, inOurs: false, "worker").Holds(9001, inOurs: true, "python3");
        SocketDumps dumps = Dumps([Of(9002), Of(9001)], [Of(9002), Of(9001)], [Of(9001)], [Of(9001)]);

        Should.Throw<SandboxStartException>(() => CoversFrom(dumps, new FakeFiles().Denied(Service), processes)).HeldBy.ShouldBe("python3");
    }

    [Fact]
    public void Sockets_that_close_one_after_another_are_looked_for_a_bounded_number_of_times_and_then_refuse()
    {
        // Each is gone only once it is asked about, so each asks for two dumps more (infosec L-1).
        int made = 0;
        byte[][] all = [.. Enumerable.Range(1, 50).Select(number => PathSocket(Encoding.UTF8.GetBytes($"/var/lib/thing/{number}.sock"), (uint)number, Root, (uint)(100 + number)))];
        SocketDumps dumps = new(
            request =>
            {
                int closed = ++made <= 2 ? 0 : (made - 1) / 2;
                return [Dump(RequestSequence(request), all[closed..])];
            },
            () => (uint)made + 1);

        RefusedFrom(dumps, new FakeFiles().Folder("/var/lib/thing"));

        made.ShouldBe(2 + (2 * SocketDumps.MostFurther));
    }

    [Fact]
    public void A_further_dump_that_cannot_be_made_leaves_the_socket_listed()
    {
        int made = 0;
        SocketDumps dumps = new(request => ++made > 2 ? throw new IOException("gone") : [Dump(RequestSequence(request), [])], () => (uint)made + 1);
        _ = dumps.Listed();

        dumps.StillListed(Socket("/srv/a.sock", 1, Root)).ShouldBeTrue();
    }

    // --- the folders anyone may write

    [Fact]
    public void Var_tmp_is_hidden_wherever_it_is_a_folder_and_another_candidate_only_when_anyone_may_write_it()
    {
        FakeFiles files = new FakeFiles()
            .Entry("/var/tmp", 1, Root, socket: false, folder: true, mode: 0x4000 | 0x1ED)
            .Entry("/var/crash", 2, Root, socket: false, folder: true, mode: 0x4000 | 0x3FF)
            .Entry("/var/metrics", 3, Root, socket: false, folder: true, mode: 0x4000 | 0x1FF);
        HostSocketSources sources = HostSocketSources.System with { Files = _ => files };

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
        CapturingLogger<LinuxCommandSandbox> log = new();
        CommandRunner runner = new(new LinuxCommandSandbox(log, sources), NullLogger.Instance);

        CommandResult result = await runner.RunAsync(CommandPolicy.For(work, [], home, data, null, null), "touch ran", work, TimeSpan.FromSeconds(10), null, TestContext.Current.CancellationToken);

        result.SandboxFailure.ShouldBe(SandboxReasons.HostSocketUnsafe);
        result.ForUserOnly.ShouldBeNull("no socket is at fault, so the row says what the agent is told");
        log.Entries.Where(entry => entry.Id.Id == 7007).Select(entry => entry.Message)
            .ShouldBe(["Command refused over the host's sockets: host_socket_unsafe; 0 listed, 0 listening, 0 placed to cover"]);
        File.Exists(Path.Combine(work, "ran")).ShouldBeFalse();
    }

    // --- helpers

    /// <summary>Dumps that answer each request in turn with the sockets given for it, under the request's own sequence number.</summary>
    private static SocketDumps Dumps(params byte[][][] each)
    {
        int made = 0;
        uint next = 100;
        return new(request => [Dump(RequestSequence(request), each[made++])], () => next++);
    }

    private static uint RequestSequence(byte[] request) => BinaryPrimitives.ReadUInt32LittleEndian(request.AsSpan(8));

    private void Listen(string path)
    {
        Socket socket = new(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        _listening.Add(socket);
        socket.Bind(new UnixDomainSocketEndPoint(path));
        socket.Listen();
    }

    private static IReadOnlyList<string> Covers(FakeFiles files, params DiagSocket[] sockets) =>
        HostSockets.Covers(Mounts, sockets, new HashSet<HostDevice> { Root }, files);

    private static IReadOnlyList<string> Covers(FakeFiles files, FakeProcesses processes, params DiagSocket[] sockets) =>
        HostSockets.Covers(Mounts, sockets, new HashSet<HostDevice> { Root }, files, processes: processes);

    /// <summary>The socket's own inode (<c>udiag_ino</c>), as every test socket has: not its file's.</summary>
    private const uint SocketInodeOf = 9001;

    private static void Refused(FakeFiles files, params DiagSocket[] sockets) =>
        Should.Throw<SandboxStartException>(() => Covers(files, sockets)).Reason.ShouldBe(SandboxReasons.HostSocketUnsafe);

    private static DiagSocket Socket(string name, uint inode, HostDevice device) => Socket(Encoding.UTF8.GetBytes(name), inode, device);

    private static DiagSocket Socket(byte[] name, uint inode, HostDevice device) => new(name, IsAbstract: false, inode, device, SocketInodeOf);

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

    private static byte[] Socket(byte family = 1, byte[]? attributes = null, uint socket = SocketInodeOf)
    {
        byte[] message = new byte[16];
        message[0] = family;
        message[1] = 1;
        BinaryPrimitives.WriteUInt32LittleEndian(message.AsSpan(4), socket);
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

    private static byte[] PathSocket(byte[] name, uint inode, HostDevice device, uint socket = SocketInodeOf) => Socket(socket: socket, attributes: [.. Attribute(0, [.. name, 0]), .. Attribute(1, FileOf(inode, device))]);

    private static byte[] Named(string name) => Socket(attributes: Attribute(0, [.. Encoding.UTF8.GetBytes(name), 0]));

    private static byte[] Abstract(string name) => Socket(attributes: Attribute(0, [0, .. Encoding.UTF8.GetBytes(name)]));

    private static byte[] Unnamed() => Socket();

    private static int Padding(int length) => ((length + 3) & ~3) - length;

    /// <summary>The host's processes as a test lays them out: who holds which socket, in which mount namespace.</summary>
    private sealed class FakeProcesses : IProcessTable
    {
        private readonly List<(uint Socket, SocketOwner Owner)> _held = [];

        /// <summary>A build server by its command line; every other holder is only a program.</summary>
        public uint? BuildServer { get; init; }

        /// <summary>The processes cannot be read.</summary>
        public bool Unreadable { get; init; }

        public FakeProcesses Holds(uint socket, bool inOurs, string command)
        {
            _held.Add((socket, new SocketOwner(inOurs, command, (uint)(100 + _held.Count))));
            return this;
        }

        public uint? Session { get; init; }

        public uint? Saffrons { get; init; }

        public SocketHolderKind KindOf(SocketOwner owner) =>
            owner.Process == BuildServer ? SocketHolderKind.DotnetBuildServer
            : owner.Process == Session ? SocketHolderKind.UserSession
            : owner.Process == Saffrons ? SocketHolderKind.SaffronCommand
            : SocketHolderKind.Program;

        public IReadOnlyList<SocketOwner> OwnersOf(uint socketInode) => Unreadable ? throw new SandboxStartException(SandboxReasons.HostSocketUnsafe) : [.. _held.Where(each => each.Socket == socketInode).Select(each => each.Owner)];
    }

    /// <summary>The host's files as a test lays them out; every path it is asked about is noted.</summary>
    private sealed class FakeFiles : IHostFiles
    {
        private readonly Dictionary<string, EntryStat> _entries = new(StringComparer.Ordinal);
        private readonly Dictionary<string, string?> _resolved = new(StringComparer.Ordinal);
        private readonly Dictionary<string, uint> _denied = new(StringComparer.Ordinal);

        /// <summary>The user Saffron runs as, in these tests.</summary>
        public const uint ThisUser = 1000;

        /// <summary>Another user (root): a folder of theirs this user cannot change.</summary>
        public const uint OtherUser = 0;

        public uint User => ThisUser;
        private readonly HashSet<string> _folders = new(StringComparer.Ordinal);

        public List<string> Looked { get; } = [];

        /// <summary>No file's mount is said.</summary>
        public bool Unsaid { get; init; }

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

        /// <summary>A folder on the way to <paramref name="path"/> this user cannot search, owned by <paramref name="owner"/>.</summary>
        public FakeFiles Denied(string path, uint owner = OtherUser)
        {
            _denied[path] = owner;
            return this;
        }

        public EntryStat? Lstat(string path)
        {
            Looked.Add(path);
            if (Unsaid)
            {
                // As the mount table does for a file whose mount id it was not given.
                throw new SandboxStartException(SandboxReasons.HostSocketUnsafe);
            }

            return _denied.ContainsKey(path) ? throw new UnauthorizedAccessException() : _entries.TryGetValue(path, out EntryStat entry) ? entry : null;
        }

        /// <summary>A raw name, one character for each byte: the ASCII names the tests use read as themselves.</summary>
        public EntryStat? Lstat(byte[] path) => Lstat(Encoding.Latin1.GetString(path));

        public string? Resolved(string folder)
        {
            Looked.Add(folder);
            return _resolved.TryGetValue(folder, out string? to) ? to : folder;
        }

        public EntryStat? Blocking(string path) =>
            _denied.TryGetValue(path, out uint owner) ? new EntryStat(Root.Major, Root.Minor, 1, 2, 0x4000, Uid: owner) : null;

        public IReadOnlyList<(byte[] Name, EntryStat Stat)> EntriesOf(string folder)
        {
            Looked.Add(folder);
            return _folders.Contains(folder)
                ? [.. _entries.Where(pair => string.Equals(Path.GetDirectoryName(pair.Key), folder, StringComparison.Ordinal)).Select(pair => (Encoding.UTF8.GetBytes(Path.GetFileName(pair.Key)), pair.Value))]
                : throw new DirectoryNotFoundException();
        }
    }
}
