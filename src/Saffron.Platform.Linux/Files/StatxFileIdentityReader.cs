using System.Runtime.InteropServices;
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

    // What the reader needs back: type, mode, owner, group, inode, size, and the modification and status-change times.
    private const uint Needed = 0x1 | 0x2 | 0x8 | 0x10 | 0x40 | 0x80 | 0x100 | 0x200;
    private const uint TypeMask = 0xF000;
    private const uint LinkType = 0xA000;
    private const uint RegularType = 0x8000;
    private const uint DirectoryType = 0x4000;
    private const uint PermissionMask = 0xFFF;
    private const int OutOfRange = 34;
    private const int NoSuchFile = 2;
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
    private static ulong Device(uint major, uint minor) =>
        ((ulong)(major & 0xFFFFF000) << 32) | ((ulong)(major & 0xFFF) << 8) | ((ulong)(minor & 0xFFFFFF00) << 12) | (minor & 0xFF);

    [LibraryImport(LibC, EntryPoint = "statx", StringMarshalling = StringMarshalling.Utf8, SetLastError = true)]
    private static partial int statx(int directory, string path, int flags, uint mask, Statx* buffer);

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
