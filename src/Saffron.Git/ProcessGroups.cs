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

    public static void KillGroupLedBy(int processId)
    {
        if (!OperatingSystem.IsLinux() && !OperatingSystem.IsMacOS() && !OperatingSystem.IsMacCatalyst())
        {
            return;
        }

        if (processId > 1 && getpgid(processId) == processId)
        {
            // The result is not looked at: a group already gone is what was wanted.
            _ = kill(-processId, KillSignal);
        }
    }

    [LibraryImport(LibC, EntryPoint = "getpgid", SetLastError = true)]
    private static partial int getpgid(int processId);

    [LibraryImport(LibC, EntryPoint = "kill", SetLastError = true)]
    private static partial int kill(int processId, int signal);
}
