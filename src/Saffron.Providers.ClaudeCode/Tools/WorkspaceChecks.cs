using Saffron.Contracts.Threads;
using Saffron.Core.Diagnostics;
using Saffron.Core.Projects;
using Saffron.Core.Providers;

namespace Saffron.Providers.ClaudeCode.Tools;

/// <summary>Why a project turn's folder is not as recorded (feature 0004, section 5.6).</summary>
internal sealed record WorkspaceRefusal(RunErrorKind Kind, string Code);

/// <summary>
/// The checks before a project turn's spawn (feature 0004, section 5.6), read without following links through
/// <see cref="IFileIdentityReader"/>. The Scratchpad keeps 2a's placeholder check instead: its folder is made by Core
/// just before the turn, so these add nothing there (departure X2c-B5). The engine asks the same of a step it runs itself
/// (<see cref="WorkspaceFolderChecks"/>).
/// </summary>
internal static class WorkspaceChecks
{
    public const string WorkspaceMissing = "workspace_missing";
    public const string WorkspaceChanged = "workspace_changed";
    public const string FolderLinkUnsafe = "folder_link_unsafe";

    /// <summary>The names the CLI writes into or reads from its working folder that must not be links (section 5.2, point 2; V2c-2).</summary>
    public static IReadOnlyList<string> NoLinks { get; } = [".claude", ".git", "node_modules", ".mcp.json"];

    /// <summary>Null when the folder may be started in; otherwise why not.</summary>
    /// <param name="readLink">Reads a worktree's <c>.git</c> file: its text, or null when it cannot be read.</param>
    public static WorkspaceRefusal? Check(FolderPolicy folder, IFileIdentityReader files, Func<string, string?> readLink)
    {
        ArgumentNullException.ThrowIfNull(folder);
        ArgumentNullException.ThrowIfNull(files);
        ArgumentNullException.ThrowIfNull(readLink);
        if (!WorkspaceFolderChecks.IsFolderWithNoLinkOnTheWay(folder.WorkingDirectory, files))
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

        return folder.Kind == FolderKind.Worktree && !WorkspaceFolderChecks.WorktreeLinkIntact(folder.WorkingDirectory, folder.WriteProtected, files, readLink)
            ? new WorkspaceRefusal(RunErrorKind.WorkspaceMissing, WorkspaceChanged)
            : null;
    }
}
