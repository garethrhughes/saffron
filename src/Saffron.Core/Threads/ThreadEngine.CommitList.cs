using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Logging;
using Saffron.Contracts.Commits;
using Saffron.Core.Git;
using Saffron.Core.Storage;

namespace Saffron.Core.Threads;

/// <summary>
/// Feature 0057, AC-1: what a commit would take. The files that changed since Saffron's last commit, or since the thread's first snapshot, that still differ from <c>HEAD</c>: the
/// user, or an agent without the sandbox, may have committed some of them, or undone a commit. Files the user had changed before the thread, in My checkout, stay out.
/// </summary>
internal sealed partial class ThreadEngine
{
    /// <summary>
    /// The most files each comparison behind the list may name: far more than a commit takes, as a merge from another branch changes many and none of them is offered.
    /// </summary>
    private const int MostCompared = 100_000;

    /// <param name="From">The commit or tree <paramref name="Change"/> is a change from: <c>HEAD</c> where a commit Saffron didn't make has the file, and otherwise where the list starts.</param>
    private sealed record ToCommit(ChangedEntry Change, string From);

    /// <param name="Files">What a commit takes.</param>
    /// <param name="NoCopy">Changed files it doesn't take, by their paths, as no snapshot holds them as they are.</param>
    private sealed record CommitList(IReadOnlyList<ToCommit> Files, IReadOnlyList<ReadOnlyMemory<byte>> NoCopy);

    /// <summary>
    /// What <see cref="CommitState.Listed"/> is: the commit the branch is at, the branch (in My checkout another may be checked out at the same commit), and each change with its paths and how it would be taken. Not the tree, which is asked about on its own.
    /// </summary>
    private static string FingerprintOf(string? head, string? headRef, IReadOnlyList<ToCommit> list)
    {
        using IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        hash.AppendData(Encoding.UTF8.GetBytes((head ?? string.Empty) + "\0" + (headRef ?? string.Empty) + "\0"));
        foreach (ToCommit file in list)
        {
            hash.AppendData([(byte)file.Change.Change]);
            hash.AppendData(file.Change.Path.Span);
            hash.AppendData([0]);
            hash.AppendData(file.Change.OldPath.Span);
            hash.AppendData([0]);
        }

        return Convert.ToHexStringLower(hash.GetHashAndReset());
    }

    /// <summary>
    /// What a commit takes, or null when there is more than Saffron compares. Behind the snapshot gate. A file no snapshot holds as it is (ignored though tracked, too large, or one git was
    /// told not to look at) isn't Saffron's to commit: a comparison calls it deleted, or shows what it was, and a commit would put in what nobody was shown, a secret included.
    /// </summary>
    /// <exception cref="GitOperationException">The list from its start can't be read, or which files the snapshots hold can't be told.</exception>
    private async Task<CommitList?> ListToCommitAsync(SnapshotPlace place, CommitPlace commitPlace, SnapshotRecord first, CommitHistory history, TreeCapture capture, CancellationToken cancellationToken)
    {
        if (await ListChangedAsync(place, commitPlace, first, history, capture, cancellationToken).ConfigureAwait(false) is not IReadOnlyList<ToCommit> changed)
        {
            return null;
        }

        IReadOnlyList<ReadOnlyMemory<byte>> notHeld = await git.ListNotHeldAsync(place, [.. changed.SelectMany(file => HalvesOf(file.Change))], cancellationToken).ConfigureAwait(false);
        return new CommitList(Without(changed, notHeld), notHeld);
    }

    /// <summary>
    /// The files that changed, or null when there is more than Saffron compares. Behind the snapshot gate. A comparison with <c>HEAD</c> that can't be made leaves the list as it is from its start:
    /// too much is offered, and never too little.
    /// </summary>
    /// <exception cref="GitOperationException">The list from its start can't be read.</exception>
    private async Task<IReadOnlyList<ToCommit>?> ListChangedAsync(SnapshotPlace place, CommitPlace commitPlace, SnapshotRecord first, CommitHistory history, TreeCapture capture, CancellationToken cancellationToken)
    {
        string from = history.LastTree ?? first.CommitId;
        ChangeList list = await git.ListChangesAsync(place, from, capture.Tree, MostCompared, cancellationToken).ConfigureAwait(false);
        if (list.TooLargeToList || list.Total > list.Entries.Count)
        {
            return null;
        }

        ToCommit[] whole = [.. list.Entries.Select(change => new ToCommit(change, from))];
        string? headBefore = history.LastCommit?.Commit ?? first.HeadCommit;
        if (capture.Head is not string head || (whole.Length == 0 && head == headBefore))
        {
            return whole;
        }

        try
        {
            ChangeList fromHead = await git.ListChangesAsync(place, head, capture.Tree, MostCompared, cancellationToken).ConfigureAwait(false);
            if (fromHead.TooLargeToList || fromHead.Total > fromHead.Entries.Count)
            {
                return whole;
            }

            PathSet differing = new(fromHead.Entries);
            if (headBefore is null || head == headBefore)
            {
                return [.. whole.Where(file => differing.HoldsAny(file.Change))];
            }

            ChangeList moved = await git.ListChangesAsync(place, headBefore, head, MostCompared, cancellationToken).ConfigureAwait(false);
            if (moved.TooLargeToList || moved.Total > moved.Entries.Count)
            {
                return [.. whole.Where(file => differing.HoldsAny(file.Change))];
            }

            // A file that commits Saffron didn't make have, or that a commit undone no longer has, is offered as it differs from HEAD; a rename goes with both its names.
            PathSet committed = new(moved.Entries);
            foreach (ToCommit file in whole.Where(file => committed.HoldsAny(file.Change)).ToArray())
            {
                committed.Add(file.Change);
            }

            List<ToCommit> offered =
            [
                .. whole.Where(file => !committed.HoldsAny(file.Change) && differing.HoldsAny(file.Change)),
                .. fromHead.Entries.Where(committed.HoldsAny).Select(change => new ToCommit(change, head)),
            ];
            return await WithoutWhatGitFindsUnchangedAsync(commitPlace, offered, cancellationToken).ConfigureAwait(false);
        }
        catch (GitOperationException failure)
        {
            CommitListNotCompared(logger, failure.Code);
            return whole;
        }
    }

    /// <summary>
    /// A snapshot isn't what git sees: it holds a file as it is on the disk where git may keep another form (git-lfs, line ends), and it leaves out what is ignored, large, in a submodule
    /// or outside a sparse checkout. Such a file differs from <c>HEAD</c> for ever, so git is asked about each. A rename is asked about as the two files it is, as git may find only one of
    /// them changed.
    /// </summary>
    private async Task<IReadOnlyList<ToCommit>> WithoutWhatGitFindsUnchangedAsync(CommitPlace place, List<ToCommit> offered, CancellationToken cancellationToken)
    {
        if (offered.Count == 0)
        {
            return offered;
        }

        return Without(offered, await git.ListSameAsHeadAsync(place, [.. offered.SelectMany(file => HalvesOf(file.Change))], cancellationToken).ConfigureAwait(false));
    }

    /// <summary><paramref name="files"/> without <paramref name="paths"/>: of a rename with one of its two among them, the other stays.</summary>
    private static IReadOnlyList<ToCommit> Without(IReadOnlyList<ToCommit> files, IReadOnlyList<ReadOnlyMemory<byte>> paths)
    {
        if (paths.Count == 0)
        {
            return files;
        }

        PathSet left = new([]);
        foreach (ReadOnlyMemory<byte> path in paths)
        {
            left.Add(path);
        }

        return [.. files.SelectMany(file => HalvesOf(file.Change).Any(half => left.Holds(half.Path)) ? HalvesOf(file.Change).Where(half => !left.Holds(half.Path)).Select(half => file with { Change = half }) : [file])];
    }

    /// <summary>A rename as the file that went and the one that came; any other change as it is.</summary>
    private static ChangedEntry[] HalvesOf(ChangedEntry change)
    {
        const string noMode = "000000";
        return change.Change != RawChange.Renamed ? [change] :
        [
            new ChangedEntry(RawChange.Deleted, change.OldMode, noMode, change.OldId, new string('0', change.OldId.Length), change.OldPath),
            new ChangedEntry(RawChange.Added, noMode, change.NewMode, new string('0', change.NewId.Length), change.NewId, change.Path),
        ];
    }

    /// <summary>Paths by their bytes, a rename's both.</summary>
    private sealed class PathSet
    {
        private readonly HashSet<string> _paths = new(StringComparer.Ordinal);

        public PathSet(IEnumerable<ChangedEntry> changes)
        {
            foreach (ChangedEntry change in changes)
            {
                Add(change);
            }
        }

        public void Add(ReadOnlyMemory<byte> path) => _paths.Add(KeyOf(path));

        public void Add(ChangedEntry change)
        {
            Add(change.Path);
            if (change.Change == RawChange.Renamed)
            {
                Add(change.OldPath);
            }
        }

        public bool Holds(ReadOnlyMemory<byte> path) => _paths.Contains(KeyOf(path));

        public bool HoldsAny(ChangedEntry change) => Holds(change.Path) || (change.Change == RawChange.Renamed && Holds(change.OldPath));

        private static string KeyOf(ReadOnlyMemory<byte> path) => Convert.ToBase64String(path.Span);
    }

    [LoggerMessage(EventId = 1262, Level = LogLevel.Warning, Message = "Files to commit not compared with HEAD: {Code}")]
    private static partial void CommitListNotCompared(ILogger logger, string code);
}
