using Saffron.Core.Providers;

namespace Saffron.Providers.ClaudeCode.Tools;

/// <summary>
/// The folder a turn's tools are held to (feature 0004, section 5.1): its working folder, which protected set applies,
/// and the folders no tool may touch.
/// </summary>
/// <param name="Kind">Scratchpad, Worktree or Checkout: which protected set applies.</param>
/// <param name="WriteProtected">
/// Absolute folders commands may not write: the git dir, the common dir, a hooks folder. A file tool in any of them is
/// refused as <see cref="ToolVerdict.Repository"/>, reads included (section 5.1).
/// </param>
/// <param name="ReadOnly">
/// Absolute folders outside the working folder that Read, Grep and Glob may reach and nothing may write: the thread's
/// skills (feature 0007, section 4; V3a-3). Empty for a thread with no skill.
/// </param>
public sealed record FolderPolicy(string WorkingDirectory, FolderKind Kind, IReadOnlyList<string> WriteProtected, IReadOnlyList<string>? ReadOnly = null)
{
    public IReadOnlyList<string> ReadOnlyFolders => ReadOnly ?? [];

    /// <summary>
    /// Whether the CLI of the turn is known to run a Grep with the filter Saffron changed (ADR 0081); <see cref="For"/> says so by its version.
    /// Without it, a filter that is not of file types only is refused.
    /// </summary>
    public bool FiltersProven { get; init; } = true;

    public static FolderPolicy Scratchpad(string workingDirectory) => new(workingDirectory, FolderKind.Scratchpad, []);

    public static FolderPolicy For(TurnRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return new FolderPolicy(request.WorkingDirectory, request.Folder, request.WriteProtectedDirectories, request.SkillsDirectory is string skills ? [skills] : [])
        {
            FiltersProven = ClaudeCodeProvider.LeavesOutGitFolders(request.Runtime?.Version),
        };
    }

    /// <summary>The write-protected folders inside the working folder that are not git folders: a tree hooks folder (section 5.4), relative, '/'-separated.</summary>
    public IReadOnlyList<string> HooksFolders() =>
        [.. WriteProtected.Select(folder => RelativeInside(folder, WorkingDirectory)).OfType<string>().Where(relative => !FolderToolPolicy.HasGitPart(relative))];

    /// <summary><paramref name="path"/> relative to <paramref name="folder"/> when it is strictly inside it, by text; else null.</summary>
    internal static string? RelativeInside(string path, string folder)
    {
        string trimmed = Path.TrimEndingDirectorySeparator(folder);
        string candidate = Path.TrimEndingDirectorySeparator(path);
        if (!candidate.StartsWith(trimmed + Path.DirectorySeparatorChar, StringComparison.Ordinal))
        {
            return null;
        }

        string relative = candidate[(trimmed.Length + 1)..].Replace(Path.DirectorySeparatorChar, '/');
        return relative.Split('/').Any(part => part is ".." or "." or "") ? null : relative;
    }
}
