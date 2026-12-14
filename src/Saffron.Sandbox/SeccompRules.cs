using System.Globalization;
using System.Text;

namespace Saffron.Sandbox;

/// <summary>libseccomp's comparisons (<c>enum scmp_compare</c>), by their numbers.</summary>
public enum SeccompCompare
{
    NotEqual = 1,
    GreaterOrEqual = 5,
    Equal = 4,
    MaskedEqual = 7,
}

/// <summary>One argument comparison (<c>struct scmp_arg_cmp</c>): argument <see cref="Index"/> compared by <see cref="Compare"/>.</summary>
/// <param name="A">The datum, or for <see cref="SeccompCompare.MaskedEqual"/> the mask.</param>
/// <param name="B">For <see cref="SeccompCompare.MaskedEqual"/>, the value the masked argument must equal; else 0.</param>
public sealed record SeccompArgument(uint Index, SeccompCompare Compare, ulong A, ulong B = 0);

/// <summary>One rule handed to libseccomp: the call by name, the errno it fails with, and at most one argument comparison.</summary>
public sealed record SeccompRule(string Syscall, int Errno, SeccompArgument? Argument = null);

/// <summary>
/// The syscall filter of every agent command (proposal 0002, section 4; feature 0006, section 3.2): the list Saffron
/// hands libseccomp, rule by rule, with allow as the default and a foreign architecture (x32 included) killing the
/// process. It starts from Flatpak's (<c>flatpak-run.c</c>, <c>setup_seccomp</c>: its block list and its non-devel list,
/// with its errnos), then adds what spike S10 denies beyond it. <c>SandboxArgumentsTests</c> compares it text for text.
/// The compiled program can differ between libseccomp versions; S10's probes, run as tests, check what it does.
/// </summary>
public static class SeccompRules
{
    public const int EPERM = 1;
    public const int ENOSYS = 38;
    public const int EAFNOSUPPORT = 97;

    // clone(2)'s namespace flags (the first argument on x86_64 and aarch64). CLONE_NEWTIME is left out: in clone(2)
    // its bit is the exit signal's, and clone3, the only call that takes it, is refused whole.
    public const ulong CloneNewNs = 0x0002_0000;
    public const ulong CloneNewCgroup = 0x0200_0000;
    public const ulong CloneNewUts = 0x0400_0000;
    public const ulong CloneNewIpc = 0x0800_0000;
    public const ulong CloneNewUser = 0x1000_0000;
    public const ulong CloneNewPid = 0x2000_0000;
    public const ulong CloneNewNet = 0x4000_0000;

    public const ulong Tiocsti = 0x5412;
    public const ulong Tioclinux = 0x541C;

    /// <summary>The personality Flatpak allows (<c>PER_LINUX</c>).</summary>
    public const ulong PerLinux = 0;

    /// <summary>
    /// The socket families a command may open: unspecified, Unix (ADR 0067, point 1: a command reaches only sockets it can
    /// see, and every host socket it could see is covered), IPv4, IPv6 (loopback only, save in a run the user allowed with the network: feature 0024) and netlink, as Flatpak.
    /// </summary>
    public static IReadOnlyList<ulong> AllowedFamilies { get; } = [0, 1, 2, 10, 16];

    /// <summary>One past the highest allowed family: every family from here up is refused.</summary>
    private const ulong FirstFamilyAboveAllowed = 17;

    /// <summary>The whole list, in the order it is handed to libseccomp.</summary>
    public static IReadOnlyList<SeccompRule> All { get; } = Build();

    private static List<SeccompRule> Build()
    {
        List<SeccompRule> rules =
        [
            // Flatpak's block list.
            new("syslog", EPERM),
            new("uselib", EPERM),
            new("acct", EPERM),
            new("quotactl", EPERM),
            new("add_key", EPERM),
            new("keyctl", EPERM),
            new("request_key", EPERM),
            new("move_pages", EPERM),
            new("mbind", EPERM),
            new("get_mempolicy", EPERM),
            new("set_mempolicy", EPERM),
            new("migrate_pages", EPERM),
            new("unshare", EPERM),
            new("setns", EPERM),
            new("mount", EPERM),
            new("umount", EPERM),
            new("umount2", EPERM),
            new("pivot_root", EPERM),
            new("chroot", EPERM),
            new("clone", EPERM, new SeccompArgument(0, SeccompCompare.MaskedEqual, CloneNewUser, CloneNewUser)),
            new("ioctl", EPERM, new SeccompArgument(1, SeccompCompare.MaskedEqual, 0xFFFF_FFFF, Tiocsti)),
            new("ioctl", EPERM, new SeccompArgument(1, SeccompCompare.MaskedEqual, 0xFFFF_FFFF, Tioclinux)),
            new("clone3", ENOSYS),
            new("open_tree", ENOSYS),
            new("move_mount", ENOSYS),
            new("fsopen", ENOSYS),
            new("fsconfig", ENOSYS),
            new("fsmount", ENOSYS),
            new("fspick", ENOSYS),
            new("mount_setattr", ENOSYS),

            // Flatpak blocks it whenever the run is not multiarch, as every command here is (a foreign ABI is killed). Not on
            // aarch64, where libseccomp has no such call and leaves it out.
            new("modify_ldt", EPERM),

            // Flatpak's non-devel list.
            new("perf_event_open", EPERM),
            new("personality", EPERM, new SeccompArgument(0, SeccompCompare.NotEqual, PerLinux)),
            new("ptrace", EPERM),

            // Beyond Flatpak (spike S10): every other namespace through clone(2), not only a user namespace.
            new("clone", EPERM, new SeccompArgument(0, SeccompCompare.MaskedEqual, CloneNewNs, CloneNewNs)),
            new("clone", EPERM, new SeccompArgument(0, SeccompCompare.MaskedEqual, CloneNewCgroup, CloneNewCgroup)),
            new("clone", EPERM, new SeccompArgument(0, SeccompCompare.MaskedEqual, CloneNewUts, CloneNewUts)),
            new("clone", EPERM, new SeccompArgument(0, SeccompCompare.MaskedEqual, CloneNewIpc, CloneNewIpc)),
            new("clone", EPERM, new SeccompArgument(0, SeccompCompare.MaskedEqual, CloneNewPid, CloneNewPid)),
            new("clone", EPERM, new SeccompArgument(0, SeccompCompare.MaskedEqual, CloneNewNet, CloneNewNet)),

            // Beyond Flatpak (S10): kernel attack surface a build or test has no use for.
            new("bpf", EPERM),
            new("userfaultfd", EPERM),
            new("io_uring_setup", EPERM),
            new("io_uring_enter", EPERM),
            new("io_uring_register", EPERM),

            // P-4, confirmed as option (b) by the owner (ADR 0067, point 1): Unix sockets are allowed. The host's sockets are
            // out of reach by the mounts: /run, /tmp and the home folder hidden, every other one a command could see laid
            // over (HostSockets), and abstract ones in the host's network namespace, which an ordinary command does not share.
            // A network run shares it (feature 0024, R-078): there Landlock's scope keeps abstract sockets out where the kernel
            // offers it (ADR 0068, point 10, ScopedExec); on an older kernel they are reachable, and the card says so.
        ];

        // Flatpak's family allow list: every other family below the highest allowed one, then every one above it.
        for (ulong family = 0; family < FirstFamilyAboveAllowed; family++)
        {
            if (!AllowedFamilies.Contains(family))
            {
                rules.Add(new SeccompRule("socket", EAFNOSUPPORT, new SeccompArgument(0, SeccompCompare.Equal, family)));
            }
        }

        rules.Add(new SeccompRule("socket", EAFNOSUPPORT, new SeccompArgument(0, SeccompCompare.GreaterOrEqual, FirstFamilyAboveAllowed)));
        return rules;
    }

    /// <summary>The list as text, one rule a line, for the byte-for-byte test and the review.</summary>
    public static string Describe(IReadOnlyList<SeccompRule> rules)
    {
        ArgumentNullException.ThrowIfNull(rules);
        StringBuilder text = new();
        foreach (SeccompRule rule in rules)
        {
            text.Append(rule.Syscall).Append(' ').Append(rule.Errno.ToString(CultureInfo.InvariantCulture));
            if (rule.Argument is SeccompArgument argument)
            {
                text.Append(" arg").Append(argument.Index.ToString(CultureInfo.InvariantCulture)).Append(' ').Append(argument.Compare.ToString())
                    .Append(" 0x").Append(argument.A.ToString("X", CultureInfo.InvariantCulture));
                if (argument.Compare == SeccompCompare.MaskedEqual)
                {
                    text.Append(" 0x").Append(argument.B.ToString("X", CultureInfo.InvariantCulture));
                }
            }

            text.Append('\n');
        }

        return text.ToString();
    }
}
