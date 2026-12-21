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
    /// no way to turn them off that Saffron has seen work; with hooks run, one whose command reaches into the work tree is refused too.
    /// </summary>
    internal static bool ConfigHooksRefused(ConfigFacts config, bool runHooks, CommitPlace place) =>
        config.HasConfigHooks && (!runHooks || config.HookCommands.Any(command => WorkTreeReach.CommandReaches(command, place)));

    /// <summary>Whether a push with the user's hooks runs their <c>pre-push</c>: an executable one is in the effective hooks folder.</summary>
    internal static bool PrePushRuns(string? hooksPath, CommitPlace place) =>
        IsExecutableFile(Path.Combine(GitConfigScan.EffectiveHooksFolder(hooksPath, place.WorkTree) ?? Path.Combine(place.CommonDirectory, DefaultHooksFolder), PrePushHookName));

    /// <summary>
    /// What the hooks folder <paramref name="hooksPath"/> names (or the repository's own) holds for a commit or push at <paramref name="place"/>.
    /// With <paramref name="configHooks"/> (M-1), a hook defined in configuration is taken to run on both, whatever its event.
    /// </summary>
    internal static HooksFacts HooksOf(string? hooksPath, CommitPlace place, bool configHooks = false)
    {
        string folder = GitConfigScan.EffectiveHooksFolder(hooksPath, place.WorkTree) ?? Path.Combine(place.CommonDirectory, DefaultHooksFolder);
        bool prePush = configHooks || IsExecutableFile(Path.Combine(folder, PrePushHookName));
        bool willRun = prePush || CommitHookNames.Any(name => IsExecutableFile(Path.Combine(folder, name)));
        string? inside = GitConfigScan.HooksInsideTree(hooksPath, place.WorkTree);
        HooksFacts facts = inside switch
        {
            null => new HooksFacts(willRun, HooksFacts.Outside),
            GitConfigScan.WholeTree => new HooksFacts(willRun, Fingerprint: null, WholeTree: true),
            _ => new HooksFacts(willRun, Fingerprint(Path.Combine(place.WorkTree, inside)), InsideTree: inside.Replace('\\', '/')),
        };
        return facts with { PrePushWillRun = prePush };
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
