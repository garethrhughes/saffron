using System.Security.Cryptography;
using System.Text;
using Saffron.Core.Git;

namespace Saffron.Git;

/// <summary>
/// The user's commit and push hooks, looked at without running any (ADR 0063, point 9; ADR 0075, point 6): whether committing or pushing would run one, and a fingerprint
/// of a hooks folder inside the work tree, which an agent could write, so a commit runs its hooks only while it is as it was when
/// the thread started (review of slice 5a stream A, item 5). Names, paths and contents are never logged.
/// </summary>
public sealed partial class GitTool
{
    /// <summary>The hooks a commit can run: the commit's own and the ref update's.</summary>
    internal static readonly string[] CommitHookNames = ["pre-commit", "prepare-commit-msg", "commit-msg", "post-commit", "reference-transaction", "post-index-change"];

    /// <summary>The hook a push runs before it sends anything (feature 0035, AC-8); its ref updates run <c>reference-transaction</c>, a commit hook too.</summary>
    internal const string PrePushHookName = "pre-push";

    /// <summary>The most entries a hooks folder's fingerprint reads; past it, the folder is not known.</summary>
    internal const int MostHookEntries = 2_000;

    /// <summary>The most bytes a hooks folder's fingerprint reads.</summary>
    internal const long MostHookBytes = 32L * 1024 * 1024;

    /// <summary>How deep a hooks folder's fingerprint goes, links to folders followed: a loop stops here.</summary>
    private const int MostHookDepth = 8;

    private const UnixFileMode AnyExecute = UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute;

    private const string DefaultHooksFolder = "hooks";

    public async Task<HooksFacts> ReadHooksAsync(CommitPlace place, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(place);
        (string? git, _) = _runtime.Current();
        if (git is null || !IsUsable(place))
        {
            return HooksFacts.Unknown;
        }

        GitRun scanned = await _runner.RunAsync(git, "config_scan", GitCommands.ConfigScanAt(place.GitDirectory, place.WorkTree), readOnly: true, [], _options.CommandTimeout, cancellationToken).ConfigureAwait(false);
        if (!scanned.Succeeded)
        {
            return HooksFacts.Unknown;
        }

        ConfigFacts config = GitConfigScan.Parse(scanned.Output);
        return await Task.Run(() => HooksOf(config.HooksPath, place, config.HasConfigHooks), cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Infosec over feature 0035, M-1: hooks defined in configuration make a commit or push with hooks skipped unsupported, as git offers
    /// no way to turn them off that Saffron has seen work; with hooks run, one whose command reaches where an agent can write is refused too.
    /// </summary>
    internal static bool ConfigHooksRefused(ConfigFacts config, bool runHooks, AgentTrees trees) =>
        config.HasConfigHooks && (!runHooks || config.HookCommands.Any(command => WorkTreeReach.CommandReaches(command, trees)));

    /// <summary>Whether a push with the user's hooks runs their <c>pre-push</c>: an executable one is in the effective hooks folder.</summary>
    internal static bool PrePushRuns(string? hooksPath, CommitPlace place) => IsExecutableFile(Path.Combine(HooksFolder(hooksPath, place), PrePushHookName));

    /// <summary>
    /// What the hooks folder <paramref name="hooksPath"/> names (or the repository's own) holds for a commit or push at <paramref name="place"/>.
    /// With <paramref name="configHooks"/> (M-1), a hook defined in configuration is taken to run on both, whatever its event.
    /// </summary>
    internal static HooksFacts HooksOf(string? hooksPath, CommitPlace place, bool configHooks = false)
    {
        if (GitConfigScan.HooksFolderUnknown(hooksPath, place.WorkTree))
        {
            return HooksFacts.Unknown;
        }

        string folder = HooksFolder(hooksPath, place);
        bool prePush = configHooks || IsExecutableFile(Path.Combine(folder, PrePushHookName));
        bool willRun = prePush || CommitHookNames.Any(name => IsExecutableFile(Path.Combine(folder, name)));
        HooksReachable reachable = ReachableHooks(folder, AgentTrees.Of(place));
        return new HooksFacts(
            willRun, reachable switch
            {
                HooksReachable.No => HooksFacts.Outside,
                HooksReachable.WholeTree => null,
                _ => Fingerprint(folder),
            },
            WholeTree: reachable == HooksReachable.WholeTree,
            InsideTree: GitConfigScan.HooksInsideTree(hooksPath, place.WorkTree) is string inside && inside != GitConfigScan.WholeTree ? inside.Replace('\\', '/') : null)
        {
            PrePushWillRun = prePush,
        };
    }

    /// <summary>
    /// Whether the user's hooks may run at <paramref name="place"/>, as the commit and the push both ask: null, or
    /// <see cref="CommitCodes.RepositoryUnsupported"/> for a hooks folder that is a whole tree (every file of it is then a hook, an agent's
    /// included) or that git finds in a way of its own (<see cref="GitConfigScan.HooksFolderUnknown"/>), both refused even with hooks skipped, or <see cref="CommitCodes.HooksChanged"/> when hooks are to run and an agent can write
    /// them, unless they are as they were when the thread started.
    /// </summary>
    private static string? HooksRefused(string? hooksPath, CommitPlace place, AgentTrees trees, bool runHooks, string? baseline)
    {
        if (GitConfigScan.HooksFolderUnknown(hooksPath, place.WorkTree))
        {
            return CommitCodes.RepositoryUnsupported;
        }

        string folder = HooksFolder(hooksPath, place);
        HooksReachable reachable = ReachableHooks(folder, trees);
        if (reachable == HooksReachable.WholeTree)
        {
            return CommitCodes.RepositoryUnsupported;
        }

        return runHooks && reachable == HooksReachable.Yes && (baseline is null || Fingerprint(folder) is not string now || !string.Equals(now, baseline, StringComparison.Ordinal))
            ? CommitCodes.HooksChanged
            : null;
    }

    /// <summary>
    /// Whether the user can be offered the commit or push without the hooks that changed (ADR 0075, amendment 8): for that refusal alone, and not
    /// with a hook in the configuration, which <see cref="ConfigHooksRefused"/> would refuse once hooks are skipped.
    /// </summary>
    private static bool CanLeaveOut(string hooksRefused, ConfigFacts config) => hooksRefused == CommitCodes.HooksChanged && !config.HasConfigHooks;

    private static string HooksFolder(string? hooksPath, CommitPlace place) =>
        GitConfigScan.EffectiveHooksFolder(hooksPath, place.WorkTree) ?? Path.Combine(place.CommonDirectory, DefaultHooksFolder);

    /// <summary>
    /// Whether an agent can write the hooks: the folder is in one of <paramref name="trees"/>, the thread's own or not, or a hook in it is a
    /// link to a file there (<c>.git/hooks/pre-commit</c> to <c>scripts/pre-commit</c>, as projects without a hook manager do it).
    /// </summary>
    private static HooksReachable ReachableHooks(string folder, AgentTrees trees) =>
        trees.IsTop(folder) ? HooksReachable.WholeTree
        : trees.Contains(folder) || CommitHookNames.Append(PrePushHookName).Any(name => new FileInfo(Path.Combine(folder, name)).LinkTarget is not null && trees.Contains(Path.Combine(folder, name)))
            ? HooksReachable.Yes
        : HooksReachable.No;

    private enum HooksReachable
    {
        No,
        Yes,

        /// <summary>The hooks folder is the top of a tree.</summary>
        WholeTree,
    }

    private static bool IsExecutableFile(string path)
    {
        try
        {
            // Git runs a hook through a link too: both are followed. On Windows git runs any hook file it finds.
            return File.Exists(path) && (OperatingSystem.IsWindows() || (File.GetUnixFileMode(path) & AnyExecute) != 0);
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            // Not known: taken to run, so the user is asked.
            return true;
        }
    }

    /// <summary>
    /// A digest of everything in <paramref name="folder"/>: each entry's path, kind, mode and link target, and each file's content,
    /// links followed to a bounded depth. A missing folder has a fingerprint of its own. Null when it cannot be read whole.
    /// </summary>
    internal static string? Fingerprint(string folder)
    {
        using IncrementalHash digest = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        HookWalk walk = new(digest);
        try
        {
            FileSystemInfo root = new DirectoryInfo(folder);
            if (!root.Exists && root.LinkTarget is null)
            {
                walk.Add("missing");
            }
            else if (!walk.Folder(root, string.Empty, depth: 0))
            {
                return null;
            }
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            return null;
        }

        return "sha256:" + Convert.ToHexStringLower(digest.GetHashAndReset());
    }

    /// <summary>One fingerprint's walk, within its bounds.</summary>
    private sealed class HookWalk(IncrementalHash digest)
    {
        private int _entries;
        private long _bytes;

        public void Add(string line) => digest.AppendData(Encoding.UTF8.GetBytes(line + "\0"));

        /// <returns>False when a bound was passed.</returns>
        public bool Folder(FileSystemInfo folder, string at, int depth)
        {
            if (folder.LinkTarget is string folderTarget)
            {
                Add("L\0" + at + "\0" + folderTarget);
            }

            if (depth > MostHookDepth)
            {
                return false;
            }

            DirectoryInfo real = new(folder.FullName);
            foreach (FileSystemInfo entry in real.EnumerateFileSystemInfos().OrderBy(entry => entry.Name, StringComparer.Ordinal))
            {
                if (++_entries > MostHookEntries)
                {
                    return false;
                }

                string path = at + "/" + entry.Name;
                if (entry.LinkTarget is string target)
                {
                    Add("L\0" + path + "\0" + target);
                }

                if (Directory.Exists(entry.FullName))
                {
                    Add("D\0" + path);
                    if (!Folder(new DirectoryInfo(entry.FullName), path, depth + 1))
                    {
                        return false;
                    }
                }
                else if (File.Exists(entry.FullName))
                {
                    if (!ReadFile(entry.FullName, path))
                    {
                        return false;
                    }
                }
                else if (entry.LinkTarget is null)
                {
                    // A pipe, a socket or a device: named, never opened.
                    Add("O\0" + path);
                }
            }

            return true;
        }

        private bool ReadFile(string full, string path)
        {
            // A pipe or a device has no length and is never opened, so nothing here can be made to wait: it reads as empty, and is
            // still a new entry against the baseline.
            long length = new FileInfo(full).Length;
            _bytes += length;
            if (_bytes > MostHookBytes)
            {
                return false;
            }

            string content = length == 0 ? "empty" : Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(full)));
            UnixFileMode mode = OperatingSystem.IsWindows() ? UnixFileMode.None : File.GetUnixFileMode(full);
            Add("F\0" + path + "\0" + ((int)mode).ToString(System.Globalization.CultureInfo.InvariantCulture) + "\0" + content);
            return true;
        }
    }
}
