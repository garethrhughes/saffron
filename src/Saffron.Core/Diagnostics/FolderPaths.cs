namespace Saffron.Core.Diagnostics;

/// <summary>Paths compared the way the kernel reaches them: with every existing link on the way followed.</summary>
public static class FolderPaths
{
    /// <summary>As many links as the kernel itself follows in one path (Linux: 40).</summary>
    private const int MostLinks = 40;

    /// <summary>What <see cref="FileSystemInfo.Attributes"/> gives for a path that is not there.</summary>
    private const int NotThere = -1;

    /// <summary>
    /// The path the kernel would reach, as <c>realpath</c> walks it (infosec F3): part by part from the root, each
    /// link followed when it is met, and each <c>..</c> taken from where the walk is after the links before it, not
    /// from the text. A part that does not exist is kept as written. A relative path is taken against the process's
    /// working directory; callers pass full paths. Null when the path cannot be resolved (infosec N4 of the second
    /// round): a part that may be a link could not be read, or there are more links than the kernel follows.
    /// </summary>
    public static string? Resolved(string path) => Resolved(path, linkMet: null);

    /// <summary>As <see cref="Resolved(string)"/>, and tells <paramref name="linkMet"/> where each link followed on the way is, its own folder resolved.</summary>
    public static string? Resolved(string path, Action<string>? linkMet)
    {
        ArgumentNullException.ThrowIfNull(path);
        string start = Path.IsPathRooted(path) ? path : Path.Combine(Directory.GetCurrentDirectory(), path);
        string root = Path.GetPathRoot(start) ?? string.Empty;
        Stack<string> pending = new(Parts(start[root.Length..]).Reverse());
        string resolved = root;
        int links = 0;
        while (pending.TryPop(out string? part))
        {
            if (part == ".")
            {
                continue;
            }

            if (part == "..")
            {
                resolved = Path.GetDirectoryName(resolved) ?? root;
                continue;
            }

            string next = Path.Combine(resolved, part);
            LinkRead read = LinkTarget(next);
            if (read.Unreadable)
            {
                return null;
            }

            if (read.Target is not string target)
            {
                resolved = next;
                continue;
            }

            linkMet?.Invoke(next);
            if (++links > MostLinks)
            {
                return null;
            }

            if (Path.IsPathRooted(target))
            {
                resolved = Path.GetPathRoot(target) ?? root;
            }

            foreach (string targetPart in Parts(target[(Path.GetPathRoot(target) ?? string.Empty).Length..]).Reverse())
            {
                pending.Push(targetPart);
            }
        }

        return resolved;
    }

    /// <summary>
    /// <paramref name="path"/> is <paramref name="folder"/> or inside it, both resolved, compared ordinally with the
    /// folder plus a separator. False when either cannot be resolved.
    /// </summary>
    public static bool IsInside(string path, string folder)
    {
        if (Resolved(folder) is not string resolvedFolder || Resolved(path) is not string resolvedPath)
        {
            return false;
        }

        resolvedFolder = Path.TrimEndingDirectorySeparator(resolvedFolder);
        resolvedPath = Path.TrimEndingDirectorySeparator(resolvedPath);
        return string.Equals(resolvedPath, resolvedFolder, StringComparison.Ordinal)
            || resolvedPath.StartsWith(resolvedFolder + Path.DirectorySeparatorChar, StringComparison.Ordinal);
    }

    private static string[] Parts(string path) =>
        path.Split([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar], StringSplitOptions.RemoveEmptyEntries);

    /// <summary>
    /// A link's target as written in it; no target when the path is not a link or is not there; unreadable when the
    /// kernel would not say (a folder on the way that cannot be searched, a name too long, any other error).
    /// </summary>
    private static LinkRead LinkTarget(string path)
    {
        try
        {
            // LinkTarget answers null for every error. Attributes throws for one that is not "not there" (-1).
            FileInfo info = new(path);
            return (int)info.Attributes == NotThere ? new LinkRead(null, Unreadable: false) : new LinkRead(info.LinkTarget, Unreadable: false);
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            return new LinkRead(null, Unreadable: true);
        }
    }

    private readonly record struct LinkRead(string? Target, bool Unreadable);
}
