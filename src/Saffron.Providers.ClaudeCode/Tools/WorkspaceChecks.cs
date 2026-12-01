using Saffron.Contracts.Threads;
using Saffron.Core.Diagnostics;
using Saffron.Core.Providers;

namespace Saffron.Providers.ClaudeCode.Tools;

/// <summary>Why a project turn's folder is not as recorded (feature 0004, section 5.6).</summary>
internal sealed record WorkspaceRefusal(RunErrorKind Kind, string Code);

/// <summary>
/// The checks before a project turn's spawn (feature 0004, section 5.6), read without following links through
/// <see cref="IFileIdentityReader"/>. The Scratchpad keeps 2a's placeholder check instead: its folder is made by Core
/// just before the turn, so these add nothing there (departure X2c-B5).
/// </summary>
internal static class WorkspaceChecks
{
    public const string WorkspaceMissing = "workspace_missing";
    public const string WorkspaceChanged = "workspace_changed";
    public const string FolderLinkUnsafe = "folder_link_unsafe";

    /// <summary>The names the CLI writes into or reads from its working folder that must not be links (section 5.2, point 2; V2c-2).</summary>
    public static IReadOnlyList<string> NoLinks { get; } = [".claude", ".git", "node_modules", ".mcp.json"];

    private const string GitLinkPrefix = "gitdir:";

    private const string WorktreesFolder = "worktrees";

    /// <summary>Null when the folder may be started in; otherwise why not.</summary>
    /// <param name="readLink">Reads a worktree's <c>.git</c> file: its text, or null when it cannot be read.</param>
    public static WorkspaceRefusal? Check(FolderPolicy folder, IFileIdentityReader files, Func<string, string?> readLink)
    {
        ArgumentNullException.ThrowIfNull(folder);
        ArgumentNullException.ThrowIfNull(files);
        ArgumentNullException.ThrowIfNull(readLink);
        if (!IsFolderWithNoLinkOnTheWay(folder.WorkingDirectory, files))
        {
            return new WorkspaceRefusal(RunErrorKind.WorkspaceMissing, WorkspaceMissing);
        }

        foreach (string name in NoLinks)
        {
            if (files.Lookup(Path.Combine(folder.WorkingDirectory, name)) is not { IsAbsent: true } and not { Identity.IsLink: false })
            {
                return new WorkspaceRefusal(RunErrorKind.FolderUnsafe, FolderLinkUnsafe);
            }
        }

        // A denyWrite entry for a path that does not exist has no effect (CLI docs, sandboxing).
        foreach (string protectedFolder in folder.WriteProtected)
        {
            if (files.Lookup(protectedFolder) is not { Identity: { IsDirectory: true, IsLink: false } })
            {
                return new WorkspaceRefusal(RunErrorKind.WorkspaceMissing, WorkspaceChanged);
            }
        }

        return folder.Kind == FolderKind.Worktree && !WorktreeLinkIntact(folder, files, readLink)
            ? new WorkspaceRefusal(RunErrorKind.WorkspaceMissing, WorkspaceChanged)
            : null;
    }

    /// <summary>The folder and every folder above it are folders, none a link: what the turn starts in is the path it was given.</summary>
    private static bool IsFolderWithNoLinkOnTheWay(string path, IFileIdentityReader files)
    {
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
    private static bool WorktreeLinkIntact(FolderPolicy folder, IFileIdentityReader files, Func<string, string?> readLink)
    {
        string? gitDirectory = folder.WriteProtected.FirstOrDefault(candidate =>
            Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(candidate)) is string parent
            && Path.GetFileName(parent) == WorktreesFolder
            && Path.GetDirectoryName(parent) is string common
            && folder.WriteProtected.Contains(common, StringComparer.Ordinal));
        if (gitDirectory is null)
        {
            return false;
        }

        string thread = Path.GetFileName(Path.TrimEndingDirectorySeparator(gitDirectory));
        string? root = Path.TrimEndingDirectorySeparator(folder.WorkingDirectory);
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
