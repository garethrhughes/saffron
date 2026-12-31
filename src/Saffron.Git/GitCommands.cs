using System.Globalization;
using Saffron.Contracts.Hosting;
using Saffron.Core.Git;

namespace Saffron.Git;

/// <summary>
/// The argument list of every git command Saffron runs (feature 0004, section 3.3, D-6; feature 0005, section 3.3): the one place git
/// arguments appear. Each starts with <c>--no-pager</c> and names its folder with <c>-C</c> or <c>--git-dir</c>; a value
/// that comes from a repository or a user (a ref, a branch) follows <c>--end-of-options</c> where git takes it, so it can
/// never be read as an option. The runner passes them as an argument list, never through a shell.
/// </summary>
public static class GitCommands
{
    private const string NoPager = "--no-pager";
    private const string In = "-C";
    private const string EndOfOptions = "--end-of-options";
    private const string GitDir = "--git-dir=";

    /// <summary>Marks a worktree as this channel's Saffron's in <c>git worktree list</c> (section 4.1; ADR 0044).</summary>
    public const string LockReason = AppIdentity.WorktreeLockReason;

    /// <summary>The most bases the composer's list offers (O-6).</summary>
    public const int MostBases = 200;

    public static IReadOnlyList<string> Version() => ["--version"];

    public static IReadOnlyList<string> Probe(string folder) =>
        [NoPager, In, folder, "rev-parse", "--path-format=absolute", "--show-toplevel", "--git-dir", "--git-common-dir", "--is-bare-repository", "--show-prefix", "--abbrev-ref", "HEAD"];

    private const string WorkTree = "--work-tree=";

    public static IReadOnlyList<string> ConfigScan(string topLevel) =>
        [NoPager, In, topLevel, "config", "--list", "--includes", "--show-scope", "-z"];

    /// <summary>The configuration as git reads it for one git folder (and work tree), named explicitly: no discovery (review A).</summary>
    public static IReadOnlyList<string> ConfigScanAt(string gitDirectory, string? workTree = null) =>
        workTree is null
            ? [NoPager, GitDir + gitDirectory, "config", "--list", "--includes", "--show-scope", "-z"]
            : [NoPager, GitDir + gitDirectory, WorkTree + workTree, "config", "--list", "--includes", "--show-scope", "-z"];

    /// <summary>
    /// As <see cref="ConfigScanAt"/>, with each entry's origin (the file it came from): for a call that runs the user's
    /// programs, which refuses a configuration file an agent can write (infosec over feature 0035, M-2). Entries are a scope, the origin, then the key and value, each ended by a NUL.
    /// </summary>
    public static IReadOnlyList<string> ConfigScanWithOriginsAt(string gitDirectory, string? workTree = null) =>
        workTree is null
            ? [NoPager, GitDir + gitDirectory, "config", "--list", "--includes", "--show-origin", "--show-scope", "-z"]
            : [NoPager, GitDir + gitDirectory, WorkTree + workTree, "config", "--list", "--includes", "--show-origin", "--show-scope", "-z"];

    /// <summary>One configuration file's own entries, its includes not followed. No configuration of git's is read with it.</summary>
    public static IReadOnlyList<string> ConfigFile(string file) => [NoPager, "config", "--list", "--no-includes", "-z", "--file", file];

    /// <summary>As <see cref="ConfigFile"/>, of a blob by its id.</summary>
    public static IReadOnlyList<string> ConfigBlob(string gitDirectory, string blob) => [NoPager, GitDir + gitDirectory, "config", "--list", "--no-includes", "-z", "--blob", blob];

    /// <summary>The id of a file at the project's top in a commit, or in the index for an empty <paramref name="revision"/>; exit 1 when it is not there.</summary>
    public static IReadOnlyList<string> FileId(string gitDirectory, string revision, string file) =>
        [NoPager, GitDir + gitDirectory, "rev-parse", "--verify", "-q", EndOfOptions, revision + ":" + file];

    public static IReadOnlyList<string> Bases(string commonDirectory) =>
        [NoPager, GitDir + commonDirectory, "for-each-ref", "--sort=-committerdate", $"--count={MostBases}", "--format=%(refname)%00%(objectname)%00%(committerdate:unix)", "refs/heads", "refs/remotes"];

    public static IReadOnlyList<string> BaseCommit(string commonDirectory, string baseRef) =>
        [NoPager, GitDir + commonDirectory, "rev-parse", "--verify", EndOfOptions, baseRef + "^{commit}"];

    /// <summary>Without a checkout: the files come after the configuration is read as git sees it in the new worktree (review A2).</summary>
    public static IReadOnlyList<string> AddWorktree(string gitDirectory, string topLevel, string branch, string path, string baseCommit) =>
        [NoPager, In, topLevel, GitDir + gitDirectory, WorkTree + topLevel, "worktree", "add", "--no-checkout", "--lock", "--reason", LockReason, "-b", branch, path, baseCommit];

    /// <summary>The new worktree's files, from its own commit, its git folder and work tree named.</summary>
    public static IReadOnlyList<string> CheckOut(string gitDirectory, string workTree) =>
        [NoPager, GitDir + gitDirectory, WorkTree + workTree, "reset", "--hard", "-q"];

    /// <summary>Never into a submodule or a nested repository an agent made (review F1), no optional lock.</summary>
    public static IReadOnlyList<string> Status(string gitDirectory, string workTree) =>
        [NoPager, "--no-optional-locks", GitDir + gitDirectory, WorkTree + workTree, "status", "--porcelain=v1", "-z", "--untracked-files=normal", "--ignore-submodules=all"];

    public static IReadOnlyList<string> CommitsAhead(string commonDirectory, string baseCommit, string branch) =>
        [NoPager, GitDir + commonDirectory, "rev-list", "--count", EndOfOptions, baseCommit + ".." + branch];

    /// <summary>How many commits a detached <c>HEAD</c> has that no branch, tag or remote-tracking branch has, nor the thread's base (feature 0057, AC-3). Reads only.</summary>
    public static IReadOnlyList<string> CommitsOnNoBranch(string gitDirectory, string baseCommit) =>
        [NoPager, GitDir + gitDirectory, "rev-list", "--count", "HEAD", "--not", baseCommit, "--glob=refs/heads/*", "--glob=refs/tags/*", "--remotes"];

    public static IReadOnlyList<string> Unlock(string commonDirectory, string path) =>
        [NoPager, GitDir + commonDirectory, "worktree", "unlock", path];

    public static IReadOnlyList<string> Remove(string commonDirectory, string path) =>
        [NoPager, GitDir + commonDirectory, "worktree", "remove", "--force", path];

    /// <summary>
    /// The removal after a merge (infosec over feature 0036, M-1): never <c>--force</c>, so git itself refuses a worktree with changes,
    /// untracked files or submodules; ignored files go with it. Thread deletion's own removal is <see cref="Remove"/>.
    /// </summary>
    public static IReadOnlyList<string> RemoveIfClean(string commonDirectory, string path) =>
        [NoPager, GitDir + commonDirectory, "worktree", "remove", path];

    /// <summary>The lock put back on a worktree a clean removal refused, with Saffron's reason, as <see cref="AddWorktree"/> made it.</summary>
    public static IReadOnlyList<string> Lock(string commonDirectory, string path) =>
        [NoPager, GitDir + commonDirectory, "worktree", "lock", "--reason", LockReason, path];

    public static IReadOnlyList<string> DeleteBranch(string commonDirectory, string branch) =>
        [NoPager, GitDir + commonDirectory, "branch", "-D", EndOfOptions, branch];

    /// <summary>The identity of the one commit Saffron makes in 2c: the preflight canary's, in its own throwaway repository (section 3.3).</summary>
    public const string CanaryName = "user.name=Saffron";
    public const string CanaryEmail = "user.email=saffron@localhost";

    /// <summary>The branch a new canary repository starts on.</summary>
    public const string CanaryBranch = "main";

    /// <summary>A new repository on <see cref="CanaryBranch"/> in Saffron's canary folder (section 7.1).</summary>
    public static IReadOnlyList<string> Init(string folder) => [NoPager, In, folder, "init", "-q", "-b", CanaryBranch];

    public static IReadOnlyList<string> AddAll(string folder) => [NoPager, In, folder, "add", "-A"];

    /// <summary>The canary's commit: a fixed identity, no hooks run (<c>--no-verify</c>), never signed.</summary>
    public static IReadOnlyList<string> CanaryCommit(string folder) =>
        [NoPager, "-c", CanaryName, "-c", CanaryEmail, In, folder, "commit", "-q", "--no-verify", "--no-gpg-sign", "-m", "saffron canary"];

    // Slice 2d (feature 0005, section 3.3): snapshots and diffs in the thread's own store. A command that reads the work
    // tree starts in it (-C), so the paths git prints and takes are relative to its top.
    private const string LiteralPathspecs = "--literal-pathspecs";
    private const string PathsFollow = "--";
    private const string ConfigPair = "-c";

    /// <summary>
    /// The branch a store's HEAD names. Nothing is ever committed to it. The store is in the channel's own data folder and
    /// never in a user's repository, so the name is the same on every channel (ADR 0044).
    /// </summary>
    public const string StoreBranch = "saffron";

    /// <summary>Where a thread's snapshot refs are, in its store (ADR 0012's name, kept).</summary>
    public const string SnapshotRefPrefix = "refs/saffron/threads/";

    /// <summary>The one line of a store's <c>info/attributes</c> (section 3.2): no attribute in the tree can convert content or start a program.</summary>
    public const string StoreAttributes = "* -text -eol -crlf -filter -ident -working-tree-encoding";

    /// <summary>The subcommands that read or write an index: the runner starts none of them without the private index (D-29).</summary>
    public static IReadOnlySet<string> IndexCommands { get; } = new HashSet<string>(StringComparer.Ordinal) { "read-tree", "diff-files", "ls-files", "update-index", "write-tree" };

    /// <summary>The subcommand of an argument list of this class: the first argument that is neither an option nor the value of <c>-C</c> or <c>-c</c>.</summary>
    public static string? Subcommand(IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(arguments);
        for (int index = 0; index < arguments.Count; index++)
        {
            string argument = arguments[index];
            if (argument is In or ConfigPair)
            {
                index++;
            }
            else if (!argument.StartsWith('-'))
            {
                return argument;
            }
        }

        return null;
    }

    public static string SnapshotRef(string threadId, int number) =>
        SnapshotRefPrefix + threadId + "/" + number.ToString(System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>Command 1: the thread's bare store, from an empty template (the user's own template would copy their hooks in).</summary>
    public static IReadOnlyList<string> InitStore(string store, string emptyTemplate, string objectFormat) =>
        [NoPager, "init", "-q", "--bare", "--template=" + emptyTemplate, "--object-format=" + objectFormat, "--initial-branch=" + StoreBranch, store];

    /// <summary>Command 3: the private index seeded from a commit's tree. No file is touched.</summary>
    public static IReadOnlyList<string> SeedFromTree(string store, string commit) => [NoPager, GitDir + store, "read-tree", commit];

    /// <summary>Command 4.</summary>
    public static IReadOnlyList<string> SeedEmpty(string store) => [NoPager, GitDir + store, "read-tree", "--empty"];

    /// <summary>Command 5: tracked files that differ from the private index. Never into a submodule: the flag is the lock (V2d-5).</summary>
    public static IReadOnlyList<string> ChangedTracked(string store, string workTree, string scope) => Scoped(
        [NoPager, LiteralPathspecs, In, workTree, GitDir + store, WorkTree + workTree, "diff-files", "-z", "--raw", "--no-abbrev", "--no-renames", "--ignore-submodules=all"], scope);

    /// <summary>
    /// Command 5a (review R1; measured by V2d-13 and V2d-24): gives every unchanged entry of the private index its stat
    /// data, so command 5 lists only what differs. Quiet and exit 0 when files differ, unmerged entries passed over, a
    /// missing file no error, never into a submodule. It opens neither a path behind a link nor a special file (V2d-24).
    /// </summary>
    public static IReadOnlyList<string> RefreshIndex(string store, string workTree) =>
        [NoPager, In, workTree, GitDir + store, WorkTree + workTree, "update-index", "-q", "--unmerged", "--ignore-missing", "--ignore-submodules", "--refresh"];

    /// <summary>Command 6: untracked files that are not ignored.</summary>
    public static IReadOnlyList<string> Untracked(string store, string workTree, string scope) => Scoped(
        [NoPager, LiteralPathspecs, In, workTree, GitDir + store, WorkTree + workTree, "ls-files", "-z", "--others", "--exclude-standard"], scope);

    /// <summary>
    /// Command 6a (feature 0051): every entry of the private index with its mode, and a letter that says whether git was told not to look at its file. It reads the index alone.
    /// </summary>
    public static IReadOnlyList<string> Entries(string store, string workTree, string scope) => Scoped(
        [NoPager, LiteralPathspecs, In, workTree, GitDir + store, WorkTree + workTree, "ls-files", "-z", "-v", "--stage"], scope);

    /// <summary>Command 7: every removal (Z2d-1). Paths on standard input, NUL-separated; the work tree is never looked at.</summary>
    public static IReadOnlyList<string> ForceRemove(string store, string workTree) =>
        [NoPager, In, workTree, GitDir + store, WorkTree + workTree, "update-index", "-z", "--force-remove", "--stdin"];

    /// <summary>Command 8: the paths Saffron found present. Paths on standard input, NUL-separated.</summary>
    public static IReadOnlyList<string> AddAndUpdate(string store, string workTree) =>
        [NoPager, In, workTree, GitDir + store, WorkTree + workTree, "update-index", "-z", "--add", "--remove", "--replace", "--stdin"];

    /// <summary>Command 9.</summary>
    public static IReadOnlyList<string> WriteTree(string store) => [NoPager, GitDir + store, "write-tree"];

    /// <summary>Command 10: Saffron's identity (the canary's), never signed. The dates come by environment.</summary>
    public static IReadOnlyList<string> SnapshotCommit(string store, int number, string kind, string tree, string? parent)
    {
        string message = "saffron snapshot " + number.ToString(System.Globalization.CultureInfo.InvariantCulture) + " " + kind;
        return parent is null
            ? [NoPager, ConfigPair, CanaryName, ConfigPair, CanaryEmail, GitDir + store, "commit-tree", "--no-gpg-sign", "-m", message, tree]
            : [NoPager, ConfigPair, CanaryName, ConfigPair, CanaryEmail, GitDir + store, "commit-tree", "--no-gpg-sign", "-p", parent, "-m", message, tree];
    }

    /// <summary>Command 11: the ref, only if it is not there (the empty old value).</summary>
    public static IReadOnlyList<string> WriteSnapshotRef(string store, string reference, string commit) =>
        [NoPager, GitDir + store, "update-ref", "--no-deref", reference, commit, string.Empty];

    /// <summary>Command 12.</summary>
    public static IReadOnlyList<string> SnapshotRefs(string store, string threadId) =>
        [NoPager, GitDir + store, "for-each-ref", "--format=%(refname)%00%(objectname)", SnapshotRefPrefix + threadId + "/"];

    /// <summary>Command 13: deletions on standard input, each naming the value it expects.</summary>
    public static IReadOnlyList<string> DeleteRefs(string store) => [NoPager, GitDir + store, "update-ref", "--stdin", "-z"];

    /// <summary>Command 14: the files that differ between two snapshot commits.</summary>
    /// <param name="findRenames">False when looking for renames ran past the budget (infosec M-1): a rename is then a D and an A.</param>
    public static IReadOnlyList<string> ChangedFiles(string store, string fromCommit, string toCommit, string scope, bool findRenames = true) => Scoped(
    [
        NoPager, LiteralPathspecs, GitDir + store, "diff-tree", "-r", "-z", "--raw", "--no-abbrev", .. findRenames ? (string[])[FindRenames, RenameLimit] : [NoRenames],
        "--no-ext-diff", "--no-textconv", fromCommit, toCommit,
    ], scope);

    /// <summary>Command 15.</summary>
    public static IReadOnlyList<string> BlobSize(string store, string objectId) => [NoPager, GitDir + store, "cat-file", "-s", objectId];

    /// <summary>Command 16: one file's patch. The path is literal and follows <c>--</c>.</summary>
    public static IReadOnlyList<string> Patch(string store, string fromCommit, string toCommit, string path) =>
    [
        NoPager, LiteralPathspecs, GitDir + store, "diff-tree", "-r", "-p", "-U3", "--no-renames", "--no-ext-diff", "--no-textconv", "--no-color", "--full-index",
        "--diff-algorithm=myers", fromCommit, toCommit, PathsFollow, path,
    ];

    /// <summary>
    /// Command 16 for a rename (DQ-65): the two blobs, by id, and no path at all (infosec L-1). A literal path also matches
    /// a folder of that name, so naming the two paths could bring another file's lines into the rename's patch.
    /// </summary>
    public static IReadOnlyList<string> RenamePatch(string store, string oldBlob, string newBlob) =>
    [
        NoPager, GitDir + store, "diff", "-U3", "--no-ext-diff", "--no-textconv", "--no-color", "--full-index", "--diff-algorithm=myers", oldBlob, newBlob,
    ];

    /// <summary>
    /// Rename detection (DQ-65, replacing O-10's <c>--no-renames</c>), bounded here and not by a config. Git compares every
    /// deleted file with every added one while there are at most the limit's square of such pairs (and one side is within
    /// the limit); past that it pairs only exact renames. At 100 that is 10,000 pairs, where 1,000 let a million through
    /// and ran past the diff's budget (infosec M-1); a search that still runs out of time is listed again without it.
    /// </summary>
    private const string FindRenames = "-M";
    private const string RenameLimit = "-l100";
    private const string NoRenames = "--no-renames";

    private static IReadOnlyList<string> Scoped(IReadOnlyList<string> arguments, string scope) =>
        scope.Length == 0 ? arguments : [.. arguments, PathsFollow, scope];

    private const string Config = "-c";

    /// <summary>
    /// A skill's repository (feature 0012, section 3): https only (git's own rule, after Core's address check), no redirect,
    /// a link checked out as a plain file, every object checked, no hook, no fsmonitor, no credential helper, no submodule;
    /// shallow, one branch, no tags, no template (so no hooks folder). The address follows <c>--</c>. <paramref name="allowLocal"/>
    /// lets git's local transport through as well, for tests only (<see cref="GitOptions.AllowLocalClone"/>).
    /// </summary>
    public static IReadOnlyList<string> Clone(string address, string folder, bool allowLocal = false) =>
    [
        NoPager,
        Config, "protocol.allow=never", Config, "protocol.https.allow=always", .. (allowLocal ? (string[])[Config, "protocol.file.allow=always"] : []),
        Config, "http.followRedirects=false", Config, "core.symlinks=false",
        Config, "transfer.fsckObjects=true", Config, "core.hooksPath=/dev/null", Config, "core.fsmonitor=false", Config, "credential.helper=",
        Config, "submodule.recurse=false",
        "clone", "--depth", "1", "--single-branch", "--no-tags", "--no-recurse-submodules", "--template=", "--quiet", PathsFollow, address, folder,
    ];

    // Slice 5a (feature 0020, section 3): the user's own commit, in the thread's work tree, with its git folder and work tree
    // named. Paths come on standard input, NUL-separated and literal; the message on standard input, as the user wrote it.
    private const string PathsFromInput = "--pathspec-from-file=-";
    private const string PathsSeparatedByNul = "--pathspec-file-nul";

    /// <summary>
    /// A file as the last commit holds it (feature 0026, round 3): <c>cat-file blob</c>, which runs no filter, of
    /// <c>HEAD:&lt;path&gt;</c> after <c>--end-of-options</c>. Reads only.
    /// </summary>
    public static IReadOnlyList<string> CommittedFile(string gitDirectory, string path) =>
        [NoPager, GitDir + gitDirectory, "cat-file", "blob", EndOfOptions, "HEAD:" + path];

    /// <summary>
    /// Every file's name in the last commit below <paramref name="folder"/> (feature 0051, AC-2): the trees alone, no index and no pattern.
    /// The names are relative to that folder.
    /// </summary>
    public static IReadOnlyList<string> CommittedPaths(string gitDirectory, string folder) =>
        [NoPager, GitDir + gitDirectory, "ls-tree", "-r", "-z", "--name-only", "--full-tree", EndOfOptions, folder.Length == 0 ? "HEAD" : "HEAD:" + folder];

    /// <summary>Whether <c>HEAD</c> names a commit (feature 0026, round 4): asked only when a committed file could not be read.</summary>
    public static IReadOnlyList<string> HeadCommit(string gitDirectory) =>
        [NoPager, GitDir + gitDirectory, "rev-parse", "--verify", "-q", EndOfOptions, "HEAD^{commit}"];

    /// <summary>The branch <c>HEAD</c> names, as <c>refs/heads/&lt;name&gt;</c>; exit 1 and nothing printed when it is detached.</summary>
    public static IReadOnlyList<string> CurrentBranch(string gitDirectory, string workTree) =>
        [NoPager, GitDir + gitDirectory, WorkTree + workTree, "symbolic-ref", "-q", "HEAD"];

    /// <summary>The names of every staged change, NUL-separated: the index against <c>HEAD</c>. Reads only.</summary>
    public static IReadOnlyList<string> StagedNames(string gitDirectory, string workTree) =>
        [NoPager, "--no-optional-locks", In, workTree, GitDir + gitDirectory, WorkTree + workTree, "diff", "--cached", "--name-only", "-z", "--no-renames"];

    /// <summary>Stages the paths on standard input as they are in the work tree, a removal included.</summary>
    public static IReadOnlyList<string> StagePaths(string gitDirectory, string workTree) =>
        [NoPager, LiteralPathspecs, In, workTree, GitDir + gitDirectory, WorkTree + workTree, "add", "-A", PathsFromInput, PathsSeparatedByNul];

    /// <summary>Stages the removal of the paths on standard input, which are no longer in the work tree; one the index never had is passed over.</summary>
    public static IReadOnlyList<string> StageRemovals(string gitDirectory, string workTree) =>
        [NoPager, LiteralPathspecs, In, workTree, GitDir + gitDirectory, WorkTree + workTree, "rm", "--cached", "-q", "--ignore-unmatch", PathsFromInput, PathsSeparatedByNul];

    /// <summary>Puts the index entries of the paths on standard input back as <c>HEAD</c> has them; the work tree is not touched.</summary>
    public static IReadOnlyList<string> UnstagePaths(string gitDirectory, string workTree) =>
        [NoPager, LiteralPathspecs, In, workTree, GitDir + gitDirectory, WorkTree + workTree, "reset", "-q", PathsFromInput, PathsSeparatedByNul];

    /// <summary>
    /// The user's commit: the message from standard input, kept as written. No identity or signing option: the user's own
    /// configuration decides (ADR 0063, point 2). With <paramref name="runHooks"/> false (the user's answer, ADR 0063 point 9),
    /// <c>--no-verify</c>, and the runner keeps its own <c>core.hooksPath=/dev/null</c>, so no hook runs, a post-commit included.
    /// </summary>
    public static IReadOnlyList<string> UserCommit(string gitDirectory, string workTree, bool runHooks = true) =>
        runHooks
            ? [NoPager, In, workTree, GitDir + gitDirectory, WorkTree + workTree, "commit", "-q", "--cleanup=verbatim", "-F", "-"]
            : [NoPager, In, workTree, GitDir + gitDirectory, WorkTree + workTree, "commit", "-q", "--no-verify", "--cleanup=verbatim", "-F", "-"];

    /// <summary>The names of unmerged index entries, NUL-separated: a merge left unfinished. Reads only.</summary>
    public static IReadOnlyList<string> UnmergedNames(string gitDirectory, string workTree) =>
        [NoPager, "--no-optional-locks", In, workTree, GitDir + gitDirectory, WorkTree + workTree, "diff", "--cached", "--name-only", "-z", "--diff-filter=U"];

    /// <summary>What is staged against <c>HEAD</c>, as raw entries (modes, full object ids, paths): what the commit is to hold. Reads only.</summary>
    public static IReadOnlyList<string> StagedRaw(string gitDirectory, string workTree) =>
        [NoPager, "--no-optional-locks", In, workTree, GitDir + gitDirectory, WorkTree + workTree, "diff", "--cached", "--raw", "-z", "--no-renames", "--no-abbrev"];

    /// <summary>The tree of <paramref name="commit"/>: what a commit really holds, hooks' changes included.</summary>
    public static IReadOnlyList<string> TreeOf(string gitDirectory, string commit) =>
        [NoPager, GitDir + gitDirectory, "rev-parse", "--verify", EndOfOptions, commit + "^{tree}"];

    /// <summary>What <paramref name="after"/> changed from <paramref name="before"/>, in the same raw form as <see cref="StagedRaw"/>.</summary>
    public static IReadOnlyList<string> CommitRaw(string gitDirectory, string before, string after) =>
        [NoPager, GitDir + gitDirectory, "diff-tree", "-r", "--raw", "-z", "--no-renames", "--no-abbrev", EndOfOptions, before, after];

    // Slice 5b (feature 0035, AC-6 and AC-7): the push of a thread's branch, the one command that has the network. One explicit
    // refspec from a branch to a branch, never forced in any form: no --force, --force-with-lease or + refspec, no --mirror, --all
    // or tags, no deletion. Every name is checked against git's ref-name rules here as well as by the caller.
    private const string HeadsRef = "refs/heads/";

    /// <summary>
    /// <c>git push --porcelain</c> of <c>refs/heads/&lt;branch&gt;:refs/heads/&lt;destination&gt;</c> to <paramref name="remote"/>, in the
    /// thread's work tree. Submodules are not pushed and no tag follows, whatever the user's configuration says. With
    /// <paramref name="runHooks"/> false (the user's answer, ADR 0075 point 6), <c>--no-verify</c>, and the runner keeps its own
    /// <c>core.hooksPath=/dev/null</c>. <paramref name="setUpstream"/>: the first push sets the branch's upstream.
    /// </summary>
    /// <exception cref="ArgumentException">A name breaks git's ref-name rules or starts with <c>-</c>: no argument list is built.</exception>
    public static IReadOnlyList<string> Push(string gitDirectory, string workTree, string remote, string branch, string destination, bool runHooks, bool setUpstream)
    {
        if (!IsPushName(remote) || !IsPushName(branch) || !IsPushName(destination))
        {
            throw new ArgumentException("A push names a valid remote and two valid branches.");
        }

        return
        [
            NoPager, In, workTree, GitDir + gitDirectory, WorkTree + workTree, "push", "--porcelain", "--no-recurse-submodules", "--no-follow-tags",
            .. runHooks ? (string[])[] : [NoVerify], .. setUpstream ? (string[])["--set-upstream"] : [], EndOfOptions, remote, PushRefspec(branch, destination),
        ];
    }

    /// <summary>
    /// A remote's or branch's name a push may carry: git's ref-name rules (<see cref="WorktreeBranches.IsValid"/>: no <c>:</c>, no
    /// leading <c>-</c>, no space or control character), and no leading <c>+</c>, which git reads as forcing at the head of a refspec.
    /// </summary>
    public static bool IsPushName(string? name) => WorktreeBranches.IsValid(name) && !name!.StartsWith('+');

    /// <summary>The push's one refspec, as git prints it back in its <c>--porcelain</c> line.</summary>
    public static string PushRefspec(string branch, string destination) => HeadsRef + branch + ":" + HeadsRef + destination;

    private const string NoVerify = "--no-verify";

    /// <summary>
    /// Every URL a push to <paramref name="remote"/> goes to, one a line, as git works it out: <c>pushurl</c> over <c>url</c>, with
    /// <c>insteadOf</c> and <c>pushInsteadOf</c> applied (infosec over feature 0035, M-2 and L-4). Reads the configuration only.
    /// </summary>
    /// <exception cref="ArgumentException">The name breaks git's ref-name rules or starts with <c>-</c>.</exception>
    public static IReadOnlyList<string> PushUrls(string gitDirectory, string workTree, string remote) =>
        IsPushName(remote)
            ? [NoPager, In, workTree, GitDir + gitDirectory, WorkTree + workTree, "remote", "get-url", "--push", "--all", EndOfOptions, remote]
            : throw new ArgumentException("A push names a valid remote.", nameof(remote));

    /// <summary>The commit a full ref names; exit 1 and nothing printed when there is no such ref. Reads only.</summary>
    public static IReadOnlyList<string> RefCommit(string gitDirectory, string reference) =>
        [NoPager, GitDir + gitDirectory, "rev-parse", "--verify", "-q", EndOfOptions, reference + "^{commit}"];

    // Slice 5c (feature 0036, AC-2 and AC-5): the credential fill, and the message of the branch's tip.

    /// <summary>
    /// <c>git credential fill</c> in the thread's work tree, its git folder and work tree named, so it asks the helpers the push would. The
    /// request comes on standard input. The one credential verb Saffron runs: never <c>approve</c> or <c>reject</c>.
    /// </summary>
    public static IReadOnlyList<string> CredentialFill(string gitDirectory, string workTree) =>
        [NoPager, In, workTree, GitDir + gitDirectory, WorkTree + workTree, "credential", "fill"];

    /// <summary>
    /// The whole message of <paramref name="reference"/>'s commit (a full ref, or <c>HEAD</c>), as UTF-8 whatever the user's output encoding:
    /// no signature shown (which would run the user's signing program), no notes, no mail map. Reads only.
    /// </summary>
    public static IReadOnlyList<string> TipMessage(string gitDirectory, string reference) =>
        [NoPager, GitDir + gitDirectory, "log", "-1", "--no-show-signature", "--no-notes", "--no-mailmap", "--encoding=UTF-8", "--format=%B", EndOfOptions, reference];

    /// <summary>
    /// Every name changed between two commits (both object ids, checked by the caller), NUL-separated, a rename by both names. No diff is
    /// made, so no external diff or text conversion the user configured runs. Reads only.
    /// </summary>
    public static IReadOnlyList<string> NamesChanged(string gitDirectory, string from, string to) =>
        [NoPager, GitDir + gitDirectory, "diff-tree", "-r", "-z", "--name-only", "--no-renames", "--no-ext-diff", "--no-textconv", from, to];

    /// <summary>The tree with nothing in it, which git knows in every repository, in the hash that <paramref name="like"/> is of.</summary>
    public static string EmptyTree(string like) => like.Length == 40 ? "4b825dc642cb6eb9a060e54bf8d69288fbee4904" : "6ef19b41225c5369f1c104d45d8d85efa9b057b53b14b4b9b939dd74decc5321";

    /// <summary>
    /// The names of what the index or the work tree has otherwise than <c>HEAD</c> (feature 0057, AC-1), NUL-separated. A file whose size and times are the index's isn't opened. Never
    /// into a submodule, no optional lock. Reads only.
    /// </summary>
    public static IReadOnlyList<string> ChangedFromHead(string gitDirectory, string workTree) =>
        [NoPager, "--no-optional-locks", In, workTree, GitDir + gitDirectory, WorkTree + workTree, "diff-index", "-z", "--name-only", "--no-renames", "--no-ext-diff", "--no-textconv", "--ignore-submodules=all", "HEAD", "--"];

    /// <summary>The same of the index alone, submodules with it: the work tree isn't looked at, so nor is what is in one. Reads only.</summary>
    public static IReadOnlyList<string> StagedFromHead(string gitDirectory, string workTree) =>
        [NoPager, "--no-optional-locks", In, workTree, GitDir + gitDirectory, WorkTree + workTree, "diff-index", "--cached", "-z", "--name-only", "--no-renames", "--no-ext-diff", "--no-textconv", "--ignore-submodules=none", "HEAD", "--"];

    /// <summary>
    /// Those of the NUL-separated paths on standard input that git ignores and doesn't track, NUL-separated and as they were given. Exit 1 when there is none. Reads only. It takes no
    /// <see cref="LiteralPathspecs"/>, so each path must begin with <see cref="Here"/>: one that begins with a colon would be more than a name.
    /// </summary>
    public static IReadOnlyList<string> Ignored(string gitDirectory, string workTree) =>
        [NoPager, "--no-optional-locks", In, workTree, GitDir + gitDirectory, WorkTree + workTree, "check-ignore", "-z", "--stdin"];

    /// <summary>What every path given to <see cref="Ignored"/> begins with.</summary>
    public static ReadOnlySpan<byte> Here => "./"u8;

    /// <summary>Between the fields <see cref="Subjects"/> prints: a character no id has, and a subject comes last.</summary>
    public const char FieldEnd = '\u001f';

    /// <summary>
    /// Feature 0057, AC-2: the commits of one that others don't have, newest first, at most <paramref name="most"/>. Standard input names them, one a line: an id, and <c>^</c> and an id for one
    /// left out with all it has. One the repository no longer holds is passed over. Reads only.
    /// </summary>
    public static IReadOnlyList<string> CommitsNotOf(string gitDirectory, int most) =>
        [NoPager, GitDir + gitDirectory, "rev-list", "--topo-order", MostCommits(most), "--ignore-missing", "--stdin"];

    /// <summary>What a push sends: the commits that no branch of the remote has, as last fetched, and all of them when none is known: also when the branch itself was pushed before, as a push sends nothing another branch there has. A remote's name holds no pattern: git refuses one.</summary>
    public static IReadOnlyList<string> CommitsNotOfRemote(string gitDirectory, string commit, string remote, int most) =>
        [NoPager, GitDir + gitDirectory, "rev-list", "--topo-order", MostCommits(most), commit, "--not", "--remotes=" + remote];

    private static string MostCommits(int most) => "--max-count=" + most.ToString(CultureInfo.InvariantCulture);

    /// <summary>The id, the parents and the subject of each commit named on standard input. No signature is checked, which would run a program, and no note or mailmap is read.</summary>
    public static IReadOnlyList<string> Subjects(string gitDirectory) =>
    [
        NoPager, GitDir + gitDirectory, "log", "--no-walk=unsorted", "--stdin", "-z", "-s", "--no-show-signature", "--no-notes", "--no-mailmap", "--no-color", "--encoding=UTF-8",
        "--format=%H%x1f%P%x1f%s",
    ];

    /// <summary>
    /// What each line of standard input changes: "a commit and another" is from the other to the commit, one alone is from nothing. Each is printed as its id and then its raw entries. Trees
    /// alone are read: no external diff or text conversion runs.
    /// </summary>
    public static IReadOnlyList<string> ChangesOfPairs(string gitDirectory) =>
        [NoPager, GitDir + gitDirectory, "diff-tree", "--stdin", "--root", "-r", "--raw", "-z", "--no-renames", "--no-abbrev", "--no-ext-diff", "--no-textconv"];

    /// <summary>The commit a clone checked out, read through the clone's own git folder.</summary>
    public static IReadOnlyList<string> CloneHead(string gitDirectory) => [NoPager, GitDir + gitDirectory, "rev-parse", "--verify", EndOfOptions, "HEAD^{commit}"];
}
