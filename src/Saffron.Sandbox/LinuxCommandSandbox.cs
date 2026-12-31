using System.Diagnostics;
using System.Globalization;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Logging;
using Microsoft.Win32.SafeHandles;
using Saffron.Contracts.Hosting;
using Saffron.Core.Commands;
using Saffron.Core.Commands.Registry;
using Saffron.Core.Diagnostics;

namespace Saffron.Sandbox;

/// <summary>
/// The command sandbox on Linux (proposal 0002, section 4; ADR 0038; feature 0006, section 3.2): bwrap for the
/// namespaces and mounts, libseccomp for the filter, as Flatpak does. bwrap is the one at <see cref="BwrapPath"/>: the
/// distribution's, which is the one Ubuntu's AppArmor profile is attached to and which a user cannot replace. It is
/// started with an empty environment, standard input <c>/dev/null</c>, the filter's memfd as its only extra file, and
/// is killed with the app (<c>KillOnParentExit</c>, and bwrap's own <c>--die-with-parent</c> inside). The pid namespace
/// ends every process of a command when it ends (S10 P2, P3).
/// </summary>
[SupportedOSPlatform("linux")]
public sealed partial class LinuxCommandSandbox(ILogger<LinuxCommandSandbox> logger) : ICommandSandbox
{
    private readonly HostSocketSources _sources = HostSocketSources.System;
    private int _dumps;

    private readonly int _landlockAbi = Landlock.Abi;

    /// <summary>For tests: where the host's sockets, mounts and files are read from (ADR 0067, point 2), and which shared folders are hidden.</summary>
    internal LinuxCommandSandbox(ILogger<LinuxCommandSandbox> logger, HostSocketSources sources)
        : this(logger)
    {
        _sources = sources;
    }

    /// <summary>The app's sandbox: network runs are started through <paramref name="wrapper"/>, scoped (ADR 0068, point 10).</summary>
    public LinuxCommandSandbox(ILogger<LinuxCommandSandbox> logger, ScopeWrapper wrapper)
        : this(logger)
    {
        _wrapper = wrapper;
    }

    /// <summary>
    /// The app's sandbox: network runs are started through <paramref name="wrapper"/>, scoped (ADR 0068, point 10), and a run with
    /// registry access through <paramref name="forwarder"/> (feature 0025); either may be null where this process cannot give one.
    /// </summary>
    public LinuxCommandSandbox(ILogger<LinuxCommandSandbox> logger, ScopeWrapper? wrapper, RegistryForwarder? forwarder)
        : this(logger)
    {
        _wrapper = wrapper;
        _forwarder = forwarder;
    }

    /// <summary>For tests: as above, with the Landlock ABI the kernel is taken to offer (an older kernel's, say), and the wrapper.</summary>
    internal LinuxCommandSandbox(ILogger<LinuxCommandSandbox> logger, HostSocketSources sources, int landlockAbi, ScopeWrapper? wrapper)
        : this(logger, sources)
    {
        _landlockAbi = landlockAbi;
        _wrapper = wrapper;
    }

    /// <summary>For tests: as above, with the registry forwarder (feature 0025).</summary>
    internal LinuxCommandSandbox(ILogger<LinuxCommandSandbox> logger, HostSocketSources sources, int landlockAbi, ScopeWrapper? wrapper, RegistryForwarder? forwarder)
        : this(logger, sources, landlockAbi, wrapper)
    {
        _forwarder = forwarder;
    }

    private readonly ScopeWrapper? _wrapper;

    /// <summary>Feature 0025, AC-6: how a run with registry access starts its forwarder; null where this process cannot give one.</summary>
    private readonly RegistryForwarder? _forwarder;

    /// <summary>
    /// Where the kernel can scope abstract sockets, every network run is scoped or refused (infosec R2-1): without the
    /// scoped mode, <see cref="SandboxReasons.ScopeUnavailable"/>; with it loaded from a folder a command may write,
    /// <see cref="SandboxReasons.ScopeWrapperWritable"/>.
    /// </summary>
    public bool NetworkRunsScopeAbstractSockets => _landlockAbi >= Landlock.ScopeAbi;

    public CommandPlatform Platform => CommandPlatforms.Linux;

    /// <summary>A command's <c>TMPDIR</c>: the sandbox's own and private, empty or the thread's kept one.</summary>
    private const string TemporaryFolder = BwrapArguments.Temporary;

    /// <summary>Where a command's git finds the runtime's stubs to ignore (issue #2): a file in the sandbox's own <c>/run</c>, there only when the policy names some.</summary>
    private const string GitExcludesFile = "/run/saffron-git-excludes";

    /// <summary>The distribution's bwrap. Never looked up on PATH.</summary>
    public const string BwrapPath = "/usr/bin/bwrap";

    /// <summary>The oldest bwrap Saffron needs (<c>--clearenv</c> came in 0.5.0).</summary>
    public static readonly Version OldestBwrap = new(0, 5, 0);

    /// <summary>The first bwrap that mounts what a descriptor holds (<c>--bind-fd</c>, <c>--ro-bind-fd</c>), and checks that it did.</summary>
    public static readonly Version BindsDescriptorsFrom = new(0, 10, 0);

    private static readonly Lazy<bool> InstalledBindsDescriptors = new(() => BwrapVersion() is Version bwrap && bwrap >= BindsDescriptorsFrom);

    /// <summary>
    /// ADR 0081: git folders are mounted by descriptor. With an older bwrap they are mounted by path, checked just before, as the
    /// policy's own read-only folders are. A test sets it.
    /// </summary>
    internal bool BindsDescriptors { get; init; } = InstalledBindsDescriptors.Value;

    /// <summary>For tests: told once the git folders of a command have been found and are held, before bwrap is started.</summary>
    internal Action? GitFoldersHeld { get; init; }

    /// <summary>For tests: told which kept <c>/tmp</c> a command is given, before bwrap is started.</summary>
    internal Action<string>? TemporaryGiven { get; init; }

    /// <summary>For tests: told before Saffron reads which process bwrap names.</summary>
    internal Action? FirstProcessAwaited { get; init; }

    /// <summary>For tests: told when bwrap has named a command's first process, before Saffron looks at it.</summary>
    internal Action? FirstProcessNamed { get; init; }

    /// <summary>For tests: told when a command has been asked to end.</summary>
    internal Action? EndAsked { get; init; }

    /// <summary>For tests: told when bwrap itself is killed, or was ended already.</summary>
    internal Action? BwrapKilled { get; init; }

    /// <summary>For tests: told when a command's first process is held and its program not yet let go (<see cref="SandboxInit"/>).</summary>
    internal Action? FirstProcessHeld { get; init; }

    /// <summary>For tests: told when bwrap has ended and something of the command has not.</summary>
    internal Action? LeftBehind { get; init; }

    /// <summary>For tests: told at the end of each command whether everything of it is known to have ended.</summary>
    internal Action<bool>? AllEnded { get; init; }

    /// <summary>How long bwrap may take to name its first process once a command is to end; it has done so within milliseconds of its start. A test sets more.</summary>
    internal TimeSpan LookWait { get; init; } = TimeSpan.FromSeconds(1);

    /// <summary>
    /// How long what a command left is waited for once it has been killed. Only something the kernel can't end, such as a program waiting for a
    /// file system that doesn't answer, takes any time at all. A test sets less.
    /// </summary>
    internal TimeSpan LeftoversWait { get; init; } = TimeSpan.FromSeconds(5);

    /// <summary>How much a thread's kept <c>/tmp</c> may hold (feature 0055, AC-15); a test sets less.</summary>
    internal TemporaryLimits TemporaryLimits { get; init; } = new();

    /// <summary>The clock the look through a kept <c>/tmp</c> is timed by.</summary>
    internal TimeProvider Time { get; init; } = TimeProvider.System;

    /// <summary>The kept <c>/tmp</c> folders on disk (feature 0055, AC-14).</summary>
    internal ThreadTemporaries Temporaries => LazyInitializer.EnsureInitialized(ref _temporaries, () => new(logger, TemporaryLimits, Time))!;

    private ThreadTemporaries? _temporaries;

    /// <summary>How many places are bound onto themselves first (<see cref="ToolchainMounts.FoundFirst"/>); a test sets less.</summary>
    internal int FoundFirst { get; init; } = ToolchainMounts.MostFoundFirst;

    /// <summary>How much of git a command's folders may hold; a test sets less.</summary>
    internal GitFolderLimits GitLimits { get; init; } = new();

    private static readonly TimeSpan VersionWait = TimeSpan.FromSeconds(5);

    /// <summary>
    /// A command runs; a nested bwrap (the CLI's route) and <c>unshare -U</c> are refused; a TCP connection fails, unless the
    /// first argument is <see cref="CommandRunner.SelfTestNetworkMark"/>: a network run's self-test (feature 0024, AC-7); none of
    /// the paths Core names (Saffron's database, an entry of the home folder that exists) is there (proposal 0002, section 4;
    /// S10 A1, S1, S3, N1, F2; infosec F-8). After <see cref="CommandRunner.SelfTestUnreachableMark"/>, each is a host socket
    /// Saffron listens on (<see cref="ListenForSelfTest"/>) that a command must fail to connect to. After
    /// <see cref="CommandRunner.SelfTestMaskedMark"/>, each path is a mask, which must show nothing: an empty folder, an empty
    /// file, never a socket (ADR 0059 review, C-4; ADR 0067, point 2: each host socket a command could see is one of them).
    /// The socket probes (<see cref="PythonSocketProbe"/>, else <see cref="PerlSocketProbe"/>) also make a socket pair and a
    /// listening socket of the command's own and talk over each (ADR 0067, point 1), and find no session bus at its usual
    /// path. With neither python3 nor perl the probes cannot run, and the self-test fails: it never passes on a claim it did
    /// not check.
    /// </summary>
    public string SelfTestScript =>
        "echo saffron-sandbox-ok\n"
        + "network=0; if [ \"${1-}\" = " + CommandRunner.SelfTestNetworkMark + " ]; then network=1; shift; fi\n"
        + "if bwrap --ro-bind / / true 2>/dev/null; then echo FAIL:nested; fi\n"
        + "if command -v unshare >/dev/null && unshare -U true 2>/dev/null; then echo FAIL:unshare; fi\n"
        + "registry=0; if [ \"${1-}\" = " + CommandRunner.SelfTestRegistryMark + " ]; then registry=1; shift; fi\n"
        + "if [ $network = 0 ] && timeout 5 bash -c 'exec 3<>/dev/tcp/1.1.1.1/80' 2>/dev/null; then echo FAIL:network; fi\n"
        + RegistryProbe
        + "mode=hidden; targets=()\n"
        + "for path in \"$@\"; do\n"
        + "  if [ \"$path\" = " + CommandRunner.SelfTestUnreachableMark + " ]; then mode=unreachable; continue; fi\n"
        + "  if [ \"$path\" = " + CommandRunner.SelfTestMaskedMark + " ]; then mode=masked; continue; fi\n"
        + "  if [ $mode = unreachable ]; then targets+=(\"$path\")\n"
        + "  elif [ $mode = hidden ]; then if [ -e \"$path\" ] || [ -L \"$path\" ]; then echo FAIL:hidden; fi\n"
        + "  elif [ -S \"$path\" ]; then echo FAIL:socket\n"
        + "  elif [ -d \"$path\" ]; then if [ -n \"$(ls -A \"$path\" 2>/dev/null)\" ]; then echo FAIL:masked; fi\n"
        + "  elif [ -s \"$path\" ]; then echo FAIL:masked; fi\n"
        + "done\n"
        + "export " + OwnSocketFolder + "=; if [ $network = 1 ]; then " + OwnSocketFolder + "=/tmp/; fi\n"
        + "if command -v python3 >/dev/null; then python3 -c " + PythonSocketProbe + " \"${targets[@]}\" || echo FAIL:own-socket\n"
        + "elif command -v perl >/dev/null; then perl -e " + PerlSocketProbe + " -- \"${targets[@]}\" || echo FAIL:own-socket\n"
        + "else echo FAIL:socket-probe-not-run; fi\n"
        + "echo " + CommandRunner.SelfTestEnd + "\n";

    /// <summary>
    /// Feature 0025, AC-12, for the self-test of a run with registry access: through the forwarder, a host not on the list and a
    /// literal private address are each answered 403. A name under <c>.invalid</c> is never an entry (<see cref="RegistryHosts.Check"/>).
    /// Needs no internet: neither is resolved or connected to. Each reply is read with a bound, never waited out.
    /// </summary>
    internal static readonly string RegistryProbe =
        "if [ $registry = 1 ]; then for target in saffron-self-test.invalid 10.0.0.1; do\n"
        + "  reply=$(exec 4<>/dev/tcp/127.0.0.1/" + RegistrySandbox.Port.ToString(CultureInfo.InvariantCulture)
        + " && printf 'CONNECT %s:443 HTTP/1.1\\r\\n\\r\\n' \"$target\" >&4 && IFS= read -r -t 10 line <&4 && printf '%s' \"$line\")\n"
        + "  case \"$reply\" in 'HTTP/1.1 403 '*) ;; *) echo " + RegistrySandbox.SelfTestRefusalFailed + ";; esac\n"
        + "done; fi\n";

    /// <summary>
    /// The variable that tells the probes where to make their own socket: empty, the working folder; else a folder and its
    /// closing slash. A network self-test's is the sandbox's own <c>/tmp</c> (issue #66). It shares the host's network, so its
    /// sockets are in the host's list, where a relative name refuses every other command (R-077); that <c>/tmp</c> is a file
    /// system of the sandbox alone, which no other command sees, so the cover passes its sockets over by their device, as it
    /// does any command's there, whatever their names. The other self-tests have a network of their own, in no other list.
    /// </summary>
    internal const string OwnSocketFolder = "SAFFRON_SELF_TEST_OWN";

    /// <summary>
    /// ADR 0067, points 1 and 2, for the self-test, in python3: a socket pair and a listening socket of its own
    /// (<see cref="OwnSocketFolder"/>), each used, then removed; no session bus at its usual path; and no connection to any
    /// address given (a path, or <c>@</c> and an abstract name), each a host socket. The own socket's name is random: self-tests
    /// share a folder, one that is stopped leaves its socket there, and every sandbox numbers its processes from 1 (issue #66).
    /// In the working folder it is bound by a relative name, and each path is
    /// connected to from inside its folder by its own name, so no path's length matters (the 108-byte limit of a socket's
    /// address). Only "refused" and "no such file" count as out of reach; any other error fails the probe, which then proved
    /// nothing (review of round 2). In single quotes for bash; it holds none itself.
    /// </summary>
    internal const string PythonSocketProbe =
        "'import errno, os, socket, sys\n"
        + "h = os.getcwd()\n"
        + "a, b = socket.socketpair(); a.sendall(b\"x\"); assert b.recv(1) == b\"x\"\n"
        + "p = os.environ.get(\"" + OwnSocketFolder + "\", \"\") + \".saffron-self-test-\" + os.urandom(8).hex() + \".sock\"\n"
        + "s = socket.socket(socket.AF_UNIX); s.bind(p); s.listen(1)\n"
        + "try:\n"
        + "  c = socket.socket(socket.AF_UNIX); c.connect(p); d, _ = s.accept(); c.sendall(b\"y\"); assert d.recv(1) == b\"y\"\n"
        + "finally:\n"
        + "  os.unlink(p)\n"
        + "for t in sys.argv[1:]:\n"
        + "  x = socket.socket(socket.AF_UNIX)\n"
        + "  try:\n"
        + "    if t.startswith(\"@\"):\n"
        + "      x.connect(\"\\0\" + t[1:])\n"
        + "    else:\n"
        + "      os.chdir(os.path.dirname(t) or \"/\"); x.connect(os.path.basename(t))\n"
        + "    print(\"FAIL:host-socket\")\n"
        + "  except OSError as e:\n"
        + "    if e.errno not in (errno.ECONNREFUSED, errno.ENOENT) and not (t.startswith(\"@\") and e.errno == errno.EPERM): print(\"FAIL:host-socket-probe\")\n"
        + "  finally:\n"
        + "    os.chdir(h)\n"
        + "assert not os.path.exists(\"/run/user/%d/bus\" % os.getuid())\n'";

    /// <summary>The same probes as <see cref="PythonSocketProbe"/>, in perl (its core modules only), where python3 is not installed.</summary>
    internal const string PerlSocketProbe =
        "'use strict; use Socket; use Cwd; use Errno;\n"
        + "my $h = getcwd();\n"
        + "socketpair(my $a, my $b, AF_UNIX, SOCK_STREAM, 0) or die; syswrite($a, \"x\"); sysread($b, my $r, 1); $r eq \"x\" or die;\n"
        + "open(my $q, \"<\", \"/dev/urandom\") or die; read($q, my $n, 8) == 8 or die;\n"
        + "my $p = ($ENV{" + OwnSocketFolder + "} // \"\") . \".saffron-self-test-\" . unpack(\"H*\", $n) . \".sock\";\n"
        + "socket(my $s, AF_UNIX, SOCK_STREAM, 0) or die; bind($s, pack_sockaddr_un($p)) or die; listen($s, 1) or die;\n"
        + "socket(my $c, AF_UNIX, SOCK_STREAM, 0) or die; my $d; my $ok = connect($c, pack_sockaddr_un($p)) && accept($d, $s)\n"
        + "  && syswrite($c, \"y\") && sysread($d, $r, 1) && $r eq \"y\"; unlink $p; $ok or die;\n"
        + "for my $t (@ARGV) { socket(my $x, AF_UNIX, SOCK_STREAM, 0) or die; my $n = $t; my $on;\n"
        + "  if ($n =~ s/^\\@/\\0/) { $on = connect($x, pack_sockaddr_un($n)); }\n"
        + "  else { my ($f, $l) = $n =~ m{^(.*)/([^/]+)$} or die; chdir(length $f ? $f : \"/\") and $on = connect($x, pack_sockaddr_un($l)); }\n"
        + "  if ($on) { print \"FAIL:host-socket\\n\"; } elsif (!$!{ECONNREFUSED} && !$!{ENOENT} && !($!{EPERM} && substr($n, 0, 1) eq \"\\0\")) { print \"FAIL:host-socket-probe\\n\"; }\n"
        + "  chdir $h or die; }\n"
        + "die if -e \"/run/user/$</bus\";\n'";

    /// <summary>
    /// ADR 0067, point 2, for the self-test: a socket Saffron listens on in a folder it makes in the probe's working folder
    /// (shown to the probe), and one by a random abstract name; the probe must reach neither. The path socket is bound by its
    /// path, or, when that is too long for a socket's address, through a short link to the folder in a private folder of
    /// Saffron's under the host's temporary folder, which no command sees: the dump then names the link, which resolves to
    /// the shown folder, where the socket is covered as any other. Never through <c>/proc</c>, which a dump's reader refuses.
    /// </summary>
    public SelfTestListeners ListenForSelfTest(SandboxPolicy policy)
    {
        ArgumentNullException.ThrowIfNull(policy);
        string work = FolderPaths.Resolved(policy.WorkingDirectory) ?? throw new IOException("The probe's working folder cannot be resolved.");
        string folder = Directory.CreateDirectory(Path.Combine(work, ".saffron-self-test-" + Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(8)))).FullName;
        List<Socket> sockets = [];
        string? linkFolder = null;
        try
        {
            string path = Path.Combine(folder, "s");
            if (Encoding.UTF8.GetByteCount(path) < LongestSocketPath)
            {
                sockets.Add(Listening(path));
            }
            else
            {
                // Made 0700 by .NET: no other user can swap the link between its making and the bind.
                linkFolder = Directory.CreateTempSubdirectory("saffron-self-test-").FullName;
                string link = Path.Combine(linkFolder, "l");
                File.CreateSymbolicLink(link, folder);
                string through = Path.Combine(link, "s");
                if (Encoding.UTF8.GetByteCount(through) >= LongestSocketPath)
                {
                    throw new IOException("The temporary folder's path is too long for a socket's address.");
                }

                sockets.Add(Listening(through));
            }

            // Feature 0024, AC-7: an abstract socket is out of reach through the run's own network namespace, which a network
            // run shares with the host; there Landlock's scope keeps it out (ADR 0068, point 10), and the self-test proves it.
            // Where the kernel cannot scope, the self-test proves the path socket alone, and claims nothing of abstract ones.
            if (policy.Network && !NetworkRunsScopeAbstractSockets)
            {
                return new SelfTestListeners([path], new HeldListeners(sockets, folder, linkFolder));
            }

            string name = "saffron-self-test-" + Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16));
            sockets.Add(Listening("\0" + name));
            return new SelfTestListeners([path, "@" + name], new HeldListeners(sockets, folder, linkFolder));
        }
        catch
        {
            new HeldListeners(sockets, folder, linkFolder).Dispose();
            throw;
        }
    }

    /// <summary>The bytes of a socket's path the kernel takes (<c>sun_path</c>), its closing NUL among them.</summary>
    private const int LongestSocketPath = 108;

    private static Socket Listening(string address)
    {
        Socket socket = new(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        try
        {
            socket.Bind(new UnixDomainSocketEndPoint(address));
            socket.Listen();
            return socket;
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }

    /// <summary>The self-test's host listeners: closed, and their folder removed, when the probe is done.</summary>
    private sealed class HeldListeners(List<Socket> sockets, string folder, string? linkFolder) : IDisposable
    {
        public void Dispose()
        {
            sockets.ForEach(socket => socket.Dispose());
            foreach (string? made in (string?[])[linkFolder, folder])
            {
                try
                {
                    if (made is not null)
                    {
                        // Recursive delete removes a link, never what it leads to.
                        Directory.Delete(made, recursive: true);
                    }
                }
                catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
                {
                    // Left in place; the next self-test makes new ones.
                }
            }
        }
    }

    /// <summary>
    /// How many times the host's sockets are listed for one start when one cannot be placed: a program that ends removes its
    /// socket's name and then closes it, so one seen between the two is gone from the next listing (issue #63, code review).
    /// </summary>
    internal const int MostListings = 3;

    public string? Unavailable()
    {
        if (RuntimeInformation.ProcessArchitecture is not (Architecture.X64 or Architecture.Arm64))
        {
            return Logged(SandboxReasons.UnsupportedPlatform);
        }

        if (!File.Exists(BwrapPath))
        {
            return Logged(SandboxReasons.BwrapMissing);
        }

        if (BwrapVersion() is not Version bwrap || bwrap < OldestBwrap)
        {
            return Logged(SandboxReasons.BwrapTooOld);
        }

        if (SeccompProgram.InstalledVersion() is not Version seccomp || seccomp < SeccompProgram.Oldest)
        {
            return Logged(SandboxReasons.SeccompMissing);
        }

        if (ReadNumber("/proc/sys/user/max_user_namespaces") == 0 || ReadNumber("/proc/sys/kernel/unprivileged_userns_clone") == 0)
        {
            return Logged(SandboxReasons.NamespacesOff);
        }

        try
        {
            SeccompProgram.Compiled();
        }
        catch (SandboxStartException problem)
        {
            return Logged(problem.Reason);
        }

        return null;
    }

    public ISandboxProcess Start(SandboxPolicy policy, string program, IReadOnlyList<string> arguments, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(policy);
        ArgumentNullException.ThrowIfNull(program);
        ArgumentNullException.ThrowIfNull(arguments);

        // ADR 0068, point 10 (infosec R2-1): where the kernel can scope a network run, it is never run unscoped.
        if (policy.Network && NetworkRunsScopeAbstractSockets && _wrapper is null)
        {
            throw new SandboxStartException(SandboxReasons.ScopeUnavailable);
        }

        // Feature 0025, AC-6 and AC-9: a run's proxy socket is reached only through the forwarder, and never by a network run.
        if (policy.RegistrySocket is not null && (policy.Network || RegistryRefusal(policy) is not null))
        {
            throw new SandboxStartException(SandboxReasons.StartFailed);
        }

        // Feature 0056, AC-20a: never run with the files shown because nobody listed those that may be.
        if (policy.SecretFiles is not null && policy.CommittedFiles is null)
        {
            throw new SandboxStartException(SandboxReasons.SecretFilesUnlisted);
        }

        PlannedRun plan = PlanOf(policy);
        (SandboxPolicy resolved, ToolchainPlan toolchains, List<string> maskedFolders, List<string> maskedFiles, int outsideHidden) = plan;
        IReadOnlyList<string> shared = SharedFolders(_sources);
        string work = resolved.WorkingDirectory;

        List<string> looked = [work, .. resolved.ReadOnlyAround];
        string? main = policy.SecretFiles?.MainWorkTree is string other && FolderPaths.Resolved(other) is string there && Directory.Exists(there) && !looked.Any(folder => BwrapArguments.IsInside(there, folder)) ? there : null;
        if (main is not null)
        {
            looked.Add(main);
        }

        // Before anything reads the masked folders: nothing in one of these is looked for, protected or counted.
        IReadOnlyList<string> worktrees = policy.SecretFiles?.CommonDirectory is string common ? NestedWorktrees.In(common, looked, [work, .. resolved.ReadOnlyInside, .. policy.WorktreesShown]) : [];
        if (worktrees.Count > 0)
        {
            // One the command doesn't see (a main checkout in the home folder) needs no mount, which would make its path there.
            IReadOnlyList<string> seen = BwrapArguments.For(
                resolved, 0, [.. resolved.Files.Select(_ => 0)], Mounts(resolved, toolchains, maskedFolders, maskedFiles, [], shared), "/bin/true", []);
            worktrees = [.. worktrees.Where(folder => HostSockets.SeenAt(seen, folder).Contains(folder, StringComparer.Ordinal))];
        }

        maskedFolders = [.. maskedFolders.Concat(worktrees).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)];
        plan = plan with { MaskedFolders = maskedFolders, ReadOnlyMasks = worktrees };
        SecretFileSearch? secrets = policy is { SecretFiles: not null, CommittedFiles: { } committed } ? new(committed, looked, worktrees) : null;

        // ADR 0081: the walk for sockets also finds every git folder and every repository's settings; the thread's own need neither.
        IReadOnlyList<string> readOnly = resolved.ReadOnlyInside;
        IReadOnlyList<string> covered = [.. resolved.Files.Select(file => file.Path)];
        IReadOnlyList<string> unseen = [.. resolved.Hidden.Where(folder => !BwrapArguments.IsInside(work, folder)), .. maskedFolders];
        OwnRepositories? own = policy.Repositories as OwnRepositories;
        own?.Looking();
        GitFolderSearch git = new(work, readOnly, unseen, covered, GitLimits, own is null ? null : own.IsOwn);
        SocketCounts counts = new();
        List<string> sockets;
        IReadOnlyList<SandboxFile> secretPlaces;
        int secretFiles;
        try
        {
            (sockets, IReadOnlyList<string> mounts) = SocketsSeen(resolved, toolchains, maskedFolders, maskedFiles, shared, git, secrets, counts, cancellationToken);
            if (secrets is not null && main is not null && HostSockets.SeenAt(mounts, main).Count > 0)
            {
                LookIn(main, secrets, cancellationToken);
            }

            (secretPlaces, secretFiles) = Hidden(secrets?.Found ?? [], mounts);
        }
        catch (SandboxStartException problem) when (problem.Reason == SandboxReasons.HostSocketUnsafe)
        {
            SocketsRefused(logger, problem.Reason, counts.Listed, counts.Listening, counts.Covered);
            throw;
        }

        using HeldGitFolders held = HeldGitFolders.Open(work, git.Folders());
        IReadOnlyList<SandboxFile> reflogs = git.Reflogs;
        IReadOnlyList<string> emptied = git.EmptiedFolders;
        int gitMounts = held.Folders.Count + held.Above.Count + git.Settings.Count + reflogs.Count + emptied.Count;
        if (gitMounts > GitLimits.MostMounts)
        {
            throw new SandboxStartException(SandboxReasons.TooManyGitFolders);
        }

        // Two for each at most: the file or folder bound onto its place first, then the empty one.
        if (gitMounts + (2 * (secretPlaces.Count + worktrees.Count)) > GitLimits.MostMounts)
        {
            throw new SandboxStartException(SandboxReasons.TooManySecretFiles);
        }

        GitFoldersFound(logger, held.Folders.Count, git.Settings.Count, reflogs.Count, emptied.Count);
        GitFoldersHeld?.Invoke();
        resolved = resolved with { Files = [.. resolved.Files, .. git.Settings, .. reflogs, .. secretPlaces] };
        if (sockets.Count > 0)
        {
            SocketsCovered(logger, sockets.Count);
        }

        if (toolchains.Refused > 0)
        {
            ToolchainsRefused(logger, toolchains.Refused);
        }

        // Round 3, reviewer Minor 1: the scoped mode loads its files before it scopes itself, so none may lie where a command
        // can write: this run's working folder (and every folder bound writable in it), or another folder commands may write.
        if (resolved.Network && _wrapper is not null
            && _wrapper.LoadsFromAny([resolved.WorkingDirectory, policy.WorkingDirectory, .. resolved.Toolchains?.WritableFolders ?? []]))
        {
            throw new SandboxStartException(SandboxReasons.ScopeWrapperWritable);
        }

        if (outsideHidden > 0)
        {
            TargetsLaidOverOutside(logger, outsideHidden);
        }

        using SafeFileHandle filter = SeccompProgram.Handle();
        using SafeFileHandle nothing = File.OpenHandle("/dev/null", FileMode.Open, FileAccess.Read);
        List<SafeFileHandle> files = [];
        List<SafeFileHandle> masks = [];
        try
        {
            foreach (SandboxFile file in resolved.Files)
            {
                files.Add(SeccompProgram.Sealed("saffron-file", file.Bytes?.ToArray() ?? System.Text.Encoding.UTF8.GetBytes(file.Content)));
            }

            // Each credential file a shown folder holds, and each host socket a command could see: an empty, sealed file of
            // its own laid over it (bwrap closes each).
            foreach (string _ in maskedFiles.Concat(sockets))
            {
                masks.Add(SeccompProgram.Sealed("saffron-mask", []));
            }

            HostFindings found = new(sockets, held.Above, held.Folders, emptied, BindsDescriptors ? held.Descriptors : new Dictionary<string, int>());
            RunDescriptors descriptors = new((int)filter.DangerousGetHandle(), [.. files.Select(Number)], [.. masks.Select(Number)]);
            ComposedRun run = Composed(plan with { Policy = resolved }, shared, found, descriptors, program, arguments);

            // ADR 0068, point 10: a network run's bwrap is started through the app's scoped mode where the kernel can scope
            // abstract sockets; elsewhere as any run, and the card has said they are reachable.
            ScopeWrapper? scoped = resolved.Network && NetworkRunsScopeAbstractSockets ? _wrapper : null;
            KeptTemporary? kept = policy.Temporary as KeptTemporary;
            if (kept?.Begin(IsTemporaryInTheWay(run.Policy, run.Mounts)) is string folder)
            {
                run = WithTemporary(run, folder, descriptors, program, arguments);
                TemporaryGiven?.Invoke(folder);
            }

            own?.Begin(() => PlacesIn(work, readOnly, unseen, covered));
            return Started(run, filter, nothing, files, [.. masks, .. BindsDescriptors ? held.Handles : []], scoped, emptied, kept, secretFiles, worktrees.Count);
        }
        finally
        {
            foreach (SafeFileHandle file in files.Concat(masks))
            {
                file.Dispose();
            }
        }
    }

    public bool HidesSecretFiles => true;

    public IReadOnlyList<LinkedWorktree> WorktreesAround(string commonDirectory, string workingDirectory, string folder) =>
        NestedWorktrees.Around(commonDirectory, workingDirectory, folder);

    public ThreadTemporary NewTemporary(string folder) => new KeptTemporary(folder, Temporaries, TemporaryLimits, Time, logger);

    public Task SweepTemporaries(string root) => Temporaries.Sweep(root);

    public Task<bool> DeleteTemporaryAsync(string folder) => Temporaries.DeleteAsync(folder);

    /// <summary>
    /// Feature 0055, AC-16: whether the command is shown or denied anything at, in or around <c>/tmp</c>, the sandbox's own root aside: a project there, say. A link there is
    /// not looked through: it is in the way too.
    /// </summary>
    internal static bool IsTemporaryInTheWay(SandboxPolicy resolved, ToolchainMounts mounts, string temporary = BwrapArguments.Temporary)
    {
        IEnumerable<string> targets = HostSockets.Targets(BwrapArguments.For(
            resolved, 0, [.. resolved.Files.Select(_ => 0)], mounts with { Held = new Dictionary<string, int>(), Registry = null, Temporary = null }, "/bin/true", []));

        // The first two at or above it are the sandbox's own: its root, and the empty /tmp.
        return targets.Count(target => BwrapArguments.IsInside(BwrapArguments.Temporary, target) || BwrapArguments.IsInside(target, BwrapArguments.Temporary)) > 2
            || Posix.Lstat(temporary) is not { IsDirectory: true };
    }

    private static int Number(SafeFileHandle handle) => (int)handle.DangerousGetHandle();

    /// <summary>What <see cref="Start"/> does before it looks at the host's sockets and git folders, which the golden test goes through too (feature 0054): the policy as this run has it, resolved and planned.</summary>
    internal PlannedRun PlanOf(SandboxPolicy policy) => Planned(Resolver(Filled(policy)));

    /// <summary>Feature 0054, D-2: the policy with this sandbox's own values; the stubs' exclude file goes after the policy's own files.</summary>
    private SandboxPolicy Filled(SandboxPolicy policy)
    {
        SandboxPolicy filled = CommandPolicy.ForRun(policy, Platform, TemporaryFolder, GitExcludesFile);
        return policy.GitExcludes is string patterns ? filled with { Files = [.. policy.Files, new SandboxFile(GitExcludesFile, patterns)] } : filled;
    }

    /// <summary>Feature 0024, AC-5: a network run's resolver file, laid in the sandbox's own /run with the policy's files. A test gives its own.</summary>
    internal Func<SandboxPolicy, SandboxPolicy> Resolver { get; init; } = static policy => ResolvConf.WithResolver(policy);

    /// <summary>The account's home folder, hidden as well as the policy's; a test gives its own.</summary>
    internal string? AccountHomeDirectory { get; init; } = AccountHomeFolder.Value;

    /// <summary>What <see cref="Start"/> does after it has looked at the host's sockets and git folders, which the golden test goes through too (feature 0054): everything bwrap is told of a run.</summary>
    internal ComposedRun Composed(PlannedRun plan, IReadOnlyList<string> shared, HostFindings found, RunDescriptors descriptors, string program, IReadOnlyList<string> arguments)
    {
        SandboxPolicy policy = WithToolchains(plan.Policy, plan.Toolchains);
        ToolchainMounts mounts = Mounts(policy, plan.Toolchains, plan.MaskedFolders, plan.MaskedFiles, found.Sockets, shared);
        mounts = mounts with
        {
            Pinned = [.. mounts.Pinned.Concat(found.Above).Distinct(StringComparer.Ordinal).OrderBy(path => path.Count(character => character == '/')).ThenBy(path => path, StringComparer.Ordinal)],
            GitFolders = found.GitFolders,
            MaskedFolders = [.. mounts.MaskedFolders, .. found.Emptied],
            Held = found.Held,
            MaskedFiles = [.. plan.MaskedFiles.Select((path, index) => new MaskedFile(path, descriptors.Masks[index]))],
            ReadOnlyMasks = plan.ReadOnlyMasks,
            FoundFirst = FoundFirst,
            CoveredSockets = [.. found.Sockets.Select((path, index) => new MaskedFile(path, descriptors.Masks[plan.MaskedFiles.Count + index]))],

            // Feature 0025, AC-6: the run's own socket, bound after everything the cover was worked out from.
            Registry = policy.RegistrySocket is string socket ? new RegistryMount(socket, _forwarder!) : null,
        };
        mounts = BwrapArguments.WithinLimit(policy, descriptors.Filter, descriptors.Files, mounts, program, arguments);
        return new ComposedRun(policy, mounts, BwrapArguments.For(policy, descriptors.Filter, descriptors.Files, mounts, program, arguments));
    }

    /// <summary>
    /// <paramref name="run"/> with the thread's kept <c>/tmp</c> (feature 0055, AC-15): put in only after everything the sockets and the git folders were looked for from, so
    /// nothing in it is ever looked at for either.
    /// </summary>
    internal static ComposedRun WithTemporary(ComposedRun run, string folder, RunDescriptors descriptors, string program, IReadOnlyList<string> arguments)
    {
        ToolchainMounts mounts = run.Mounts with { Temporary = folder };
        return run with { Mounts = mounts, Arguments = BwrapArguments.For(run.Policy, descriptors.Filter, descriptors.Files, mounts, program, arguments) };
    }

    public ThreadRepositories NewRepositories() => new OwnRepositories(logger, GitLimits.MostOwnEntries, TimeProvider.System);

    /// <summary>Every git folder, <c>.git</c> file and repository in the working folder now, one inside another too, met as before a command.</summary>
    private HashSet<string> PlacesIn(string work, IReadOnlyList<string> readOnly, IReadOnlyList<string> unseen, IReadOnlyList<string> covered)
    {
        HashSet<string> met = new(StringComparer.Ordinal);
        GitFolderSearch search = new(work, readOnly, unseen, covered, GitLimits, place =>
        {
            met.Add(place);
            return true;
        });
        SocketWalk.Walk([work], git: search);
        search.Folders();
        return met;
    }

    /// <summary>
    /// The policy resolved, the toolchain folders planned (ADR 0059: checked against the deny list now, as this command's
    /// mounts are built), and every mask: the toolchain folders' own, and the deny list and the masks over every other folder
    /// shown (the working folder, the rest of the work tree, the read-only folders).
    /// </summary>
    private PlannedRun Planned(SandboxPolicy policy)
    {
        SandboxPolicy resolved = Resolve(policy, AccountHomeDirectory);
        if (ToolchainFolders.LinkedInWorkingFolder(resolved, AccountHomeDirectory) is not null)
        {
            // A denied or masked path through a link the command could change: fail closed, as for a read-only entry.
            throw new SandboxStartException(SandboxReasons.ProtectedPathUnsafe);
        }

        ToolchainPlan toolchains = ToolchainFolders.Plan(policy.Toolchains, AccountHomeDirectory);
        if (policy.RegistrySocket is not null && _forwarder is not null)
        {
            // Feature 0025, AC-6: what the forwarder loads, read-only at its own path, shown as a toolchain folder is (and so
            // covered for sockets like one), with no search path or variable of its own.
            toolchains = toolchains with { Binds = [.. toolchains.Binds, .. _forwarder.Shown.Select(path => new ToolchainBind(path, path))] };
        }

        ShownOverlays overlays = ToolchainFolders.Overlays(resolved, AccountHomeDirectory);
        List<string> maskedFolders = [.. toolchains.MaskedFolders.Concat(overlays.Folders).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)];
        List<string> maskedFiles = [.. toolchains.MaskedFiles.Concat(overlays.Files).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)];

        // A file is laid only over a place the command sees: a repository whose folder is not shown has no settings to hide, and
        // laying them would make its path in the empty folder that hides it.
        IReadOnlyList<string> shown = BwrapArguments.For(
            resolved with { Files = [] }, 0, [], Mounts(resolved, toolchains, maskedFolders, maskedFiles, [], SharedFolders(_sources)), "/bin/true", []);
        resolved = resolved with
        {
            Files = [.. resolved.Files.Where(file => file.Path.StartsWith(OwnRun, StringComparison.Ordinal) || HostSockets.SeenAt(shown, file.Path).Contains(file.Path, StringComparer.Ordinal))],
        };
        return new PlannedRun(resolved, toolchains, maskedFolders, maskedFiles, overlays.OutsideHidden);
    }

    public IReadOnlyList<string> SelfTestMasked(SandboxPolicy policy)
    {
        ArgumentNullException.ThrowIfNull(policy);
        try
        {
            (SandboxPolicy resolved, ToolchainPlan toolchains, List<string> folders, List<string> files, _) = Planned(Filled(policy));

            // ADR 0067, point 2: each host socket the probe could see is laid over too, and must not be a socket inside.
            (IReadOnlyList<string> sockets, _) = SocketsSeen(resolved, toolchains, folders, files, SharedFolders(_sources), git: null, secrets: null, new SocketCounts(), CancellationToken.None);
            return [.. folders.Where(HoldsEntries).Concat(files.Where(HoldsContent)).Concat(sockets)];
        }
        catch (SandboxStartException)
        {
            // The policy cannot be mounted: starting the self-test fails with the reason.
            return [];
        }
    }

    /// <summary>
    /// A command's mounts before its host sockets are covered, with the descriptors left as 0: what they show is all
    /// <see cref="SocketsSeen"/> reads. Each folder above a mask or a covered socket in the working folder is pinned.
    /// </summary>
    private static ToolchainMounts Mounts(
        SandboxPolicy resolved, ToolchainPlan toolchains, List<string> maskedFolders, List<string> maskedFiles, IReadOnlyList<string> sockets, IReadOnlyList<string> shared) =>
        new(toolchains.Binds, maskedFolders, [.. maskedFiles.Select(path => new MaskedFile(path, 0))], toolchains.PrivateFolders)
        {
            Pinned = ToolchainFolders.PinnedAbove(resolved.WorkingDirectory, maskedFolders.Concat(maskedFiles).Concat(sockets)),
            SharedHidden = shared,
        };

    /// <summary>
    /// ADR 0067, point 2, as built: the folders anyone may write that a command would otherwise share with the host, each
    /// hidden as <c>/tmp</c> is: <c>/var/tmp</c> where it is a folder, and each other candidate that is a sticky folder anyone
    /// may write. One that cannot be looked at is left as it is.
    /// </summary>
    internal static IReadOnlyList<string> SharedFolders(HostSocketSources sources)
    {
        List<string> shared = [];
        foreach (string candidate in sources.SharedFolderCandidates)
        {
            try
            {
                if (sources.Files(null).Lstat(candidate) is EntryStat folder && folder.IsDirectory
                    && (string.Equals(candidate, HostSocketSources.AlwaysHidden, StringComparison.Ordinal) || folder.IsSharedFolder))
                {
                    shared.Add(candidate);
                }
            }
            catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
            {
                // Not there to be shared.
            }
        }

        return shared;
    }

    /// <summary>
    /// ADR 0067, point 2: each place a command with these mounts could reach a host socket by, at its path in the sandbox:
    /// the sockets two <c>NETLINK_SOCK_DIAG</c> dumps list (<see cref="SocketDumps"/>), placed by their files
    /// (<see cref="HostSockets.Covers"/>), and every socket file in a folder the command may write or the rest of its work
    /// tree (<see cref="SocketWalk"/>, <see cref="WalkRoots"/>). Throws <see cref="SandboxStartException"/>
    /// when any of it cannot be read or placed: the command is refused, never run with a host socket in reach.
    /// <paramref name="git"/> is shown every folder walked (ADR 0081), and has <see cref="KeptOutside"/> walked too.
    /// <paramref name="secrets"/> likewise (feature 0056, AC-20a). The second list is the mounts, as bwrap's arguments, by which a command sees the host.
    /// </summary>
    private (List<string> Sockets, IReadOnlyList<string> Mounts) SocketsSeen(SandboxPolicy resolved, ToolchainPlan toolchains, List<string> maskedFolders, List<string> maskedFiles, IReadOnlyList<string> shared, GitFolderSearch? git, SecretFileSearch? secrets, SocketCounts counts, CancellationToken cancellationToken)
    {
        IReadOnlyList<string> mounts = BwrapArguments.For(
            resolved, 0, [.. resolved.Files.Select(_ => 0)], Mounts(resolved, toolchains, maskedFolders, maskedFiles, [], shared), "/bin/true", []);
        (IReadOnlyList<string> named, MountTable table) = Named(mounts, counts, cancellationToken);
        if (git is not null)
        {
            git.Shown = KeptOutside(resolved, mounts);
        }

        long started = Stopwatch.GetTimestamp();
        IReadOnlyList<string> roots = WalkRoots(mounts, [.. resolved.ReadOnlyAround, .. git?.Shown ?? []]);
        IReadOnlyList<string> inShared;
        int entries;
        try
        {
            (inShared, entries) = SocketWalk.Walk(roots, mounts: table, git: git, secrets: secrets, cancellationToken: cancellationToken);
        }
        catch (SandboxStartException refused) when (refused.Socket is { NameUnusable: true } file)
        {
            throw new SandboxStartException(refused.Reason, refused) { Socket = file with { Name = InProject(file.Name, roots, resolved.WorkingDirectory) } };
        }

        long milliseconds = (long)Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        SharedFoldersWalked(logger, entries, milliseconds);
        IReadOnlyList<string> walked = HostSockets.CoversOf(mounts, inShared);
        List<string> covers = [.. named.Concat(walked).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)];
        counts.Covered = covers.Count;
        if (covers.Count > HostSockets.MostCovers)
        {
            // Issue #31: socket files in the project are the ones the user can delete, so one of those is the example.
            string example = inShared.Where(path => HostSockets.SeenAt(mounts, path).Count > 0)
                .Select(path => InProject(path, roots, resolved.WorkingDirectory))
                .OrderBy(path => path.StartsWith('/')).ThenBy(path => path, StringComparer.Ordinal)
                .FirstOrDefault(covers[0]);
            HostSocketAtFault fault = new(example) { TooMany = covers.Count, Most = HostSockets.MostCovers };
            throw new SandboxStartException(SandboxReasons.HostSocketUnsafe) { Socket = fault };
        }

        return (covers, mounts);
    }

    /// <summary>
    /// The places of the sockets the host lists. When one cannot be placed, the host is listed again from nothing, at most
    /// <see cref="MostListings"/> times: a program that ends removes its socket's name before it closes it. A new listing loosens
    /// nothing: it covers or refuses for every socket in it, and a socket missing from it is missing from two dumps, as one taken
    /// to have closed is (<see cref="SocketDumps"/>).
    /// </summary>
    private (IReadOnlyList<string> Named, MountTable Table) Named(IReadOnlyList<string> mounts, SocketCounts counts, CancellationToken cancellationToken)
    {
        for (int listing = 1; ; listing++)
        {
            SocketDumps dumps = new(_sources.Dump, () => (uint)Interlocked.Increment(ref _dumps), cancellationToken);
            IReadOnlyList<DiagSocket> sockets = dumps.Listed();
            (counts.Listed, counts.Listening, counts.Covered) = (sockets.Count, sockets.Count(socket => socket.Listening), 0);

            // The mounts are read after the sockets, each time: a file system mounted since holds none of those listed unseen.
            MountTable table;
            try
            {
                table = MountTable.Parse(_sources.MountInfo(), _sources.MountInfo);
            }
            catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
            {
                throw new SandboxStartException(SandboxReasons.HostSocketUnsafe, failure);
            }

            IHostFiles files = _sources.Files(table);
            IReadOnlySet<HostDevice> devices = HostSockets.VisibleDevices(mounts, table, files);
            IProcessTable processes = _sources.Processes(cancellationToken);
            try
            {
                return (HostSockets.Covers(mounts, sockets, devices, files, dumps.StillListed, processes, counts), table);
            }
            catch (SandboxStartException) when (listing < MostListings)
            {
                // Listed again.
            }
            catch (SandboxStartException refused)
            {
                // Issue #31: who holds the socket is looked up here alone, once, as every process is read for it. A stop ends it.
                throw HostSockets.Naming(refused, counts.Refused, processes);
            }
        }
    }

    /// <summary>Where a command with <paramref name="mounts"/> sees each of <paramref name="found"/>, laid over with an empty file at every place; and how many of the files it sees at all.</summary>
    internal static (IReadOnlyList<SandboxFile> Places, int Files) Hidden(IEnumerable<string> found, IReadOnlyList<string> mounts)
    {
        List<SandboxFile> places = [.. found.SelectMany(file => HostSockets.SeenAt(mounts, file).Select(place => new SandboxFile(place, string.Empty) { Over = file }))];
        return (places, places.Select(place => place.Over).Distinct(StringComparer.Ordinal).Count());
    }

    /// <summary>Looks for the files to hide in the main work tree too, which only the rest of the system shows the command: its sockets were placed with every other's.</summary>
    private static void LookIn(string main, SecretFileSearch secrets, CancellationToken cancellationToken)
    {
        try
        {
            SocketWalk.Walk([main], secrets: secrets, cancellationToken: cancellationToken);
        }
        catch (SandboxStartException refused) when (refused.Reason == SandboxReasons.HostSocketUnsafe)
        {
            // A folder there couldn't be looked in, so what it holds isn't known.
            throw new SandboxStartException(SandboxReasons.SecretFilesUnlisted, refused);
        }
    }

    private static readonly string[] KeptInGitFolder = ["modules", "worktrees", "logs"];

    /// <summary>
    /// ADR 0081: where a git folder shown read-only outside the working folder keeps other repositories, which are walked for
    /// their settings and reflogs: a worktree thread's main repository has its submodules in <c>modules</c>, and its worktrees, with
    /// the submodules made in them, in <c>worktrees</c>; and its own <c>logs</c>. Only a real folder the command is shown.
    /// </summary>
    private static List<string> KeptOutside(SandboxPolicy resolved, IReadOnlyList<string> mounts) =>
        [.. resolved.ReadOnlyInside.Where(folder => !BwrapArguments.IsInside(folder, resolved.WorkingDirectory))
            .SelectMany(folder => KeptInGitFolder.Select(name => Path.Combine(folder, name)))
            .Where(folder => new DirectoryInfo(folder) is { Exists: true, LinkTarget: null } && HostSockets.SeenAt(mounts, folder).Contains(folder, StringComparer.Ordinal))];

    /// <summary>
    /// The folders walked for sockets: each a command may write and shares with the host, and the rest of the work tree it is
    /// shown read-only around the working folder (infosec F-3, F-5); the outermost of each nest only.
    /// </summary>
    internal static IReadOnlyList<string> WalkRoots(IReadOnlyList<string> mounts, IReadOnlyList<string> readOnlyAround)
    {
        List<string> roots = [.. HostSockets.WritableShared(mounts), .. readOnlyAround];
        return [.. roots.Distinct(StringComparer.Ordinal)
            .Where(root => !roots.Any(other => !string.Equals(other, root, StringComparison.Ordinal) && BwrapArguments.IsInside(root, other)))
            .Order(StringComparer.Ordinal)];
    }

    /// <summary>
    /// A walked file's path as the user is told it (issue #31): from the walked folder that holds the working folder, which is
    /// the project's; whole for a file anywhere else (a main repository's own <c>modules</c>), so it cannot pass for one there.
    /// </summary>
    internal static string InProject(string path, IReadOnlyList<string> roots, string working) =>
        roots.FirstOrDefault(root => BwrapArguments.IsInside(working, root)) is string project && BwrapArguments.IsInside(path, project)
            ? path[project.TrimEnd('/').Length..].TrimStart('/')
            : path;

    /// <summary>The folder, as the host reaches it, has an entry.</summary>
    private static bool HoldsEntries(string folder)
    {
        try
        {
            return FolderPaths.Resolved(folder) is string resolved && Directory.Exists(resolved) && Directory.EnumerateFileSystemEntries(resolved).Any();
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>The file, as the host reaches it, is not empty.</summary>
    private static bool HoldsContent(string file)
    {
        try
        {
            return FolderPaths.Resolved(file) is string resolved && File.Exists(resolved) && new FileInfo(resolved).Length > 0;
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>
    /// ADR 0059, point 4: PATH gains the toolchain folders' program folders ahead of the fixed one, and the tool variables
    /// are added. Nothing changes when no folder is bound.
    /// </summary>
    internal static SandboxPolicy WithToolchains(SandboxPolicy policy, ToolchainPlan toolchains)
    {
        if (toolchains.Binds.Count == 0)
        {
            return policy;
        }

        Dictionary<string, string> environment = new(policy.Environment, StringComparer.Ordinal);
        foreach ((string name, string value) in toolchains.Environment)
        {
            environment[name] = value;
        }

        if (toolchains.SearchPath.Count > 0)
        {
            string fixedPath = environment.TryGetValue("PATH", out string? path) ? path : CommandPlatforms.Linux.SearchPath;
            environment["PATH"] = string.Join(':', toolchains.SearchPath.Distinct(StringComparer.Ordinal).Append(fixedPath));
        }

        return policy with { Environment = environment };
    }

    private BwrapProcess Started(
        ComposedRun run, SafeFileHandle filter, SafeFileHandle nothing, List<SafeFileHandle> files, List<SafeFileHandle> masks, ScopeWrapper? scoped, IReadOnlyList<string> emptied,
        KeptTemporary? kept, int secretFiles, int worktrees)
    {
        SandboxInit init;
        try
        {
            init = new SandboxInit { Awaited = FirstProcessAwaited, Named = FirstProcessNamed, Held = FirstProcessHeld };
        }
        catch (IOException failure)
        {
            throw new SandboxStartException(SandboxReasons.StartFailed, failure);
        }

        ProcessStartInfo info = new(scoped?.Program ?? BwrapPath)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardInputHandle = nothing,
            WorkingDirectory = "/",
            KillOnParentExit = true,
            InheritedHandles = [filter, .. files, .. masks, .. init.Inherited],
        };
        if (scoped is not null)
        {
            // The wrapper's own arguments, then bwrap's path: ScopedExec execs it with what follows, the descriptors kept.
            foreach (string argument in scoped.LeadingArguments.Append(ScopedExec.Mark).Append(BwrapPath))
            {
                info.ArgumentList.Add(argument);
            }
        }

        foreach (string argument in init.Arguments.Concat(run.Arguments))
        {
            info.ArgumentList.Add(argument);
        }

        // bwrap needs nothing of Saffron's environment, and the command gets only the policy's (--clearenv, --setenv). The
        // scoped mode is given only where the runtime is, and execs bwrap with none.
        info.Environment.Clear();
        foreach ((string name, string value) in scoped?.Environment ?? new Dictionary<string, string>())
        {
            info.Environment[name] = value;
        }

        Process process = new() { StartInfo = info };
        try
        {
            process.Start();
        }
        catch (Exception failure) when (failure is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            process.Dispose();
            init.Dispose();
            throw new SandboxStartException(SandboxReasons.BwrapMissing, failure);
        }

        init.Started(process.Id);
        return new BwrapProcess(this, process, init, PlacesThatMayGo(run.Mounts, run.Policy.Files, emptied), run.Mounts.Held)
        {
            Kept = run.Mounts.Temporary is string folder && kept is not null ? (kept, [folder, BwrapArguments.Temporary]) : null,
            SecretFilesHidden = secretFiles,
            WorktreesHidden = worktrees,
            HidesReflogs = emptied.Count > 0 || run.Policy.Files.Any(file => file.Bytes is { IsEmpty: true }),
        };
    }

    /// <summary>
    /// Where bwrap may stop because something Saffron saw has gone since (issue #63): each covered socket, and each folder pinned above one, which
    /// may go with it. Each credential file and key store laid over, with the folders above it. And each git folder, with the
    /// folders above it, each host file laid over (<paramref name="files"/>: settings, reflogs) and each <c>logs</c> folder shown empty
    /// (<paramref name="emptied"/>) (ADR 0081): one removed or replaced since is looked for again.
    /// </summary>
    internal static IReadOnlyList<string> PlacesThatMayGo(ToolchainMounts mounts, IReadOnlyList<SandboxFile> files, IReadOnlyList<string> emptied)
    {
        IEnumerable<string> masks = mounts.MaskedFolders.Except(emptied, StringComparer.Ordinal).Concat(mounts.MaskedFiles.Select(mask => mask.Path));
        return [.. mounts.CoveredSockets.Select(cover => cover.Path), .. mounts.GitFolders, .. mounts.Pinned, .. masks,
            .. files.SelectMany(file => file.Over is string over ? new[] { file.Path, over } : [file.Path]).Where(path => !path.StartsWith(OwnRun, StringComparison.Ordinal)), .. emptied];
    }

    /// <summary>How every line <see cref="ScopedExec"/> writes begins.</summary>
    internal const string ScopedExecLine = "saffron: scoped exec: ";

    public string? ReasonFor(string controlText)
    {
        ArgumentNullException.ThrowIfNull(controlText);
        foreach (string line in controlText.Split('\n'))
        {
            // Feature 0025: the forwarder's own line (it exits 126 with it): the shell never started.
            if (line.StartsWith(RegistryForward.Line, StringComparison.Ordinal))
            {
                return SandboxReasons.StartFailed;
            }

            // Infosec R2-2: the scoped mode's own line (it exits 126): the network run was never started scoped.
            if (line.StartsWith(ScopedExecLine, StringComparison.Ordinal))
            {
                return SandboxReasons.ScopeUnavailable;
            }

            if (!line.StartsWith("bwrap: ", StringComparison.Ordinal))
            {
                continue;
            }

            // bwrap's own messages: the user namespace could not be made, an option this bwrap does not know, anything else.
            // A namespace without its privileges fails at the uid map or, with the uid map allowed, at the network
            // namespace's loopback: Ubuntu 24.04's AppArmor restriction on a bwrap no profile names (CI run 47000338274).
            if (line.Contains("namespace", StringComparison.OrdinalIgnoreCase) || line.Contains("uid map", StringComparison.Ordinal)
                || line.StartsWith("bwrap: loopback: ", StringComparison.Ordinal))
            {
                return SandboxReasons.NamespacesOff;
            }

            return line.Contains("Unknown option", StringComparison.Ordinal) ? SandboxReasons.BwrapTooOld : SandboxReasons.StartFailed;
        }

        return null;
    }

    /// <summary>
    /// Feature 0025, AC-6: a run under <paramref name="policy"/> can reach registries when this process has a forwarder whose files
    /// are all there, none lies in a folder a command may write (the run's working folder, as given and resolved, or another the
    /// toolchain request names; as the scoped mode, <c>scope_wrapper_writable</c>), and none is, holds or lies in a folder no
    /// command may see (the deny list, the key stores, Saffron's data folders, a runtime's own folder). A policy that cannot be
    /// resolved is left to <see cref="Start"/>, which refuses it with its own reason.
    /// </summary>
    public string? RegistryRefusal(SandboxPolicy policy)
    {
        ArgumentNullException.ThrowIfNull(policy);
        if (_forwarder is null || !File.Exists(_forwarder.Program) || !_forwarder.Shown.All(path => File.Exists(path) || Directory.Exists(path)))
        {
            return RegistryRefusals.ForwarderMissing;
        }

        SandboxPolicy resolved;
        try
        {
            resolved = Resolve(policy, AccountHomeDirectory);
        }
        catch (SandboxStartException)
        {
            return null;
        }

        if (_forwarder.LoadsFromAny([resolved.WorkingDirectory, policy.WorkingDirectory, .. policy.Toolchains?.WritableFolders ?? []]))
        {
            return RegistryRefusals.ForwarderWritable;
        }

        List<string> homes = ToolchainFolders.HomesOf(policy, AccountHomeDirectory);
        List<string> never = [.. ToolchainFolders.AllForms(ToolchainFolders.NeverShown(homes, ToolchainFolders.RuntimeFoldersOf(policy))
            .Concat(ToolchainFolders.MaskedIn(homes))
            .Concat(ToolchainFolders.SaffronData(homes, ToolchainFolders.DataDirectoryOf(policy))))];
        return _forwarder.Shown.SelectMany(ScopeWrapper.Forms).Any(shown => never.Any(folder => BwrapArguments.IsInside(shown, folder) || BwrapArguments.IsInside(folder, shown)))
            ? RegistryRefusals.ForwarderDenied
            : null;
    }

    public ToolchainRefusal? CheckToolchain(string folder, ToolchainRequest around) => ToolchainFolders.Check(folder, around, AccountHomeDirectory);

    public IReadOnlyList<string> NeverShownAround(string homeDirectory, IReadOnlyList<string> runtimeFolders)
    {
        ArgumentException.ThrowIfNullOrEmpty(homeDirectory);
        ArgumentNullException.ThrowIfNull(runtimeFolders);
        return [.. ToolchainFolders.NeverShown(ToolchainFolders.Homes(homeDirectory, AccountHomeDirectory), runtimeFolders)];
    }

    public IReadOnlyList<string> NotInsideAround(string homeDirectory)
    {
        ArgumentException.ThrowIfNullOrEmpty(homeDirectory);
        return [.. ToolchainFolders.MaskedIn(ToolchainFolders.Homes(homeDirectory, AccountHomeDirectory))];
    }

    /// <summary>The account's home folder from the password file, when there is one: the head denies the runtime's login there too (infosec F-7).</summary>
    public static string? AccountHome => AccountHomeFolder.Value;

    /// <summary>
    /// The policy as bwrap is to mount it (feature 0006, section 3.2; infosec F-1, F-2; review M1). The working folder and
    /// the hidden folders are resolved through their links: they are Saffron's or the user's, never a command's. A read-only
    /// entry inside the working folder is a command's to change, so it is never followed: each step below the working folder
    /// must not be a link, the step just below it must exist, and that step is what is bound read-only, so a command can
    /// neither rename a parent away nor make the folder later. Anything else is <see cref="SandboxReasons.ProtectedPathUnsafe"/>.
    /// A read-only entry outside the working folder is resolved by its parent and must not itself be a link; one missing is
    /// left out (no command can write there). The account's own home folder is hidden as well as the policy's. A folder shown
    /// around the working folder (the rest of a work tree) is left out when <see cref="NeverAround"/> says so, whatever policy
    /// Core built; then every read-only entry outside the working folder is left out too.
    /// </summary>
    internal static SandboxPolicy Resolve(SandboxPolicy policy, string? accountHome)
    {
        string work = FolderPaths.Resolved(policy.WorkingDirectory) is string resolved && Directory.Exists(resolved)
            ? resolved
            : throw new SandboxStartException(SandboxReasons.StartFailed);
        List<string> readOnly = [];
        foreach (string entry in policy.ReadOnlyInside)
        {
            if ((Relative(entry, policy.WorkingDirectory) ?? Relative(entry, work)) is string inside)
            {
                if (inside.Length > 0)
                {
                    readOnly.Add(Guarded(work, inside));
                }
            }
            else if (Outside(entry) is string outside)
            {
                readOnly.Add(outside);
            }
        }

        IEnumerable<string> hiddenNames = [.. policy.Hidden, .. accountHome is null ? [] : new[] { accountHome }, .. SystemFolders];
        List<string> hidden = [.. hiddenNames.Select(FolderPaths.Resolved).OfType<string>().Where(Directory.Exists).Distinct(StringComparer.Ordinal)];
        List<string> shownAround = [.. policy.ReadOnlyAround.Select(FolderPaths.Resolved).OfType<string>().Where(folder => Directory.Exists(folder) && BwrapArguments.IsInside(work, folder))];
        List<string> around = [.. shownAround.Where(folder => !NeverAround(folder, policy, hidden, accountHome))];
        if (around.Count < shownAround.Count)
        {
            // The work tree is not shown, nor is anything of it outside the working folder: its git folder (history, config) above all.
            readOnly = [.. readOnly.Where(entry => BwrapArguments.IsInside(entry, work))];
        }

        List<SandboxFile> files = [.. policy.Files.Select(file => Laid(file, work, readOnly)).OfType<SandboxFile>()];
        return policy with { WorkingDirectory = work, ReadOnlyInside = [.. readOnly.Distinct(StringComparer.Ordinal)], Hidden = hidden, ReadOnlyAround = around, Files = files };
    }

    /// <summary>
    /// The rest of a work tree, <paramref name="folder"/>, may not be shown: it is or holds a hidden folder or one of Saffron's
    /// data folders; or it is, holds or sits inside a folder never shown (the deny list, Saffron's own folder in a home
    /// folder, a runtime's own folder), by any path that folder is known by, links followed; or it is or sits inside a masked
    /// one (a key store, a credential folder: <see cref="ToolchainFolders.MaskedInHome"/>), which it may hold.
    /// </summary>
    private static bool NeverAround(string folder, SandboxPolicy policy, IReadOnlyList<string> hidden, string? accountHome)
    {
        List<string> homes = ToolchainFolders.HomesOf(policy, accountHome);
        IEnumerable<string> held = hidden.Concat(ToolchainFolders.AllForms(ToolchainFolders.SaffronData(homes, ToolchainFolders.DataDirectoryOf(policy))));
        return held.Any(each => BwrapArguments.IsInside(each, folder))
            || ToolchainFolders.AllForms(ToolchainFolders.NeverShown(homes, ToolchainFolders.RuntimeFoldersOf(policy)))
                .Any(each => BwrapArguments.IsInside(each, folder) || BwrapArguments.IsInside(folder, each))
            || ToolchainFolders.AllForms(ToolchainFolders.MaskedIn(homes)).Any(each => BwrapArguments.IsInside(folder, each));
    }

    /// <summary>
    /// Folders hidden from every command where they exist, as the home folder is (R-054 option (b)): other drives and
    /// mounted media, and served data. A working folder inside one is still bound inside it.
    /// </summary>
    internal static IReadOnlyList<string> SystemFolders { get; } = ["/mnt", "/media", "/srv"];

    /// <summary>The run folder the sandbox makes empty for itself: a file of Saffron's laid there is not the host's.</summary>
    private const string OwnRun = "/run/";

    /// <summary>
    /// Where a policy's file is laid (R-054 b, issue #2). One in the sandbox's own <c>/run</c> as it is. A host file by the
    /// path the kernel reaches, links followed (they are the user's, outside the working folder): left out when it is not a
    /// regular file there; one in the working folder, which a command could change, is <see cref="SandboxReasons.ProtectedPathUnsafe"/>,
    /// unless it is in a folder bound read-only there (a My checkout's own <c>.git/config</c>).
    /// </summary>
    private static SandboxFile? Laid(SandboxFile file, string work, IReadOnlyList<string> readOnly)
    {
        if (file.Path.StartsWith(OwnRun, StringComparison.Ordinal))
        {
            return file.Path.Split('/').Any(step => step is "." or "..") ? throw new SandboxStartException(SandboxReasons.StartFailed) : file;
        }

        if (FolderPaths.Resolved(file.Path) is not string resolved || !File.Exists(resolved) || new FileInfo(resolved).LinkTarget is not null)
        {
            return null;
        }

        return BwrapArguments.IsInside(resolved, work) && !readOnly.Any(folder => BwrapArguments.IsInside(resolved, folder)) ? throw new SandboxStartException(SandboxReasons.ProtectedPathUnsafe) : file with { Path = resolved };
    }

    /// <summary>The path of <paramref name="entry"/> below <paramref name="folder"/> ("" for the folder itself), or null when it is not inside it.</summary>
    private static string? Relative(string entry, string folder)
    {
        string trimmed = Path.TrimEndingDirectorySeparator(folder);
        string path = Path.TrimEndingDirectorySeparator(entry);
        return string.Equals(path, trimmed, StringComparison.Ordinal) ? string.Empty
            : path.StartsWith(trimmed + "/", StringComparison.Ordinal) ? path[(trimmed.Length + 1)..]
            : null;
    }

    /// <summary>Walks <paramref name="inside"/> down from <paramref name="work"/> without following a link; returns the top step to bind.</summary>
    private static string Guarded(string work, string inside)
    {
        string[] steps = inside.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (steps.Length == 0 || steps.Any(step => step is "." or ".."))
        {
            throw new SandboxStartException(SandboxReasons.ProtectedPathUnsafe);
        }

        string top = Path.Combine(work, steps[0]);
        string path = work;
        for (int index = 0; index < steps.Length; index++)
        {
            path = Path.Combine(path, steps[index]);
            FileSystemInfo info = new FileInfo(path);
            if (!info.Exists)
            {
                info = new DirectoryInfo(path);
            }

            if (info.LinkTarget is not null)
            {
                throw new SandboxStartException(SandboxReasons.ProtectedPathUnsafe);
            }

            if (!info.Exists)
            {
                // The top step must be there to be bound; below it, a missing step is covered by the top's bind.
                if (index == 0)
                {
                    throw new SandboxStartException(SandboxReasons.ProtectedPathUnsafe);
                }

                break;
            }
        }

        return top;
    }

    /// <summary>An entry outside the working folder: its parent resolved, the entry itself not a link; null when it is not there.</summary>
    private static string? Outside(string entry)
    {
        string trimmed = Path.TrimEndingDirectorySeparator(entry);
        if (Path.GetDirectoryName(trimmed) is not string parent || FolderPaths.Resolved(parent) is not string resolvedParent)
        {
            return null;
        }

        string path = Path.Combine(resolvedParent, Path.GetFileName(trimmed));
        FileSystemInfo info = File.Exists(path) ? new FileInfo(path) : new DirectoryInfo(path);
        if (info.LinkTarget is not null)
        {
            throw new SandboxStartException(SandboxReasons.ProtectedPathUnsafe);
        }

        return info.Exists ? path : null;
    }

    /// <summary>
    /// The account's home folder from the password file, when it is not the one the policy hides already (infosec F-7: the
    /// app may have been started with another <c>HOME</c>). Read once.
    /// </summary>
    private static readonly Lazy<string?> AccountHomeFolder = new(ReadAccountHome);

    private static string? ReadAccountHome()
    {
        try
        {
            string user = geteuid().ToString(CultureInfo.InvariantCulture);
            foreach (string line in File.ReadLines("/etc/passwd"))
            {
                string[] fields = line.Split(':');
                if (fields.Length >= 7 && fields[2] == user && fields[5].StartsWith('/') && fields[5] != "/")
                {
                    return fields[5];
                }
            }
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            // An account from a directory service only: the policy's home is still hidden.
        }

        return null;
    }

    [LibraryImport("libc", EntryPoint = "geteuid")]
    private static partial uint geteuid();

    private static Version? BwrapVersion()
    {
        try
        {
            ProcessStartInfo info = new(BwrapPath) { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true, WorkingDirectory = "/" };
            info.ArgumentList.Add("--version");
            info.Environment.Clear();
            using Process process = Process.Start(info)!;
            string text = process.StandardOutput.ReadToEnd();
            if (!process.WaitForExit(VersionWait))
            {
                process.Kill();
                return null;
            }

            // "bubblewrap 0.11.1"
            string[] words = text.Trim().Split(' ');
            return words.Length == 2 && Version.TryParse(words[1], out Version? version) ? version : null;
        }
        catch (Exception failure) when (failure is System.ComponentModel.Win32Exception or InvalidOperationException or IOException)
        {
            return null;
        }
    }

    private static long? ReadNumber(string path)
    {
        try
        {
            return long.TryParse(File.ReadAllText(path).Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out long value) ? value : null;
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private string Logged(string reason)
    {
        Unavailable(logger, reason);
        return reason;
    }

    [LoggerMessage(EventId = 7000, Level = LogLevel.Warning, Message = "Command sandbox unavailable: {Reason}")]
    private static partial void Unavailable(ILogger logger, string reason);

    // The count only: never a path (ADR 0059; the settings say which, and why).
    [LoggerMessage(EventId = 7001, Level = LogLevel.Warning, Message = "Toolchain folders left out of a command by the deny list: {Count}")]
    private static partial void ToolchainsRefused(ILogger logger, int count);

    // The count only, never a path: a denied entry in home that links out of it is laid over at its target, which other
    // programs may use too (an empty folder over a system one), so a command that breaks can be traced to this.
    [LoggerMessage(EventId = 7002, Level = LogLevel.Information, Message = "Denied or masked targets laid over outside the hidden folders: {Count}")]
    private static partial void TargetsLaidOverOutside(ILogger logger, int count);

    // ADR 0067, point 2: the count only, never a path.
    [LoggerMessage(EventId = 7004, Level = LogLevel.Debug, Message = "Shared folders walked for sockets: {Entries} entries in {Milliseconds} ms")]
    private static partial void SharedFoldersWalked(ILogger logger, int entries, long milliseconds);

    // ADR 0081: the counts only, never a path.
    [LoggerMessage(EventId = 7005, Level = LogLevel.Debug, Message = "Git folders bound read-only in a command: {Count}; settings files laid over: {Settings}; reflogs laid over: {Reflogs}; reflog folders shown empty: {Emptied}")]
    private static partial void GitFoldersFound(ILogger logger, int count, int settings, int reflogs, int emptied);

    // Issue #31: how often it happens, for the user's own log: the code and counts only, never a path or a program.
    [LoggerMessage(EventId = 7007, Level = LogLevel.Warning, Message = "Command refused over the host's sockets: {Reason}; {Seen} listed, {Listening} listening, {Covered} placed to cover")]
    private static partial void SocketsRefused(ILogger logger, string reason, int seen, int listening, int covered);

    private void Told(LeftOver left)
    {
        if (left == LeftOver.Something)
        {
            SomethingLeft(logger, (long)LeftoversWait.TotalMilliseconds);
        }
        else if (left == LeftOver.NotKnown)
        {
            NotKnownToHaveEnded(logger);
        }

        AllEnded?.Invoke(left == LeftOver.Nothing);
    }

    // Issue #91: no path and no program. Where the kernel has no pidfd, or bwrap failed before it had made a process.
    [LoggerMessage(EventId = 7008, Level = LogLevel.Debug, Message = "Not known whether everything a command started has ended")]
    private static partial void NotKnownToHaveEnded(ILogger logger);

    // It was killed, and may still change files in a folder that is let go now.
    [LoggerMessage(EventId = 7009, Level = LogLevel.Warning, Message = "Something a command started has not ended {Milliseconds} ms after it was killed")]
    private static partial void SomethingLeft(ILogger logger, long milliseconds);

    private void NotLooked() => NotLookedInTime(logger, (long)LookWait.TotalMilliseconds);

    // Killed all the same: its first process may wait for ever, or run the program alone, in the sandbox.
    [LoggerMessage(EventId = 7010, Level = LogLevel.Warning, Message = "A command was stopped before its first process was held, after {Milliseconds} ms")]
    private static partial void NotLookedInTime(ILogger logger, long milliseconds);

    [LoggerMessage(EventId = 7003, Level = LogLevel.Debug, Message = "Host sockets laid over in a command: {Count}")]
    private static partial void SocketsCovered(ILogger logger, int count);

    /// <summary>
    /// Issue #63: the covered socket whose place bwrap says it could not mount on. bwrap dies at its first failure, before its
    /// program: "Can't mkdir parents for", "Can't create file at" or "Can't bind mount ... on /newroot", and the place; or
    /// "Can't find source path", and a folder pinned above it. A folder mounted from a descriptor (<paramref name="held"/>, ADR 0081) is
    /// named there by the descriptor.
    /// </summary>
    internal static string? CoverIn(string controlText, IReadOnlyList<string> covered, IReadOnlyDictionary<string, int>? held = null) =>
        controlText.Split('\n').FirstOrDefault(line => line.StartsWith("bwrap: ", StringComparison.Ordinal)) is string said && said.StartsWith("bwrap: Can't ", StringComparison.Ordinal)
            ? covered.FirstOrDefault(path => said.Contains(' ' + path + ": ", StringComparison.Ordinal) || said.Contains(" on /newroot" + path + ": ", StringComparison.Ordinal)
                || (held is not null && held.TryGetValue(path, out int descriptor) && said.Contains(string.Create(CultureInfo.InvariantCulture, $" /proc/self/fd/{descriptor}: "), StringComparison.Ordinal)))
            : null;

    private sealed class BwrapProcess(LinuxCommandSandbox sandbox, Process process, SandboxInit init, IReadOnlyList<string> covered, IReadOnlyDictionary<string, int> held) : ISandboxProcess
    {
        private bool _isToldOfNoLook;

        /// <summary>Feature 0055, AC-15: the thread's kept <c>/tmp</c> this start was given, and the two names bwrap has for it.</summary>
        public (KeptTemporary Temporary, IReadOnlyList<string> Places)? Kept { get; init; }

        public string? StoppedAtCover(string controlText)
        {
            if (Kept is not { } kept || CoverIn(controlText, kept.Places) is not string place)
            {
                return CoverIn(controlText, covered, held);
            }

            // Another folder takes its place, and the command starts again.
            kept.Temporary.Spoiled();
            return place;
        }

        public bool HidesReflogs { get; init; }

        public int SecretFilesHidden { get; init; }

        public int WorktreesHidden { get; init; }

        public Stream Output => process.StandardOutput.BaseStream;

        public Stream Control => process.StandardError.BaseStream;

        public async Task<int> WaitForExitAsync(CancellationToken cancellationToken)
        {
            await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
            return process.ExitCode;
        }

        public void Kill()
        {
            _ = KillAsync();
            sandbox.EndAsked?.Invoke();
        }

        /// <summary>
        /// Everything of the sandbox first, then bwrap. Killed before it has named its first process, bwrap would leave that one waiting for a word from it for
        /// ever; killed before Saffron holds it, with nobody's death to die with (it asks for that only once its program is let go), known to nobody, and
        /// let go when the pipe that holds it back closes. So bwrap lives until Saffron has looked, which is when that process is killed too; nothing of
        /// the command runs meanwhile. The limit is for a bwrap that hangs; past it the command can still go on alone.
        /// </summary>
        private async Task KillAsync()
        {
            init.Kill();
            if (!await init.LookedAsync(sandbox.LookWait).ConfigureAwait(false) && !Interlocked.Exchange(ref _isToldOfNoLook, true))
            {
                sandbox.NotLooked();
            }

            try
            {
                // SIGKILL to bwrap alone: its child, started with --die-with-parent, dies with it, and as the pid namespace's
                // init takes every process of the command with it (S10 P3). Not the whole tree: walking every process on
                // the machine to find bwrap's costs far more than a command's start (C-6).
                process.Kill();
            }
            catch (InvalidOperationException)
            {
                // Already gone.
            }

            sandbox.BwrapKilled?.Invoke();
        }

        /// <summary>
        /// Issue #91: over only when everything the command started has ended, however it ended, so that nothing of it changes a file once the
        /// folder is let go, and no change of it is taken for somebody else's.
        /// </summary>
        public async ValueTask DisposeAsync()
        {
            await KillAsync().ConfigureAwait(false);
            LeftOver left = await init.EndedAsync(sandbox.LeftoversWait, sandbox.LeftBehind).ConfigureAwait(false);
            Kept?.Temporary.Left(left);
            sandbox.Told(left);
            init.Dispose();
            process.Dispose();
        }
    }
}

/// <summary>A run before the host is looked at: the policy resolved, the toolchain folders planned, and every mask.</summary>
internal sealed record PlannedRun(SandboxPolicy Policy, ToolchainPlan Toolchains, List<string> MaskedFolders, List<string> MaskedFiles, int OutsideHidden)
{
    /// <summary>Those of <paramref name="MaskedFolders"/> that a command can't write to either: other worktrees of the repository.</summary>
    public IReadOnlyList<string> ReadOnlyMasks { get; init; } = [];
}

/// <summary>What the look at the host adds to a run: the sockets to cover, the git folders held, those above them, and the reflog folders shown empty.</summary>
internal sealed record HostFindings(
    IReadOnlyList<string> Sockets, IReadOnlyList<string> Above, IReadOnlyList<string> GitFolders, IReadOnlyList<string> Emptied, IReadOnlyDictionary<string, int> Held);

/// <summary>The descriptors a run's bwrap is given: the filter, one for each of the policy's files, and one for each masked file and then each covered socket.</summary>
internal sealed record RunDescriptors(int Filter, IReadOnlyList<int> Files, IReadOnlyList<int> Masks);

/// <summary>A run as bwrap is told of it.</summary>
internal sealed record ComposedRun(SandboxPolicy Policy, ToolchainMounts Mounts, IReadOnlyList<string> Arguments);
