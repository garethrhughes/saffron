using System.Globalization;

namespace Saffron.Core.Commands;

/// <summary>
/// What one command may see and do (proposal 0002, section 4; feature 0006, section 3). Core builds one per call from
/// the thread's folder; the sandbox turns it into its own arguments and adds nothing to it but its fixed parts (a
/// read-only root, private temporary folders (empty but for <see cref="Temporary"/>), no network unless <see cref="Network"/>, the syscall filter) and, for the toolchain folders
/// the deny list allows, their read-only binds, PATH entries and tool variables (ADR 0059), and what belongs to the platform and the run
/// (<see cref="CommandPolicy.ForRun"/>).
/// </summary>
/// <param name="WorkingDirectory">Absolute. The one folder the command may write, and the folder it starts in.</param>
/// <param name="ReadOnlyInside">Absolute folders made visible read-only after the working folder: a repository's git dir, its common dir, a tree hooks folder. Each one that does not exist is left out.</param>
/// <param name="Hidden">Absolute folders replaced by an empty one before the working folder is bound: the home folder and Saffron's data folder.</param>
/// <param name="Environment">The command's environment, but for what the sandbox adds. Nothing of Saffron's own environment is added.</param>
public sealed record SandboxPolicy(
    string WorkingDirectory, IReadOnlyList<string> ReadOnlyInside, IReadOnlyList<string> Hidden, IReadOnlyDictionary<string, string> Environment)
{
    /// <summary>
    /// Folders around the working folder shown read-only before it is bound: a project that is a subfolder of its repository
    /// sees the rest of the work tree, so its git does not report every other file as deleted (feature 0006, review M4).
    /// </summary>
    public IReadOnlyList<string> ReadOnlyAround { get; init; } = [];

    /// <summary>
    /// Files laid read-only over their path after every bind (R-054 option (b); issue #2): a host file whose content a command
    /// must not read, shown as <see cref="SandboxFile.Content"/> instead (a worktree's main repository config), or a file of
    /// Saffron's that the sandbox makes in a folder of its own. A host file that is not there is left out.
    /// </summary>
    public IReadOnlyList<SandboxFile> Files { get; init; } = [];

    /// <summary>
    /// Issue #2: what the command's git is to ignore besides the project's own ignore files, as an exclude file's lines; null for nothing. The
    /// sandbox makes the file and says where it is (feature 0054, D-2).
    /// </summary>
    public string? GitExcludes { get; init; }

    /// <summary>
    /// The toolchain folders from the user's own settings, bound read-only where the sandbox's deny list allows (ADR 0059);
    /// null for none. Never from a project's file.
    /// </summary>
    public ToolchainRequest? Toolchains { get; init; }

    /// <summary>
    /// The provider runtimes' own folders (their login and credentials): never shown to a command, whether or not toolchain
    /// folders are listed. The sandbox lays them over where a shown folder holds them and never shows a work tree around one.
    /// </summary>
    public IReadOnlyList<string> RuntimeFolders { get; init; } = [];

    /// <summary>Saffron's data folder, whose own and other channels' folders no shown folder may be or hold; null when unknown.</summary>
    public string? DataDirectory { get; init; }

    /// <summary>
    /// Feature 0024 (ADR 0068, point 1): this one run, which the user allowed with the network, shares the host's network.
    /// Every mount, mask, socket cover and the filter are as for any other run. Never set but by the user's answer.
    /// </summary>
    public bool Network { get; init; }

    /// <summary>
    /// Feature 0025, AC-1 (ADR 0068, point 4): the registry list from the user's own settings, empty when registry access is off.
    /// Never from a project's file. A run with entries, and without <see cref="Network"/>, gets its own proxy (<see cref="RegistrySocket"/>).
    /// </summary>
    public IReadOnlyList<string> Registries { get; init; } = [];

    /// <summary>
    /// Feature 0046, AC-6a: the hosts a network command names, when the checker let it run: its own proxy reaches them too, for this run alone. Never logged or added to
    /// the user's list.
    /// </summary>
    public IReadOnlyList<string> NamedHosts { get; init; } = [];

    /// <summary>
    /// Feature 0056, AC-20a: who allowed <see cref="NamedHosts"/>. Set with them, and with both limits or neither, by <see cref="CommandPolicy.ReachingNamedHosts"/> alone; the
    /// command runner refuses a run with any of them set another way.
    /// </summary>
    public NamedHostsAllowedBy? AllowedBy { get; init; }

    /// <summary>
    /// Feature 0056, AC-20a: how many bytes the command may send to each of <see cref="NamedHosts"/> that isn't on the user's list; past it the site is closed to it. Null for no limit. See
    /// <see cref="AllowedBy"/>.
    /// </summary>
    public long? MostSentToNamedSite { get; init; }

    /// <summary>
    /// Feature 0056, AC-20a: which files the command is shown empty and read-only, wherever they are in a folder it is shown of its work tree; what it writes to one doesn't reach the
    /// file. Null shows them all. See <see cref="AllowedBy"/>. When they can't be found, nothing starts
    /// (<see cref="SandboxReasons.SecretFilesUnlisted"/>, <see cref="SandboxReasons.TooManySecretFiles"/>).
    /// </summary>
    public SecretFiles? SecretFiles { get; init; }

    /// <summary>What <see cref="SecretFiles"/> found committed, each its path on the host: shown as it is. Set only by the command runner, for each command anew.</summary>
    public IReadOnlySet<string>? CommittedFiles { get; internal init; }

    /// <summary>
    /// The other worktrees of the repository that the command starts in (<see cref="ICommandSandbox.WorktreesAround"/>): shown and searched as the working folder is, each compared with its own
    /// last commit. With <see cref="SecretFiles"/>, every other one in a searched folder is shown empty. Set with <see cref="CommittedFiles"/>.
    /// </summary>
    public IReadOnlyList<string> WorktreesShown { get; internal init; } = [];

    /// <summary>Whether the run gets a proxy where it can.</summary>
    internal bool WantsProxy => !Network && (Registries.Count > 0 || NamedHosts.Count > 0);

    /// <summary>
    /// Feature 0025, AC-2 and AC-6: this run's proxy socket on the host, in Saffron's own run folder, which the sandbox shows
    /// read-only at a path of its own and reaches through its forwarder. Set only by the
    /// command runner, with the proxy variables (<see cref="Registry.RegistrySandbox.WithProxy"/>); null for none.
    /// </summary>
    public string? RegistrySocket { get; init; }

    /// <summary>
    /// ADR 0081, point 10: which repositories the thread's own commands made, for a thread in the Scratchpad or in its whole
    /// worktree; null for any other, whose every repository there when a command starts is read-only.
    /// </summary>
    public ThreadRepositories? Repositories { get; init; }

    /// <summary>
    /// Feature 0055, AC-17: the thread's kept temporary folder, for an agent's own command without the network; null, for every other, gives it an empty one. Set in one
    /// place (<c>ThreadEngine.RunCommandAsync</c>).
    /// </summary>
    public ThreadTemporary? Temporary { get; init; }

    /// <summary>One of <see cref="SandboxReasons"/> when no command of the thread may run, for what its repository is; null otherwise.</summary>
    public string? Refusal { get; init; }
}

/// <summary>A linked worktree of a repository.</summary>
/// <param name="Folder">Its folder, resolved.</param>
/// <param name="GitDirectory">Git's record of it, in the repository's git folder.</param>
public sealed record LinkedWorktree(string Folder, string GitDirectory);

/// <summary>Who let a command reach the sites it names (feature 0056, AC-20a).</summary>
public enum NamedHostsAllowedBy
{
    /// <summary>The user: the run has no limits of its own.</summary>
    User,

    /// <summary>The approving agent: at most <see cref="Registry.RegistryLimits.MostSentToNamedSite"/> to each site, and the files that may hold secrets shown empty.</summary>
    ApprovingAgent,
}

/// <summary>
/// ADR 0081, point 10: what one thread's sandbox remembers of the repositories its commands made, so that a later command
/// may change, move and remove them. Kept in memory with the thread: another thread, or the app started again, knows none.
/// Used only while the thread's folder is held.
/// </summary>
public abstract class ThreadRepositories
{
    /// <summary>
    /// A command given this ended, and its folder is still held. Everything it started has ended too, save where the sandbox cannot tell or could not
    /// end it in time (<c>SandboxInit</c>): what is left can then still change something, which protects it from the next command. <paramref name="byItself"/>: it ran to its
    /// own end and its status is known; otherwise nothing it made is remembered, and what was known before is left as it was, to be compared with
    /// what is there as the next command starts.
    /// </summary>
    public abstract void Ended(bool byItself);
}

/// <summary>A file a command sees, read-only, at <paramref name="Path"/> (absolute), holding <paramref name="Content"/>.</summary>
public sealed record SandboxFile(string Path, string Content)
{
    /// <summary>The content in place of <see cref="Content"/>, for a file that need not be UTF-8 text.</summary>
    public ReadOnlyMemory<byte>? Bytes { get; init; }

    /// <summary>
    /// The file of the user's that it is laid over, by its path on the host, which must still be there as the sandbox starts: one that is gone stops the start, before anything is made in its
    /// place in the user's folder, and the host is looked at again. Null for a file that need not be.
    /// </summary>
    public string? Over { get; init; }
}

/// <summary>
/// Runs one program in a sandbox (proposal 0002, section 4; ADR 0038). One implementation per platform, in
/// <c>Saffron.Sandbox</c>, the only place a sandbox's own arguments and syscall rules appear. A platform with none (macOS
/// and Windows while commands are paused there, P-1 and P-2) registers no sandbox, and every command is refused.
/// </summary>
public interface ICommandSandbox
{
    /// <summary>The platform's own values for commands (feature 0054). No default: a new sandbox says its own (D-3).</summary>
    CommandPlatform Platform { get; }

    /// <summary>
    /// What is missing for any command to run here, found without running one: null when nothing is, else one of
    /// <see cref="SandboxReasons"/>. Cheap enough to call once per app session; the self-test runs after it.
    /// </summary>
    string? Unavailable();

    /// <summary>
    /// The self-test's probes (proposal 0002, section 4), a bash script run in this sandbox before the first command of
    /// an app session: it prints <c>saffron-sandbox-ok</c> first, a line starting <c>FAIL:</c> for each probe that did
    /// not hold, and <see cref="CommandRunner.SelfTestEnd"/> last, once every probe was gone through. Its arguments are paths the command must not be able to see (Saffron's database, an entry of the home folder). Written here, beside the sandbox it probes.
    /// </summary>
    string SelfTestScript { get; }

    /// <summary>
    /// Starts <paramref name="program"/> with <paramref name="arguments"/> in a sandbox built from <paramref name="policy"/>.
    /// Standard input is <c>/dev/null</c>. Throws <see cref="SandboxStartException"/> when the sandbox could not be started.
    /// A cancelled <paramref name="cancellationToken"/> stops the look at the host before it, and starts nothing; once started, <see cref="ISandboxProcess.Kill"/> ends it.
    /// </summary>
    ISandboxProcess Start(SandboxPolicy policy, string program, IReadOnlyList<string> arguments, CancellationToken cancellationToken = default);

    /// <summary>
    /// ADR 0068, point 10 (feature 0024, round 2): a run with <see cref="SandboxPolicy.Network"/> cannot connect to abstract
    /// sockets made outside it, or is refused (<see cref="SandboxReasons.ScopeUnavailable"/>, <see cref="SandboxReasons.ScopeWrapperWritable"/>);
    /// it never runs unscoped. False only where the kernel cannot scope them: the run goes on, and the card says they are reachable.
    /// </summary>
    bool NetworkRunsScopeAbstractSockets { get; }

    /// <summary>Feature 0056, AC-20a: it can do what <see cref="SandboxPolicy.SecretFiles"/> asks. False: a command whose policy asks for it is refused, never run with the files shown.</summary>
    bool HidesSecretFiles => false;

    /// <summary>
    /// Feature 0056, AC-20a: the linked worktrees of the repository whose git folder is <paramref name="commonDirectory"/> that are below <paramref name="workingDirectory"/> and are or hold
    /// <paramref name="folder"/>, both resolved. Only those that git's record in that folder and the worktree itself confirm.
    /// </summary>
    IReadOnlyList<LinkedWorktree> WorktreesAround(string commonDirectory, string workingDirectory, string folder) => [];

    /// <summary>A thread's memory of the repositories its commands make (<see cref="SandboxPolicy.Repositories"/>); null from a sandbox that keeps none.</summary>
    ThreadRepositories? NewRepositories() => null;

    /// <summary>
    /// A thread's kept temporary folder (<see cref="SandboxPolicy.Temporary"/>) in <paramref name="folder"/>, a place in Saffron's data folder that is the thread's
    /// alone. Nothing is made until a command is given it, and nothing there from before is ever shown to one. Null from a sandbox that keeps none.
    /// </summary>
    ThreadTemporary? NewTemporary(string folder) => null;

    /// <summary>
    /// Feature 0055, AC-14: as the app starts, before any command can run, puts every folder in <paramref name="root"/> that <see cref="NewTemporary"/> made in an
    /// earlier run of the app out of the way, and deletes them after that: the task completes then. It never fails: what cannot be deleted is tried again, and
    /// at the next start.
    /// </summary>
    Task SweepTemporaries(string root) => Task.CompletedTask;

    /// <summary>
    /// Puts a thread's kept temporary folder made in <paramref name="folder"/> out of every command's reach and deletes it, with what was replaced of it. False when something of
    /// it is left, or it takes long: it goes on, and is tried again at the next start.
    /// </summary>
    Task<bool> DeleteTemporaryAsync(string folder) => Task.FromResult(true);

    /// <summary>
    /// The reason in <see cref="SandboxReasons"/> that a sandbox which failed before its program ran reported on its
    /// control stream, or null when the text does not say. Reads only the sandbox's own fixed messages.
    /// </summary>
    string? ReasonFor(string controlText);

    /// <summary>
    /// Feature 0025, AC-6: why a run under <paramref name="policy"/> cannot reach registries through the forwarder (one of
    /// <see cref="Registry.RegistryRefusals"/>), or null when it can. The run then goes on as without registry access: no
    /// socket, forwarder or variable. None by default.
    /// </summary>
    string? RegistryRefusal(SandboxPolicy policy) => Registry.RegistryRefusals.Unsupported;

    /// <summary>
    /// Whether <paramref name="folder"/> may be bound read-only into commands (ADR 0059, point 3): null when it may, else
    /// why not. The same check the sandbox makes when it builds each command's mounts; the settings show its answer.
    /// </summary>
    /// <param name="around">What the folder is checked against: the home and data folders, the provider runtimes' own folders and the folders commands can write. Its <see cref="ToolchainRequest.Folders"/> are not read.</param>
    ToolchainRefusal? CheckToolchain(string folder, ToolchainRequest around);

    /// <summary>
    /// The paths a command under <paramref name="policy"/> sees laid over with an empty one that hold something on the host
    /// now (a key store with entries, a credential file with content), at their path in the sandbox: the self-test checks
    /// each shows nothing (ADR 0059 review, C-4).
    /// </summary>
    IReadOnlyList<string> SelfTestMasked(SandboxPolicy policy);

    /// <summary>
    /// ADR 0067, point 2: sockets the sandbox listens on, on the host, for the self-test under <paramref name="policy"/>
    /// to fail to reach (a path, or <c>@</c> and an abstract name); held until the result is disposed. None by default.
    /// </summary>
    SelfTestListeners ListenForSelfTest(SandboxPolicy policy) => SelfTestListeners.None;

    /// <summary>
    /// The folders the rest of a work tree may not be, hold or sit inside (the sandbox's deny list in <paramref name="homeDirectory"/>
    /// and the account's home folder, Saffron's own folder there, and <paramref name="runtimeFolders"/>): Core leaves such a
    /// tree out of the policy and treats the command as having no repository. The sandbox checks the same again.
    /// </summary>
    IReadOnlyList<string> NeverShownAround(string homeDirectory, IReadOnlyList<string> runtimeFolders);

    /// <summary>
    /// The folders the rest of a work tree may not be or sit inside, though it may hold them (the key stores and credential
    /// files the sandbox lays over, in <paramref name="homeDirectory"/> and the account's home folder): Core treats such a
    /// tree as <see cref="NeverShownAround"/>'s.
    /// </summary>
    IReadOnlyList<string> NotInsideAround(string homeDirectory);
}

/// <summary>One sandboxed program, running.</summary>
public interface ISandboxProcess : IAsyncDisposable
{
    /// <summary>The program's standard output.</summary>
    Stream Output { get; }

    /// <summary>
    /// The sandbox's standard error: where the sandbox reports its own failures, and where the program writes only what
    /// the caller arranged (the command runner's last-directory line). Never shown or logged as it is.
    /// </summary>
    Stream Control { get; }

    /// <summary>The program's exit code; a program killed by signal N reads 128 + N.</summary>
    Task<int> WaitForExitAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Issue #63: the host socket's path the sandbox could not lay its cover over, when <paramref name="controlText"/> says that is
    /// where it stopped, before its program: the socket closed after Saffron had looked. Null when it says anything else.
    /// </summary>
    string? StoppedAtCover(string controlText) => null;

    /// <summary>ADR 0081: a repository's reflogs, or one of them, are shown to the program empty, though they are not.</summary>
    bool HidesReflogs => false;

    /// <summary>Feature 0056, AC-20a: how many files the program is shown empty for <see cref="SandboxPolicy.SecretFiles"/>.</summary>
    int SecretFilesHidden => 0;

    /// <summary>Feature 0056, AC-20a: how many other worktrees of the repository the program is shown as an empty, read-only folder.</summary>
    int WorktreesHidden => 0;

    /// <summary>Ends the sandbox and everything in it at once. Harmless once it has ended.</summary>
    void Kill();
}

/// <summary>The sandbox could not be started at all.</summary>
public sealed class SandboxStartException : Exception
{
    public SandboxStartException()
        : this(SandboxReasons.StartFailed)
    {
    }

    public SandboxStartException(string reason)
        : base("The command sandbox could not be started: " + reason)
    {
        Reason = reason;
    }

    public SandboxStartException(string reason, Exception innerException)
        : base("The command sandbox could not be started: " + reason, innerException)
    {
        Reason = reason;
    }

    /// <summary>One of <see cref="SandboxReasons"/>.</summary>
    public string Reason { get; }

    /// <summary>
    /// For <see cref="SandboxReasons.HostSocketUnsafe"/>: the program holding the socket (its <c>comm</c>); null when not
    /// known. For <see cref="SandboxReasons.GitFolderUnsafe"/>: the path of the <c>.git</c> at fault, below the working folder.
    /// For <see cref="SandboxReasons.ReferencesElsewhere"/>: the path of that repository's <c>config</c>, when it is not the thread's own.
    /// Shown to the user only (<see cref="SandboxMessages.For(string, RefusalDetail?)"/>): never logged, never in what the agent is told.
    /// </summary>
    public string? HeldBy { get; init; }

    /// <summary>For <see cref="SandboxReasons.HostSocketUnsafe"/>: which socket, when one is at fault (issue #31). For the user only, as <see cref="HeldBy"/>.</summary>
    public HostSocketAtFault? Socket { get; init; }

    /// <summary>What only the user is told; null when there is nothing more than the reason.</summary>
    public RefusalDetail? Detail => HeldBy is null && Socket is null ? null : new RefusalDetail(HeldBy, Socket);
}

/// <summary>
/// Why commands cannot run on this machine (proposal 0002, section 4, the self-test). A short code for the log and the
/// <c>decision</c> event; <see cref="SandboxMessages"/> says each in words. Never a system change to make.
/// </summary>
public static class SandboxReasons
{
    /// <summary>This platform has no sandbox: commands are paused there (P-1, P-2).</summary>
    public const string UnsupportedPlatform = "unsupported_platform";

    /// <summary>bubblewrap is not installed where Saffron looks for it.</summary>
    public const string BwrapMissing = "bwrap_missing";

    /// <summary>bubblewrap is older than the version Saffron needs.</summary>
    public const string BwrapTooOld = "bwrap_too_old";

    /// <summary>libseccomp is not installed, or is older than the version Saffron needs.</summary>
    public const string SeccompMissing = "libseccomp_missing";

    /// <summary>The kernel does not let a user make a user namespace.</summary>
    public const string NamespacesOff = "user_namespaces_off";

    /// <summary>The sandbox started, but one of the self-test's probes did not hold.</summary>
    public const string SelfTestFailed = "self_test_failed";

    /// <summary>
    /// A protected path in the thread's folder (its git folder, a worktree's <c>.git</c>, an in-tree hooks folder) is a
    /// link, is missing, or moved (feature 0006, infosec F-1, F-2). This command is refused; the next is checked again.
    /// </summary>
    public const string ProtectedPathUnsafe = "protected_path_unsafe";

    /// <summary>Saffron does not know the home folder, so it cannot hide it.</summary>
    public const string HomeUnknown = "home_unknown";

    /// <summary>The sandbox failed to start for a reason it did not name.</summary>
    public const string StartFailed = "sandbox_start_failed";

    /// <summary>
    /// ADR 0067, point 2: a socket on the host could not be covered safely (its name or folder could not be read or resolved),
    /// so the command is refused rather than run with it in reach. The next command is checked again.
    /// </summary>
    public const string HostSocketUnsafe = "host_socket_unsafe";

    /// <summary>
    /// Issue #63: host sockets kept closing between Saffron's look at them and the sandbox's cover of them, at every one of
    /// <see cref="CommandRunner.MostStarts"/> starts. Nothing ran. It says nothing of this machine: the next command is started anew.
    /// </summary>
    public const string HostSocketsClosing = "host_sockets_closing";

    /// <summary>
    /// Issue #63: the self-test did not end in its time, and no probe had failed: a computer too busy, as far as is known, never a
    /// sandbox that cannot work. The next command runs it again.
    /// </summary>
    public const string SelfTestTimedOut = "self_test_timed_out";

    /// <summary>
    /// Issue #63, code review: the self-test ran out of its time <see cref="CommandRunner.MostSelfTestTimeouts"/> times or more this
    /// session. It is not run again for <see cref="CommandRunner.SelfTestPause"/>, so commands are not each held up by it.
    /// </summary>
    public const string SelfTestNeverEnds = "self_test_never_ends";

    /// <summary>As <see cref="SelfTestNeverEnds"/>, for the self-test of a network run: ordinary commands have their own.</summary>
    public const string NetworkSelfTestNeverEnds = "network_self_test_never_ends";

    /// <summary>
    /// ADR 0067, point 2: a folder a command may write, or the rest of its work tree, holds more entries, or nests deeper,
    /// than Saffron walks for sockets before each command (accepted by the owner, 2026-12-15). The command is refused.
    /// </summary>
    public const string FolderTooLarge = "folder_too_large";

    /// <summary>
    /// ADR 0081: a git folder inside the thread's folder cannot be made read-only: a <c>.git</c> is a link, or a <c>.git</c> file
    /// cannot be read or leads through one. The command is refused; the next is checked again.
    /// </summary>
    public const string GitFolderUnsafe = "git_folder_unsafe";

    /// <summary>ADR 0081: the thread's folder holds more git repositories than one command's sandbox protects. The command is refused.</summary>
    public const string TooManyGitFolders = "too_many_git_folders";

    /// <summary>
    /// Feature 0056, AC-20a: the files a run that the approving agent allowed may not read couldn't all be found (git didn't list the commit's files whole and in time, or one
    /// has a name Saffron can't use), so nothing started. The same command runs when the user allows it.
    /// </summary>
    public const string SecretFilesUnlisted = "secret_files_unlisted";

    /// <summary>As <see cref="SecretFilesUnlisted"/>: there are more of them than Saffron covers.</summary>
    public const string TooManySecretFiles = "too_many_secret_files";

    /// <summary>ADR 0081, point 11: a repository the command would see keeps its branches and reflogs outside its git folder. The command is refused.</summary>
    public const string ReferencesElsewhere = Git.ReferenceStorage.ElsewhereCode;

    /// <summary>
    /// ADR 0068, point 10 (infosec R2-1): the kernel can keep a network run from abstract sockets, but Saffron could not start
    /// it scoped (no scoped mode, or the mode refused). The network run is refused, never run unscoped; ordinary runs go on.
    /// </summary>
    public const string ScopeUnavailable = "scope_unavailable";

    /// <summary>
    /// Feature 0024, round 3 (reviewer Minor 1): the files the scoped mode loads lie in a folder a command may write (a dev
    /// build inside its own project), so a network run is refused rather than started through them.
    /// </summary>
    public const string ScopeWrapperWritable = "scope_wrapper_writable";
}

/// <summary>What the agent and the user are told for each of <see cref="SandboxReasons"/>: Core's plain sentences.</summary>
public static class SandboxMessages
{
    private const string Lead = "Commands can't run on this machine: ";
    private const string Tail = " Saffron did not run it. Don't try commands again in this turn; the file tools still work.";

    /// <summary>Feature 0023, round 3: the walk's limit, accepted by the owner. The row and the agent read the same sentence.</summary>
    private const string FolderTooLargeText =
        "Saffron could not check the project folder for sockets: it holds more than 1,000,000 files or folders nested deeper than 256.";

    /// <summary>PLACEHOLDER wording (ADR 0081). The row's alone goes on with <see cref="GitFolderAtText"/> and the place.</summary>
    private const string GitFolderUnsafeText =
        "Saffron didn't run this command: it couldn't protect every git repository inside this thread's folder. A .git in it is a link, can't be read, or has a name Saffron can't use. The file tools still work.";

    /// <summary>PLACEHOLDER wording (ADR 0081): the row's, before its path (<see cref="PathLine"/>). The row draws these last two lines.</summary>
    private const string GitFolderAtText = "\nA .git in this thread's folder is in the way.\n";

    private const char Elided = '\u2026';

    /// <summary>PLACEHOLDER wording (ADR 0081). The row and the agent read the same sentence.</summary>
    private const string TooManyGitFoldersText =
        "Saffron didn't run this command: this thread's folder holds more git repositories than Saffron can protect (about 500). The file tools still work.";

    /// <summary>PLACEHOLDER wording (feature 0056, AC-20a). The row and the agent read the same sentence.</summary>
    private const string SecretFilesUnlistedText =
        "Saffron didn't run this command: it couldn't list this folder's files that may hold secrets, which a command the approving agent allows isn't shown. The same command can run without the network.";

    /// <summary>PLACEHOLDER wording (feature 0056, AC-20a). The row and the agent read the same sentence.</summary>
    private const string TooManySecretFilesText =
        "Saffron didn't run this command: this folder has more files that may hold secrets than Saffron can keep from a command the approving agent allows. The same command can run without the network.";

    /// <summary>PLACEHOLDER wording (ADR 0081, point 11). The row's alone goes on with <see cref="ReferencesElsewhereAtText"/> and the place, when it is another repository than the thread's.</summary>
    private const string ReferencesElsewhereText =
        "Saffron didn't run this command: a git repository here keeps its branches outside its git folder (extensions.refStorage with a path), where Saffron can't protect them. The file tools still work.";

    /// <summary>PLACEHOLDER wording (ADR 0081, point 11; issue #31), as <see cref="GitFolderAtText"/>: the path is a <c>config</c>, not a <c>.git</c>.</summary>
    private const string ReferencesElsewhereAtText = "\nA git repository here keeps its branches outside its git folder.\n";

    /// <summary>PLACEHOLDER wording (issue #63). The row and the agent read the same sentence.</summary>
    private const string HostSocketsClosingText =
        "Saffron didn't run this command: other programs' sockets on this computer kept closing while it was starting. Commands can still run; try it again.";

    /// <summary>PLACEHOLDER wording (issue #63). The row and the agent read the same sentence.</summary>
    private const string SelfTestTimedOutText =
        "Saffron didn't run this command: the check of its sandbox took too long, which can happen when this computer is very busy. Try it again.";

    /// <summary>PLACEHOLDER wording (issue #63, code review). The row and the agent read the same sentence; the pause is <see cref="CommandRunner.SelfTestPause"/>.</summary>
    private const string SelfTestNeverEndsText =
        "Saffron didn't run this command: the check of its sandbox keeps running out of time. It runs again with the first command 5 minutes after the last check. Don't try commands again before then; the file tools still work.";

    /// <summary>PLACEHOLDER wording (issue #63, code review), as <see cref="SelfTestNeverEndsText"/>.</summary>
    private const string NetworkSelfTestNeverEndsText =
        "Saffron didn't run this command with the network: the check of its sandbox for network runs keeps running out of time. It runs again with the first network run 5 minutes after the last check. Run it without the network; other commands and the file tools still work.";

    /// <summary>
    /// PLACEHOLDER wording (issue #66), with what may follow it. The reason also stands for sockets Saffron could not list or
    /// count, so the words claim only what holds for each. One refusal says nothing of the next command.
    /// </summary>
    private const string HostSocketUnsafeText =
        "Saffron didn't run this command: it couldn't be sure of keeping it from other programs' sockets on this computer. Other commands may still run, and this one can be tried again. If it is refused again, don't keep trying in this turn; the file tools still work.";

    /// <summary>PLACEHOLDER wording (issues #31 and #66): the first lines of a refusal for one socket.</summary>
    private const string HostSocketAtFaultText =
        "Saffron didn't run this command: it couldn't be sure of keeping it\nfrom another program's socket on this computer.";

    /// <summary>The most characters of a program's name a refusal shows: the most the kernel keeps, and what the row's line has room for.</summary>
    public const int LongestProgramName = 15;

    /// <summary>The most characters of a socket's path a refusal shows, cut at the end and said to be.</summary>
    public const int LongestPath = 1024;

    /// <summary>Marks that draw as a quote mark or could be taken for one: one inside a name would seem to end it.</summary>
    private const string QuoteMarks =
        "'\"`\u00AB\u00B4\u00BB\u02B9\u02BA\u02BB\u02BC\u02BD\u02C8\u02CA\u02CB\u05F3\u05F4\u2018\u2019\u201A\u201B\u201C\u201D\u201E\u201F\u2032\u2033\u2035\u2036\u2039\u203A\u275B\u275C\u275D\u275E\u300C\u300D\uA78B\uA78C\uFF02\uFF07\uFF40";

    /// <summary>
    /// As <see cref="For(string)"/>; for a git folder that could not be protected, or a repository with its
    /// references elsewhere (ADR 0081), with the path of the <c>.git</c> or the <c>config</c>,
    /// <paramref name="heldBy"/>, on a line of its own (<see cref="PathLine"/>).
    /// </summary>
    public static string For(string reason, string? heldBy)
    {
        if (string.IsNullOrEmpty(heldBy))
        {
            return For(reason);
        }

        return reason switch
        {
            SandboxReasons.GitFolderUnsafe => For(reason) + GitFolderAtText + PathLine("Its path there", heldBy),
            SandboxReasons.ReferencesElsewhere => For(reason) + ReferencesElsewhereAtText + PathLine("Its settings file", heldBy),
            _ => For(reason),
        };
    }

    /// <summary>
    /// Somebody else's words (a path, a socket's name, a program's) between quote marks: each quote mark and hidden character
    /// in them, a line break among them, is drawn as U+FFFD, so they can neither end the quotes nor begin a line. Where they
    /// stand protects nothing by itself: a name can hold a sentence (infosec, issue #31).
    /// </summary>
    internal static string Quoted(string theirs) =>
        "'" + string.Concat(Text.HiddenCharacters.Replace(theirs).Select(character => QuoteMarks.Contains(character, StringComparison.Ordinal) ? Text.HiddenCharacters.Replacement : character)) + "'";

    /// <summary><paramref name="what"/> and a path, whole; or cut at its end and said to be, never in the middle, which could read as another file's.</summary>
    private static string PathLine(string what, string path) => path.Length > LongestPath
        ? $"{what} begins: {Quoted(path[..LongestPath] + Elided)}"
        : $"{what}: {Quoted(path)}";

    /// <summary>
    /// Issue #31: the row's words for a socket at fault. The row draws the last two lines, one line each, so they are who is in
    /// the way and what to do, and fit the minimum window; opened, it shows them all. Other people's names are quoted and said
    /// to be theirs, and the process id is what the user is pointed to. No line asks for <c>dotnet</c> to be run
    /// (<see cref="SocketHolderKind.DotnetBuildServer"/>). PLACEHOLDER wording throughout.
    /// </summary>
    private static string ForSocket(HostSocketAtFault socket)
    {
        // A path in the project is relative to it.
        bool inProject = !socket.Name.StartsWith('/');
        if (socket.TooMany is int count)
        {
            return Lines(
                "Saffron didn't run this command: it can't keep it from this many sockets.",
                "Programs can leave socket files behind. The file tools still work.",
                PathLine(inProject ? "One is at, in this project" : "One is at", socket.Name),
                string.Create(CultureInfo.InvariantCulture, $"{count} sockets are in the folders it can see; Saffron can cover {socket.Most}."),
                inProject
                    ? "Delete socket files no program uses in this project, then try again."
                    : "Close programs that hold some, or delete files none uses; try again.");
        }

        if (socket.NameUnusable)
        {
            return Lines(
                "Saffron didn't run this command: it couldn't keep it from a socket file.",
                PathLine(inProject ? "Its path in this project" : "Its path", socket.Name),
                "Until it is gone, other commands may be refused too. The file tools still work.",
                "A socket file in this project has a name Saffron can't use.",
                "Close any program that uses it, delete the file, then try again.");
        }

        string named = PathLine("The socket's name, as whoever made it gave it", socket.Name);
        const string Until = "Until it is closed, other commands may be refused too. The file tools still work.";
        if (socket.Holder is not SocketHolder holder)
        {
            return Lines(
                HostSocketAtFaultText,
                named,
                Until,
                "A socket is in the way, and Saffron can't see which program holds it.",
                "If you know which one does, close it, then try again.");
        }

        string program = Quoted(holder.Program.Length > LongestProgramName ? holder.Program[..LongestProgramName] : holder.Program);
        string process = holder.Process.ToString(CultureInfo.InvariantCulture);
        string others = socket.OtherHolders.ToString(CultureInfo.InvariantCulture);
        return Lines(
            HostSocketAtFaultText,
            named,
            $"It is held by a program{(holder.Elsewhere ? " in a sandbox or container," : string.Empty)} which calls itself {program} (process {process}){(socket.OtherHolders switch { 0 => ".", 1 => ", and by 1 other.", _ => $", and by {others} others." })}",
            "A program chooses these names: go by the process id.",
            Until,
            holder.Kind == SocketHolderKind.SaffronCommand
                ? $"Another command that Saffron runs (process {process}) is in the way."
                : holder.Elsewhere
                ? $"Process {process}, in a sandbox or container, calls itself {program}"
                : $"Process {process}, which calls itself {program}, is in the way.",
            (holder.Kind, socket.OtherHolders, holder.Elsewhere) switch
            {
                // However many hold it: closing the session's, or one process of a command, is never what to do.
                (SocketHolderKind.UserSession, _, _) => "It runs your desktop session: don't close it. Log out and in, then retry.",
                (SocketHolderKind.SaffronCommand, _, _) => "Wait for it to end, or stop it in its thread, then try again.",
                (_, 0, true) => $"Wait for it to end, or close process {process} or what runs it; try again.",
                (_, 1, true) => $"Wait for them to end, or close process {process} and the 1 other.",
                (_, _, true) => $"Wait for them to end, or close process {process} and the {others} others.",
                (_, 1, _) => $"Close process {process} and the 1 other that holds it, then try again.",
                (_, > 1, _) => $"Close process {process} and the {others} others that hold it, then try again.",
                (SocketHolderKind.DotnetBuildServer, _, _) => $"A .NET build server. Once it is idle, close process {process} and try again.",
                (SocketHolderKind.DotnetTestRun, _, _) => $"Part of a .NET test run. Let it end or close process {process}; try again.",
                _ => $"Close process {process}, then try again.",
            });
    }

    private static string Lines(params string[] lines) => string.Join('\n', lines);

    /// <summary>What the user's row says of a refusal: as <see cref="For(string)"/>, with the detail only the user is told.</summary>
    public static string For(string reason, RefusalDetail? detail) =>
        reason == SandboxReasons.HostSocketUnsafe && detail?.Socket is HostSocketAtFault socket ? ForSocket(socket) : For(reason, detail?.HeldBy);

    /// <summary>
    /// What <see cref="For(string, RefusalDetail?)"/> says that <see cref="For(string)"/> doesn't: a socket and who holds it, or where a git folder is. Null when there is
    /// nothing. Without the first sentence of a socket's, which the agent is told too.
    /// </summary>
    public static string? ForUserAlone(string reason, RefusalDetail? detail)
    {
        if (reason == SandboxReasons.HostSocketUnsafe && detail?.Socket is HostSocketAtFault socket)
        {
            string whole = ForSocket(socket);
            string first = socket.TooMany is null && !socket.NameUnusable ? HostSocketAtFaultText : whole[..whole.IndexOf('\n', StringComparison.Ordinal)];
            return whole[(first.Length + 1)..];
        }

        string told = For(reason);
        string said = For(reason, detail);
        return said.Length > told.Length ? said[(told.Length + 1)..] : null;
    }

    public static string For(string reason) => reason switch
    {
        SandboxReasons.ProtectedPathUnsafe =>
            "Saffron didn't run this command: a protected folder in this thread's folder (its .git, or the git hooks folder) is a link, or is missing where the repository's settings name it. Saffron needs a real folder there; the file tools still work.",
        SandboxReasons.FolderTooLarge => FolderTooLargeText,
        SandboxReasons.GitFolderUnsafe => GitFolderUnsafeText,
        SandboxReasons.TooManyGitFolders => TooManyGitFoldersText,
        SandboxReasons.SecretFilesUnlisted => SecretFilesUnlistedText,
        SandboxReasons.TooManySecretFiles => TooManySecretFilesText,
        SandboxReasons.ReferencesElsewhere => ReferencesElsewhereText,
        SandboxReasons.ScopeUnavailable =>
            "Saffron didn't run this command with the network: it couldn't keep the run from this computer's desktop sockets. Run it without the network; other commands and the file tools still work.",
        SandboxReasons.HostSocketUnsafe => HostSocketUnsafeText,
        SandboxReasons.HostSocketsClosing => HostSocketsClosingText,
        SandboxReasons.SelfTestTimedOut => SelfTestTimedOutText,
        SandboxReasons.SelfTestNeverEnds => SelfTestNeverEndsText,
        SandboxReasons.NetworkSelfTestNeverEnds => NetworkSelfTestNeverEndsText,
        SandboxReasons.ScopeWrapperWritable =>
            "Saffron didn't run this command with the network: Saffron's own files are in a folder commands can write, so it can't start a network run safely. Run it without the network; other commands and the file tools still work.",
        _ => Lead + Cause(reason) + Tail,
    };

    /// <summary>What is missing, in a few words: the row's tail shows this.</summary>
    public static string Cause(string reason) => reason switch
    {
        SandboxReasons.UnsupportedPlatform => "Saffron doesn't run agent commands on this system yet.",
        SandboxReasons.BwrapMissing => "bubblewrap (bwrap) isn't installed.",
        SandboxReasons.BwrapTooOld => "the installed bubblewrap (bwrap) is too old.",
        SandboxReasons.SeccompMissing => "libseccomp isn't installed, or is too old.",
        SandboxReasons.NamespacesOff => "the system doesn't allow user namespaces.",
        SandboxReasons.SelfTestFailed => "Saffron's sandbox failed its check.",
        SandboxReasons.ProtectedPathUnsafe => "a protected folder in this thread's folder is a link, missing or moved.",
        SandboxReasons.HomeUnknown => "Saffron doesn't know the home folder, so it can't hide it.",
        SandboxReasons.HostSocketUnsafe => HostSocketUnsafeText,
        SandboxReasons.FolderTooLarge => FolderTooLargeText,
        SandboxReasons.GitFolderUnsafe => GitFolderUnsafeText,
        SandboxReasons.TooManyGitFolders => TooManyGitFoldersText,
        SandboxReasons.SecretFilesUnlisted => SecretFilesUnlistedText,
        SandboxReasons.TooManySecretFiles => TooManySecretFilesText,
        SandboxReasons.ReferencesElsewhere => ReferencesElsewhereText,
        SandboxReasons.HostSocketsClosing => HostSocketsClosingText,
        SandboxReasons.SelfTestTimedOut => SelfTestTimedOutText,
        SandboxReasons.SelfTestNeverEnds => SelfTestNeverEndsText,
        SandboxReasons.NetworkSelfTestNeverEnds => NetworkSelfTestNeverEndsText,
        SandboxReasons.ScopeUnavailable => "Saffron couldn't keep a network run from this computer's desktop sockets.",
        SandboxReasons.ScopeWrapperWritable => "Saffron's own files are in a folder commands can write.",
        _ => "Saffron's sandbox couldn't start.",
    };
}

/// <summary>Host sockets the self-test must fail to connect to (<see cref="ICommandSandbox.ListenForSelfTest"/>), listening until disposed.</summary>
public sealed class SelfTestListeners(IReadOnlyList<string> addresses, IDisposable? lease) : IDisposable
{
    public static SelfTestListeners None => new([], null);

    /// <summary>Each address: a full path, or <c>@</c> and an abstract name.</summary>
    public IReadOnlyList<string> Addresses { get; } = addresses;

    public void Dispose() => lease?.Dispose();
}

/// <summary>The self-test's answer: null when commands may run, else one of <see cref="SandboxReasons"/>, with what only the user is told of it.</summary>
public sealed record SandboxCheck(string? Reason, RefusalDetail? Detail = null)
{
    /// <summary>The program holding a host socket, when known.</summary>
    public string? HeldBy => Detail?.HeldBy;

    /// <summary>What the agent is told; null when commands may run. Never names a program: it goes to the provider.</summary>
    public string? Message => Reason is null ? null : SandboxMessages.For(Reason);

    /// <summary>What the user's row alone says: the socket and the program named when known (feature 0023 round 5; issue #31); null when it says no more than <see cref="Message"/>.</summary>
    public string? ForUserOnly => Reason is null || Detail is null ? null : SandboxMessages.For(Reason, Detail);
}
