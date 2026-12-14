using System.Runtime.InteropServices;

namespace Saffron.Sandbox;

/// <summary>
/// ADR 0068, point 10 (infosec M-2): Landlock's scoping of abstract Unix sockets, for a network run. A network run shares the
/// host's network namespace, and abstract sockets are named in it, so without this a command could connect to the session's
/// (an X display that admits by user, a session bus at an abstract address). <c>LANDLOCK_SCOPE_ABSTRACT_UNIX_SOCKET</c>
/// (Landlock ABI 6, Linux 6.12) stops a process connecting or sending to an abstract socket made outside its own domain;
/// sockets it makes itself still work. Only <see cref="ScopedLauncher"/> restricts anything, and only its own thread.
/// </summary>
internal static unsafe partial class Landlock
{
    /// <summary>The first ABI with <c>LANDLOCK_SCOPE_ABSTRACT_UNIX_SOCKET</c>.</summary>
    public const int ScopeAbi = 6;

    private const string LibC = "libc";

    // Generic syscall numbers: the same on x86_64 and arm64.
    private const long CreateRulesetCall = 444;
    private const long RestrictSelfCall = 446;
    private const uint CreateRulesetVersion = 1;
    private const ulong ScopeAbstractUnixSocket = 1;
    private const int SetNoNewPrivileges = 38;

    /// <summary>The Landlock ABI this kernel offers: 0 where Landlock is off, or not built in.</summary>
    public static int Abi { get; } = ReadAbi();

    /// <summary>
    /// Scopes the calling thread, and every process it starts from now on, so none can reach an abstract socket made outside
    /// it; sets no_new_privs on the thread first, as an unprivileged restriction needs. Throws <see cref="IOException"/>
    /// when the kernel refuses; the thread is then left as it was, or with no_new_privs only.
    /// </summary>
    public static void ScopeThisThread()
    {
        if (prctl(SetNoNewPrivileges, 1, 0, 0, 0) != 0)
        {
            throw new IOException("no_new_privs could not be set.", Marshal.GetLastPInvokeError());
        }

        RulesetAttributes attributes = new() { Scoped = ScopeAbstractUnixSocket };
        long ruleset = syscall(CreateRulesetCall, &attributes, (nuint)sizeof(RulesetAttributes), 0);
        if (ruleset < 0)
        {
            throw new IOException("The Landlock ruleset could not be made.", Marshal.GetLastPInvokeError());
        }

        try
        {
            if (syscall(RestrictSelfCall, (void*)ruleset, 0, 0) != 0)
            {
                throw new IOException("The Landlock ruleset could not be applied.", Marshal.GetLastPInvokeError());
            }
        }
        finally
        {
            _ = close((int)ruleset);
        }
    }

    private static int ReadAbi()
    {
        long abi = syscall(CreateRulesetCall, null, 0, CreateRulesetVersion);
        return abi > 0 ? (int)abi : 0;
    }

    /// <summary><c>struct landlock_ruleset_attr</c> as of ABI 6: no file system or network rights handled, only the scope.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct RulesetAttributes
    {
        public ulong HandledAccessFs;
        public ulong HandledAccessNet;
        public ulong Scoped;
    }

    // syscall(2) and prctl(2) are variadic in C; on x86_64 and arm64 Linux, integer and pointer arguments pass as they would to
    // a fixed signature, and neither reads a floating-point register.
    [LibraryImport(LibC, EntryPoint = "syscall", SetLastError = true)]
    private static partial long syscall(long number, void* argument, nuint size, uint flags);

    [LibraryImport(LibC, EntryPoint = "prctl", SetLastError = true)]
    private static partial int prctl(int option, ulong second, ulong third, ulong fourth, ulong fifth);

    [LibraryImport(LibC, EntryPoint = "close")]
    private static partial int close(int descriptor);
}
