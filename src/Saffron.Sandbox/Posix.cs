using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using Saffron.Core.Commands;

namespace Saffron.Sandbox;

/// <summary>What <c>statx(2)</c> says of one entry, not followed: its file system, its inode, its links, its type and its mount.</summary>
/// <param name="DeviceMajor">The major number of the file system's device (the mount's, through <see cref="SystemHostFiles"/>).</param>
/// <param name="DeviceMinor">The minor number of the file system's device.</param>
/// <param name="MountId">The mount it is reached through (<c>stx_mnt_id</c>, as <c>/proc/self/mountinfo</c> numbers it); 0 when the kernel does not say.</param>
/// <param name="Uid">The user that owns it: the only one, with no capability, who may change its mode.</param>
internal readonly record struct EntryStat(uint DeviceMajor, uint DeviceMinor, ulong Inode, uint Links, uint Mode, ulong MountId = 0, uint Uid = 0)
{
    private const uint TypeMask = 0xF000;
    private const uint SocketType = 0xC000;
    private const uint DirectoryType = 0x4000;
    private const uint SymlinkType = 0xA000;
    private const uint RegularType = 0x8000;

    public bool IsSocket => (Mode & TypeMask) == SocketType;

    public bool IsDirectory => (Mode & TypeMask) == DirectoryType;

    public bool IsLink => (Mode & TypeMask) == SymlinkType;

    public bool IsRegular => (Mode & TypeMask) == RegularType;

    /// <summary>Anyone may write in it, and only an entry's owner may remove it: a shared folder such as <c>/tmp</c>.</summary>
    public bool IsSharedFolder => IsDirectory && (Mode & 0x200) != 0 && (Mode & 0x2) != 0;

    public HostDevice Device => new(DeviceMajor, DeviceMinor);
}

/// <summary>
/// An entry with its size and times, in nanoseconds since 1970 (ADR 0081): of its content's last change, of any last change, and of
/// its birth, null where the file system keeps none.
/// </summary>
internal readonly record struct EntryState(EntryStat Stat, ulong Size, long Modified, long Changed, long? Born);

/// <summary>A file system's device by its major and minor numbers, as <c>mountinfo</c> and <c>statx</c> give them.</summary>
internal readonly record struct HostDevice(uint Major, uint Minor)
{
    /// <summary>The kernel's own encoding (<c>MAJOR(dev) &lt;&lt; 20 | MINOR(dev)</c>), as <c>unix_diag_vfs</c> gives it.</summary>
    public static HostDevice FromKernel(uint encoded) => new(encoded >> 20, encoded & 0xFFFFF);
}

/// <summary>
/// The few system calls the host-socket cover needs (ADR 0067, point 2, as built): <c>statx(2)</c>, a <c>NETLINK_SOCK_DIAG</c>
/// socket, and a folder read through descriptors that never follows a link. Source-generated P/Invoke into libc, AOT-safe.
/// <c>struct statx</c> and <c>struct dirent64</c> have one layout on the 64-bit architectures Saffron runs on.
/// </summary>
internal static unsafe partial class Posix
{
    private const string LibC = "libc";
    private const int AtCurrentDirectory = -100;
    private const int AtSymlinkNoFollow = 0x100;
    private const int AtEmptyPath = 0x1000;
    private const uint StatxBasicStats = 0x7ff;
    private const uint StatxNeeded = 0x1 | 0x2 | 0x4 | 0x8 | 0x100; // type, mode, nlink, uid, ino
    private const uint StatxMountId = 0x1000;
    private const uint StatxAsked = StatxBasicStats | StatxMountId;
    private const uint StatxBirth = 0x800;
    private const uint StatxTimes = 0x40 | 0x80 | 0x200; // mtime, ctime, size

    private const int NoSuchEntry = 2;
    private const int NotAFolder = 20;
    private const int AccessDenied = 13;
    private const int Interrupted = 4;

    /// <summary>How much a file may grow between its size being asked and its being read.</summary>
    private const int GrownBy = 64 * 1024;

    private const int NetlinkFamily = 16;
    private const int RawSocket = 3;
    private const int CloseOnExecSocket = 0x80000;
    private const int SockDiagProtocol = 4;
    private const int MessageTruncated = 0x20;

    // open(2) flags; O_NOFOLLOW and O_DIRECTORY differ on arm64.
    private const int CloseOnExec = 0x80000;
    private const int ReadOnly = 0;
    private const int NonBlocking = 0x800;
    private const int PathOnly = 0x200000;
    private static readonly int NoFollow = RuntimeInformation.ProcessArchitecture is Architecture.Arm64 ? 0x8000 : 0x20000;
    private static readonly int DirectoryOnly = RuntimeInformation.ProcessArchitecture is Architecture.Arm64 ? 0x4000 : 0x10000;

    /// <summary>The most bytes one dump may take before it is taken to be wrong (a full list is far smaller).</summary>
    private const int MostDumpBytes = 64 * 1024 * 1024;

    private const int ReceiveBuffer = 256 * 1024;

    /// <summary>
    /// The entry at <paramref name="path"/>, not followed; null when there is none (or a step on the way is not a folder).
    /// Throws <see cref="UnauthorizedAccessException"/> when a folder on the way cannot be searched, <see cref="IOException"/> otherwise.
    /// </summary>
    public static EntryStat? Lstat(string path)
    {
        Statx buffer;
        if (statx(AtCurrentDirectory, path, AtSymlinkNoFollow, StatxAsked, &buffer) != 0)
        {
            return Failed(Marshal.GetLastPInvokeError());
        }

        return Of(buffer);
    }

    /// <summary>As <see cref="Lstat(string)"/>, links followed.</summary>
    public static EntryStat? Stat(string path)
    {
        Statx buffer;
        if (statx(AtCurrentDirectory, path, 0, StatxAsked, &buffer) != 0)
        {
            return Failed(Marshal.GetLastPInvokeError());
        }

        return Of(buffer);
    }

    /// <summary>The user this process acts as, whose files it may change the mode of.</summary>
    public static uint EffectiveUser => geteuid();

    /// <summary>This user may search the folder at <paramref name="path"/>, links followed.</summary>
    public static bool CanSearch(string path)
    {
        const int Search = 1;
        const int EffectiveIds = 0x200;
        return faccessat_text(AtCurrentDirectory, path, Search, EffectiveIds) == 0;
    }

    /// <summary>As <see cref="Lstat(string)"/>, for a path given as raw bytes (a socket's name, which need not be UTF-8).</summary>
    public static EntryStat? Lstat(byte[] path) => LstatAt(AtCurrentDirectory, path);

    /// <summary>The entry <paramref name="name"/> in the folder open at <paramref name="folder"/>, not followed; as <see cref="Lstat(string)"/>.</summary>
    public static EntryStat? LstatAt(int folder, byte[] name)
    {
        Statx buffer;
        fixed (byte* bytes = Terminated(name))
        {
            if (statx_bytes(folder, bytes, AtSymlinkNoFollow, StatxAsked, &buffer) != 0)
            {
                return Failed(Marshal.GetLastPInvokeError());
            }
        }

        return Of(buffer);
    }

    /// <summary>As <see cref="Lstat(string)"/>, with the entry's size and times.</summary>
    public static EntryState? StateAt(string path) => StateAt(AtCurrentDirectory, System.Text.Encoding.UTF8.GetBytes(path));

    /// <summary>As <see cref="LstatAt"/>, with the entry's size and times.</summary>
    public static EntryState? StateAt(int folder, byte[] name)
    {
        Statx buffer;
        fixed (byte* bytes = Terminated(name))
        {
            if (statx_bytes(folder, bytes, AtSymlinkNoFollow, StatxAsked | StatxBirth, &buffer) != 0)
            {
                Failed(Marshal.GetLastPInvokeError());
                return null;
            }
        }

        if ((buffer.Mask & StatxTimes) != StatxTimes)
        {
            throw new IOException("statx gave too little.");
        }

        long born = buffer.Born.Nanoseconds;
        return new EntryState(Of(buffer), buffer.Size, buffer.Modified.Nanoseconds, buffer.Changed.Nanoseconds, (buffer.Mask & StatxBirth) != 0 && born > 0 ? born : null);
    }

    /// <summary>The folder open at <paramref name="descriptor"/>.</summary>
    public static EntryStat Fstat(int descriptor)
    {
        Statx buffer;
        byte empty = 0;
        if (statx_bytes(descriptor, &empty, AtEmptyPath, StatxAsked, &buffer) != 0)
        {
            throw new IOException("statx failed.", Marshal.GetLastPInvokeError());
        }

        return Of(buffer);
    }

    private static EntryStat? Failed(int error) => error switch
    {
        NoSuchEntry or NotAFolder => null,
        AccessDenied => throw new UnauthorizedAccessException(),
        _ => throw new IOException("statx failed.", error),
    };

    private static EntryStat Of(Statx buffer) =>
        (buffer.Mask & StatxNeeded) != StatxNeeded
            ? throw new IOException("statx gave too little.")
            : new EntryStat(buffer.DeviceMajor, buffer.DeviceMinor, buffer.Inode, buffer.Links, buffer.ModeAndType, (buffer.Mask & StatxMountId) != 0 ? buffer.MountId : 0, buffer.Uid);

    /// <summary>
    /// One <c>NETLINK_SOCK_DIAG</c> dump of every Unix socket in this process's network namespace, each datagram as received,
    /// up to the message that ends it. Throws <see cref="SandboxStartException"/> (<see cref="SandboxReasons.HostSocketUnsafe"/>)
    /// when the socket cannot be made, a datagram was cut, or the dump does not end.
    /// </summary>
    public static IReadOnlyList<byte[]> DumpUnixSockets(byte[] request)
    {
        ArgumentNullException.ThrowIfNull(request);
        int socket = socket_netlink(NetlinkFamily, RawSocket | CloseOnExecSocket, SockDiagProtocol);
        if (socket < 0)
        {
            throw new SandboxStartException(SandboxReasons.HostSocketUnsafe);
        }

        try
        {
            fixed (byte* bytes = request)
            {
                if (send(socket, bytes, (nuint)request.Length, 0) != request.Length)
                {
                    throw new SandboxStartException(SandboxReasons.HostSocketUnsafe);
                }
            }

            List<byte[]> received = [];
            long total = 0;
            byte[] buffer = new byte[ReceiveBuffer];
            while (true)
            {
                nint length;
                fixed (byte* bytes = buffer)
                {
                    do
                    {
                        length = recv(socket, bytes, (nuint)buffer.Length, MessageTruncated);
                    }
                    while (length < 0 && Marshal.GetLastPInvokeError() == Interrupted);
                }

                // MSG_TRUNC: the datagram's whole length, so a datagram larger than the buffer is seen as cut.
                if (length <= 0 || length > buffer.Length)
                {
                    throw new SandboxStartException(SandboxReasons.HostSocketUnsafe);
                }

                total += length;
                if (total > MostDumpBytes)
                {
                    throw new SandboxStartException(SandboxReasons.HostSocketUnsafe);
                }

                byte[] datagram = buffer.AsSpan(0, (int)length).ToArray();
                received.Add(datagram);
                if (UnixDiag.Ends(datagram))
                {
                    return received;
                }
            }
        }
        finally
        {
            _ = close(socket);
        }
    }

    /// <summary>
    /// Opens the folder <paramref name="name"/> inside the folder open at <paramref name="parent"/> (or <paramref name="name"/>
    /// itself, absolute, when <paramref name="parent"/> is <c>AT_FDCWD</c>), never through a link; -1 when it is not a folder
    /// now or cannot be opened. Throws <see cref="UnauthorizedAccessException"/> when it may not be read.
    /// </summary>
    public static int OpenFolder(int parent, byte[] name)
    {
        fixed (byte* bytes = Terminated(name))
        {
            int descriptor = openat(parent, bytes, DirectoryOnly | NoFollow | CloseOnExec, 0);
            if (descriptor >= 0)
            {
                return descriptor;
            }

            return Marshal.GetLastPInvokeError() == AccessDenied ? throw new UnauthorizedAccessException() : -1;
        }
    }

    /// <summary>
    /// The bytes of the file at <paramref name="path"/> when it is a regular file of at most <paramref name="largest"/> bytes,
    /// else null (feature 0024, review round 1, m2 and infosec N-1). Opened without following a link at its last step and
    /// without waiting (a pipe opens at once), and judged on that open handle, so what is read is what was judged.
    /// </summary>
    public static byte[]? ReadRegularFile(string path, int largest)
    {
        ArgumentNullException.ThrowIfNull(path);
        return ReadRegularFileAt(AtCurrentDirectory, System.Text.Encoding.UTF8.GetBytes(path), largest);
    }

    /// <summary>As <see cref="ReadRegularFile"/>, for the entry <paramref name="name"/> in the folder open at <paramref name="folder"/>.</summary>
    public static byte[]? ReadRegularFileAt(int folder, byte[] name, int largest)
    {
        int descriptor;
        fixed (byte* bytes = Terminated(name))
        {
            descriptor = openat(folder, bytes, ReadOnly | NoFollow | CloseOnExec | NonBlocking, 0);
        }

        if (descriptor < 0)
        {
            return null;
        }

        try
        {
            Statx buffer;
            byte empty = 0;
            if (statx_bytes(descriptor, &empty, AtEmptyPath, StatxAsked, &buffer) != 0
                || (buffer.Mask & StatxNeeded) != StatxNeeded || !new EntryStat(0, 0, 0, 0, buffer.ModeAndType).IsRegular || buffer.Size > (ulong)largest)
            {
                return null;
            }

            // Read to the end, never past one byte over the limit or far past the size it had: a file that grew since by more
            // is refused as too large.
            byte[] content = new byte[Math.Min((long)largest, (long)buffer.Size + GrownBy) + 1];
            int total = 0;
            fixed (byte* start = content)
            {
                while (total < content.Length)
                {
                    nint got = read(descriptor, start + total, (nuint)(content.Length - total));
                    if (got < 0 && Marshal.GetLastPInvokeError() == Interrupted)
                    {
                        continue;
                    }

                    if (got <= 0)
                    {
                        break;
                    }

                    total += (int)got;
                }
            }

            return total == content.Length ? null : content[..total];
        }
        finally
        {
            _ = close(descriptor);
        }
    }

    /// <summary>
    /// Whether the regular file <paramref name="name"/> in the folder open at <paramref name="folder"/> holds <paramref name="sought"/>,
    /// read piece by piece through <paramref name="buffer"/> to its end or past <paramref name="most"/> bytes, with how many were
    /// read; null when it cannot be read. Opened as <see cref="ReadRegularFileAt"/> opens one.
    /// </summary>
    public static bool? Holds(int folder, byte[] name, ReadOnlySpan<byte> sought, byte[] buffer, long most, out long total)
    {
        total = 0;
        int descriptor;
        fixed (byte* bytes = Terminated(name))
        {
            descriptor = openat(folder, bytes, ReadOnly | NoFollow | CloseOnExec | NonBlocking, 0);
        }

        if (descriptor < 0)
        {
            return null;
        }

        try
        {
            // The end of each piece goes before the next: what is sought may lie across them.
            int kept = 0;
            fixed (byte* start = buffer)
            {
                while (total <= most)
                {
                    nint got = read(descriptor, start + kept, (nuint)(buffer.Length - kept));
                    if (got < 0)
                    {
                        if (Marshal.GetLastPInvokeError() == Interrupted)
                        {
                            continue;
                        }

                        return null;
                    }

                    if (got == 0)
                    {
                        return false;
                    }

                    total += got;
                    Span<byte> piece = buffer.AsSpan(0, kept + (int)got);
                    if (piece.IndexOf(sought) >= 0)
                    {
                        return true;
                    }

                    kept = Math.Min(sought.Length - 1, piece.Length);
                    piece[^kept..].CopyTo(buffer);
                }
            }

            return false;
        }
        finally
        {
            _ = close(descriptor);
        }
    }

    /// <summary>
    /// A handle on the entry <paramref name="name"/> itself (<c>O_PATH</c>: a link is not followed, nothing of it is read), in the
    /// folder <paramref name="parent"/> holds, or an absolute path when that is null; null when there is none.
    /// </summary>
    public static SafeFileHandle? OpenPath(SafeFileHandle? parent, string name)
    {
        fixed (byte* bytes = Terminated(System.Text.Encoding.UTF8.GetBytes(name)))
        {
            int descriptor = openat(parent is null ? AtCurrentDirectory : (int)parent.DangerousGetHandle(), bytes, PathOnly | NoFollow | CloseOnExec, 0);
            GC.KeepAlive(parent);
            if (descriptor >= 0)
            {
                return new SafeFileHandle(descriptor, ownsHandle: true);
            }

            int error = Marshal.GetLastPInvokeError();
            return error is NoSuchEntry or NotAFolder ? null : throw new IOException("openat failed.", error);
        }
    }

    /// <summary>The descriptor for <see cref="OpenFolder"/> to start from: an absolute path.</summary>
    public const int FromRoot = AtCurrentDirectory;

    /// <summary>Each entry's name and type (<c>d_type</c>) in the folder open at <paramref name="descriptor"/>, "." and ".." left out. Leaves it open.</summary>
    public static List<(byte[] Name, byte Type)> Entries(int descriptor)
    {
        int copy = dup(descriptor);
        if (copy < 0)
        {
            throw new IOException("dup failed.", Marshal.GetLastPInvokeError());
        }

        nint folder = fdopendir(copy);
        if (folder == 0)
        {
            _ = close(copy);
            throw new IOException("fdopendir failed.", Marshal.GetLastPInvokeError());
        }

        try
        {
            List<(byte[], byte)> entries = [];
            while (true)
            {
                Marshal.SetLastPInvokeError(0);
                Dirent* entry = readdir(folder);
                if (entry is null)
                {
                    int error = Marshal.GetLastPInvokeError();
                    return error == 0 ? entries : throw new IOException("readdir failed.", error);
                }

                ReadOnlySpan<byte> name = MemoryMarshal.CreateReadOnlySpanFromNullTerminated(&entry->Name);
                if (name.SequenceEqual("."u8) || name.SequenceEqual(".."u8))
                {
                    continue;
                }

                entries.Add((name.ToArray(), entry->Type));
            }
        }
        finally
        {
            _ = closedir(folder);
        }
    }

    public static void Close(int descriptor) => _ = close(descriptor);

    /// <summary>This user may search the folder <paramref name="name"/> in the folder open at <paramref name="parent"/> (go through it to a name inside), not followed.</summary>
    public static bool CanSearch(int parent, byte[] name)
    {
        const int Search = 1;
        const int EffectiveIds = 0x200;
        fixed (byte* bytes = Terminated(name))
        {
            return faccessat(parent, bytes, Search, EffectiveIds | AtSymlinkNoFollow) == 0;
        }
    }

    private static byte[] Terminated(byte[] name)
    {
        byte[] terminated = new byte[name.Length + 1];
        name.CopyTo(terminated, 0);
        return terminated;
    }

    [LibraryImport(LibC, EntryPoint = "statx", StringMarshalling = StringMarshalling.Utf8, SetLastError = true)]
    private static partial int statx(int directory, string path, int flags, uint mask, Statx* buffer);

    [LibraryImport(LibC, EntryPoint = "statx", SetLastError = true)]
    private static partial int statx_bytes(int directory, byte* path, int flags, uint mask, Statx* buffer);

    [LibraryImport(LibC, EntryPoint = "socket", SetLastError = true)]
    private static partial int socket_netlink(int domain, int type, int protocol);

    [LibraryImport(LibC, EntryPoint = "send", SetLastError = true)]
    private static partial nint send(int socket, byte* buffer, nuint length, int flags);

    [LibraryImport(LibC, EntryPoint = "recv", SetLastError = true)]
    private static partial nint recv(int socket, byte* buffer, nuint length, int flags);

    [LibraryImport(LibC, EntryPoint = "openat", SetLastError = true)]
    private static partial int openat(int directory, byte* path, int flags, uint mode);

    [LibraryImport(LibC, EntryPoint = "faccessat", SetLastError = true)]
    private static partial int faccessat(int directory, byte* path, int mode, int flags);

    [LibraryImport(LibC, EntryPoint = "faccessat", StringMarshalling = StringMarshalling.Utf8, SetLastError = true)]
    private static partial int faccessat_text(int directory, string path, int mode, int flags);

    [LibraryImport(LibC, EntryPoint = "geteuid")]
    private static partial uint geteuid();

    [LibraryImport(LibC, EntryPoint = "dup", SetLastError = true)]
    private static partial int dup(int descriptor);

    [LibraryImport(LibC, EntryPoint = "fdopendir", SetLastError = true)]
    private static partial nint fdopendir(int descriptor);

    [LibraryImport(LibC, EntryPoint = "readdir", SetLastError = true)]
    private static partial Dirent* readdir(nint folder);

    [LibraryImport(LibC, EntryPoint = "closedir")]
    private static partial int closedir(nint folder);

    [LibraryImport(LibC, EntryPoint = "close")]
    private static partial int close(int descriptor);

    [LibraryImport(LibC, EntryPoint = "read", SetLastError = true)]
    private static partial nint read(int descriptor, byte* buffer, nuint length);

    /// <summary><c>struct statx</c> from <c>linux/stat.h</c>: 256 bytes, the same on every architecture.</summary>
    [StructLayout(LayoutKind.Explicit, Size = 256)]
    private struct Statx
    {
        [FieldOffset(0)] public uint Mask;
        [FieldOffset(16)] public uint Links;
        [FieldOffset(20)] public uint Uid;
        [FieldOffset(28)] public ushort ModeAndType;
        [FieldOffset(32)] public ulong Inode;
        [FieldOffset(40)] public ulong Size;
        [FieldOffset(48)] public ulong Blocks;
        [FieldOffset(80)] public StatxTime Born;
        [FieldOffset(96)] public StatxTime Changed;
        [FieldOffset(112)] public StatxTime Modified;
        [FieldOffset(136)] public uint DeviceMajor;
        [FieldOffset(140)] public uint DeviceMinor;
        [FieldOffset(144)] public ulong MountId;
    }

    /// <summary><c>struct statx_timestamp</c>: 16 bytes.</summary>
    [StructLayout(LayoutKind.Explicit, Size = 16)]
    private struct StatxTime
    {
        [FieldOffset(0)] public long Seconds;
        [FieldOffset(8)] public uint Fraction;

        public readonly long Nanoseconds => (Seconds * 1_000_000_000) + Fraction;
    }

    /// <summary><c>struct dirent</c> as glibc returns it on 64-bit Linux (<c>dirent64</c>): the name starts at byte 19.</summary>
    [StructLayout(LayoutKind.Explicit)]
    private struct Dirent
    {
        [FieldOffset(18)] public byte Type;
        [FieldOffset(19)] public byte Name;
    }
}
