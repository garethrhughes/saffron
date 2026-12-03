namespace Saffron.Core.Workspace;

/// <summary>A folder and the entries, relative to it, that a runtime is known to create there (feature 0004, section 5.2, Z-1).</summary>
public sealed record LeftoverPlace(string Folder, IReadOnlyList<string> Entries);

/// <summary>
/// What was recorded before a spawn: the listed entries that were absent, and the bytes of the exclude file (null when it
/// did not exist). Serialisable as it is, so the adapter can keep it as a pending record and tidy a turn cut short at the next start.
/// </summary>
/// <param name="StartedAtUnixMs">When the turn started (review G): a late replay removes only what changed in its start-up window.</param>
public sealed record LeftoverRecord(IReadOnlyList<string> AbsentPaths, string? ExcludeFile, byte[]? ExcludeBytes, long? StartedAtUnixMs = null);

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

    /// <summary>Tests only: called between the last check of the exclude file and its write (review F).</summary>
    internal static readonly AsyncLocal<Action<string>?> BeforeExcludeWrite = new();

    public static LeftoverRecord Record(IEnumerable<LeftoverPlace> places, string? excludeFile)
    {
        ArgumentNullException.ThrowIfNull(places);
        List<string> absent = [];
        foreach (LeftoverPlace place in places)
        {
            foreach (string entry in place.Entries)
            {
                // Entries are written with '/'; on Windows the path must use its own separator, or it never equals its
                // resolved form and is never removed (CI run 47001504936).
                string path = Path.Combine(place.Folder, entry.Replace('/', Path.DirectorySeparatorChar));
                if (!Exists(path))
                {
                    absent.Add(path);
                }
            }
        }

        byte[]? bytes = excludeFile is not null && File.Exists(excludeFile) ? File.ReadAllBytes(excludeFile) : null;
        return new LeftoverRecord(absent, excludeFile, bytes);
    }

    /// <summary>Allowed before the recorded start: the record is written just before the spawn, on the same clock to the millisecond.</summary>
    private static readonly TimeSpan StartSlack = TimeSpan.FromSeconds(1);

    /// <summary>
    /// Review G (F6): a turn cut short, tidied before the thread's next turn. Its end is not known, so only an entry whose
    /// status-change time (ctime, <paramref name="changedAt"/>) falls within <paramref name="window"/> after the recorded
    /// start is removed: what the CLI makes as it starts. Anything else of a listed name, or with no start or ctime known,
    /// is left: the user may have made it since. The exclude file is handled as in <see cref="Tidy"/>.
    /// </summary>
    public static TidyResult TidyLate(LeftoverRecord record, ReadOnlySpan<byte> excludeBlock, Func<string, long?> changedAt, TimeSpan window)
    {
        ArgumentNullException.ThrowIfNull(record);
        ArgumentNullException.ThrowIfNull(changedAt);
        if (record.StartedAtUnixMs is not long started)
        {
            return new TidyResult(0, record.ExcludeFile is null ? ExcludeOutcome.Unchanged : TidyExclude(record.ExcludeFile, record.ExcludeBytes, excludeBlock));
        }

        long from = started - (long)StartSlack.TotalMilliseconds;
        long until = started + (long)window.TotalMilliseconds;
        List<string> inWindow = [.. record.AbsentPaths.Where(path => changedAt(path) is long at && at >= from && at <= until)];
        return Tidy(record with { AbsentPaths = inWindow }, excludeBlock);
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

        // Review F: read again just before writing, and replace the file whole by a rename in its own folder, so a line the
        // user added meanwhile is never lost and no reader sees it half written. Residual: the moment between the two.
        BeforeExcludeWrite.Value?.Invoke(file);
        if (!File.ReadAllBytes(file).AsSpan().SequenceEqual(now))
        {
            return ExcludeOutcome.ExcludeChanged;
        }

        if (before is null)
        {
            File.Delete(file);
            return ExcludeOutcome.Stripped;
        }

        string temporary = Path.Combine(Path.GetDirectoryName(file)!, "." + Path.GetFileName(file) + ".saffron-" + Guid.NewGuid().ToString("N"));
        try
        {
            using (FileStream written = new(temporary, FileMode.CreateNew, FileAccess.Write))
            {
                written.Write(recorded);
                written.Flush(flushToDisk: true);
            }

            if (!OperatingSystem.IsWindows())
            {
                File.SetUnixFileMode(temporary, File.GetUnixFileMode(file));
            }

            File.Move(temporary, file, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporary))
            {
                File.Delete(temporary);
            }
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
