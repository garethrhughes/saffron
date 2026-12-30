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

    /// <summary>
    /// The list, or null when there is more than Saffron compares. Behind the snapshot gate. A comparison with <c>HEAD</c> that can't be made leaves the list as it is from its start:
    /// too much is offered, and never too little.
    /// </summary>
    /// <exception cref="GitOperationException">The list from its start can't be read.</exception>
    private async Task<IReadOnlyList<ToCommit>?> ListToCommitAsync(SnapshotPlace place, CommitPlace commitPlace, SnapshotRecord first, CommitHistory history, TreeCapture capture, CancellationToken cancellationToken)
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
    /// A snapshot holds a file as it is on the disk, and git's own copy may have another form (git-lfs, line ends), so such a file differs from <c>HEAD</c> for ever. Only git can say that
    /// it doesn't. A file that is new or gone is never asked about.
    /// </summary>
    private async Task<IReadOnlyList<ToCommit>> WithoutWhatGitFindsUnchangedAsync(CommitPlace place, List<ToCommit> offered, CancellationToken cancellationToken)
    {
        ReadOnlyMemory<byte>[] asked = [.. offered.Where(file => file.Change.Change == RawChange.Modified).Select(file => file.Change.Path)];
        if (asked.Length == 0)
        {
            return offered;
        }

        PathSet same = new([]);
        foreach (ReadOnlyMemory<byte> path in await git.ListSameAsHeadAsync(place, asked, cancellationToken).ConfigureAwait(false))
        {
            same.Add(path);
        }

        return [.. offered.Where(file => file.Change.Change != RawChange.Modified || !same.Holds(file.Change.Path))];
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
