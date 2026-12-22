using System.Text;
using Saffron.Contracts.Threads;
using Saffron.Core.Diagnostics;
using Saffron.Core.Text;

namespace Saffron.Core.Definitions;

/// <summary>
/// A skill's files as the Skills page shows them (feature 0011): listed with their subfolders without entering a link,
/// and a path inside the skill checked before it becomes a path on disk. Never logs a name or a file's content.
/// </summary>
internal static class SkillFolderFiles
{
    /// <summary>The prefixes Saffron writes its own temporary files under (a save's, an import's): never a skill's file.</summary>
    private static readonly string[] ReservedPrefixes = [".save-", ".import-"];

    /// <summary>A git folder, or the file that points git at one: never part of a skill (infosec 3e, M-2).</summary>
    private const string GitFolder = ".git";

    /// <summary>The most bytes a name may have on the file systems Saffron runs on.</summary>
    private const int MostNameBytes = 255;

    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    /// <summary>How the file system compares names: by case on Linux, without it on Windows and macOS's usual volumes.</summary>
    private static StringComparison NameComparison => OperatingSystem.IsLinux() ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;

    /// <summary>
    /// Whether an entry of a skill's folder is never part of the skill (infosec 3e, L-1 and M-2): Saffron's own temporary
    /// files (a reserved prefix) and a git folder. The page does not list it, no agent is given it, and no import brings it.
    /// </summary>
    public static bool IsLeftOut(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        return IsGitFolder(name) || ReservedPrefixes.Any(prefix => name.StartsWith(prefix, StringComparison.Ordinal));
    }

    /// <summary>Whether <paramref name="name"/> is a git folder's name, in any case (a case-insensitive file system reads <c>.GIT</c> as <c>.git</c>).</summary>
    public static bool IsGitFolder(string name) => string.Equals(name, GitFolder, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Whether <paramref name="full"/> is the skill's own <c>SKILL.md</c>, by full path and as the file system compares names
    /// (infosec 3e, info): on Windows or macOS <c>skill.md</c> reaches <c>SKILL.md</c>, so it is checked as one.
    /// </summary>
    public static bool IsSkillFile(string folder, string full)
    {
        ArgumentNullException.ThrowIfNull(folder);
        ArgumentNullException.ThrowIfNull(full);
        return string.Equals(Path.GetFullPath(full), Path.Combine(Path.GetFullPath(folder), SkillParser.FileName), NameComparison);
    }

    /// <summary>
    /// The full path of <paramref name="relative"/> inside <paramref name="folder"/>, or null when it could leave the folder
    /// or is not a name Saffron reads or writes: empty, rooted, a backslash, an empty, <c>.</c> or <c>..</c> part, a
    /// hidden character (by Core's <see cref="HiddenCharacters"/> rule), a reserved prefix, a git folder, a part of more
    /// than 255 UTF-8 bytes, a part that ends in a dot or a space or has a colon (Windows reads <c>SKILL.md.</c> and
    /// <c>SKILL.md:x</c> as <c>SKILL.md</c>), or more than <see cref="DefinitionStore.MaxSkillDepth"/> folders deep.
    /// Links are the caller's to check, with <see cref="DefinitionStore.HasLinkFrom"/>.
    /// </summary>
    public static string? Resolve(string folder, string relative)
    {
        ArgumentNullException.ThrowIfNull(folder);
        if (string.IsNullOrEmpty(relative) || relative.Length > 1024 || relative.Contains('\\', StringComparison.Ordinal) || relative.Contains('\0', StringComparison.Ordinal)
            || relative.StartsWith('/') || Path.IsPathRooted(relative))
        {
            return null;
        }

        string[] parts = relative.Split('/');
        if (parts.Length - 1 > DefinitionStore.MaxSkillDepth)
        {
            return null;
        }

        foreach (string part in parts)
        {
            if (part.Length == 0 || part is "." or ".." || Encoding.UTF8.GetByteCount(part) > MostNameBytes || !string.Equals(HiddenCharacters.Replace(part), part, StringComparison.Ordinal)
                || IsLeftOut(part) || part.EndsWith('.') || part.EndsWith(' ') || part.Contains(':', StringComparison.Ordinal))
            {
                return null;
            }
        }

        string root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder)) + Path.DirectorySeparatorChar;
        string full = Path.GetFullPath(Path.Combine(root, relative.Replace('/', Path.DirectorySeparatorChar)));
        return full.StartsWith(root, StringComparison.Ordinal) ? full : null;
    }

    /// <summary>
    /// Every file in the skill, <c>SKILL.md</c> first, then by path, at most <see cref="DefinitionStore.MaxSkillFiles"/>
    /// and <see cref="DefinitionStore.MaxSkillDepth"/> folders deep. A link, a name <see cref="Resolve"/> refuses and a
    /// subfolder that cannot be read are listed as unreadable, each with the one reason that applies (DQ-138), and never
    /// entered (review 0001, 3e m1 and m2). The skill's folder is resolved once; a subfolder is checked again just before it
    /// is entered, and each file is read inside that real folder, so a folder swapped for a link while the skill is listed
    /// shows nothing of where it leads (infosec 0015, L-1). Throws only when the skill's own folder cannot be read.
    /// </summary>
    public static async Task<List<SkillFileRow>> ListAsync(string folder, Func<string, string, FileOpening>? openRegular, CancellationToken cancellationToken)
    {
        string real = FolderPaths.Resolved(folder) ?? throw new IOException("The skill's folder cannot be resolved.");
        string inside = Path.TrimEndingDirectorySeparator(real) + Path.DirectorySeparatorChar;
        List<SkillFileRow> rows = [];
        Stack<(string Folder, int Depth)> pending = new([(folder, 0)]);
        while (pending.TryPop(out (string Folder, int Depth) next) && rows.Count < DefinitionStore.MaxSkillFiles)
        {
            string shownFolder = HiddenCharacters.Replace(Path.GetRelativePath(folder, next.Folder).Replace(Path.DirectorySeparatorChar, '/'));
            if (next.Depth > 0 && SubfolderMoved(next.Folder, inside) is { } moved)
            {
                rows.Add(new SkillFileRow(shownFolder, SkillFileKind.Unreadable, moved));
                continue;
            }

            List<string> entries;
            try
            {
                entries = [.. Directory.EnumerateFileSystemEntries(next.Folder, "*", SearchOption.TopDirectoryOnly).Order(StringComparer.Ordinal)];
            }
            catch (Exception failure) when (next.Depth > 0 && failure is IOException or UnauthorizedAccessException)
            {
                // One subfolder that cannot be read is one unreadable row, not a skill that cannot be shown (review 0001, 3e m2).
                rows.Add(new SkillFileRow(shownFolder, SkillFileKind.Unreadable, SkillFileUnreadableReason.FolderUnreadable));
                continue;
            }

            // The folder's files are read before any subfolder is entered: each subfolder is checked again at the moment it is.
            foreach (string entry in entries)
            {
                if (rows.Count >= DefinitionStore.MaxSkillFiles)
                {
                    break;
                }

                string name = Path.GetFileName(entry);
                if (IsLeftOut(name))
                {
                    continue;
                }

                string relative = Path.GetRelativePath(folder, entry).Replace(Path.DirectorySeparatorChar, '/');
                bool link = DefinitionStore.IsLink(entry);
                if (!link && Directory.Exists(entry))
                {
                    if (next.Depth + 1 <= DefinitionStore.MaxSkillDepth)
                    {
                        pending.Push((entry, next.Depth + 1));
                    }

                    continue;
                }

                // A name Resolve refuses never opens, so it is listed as such (review 0001, 3e m1); that takes in a hidden character.
                string shown = HiddenCharacters.Replace(relative);
                SkillFileUnreadableReason? unreadable = link ? SkillFileUnreadableReason.Link : Resolve(folder, relative) is null ? SkillFileUnreadableReason.Name : null;
                rows.Add(unreadable is { } reason
                    ? new SkillFileRow(shown, SkillFileKind.Unreadable, reason)
                    : await RowAsync(shown, entry, openRegular, real, cancellationToken).ConfigureAwait(false));
            }
        }

        return [.. rows.OrderBy(row => row.Path == SkillParser.FileName ? 0 : 1).ThenBy(row => row.Path, StringComparer.Ordinal)];
    }

    /// <summary>The text of <paramref name="bytes"/> when it is UTF-8 with no NUL; null for anything else.</summary>
    public static string? Text(byte[] bytes)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        if (Array.IndexOf(bytes, (byte)0) >= 0)
        {
            return null;
        }

        try
        {
            return StrictUtf8.GetString(bytes);
        }
        catch (DecoderFallbackException)
        {
            return null;
        }
    }

    /// <summary>
    /// Why a subfolder found earlier is not entered now: it became a link, or it no longer resolves inside the skill's real
    /// folder (<paramref name="inside"/>, ending in a separator); null when it is still the skill's own (infosec 0015, L-1).
    /// </summary>
    private static SkillFileUnreadableReason? SubfolderMoved(string subfolder, string inside)
    {
        if (DefinitionStore.IsLink(subfolder))
        {
            return SkillFileUnreadableReason.Link;
        }

        return FolderPaths.Resolved(subfolder) is string resolved && resolved.StartsWith(inside, StringComparison.Ordinal)
            ? null
            : SkillFileUnreadableReason.FolderUnreadable;
    }

    /// <summary>
    /// A file that is not a link and has a name Saffron opens: text, binary, too large, or the one reason it never opens.
    /// It is read inside <paramref name="real"/>, the skill's resolved folder (infosec 0015, L-1).
    /// </summary>
    private static async Task<SkillFileRow> RowAsync(string shown, string file, Func<string, string, FileOpening>? openRegular, string real, CancellationToken cancellationToken)
    {
        try
        {
            if (new FileInfo(file).Length > DefinitionStore.MaxAgentBytes)
            {
                return new SkillFileRow(shown, SkillFileKind.TooLarge);
            }

            byte[] bytes = await DefinitionStore.ReadFileAsync(file, DefinitionStore.MaxAgentBytes, cancellationToken, openRegular, inside: real).ConfigureAwait(false);
            return new SkillFileRow(shown, Text(bytes) is null ? SkillFileKind.Binary : SkillFileKind.Text);
        }
        catch (DefinitionFormatException refused) when (refused.Message == DefinitionStore.NotRegular)
        {
            return new SkillFileRow(shown, SkillFileKind.Unreadable, SkillFileUnreadableReason.NotRegularFile);
        }
        catch (DefinitionFormatException)
        {
            // Swapped for a link since it was checked, or grown past the limit while it was read: it never opens.
            return new SkillFileRow(shown, SkillFileKind.Unreadable, SkillFileUnreadableReason.CannotRead);
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            return new SkillFileRow(shown, SkillFileKind.Unreadable, SkillFileUnreadableReason.CannotRead);
        }
    }
}
