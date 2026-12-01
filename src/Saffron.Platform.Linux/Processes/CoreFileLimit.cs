using System.Runtime.InteropServices;

namespace Saffron.Platform.Linux.Processes;

/// <summary>
/// No core file of Saffron or of any program it starts (feature 0005, Z2d-2): <c>setrlimit(RLIMIT_CORE, 0)</c>, soft
/// and hard, once when the head starts. Every child inherits it and none can raise it again. Git dies with SIGBUS when
/// a file is truncated while it reads it (V2d-12), and the system's crash handler would otherwise keep git's memory,
/// which holds file paths and may hold file content, outside the data folder. It also keeps Saffron's own memory,
/// which can hold a token, out of a dump. The crash itself is still listed by the system (program, time, signal).
/// </summary>
public static unsafe partial class CoreFileLimit
{
    private const string LibC = "libc";

    // RLIMIT_CORE in <sys/resource.h>: 4 on every Linux architecture.
    private const int CoreResource = 4;

    /// <summary>True when the limit is now zero. False changes nothing the caller can act on: the limit stays what it was.</summary>
    public static bool SetToZero()
    {
        ResourceLimit none = default;
        return setrlimit(CoreResource, &none) == 0;
    }

    [LibraryImport(LibC, EntryPoint = "setrlimit", SetLastError = true)]
    private static partial int setrlimit(int resource, ResourceLimit* limit);

    /// <summary><c>struct rlimit</c>: two <c>rlim_t</c>, unsigned 64-bit on 64-bit Linux.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct ResourceLimit
    {
        public ulong Soft;
        public ulong Hard;
    }
}
