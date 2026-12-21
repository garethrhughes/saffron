using System.Runtime.InteropServices;

namespace Saffron.Git;

/// <summary>
/// Kills a process group (review of feature 0035 stream A, M-1). The push starts git through setsid, so git leads a group of its
/// own, and everything a hook starts in the background stays in it. Only a group whose leader is the given process is killed, so
/// Saffron's own group never is.
/// </summary>
internal static partial class ProcessGroups
{
    private const string LibC = "libc";
    private const int KillSignal = 9;

    /// <summary>
    /// Sends SIGKILL to the group <paramref name="processId"/> leads, if it leads one. The caller passes its own child, not yet seen to
    /// exit: until .NET reaps it, the id cannot be reused. Between the caller's look and the reap there is a window of a few
    /// instructions in which the id could, in principle, be reaped and reused by a new group leader; a pidfd closes the window for one
    /// process only, and there is no pidfd for a group, so it is left, as small as it is.
    /// </summary>
    public static void KillGroupLedBy(int processId)
    {
        if (!OperatingSystem.IsLinux() && !OperatingSystem.IsMacOS() && !OperatingSystem.IsMacCatalyst())
        {
            return;
        }

        try
        {
            if (processId > 1 && getpgid(processId) == processId)
            {
                // The result is not looked at: a group already gone is what was wanted.
                _ = kill(-processId, KillSignal);
            }
        }
        catch (Exception failure) when (failure is DllNotFoundException or EntryPointNotFoundException)
        {
            // No C library to ask: the process tree is still killed by the caller.
        }
    }

    [LibraryImport(LibC, EntryPoint = "getpgid")]
    private static partial int getpgid(int processId);

    [LibraryImport(LibC, EntryPoint = "kill")]
    private static partial int kill(int processId, int signal);
}
