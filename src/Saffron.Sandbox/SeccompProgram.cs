using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Win32.SafeHandles;
using Saffron.Core.Commands;

namespace Saffron.Sandbox;

/// <summary>
/// The filter of <see cref="SeccompRules"/>, compiled by the system's libseccomp (proposal 0002, section 4: "on proven
/// parts") and handed to bwrap as a sealed memfd for <c>--seccomp FD</c>, as Flatpak does. libseccomp handles the
/// architecture check, x32 and the ABI details; Saffron writes no BPF of its own. Compiled once per app session.
/// </summary>
[SupportedOSPlatform("linux")]
internal static partial class SeccompProgram
{
    public const string Library = "libseccomp.so.2";

    /// <summary>The oldest libseccomp Saffron needs (proposal 0002, Impact Assessment).</summary>
    public static readonly Version Oldest = new(2, 5, 0);

    private const uint ActionAllow = 0x7FFF_0000;
    private const uint ActionKillProcess = 0x8000_0000;
    private const uint ActionErrnoBase = 0x0005_0000;
    private const int AttributeBadArchAction = 2;
    private const int UnknownSyscall = -1;

    private const uint MemfdCloexec = 0x0001;
    private const uint MemfdAllowSealing = 0x0002;
    private const int FAddSeals = 1033;
    private const int SealSeal = 0x0001;
    private const int SealShrink = 0x0002;
    private const int SealGrow = 0x0004;
    private const int SealWrite = 0x0008;

    private static readonly Lock Gate = new();
    private static byte[]? _compiled;

    /// <summary>libseccomp's version, or null when the library cannot be loaded.</summary>
    public static Version? InstalledVersion()
    {
        if (!NativeLibrary.TryLoad(Library, out nint handle))
        {
            return null;
        }

        NativeLibrary.Free(handle);
        try
        {
            unsafe
            {
                ScmpVersion* version = seccomp_version();
                return version is null ? null : new Version((int)version->Major, (int)version->Minor, (int)version->Micro);
            }
        }
        catch (Exception failure) when (failure is DllNotFoundException or EntryPointNotFoundException)
        {
            return null;
        }
    }

    /// <summary>The program, compiled from <see cref="SeccompRules.All"/> on first use. Throws <see cref="SandboxStartException"/> when libseccomp refuses.</summary>
    public static byte[] Compiled()
    {
        lock (Gate)
        {
            return _compiled ??= Compile(SeccompRules.All);
        }
    }

    /// <summary>
    /// A fresh, sealed, close-on-exec memfd holding the program, read from its start. The caller hands it to the one
    /// child that needs it (<c>ProcessStartInfo.InheritedHandles</c>) and disposes it once that child has started.
    /// </summary>
    public static SafeFileHandle Handle() => Sealed("saffron-seccomp", Compiled());

    /// <summary>
    /// A fresh, sealed, close-on-exec memfd holding <paramref name="program"/>, read from its start: the filter, or a file a
    /// policy lays in the sandbox (<c>--ro-bind-data FD</c>). Nothing can change it between here and bwrap reading it.
    /// </summary>
    public static SafeFileHandle Sealed(string name, byte[] program)
    {
        int fd = memfd_create(name, MemfdCloexec | MemfdAllowSealing);
        if (fd < 0)
        {
            throw new SandboxStartException(SandboxReasons.StartFailed);
        }

        SafeFileHandle handle = new(fd, ownsHandle: true);
        try
        {
            unsafe
            {
                fixed (byte* bytes = program)
                {
                    nint written = 0;
                    while (written < program.Length)
                    {
                        nint wrote = write(fd, bytes + written, program.Length - written);
                        if (wrote <= 0)
                        {
                            throw new SandboxStartException(SandboxReasons.StartFailed);
                        }

                        written += wrote;
                    }
                }
            }

            // Sealed: nothing can change the program between here and bwrap reading it.
            if (fcntl(fd, FAddSeals, SealSeal | SealShrink | SealGrow | SealWrite) != 0 || lseek(fd, 0, 0) != 0)
            {
                throw new SandboxStartException(SandboxReasons.StartFailed);
            }

            return handle;
        }
        catch
        {
            handle.Dispose();
            throw;
        }
    }

    /// <summary>Compiles <paramref name="rules"/> with libseccomp: default allow, a foreign architecture kills the process.</summary>
    internal static byte[] Compile(IReadOnlyList<SeccompRule> rules)
    {
        nint context;
        try
        {
            context = seccomp_init(ActionAllow);
        }
        catch (Exception failure) when (failure is DllNotFoundException or EntryPointNotFoundException)
        {
            throw new SandboxStartException(SandboxReasons.SeccompMissing, failure);
        }

        if (context == 0)
        {
            throw new SandboxStartException(SandboxReasons.SeccompMissing);
        }

        try
        {
            if (seccomp_attr_set(context, AttributeBadArchAction, ActionKillProcess) != 0)
            {
                throw new SandboxStartException(SandboxReasons.SeccompMissing);
            }

            foreach (SeccompRule rule in rules)
            {
                int syscall = seccomp_syscall_resolve_name(rule.Syscall);
                if (syscall == UnknownSyscall)
                {
                    // A name libseccomp does not know at all: the list is wrong, and no filter is better than a short one.
                    throw new SandboxStartException(SandboxReasons.SeccompMissing);
                }

                // A call that does not exist on this architecture resolves to a negative pseudo-number, which libseccomp
                // takes and leaves out of the program (as Flatpak relies on).
                uint action = ActionErrnoBase | ((uint)rule.Errno & 0xFFFF);
                int added = rule.Argument is SeccompArgument argument
                    ? seccomp_rule_add_array(context, action, syscall, 1, [new ScmpArgCmp(argument.Index, (int)argument.Compare, argument.A, argument.B)])
                    : seccomp_rule_add_array(context, action, syscall, 0, []);
                if (added != 0)
                {
                    throw new SandboxStartException(SandboxReasons.SeccompMissing);
                }
            }

            int fd = memfd_create("saffron-seccomp-build", MemfdCloexec);
            if (fd < 0)
            {
                throw new SandboxStartException(SandboxReasons.StartFailed);
            }

            using SafeFileHandle exported = new(fd, ownsHandle: true);
            if (seccomp_export_bpf(context, fd) != 0)
            {
                throw new SandboxStartException(SandboxReasons.SeccompMissing);
            }

            long length = RandomAccess.GetLength(exported);
            byte[] program = new byte[length];
            int read = RandomAccess.Read(exported, program, 0);
            return read == length && length > 0 ? program : throw new SandboxStartException(SandboxReasons.SeccompMissing);
        }
        finally
        {
            seccomp_release(context);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private readonly struct ScmpVersion
    {
        public readonly uint Major;
        public readonly uint Minor;
        public readonly uint Micro;
    }

    /// <summary><c>struct scmp_arg_cmp</c>: 24 bytes on every 64-bit Linux.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private readonly struct ScmpArgCmp(uint arg, int op, ulong datumA, ulong datumB)
    {
        public readonly uint Arg = arg;
        public readonly int Op = op;
        public readonly ulong DatumA = datumA;
        public readonly ulong DatumB = datumB;
    }

    [LibraryImport(Library)]
    private static unsafe partial ScmpVersion* seccomp_version();

    [LibraryImport(Library)]
    private static partial nint seccomp_init(uint defaultAction);

    [LibraryImport(Library)]
    private static partial int seccomp_attr_set(nint context, int attribute, uint value);

    [LibraryImport(Library, StringMarshalling = StringMarshalling.Utf8)]
    private static partial int seccomp_syscall_resolve_name(string name);

    /// <summary>The array form, not the variadic <c>seccomp_rule_add</c>: a variadic call is not portable through LibraryImport.</summary>
    [LibraryImport(Library)]
    private static partial int seccomp_rule_add_array(nint context, uint action, int syscall, uint count, [In] ScmpArgCmp[] arguments);

    [LibraryImport(Library)]
    private static partial int seccomp_export_bpf(nint context, int fd);

    [LibraryImport(Library)]
    private static partial void seccomp_release(nint context);

    [LibraryImport("libc", StringMarshalling = StringMarshalling.Utf8, SetLastError = true)]
    private static partial int memfd_create(string name, uint flags);

    [LibraryImport("libc", SetLastError = true)]
    private static unsafe partial nint write(int fd, byte* buffer, nint count);

    /// <summary>Declared with the one int argument F_ADD_SEALS takes; the same registers as the variadic call on x86_64 and aarch64.</summary>
    [LibraryImport("libc", SetLastError = true)]
    private static partial int fcntl(int fd, int command, int argument);

    [LibraryImport("libc", SetLastError = true)]
    private static partial long lseek(int fd, long offset, int whence);
}
