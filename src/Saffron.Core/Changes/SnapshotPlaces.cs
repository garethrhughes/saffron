using Saffron.Contracts.Threads;
using Saffron.Core.Diagnostics;
using Saffron.Core.Git;
using Saffron.Core.Storage;
using Saffron.Core.Threads;

namespace Saffron.Core.Changes;

/// <summary>Where a thread's snapshots are taken from and kept (feature 0005, sections 3.1 and 7.3).</summary>
internal static class SnapshotPlaces
{
    public const string StoreFolderName = "store.git";
    public const string IndexFileName = "index";

    private const string SameFolder = ".";
    private const string ParentFolder = "..";

    /// <summary>
    /// The place of a thread with this workspace, or null when it takes no snapshot (AC-9): a Scratchpad thread has no
    /// workspace, and a folder that is not a repository Saffron can use has no git folders recorded.
    /// </summary>
    public static SnapshotPlace? For(IAppPaths paths, WorkspaceRecord? workspace)
    {
        ArgumentNullException.ThrowIfNull(paths);
        if (workspace is not { GitDirectory: string gitDirectory, CommonDirectory: string commonDirectory })
        {
            return null;
        }

        string workTree = workspace.Kind == WorkspaceKind.Worktree ? ThreadEngine.WorktreeRoot(workspace) : workspace.RepositoryRoot ?? workspace.WorkingDirectory;
        string scope = Path.GetRelativePath(workTree, workspace.WorkingDirectory);
        if (Path.IsPathRooted(scope) || scope == ParentFolder || scope.StartsWith(ParentFolder + Path.DirectorySeparatorChar, StringComparison.Ordinal))
        {
            // The working folder is not under the work tree: nothing could be recorded as the thread's (O-6).
            return null;
        }

        string folder = paths.SnapshotDirectory(workspace.ThreadId);
        return new SnapshotPlace(
            workspace.ThreadId, Path.Combine(folder, StoreFolderName), Path.Combine(folder, IndexFileName), workTree, gitDirectory, commonDirectory,
            scope == SameFolder ? string.Empty : scope.Replace(Path.DirectorySeparatorChar, '/'));
    }
}
