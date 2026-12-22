using Saffron.Core.Diagnostics;
using Saffron.Core.Git;

namespace Saffron.Git;

/// <summary>
/// Every folder of a repository an agent can write: the work tree a command runs in, the project's checkout, and each other worktree the
/// repository lists, since another thread may be working in any of them. The git folders are not among them: Saffron's sandbox keeps
/// agents out of those. Read from disk once, when made. Paths are never logged.
/// </summary>
internal sealed class AgentTrees
{
    private const string GitFolderName = ".git";
    private const string WorktreesFolder = "worktrees";

    /// <summary>A worktree's <c>gitdir</c> is one line with one path; anything longer is not git's.</summary>
    private const long MostLinkBytes = 8 * 1024;

    private readonly Folder[] _tops;
    private readonly Folder[] _gitFolders;

    private AgentTrees(string runsIn, IReadOnlyList<string> checkouts, Folder[] tops, Folder[] gitFolders)
    {
        RunsIn = runsIn;
        Checkouts = checkouts;
        _tops = tops;
        _gitFolders = gitFolders;
    }

    /// <summary>The top of the work tree git runs in: what a relative path in its configuration is taken from.</summary>
    public string RunsIn { get; }

    /// <summary>The project's checkout, as far as it is known.</summary>
    public IReadOnlyList<string> Checkouts { get; }

    public static AgentTrees Of(CommitPlace place)
    {
        ArgumentNullException.ThrowIfNull(place);
        return Of(place.WorkTree, place.GitDirectory, place.CommonDirectory, place.Checkout);
    }

    /// <param name="checkout">The project's top folder when the caller knows it: git cannot name it when the git folder is kept elsewhere.</param>
    public static AgentTrees Of(string workTree, string gitDirectory, string commonDirectory, string? checkout)
    {
        ArgumentNullException.ThrowIfNull(workTree);
        ArgumentNullException.ThrowIfNull(gitDirectory);
        ArgumentNullException.ThrowIfNull(commonDirectory);
        string common = Path.TrimEndingDirectorySeparator(commonDirectory);
        List<string> checkouts = [];
        if (checkout is not null)
        {
            checkouts.Add(Path.TrimEndingDirectorySeparator(checkout));
        }

        if (Path.GetFileName(common) == GitFolderName && Path.GetDirectoryName(common) is string parent)
        {
            checkouts.Add(parent);
        }

        string runsIn = Path.TrimEndingDirectorySeparator(workTree);
        Folder[] tops = [.. new[] { runsIn }.Concat(checkouts).Concat(Listed(common)).Distinct(StringComparer.Ordinal).Select(Folder.At)];
        Folder[] gitFolders = [.. new[] { common, Path.TrimEndingDirectorySeparator(gitDirectory) }.Distinct(StringComparer.Ordinal).Select(Folder.At)];
        return new AgentTrees(runsIn, checkouts, tops, gitFolders);
    }

    /// <summary>The same folders, for a command that runs in <paramref name="folder"/>.</summary>
    public AgentTrees At(string folder) => new(folder, Checkouts, _tops, _gitFolders);

    /// <summary>
    /// <paramref name="fullPath"/> is one of the folders or inside it, and not in a git folder there: as written, or once every link on the
    /// way is followed, each <c>..</c> taken from where the links before it lead, or one of those links is there, which an agent could point elsewhere. A path that cannot be resolved counts as inside.
    /// </summary>
    public bool Contains(string fullPath)
    {
        ArgumentNullException.ThrowIfNull(fullPath);
        string full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(fullPath));
        List<string> links = [];
        return Holds(full, folder => folder.Written) || FolderPaths.Resolved(Path.TrimEndingDirectorySeparator(fullPath), links.Add) is not string real || links.Append(real).Any(place => Holds(place, folder => folder.Real));
    }

    /// <summary><paramref name="fullPath"/> is the top of one of the folders, as written or resolved.</summary>
    public bool IsTop(string fullPath)
    {
        ArgumentNullException.ThrowIfNull(fullPath);
        string full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(fullPath));
        string? real = FolderPaths.Resolved(full);
        return _tops.Any(top => top.Written == full || (real is not null && top.Real == real));
    }

    // A git folder counts only for the tree that holds it: a worktree may itself be kept inside a bare repository's folder.
    private bool Holds(string path, Func<Folder, string?> form) =>
        _tops.Any(top => form(top) is string tree && Under(path, tree)
            && !_gitFolders.Any(git => form(git) is string folder && Under(folder, tree) && Under(path, folder)));

    /// <summary>The worktrees git's own record lists. One whose folder is gone is still named: it could be made again.</summary>
    private static List<string> Listed(string common)
    {
        List<string> found = [];
        DirectoryInfo records = new(Path.Combine(common, WorktreesFolder));
        try
        {
            if (!records.Exists)
            {
                return found;
            }

            foreach (DirectoryInfo record in records.EnumerateDirectories())
            {
                FileInfo link = new(Path.Combine(record.FullName, "gitdir"));
                if (link.Exists && link.Length <= MostLinkBytes)
                {
                    // `<worktree>/.git`, relative to the record when the user has git write relative links.
                    string file = Path.GetFullPath(File.ReadAllText(link.FullName).Trim(), record.FullName);
                    if (Path.GetFileName(file) == GitFolderName && Path.GetDirectoryName(file) is string top)
                    {
                        found.Add(top);
                    }
                }
            }
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException or ArgumentException)
        {
            // Git reads the same records: one it cannot read is no worktree of a thread. Those found are kept.
        }

        return found;
    }

    private static bool Under(string path, string folder) =>
        string.Equals(path, folder, StringComparison.Ordinal) || path.StartsWith(Path.EndsInDirectorySeparator(folder) ? folder : folder + Path.DirectorySeparatorChar, StringComparison.Ordinal);

    /// <summary>A folder as written and with its links followed; <c>Real</c> is null when it cannot be read, by an agent of the user's no more than by Saffron.</summary>
    private sealed record Folder(string Written, string? Real)
    {
        public static Folder At(string path) => new(path, FolderPaths.Resolved(path));
    }
}
