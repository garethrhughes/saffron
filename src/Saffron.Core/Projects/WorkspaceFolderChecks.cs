using Saffron.Core.Diagnostics;

namespace Saffron.Core.Projects;

/// <summary>
/// Whether a project turn's folder is still the folder it was recorded as (feature 0004, section 5.6), read without following links
/// through <see cref="IFileIdentityReader"/>. Asked by the adapter before it starts an agent, and by the engine before it runs a
/// workflow's own step or begins a queued thread (feature 0037, infosec L-1), so a folder swapped for a link is followed by neither.
/// </summary>
public static class WorkspaceFolderChecks
{
    private const string GitLinkPrefix = "gitdir:";

    private const string WorktreesFolder = "worktrees";

    /// <summary>The folder and every folder above it are folders, none a link: what the turn starts in is the path it was given.</summary>
    public static bool IsFolderWithNoLinkOnTheWay(string path, IFileIdentityReader files)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(files);
        if (!Path.IsPathFullyQualified(path))
        {
            return false;
        }

        for (string? current = Path.TrimEndingDirectorySeparator(path); current is not null && current != Path.GetPathRoot(current); current = Path.GetDirectoryName(current))
        {
            if (files.Lookup(current) is not { Identity: { IsDirectory: true, IsLink: false } })
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// The worktree's <c>.git</c> is a regular file whose <c>gitdir:</c> line names its own administrative folder exactly:
    /// a write-protected <c>&lt;common&gt;/worktrees/&lt;thread&gt;</c> whose common dir is write-protected too, and whose
    /// name is the worktree folder's (git names it after the worktree's basename, which is the thread id). The worktree
    /// root is the working folder or, for a project opened at a subfolder (D-14), the nearest folder above it so named.
    /// </summary>
    /// <param name="readLink">Reads the <c>.git</c> file: its text, or null when it cannot be read.</param>
    public static bool WorktreeLinkIntact(string workingDirectory, IReadOnlyList<string> writeProtected, IFileIdentityReader files, Func<string, string?> readLink)
    {
        ArgumentNullException.ThrowIfNull(workingDirectory);
        ArgumentNullException.ThrowIfNull(writeProtected);
        ArgumentNullException.ThrowIfNull(files);
        ArgumentNullException.ThrowIfNull(readLink);
        string? gitDirectory = writeProtected.FirstOrDefault(candidate =>
            Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(candidate)) is string parent
            && Path.GetFileName(parent) == WorktreesFolder
            && Path.GetDirectoryName(parent) is string common
            && writeProtected.Contains(common, StringComparer.Ordinal));
        if (gitDirectory is null)
        {
            return false;
        }

        string thread = Path.GetFileName(Path.TrimEndingDirectorySeparator(gitDirectory));
        string? root = Path.TrimEndingDirectorySeparator(workingDirectory);
        while (root is not null && Path.GetFileName(root) != thread)
        {
            root = Path.GetDirectoryName(root);
        }

        if (root is null)
        {
            return false;
        }

        string link = Path.Combine(root, ".git");
        if (files.Lookup(link) is not { Identity: { IsRegularFile: true, IsLink: false } })
        {
            return false;
        }

        string? text = readLink(link);
        if (text is null)
        {
            return false;
        }

        string[] lines = text.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        return lines.Length == 1
            && lines[0].StartsWith(GitLinkPrefix, StringComparison.Ordinal)
            && string.Equals(lines[0][GitLinkPrefix.Length..].Trim(), gitDirectory, StringComparison.Ordinal);
    }
}
