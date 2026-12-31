using System.Text;
using Saffron.Core.Diagnostics;

namespace Saffron.Sandbox;

/// <summary>
/// Feature 0056, AC-20a: the other worktrees of the thread's repository that lie in the folders searched for secrets (<see cref="SecretFileSearch"/>). They are nothing of the thread's, and
/// what their own commits hold isn't known here, so a run whose secrets are hidden is shown each as an empty folder. One counts only when git's record in the repository's git folder names it
/// and its own <c>.git</c> file names that record: any other folder is searched. Git's record is read-only to every command.
/// </summary>
internal static class NestedWorktrees
{
    /// <summary>More than a path holds.</summary>
    private const int LargestFile = 64 * 1024;

    private const string PointerStart = "gitdir: ";

    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    /// <summary>Each such worktree's folder, none inside another.</summary>
    /// <param name="commonDirectory">The repository's git folder.</param>
    /// <param name="searched">The folders searched, resolved.</param>
    /// <param name="kept">What must stay as it is, resolved: the working folder and the thread's git folders. A worktree that is or holds one is left out.</param>
    public static IReadOnlyList<string> In(string commonDirectory, IReadOnlyList<string> searched, IReadOnlyList<string> kept)
    {
        List<string> found = [];
        try
        {
            if (FolderPaths.Resolved(Path.Combine(commonDirectory, "worktrees")) is not string records || !Directory.Exists(records))
            {
                return [];
            }

            found.AddRange(Directory.EnumerateDirectories(records).Select(Confirmed).OfType<string>());
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            // Those not known are searched.
        }

        List<string> nested = [.. found.Where(folder => searched.Any(root => folder != root && BwrapArguments.IsInside(folder, root)) && !kept.Any(own => BwrapArguments.IsInside(own, folder)))];
        return [.. nested.Where(folder => !nested.Any(outer => outer != folder && BwrapArguments.IsInside(folder, outer))).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)];
    }

    /// <summary>The worktree that <paramref name="record"/>, resolved, is of; null when they don't name each other.</summary>
    private static string? Confirmed(string record)
    {
        if (Read(Path.Combine(record, "gitdir")) is not string named || Path.GetFileName(named) != ".git" || Path.GetDirectoryName(Path.GetFullPath(named, record)) is not string folder)
        {
            return null;
        }

        return FolderPaths.Resolved(folder) == folder && !folder.Any(char.IsControl)
            && Read(Path.Combine(folder, ".git")) is string pointer && pointer.StartsWith(PointerStart, StringComparison.Ordinal)
            && FolderPaths.Resolved(Path.GetFullPath(pointer[PointerStart.Length..], folder)) == record
            ? folder
            : null;
    }

    /// <summary>One line of git's; null for a file that is none, or can't be read.</summary>
    private static string? Read(string path)
    {
        try
        {
            return Posix.ReadRegularFile(path, LargestFile) is byte[] content && StrictUtf8.GetString(content).TrimEnd('\n', '\r') is { Length: > 0 } text && !text.Contains('\0', StringComparison.Ordinal) ? text : null;
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException or DecoderFallbackException)
        {
            return null;
        }
    }
}
