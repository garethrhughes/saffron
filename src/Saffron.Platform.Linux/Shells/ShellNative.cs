using System.Runtime.InteropServices;
using Saffron.Core.Shells;
using Saffron.Platform.Linux.Files;

namespace Saffron.Platform.Linux.Shells;

/// <summary>The system calls behind the user's shells (feature 0045), as spike S7 tried them. Each failure is an errno and never a path.</summary>
internal static unsafe partial class ShellNative
{
    private const int Interrupted = 4;
    private const int TryAgain = 11;
    public const int NoSuchFile = 2;
    public const int AccessDenied = 13;
    public const int NotADirectory = 20;
    public const int TooManyLinks = 40;

    public const int Hangup = 1;
    public const int Kill = 9;
    public const int Continue = 18;

    public const short PollIn = 1;
    public const short PollOut = 4;
    public const short PollError = 8;
    public const short PollHangup = 16;

    private const string LibC = "libc";

    private const int ReadWrite = 2;
    private const int NoControllingTerminal = 0x100;
    private const int NonBlocking = 0x800;
    private const int CloseOnExec = 0x80000;
    private const int PathOnly = 0x200000;

    private const int GetStatusFlags = 3;
    private const int SetStatusFlags = 4;

    private const nuint GetAttributes = 0x5401;
    private const nuint SetAttributes = 0x5402;
    private const nuint GetForegroundGroup = 0x540F;
    private const nuint SetWindowSize = 0x5414;
    private const nuint WaitingInput = 0x541B;
    private const nuint OpenPeer = 0x5441;

    /// <summary>In the input flags: the terminal's own line editing takes a character of several bytes as one.</summary>
    private const uint InputIsUtf8 = 0x4000;

    /// <summary>In the local flags: the terminal gives whole lines, and it draws what is typed. A line editor turns both off.</summary>
    private const uint LineBuffered = 0x2;
    private const uint Echoes = 0x8;

    private const short SetSignalDefaults = 0x04;
    private const short SetSignalMask = 0x08;
    private const short SetSession = 0x80;

    private const int ByProcessId = 1;
    private const int WaitExited = 4;
    private const int WaitNoHang = 1;
    private const int WaitNoReap = 0x01000000;

    private const int AtCurrentDirectory = -100;
    private const uint BasicStats = 0x7ff;
    private const int AtEmptyPath = 0x1000;
    private const int MayExecute = 1;
    private const uint TypeMask = 0xF000;
    private const uint DirectoryType = 0x4000;
    private const uint RegularType = 0x8000;

    // Both differ by architecture.
    private static readonly bool IsArm = RuntimeInformation.ProcessArchitecture is Architecture.Arm64 or Architecture.Arm;
    private static readonly int NoFollow = IsArm ? 0x8000 : 0x20000;
    private static readonly int DirectoryOnly = IsArm ? 0x4000 : 0x10000;

    /// <summary>A terminal's master side: no process Saffron starts gets it, and it never waits. -1 when there is none.</summary>
    public static int OpenTerminal()
    {
        int master = posix_openpt(ReadWrite | NoControllingTerminal | CloseOnExec);
        if (master < 0)
        {
            return -1;
        }

        byte* attributes = stackalloc byte[128];
        if (grantpt(master) == 0 && unlockpt(master) == 0
            && fcntl(master, SetStatusFlags, fcntl(master, GetStatusFlags, 0) | NonBlocking) == 0
            && ioctl(master, GetAttributes, attributes) == 0)
        {
            *(uint*)attributes |= InputIsUtf8;
            _ = ioctl(master, SetAttributes, attributes);
            return master;
        }

        _ = close(master);
        return -1;
    }

    public static void Resize(int master, int columns, int rows)
    {
        ushort* size = stackalloc ushort[4] { (ushort)rows, (ushort)columns, 0, 0 };
        _ = ioctl(master, SetWindowSize, size);
    }

    /// <summary>0 when it can't be read.</summary>
    public static int ForegroundGroup(int master)
    {
        int group = 0;
        return ioctl(master, GetForegroundGroup, &group) == 0 && group > 0 ? group : 0;
    }

    /// <summary>No line buffering and no echo. Asked of the master, which answers for the shell's side.</summary>
    public static bool IsLineEditor(int master)
    {
        uint* attributes = stackalloc uint[32];
        return ioctl(master, GetAttributes, attributes) == 0 && (attributes[3] & (LineBuffered | Echoes)) == 0;
    }

    /// <summary>Whether what was written to the terminal waits to be read. True when it can't be told.</summary>
    public static bool HasUnreadInput(int master)
    {
        int peer = ioctl(master, OpenPeer, (void*)(nint)(ReadWrite | NoControllingTerminal | NonBlocking | CloseOnExec));
        if (peer < 0)
        {
            return true;
        }

        // The look itself makes the system hand over what is still on its way, so that the count has it.
        PollEntry entry = new() { Descriptor = peer, Events = PollIn };
        bool isReadable = poll(&entry, 1, 0) != 0;
        int waiting = 0;
        bool isUnread = isReadable || ioctl(peer, WaitingInput, &waiting) != 0 || waiting != 0;
        _ = close(peer);
        return isUnread;
    }

    /// <summary>Opens a folder to start in, and reads nothing of it; -1 with the errno. A link in its last place isn't followed.</summary>
    public static int OpenFolder(string path) => open(path, PathOnly | DirectoryOnly | NoFollow | CloseOnExec, 0);

    /// <summary>Whether the user may go into the open folder.</summary>
    public static bool MayEnter(int folder) => faccessat(folder, ".", MayExecute, 0) == 0;

    public static FolderId? Identity(int descriptor) => Stat(descriptor, string.Empty, AtEmptyPath)?.Id;

    /// <summary>The folder <paramref name="path"/> leads to, links followed; null when it isn't one or can't be read.</summary>
    public static FolderId? FolderAt(string path) => Stat(AtCurrentDirectory, path, 0) is { Type: DirectoryType } found ? found.Id : null;

    /// <summary>The file <paramref name="path"/> leads to, links followed; null when it isn't one or can't be read.</summary>
    public static FolderId? FileAt(string path) => Stat(AtCurrentDirectory, path, 0) is { Type: RegularType } found ? found.Id : null;

    public static bool MayRun(string path) => faccessat(AtCurrentDirectory, path, MayExecute, 0) == 0;

    /// <summary>
    /// Starts <paramref name="file"/> with the terminal as its descriptors 0 to 2 and no other, in a session of its own, in the open folder, and with the ordinary handling of every signal. No code of
    /// Saffron's runs between the fork and the start: glibc does it all. The session is made first, so opening the terminal makes it the session's own.
    /// </summary>
    /// <returns>0, or the errno of what failed.</returns>
    public static int Spawn(string file, IReadOnlyList<byte[]> arguments, IReadOnlyList<byte[]> environment, int folder, int master, out int pid)
    {
        pid = 0;
        byte* terminal = stackalloc byte[128];
        int error = ptsname_r(master, terminal, 128);
        if (error != 0)
        {
            return error;
        }

        // Structures of glibc's own, 80 and 336 bytes on x86-64; and two sets of signals of 128.
        byte* actions = stackalloc byte[1024];
        byte* attributes = stackalloc byte[1024];
        byte* every = stackalloc byte[128];
        byte* none = stackalloc byte[128];
        _ = sigfillset(every);
        _ = sigemptyset(none);
        if ((error = posix_spawn_file_actions_init(actions)) != 0)
        {
            return error;
        }

        if ((error = posix_spawnattr_init(attributes)) != 0)
        {
            _ = posix_spawn_file_actions_destroy(actions);
            return error;
        }

        using CStrings givenArguments = new(arguments);
        using CStrings givenEnvironment = new(environment);
        try
        {
            int started = 0;
            _ = (error = posix_spawn_file_actions_addopen(actions, 0, terminal, ReadWrite, 0)) != 0
                || (error = posix_spawn_file_actions_adddup2(actions, 0, 1)) != 0
                || (error = posix_spawn_file_actions_adddup2(actions, 0, 2)) != 0
                || (error = posix_spawn_file_actions_addfchdir_np(actions, folder)) != 0
                || (error = posix_spawn_file_actions_addclosefrom_np(actions, 3)) != 0
                || (error = posix_spawnattr_setsigdefault(attributes, every)) != 0
                || (error = posix_spawnattr_setsigmask(attributes, none)) != 0
                || (error = posix_spawnattr_setflags(attributes, SetSession | SetSignalDefaults | SetSignalMask)) != 0
                || (error = posix_spawn(&started, file, actions, attributes, givenArguments.Pointer, givenEnvironment.Pointer)) != 0;
            pid = started;
            return error;
        }
        finally
        {
            _ = posix_spawn_file_actions_destroy(actions);
            _ = posix_spawnattr_destroy(attributes);
        }
    }

    /// <summary>How a child of Saffron's ended: its code and whether that is a signal's; null while it runs. An answer without a code: the system no longer knows.</summary>
    public static (int? Code, bool IsSignal)? ReadEnd(int pid)
    {
        // siginfo_t: 128 bytes; the code at 8, the process at 16 and the status at 24 on every 64-bit Linux.
        int* information = stackalloc int[32];
        new Span<int>(information, 32).Clear();
        int result;
        while ((result = waitid(ByProcessId, (uint)pid, information, WaitExited | WaitNoHang | WaitNoReap)) != 0 && Marshal.GetLastPInvokeError() == Interrupted)
        {
        }

        return result != 0 ? (null, false) : information[4] == 0 ? null : (information[6], information[2] != 1);
    }

    /// <summary>Lets a child that ended go, and its number with it.</summary>
    public static void Reap(int pid)
    {
        int status;
        _ = waitpid(pid, &status, WaitNoHang);
    }

    /// <summary>A handle on a process that no other can take the place of; -1 with the errno.</summary>
    public static int OpenProcess(int pid) => (int)syscall(PidFdOpen, pid, 0, 0, 0);

    /// <summary>0, or the errno.</summary>
    public static int Signal(int process, int signal) => syscall(PidFdSendSignal, process, signal, 0, 0) == 0 ? 0 : Marshal.GetLastPInvokeError();

    /// <summary>What <see cref="poll"/> says, a signal in between being nothing.</summary>
    public static int Poll(Span<PollEntry> entries, int milliseconds)
    {
        fixed (PollEntry* first = entries)
        {
            return poll(first, (nuint)entries.Length, milliseconds);
        }
    }

    public static int NewWaker() => eventfd(0, CloseOnExec | NonBlocking);

    public static void Wake(int waker)
    {
        ulong one = 1;
        _ = write(waker, &one, sizeof(ulong));
    }

    public static void ClearWaker(int waker)
    {
        ulong count;
        _ = read(waker, &count, sizeof(ulong));
    }

    public static int Read(int descriptor, Span<byte> into)
    {
        fixed (byte* bytes = into)
        {
            nint read;
            while ((read = ShellNative.read(descriptor, bytes, (nuint)into.Length)) < 0 && Marshal.GetLastPInvokeError() == Interrupted)
            {
            }

            return Result(read);
        }
    }

    public static int Write(int descriptor, ReadOnlySpan<byte> from)
    {
        fixed (byte* bytes = from)
        {
            nint written;
            while ((written = write(descriptor, bytes, (nuint)from.Length)) < 0 && Marshal.GetLastPInvokeError() == Interrupted)
            {
            }

            return Result(written);
        }
    }

    public static void Close(int descriptor) => _ = close(descriptor);

    /// <summary>The user's home and login shell from the system's record; null without one.</summary>
    public static (string Home, string Shell)? ReadAccount()
    {
        const int outOfRange = 34;
        for (int size = 1024; size <= 1 << 20; size *= 2)
        {
            byte[] buffer = new byte[size];
            Passwd entry;
            Passwd* found = null;
            fixed (byte* bytes = buffer)
            {
                int error = getpwuid_r(getuid(), &entry, bytes, (nuint)size, &found);
                if (error == outOfRange)
                {
                    continue;
                }

                return error != 0 || found == null ? null : (Marshal.PtrToStringUTF8(entry.Directory) ?? string.Empty, Marshal.PtrToStringUTF8(entry.Shell) ?? string.Empty);
            }
        }

        return null;
    }

    // Both have one number on every architecture (the unified table from 5.1 on), and glibc has names for them only from 2.36.
    private const nint PidFdSendSignal = 424;
    private const nint PidFdOpen = 434;

    /// <summary>More than none, 0 for "not now", -1 when the other side is gone.</summary>
    private static int Result(nint count) => count > 0 ? (int)count : count < 0 && Marshal.GetLastPInvokeError() == TryAgain ? 0 : -1;

    private static (FolderId Id, uint Type)? Stat(int folder, string path, int flags)
    {
        Statx found;
        return statx(folder, path, flags, BasicStats, &found) == 0
            ? (new FolderId(StatxFileIdentityReader.Device(found.DeviceMajor, found.DeviceMinor), found.Inode), found.Mode & TypeMask)
            : null;
    }

    [LibraryImport(LibC, SetLastError = true)]
    private static partial int posix_openpt(int flags);

    [LibraryImport(LibC, SetLastError = true)]
    private static partial int grantpt(int descriptor);

    [LibraryImport(LibC, SetLastError = true)]
    private static partial int unlockpt(int descriptor);

    [LibraryImport(LibC)]
    private static partial int ptsname_r(int descriptor, byte* buffer, nuint length);

    // ioctl, fcntl, open and syscall are variadic: on x86-64 and AArch64 Linux an integer or pointer argument is passed the same way.
    [LibraryImport(LibC, SetLastError = true)]
    private static partial int ioctl(int descriptor, nuint request, void* argument);

    [LibraryImport(LibC, SetLastError = true)]
    private static partial int fcntl(int descriptor, int command, int argument);

    [LibraryImport(LibC, StringMarshalling = StringMarshalling.Utf8, SetLastError = true)]
    private static partial int open(string path, int flags, uint mode);

    [LibraryImport(LibC, SetLastError = true)]
    private static partial nint syscall(nint number, nint first, nint second, nint third, nint fourth);

    [LibraryImport(LibC, StringMarshalling = StringMarshalling.Utf8, SetLastError = true)]
    private static partial int faccessat(int folder, string path, int mode, int flags);

    [LibraryImport(LibC, StringMarshalling = StringMarshalling.Utf8, SetLastError = true)]
    private static partial int statx(int folder, string path, int flags, uint mask, Statx* found);

    [LibraryImport(LibC)]
    private static partial int posix_spawn_file_actions_init(byte* actions);

    [LibraryImport(LibC)]
    private static partial int posix_spawn_file_actions_destroy(byte* actions);

    [LibraryImport(LibC)]
    private static partial int posix_spawn_file_actions_addopen(byte* actions, int descriptor, byte* path, int flags, uint mode);

    [LibraryImport(LibC)]
    private static partial int posix_spawn_file_actions_adddup2(byte* actions, int descriptor, int to);

    [LibraryImport(LibC)]
    private static partial int posix_spawn_file_actions_addfchdir_np(byte* actions, int folder);

    [LibraryImport(LibC)]
    private static partial int posix_spawn_file_actions_addclosefrom_np(byte* actions, int from);

    [LibraryImport(LibC)]
    private static partial int posix_spawnattr_init(byte* attributes);

    [LibraryImport(LibC)]
    private static partial int posix_spawnattr_destroy(byte* attributes);

    [LibraryImport(LibC)]
    private static partial int posix_spawnattr_setflags(byte* attributes, short flags);

    [LibraryImport(LibC)]
    private static partial int posix_spawnattr_setsigdefault(byte* attributes, byte* signals);

    [LibraryImport(LibC)]
    private static partial int posix_spawnattr_setsigmask(byte* attributes, byte* signals);

    [LibraryImport(LibC)]
    private static partial int sigfillset(byte* signals);

    [LibraryImport(LibC)]
    private static partial int sigemptyset(byte* signals);

    [LibraryImport(LibC, StringMarshalling = StringMarshalling.Utf8)]
    private static partial int posix_spawn(int* pid, string path, byte* actions, byte* attributes, byte** arguments, byte** environment);

    [LibraryImport(LibC, SetLastError = true)]
    private static partial int waitid(int kind, uint id, int* information, int options);

    [LibraryImport(LibC, SetLastError = true)]
    private static partial int waitpid(int pid, int* status, int options);

    [LibraryImport(LibC, SetLastError = true)]
    private static partial int poll(PollEntry* entries, nuint count, int milliseconds);

    [LibraryImport(LibC, SetLastError = true)]
    private static partial int eventfd(uint initial, int flags);

    [LibraryImport(LibC, SetLastError = true)]
    private static partial nint read(int descriptor, void* buffer, nuint length);

    [LibraryImport(LibC, SetLastError = true)]
    private static partial nint write(int descriptor, void* buffer, nuint length);

    [LibraryImport(LibC)]
    private static partial int close(int descriptor);

    [LibraryImport(LibC)]
    private static partial uint getuid();

    [LibraryImport(LibC)]
    private static partial int getpwuid_r(uint user, Passwd* entry, byte* buffer, nuint length, Passwd** result);

    [StructLayout(LayoutKind.Sequential)]
    internal struct PollEntry
    {
        public int Descriptor;
        public short Events;
        public short Returned;
    }

    /// <summary><c>struct statx</c>: 256 bytes, one layout on every architecture.</summary>
    [StructLayout(LayoutKind.Explicit, Size = 256)]
    private struct Statx
    {
        [FieldOffset(28)] public ushort Mode;
        [FieldOffset(32)] public ulong Inode;
        [FieldOffset(136)] public uint DeviceMajor;
        [FieldOffset(140)] public uint DeviceMinor;
    }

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

    /// <summary>A list of strings as C has it, each ended by a zero byte and the list by a null.</summary>
    private sealed class CStrings : IDisposable
    {
        private readonly int _count;

        public CStrings(IReadOnlyList<byte[]> values)
        {
            _count = values.Count;
            Pointer = (byte**)NativeMemory.AllocZeroed((nuint)(_count + 1), (nuint)sizeof(byte*));
            for (int index = 0; index < _count; index++)
            {
                byte[] value = values[index];
                Pointer[index] = (byte*)NativeMemory.Alloc((nuint)value.Length + 1);
                value.CopyTo(new Span<byte>(Pointer[index], value.Length));
                Pointer[index][value.Length] = 0;
            }
        }

        public byte** Pointer { get; }

        public void Dispose()
        {
            for (int index = 0; index < _count; index++)
            {
                NativeMemory.Free(Pointer[index]);
            }

            NativeMemory.Free(Pointer);
        }
    }
}
