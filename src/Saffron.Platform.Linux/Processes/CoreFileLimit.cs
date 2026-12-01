using System.Runtime.InteropServices;
using Microsoft.Extensions.Logging;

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

    /// <summary>
    /// What the head says, once, when its logging is up (infosec F-8): the limit is set before there is a log to write
    /// to, so a failure would otherwise pass unseen. A fixed sentence and nothing else.
    /// </summary>
    /// <param name="wasSet">What <see cref="SetToZero"/> answered when the head started.</param>
    public static void Report(bool wasSet, ILogger logger)
    {
        ArgumentNullException.ThrowIfNull(logger);
        if (!wasSet)
        {
            NotSet(logger);
        }
    }

    [LoggerMessage(EventId = 2303, Level = LogLevel.Warning, Message = "The core-file limit could not be set to zero: were Saffron or a git it runs to crash, the system may keep a dump of its memory")]
    private static partial void NotSet(ILogger logger);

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
