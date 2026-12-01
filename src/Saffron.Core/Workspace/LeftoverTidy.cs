namespace Saffron.Core.Workspace;

/// <summary>A folder and the entries, relative to it, that a runtime is known to create there (feature 0004, section 5.2, Z-1).</summary>
public sealed record LeftoverPlace(string Folder, IReadOnlyList<string> Entries);

/// <summary>
/// What was recorded before a spawn: the listed entries that were absent, and the bytes of the exclude file (null when it
/// did not exist). Serialisable as it is, so the adapter can keep it as a pending record and tidy a turn cut short at the next start.
/// </summary>
public sealed record LeftoverRecord(IReadOnlyList<string> AbsentPaths, string? ExcludeFile, byte[]? ExcludeBytes);

/// <summary>What the tidy-up did to the exclude file (log 4024).</summary>
public enum ExcludeOutcome { Unchanged, Stripped, ExcludeChanged }

/// <param name="Removed">Entries removed.</param>
public sealed record TidyResult(int Removed, ExcludeOutcome Exclude);

/// <summary>
/// The after-turn tidy-up of departure Z-1 (feature 0004, section 5.2, point 3), callable by the adapter, which owns the
/// list of names (<c>CliLeftovers</c>) and the runtime's exact exclude block. Before the spawn, <see cref="Record"/> notes
/// which listed entries are absent and the exclude file's bytes. After the turn, <see cref="Tidy"/> removes only an entry
/// that was absent, now exists, is not a link (nor reached through one), and is an empty regular file, an empty folder,
/// or a <c>commondir</c> file holding exactly <c>.</c>. The exclude file is put back only when it is exactly the recorded
/// bytes followed by one or more byte-identical copies of the block; otherwise it is left and the outcome says so.
/// </summary>
public static class LeftoverTidy
{
    private const string CommonDirFile = "commondir";
    private static readonly byte[] CommonDirContent = "."u8.ToArray();

    public static LeftoverRecord Record(IEnumerable<LeftoverPlace> places, string? excludeFile)
    {
        ArgumentNullException.ThrowIfNull(places);
        List<string> absent = [];
        foreach (LeftoverPlace place in places)
        {
            foreach (string entry in place.Entries)
            {
                string path = Path.Combine(place.Folder, entry);
                if (!Exists(path))
                {
                    absent.Add(path);
                }
            }
        }

        byte[]? bytes = excludeFile is not null && File.Exists(excludeFile) ? File.ReadAllBytes(excludeFile) : null;
        return new LeftoverRecord(absent, excludeFile, bytes);
    }

    public static TidyResult Tidy(LeftoverRecord record, ReadOnlySpan<byte> excludeBlock)
    {
        ArgumentNullException.ThrowIfNull(record);
        int removed = 0;

        // Deepest first, so a folder emptied of its own leftovers can go after them.
        foreach (string path in record.AbsentPaths.OrderByDescending(path => path.Length))
        {
            if (TryRemove(path))
            {
                removed++;
            }
        }

        return new TidyResult(removed, record.ExcludeFile is null ? ExcludeOutcome.Unchanged : TidyExclude(record.ExcludeFile, record.ExcludeBytes, excludeBlock));
    }

    private static ExcludeOutcome TidyExclude(string file, byte[]? before, ReadOnlySpan<byte> block)
    {
        if (!File.Exists(file) || new FileInfo(file).LinkTarget is not null)
        {
            return before is null ? ExcludeOutcome.Unchanged : ExcludeOutcome.ExcludeChanged;
        }

        byte[] now = File.ReadAllBytes(file);
        byte[] recorded = before ?? [];
        if (now.AsSpan().SequenceEqual(recorded))
        {
            return ExcludeOutcome.Unchanged;
        }

        if (block.Length == 0 || !now.AsSpan().StartsWith(recorded))
        {
            return ExcludeOutcome.ExcludeChanged;
        }

        ReadOnlySpan<byte> added = now.AsSpan(recorded.Length);
        if (added.Length % block.Length != 0)
        {
            return ExcludeOutcome.ExcludeChanged;
        }

        for (int offset = 0; offset < added.Length; offset += block.Length)
        {
            if (!added.Slice(offset, block.Length).SequenceEqual(block))
            {
                return ExcludeOutcome.ExcludeChanged;
            }
        }

        if (before is null)
        {
            File.Delete(file);
        }
        else
        {
            File.WriteAllBytes(file, recorded);
        }

        return ExcludeOutcome.Stripped;
    }

    private static bool TryRemove(string path)
    {
        try
        {
            // Never through a link: the path must resolve to itself, part by part.
            if (!Exists(path) || Diagnostics.FolderPaths.Resolved(path) is not string resolved || resolved != Path.TrimEndingDirectorySeparator(path))
            {
                return false;
            }

            if (Directory.Exists(path))
            {
                if (Directory.EnumerateFileSystemEntries(path).Any())
                {
                    return false;
                }

                Directory.Delete(path);
                return true;
            }

            FileInfo file = new(path);
            bool empty = file.Length == 0;
            bool commonDir = file.Name == CommonDirFile && file.Length == CommonDirContent.Length && File.ReadAllBytes(path).AsSpan().SequenceEqual(CommonDirContent);
            if (!empty && !commonDir)
            {
                return false;
            }

            File.Delete(path);
            return true;
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static bool Exists(string path) => new FileInfo(path).LinkTarget is not null || File.Exists(path) || Directory.Exists(path);
}
