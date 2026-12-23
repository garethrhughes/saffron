using System.Runtime.InteropServices;
using Microsoft.Extensions.Logging;

namespace Saffron.Platform.Linux.Processes;

/// <summary>
/// No core file of Saffron or of any program it starts (feature 0005, Z2d-2): <c>setrlimit(RLIMIT_CORE, 1)</c>, soft
/// and hard, once when the head starts. Every child inherits it and none can raise it again. Git dies with SIGBUS when
/// a file is truncated while it reads it (V2d-12), and the system's crash handler would otherwise keep git's memory,
/// which holds file paths and may hold file content, outside the data folder. It also keeps Saffron's own memory,
/// which can hold a token, out of a dump.
///
/// One byte and not none (feature 0040, AC-13): a file is not made for either, but at 0 a crash handler the kernel pipes to
/// (systemd-coredump, apport) is started all the same, and writes the dead program's whole environment in the system's journal, with a
/// connection's values in it. At exactly 1 the kernel does not start one (<c>coredump_pipe</c> in its <c>fs/coredump.c</c>, which gives the
/// handler itself that limit). The manual page doesn't say so; <c>ServerCrashTests</c> tries it. A handler reached by a socket (a
/// <c>core_pattern</c> that begins with <c>@</c>) is not kept out by any limit.
/// </summary>
public static unsafe partial class CoreFileLimit
{
    private const string LibC = "libc";

    // RLIMIT_CORE in <sys/resource.h>: 4 on every Linux architecture.
    private const int CoreResource = 4;

    /// <summary>
    /// True when the limit is now one byte. False changes nothing the caller can act on: the limit stays what it was. That is so where the hard limit
    /// was already 0 (a system's or a service's own setting), as only a privileged process may raise it: no core file is made there, but a crash handler the
    /// kernel pipes to is started, and keeps the dead program's environment.
    /// </summary>
    public static bool SetToLeast()
    {
        ResourceLimit least = new() { Soft = 1, Hard = 1 };
        return setrlimit(CoreResource, &least) == 0;
    }

    /// <summary>
    /// What the head says, once, when its logging is up (infosec F-8): the limit is set before there is a log to write
    /// to, so a failure would otherwise pass unseen. A fixed sentence and nothing else.
    /// </summary>
    /// <param name="wasSet">What <see cref="SetToLeast"/> answered when the head started.</param>
    public static void Report(bool wasSet, ILogger logger)
    {
        ArgumentNullException.ThrowIfNull(logger);
        if (!wasSet)
        {
            NotSet(logger);
        }
    }

    [LoggerMessage(EventId = 2303, Level = LogLevel.Warning, Message = "The core-file limit could not be set: were Saffron or a program it runs to crash, the system may keep a dump of its memory, or its environment with the values of a connection in it")]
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
