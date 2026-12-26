using System.Runtime.InteropServices;
using System.Text;

namespace Spike.Terminal;

/// <summary>
/// A pseudo-terminal from P/Invoke alone. No managed code runs between fork and exec: glibc's posix_spawn does it all.
/// POSIX_SPAWN_SETSID makes the child a session leader before its file actions run, and the first action opens the
/// terminal without O_NOCTTY, which on Linux makes it that session's controlling terminal (tty_open_proc_set_tty).
/// So TIOCSCTTY, forkpty and a native helper are not needed. Needs glibc 2.34 (addclosefrom_np); Ubuntu 24.04 has 2.39.
/// </summary>
public sealed unsafe partial class PosixPty
{
    const int O_RDWR = 2, O_NOCTTY = 0x100, O_CLOEXEC = 0x80000;
    const short SetSigDef = 0x04, SetSigMask = 0x08, SetSid = 0x80;
    const nuint TIOCSWINSZ = 0x5414;
    public const int SIGHUP = 1, SIGKILL = 9, SIGCONT = 18;

    public int Master { get; }
    public int Pid { get; }
    public Task<int> Exit { get; }

    PosixPty(int master, int pid)
    {
        Master = master;
        Pid = pid;
        Exit = Task.Factory.StartNew(() =>
        {
            int status;
            while (waitpid(pid, &status, 0) < 0 && Marshal.GetLastPInvokeError() == 4) { }
            return (status & 127) == 0 ? (status >> 8) & 255 : 128 + (status & 127);
        }, TaskCreationOptions.LongRunning);
    }

    public static PosixPty Spawn(string file, IReadOnlyList<string> argv, IReadOnlyDictionary<string, string> env, string cwd, int cols, int rows)
    {
        int master = Check(posix_openpt(O_RDWR | O_NOCTTY | O_CLOEXEC), "posix_openpt");
        Check(grantpt(master), "grantpt");
        Check(unlockpt(master), "unlockpt");
        byte* path = stackalloc byte[128];
        Fail(ptsname_r(master, path, 128), "ptsname_r");
        SetSize(master, cols, rows);

        // Opaque glibc structs: 80 and 336 bytes on x86-64; 1 KiB each is room to spare.
        byte* actions = stackalloc byte[1024];
        byte* attr = stackalloc byte[1024];
        byte* all = stackalloc byte[128];
        byte* none = stackalloc byte[128];
        Fail(posix_spawn_file_actions_init(actions), "actions_init");
        Fail(posix_spawnattr_init(attr), "attr_init");
        using var block = new CStrings(argv);
        using var environment = new CStrings(env.Select(e => e.Key + "=" + e.Value).ToList());
        try
        {
            Fail(posix_spawn_file_actions_addopen(actions, 0, path, O_RDWR, 0), "addopen");
            Fail(posix_spawn_file_actions_adddup2(actions, 0, 1), "adddup2");
            Fail(posix_spawn_file_actions_adddup2(actions, 0, 2), "adddup2");
            Fail(posix_spawn_file_actions_addclosefrom_np(actions, 3), "addclosefrom");
            Fail(posix_spawn_file_actions_addchdir_np(actions, cwd), "addchdir");
            sigfillset(all);
            sigemptyset(none);
            Fail(posix_spawnattr_setsigdefault(attr, all), "setsigdefault");
            Fail(posix_spawnattr_setsigmask(attr, none), "setsigmask");
            Fail(posix_spawnattr_setflags(attr, (short)(SetSid | SetSigDef | SetSigMask)), "setflags");
            int pid;
            Fail(posix_spawn(&pid, file, actions, attr, block.Pointer, environment.Pointer), "posix_spawn");
            return new PosixPty(master, pid);
        }
        catch
        {
            close(master);
            throw;
        }
        finally
        {
            posix_spawn_file_actions_destroy(actions);
            posix_spawnattr_destroy(attr);
        }
    }

    public int Read(Span<byte> buffer)
    {
        fixed (byte* p = buffer)
        {
            nint n;
            while ((n = read(Master, p, (nuint)buffer.Length)) < 0 && Marshal.GetLastPInvokeError() == 4) { }
            return (int)Math.Max(n, 0); // EIO: every holder of the terminal has gone.
        }
    }

    public void Write(ReadOnlySpan<byte> data)
    {
        fixed (byte* p = data)
        {
            for (int done = 0; done < data.Length;)
            {
                nint n = write(Master, p + done, (nuint)(data.Length - done));
                if (n < 0 && Marshal.GetLastPInvokeError() != 4)
                    return;
                done += (int)Math.Max(n, 0);
            }
        }
    }

    public void Resize(int cols, int rows) => SetSize(Master, cols, rows);
    public void Close() => close(Master);

    /// <summary>Every process whose session is the shell's: the shell, its jobs (each job has a group of its own), nohup'd ones.</summary>
    public static List<int> Session(int sid)
    {
        List<int> found = [];
        foreach (string dir in Directory.EnumerateDirectories("/proc"))
        {
            if (!int.TryParse(Path.GetFileName(dir), out int pid))
                continue;
            try
            {
                string stat = File.ReadAllText(dir + "/stat");
                string[] rest = stat[(stat.LastIndexOf(')') + 2)..].Split(' ');
                if (rest[0] != "Z" && int.Parse(rest[3]) == sid)
                    found.Add(pid);
            }
            catch (IOException) { }
        }
        return found;
    }

    /// <summary>The terminal's foreground process group, asked through the master: the shell's own while it is at its prompt.</summary>
    public static int ForegroundGroup(int master)
    {
        int group;
        return ioctl(master, 0x540F /* TIOCGPGRP */, &group) == 0 ? group : -1;
    }

    public void Signal(IEnumerable<int> pids, int signal)
    {
        foreach (int pid in pids)
            kill(pid, signal);
    }

    static void SetSize(int fd, int cols, int rows)
    {
        ushort* size = stackalloc ushort[4] { (ushort)rows, (ushort)cols, 0, 0 };
        Check(ioctl(fd, TIOCSWINSZ, size), "TIOCSWINSZ");
    }

    static int Check(int result, string what) => result >= 0 ? result : throw new InvalidOperationException($"{what}: errno {Marshal.GetLastPInvokeError()}");
    static void Fail(int error, string what) { if (error != 0) throw new InvalidOperationException($"{what}: errno {error}"); }

    sealed class CStrings : IDisposable
    {
        public byte** Pointer { get; }
        readonly int _count;
        public CStrings(IReadOnlyList<string> values)
        {
            _count = values.Count;
            Pointer = (byte**)NativeMemory.AllocZeroed((nuint)(_count + 1), (nuint)sizeof(byte*));
            for (int i = 0; i < _count; i++)
                Pointer[i] = (byte*)Marshal.StringToCoTaskMemUTF8(values[i]);
        }
        public void Dispose()
        {
            for (int i = 0; i < _count; i++)
                Marshal.FreeCoTaskMem((nint)Pointer[i]);
            NativeMemory.Free(Pointer);
        }
    }

    const string C = "libc";
    [LibraryImport(C, SetLastError = true)] private static partial int posix_openpt(int flags);
    [LibraryImport(C, SetLastError = true)] private static partial int grantpt(int fd);
    [LibraryImport(C, SetLastError = true)] private static partial int unlockpt(int fd);
    [LibraryImport(C)] private static partial int ptsname_r(int fd, byte* buffer, nuint length);
    // ioctl is variadic; on x86-64 and Linux arm64 a pointer argument is passed the same way (not on Apple arm64).
    [LibraryImport(C, SetLastError = true)] private static partial int ioctl(int fd, nuint request, void* argument);
    [LibraryImport(C)] private static partial int posix_spawn_file_actions_init(byte* a);
    [LibraryImport(C)] private static partial int posix_spawn_file_actions_destroy(byte* a);
    [LibraryImport(C)] private static partial int posix_spawn_file_actions_addopen(byte* a, int fd, byte* path, int flags, uint mode);
    [LibraryImport(C)] private static partial int posix_spawn_file_actions_adddup2(byte* a, int fd, int to);
    [LibraryImport(C)] private static partial int posix_spawn_file_actions_addclosefrom_np(byte* a, int from);
    [LibraryImport(C, StringMarshalling = StringMarshalling.Utf8)] private static partial int posix_spawn_file_actions_addchdir_np(byte* a, string path);
    [LibraryImport(C)] private static partial int posix_spawnattr_init(byte* a);
    [LibraryImport(C)] private static partial int posix_spawnattr_destroy(byte* a);
    [LibraryImport(C)] private static partial int posix_spawnattr_setflags(byte* a, short flags);
    [LibraryImport(C)] private static partial int posix_spawnattr_setsigdefault(byte* a, byte* set);
    [LibraryImport(C)] private static partial int posix_spawnattr_setsigmask(byte* a, byte* set);
    [LibraryImport(C)] private static partial int sigfillset(byte* set);
    [LibraryImport(C)] private static partial int sigemptyset(byte* set);
    [LibraryImport(C, StringMarshalling = StringMarshalling.Utf8)] private static partial int posix_spawn(int* pid, string path, byte* actions, byte* attr, byte** argv, byte** envp);
    [LibraryImport(C, SetLastError = true)] private static partial int waitpid(int pid, int* status, int options);
    [LibraryImport(C, SetLastError = true)] private static partial nint read(int fd, byte* buffer, nuint length);
    [LibraryImport(C, SetLastError = true)] private static partial nint write(int fd, byte* buffer, nuint length);
    [LibraryImport(C)] private static partial int close(int fd);
    [LibraryImport(C)] private static partial int kill(int pid, int signal);

    // For the leak test only: what a library in Saffron's process might leave behind.
    [LibraryImport(C, StringMarshalling = StringMarshalling.Utf8)] internal static partial int open(string path, int flags);
    [LibraryImport(C, StringMarshalling = StringMarshalling.Utf8)] internal static partial int setenv(string name, string value, int overwrite);
}
