using System.Text;
using Saffron.Core.Diagnostics;

namespace Saffron.Git;

/// <summary>What Saffron's own look at every listed path decided (feature 0005, section 3.4, step 6). Paths are relative to the work tree's top, '/'-separated.</summary>
/// <param name="Add">Regular files within the size bound, and links: for command 8.</param>
/// <param name="Remove">Tracked paths that are no longer a file or a link there: for command 7.</param>
/// <param name="AddBytes">The sizes of the regular files in <paramref name="Add"/>, summed.</param>
internal sealed record VettedPaths(IReadOnlyList<string> Add, IReadOnlyList<string> Remove, int TooLarge, int Nested, int Other, long AddBytes);

/// <summary>
/// Saffron looks at every path itself before git is given it (feature 0005, D-5; section 3.4, step 6): the path's own
/// identity without following a link, and every folder on the way to it, which must be a real folder. Git is never
/// handed a folder, a special file, a file over the size bound, a file that cannot be read, or a path behind a link.
/// </summary>
internal sealed class PathVetting(IFileIdentityReader files, string workTree, long mostFileBytes, bool ownedFilesOnly = false)
{
    private const string GitEntry = ".git";
    private const string ShortGitEntry = "git~1";
    private const uint OwnerRead = 0x100;
    private const uint OthersRead = 0x24;

    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    private readonly Dictionary<string, Found> _folders = new(StringComparer.Ordinal);
    private readonly HashSet<string> _seen = new(StringComparer.Ordinal);
    private readonly List<string> _add = [];
    private readonly List<string> _remove = [];
    private int _tooLarge;
    private int _nested;
    private int _other;
    private long _addBytes;

    private enum Found
    {
        Missing,
        RegularFile,
        Link,
        Folder,
        Special,
        TooLarge,
        Unreadable,
        NotAllowed,
    }

    public VettedPaths Result => new(_add, _remove, _tooLarge, _nested, _other, _addBytes);

    /// <summary>A path the private index tracks and <c>diff-files</c> listed as changed.</summary>
    public void Tracked(ReadOnlySpan<byte> path)
    {
        if (Decode(path) is not string relative)
        {
            return;
        }

        switch (Look(relative, out long size))
        {
            case Found.RegularFile:
                _addBytes += size;
                _add.Add(relative);
                break;
            case Found.Link:
                _add.Add(relative);
                break;
            case Found.TooLarge:
                // Skipped: the index keeps what it had.
                _tooLarge++;
                break;
            case Found.Missing or Found.Folder or Found.Special:
                // Z2d-1: every removal is forced, so a path behind a link that replaced a folder can go too.
                _remove.Add(relative);
                break;
            default:
                _other++;
                break;
        }
    }

    /// <summary>A path <c>ls-files --others</c> listed: untracked and not ignored. One ending in <c>/</c> is a nested repository or a folder git did not descend into.</summary>
    public void Untracked(ReadOnlySpan<byte> path)
    {
        if (path.Length > 0 && path[^1] == (byte)'/')
        {
            _nested++;
            return;
        }

        if (Decode(path) is not string relative)
        {
            return;
        }

        switch (Look(relative, out long size))
        {
            case Found.RegularFile:
                _addBytes += size;
                _add.Add(relative);
                break;
            case Found.Link:
                _add.Add(relative);
                break;
            case Found.TooLarge:
                _tooLarge++;
                break;
            case Found.Folder:
                _nested++;
                break;
            case Found.Missing:
                break;
            default:
                _other++;
                break;
        }
    }

    /// <summary>The path as text, once. Null when it was already looked at, or is not valid UTF-8 (counted: it cannot be handed back to git through .NET).</summary>
    private string? Decode(ReadOnlySpan<byte> path)
    {
        string relative;
        try
        {
            relative = StrictUtf8.GetString(path);
        }
        catch (ArgumentException)
        {
            // Taken as a set too: the same bytes listed twice count once.
            if (_seen.Add("\0" + Convert.ToHexString(path)))
            {
                _other++;
            }

            return null;
        }

        return _seen.Add(relative) ? relative : null;
    }

    private Found Look(string relative, out long size)
    {
        size = 0;
        string[] parts = relative.Split('/');
        if (parts.Any(part => part.Length == 0 || part is "." or ".." || GitRefuses(part)) || relative.Contains('\0', StringComparison.Ordinal))
        {
            return Found.NotAllowed;
        }

        string folder = workTree;
        for (int index = 0; index < parts.Length - 1; index++)
        {
            folder = Path.Combine(folder, parts[index]);
            Found parent = Folder(folder);
            if (parent != Found.Folder)
            {
                // A link, a file or nothing where a folder was: the path counts as missing. A folder that cannot be read: not known.
                return parent == Found.Unreadable ? Found.Unreadable : Found.Missing;
            }
        }

        FileLookup lookup = files.Lookup(Path.Combine(folder, parts[^1]));
        if (lookup.Identity is not FileIdentity identity)
        {
            return lookup.IsAbsent ? Found.Missing : Found.Unreadable;
        }

        if (identity.IsLink)
        {
            return Found.Link;
        }

        if (identity.IsDirectory)
        {
            return Found.Folder;
        }

        if (!identity.IsRegularFile)
        {
            return Found.Special;
        }

        if (identity.Size > mostFileBytes)
        {
            return Found.TooLarge;
        }

        if (!CanRead(identity))
        {
            return Found.Unreadable;
        }

        size = identity.Size;
        return Found.RegularFile;
    }

    /// <summary>
    /// Git's own rule for a path it will not put in an index (<c>verify_path</c>, with <c>core.protectNTFS</c>, which is
    /// on by default on every platform; V2d-17): a part that is <c>.git</c>, or that another file system would read as
    /// it. That is <c>.git</c> or <c>git~1</c> in any case, followed by nothing but spaces and dots, or by a colon; and
    /// the same after a backslash, which is a separator there. Handed such a path, command 8 prints "Ignoring path" and
    /// exits 0, so the file would be in no snapshot and in no count (infosec F-1).
    /// </summary>
    internal static bool GitRefuses(string part)
    {
        int start = 0;
        while (true)
        {
            if (IsGitFolderName(part.AsSpan(start)))
            {
                return true;
            }

            int backslash = part.IndexOf('\\', start);
            if (backslash < 0)
            {
                return false;
            }

            start = backslash + 1;
        }
    }

    /// <summary><c>is_ntfs_dotgit</c>: the name at the start of <paramref name="text"/>, up to its end, a backslash or a colon.</summary>
    private static bool IsGitFolderName(ReadOnlySpan<char> text)
    {
        int length = text.StartsWith(GitEntry, StringComparison.OrdinalIgnoreCase) ? GitEntry.Length
            : text.StartsWith(ShortGitEntry, StringComparison.OrdinalIgnoreCase) ? ShortGitEntry.Length
            : -1;
        if (length < 0)
        {
            return false;
        }

        foreach (char character in text[length..])
        {
            if (character is '\\' or ':')
            {
                return true;
            }

            if (character is not ('.' or ' '))
            {
                return false;
            }
        }

        return true;
    }

    private Found Folder(string path)
    {
        if (_folders.TryGetValue(path, out Found known))
        {
            return known;
        }

        FileLookup lookup = files.Lookup(path);
        Found found = lookup.Identity is not FileIdentity identity ? (lookup.IsAbsent ? Found.Missing : Found.Unreadable)
            : identity.IsDirectory && !identity.IsLink ? Found.Folder
            : Found.Missing;
        _folders[path] = found;
        return found;
    }

    /// <summary>
    /// Whether git, running as this user, can open the file: handed one it cannot, <c>update-index</c> fails the whole
    /// call (V2d-6). Read from the mode, never by opening the file (an open could block on what was swapped in). For a
    /// file of another owner the group is not resolved: any read bit for others or the group passes, and when
    /// <c>ownedFilesOnly</c> is set (the retry after git said "Permission denied") none does.
    /// </summary>
    private bool CanRead(FileIdentity identity) =>
        files.CurrentUserId == 0
        || (identity.OwnerId == files.CurrentUserId ? (identity.Mode & OwnerRead) != 0 : !ownedFilesOnly && (identity.Mode & OthersRead) != 0);
}
