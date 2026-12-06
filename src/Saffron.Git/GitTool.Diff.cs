using System.Globalization;
using System.Text;
using Saffron.Core.Git;

namespace Saffron.Git;

/// <summary>
/// The diff between two snapshots, read from the thread's own store (feature 0005, section 8). Plumbing only, against a
/// bare store that names no work tree: no attribute of the tree is read, no external diff and no textconv is allowed,
/// and the configuration is the store's, not the repository's. A file's name and content are an agent's: the list is
/// read as bytes, and a patch by its hunk counts.
/// </summary>
public sealed partial class GitTool
{
    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    public async Task<ChangeList> ListChangesAsync(SnapshotPlace place, string fromCommit, string toCommit, int mostFiles, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(place);
        ArgumentNullException.ThrowIfNull(fromCommit);
        ArgumentNullException.ThrowIfNull(toCommit);
        ArgumentOutOfRangeException.ThrowIfNegative(mostFiles);
        string git = SnapshotGit();
        StoreSession store = await DiffStoreAsync(git, place, "diff_list", fromCommit, toCommit, cancellationToken).ConfigureAwait(false);
        GitRun listed = await _runner.RunAsync(
            git, "diff_list", GitCommands.ChangedFiles(place.StoreDirectory, fromCommit, toCommit, place.Scope), readOnly: true, store.Drivers, _options.DiffTimeout, cancellationToken,
            new GitCall(new StoreCall(Diff: true), MostOutputBytes: _options.MostListOutputBytes)).ConfigureAwait(false);
        if (listed is { OutputTooLarge: true, TimedOut: false })
        {
            return new ChangeList([], 0, TooLargeToList: true);
        }

        if (!listed.Succeeded || RawDiffParser.Parse(listed.Output) is not IReadOnlyList<ChangedEntry> entries)
        {
            throw Fail("diff_list", Code(listed));
        }

        return new ChangeList(entries.Count <= mostFiles ? entries : [.. entries.Take(mostFiles)], entries.Count, TooLargeToList: false);
    }

    public async Task<FilePatch> ReadPatchAsync(SnapshotPlace place, string fromCommit, string toCommit, ChangedEntry entry, DiffLimits limits, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(place);
        ArgumentNullException.ThrowIfNull(fromCommit);
        ArgumentNullException.ThrowIfNull(toCommit);
        ArgumentNullException.ThrowIfNull(entry);
        ArgumentNullException.ThrowIfNull(limits);
        string git = SnapshotGit();
        StoreSession store = await DiffStoreAsync(git, place, "diff_patch", fromCommit, toCommit, cancellationToken).ConfigureAwait(false);
        string? oldPath = entry.Change == RawChange.Renamed ? PathText(entry.OldPath.Span) : null;
        if (!IsObjectId(entry.OldId) || !IsObjectId(entry.NewId) || PathText(entry.Path.Span) is not string path || (entry.Change == RawChange.Renamed && oldPath is null))
        {
            // A name that is not UTF-8 cannot be handed back to git through .NET (R-047).
            throw Fail("diff_patch", SnapshotCodes.GitFailed);
        }

        long? oldBytes = await BlobSizeAsync(git, store, entry.OldId, entry.OldMode, cancellationToken).ConfigureAwait(false);
        long? newBytes = await BlobSizeAsync(git, store, entry.NewId, entry.NewMode, cancellationToken).ConfigureAwait(false);
        if (oldBytes > limits.MostBlobBytes || newBytes > limits.MostBlobBytes)
        {
            // Git is not asked for the patch.
            return new FilePatch(Binary: false, oldBytes, newBytes, TooLarge: true, [], TotalLines: 0, TotalIsAtLeast: false);
        }

        if (entry.OldMode == RawDiffParser.GitLinkMode || entry.NewMode == RawDiffParser.GitLinkMode || entry.OldId == entry.NewId)
        {
            // A nested repository's entry, or a change of mode only: there is no line to show.
            return new FilePatch(Binary: false, oldBytes, newBytes, TooLarge: false, [], TotalLines: 0, TotalIsAtLeast: false);
        }

        GitRun patch = await _runner.RunAsync(
            git, "diff_patch", oldPath is null ? GitCommands.Patch(place.StoreDirectory, fromCommit, toCommit, path) : GitCommands.RenamePatch(place.StoreDirectory, fromCommit, toCommit, oldPath, path),
            readOnly: true, store.Drivers, _options.DiffTimeout, cancellationToken,
            new GitCall(new StoreCall(Diff: true), MostOutputBytes: limits.MostOutputBytes)).ConfigureAwait(false);
        bool cut = patch is { OutputTooLarge: true, TimedOut: false, ExitCode: 0 };
        if (!patch.Succeeded && !cut)
        {
            throw Fail("diff_patch", Code(patch));
        }

        try
        {
            ParsedPatch parsed = PatchParser.Parse(patch.Output, limits.MostLines, cut);
            return new FilePatch(parsed.Binary, oldBytes, newBytes, TooLarge: false, parsed.Binary ? [] : parsed.Lines, parsed.Binary ? 0 : parsed.TotalLines, TotalIsAtLeast: cut);
        }
        catch (FormatException)
        {
            throw Fail("diff_patch", SnapshotCodes.GitFailed);
        }
    }

    /// <summary>The store, there and unchanged, for a diff between two ids that look like ids. A store that has gone is a diff that can no longer be read.</summary>
    private async Task<StoreSession> DiffStoreAsync(string git, SnapshotPlace place, string verb, string fromCommit, string toCommit, CancellationToken cancellationToken)
    {
        CheckPlace(place, verb);
        try
        {
            if (!IsObjectId(fromCommit) || !IsObjectId(toCommit) || !SnapshotStoreFiles.Exists(place))
            {
                throw Fail(verb, SnapshotCodes.GitFailed);
            }

            return await UseStoreAsync(git, place, forCapture: false, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            throw Fail(verb, SnapshotCodes.StoreFailed);
        }
    }

    /// <summary>Command 15: a side's size; null when the file was not there on that side, or the entry is a nested repository's.</summary>
    private async Task<long?> BlobSizeAsync(string git, StoreSession store, string objectId, string mode, CancellationToken cancellationToken)
    {
        if (mode == RawDiffParser.GitLinkMode || objectId.All(digit => digit == '0'))
        {
            return null;
        }

        GitRun sized = await _runner.RunAsync(
            git, "blob_size", GitCommands.BlobSize(store.Place.StoreDirectory, objectId), readOnly: true, store.Drivers, _options.CommandTimeout, cancellationToken,
            new GitCall(new StoreCall(Diff: true))).ConfigureAwait(false);
        return sized.Succeeded && long.TryParse(sized.Text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out long size)
            ? size
            : throw Fail("blob_size", Code(sized));
    }

    private static string? PathText(ReadOnlySpan<byte> path)
    {
        try
        {
            return path.Length == 0 || path.Contains((byte)0) ? null : StrictUtf8.GetString(path);
        }
        catch (ArgumentException)
        {
            return null;
        }
    }
}
