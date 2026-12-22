namespace Saffron.Git;

/// <summary>What the head gives Saffron's git at start-up (feature 0004, section 3). Nothing here is read from the environment by Saffron.Git itself.</summary>
public sealed record GitOptions
{
    /// <summary>
    /// The variables of <see cref="GitEnvironment.CapturedNames"/> the head captured. PATH is where git is looked for. Every call is given
    /// <see cref="GitEnvironment.PassThroughNames"/> of them; only the push is given <see cref="GitEnvironment.NetworkPassThroughNames"/>, and
    /// only the credential fill <see cref="GitEnvironment.CredentialPassThroughNames"/>.
    /// </summary>
    public required IReadOnlyDictionary<string, string> PassThroughEnvironment { get; init; }

    /// <summary>Finds a program on a PATH value. Called only when git is resolved (at start, on Check again). Replaced in tests.</summary>
    public Func<string, string?, string?> FindExecutable { get; init; } = ExecutableSearch.Find;

    /// <summary>A link's target as written in it, or null when the path is not a link. Replaced in tests.</summary>
    public Func<string, string?> ReadLinkTarget { get; init; } = path => new FileInfo(path).LinkTarget;

    /// <summary>The first bytes of a file (up to four), or null when it cannot be read: git must be a native executable.</summary>
    public Func<string, byte[]?> ReadFirstBytes { get; init; } = ExecutableSearch.FirstBytes;

    /// <summary>The SHA-256 of a file as lower-case hex, or null when it cannot be read. Kept in memory only.</summary>
    public Func<string, string?> HashFile { get; init; } = ExecutableSearch.Sha256;

    /// <summary>Every command but the two below (section 3.3).</summary>
    public TimeSpan CommandTimeout { get; init; } = TimeSpan.FromSeconds(5);

    /// <summary><c>worktree add</c> and <c>worktree remove</c> check out or remove every file (section 3.3, R-037).</summary>
    public TimeSpan WorktreeTimeout { get; init; } = TimeSpan.FromSeconds(120);

    /// <summary>
    /// The user's commit (feature 0020, section 3): the user's own hooks run in it, and a pre-commit hook may run a build or the
    /// tests. Killed, with every hook it started, after this.
    /// </summary>
    public TimeSpan CommitTimeout { get; init; } = TimeSpan.FromMinutes(10);

    /// <summary>
    /// The user's push (feature 0035, AC-6): the network, and a pre-push hook that may run the tests. Killed, with every process it
    /// started, after this.
    /// </summary>
    public TimeSpan PushTimeout { get; init; } = TimeSpan.FromMinutes(10);

    /// <summary>
    /// <c>git credential fill</c> when the user pressed something (feature 0036, AC-2): the user's helper may show its own window and wait
    /// for them. Killed, with every process it started, after this.
    /// </summary>
    public TimeSpan CredentialTimeout { get; init; } = TimeSpan.FromMinutes(2);

    /// <summary>
    /// <c>git credential fill</c> for a check the user did not start (the merge watch's timer). It reaches none of the user's session (no
    /// display, session bus or runtime folder) and tells Git Credential Manager never to ask, so a helper has nothing to wait for the user on.
    /// </summary>
    public TimeSpan QuietCredentialTimeout { get; init; } = TimeSpan.FromSeconds(20);

    /// <summary>
    /// The program that starts the push in a session of its own, with no controlling terminal (feature 0035, AC-6): util-linux's
    /// <c>setsid</c> from a fixed system path, never looked up on PATH. .NET cannot call <c>setsid()</c> between fork and exec. Replaced in
    /// tests only.
    /// </summary>
    internal string NewSessionProgram { get; init; } = "/usr/bin/setsid";

    /// <summary>
    /// How long a run waits, once git has exited or been killed, for its output and error pipes to close (review of feature 0035
    /// stream A, M-1). A hook's background process can hold them open for as long as it runs; past this the run goes on with what it
    /// read, and a standard output that did not end fails the run (<c>GitRun.OutputIncomplete</c>). Every call, the commit's included.
    /// </summary>
    public TimeSpan StreamsGrace { get; init; } = TimeSpan.FromSeconds(2);

    /// <summary>Standard output beyond this is not kept, and the command counts as failed (section 3.3).</summary>
    public int MostOutputBytes { get; init; } = 1 << 20;

    /// <summary>Listing changed and untracked files, and seeding the private index from a tree (feature 0005, section 3.3, commands 3, 5 and 6).</summary>
    public TimeSpan SnapshotListTimeout { get; init; } = TimeSpan.FromSeconds(60);

    /// <summary>Adding and updating paths in the private index: git reads and hashes each (command 8).</summary>
    public TimeSpan SnapshotUpdateTimeout { get; init; } = TimeSpan.FromSeconds(120);

    /// <summary>Removing paths from the private index, and writing its tree (commands 7 and 9).</summary>
    public TimeSpan SnapshotTreeTimeout { get; init; } = TimeSpan.FromSeconds(30);

    /// <summary>The list of changed files, and one file's patch (commands 14 and 16; section 8.3).</summary>
    public TimeSpan DiffTimeout { get; init; } = TimeSpan.FromSeconds(10);

    /// <summary>The cap on the output of a listing (commands 5, 6 and 14): 32 MiB. Beyond it a capture fails <c>too_many_files</c> and a diff is too large to list.</summary>
    public int MostListOutputBytes { get; init; } = 32 << 20;

    /// <summary>A file larger than this is not recorded, and counted (section 3.4, step 6; O-8): 50 MiB.</summary>
    public long MostSnapshotFileBytes { get; init; } = 50L << 20;

    /// <summary>More paths to add or update than this fails the capture with <c>too_many_files</c> (O-8).</summary>
    public int MostSnapshotPaths { get; init; } = 20_000;

    /// <summary>More bytes in the files to add or update than this fails the capture with <c>too_much_data</c> (O-8): 512 MiB.</summary>
    public long MostSnapshotBytes { get; init; } = 512L << 20;

    /// <summary>A checkout's index larger than this is not copied as the seed; the seed is then <c>HEAD</c>'s tree (section 3.4, step 3): 256 MiB.</summary>
    public long MostSeedIndexBytes { get; init; } = 256L << 20;

    /// <summary>The user's <c>info/exclude</c> is copied into the store up to this size (section 3.4, step 2): 1 MiB.</summary>
    public long MostExcludeBytes { get; init; } = 1L << 20;

    /// <summary>Called with the argument list and the whole environment of every git about to start, for tests only. The heads never set it.</summary>
    internal Action<IReadOnlyList<string>, IReadOnlyDictionary<string, string>>? Starting { get; init; }

    /// <summary>
    /// Lets a clone use git's local <c>file://</c> transport, for tests only (infosec 3e step 2, L-1: a real clone against a
    /// local repository). The heads never set it, and the address check before a clone still refuses anything but https.
    /// </summary>
    internal bool AllowLocalClone { get; init; }

    /// <summary>
    /// Variables added after the fixed environment, for tests only (<c>GIT_TEST_ASSUME_DIFFERENT_OWNER</c>, V2c-8). The
    /// heads never set it.
    /// </summary>
    internal IReadOnlyDictionary<string, string>? TestVariables { get; init; }

    /// <summary>
    /// Called when a cancelled run, its process killed and exited, starts waiting for its three streams to end, for tests
    /// only (issue #19: the point a test waits on instead of a pause). Carries nothing. The heads never set it.
    /// </summary>
    internal Action? ObservingStreams { get; init; }

    /// <summary>
    /// Called once a run is done with its standard output (taken on completion or the limit, or let go on cancel), with how many bytes the
    /// output's reader still keeps, for tests only (review of stream A1: the credential fill's are zeroed). The heads never set it.
    /// </summary>
    internal Action<int>? OutputKept { get; init; }

    /// <summary>Called once that wait is over, before the cancelled run returns, for tests only. Carries nothing. The heads never set it.</summary>
    internal Action? StreamsObserved { get; init; }
}
