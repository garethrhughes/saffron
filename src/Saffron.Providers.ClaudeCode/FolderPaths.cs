namespace Saffron.Providers.ClaudeCode;

/// <summary>Paths compared the way the kernel reaches them: with every existing link on the way followed.</summary>
internal static class FolderPaths
{
    /// <summary>The full path with every link on it followed, as the CLI reports its own working directory. A part that does not exist is kept as written.</summary>
    public static string Resolved(string path)
    {
        string full = Path.GetFullPath(path);
        string root = Path.GetPathRoot(full) ?? string.Empty;
        string resolved = root;
        foreach (string part in full[root.Length..].Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries))
        {
            resolved = Path.Combine(resolved, part);
            try
            {
                if (new DirectoryInfo(resolved).ResolveLinkTarget(returnFinalTarget: true) is FileSystemInfo target)
                {
                    resolved = target.FullName;
                }
            }
            catch (IOException)
            {
                // Not there, or not readable: the path is compared as written.
            }
            catch (UnauthorizedAccessException)
            {
                // Not readable: the path is compared as written.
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
}
