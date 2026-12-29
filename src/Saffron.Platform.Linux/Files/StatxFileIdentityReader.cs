using System.Runtime.InteropServices;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Win32.SafeHandles;
using Saffron.Core.Diagnostics;

namespace Saffron.Platform.Linux.Files;

/// <summary>
/// File identities on Linux through <c>statx(2)</c> with <c>AT_SYMLINK_NOFOLLOW</c> (feature 0002, section 2.4):
/// source-generated P/Invoke into libc, no package, no child process. <c>struct statx</c> has one layout on
/// every architecture, unlike <c>struct stat</c>, so it is declared here field by field. The private-group test
/// of departure X-4 reads the passwd and group entries with the reentrant <c>getpwuid_r</c> and <c>getgrgid_r</c>.
/// </summary>
public sealed unsafe partial class StatxFileIdentityReader : IFileIdentityReader
{
    private const string LibC = "libc";
    private const int AtCurrentDirectory = -100;
    private const int AtSymlinkNoFollow = 0x100;
    private const uint StatxBasicStats = 0x7ff;
    private const int AtEmptyPath = 0x1000;

    // open(2) flags from asm-generic/fcntl.h. O_NOFOLLOW is the one whose value differs by architecture.
    private const int ReadOnly = 0;
    private const int NoControllingTerminal = 0x100;
    private const int NonBlocking = 0x800;
    private const int CloseOnExec = 0x80000;

    private static readonly int NoFollow = RuntimeInformation.ProcessArchitecture is Architecture.Arm64 or Architecture.Arm ? 0x8000 : 0x20000;

    // O_DIRECTORY differs by architecture too (asm-generic 0200000; arm and arm64 040000).
    private static readonly int DirectoryOnly = RuntimeInformation.ProcessArchitecture is Architecture.Arm64 or Architecture.Arm ? 0x4000 : 0x10000;

    // openat2(2) (Linux 5.6). glibc before 2.42 has no wrapper (Ubuntu 24.04 has 2.39), so it is called through syscall(2);
    // its number is 437 on every architecture (the unified table from 5.1 on).
    private const long OpenAt2SystemCall = 437;
    private const ulong ResolveNoMagicLinks = 0x02;
    private const ulong ResolveNoSymlinks = 0x04;
    private const int NoSuchSystemCall = 38;
    private const int CrossesDevice = 18;
    private const int TooManyLinks = 40;

    private readonly Func<string, int, int> _open;
    private readonly OpenBeneath _openBeneath;
    private readonly ILogger _logger;

    // 1 once openat2 has been refused for a root (ENOSYS or EPERM): from then on every file opens through open(2).
    private int _beneathUnavailable;

    public StatxFileIdentityReader()
        : this(null, null, null)
    {
    }

    public StatxFileIdentityReader(ILogger<StatxFileIdentityReader> logger)
        : this(null, null, logger)
    {
    }

    /// <summary>
    /// For tests: <paramref name="openFile"/> stands in for open(2) and <paramref name="openBeneath"/> for openat2(2), so a
    /// test sees the flags a call asks for, what it opened, and can make openat2 fail as an old kernel or a seccomp filter does.
    /// </summary>
    internal StatxFileIdentityReader(Func<string, int, int>? openFile, OpenBeneath? openBeneath = null, ILogger? logger = null)
    {
        _open = openFile ?? open;
        _openBeneath = openBeneath ?? SystemOpenBeneath;
        _logger = logger ?? NullLogger.Instance;
    }

    /// <summary>O_PATH: the flag of the root's own open, which names a folder and reads nothing.</summary>
    internal const int PathOnly = 0x200000;

    /// <summary>RESOLVE_BENEATH: openat2 refuses (EXDEV) a path that leads out of the folder it starts from.</summary>
    internal const ulong ResolveBeneath = 0x08;

    /// <summary>openat2(2) with a zero mode: <paramref name="resolve"/> is <c>open_how.resolve</c>.</summary>
    internal delegate int OpenBeneath(int directory, string path, int flags, ulong resolve);

    /// <summary>openat2(2) itself, for a test's stand-in to call once it has checked the flags.</summary>
    internal static int SystemOpenBeneath(int directory, string path, int flags, ulong resolve)
    {
        OpenHow how = new() { Flags = (ulong)(uint)flags, Mode = 0, Resolve = resolve };
        return (int)syscall((nint)OpenAt2SystemCall, directory, path, &how, (nuint)sizeof(OpenHow));
    }

    /// <summary>open(2)'s flags for <see cref="OpenRegularFile"/>: read-only, no link followed, never waiting.</summary>
    internal static int OpenRegularFlags => ReadOnly | NonBlocking | NoControllingTerminal | CloseOnExec | NoFollow;

    /// <summary>open(2) itself, for a test's stand-in to call once it has checked the flags.</summary>
    internal static int SystemOpen(string path, int flags) => open(path, flags);

    /// <summary>The flags a test requires before letting an open through: no link followed, never waiting.</summary>
    internal static int NeverWaitsOrFollows => NonBlocking | NoFollow;

    // What the reader needs back: type, mode, owner, group, inode, size, and the modification and status-change times.
    private const uint Needed = 0x1 | 0x2 | 0x8 | 0x10 | 0x40 | 0x80 | 0x100 | 0x200;
    private const uint LinksKnown = 0x4;
    private const uint TypeMask = 0xF000;
    private const uint LinkType = 0xA000;
    private const uint RegularType = 0x8000;
    private const uint DirectoryType = 0x4000;
    private const uint PermissionMask = 0xFFF;
    private const int OutOfRange = 34;
    private const int NoSuchFile = 2;
    private const int NotPermitted = 1;
    private const int PermissionDenied = 13;
    private const int NotAFolderError = 20;
    private const int IsAFolderError = 21;
    private const int FirstBufferSize = 1024;
    private const int LargestBufferSize = 1 << 20;

    private readonly uint _userId = geteuid();

    public bool IsSupported => true;

    public uint CurrentUserId => _userId;

    public FileIdentity? Read(string path) => Lookup(path).Identity;

    public FileLookup Lookup(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        Statx buffer;
        if (statx(AtCurrentDirectory, path, AtSymlinkNoFollow, StatxBasicStats, &buffer) != 0)
        {
            // Infosec N4 of the second round: only ENOENT is "not there". Not reachable or not readable is no
            // identity and not absent, and every check that needed either refuses.
            return new FileLookup(null, IsAbsent: Marshal.GetLastPInvokeError() == NoSuchFile);
        }

        if ((buffer.Mask & Needed) != Needed)
        {
            return new FileLookup(null, IsAbsent: false);
        }

        uint type = buffer.Mode & TypeMask;
        long modified = (buffer.ModifiedSeconds * 1000) + (buffer.ModifiedNanoseconds / 1_000_000);
        long changed = (buffer.ChangedSeconds * 1000) + (buffer.ChangedNanoseconds / 1_000_000);
        return new FileLookup(
            new FileIdentity(
                IsLink: type == LinkType, IsRegularFile: type == RegularType, IsDirectory: type == DirectoryType,
                buffer.OwnerId, buffer.GroupId, buffer.Mode & PermissionMask,
                Device(buffer.DeviceMajor, buffer.DeviceMinor), buffer.Inode, (long)buffer.Size, modified, changed),
            IsAbsent: false);
    }

    /// <summary>
    /// Infosec over 4c streams A and D, M-2: opened without following a link or waiting, then the open file checked; DQ-199:
    /// a refusal says why, from the open's error or the open file's type. R-070: the root is opened first (<c>O_PATH</c>, no
    /// link anywhere on its path, since it is a real path already), then the file beneath it with openat2 and
    /// <c>RESOLVE_BENEATH</c>, so a folder on the way swapped for a link out of the root opens nothing (EXDEV). A link inside
    /// the root is still followed, as the view has always followed one and confined where it leads; the file view's re-check
    /// of the open file's real place keeps <c>.git</c> out. Only where the root's openat2 is missing (ENOSYS) or refused by a
    /// seccomp filter (EPERM) is the whole path opened with open(2), from then on, with one warning; once a root has opened,
    /// the file's error is the answer and open(2) is never asked (review of R-070's fix).
    /// </summary>
    public FileOpening OpenRegularFile(string root, string relative) => Open(root, relative, ResolveBeneath | ResolveNoMagicLinks);

    /// <summary>Feature 0051, infosec L-6: as above with <c>RESOLVE_NO_SYMLINKS</c>. Without openat2 each step is looked at before open(2), which is the most that can be done there.</summary>
    public FileOpening OpenWithoutLinks(string root, string relative) => Open(root, relative, ResolveBeneath | ResolveNoMagicLinks | ResolveNoSymlinks);

    private FileOpening Open(string root, string relative, ulong resolve)
    {
        ArgumentNullException.ThrowIfNull(root);
        ArgumentNullException.ThrowIfNull(relative);
        if (Volatile.Read(ref _beneathUnavailable) == 0)
        {
            int rootDescriptor = _openBeneath(AtCurrentDirectory, root, PathOnly | DirectoryOnly | CloseOnExec, ResolveNoSymlinks | ResolveNoMagicLinks);
            if (rootDescriptor >= 0)
            {
                return OpenBeneathRoot(rootDescriptor, relative, resolve);
            }

            int error = Marshal.GetLastPInvokeError();
            if (error is not (NoSuchSystemCall or NotPermitted))
            {
                // The root is a real path: a link on it now was swapped in, and leads out of it.
                return FileOpening.Refused(error == TooManyLinks ? FileOpenRefusal.Outside : RefusalFor(error));
            }

            if (Interlocked.Exchange(ref _beneathUnavailable, 1) == 0)
            {
                OpeningWithoutBeneath(_logger, error);
            }
        }

        if ((resolve & ResolveNoSymlinks) != 0 && !IsWithoutLinks(root, relative))
        {
            return FileOpening.Refused(FileOpenRefusal.NotRegular);
        }

        int descriptor = _open(Path.Combine(root, relative), OpenRegularFlags);
        return descriptor < 0 ? FileOpening.Refused(RefusalFor(Marshal.GetLastPInvokeError())) : CheckedRegular(descriptor);
    }

    private bool IsWithoutLinks(string root, string relative)
    {
        string at = root;
        foreach (string name in relative.Split('/'))
        {
            at = Path.Combine(at, name);
            if (name is ".." || Read(at) is not { IsLink: false })
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>The file beneath the open root through openat2; the root's descriptor is closed either way.</summary>
    private FileOpening OpenBeneathRoot(int rootDescriptor, string relative, ulong resolve)
    {
        using SafeFileHandle rootHandle = new(rootDescriptor, ownsHandle: true);
        int descriptor = _openBeneath(rootDescriptor, relative, OpenRegularFlags, resolve);
        return descriptor < 0 ? FileOpening.Refused(RefusalFor(Marshal.GetLastPInvokeError())) : CheckedRegular(descriptor);
    }

    [LoggerMessage(EventId = 2304, Level = LogLevel.Warning, Message = "openat2 is unavailable (error {Error}): the file view opens files without staying beneath their folder, as before R-070's fix")]
    private static partial void OpeningWithoutBeneath(ILogger logger, int error);

    /// <summary>The open file kept only when it is a regular file; otherwise closed, and why.</summary>
    private static FileOpening CheckedRegular(int descriptor)
    {
        SafeFileHandle handle = new(descriptor, ownsHandle: true);
        Statx buffer;
        if (statx(descriptor, string.Empty, AtEmptyPath, StatxBasicStats, &buffer) != 0 || (buffer.Mask & Needed) != Needed)
        {
            handle.Dispose();
            return FileOpening.Refused(FileOpenRefusal.NotRegular);
        }

        uint type = buffer.Mode & TypeMask;
        if (type != RegularType)
        {
            handle.Dispose();
            return FileOpening.Refused(type == DirectoryType ? FileOpenRefusal.Folder : FileOpenRefusal.NotRegular);
        }

        return new FileOpening(handle) { Links = (buffer.Mask & LinksKnown) != 0 ? buffer.Links : 0 };
    }

    /// <summary>
    /// The open's error as a refusal: ENOENT and ENOTDIR nothing there, EACCES and EPERM not allowed, EISDIR a folder, EXDEV
    /// out of the root (RESOLVE_BENEATH); ELOOP (the path is a link, refused by O_NOFOLLOW), ENXIO (a socket or a pipe with no
    /// writer) and anything else not regular.
    /// </summary>
    internal static FileOpenRefusal RefusalFor(int error) => error switch
    {
        NoSuchFile or NotAFolderError => FileOpenRefusal.Missing,
        PermissionDenied or NotPermitted => FileOpenRefusal.NotAllowed,
        IsAFolderError => FileOpenRefusal.Folder,
        CrossesDevice => FileOpenRefusal.Outside,
        _ => FileOpenRefusal.NotRegular,
    };

    /// <summary>
    /// Feature 0005, infosec F-2. The open follows no link (<c>O_NOFOLLOW</c>) and waits on nothing
    /// (<c>O_NONBLOCK</c>: a FIFO with no writer opens at once instead of blocking for ever); then the open file itself
    /// is looked at, so what is read is the regular file that was opened, whatever the path names a moment later.
    /// </summary>
    public byte[]? ReadSmallRegularFile(string path, long most)
    {
        ArgumentNullException.ThrowIfNull(path);
        if (most is < 0 or >= int.MaxValue)
        {
            return null;
        }

        int descriptor = open(path, ReadOnly | NonBlocking | NoControllingTerminal | CloseOnExec | NoFollow);
        if (descriptor < 0)
        {
            return null;
        }

        using SafeFileHandle handle = new(descriptor, ownsHandle: true);
        Statx buffer;
        if (statx(descriptor, string.Empty, AtEmptyPath, StatxBasicStats, &buffer) != 0 || (buffer.Mask & Needed) != Needed
            || (buffer.Mode & TypeMask) != RegularType || buffer.Size > (ulong)most)
        {
            return null;
        }

        try
        {
            // One byte more than the bound: a file that grew past it after the look is not returned cut short.
            byte[] content = new byte[(int)most + 1];
            int total = 0;
            int read;
            while (total < content.Length && (read = RandomAccess.Read(handle, content.AsSpan(total), total)) > 0)
            {
                total += read;
            }

            return total <= most ? content[..total] : null;
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>
    /// Departure X-4: the group is the user's primary group (from the passwd entry of the effective user), its
    /// name is the user's name, and its entry lists no members. Anything that cannot be read is not private.
    /// </summary>
    public bool IsPrivateGroup(uint groupId)
    {
        return WithBuffer(buffer =>
        {
            Passwd entry;
            Passwd* found = null;
            fixed (byte* bytes = buffer)
            {
                int error = getpwuid_r(_userId, &entry, bytes, (nuint)buffer.Length, &found);
                if (error != 0 || found == null)
                {
                    return error == OutOfRange ? null : false;
                }

                if (entry.GroupId != groupId)
                {
                    return false;
                }

                string? user = Marshal.PtrToStringUTF8(entry.Name);
                return user is null ? false : GroupIsOnly(groupId, user);
            }
        }) ?? false;
    }

    /// <summary>The group's name is <paramref name="user"/> and it lists no members.</summary>
    private static bool GroupIsOnly(uint groupId, string user)
    {
        return WithBuffer(buffer =>
        {
            Group entry;
            Group* found = null;
            fixed (byte* bytes = buffer)
            {
                int error = getgrgid_r(groupId, &entry, bytes, (nuint)buffer.Length, &found);
                if (error != 0 || found == null)
                {
                    return error == OutOfRange ? null : false;
                }

                bool noMembers = entry.Members == 0 || *(nint*)entry.Members == 0;
                return string.Equals(Marshal.PtrToStringUTF8(entry.Name), user, StringComparison.Ordinal) && noMembers;
            }
        }) ?? false;
    }

    /// <summary>Calls <paramref name="read"/> with a growing buffer while it answers null (the buffer was too small).</summary>
    private static bool? WithBuffer(Func<byte[], bool?> read)
    {
        for (int size = FirstBufferSize; size <= LargestBufferSize; size *= 2)
        {
            if (read(new byte[size]) is bool answer)
            {
                return answer;
            }
        }

        return null;
    }

    /// <summary>The device number as <c>st_dev</c> holds it (glibc's <c>makedev</c>), so it matches what <c>stat</c> prints.</summary>
    internal static ulong Device(uint major, uint minor) =>
        ((ulong)(major & 0xFFFFF000) << 32) | ((ulong)(major & 0xFFF) << 8) | ((ulong)(minor & 0xFFFFFF00) << 12) | (minor & 0xFF);

    [LibraryImport(LibC, EntryPoint = "statx", StringMarshalling = StringMarshalling.Utf8, SetLastError = true)]
    private static partial int statx(int directory, string path, int flags, uint mask, Statx* buffer);

    [LibraryImport(LibC, EntryPoint = "open", StringMarshalling = StringMarshalling.Utf8, SetLastError = true)]
    private static partial int open(string path, int flags);

    // syscall(2) is variadic; every argument here is an integer or a pointer, which the x86-64 and AArch64 Linux calling
    // conventions pass in the same registers either way, and glibc's syscall reads them straight from those registers. Its
    // number and result are C longs: nint, the pointer's width, on every Linux target.
    [LibraryImport(LibC, EntryPoint = "syscall", StringMarshalling = StringMarshalling.Utf8, SetLastError = true)]
    private static partial nint syscall(nint number, int directory, string path, OpenHow* how, nuint size);

    [LibraryImport(LibC, EntryPoint = "geteuid")]
    private static partial uint geteuid();

    [LibraryImport(LibC, EntryPoint = "getpwuid_r")]
    private static partial int getpwuid_r(uint userId, Passwd* entry, byte* buffer, nuint length, Passwd** result);

    [LibraryImport(LibC, EntryPoint = "getgrgid_r")]
    private static partial int getgrgid_r(uint groupId, Group* entry, byte* buffer, nuint length, Group** result);

    /// <summary><c>struct statx</c> from <c>linux/stat.h</c>: 256 bytes, the same on every architecture.</summary>
    [StructLayout(LayoutKind.Explicit, Size = 256)]
    private struct Statx
    {
        [FieldOffset(0)] public uint Mask;
        [FieldOffset(16)] public uint Links;
        [FieldOffset(20)] public uint OwnerId;
        [FieldOffset(24)] public uint GroupId;
        [FieldOffset(28)] public ushort ModeAndType;
        [FieldOffset(32)] public ulong Inode;
        [FieldOffset(40)] public ulong Size;
        [FieldOffset(96)] public long ChangedSeconds;
        [FieldOffset(104)] public uint ChangedNanoseconds;
        [FieldOffset(112)] public long ModifiedSeconds;
        [FieldOffset(120)] public uint ModifiedNanoseconds;
        [FieldOffset(136)] public uint DeviceMajor;
        [FieldOffset(140)] public uint DeviceMinor;

        public readonly uint Mode => ModeAndType;
    }

    /// <summary><c>struct open_how</c> from <c>linux/openat2.h</c>: three u64 fields, 24 bytes, the same on every architecture.</summary>
    [StructLayout(LayoutKind.Sequential, Size = 24)]
    private struct OpenHow
    {
        public ulong Flags;
        public ulong Mode;
        public ulong Resolve;
    }

    /// <summary><c>struct passwd</c>: pointers and two ids, laid out by the platform's own alignment.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct Passwd
    {
        public nint Name;
        public nint Password;
        public uint UserId;
        public uint GroupId;
        public nint Gecos;
        public nint Directory;
        public nint Shell;
    }

    /// <summary><c>struct group</c>: <c>Members</c> is a null-terminated array of names.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct Group
    {
        public nint Name;
        public nint Password;
        public uint GroupId;
        public nint Members;
    }
}
