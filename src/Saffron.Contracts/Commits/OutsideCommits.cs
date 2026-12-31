using Saffron.Contracts.Changes;

namespace Saffron.Contracts.Commits;

/// <summary>
/// The commits made since the thread started, in the branch a push would send, that Saffron has no record of making (feature 0057, AC-2): the user's own, an agent's, or other people's that a merge brought in. Saffron can't tell which,
/// so nothing here says who made one. They were made without Saffron's review rule, so none counts as reviewed.
/// </summary>
/// <param name="Count">How many; 0 when there are only <see cref="Earlier"/> ones, or when <see cref="IsUnread"/>.</param>
/// <param name="OfCommits">
/// Out of how many that a push sends. Null when not all of them are among those, as the repository says: a commit that was pulled in and the remote has, or a changed record of the remote.
/// </param>
/// <param name="Listed">The newest first, at most <see cref="MostListed"/>.</param>
public sealed record OutsideCommits(int Count, int? OfCommits, IReadOnlyList<OutsideCommit> Listed)
{
    /// <summary>The most commits that are listed with their files; the rest are counted in <see cref="MoreCommits"/>.</summary>
    public const int MostListed = 50;

    /// <summary>The most files listed for one commit; the rest are counted in <see cref="OutsideCommit.MoreFiles"/>.</summary>
    public const int MostFiles = 20;

    /// <summary>The most files named in <see cref="NotLookedAt"/>.</summary>
    public const int MostNotLookedAt = 20;

    /// <summary>The most commits that are counted.</summary>
    public const int MostCounted = 10_000;

    /// <summary>There are more since the start than <see cref="MostCounted"/>: <see cref="Count"/> is the least there are.</summary>
    public bool IsAtLeast { get; init; }

    /// <summary>A push sends more than <see cref="MostCounted"/>, as a first one of a long history does: <see cref="OfCommits"/> is the least.</summary>
    public bool OfIsAtLeast { get; init; }

    /// <summary>
    /// Commits the same push sends that Saffron didn't make either and that are from before the thread: a fact, with no press of its own. As the repository says what the remote has. Saffron's
    /// own, for any thread, aren't counted.
    /// </summary>
    public int Earlier { get; init; }

    /// <summary>There are more than <see cref="Earlier"/>, which is the least there are.</summary>
    public bool EarlierIsAtLeast { get; init; }

    /// <summary>Commit and Push are two presses: there is one since the start, or it can't be told.</summary>
    public bool NeedsItsOwnPress => IsUnread || Count > 0;

    /// <summary>Saffron couldn't tell which commits would be sent, so there may be some that it didn't make.</summary>
    public bool IsUnread { get; init; }

    /// <summary>Files that git was told not to look at (<c>assume-unchanged</c>, <c>skip-worktree</c>) and that are there: a change in one shows in no list. Paths, as drawn.</summary>
    public IReadOnlyList<string> NotLookedAt { get; init; } = [];

    /// <summary>More such files than <see cref="NotLookedAt"/> names.</summary>
    public int MoreNotLookedAt { get; init; }

    /// <summary>Whether there are such files couldn't be told.</summary>
    public bool NotLookedAtUnread { get; init; }

    /// <summary>The commits counted and not listed.</summary>
    public int MoreCommits => Count - Listed.Count;

    /// <summary>What can't be told: said as such, never as none.</summary>
    public static OutsideCommits Unread { get; } = new(0, 0, []) { IsUnread = true };
}

/// <summary>One of them.</summary>
/// <param name="ShortId">Its first seven characters.</param>
/// <param name="Subject">Its first line, each hidden character as U+FFFD; cut when very long.</param>
/// <param name="Files">What it changed, from its first parent; those the final files don't hold as it does come first. At most <see cref="OutsideCommits.MostFiles"/>.</param>
/// <param name="MoreFiles">Files it changed beyond <paramref name="Files"/>.</param>
public sealed record OutsideCommit(string ShortId, string Subject, IReadOnlyList<OutsideCommitFile> Files, int MoreFiles)
{
    /// <summary>How many of its files, listed or not, it holds in a form that the final files don't: a push sends that too.</summary>
    public int NotInTheEnd { get; init; }

    /// <summary>Its files, or how they compare with the final ones, couldn't be read.</summary>
    public bool IsUnread { get; init; }
}

/// <param name="Path">As drawn.</param>
public sealed record OutsideCommitFile(ChangeKind Kind, string Path, InTheEnd InTheEnd = InTheEnd.AsHere);

/// <summary>What the last of the commits to be sent has of a file, beside the commit that changed it.</summary>
public enum InTheEnd
{
    /// <summary>The same, or the commit removed it.</summary>
    AsHere,

    /// <summary>Another version of it.</summary>
    Changed,

    /// <summary>No such file.</summary>
    Gone,
}
