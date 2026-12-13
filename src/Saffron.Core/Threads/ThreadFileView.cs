using System.Text;
using Saffron.Contracts.Threads;
using Saffron.Core.Definitions;
using Saffron.Core.Diagnostics;

namespace Saffron.Core.Threads;

/// <summary>
/// The file view's read (feature 0018, section 4; ADR 0061, point 5): a path a step returned, read-only, when it resolves after
/// links to a regular file of at most 2 MiB of UTF-8 inside one of the thread's folders. The file is opened, then the open
/// file itself is checked (where it really is, and that it is not a pipe or a device), as the definition store's reads are;
/// the path is never handed to anything else. The text is the user's (confidential): never logged.
/// </summary>
internal static class ThreadFileView
{
    private const string GitFolder = ".git";

    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    private static readonly string[] MarkdownExtensions = [".md", ".markdown"];

    /// <param name="path">Relative to the first of <paramref name="roots"/>, or absolute.</param>
    /// <param name="roots">The folders the file may be in: the thread's working folder first.</param>
    /// <param name="isRegularFile">Whether a path (no link) is a regular file; null where that cannot be told, which refuses every file.</param>
    public static async Task<FileViewResult> ReadAsync(string path, IReadOnlyList<string> roots, Func<string, bool>? isRegularFile, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(path) || path.Contains('\0', StringComparison.Ordinal) || roots.Count == 0)
        {
            return Refused(FileViewRefusal.OutsideThread);
        }

        string written = Path.IsPathRooted(path) ? path : Path.Combine(roots[0], path);
        if (FolderPaths.Resolved(written) is not string real)
        {
            return Refused(FileViewRefusal.Missing);
        }

        string? inside = null;
        foreach (string root in roots)
        {
            if (FolderPaths.Resolved(root) is string resolved && real.StartsWith(Path.TrimEndingDirectorySeparator(resolved) + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            {
                inside = resolved;
                break;
            }
        }

        // A git folder inside the working folder holds the repository's configuration: never shown.
        if (inside is null || real[(Path.TrimEndingDirectorySeparator(inside).Length + 1)..].Split(Path.DirectorySeparatorChar).Any(part => part.Equals(GitFolder, StringComparison.OrdinalIgnoreCase)))
        {
            return Refused(FileViewRefusal.OutsideThread);
        }

        if (Directory.Exists(real))
        {
            return Refused(FileViewRefusal.NotAFile);
        }

        if (!File.Exists(real))
        {
            return Refused(FileViewRefusal.Missing);
        }

        // A pipe would hold the open for good: looked at first, and the open file is looked at again below.
        if (isRegularFile is null || !isRegularFile(real))
        {
            return Refused(FileViewRefusal.NotAFile);
        }

        try
        {
            FileStream stream = new(real, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, bufferSize: 1, FileOptions.Asynchronous);
            await using (stream.ConfigureAwait(false))
            {
                if (!SkillFileWriter.OpenedInside(stream.SafeFileHandle, real, inside))
                {
                    // A folder on the way was swapped for a link after the path was resolved: the file opened is elsewhere.
                    return Refused(FileViewRefusal.OutsideThread);
                }

                if (!stream.CanSeek)
                {
                    return Refused(FileViewRefusal.NotAFile);
                }

                if (stream.Length > FileViewText.MaxBytes)
                {
                    return Refused(FileViewRefusal.TooLarge);
                }

                byte[] buffer = new byte[(int)stream.Length + 1];
                int read = 0;
                int count;
                while ((count = await stream.ReadAsync(buffer.AsMemory(read), cancellationToken).ConfigureAwait(false)) > 0)
                {
                    read += count;
                    if (read == buffer.Length)
                    {
                        // It grew after its size was looked at: never more than the limit.
                        if (buffer.Length > FileViewText.MaxBytes)
                        {
                            return Refused(FileViewRefusal.TooLarge);
                        }

                        Array.Resize(ref buffer, Math.Min(FileViewText.MaxBytes + 1, buffer.Length * 2));
                    }
                }

                string text = StrictUtf8.GetString(buffer, 0, read);
                return text.Contains('\0', StringComparison.Ordinal)
                    ? Refused(FileViewRefusal.NotText)
                    : new FileViewText(text, MarkdownExtensions.Any(extension => real.EndsWith(extension, StringComparison.OrdinalIgnoreCase)));
            }
        }
        catch (DecoderFallbackException)
        {
            return Refused(FileViewRefusal.NotText);
        }
        catch (UnauthorizedAccessException)
        {
            return Refused(FileViewRefusal.NotAFile);
        }
        catch (Exception gone) when (gone is FileNotFoundException or DirectoryNotFoundException)
        {
            return Refused(FileViewRefusal.Missing);
        }
        catch (IOException)
        {
            return Refused(FileViewRefusal.NotAFile);
        }
    }

    private static FileViewRefused Refused(FileViewRefusal reason) => new(reason);
}
