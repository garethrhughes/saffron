using System.Text;
using System.Text.Json;
using Saffron.Core.Providers;

namespace Saffron.Providers.ClaudeCode.Tools;

/// <summary>An <c>info/exclude</c> file's bytes before a turn; null bytes when it was not there.</summary>
public sealed record ExcludeSnapshot(string Path, byte[]? Bytes);

/// <summary>What was absent before a project turn, of the entries the CLI makes (Z-1), and the exclude files' bytes.</summary>
public sealed record LeftoverSnapshot(IReadOnlyList<string> Absent, IReadOnlyList<ExcludeSnapshot> Excludes);

/// <summary>What a tidy-up did: how many entries it removed, and what it did to the exclude files.</summary>
public sealed record LeftoverTidy(int Removed, string Exclude);

/// <summary>
/// The entries the CLI makes in a project at every start, and the after-turn tidy-up of them (feature 0004, section 5.2,
/// point 3; Z-1; V2c-2). The CLI process makes them itself, outside its sandbox, so <c>denyWrite</c> cannot stop it. The
/// one place the names appear. Before a spawn the adapter records which are absent and the exclude files' bytes; after
/// the turn it removes each recorded-absent entry that exists and is still an empty regular file, an empty folder, or a
/// <c>commondir</c> holding exactly <c>.</c>, never a link and never anything not on the list; and it strips the CLI's
/// block from an exclude file only when the file is the recorded bytes followed by copies of the block byte for byte.
/// What it does not cover (R-039): an empty file or folder on the list that an agent made on purpose is removed; a CLI
/// version that writes another name or another block leaves it in place (and the canary's <c>wrote_files</c> fails it).
/// </summary>
public static class CliLeftovers
{
    public const string Stripped = "stripped";
    public const string Unchanged = "unchanged";
    public const string ExcludeChanged = "exclude_changed";

    /// <summary>
    /// The block CLI 2.1.333 appends to a main checkout's <c>info/exclude</c> at every start with the scrub on, byte for
    /// byte (276 bytes, recorded 2026-12-01 for slice 2c).
    /// </summary>
    public const string ExcludeBlock =
        "\n# claude-code scrub-mode stubs\n/bunfig.toml\n/package.json\n/.npmrc\n/.yarnrc\n/.yarnrc.yml\n/.gitmodules\n/package-lock.json\n/yarn.lock\n"
        + "/pnpm-lock.yaml\n/.env\n/.env.local\n/.env.development\n/.env.development.local\n/.env.test\n/.env.test.local\n/.env.production\n"
        + "/.env.production.local\n";

    private const string CommonDirectoryFile = "commondir";

    /// <summary>In the working folder: the 17 placeholder files and five folders (feature 0002, V-10).</summary>
    public static IReadOnlyList<string> WorkingFolderEntries { get; } = [.. FolderPlaceholders.Files, .. FolderPlaceholders.Folders];

    /// <summary>In each git folder (the git dir, the common dir): the CLI's mount-point entries (V2c-2).</summary>
    public static IReadOnlyList<string> GitFolderEntries { get; } =
    [
        "branches", "remotes", "glab-cli", "NOTES_MERGE_WORKTREE", "worktrees", "config.worktree", "objects/info/alternates",
        "objects/info/commit-graphs", "info/.claude-sandbox-noreplace", "objects/info/.claude-sandbox-noreplace",
        "objects/info/commit-graphs/.claude-sandbox-noreplace", CommonDirectoryFile, "modules",
    ];

    /// <summary>Before a project turn: which listed entries are absent, and each git folder's exclude file. Nothing for the Scratchpad.</summary>
    public static LeftoverSnapshot Record(FolderPolicy folder)
    {
        ArgumentNullException.ThrowIfNull(folder);
        if (folder.Kind == FolderKind.Scratchpad)
        {
            return new LeftoverSnapshot([], []);
        }

        List<string> absent = [.. Candidates(folder).Where(IsAbsent)];
        List<ExcludeSnapshot> excludes = [.. GitFolders(folder).Select(git => Path.Combine(git, "info", "exclude")).Distinct(StringComparer.Ordinal).Select(Snapshot)];
        return new LeftoverSnapshot(absent, excludes);
    }

    /// <summary>After the turn, the CLI gone: removes what the snapshot says was absent and is now an empty CLI entry; strips the exclude block.</summary>
    public static LeftoverTidy Tidy(LeftoverSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        int removed = 0;

        // Deepest first, so a folder emptied by the removal of the entries inside it goes too.
        foreach (string path in snapshot.Absent.OrderByDescending(path => path.Count(c => c == Path.DirectorySeparatorChar)).ThenBy(path => path, StringComparer.Ordinal))
        {
            removed += TryRemove(path) ? 1 : 0;
        }

        string exclude = Unchanged;
        foreach (ExcludeSnapshot recorded in snapshot.Excludes)
        {
            string outcome = Strip(recorded);
            exclude = outcome == ExcludeChanged || (outcome == Stripped && exclude == Unchanged) ? outcome : exclude;
        }

        return new LeftoverTidy(removed, exclude);
    }

    /// <summary>The pending record (as section 4.1's): the snapshot, written before the spawn so a turn cut short is tidied before the thread's next.</summary>
    public static void WritePending(string path, LeftoverSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        using MemoryStream buffer = new();
        using (Utf8JsonWriter writer = new(buffer))
        {
            writer.WriteStartObject();
            writer.WriteStartArray("absent");
            foreach (string absent in snapshot.Absent)
            {
                writer.WriteStringValue(absent);
            }

            writer.WriteEndArray();
            writer.WriteStartArray("excludes");
            foreach (ExcludeSnapshot exclude in snapshot.Excludes)
            {
                writer.WriteStartObject();
                writer.WriteString("path", exclude.Path);
                if (exclude.Bytes is byte[] bytes)
                {
                    writer.WriteBase64String("bytes", bytes);
                }

                writer.WriteEndObject();
            }

            writer.WriteEndArray();
            writer.WriteEndObject();
        }

        // In the thread's state folder (0700); the file itself made private too.
        File.WriteAllBytes(path, buffer.ToArray());
        Core.Diagnostics.PrivateFiles.Narrow(path);
    }

    /// <summary>The pending record, or null when there is none or it cannot be read.</summary>
    public static LeftoverSnapshot? ReadPending(string path)
    {
        try
        {
            using JsonDocument document = JsonDocument.Parse(File.ReadAllBytes(path));
            JsonElement root = document.RootElement;
            List<string> absent = [.. root.GetProperty("absent").EnumerateArray().Select(entry => entry.GetString()!)];
            List<ExcludeSnapshot> excludes = [.. root.GetProperty("excludes").EnumerateArray().Select(entry =>
                new ExcludeSnapshot(entry.GetProperty("path").GetString()!, entry.TryGetProperty("bytes", out JsonElement bytes) ? bytes.GetBytesFromBase64() : null))];
            return new LeftoverSnapshot(absent, excludes);
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException or JsonException or KeyNotFoundException or InvalidOperationException or FormatException)
        {
            return null;
        }
    }

    /// <summary>The write-protected folders that are git folders: the git dir and the common dir, not a tree hooks folder.</summary>
    private static IEnumerable<string> GitFolders(FolderPolicy folder)
    {
        IReadOnlyList<string> hooks = folder.HooksFolders();
        return folder.WriteProtected.Where(candidate => !hooks.Contains(FolderPolicy.RelativeInside(candidate, folder.WorkingDirectory) ?? string.Empty, StringComparer.Ordinal));
    }

    private static IEnumerable<string> Candidates(FolderPolicy folder) =>
        WorkingFolderEntries.Select(entry => Path.Combine(folder.WorkingDirectory, entry))
            .Concat(GitFolders(folder).SelectMany(git => GitFolderEntries.Select(entry => Path.Combine(git, entry))))
            .Select(path => path.Replace('/', Path.DirectorySeparatorChar))
            .Distinct(StringComparer.Ordinal);

    /// <summary>Nothing there, a dangling link included (a link is something).</summary>
    private static bool IsAbsent(string path)
    {
        try
        {
            return (int)new FileInfo(path).Attributes == -1;
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static ExcludeSnapshot Snapshot(string path)
    {
        try
        {
            return new ExcludeSnapshot(path, File.Exists(path) ? File.ReadAllBytes(path) : null);
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            return new ExcludeSnapshot(path, null);
        }
    }

    /// <summary>Removes one entry when it is not a link and is an empty file, an empty folder, or a commondir holding exactly a dot.</summary>
    private static bool TryRemove(string path)
    {
        try
        {
            FileSystemInfo info = Directory.Exists(path) ? new DirectoryInfo(path) : new FileInfo(path);
            if (!info.Exists || info.LinkTarget is not null)
            {
                return false;
            }

            switch (info)
            {
                case DirectoryInfo folder when !folder.EnumerateFileSystemInfos().Any():
                    folder.Delete();
                    return true;
                case FileInfo file when file.Length == 0 || (file.Name == CommonDirectoryFile && file.Length <= 2 && File.ReadAllText(path) is "." or ".\n"):
                    file.Delete();
                    return true;
                default:
                    return false;
            }
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>Writes the recorded bytes back when the file is them followed by one or more copies of the block; else leaves it.</summary>
    private static string Strip(ExcludeSnapshot recorded)
    {
        byte[]? now = Snapshot(recorded.Path).Bytes;
        byte[] before = recorded.Bytes ?? [];
        if (now is null || (recorded.Bytes is not null && now.AsSpan().SequenceEqual(before)))
        {
            return Unchanged;
        }

        byte[] block = Encoding.UTF8.GetBytes(ExcludeBlock);
        int extra = now.Length - before.Length;
        if (extra <= 0 || extra % block.Length != 0 || !now.AsSpan(0, before.Length).SequenceEqual(before))
        {
            return ExcludeChanged;
        }

        for (int offset = before.Length; offset < now.Length; offset += block.Length)
        {
            if (!now.AsSpan(offset, block.Length).SequenceEqual(block))
            {
                return ExcludeChanged;
            }
        }

        try
        {
            if (recorded.Bytes is null)
            {
                File.Delete(recorded.Path);
            }
            else
            {
                using FileStream stream = new(recorded.Path, FileMode.Truncate, FileAccess.Write, FileShare.None);
                stream.Write(before);
            }

            return Stripped;
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            return ExcludeChanged;
        }
    }
}
