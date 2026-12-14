using System.Globalization;
using Saffron.Core.Definitions;
using Saffron.Core.Diagnostics;

namespace Saffron.Core.Workflows;

/// <summary>
/// Writes a workflow's report (feature 0016, section 8): into Saffron's store (ADR 0063, point 10), or, by the user's hand, into
/// a folder of the project (ADR 0058, point 8) through the folder policy:
/// <c>save_to</c> is made a folder at a time, none of them a link or a file, none a <c>.git</c> folder or inside a folder the
/// thread may not write; the file is made new (never replaced), and must be, as opened, inside the working folder. A name
/// taken gets <c>-2</c>, <c>-3</c>. Refusal is null: the caller fails the step. The content is never logged.
/// </summary>
public static class ReportFile
{
    /// <summary>How many names are tried before the write is refused.</summary>
    public const int MostNames = 100;

    private const string GitFolder = ".git";

    /// <returns>The file's path relative to <paramref name="workingDirectory"/>, '/'-separated; null when the policy refuses it.</returns>
    public static async Task<string?> WriteAsync(
        string workingDirectory, string saveTo, string fileName, byte[] content, IReadOnlyList<string> writeProtected, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(saveTo);
        ArgumentNullException.ThrowIfNull(fileName);
        ArgumentNullException.ThrowIfNull(content);
        ArgumentNullException.ThrowIfNull(writeProtected);
        if (FolderPaths.Resolved(workingDirectory) is not string real || Path.IsPathRooted(saveTo))
        {
            return null;
        }

        string[] parts = saveTo.Split(['/', '\\'], StringSplitOptions.RemoveEmptyEntries);
        if (parts.Any(part => part is "." or ".." || string.Equals(part, GitFolder, StringComparison.OrdinalIgnoreCase)))
        {
            return null;
        }

        string folder = real;
        if (IsProtected(folder, writeProtected))
        {
            return null;
        }

        foreach (string part in parts)
        {
            string next = Path.Combine(folder, part);

            // Review of stream C, Minor 7: each folder is checked before it is made, so nothing is made in a folder the thread may not write.
            if (DefinitionStore.IsLink(next) || File.Exists(next) || IsProtected(next, writeProtected))
            {
                return null;
            }

            if (!Directory.Exists(next))
            {
                try
                {
                    Directory.CreateDirectory(next);
                }
                catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
                {
                    return null;
                }
            }

            // A folder swapped for a link between the look and the make moves it elsewhere: refused.
            if (!string.Equals(FolderPaths.Resolved(next), next, StringComparison.Ordinal))
            {
                return null;
            }

            folder = next;
        }

        string stem = Path.GetFileNameWithoutExtension(fileName);
        string extension = Path.GetExtension(fileName);
        for (int number = 1; number <= MostNames; number++)
        {
            string name = number == 1 ? fileName : stem + "-" + number.ToString(CultureInfo.InvariantCulture) + extension;
            string path = Path.Combine(folder, name);
            if (File.Exists(path) || Directory.Exists(path) || DefinitionStore.IsLink(path))
            {
                continue;
            }

            FileStream stream;
            try
            {
                stream = new FileStream(path, new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write, Share = FileShare.None, Options = FileOptions.Asynchronous });
            }
            catch (IOException) when (File.Exists(path) || DefinitionStore.IsLink(path))
            {
                // Taken between the look and the make: the next name.
                continue;
            }
            catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
            {
                return null;
            }

            await using (stream.ConfigureAwait(false))
            {
                if (!SkillFileWriter.OpenedInside(stream.SafeFileHandle, path, real))
                {
                    stream.Close();
                    File.Delete(path);
                    return null;
                }

                await stream.WriteAsync(content, cancellationToken).ConfigureAwait(false);
            }

            return Path.GetRelativePath(real, path).Replace(Path.DirectorySeparatorChar, '/');
        }

        return null;
    }

    /// <summary>
    /// Writes a report into the thread's folder of Saffron's own store (ADR 0063, point 10), made private to the user. The same
    /// rules as a project write: a new file, never replacing one, and as opened inside the folder.
    /// </summary>
    /// <returns>The file's full path; null when the folder or the file cannot be made.</returns>
    public static async Task<string?> WriteToStoreAsync(string threadReports, string fileName, byte[] content, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(threadReports);
        try
        {
            if (DefinitionStore.IsLink(threadReports) || File.Exists(threadReports))
            {
                return null;
            }

            PrivateFiles.CreateDirectory(Path.GetDirectoryName(threadReports)!);
            PrivateFiles.CreateDirectory(threadReports);
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            return null;
        }

        string? written = await WriteAsync(threadReports, string.Empty, fileName, content, [], cancellationToken).ConfigureAwait(false);
        return written is null ? null : Path.Combine(threadReports, written);
    }

    private static bool IsProtected(string folder, IReadOnlyList<string> writeProtected) =>
        writeProtected.Any(protectedFolder => FolderPaths.IsInside(folder, protectedFolder)
            || string.Equals(folder, Path.TrimEndingDirectorySeparator(protectedFolder), StringComparison.Ordinal));
}
