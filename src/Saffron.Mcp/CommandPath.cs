namespace Saffron.Mcp;

/// <summary>
/// Finds a connection's program (feature 0039, "The file"): the absolute path it names, or the first program of that name in a folder of
/// the user's <c>PATH</c>. No shell looks it up, and a <c>PATH</c> entry that is empty or relative is passed over, as it would mean the
/// server's own folder. The path is returned as it was found, a link not followed: a version manager's shim is known by its name.
/// </summary>
internal static class CommandPath
{
    private const UnixFileMode Executable = UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute;

    /// <summary>The program's absolute path; null when there is none that can be run.</summary>
    public static string? Find(string command, string? path)
    {
        if (Path.IsPathFullyQualified(command))
        {
            return IsProgram(command) ? command : null;
        }

        return command.Contains('/', StringComparison.Ordinal)
            ? null
            : (path ?? string.Empty).Split(Path.PathSeparator)
                .Where(Path.IsPathFullyQualified)
                .Select(folder => Path.Combine(folder, command))
                .FirstOrDefault(IsProgram);
    }

    private static bool IsProgram(string path)
    {
        try
        {
            // File.Exists follows a link and is false for a folder.
            return File.Exists(path) && !OperatingSystem.IsWindows() && (File.GetUnixFileMode(path) & Executable) != 0;
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
