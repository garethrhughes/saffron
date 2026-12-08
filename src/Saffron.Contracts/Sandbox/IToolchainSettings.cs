namespace Saffron.Contracts.Sandbox;

/// <summary>
/// The toolchain folders agent commands may read (ADR 0059): folders in the home folder, bound read-only into Saffron's
/// command sandbox. The list lives only in the user's own Saffron settings; no project file can add to it. Until the user
/// changes it, it is the folders Saffron detected (<c>~/.dotnet</c>, <c>~/.nuget/packages</c>, <c>~/.asdf</c>, where they exist).
/// </summary>
public interface IToolchainSettings
{
    /// <summary>The list as it stands, each folder with the reason the sandbox refuses it, if it does.</summary>
    Task<ToolchainList> ReadAsync(CancellationToken cancellationToken);

    /// <summary>Adds <paramref name="path"/> (a full path, or one starting <c>~/</c>) to the end of the list; a path already there is left where it is.</summary>
    Task<ToolchainList> AddAsync(string path, CancellationToken cancellationToken);

    /// <summary>Takes <paramref name="path"/> off the list, as <see cref="ToolchainFolderRow.Path"/> gives it.</summary>
    Task<ToolchainList> RemoveAsync(string path, CancellationToken cancellationToken);
}

/// <param name="Folders">In the user's order.</param>
/// <param name="Detected">The user has not changed the list: these are the folders Saffron found.</param>
/// <param name="Problem">Why the last path given to add was not added; null when it was, or for a read.</param>
public sealed record ToolchainList(IReadOnlyList<ToolchainFolderRow> Folders, bool Detected, string? Problem = null);

/// <param name="Path">The full path, as stored.</param>
/// <param name="Shown">The path with the home folder written as <c>~</c>.</param>
/// <param name="Refusal">Why the sandbox will not bind it, in a sentence; null when it binds it.</param>
public sealed record ToolchainFolderRow(string Path, string Shown, string? Refusal);
