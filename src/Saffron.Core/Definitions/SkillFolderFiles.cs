using System.Text;
using Saffron.Contracts.Threads;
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

    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    /// <summary>
    /// The full path of <paramref name="relative"/> inside <paramref name="folder"/>, or null when it could leave the folder
    /// or is not a name Saffron reads or writes: empty, rooted, a backslash, an empty, <c>.</c> or <c>..</c> part, a
    /// hidden character (by Core's <see cref="HiddenCharacters"/> rule), a reserved prefix, or more than
    /// <see cref="DefinitionStore.MaxSkillDepth"/> folders deep. Links are the caller's to check, with
    /// <see cref="DefinitionStore.HasLinkFrom"/>.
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
            if (part.Length == 0 || part is "." or ".." || part.Length > 255 || !string.Equals(HiddenCharacters.Replace(part), part, StringComparison.Ordinal)
                || ReservedPrefixes.Any(prefix => part.StartsWith(prefix, StringComparison.Ordinal)))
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
    /// and <see cref="DefinitionStore.MaxSkillDepth"/> folders deep. A link is listed as unreadable and never entered.
    /// </summary>
    public static async Task<List<SkillFileRow>> ListAsync(string folder, Func<string, bool>? isRegularFile, CancellationToken cancellationToken)
    {
        List<(string Relative, string Full, bool Link)> found = [];
        Stack<(string Folder, int Depth)> pending = new([(folder, 0)]);
        while (pending.TryPop(out (string Folder, int Depth) next) && found.Count < DefinitionStore.MaxSkillFiles)
        {
            foreach (string entry in Directory.EnumerateFileSystemEntries(next.Folder, "*", SearchOption.TopDirectoryOnly).Order(StringComparer.Ordinal))
            {
                string name = Path.GetFileName(entry);
                if (ReservedPrefixes.Any(prefix => name.StartsWith(prefix, StringComparison.Ordinal)))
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

                found.Add((relative, entry, link));
            }
        }

        List<SkillFileRow> rows = [];
        foreach ((string relative, string full, bool link) in found.Take(DefinitionStore.MaxSkillFiles))
        {
            string shown = HiddenCharacters.Replace(relative);
            SkillFileKind kind = link || !string.Equals(shown, relative, StringComparison.Ordinal) ? SkillFileKind.Unreadable : await KindAsync(full, isRegularFile, cancellationToken).ConfigureAwait(false);
            rows.Add(new SkillFileRow(shown, kind));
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

    private static async Task<SkillFileKind> KindAsync(string file, Func<string, bool>? isRegularFile, CancellationToken cancellationToken)
    {
        try
        {
            if (new FileInfo(file).Length > DefinitionStore.MaxAgentBytes)
            {
                return SkillFileKind.TooLarge;
            }

            byte[] bytes = await DefinitionStore.ReadFileAsync(file, DefinitionStore.MaxAgentBytes, cancellationToken, isRegularFile).ConfigureAwait(false);
            return Text(bytes) is null ? SkillFileKind.Binary : SkillFileKind.Text;
        }
        catch (DefinitionFormatException)
        {
            // Not a regular file, or it grew past the limit while it was read.
            return SkillFileKind.Unreadable;
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            return SkillFileKind.Unreadable;
        }
    }
}
