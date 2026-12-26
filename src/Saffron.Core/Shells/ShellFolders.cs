using System.Text;
using Saffron.Contracts.Shells;
using Saffron.Core.Diagnostics;

namespace Saffron.Core.Shells;

/// <summary>Where a shell of a thread would start, or why it can't (feature 0045, AC-2, AC-2a).</summary>
/// <param name="Folder">The user's (confidential).</param>
/// <param name="Id">What <paramref name="Folder"/> is; the default with a <paramref name="Refusal"/>.</param>
/// <param name="Finding">What the user is asked about first; null when there is nothing to ask.</param>
/// <param name="Found">For <see cref="ShellFolderFinding.Repository"/>: the thing that was found, so that an answer about another one isn't taken for this.</param>
internal sealed record ShellPlace(string Folder, FolderId Id, ShellRefusal? Refusal = null, ShellFolderFinding? Finding = null, FolderId Found = default)
{
    public static ShellPlace Refused(ShellRefusal reason) => new(string.Empty, default, reason);

    /// <summary>Its name alone: a log or an exception must never hold the folder.</summary>
    public override string ToString() => nameof(ShellPlace);
}

/// <summary>Looks at a folder before a shell starts in it, without running git and without following a link (feature 0045, AC-2a).</summary>
internal static class ShellFolders
{
    private const string GitName = ".git";
    private const string GitLinkPrefix = "gitdir:";
    private const long MostLinkBytes = 16 * 1024;

    /// <param name="root">The thread's working folder.</param>
    /// <param name="recorded">What <paramref name="root"/> was when the thread, or its project, recorded it; null when it records none.</param>
    /// <param name="below">A folder below <paramref name="root"/> to start in instead, as a command's record names it; null or empty for <paramref name="root"/>.</param>
    /// <param name="isOwn">Whether a <c>.git</c> at that path is the thread's own protected repository's.</param>
    public static ShellPlace Look(string root, FolderId? recorded, string? below, Func<string, bool> isOwn, IFileIdentityReader files)
    {
        List<string> chain = [Path.TrimEndingDirectorySeparator(root)];
        foreach (string part in (below ?? string.Empty).Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            if (part is "." or "..")
            {
                return ShellPlace.Refused(ShellRefusal.FolderChanged);
            }

            chain.Add(Path.Combine(chain[^1], part));
        }

        FolderId id = default;
        foreach (string folder in chain)
        {
            if (files.Lookup(folder) is not { Identity: FileIdentity identity })
            {
                return ShellPlace.Refused(ShellRefusal.FolderGone);
            }

            id = new FolderId(identity.Device, identity.Inode);
            if (!identity.IsDirectory || identity.IsLink || (folder == chain[0] && recorded is FolderId first && id != first))
            {
                return ShellPlace.Refused(ShellRefusal.FolderChanged);
            }
        }

        // git looks from the folder upwards, so one in between counts as the folder's own does.
        ShellPlace place = new(chain[^1], id);
        bool couldNotTell = false;
        for (int at = chain.Count - 1; at >= 0; at--)
        {
            (ShellFolderFinding? finding, FolderId found) = RepositoryAt(chain[at], isOwn, files);
            if (finding == ShellFolderFinding.Repository)
            {
                return place with { Finding = finding, Found = found };
            }

            couldNotTell |= finding is not null;
        }

        return couldNotTell ? place with { Finding = ShellFolderFinding.CouldNotTell } : place;
    }

    /// <summary>Whether <paramref name="gitPath"/>, a <c>.git</c>, is <paramref name="gitDirectory"/> or the file that names it, as a linked worktree's and a submodule's is.</summary>
    public static bool Leads(string gitPath, string? gitDirectory, IFileIdentityReader files)
    {
        if (gitDirectory is null || files.Read(gitPath) is not { IsLink: false } identity)
        {
            return false;
        }

        if (identity.IsDirectory)
        {
            return files.Read(gitDirectory) is { IsDirectory: true } own && own.Device == identity.Device && own.Inode == identity.Inode;
        }

        if (files.ReadSmallRegularFile(gitPath, MostLinkBytes) is not byte[] bytes)
        {
            return false;
        }

        string text = Encoding.UTF8.GetString(bytes).TrimEnd('\n', '\r');
        if (!text.StartsWith(GitLinkPrefix, StringComparison.Ordinal) || text.Contains('\n', StringComparison.Ordinal))
        {
            return false;
        }

        string named = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(gitPath)!, text[GitLinkPrefix.Length..].Trim()));
        return files.Read(named) is { IsDirectory: true, IsLink: false } target && files.Read(gitDirectory) is { } expected
            && target.Device == expected.Device && target.Inode == expected.Inode;
    }

    private static (ShellFolderFinding? Finding, FolderId Found) RepositoryAt(string folder, Func<string, bool> isOwn, IFileIdentityReader files)
    {
        string gitPath = Path.Combine(folder, GitName);
        FileLookup git = files.Lookup(gitPath);
        if (git.Identity is FileIdentity identity)
        {
            if (!isOwn(gitPath))
            {
                return (ShellFolderFinding.Repository, new FolderId(identity.Device, identity.Inode));
            }
        }
        else if (!git.IsAbsent)
        {
            return (ShellFolderFinding.CouldNotTell, default);
        }

        // The folder itself, as git tells one: a HEAD, with the objects and references in it or elsewhere.
        FileLookup head = files.Lookup(Path.Combine(folder, "HEAD"));
        FileLookup[] parts = [head, files.Lookup(Path.Combine(folder, "objects")), files.Lookup(Path.Combine(folder, "refs")), files.Lookup(Path.Combine(folder, "commondir"))];
        if (head.Identity is FileIdentity found && ((parts[1].Identity is not null && parts[2].Identity is not null) || parts[3].Identity is not null))
        {
            return (ShellFolderFinding.Repository, new FolderId(found.Device, found.Inode));
        }

        return (parts.Any(part => part is { Identity: null, IsAbsent: false }) ? ShellFolderFinding.CouldNotTell : null, default);
    }
}
