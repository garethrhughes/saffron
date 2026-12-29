using System.Text;
using Microsoft.Win32.SafeHandles;
using Saffron.Contracts.Threads;
using Saffron.Core.Definitions;
using Saffron.Core.Diagnostics;
using Saffron.Core.Text;

namespace Saffron.Core.Threads;

/// <summary>
/// A folder the file view may show a file from: <see cref="Base"/>, whose own links are trusted (a folder the user chose, or
/// Saffron's), and the folders <see cref="Below"/> it ('/'-separated, empty for the base itself), none of which may be a link.
/// A link below the base would make anywhere it points at a root (review of stream A, Major 1).
/// </summary>
internal sealed record FileViewRoot(string Base, string Below = "");

/// <summary>For tests: what runs between the checks and the open, and between the size and the read, as a running command could.</summary>
internal sealed record FileViewWindows(Action? BeforeOpen = null, Action? AfterSize = null);

/// <summary>
/// The file view's read (feature 0018, section 4; ADR 0061, point 5): a path a step returned, read-only, when it resolves after
/// links to a regular file of at most 2 MiB of UTF-8 inside one of the thread's folders. The file is opened, then the open
/// file itself is checked (where it really is, outside any <c>.git</c> folder, and that it is not a pipe or a device), as the
/// definition store's reads are; the path is never handed to anything else. The text is the user's (confidential): never logged.
/// </summary>
internal static class ThreadFileView
{
    private const string GitFolder = ".git";

    private const char ByteOrderMark = '﻿';

    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    private static readonly string[] MarkdownExtensions = [".md", ".markdown"];

    private static readonly HashSet<string> AgentFiles = new(StringComparer.OrdinalIgnoreCase) { "SKILL.md", "AGENTS.md", "CLAUDE.md" };

    private static readonly HashSet<string> AgentFolders = new(StringComparer.OrdinalIgnoreCase) { ".saffron", ".claude", ".opencode", ".agents" };

    /// <param name="path">Relative to the first of <paramref name="roots"/>, or absolute.</param>
    /// <param name="roots">The folders the file may be in: the thread's working folder first.</param>
    /// <param name="openRegular">
    /// Opens a path below a real root read-only when it is a regular file and not a link, without leaving the root (R-070) or
    /// waiting on a pipe or a device (M-2), or says why not (DQ-199); null where that cannot be done, which refuses every file.
    /// </param>
    /// <param name="windows">For tests only.</param>
    public static async Task<FileViewResult> ReadAsync(
        string path, IReadOnlyList<FileViewRoot> roots, Func<string, string, FileOpening>? openRegular, CancellationToken cancellationToken, FileViewWindows? windows = null)
    {
        // A control character (a line end, an escape) has no place in a path a step names (infosec L-1).
        if (string.IsNullOrWhiteSpace(path) || path.Any(char.IsControl) || roots.Count == 0)
        {
            return Refused(FileViewRefusal.OutsideThread);
        }

        string written = Path.IsPathRooted(path) ? path : Path.Combine(roots[0].Base, roots[0].Below, path);
        if (FolderPaths.Resolved(written) is not string real)
        {
            return Refused(FileViewRefusal.Missing);
        }

        string? inside = roots.Select(RealRoot).OfType<string>().FirstOrDefault(root => IsInside(real, root));

        // A git folder inside the working folder holds the repository's configuration: never shown.
        if (inside is null || InGitFolder(real, inside))
        {
            return Refused(FileViewRefusal.OutsideThread);
        }

        if (Directory.Exists(real))
        {
            return Refused(FileViewRefusal.Folder);
        }

        if (!File.Exists(real))
        {
            return Refused(FileViewRefusal.Missing);
        }

        if (openRegular is null)
        {
            return Refused(FileViewRefusal.NotAFile);
        }

        try
        {
            // Opened beneath the root without following the last link or waiting, and the open file checked as regular (M-2,
            // R-070): a folder on the way swapped for a link out of the root opens nothing, and a pipe or a device swapped in
            // since the looks above is refused here, never waited on.
            windows?.BeforeOpen?.Invoke();
            FileOpening opening = openRegular(inside, Path.GetRelativePath(inside, real));
            if (opening.Handle is not SafeFileHandle handle)
            {
                return Refused(ReasonFor(opening.Refusal));
            }

            FileStream stream;
            try
            {
                stream = new(handle, FileAccess.Read, bufferSize: 1);
            }
            catch
            {
                // Until the stream owns it, the handle is the view's to close (review of R-070's fix).
                handle.Dispose();
                throw;
            }

            await using (stream.ConfigureAwait(false))
            {
                // A folder on the way swapped for a link after the path was resolved: the file opened is elsewhere (where the opener
                // could not open beneath the root), or in a git folder (a link inside the root is followed, R-070).
                if (SkillFileWriter.OpenedPath(stream.SafeFileHandle, real) is not string opened || !IsInside(opened, inside) || InGitFolder(opened, inside))
                {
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
                windows?.AfterSize?.Invoke();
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
                if (text.Contains('\0', StringComparison.Ordinal))
                {
                    return Refused(FileViewRefusal.NotText);
                }

                // Line ends made line feeds first, so a carriage return is not drawn as a hidden character; then every
                // character that draws as nothing or moves its neighbours is drawn as U+FFFD (M-1).
                string shown = HiddenCharacters.Replace((text.Length > 0 && text[0] == ByteOrderMark ? text[1..] : text).ReplaceLineEndings("\n"), keepLineBreaksAndTabs: true);
                bool isMarkdown = MarkdownExtensions.Any(extension => real.EndsWith(extension, StringComparison.OrdinalIgnoreCase));
                (IReadOnlyList<TextBlock> blocks, FileNotFormatted? notFormatted) = isMarkdown ? FormattedFile.Read(shown) : ([], null);
                return new FileViewText(shown, isMarkdown) { Blocks = blocks, NotFormatted = notFormatted, InstructsAgents = InstructsAgents(opened), OpenedName = Path.GetFileName(opened) };
            }
        }
        catch (DecoderFallbackException)
        {
            return Refused(FileViewRefusal.NotText);
        }
        catch (UnauthorizedAccessException)
        {
            return Refused(FileViewRefusal.NotAllowed);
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

    /// <summary>Feature 0050, AC-11a, 4: told from where the file that was opened really is, never from the path that was asked for.</summary>
    internal static bool InstructsAgents(string opened)
    {
        string[] parts = opened.Split('/', '\\');
        return AgentFiles.Contains(parts[^1]) || parts.Take(parts.Length - 1).Any(AgentFolders.Contains);
    }

    /// <summary>
    /// The root's real path: its base resolved, then each folder below it as written. Null when one of those is a link (it
    /// would make wherever it points a root) or the root is not there.
    /// </summary>
    private static string? RealRoot(FileViewRoot root)
    {
        if (FolderPaths.Resolved(root.Base) is not string folder)
        {
            return null;
        }

        foreach (string part in root.Below.Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            folder = Path.Combine(folder, part);
            if (DefinitionStore.IsLink(folder))
            {
                return null;
            }
        }

        // Defence in depth: the root is never resolved past its base, so a link below it could not widen it anyway (the path
        // checked against it is resolved, and would not start with it); these checks refuse such a root outright. A folder
        // swapped for a link between the look and here moves the root elsewhere: refused.
        return string.Equals(FolderPaths.Resolved(folder), folder, StringComparison.Ordinal) ? folder : null;
    }

    /// <summary>DQ-199: permission denied, a folder and a pipe or device each have their own sentence.</summary>
    private static FileViewRefusal ReasonFor(FileOpenRefusal refusal) => refusal switch
    {
        FileOpenRefusal.Missing => FileViewRefusal.Missing,
        FileOpenRefusal.NotAllowed => FileViewRefusal.NotAllowed,
        FileOpenRefusal.Folder => FileViewRefusal.Folder,
        FileOpenRefusal.Outside => FileViewRefusal.OutsideThread,
        _ => FileViewRefusal.NotAFile,
    };

    private static bool IsInside(string real, string root) =>
        real.StartsWith(Path.TrimEndingDirectorySeparator(root) + Path.DirectorySeparatorChar, StringComparison.Ordinal);

    private static bool InGitFolder(string real, string root) =>
        real[(Path.TrimEndingDirectorySeparator(root).Length + 1)..].Split(Path.DirectorySeparatorChar)
            .Any(part => part.Equals(GitFolder, StringComparison.OrdinalIgnoreCase));

    private static FileViewRefused Refused(FileViewRefusal reason) => new(reason);
}
