using Saffron.Contracts.Changes;
using Saffron.Contracts.Commits;
using Saffron.Contracts.Hosting;
using Saffron.Contracts.Threads;
using Saffron.Core.Changes;
using Saffron.Core.Git;
using Saffron.Core.Storage;
using Saffron.Core.Text;

namespace Saffron.Core.Threads;

/// <summary>
/// Feature 0057, AC-2: the commits a push would send that Saffron didn't make. Saffron's are those whose ids its own events hold: never by author or message, which whoever commits
/// chooses. One amended or rebased has another id, so it isn't Saffron's any more; nor is one of a thread that was deleted, whose events are gone.
/// </summary>
internal sealed partial class ThreadEngine
{
    private const int MostSubjectCharacters = 200;

    private static readonly IReadOnlyList<string> CommitMadeKind = [EventKinds.CommitMade];

    /// <summary>The ids of the commits since the start not made by Saffron, newest first, out of how many a push sends; null when it wouldn't send all of them.</summary>
    /// <param name="Earlier">How many more of those a push sends aren't Saffron's and were there before the thread.</param>
    /// <param name="IsAtLeast">There are more commits since the start than are counted.</param>
    private sealed record OutsideIds(IReadOnlyList<string> Commits, int? Of, bool IsAtLeast, int Earlier, CommitsToSend Sent)
    {
        public bool EarlierIsAtLeast { get; init; }
    }

    /// <summary>What the panel says of them, or null when there are none or no destination, with what a push sends. Behind the snapshot gate, for the private index.</summary>
    private async Task<(OutsideCommits? Outside, CommitsToSend? Sent)> OutsideCommitsAsync(
        ThreadEntry entry, Looked looked, CommitPlace commitPlace, SnapshotRecord first, CommitHistory history, PushDestinationRead read, CancellationToken cancellationToken)
    {
        if (read is not PushDestinationFound { Destination: PushDestination destination })
        {
            return (null, null);
        }

        if (await OutsideIdsAsync(entry, looked.Workspace!, commitPlace, first, history, destination, cancellationToken).ConfigureAwait(false) is not OutsideIds outside)
        {
            return (OutsideCommits.Unread, null);
        }

        int earlier = Math.Min(outside.Earlier, OutsideCommits.MostCounted);
        bool ofIsAtLeast = outside.Of > OutsideCommits.MostCounted;
        int? of = outside.Of is int counted ? Math.Min(counted, OutsideCommits.MostCounted) : null;
        if (outside.Commits.Count == 0)
        {
            return (earlier == 0 ? null : new OutsideCommits(0, of, []) { Earlier = earlier, EarlierIsAtLeast = outside.EarlierIsAtLeast, OfIsAtLeast = ofIsAtLeast }, outside.Sent);
        }

        string[] listed = [.. outside.Commits.Take(OutsideCommits.MostListed)];
        IReadOnlyList<CommitDetails>? details = await git.DescribeCommitsAsync(commitPlace, destination.Commit, listed, cancellationToken).ConfigureAwait(false);
        IReadOnlyList<ReadOnlyMemory<byte>>? notLookedAt = await git.ListNotLookedAtAsync(commitPlace, looked.Place!, cancellationToken).ConfigureAwait(false);
        OutsideCommits drawn = new(
            Math.Min(outside.Commits.Count, OutsideCommits.MostCounted), of,
            details is null ? [.. listed.Select(commit => new OutsideCommit(Short(commit), string.Empty, [], 0) { IsUnread = true })] : [.. details.Select(DrawnOf)])
        {
            IsAtLeast = outside.IsAtLeast,
            OfIsAtLeast = ofIsAtLeast,
            Earlier = earlier,
            EarlierIsAtLeast = outside.EarlierIsAtLeast,
            NotLookedAt = [.. (notLookedAt ?? []).Take(OutsideCommits.MostNotLookedAt).Select(path => DiffText.Path(path.Span, changes.MostLineCharacters))],
            MoreNotLookedAt = Math.Max(0, (notLookedAt?.Count ?? 0) - OutsideCommits.MostNotLookedAt),
            NotLookedAtUnread = notLookedAt is null,
        };
        return (drawn, outside.Sent);
    }

    /// <summary>Whether there is one now, after a commit: true as well when it can't be told.</summary>
    private async Task<bool> HasOutsideCommitsAsync(ThreadEntry entry, CancellationToken cancellationToken)
    {
        WorkspaceRecord? workspace;
        SnapshotRecord? first;
        lock (entry.Gate)
        {
            workspace = entry.Workspace;
            first = entry.Snapshots.MinBy(row => row.N);
        }

        if (workspace is null || first is null || PlaceOf(entry) is not SnapshotPlace place)
        {
            return false;
        }

        CommitPlace commitPlace = CommitPlaceOf(workspace, place);
        if (await git.ReadPushDestinationAsync(commitPlace, cancellationToken).ConfigureAwait(false) is not PushDestinationFound { Destination: PushDestination destination })
        {
            return false;
        }

        CommitHistory history = await ReadCommitHistoryAsync(entry, cancellationToken).ConfigureAwait(false);
        return await OutsideIdsAsync(entry, workspace, commitPlace, first, history, destination, cancellationToken).ConfigureAwait(false) is not { Commits.Count: 0 };
    }

    private static bool IsHeldAtPublish(ThreadEntry entry)
    {
        lock (entry.Gate)
        {
            return HeldPublishStep(entry) is not null;
        }
    }

    /// <summary>
    /// Counted from the thread's start alone, which Saffron itself recorded: what was there before can't be this thread's agents', and in My checkout it is mostly the user's own work. What a
    /// pull or a merge brought in since is counted too: Saffron never fetches, so it has no record of its own of what the remote had, and a command could have moved the ref that says so.
    /// Null when it can't be told.
    /// </summary>
    private async Task<OutsideIds?> OutsideIdsAsync(
        ThreadEntry entry, WorkspaceRecord workspace, CommitPlace place, SnapshotRecord first, CommitHistory history, PushDestination destination, CancellationToken cancellationToken)
    {
        if (!StartIsKnown(workspace, first, out string? start))
        {
            return null;
        }

        string[] pushed = [.. PushesTo(history, destination).Distinct(StringComparer.Ordinal)];
        if (await git.ListCommitsToSendAsync(place, destination, start, pushed, cancellationToken).ConfigureAwait(false) is not CommitsToSend sent)
        {
            return null;
        }

        IReadOnlySet<string> made = history.Made;
        if (sent.FromStart.Concat(sent.Earlier).Any(commit => !made.Contains(commit)))
        {
            made = await MadeForTheProjectAsync(entry, made, cancellationToken).ConfigureAwait(false);
        }

        // "N of the M to push" only when all N are among the M: what the remote has is only as the repository says, and a pulled commit is there already.
        string[] outside = [.. sent.FromStart.Where(commit => !made.Contains(commit))];
        return new OutsideIds(outside, outside.All(sent.FromRemote.ToHashSet(StringComparer.Ordinal).Contains) ? sent.FromRemote.Count : null, sent.FromStart.Count >= CommitsToSend.Most, sent.Earlier.Count(commit => !made.Contains(commit)), sent)
        {
            EarlierIsAtLeast = sent.FromRemote.Count >= CommitsToSend.Most,
        };
    }

    /// <summary>
    /// The commit the thread started from, as Saffron recorded it: none for a repository that had no commit. A first snapshot taken late, after a turn, says nothing of the start, and a
    /// commit made in that turn would go unseen.
    /// </summary>
    private static bool StartIsKnown(WorkspaceRecord workspace, SnapshotRecord first, out string? start)
    {
        bool worktree = workspace.Kind == WorkspaceKind.Worktree;
        start = worktree ? workspace.BaseCommit : first.HeadCommit;
        return worktree || first.Kind == SnapshotKinds.Baseline;
    }

    /// <summary>The commits Saffron pushed for the thread to <paramref name="destination"/>, oldest first.</summary>
    private static IEnumerable<string> PushesTo(CommitHistory history, PushDestination destination) => history.Pushes
        .Where(push => string.Equals(push.Remote, destination.Remote, StringComparison.Ordinal) && string.Equals(push.Destination, destination.DestinationBranch, StringComparison.Ordinal))
        .Select(push => push.Commit);

    /// <summary><paramref name="own"/> and the ids of the commits Saffron made for the project's other threads: they may share a folder, or a branch that was merged.</summary>
    private async Task<IReadOnlySet<string>> MadeForTheProjectAsync(ThreadEntry entry, IReadOnlySet<string> own, CancellationToken cancellationToken)
    {
        string? projectId = ProjectOf(entry);
        HashSet<string> made = new(own, StringComparer.Ordinal);
        foreach (ThreadEntry other in catalog.All().Where(other => !ReferenceEquals(other, entry) && string.Equals(ProjectOf(other), projectId, StringComparison.Ordinal)))
        {
            long after = 0;
            IReadOnlyList<StoredEvent> page;
            do
            {
                page = await store.ReadEventsAfterAsync(other.Id, after, CommitEventPage, CommitMadeKind, cancellationToken).ConfigureAwait(false);
                foreach (StoredEvent stored in page)
                {
                    after = stored.Seq;
                    if (ReadPayload(stored.PayloadJson, EventJson.Default.CommitMadePayload) is { } commit)
                    {
                        made.Add(commit.Commit);
                    }
                }
            }
            while (page.Count == CommitEventPage);
        }

        return made;
    }

    private static string Short(string commit) => commit[..Math.Min(ShortCommitLength, commit.Length)];

    private OutsideCommit DrawnOf(CommitDetails commit)
    {
        Dictionary<string, InTheEnd> differing = new(StringComparer.Ordinal);
        foreach (ChangedEntry change in commit.Differing ?? [])
        {
            // From the tip to the commit: what was added isn't in the tip, and what was removed is only there.
            if (change.Change != RawChange.Deleted)
            {
                differing[KeyOf(change)] = change.Change == RawChange.Added ? InTheEnd.Gone : InTheEnd.Changed;
            }
        }

        (ChangedEntry Change, InTheEnd End)[] files =
        [
            .. (commit.Changes ?? []).Select(change => (Change: change, End: change.Change == RawChange.Deleted ? InTheEnd.AsHere : differing.GetValueOrDefault(KeyOf(change), InTheEnd.AsHere)))
                .OrderBy(file => file.End == InTheEnd.AsHere),
        ];
        return new OutsideCommit(
            Short(commit.Commit), CodedText.Cut(HiddenCharacters.Replace(commit.Subject), MostSubjectCharacters),
            [.. files.Take(OutsideCommits.MostFiles).Select(file => new OutsideCommitFile(KindOf(file.Change.Change), DiffText.Path(file.Change.Path.Span, changes.MostLineCharacters), file.End))],
            Math.Max(0, files.Length - OutsideCommits.MostFiles))
        {
            NotInTheEnd = files.Count(file => file.End != InTheEnd.AsHere),
            IsUnread = commit.Changes is null || commit.Differing is null,
        };

        static string KeyOf(ChangedEntry change) => Convert.ToBase64String(change.Path.Span);
    }
}
