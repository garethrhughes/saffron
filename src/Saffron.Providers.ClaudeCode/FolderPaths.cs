namespace Saffron.Providers.ClaudeCode;

/// <summary>Paths compared the way the kernel reaches them: with every existing link on the way followed.</summary>
internal static class FolderPaths
{
    /// <summary>As many links as the kernel itself follows in one path (Linux: 40).</summary>
    private const int MostLinks = 40;

    /// <summary>
    /// The path the kernel would reach, as <c>realpath</c> walks it (infosec F3): part by part from the root, each
    /// link followed when it is met, and each <c>..</c> taken from where the walk is after the links before it, not
    /// from the text. A part that does not exist is kept as written. A relative path is taken against the process's
    /// working directory; callers pass full paths.
    /// </summary>
    public static string Resolved(string path)
    {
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
            string? target = links < MostLinks ? LinkTarget(next) : null;
            if (target is null)
            {
                resolved = next;
                continue;
            }

            links++;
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

    /// <summary><paramref name="path"/> is <paramref name="folder"/> or inside it, both resolved, compared ordinally with the folder plus a separator.</summary>
    public static bool IsInside(string path, string folder)
    {
        string resolvedFolder = Path.TrimEndingDirectorySeparator(Resolved(folder));
        string resolvedPath = Path.TrimEndingDirectorySeparator(Resolved(path));
        return string.Equals(resolvedPath, resolvedFolder, StringComparison.Ordinal)
            || resolvedPath.StartsWith(resolvedFolder + Path.DirectorySeparatorChar, StringComparison.Ordinal);
    }

    private static string[] Parts(string path) =>
        path.Split([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar], StringSplitOptions.RemoveEmptyEntries);

    /// <summary>A link's target as written in it, or null when the path is not a link, is not there, or cannot be read.</summary>
    private static string? LinkTarget(string path)
    {
        try
        {
            return new FileInfo(path).LinkTarget;
        }
        catch (IOException)
        {
            return null;
        }
        catch (UnauthorizedAccessException)
        {
            return null;
        }
    }
}
