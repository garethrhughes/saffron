using System.Runtime.InteropServices;

namespace Saffron.Bridge;

/// <summary>The real watchdog: <c>getpgrp</c>, <c>getsid</c> and <c>kill</c> from libc (feature 0003, sections 2.4 and 7.3).</summary>
public sealed partial class ProcessGroupWatchdog : IGroupWatchdog
{
    private const string LibC = "libc";
    private const int SigKill = 9;

    public bool OwnsSessionGroup => getpgrp() == getsid(0);

    public void KillOwnGroup() => _ = kill(0, SigKill);

    [LibraryImport(LibC, EntryPoint = "getpgrp")]
    private static partial int getpgrp();

    [LibraryImport(LibC, EntryPoint = "getsid")]
    private static partial int getsid(int pid);

    [LibraryImport(LibC, EntryPoint = "kill")]
    private static partial int kill(int pid, int signal);
}
