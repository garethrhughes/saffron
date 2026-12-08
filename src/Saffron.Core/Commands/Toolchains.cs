namespace Saffron.Core.Commands;

/// <summary>
/// The toolchain folders a command's sandbox binds read-only (ADR 0059): the folders the user listed in Saffron's own
/// settings, never a project's file. The sandbox checks each against its deny list when it builds the command's mounts,
/// and leaves out every one it refuses.
/// </summary>
/// <param name="HomeDirectory">The home folder the policy hides: every listed folder must be inside it.</param>
/// <param name="DataDirectory">Saffron's data folder: never bound, nor a folder holding it.</param>
/// <param name="Folders">Absolute, in the user's order.</param>
public sealed record ToolchainRequest(string HomeDirectory, string DataDirectory, IReadOnlyList<string> Folders)
{
    /// <summary>
    /// The provider runtimes' own folders (their logins and credentials, R-014), as the heads name them from the adapters:
    /// denied as the deny list's folders are. A vendor's folder name is written only in its adapter.
    /// </summary>
    public IReadOnlyList<string> RuntimeFolders { get; init; } = [];

    /// <summary>
    /// The folders Saffron's commands can write (infosec F-2): the registered project folders, the worktree root, the
    /// Scratchpad and the command's own working folder. A listed folder that is, is inside, or holds one is refused: bound
    /// read-only, it would let one thread's commands put programs on every other thread's PATH, or show other repositories.
    /// </summary>
    public IReadOnlyList<string> WritableFolders { get; init; } = [];
}

/// <summary>Why the sandbox will not bind a listed folder (ADR 0059, point 3).</summary>
public enum ToolchainRefusalKind
{
    /// <summary>Not there, not a folder, or not a full path.</summary>
    NotFound,

    /// <summary>Not inside the home folder: only home folders are listed; anything else hidden stays hidden.</summary>
    OutsideHome,

    /// <summary>The home folder itself.</summary>
    Home,

    /// <summary>On the deny list, inside a folder on it or inside a masked key store, or a link that leads into one.</summary>
    Denied,

    /// <summary>Holds a folder on the deny list.</summary>
    HoldsDenied,

    /// <summary>A folder commands can write (a project, a worktree, the Scratchpad), inside one, or a link that leads into one.</summary>
    Writable,

    /// <summary>Holds a folder commands can write: bound, it would show other repositories to every command.</summary>
    HoldsWritable,

    /// <summary>The path holds a colon, which would split it on the search path.</summary>
    BadPath,
}

/// <param name="Denied">The path that refused it: the deny-list or masked path for <see cref="ToolchainRefusalKind.Denied"/> and <see cref="ToolchainRefusalKind.HoldsDenied"/>, the folder commands can write for <see cref="ToolchainRefusalKind.Writable"/> and <see cref="ToolchainRefusalKind.HoldsWritable"/>.</param>
public sealed record ToolchainRefusal(ToolchainRefusalKind Kind, string? Denied = null);

/// <summary>What the settings say of each refusal: Core's plain sentences, with the home folder shown as <c>~</c>.</summary>
public static class ToolchainMessages
{
    public static string For(ToolchainRefusal refusal, string? homeDirectory)
    {
        ArgumentNullException.ThrowIfNull(refusal);
        string denied = refusal.Denied is string path ? Tilde(path, homeDirectory) : string.Empty;
        return refusal.Kind switch
        {
            ToolchainRefusalKind.NotFound => "Not found: commands don't see it.",
            ToolchainRefusalKind.OutsideHome => "Not in your home folder: only folders in your home folder can be listed.",
            ToolchainRefusalKind.Home => "This is your home folder: commands never see all of it.",
            ToolchainRefusalKind.Denied => $"Refused: it is, or leads into, {denied}, which commands never see.",
            ToolchainRefusalKind.HoldsDenied => $"Refused: it holds {denied}, which commands never see.",
            ToolchainRefusalKind.Writable => $"Refused: it is, or leads into, {denied}, which commands can change.",
            ToolchainRefusalKind.HoldsWritable => $"Refused: it holds {denied}, which commands can change, and would show your other repositories to every command.",
            ToolchainRefusalKind.BadPath => "Refused: a path with a colon (:) can't go on the list of folders commands find programs in.",
            _ => "Refused.",
        };
    }

    /// <summary><paramref name="path"/> with the home folder written as <c>~</c>.</summary>
    public static string Tilde(string path, string? homeDirectory)
    {
        ArgumentNullException.ThrowIfNull(path);
        if (string.IsNullOrEmpty(homeDirectory))
        {
            return path;
        }

        string home = Path.TrimEndingDirectorySeparator(homeDirectory);
        return string.Equals(path, home, StringComparison.Ordinal) ? "~"
            : path.StartsWith(home + "/", StringComparison.Ordinal) ? "~" + path[home.Length..]
            : path;
    }
}
