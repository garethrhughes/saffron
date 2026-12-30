namespace Saffron.Core.Git;

/// <summary>Where a thread's snapshots are taken from and kept (feature 0005, section 3.1). Every path is absolute but Scope.</summary>
/// <param name="StoreDirectory">Saffron's own bare repository for the thread, in the data folder.</param>
/// <param name="IndexFile">The thread's private index, beside the store.</param>
/// <param name="WorkTree">The worktree's root, or a checkout's repository root.</param>
/// <param name="SourceGitDirectory">The thread's own git folder: read only, for the seed and HEAD.</param>
/// <param name="CommonDirectory">Whose objects the store borrows and whose info/exclude it copies.</param>
/// <param name="Scope">The thread's working folder under the work tree, '/'-separated; empty for all of it.</param>
public sealed record SnapshotPlace(
    string ThreadId, string StoreDirectory, string IndexFile, string WorkTree, string SourceGitDirectory, string CommonDirectory, string Scope);

/// <summary>What a capture left out, as counts (section 3.4, step 6). Never a path.</summary>
public sealed record SnapshotSkips(int TooLarge, int Nested, int Other)
{
    public static SnapshotSkips None { get; } = new(0, 0, 0);
}

/// <param name="Tree">The tree object's id in the thread's store.</param>
/// <param name="Head">The checkout's HEAD commit at that moment; null when it has none.</param>
/// <param name="Seed">One of <see cref="SnapshotSeeds"/>: for the log.</param>
/// <param name="StoreMade">
/// The store holds no snapshot: this capture made it, or an earlier one did and no snapshot has been written into it since
/// (that capture failed or was cut short). Any snapshot the thread has a row for is gone (section 6.3; X2d-I4).
/// </param>
/// <param name="HoldsUnseen">
/// The folder holds something no snapshot looks into: a submodule that isn't empty, or a file the user told git not to look at (skip-worktree, assume-unchanged) that is there. A change
/// in it leaves <paramref name="Tree"/> as it was. True too when that couldn't be told. Apart from <paramref name="Skips"/>, which counts new or changed files.
/// </param>
public sealed record TreeCapture(string Tree, string? Head, SnapshotSkips Skips, bool HoldsUnseen, string Seed, bool StoreMade)
{
    /// <summary>Every change of a file git doesn't ignore changes <see cref="Tree"/>, so the same tree is the same files (feature 0051, AC-14 and AC-15).</summary>
    public bool IsWhole => Skips == SnapshotSkips.None && !HoldsUnseen;
}

/// <summary>
/// A raw entry's status (section 8.1). Other: a letter that cannot arise between two trees; drawn as modified, not trusted.
/// Renamed: git paired a deletion with an addition by their content (DQ-65).
/// </summary>
public enum RawChange { Added, Deleted, Modified, TypeChanged, Other, Renamed }

/// <param name="OldMode">Six octal digits as git prints them; <c>000000</c> when the file did not exist.</param>
/// <param name="OldId">The blob's id; all zeros when the file did not exist.</param>
/// <param name="Path">The path's bytes as git printed them, relative to the work tree's top.</param>
/// <param name="OldPath">A rename's path before, as <paramref name="Path"/>; empty for every other entry.</param>
public sealed record ChangedEntry(RawChange Change, string OldMode, string NewMode, string OldId, string NewId, ReadOnlyMemory<byte> Path, ReadOnlyMemory<byte> OldPath = default);

/// <param name="Entries">The first entries, at most the number asked for, in git's order.</param>
/// <param name="Total">Every entry git listed, those beyond <paramref name="Entries"/> included.</param>
/// <param name="TooLargeToList">The list's raw output passed its bound: <paramref name="Entries"/> is empty and <paramref name="Total"/> is not known.</param>
public sealed record ChangeList(IReadOnlyList<ChangedEntry> Entries, int Total, bool TooLargeToList);

/// <param name="MostBlobBytes">A side larger than this is not asked for: <see cref="FilePatch.TooLarge"/>.</param>
/// <param name="MostLines">Lines kept in <see cref="FilePatch.Lines"/>; the rest are counted.</param>
/// <param name="MostOutputBytes">Where reading the patch stops: the count is then a lower bound.</param>
public sealed record DiffLimits(long MostBlobBytes, int MostLines, int MostOutputBytes);

/// <summary>One file's change between two snapshots (section 8.2).</summary>
/// <param name="Binary">Git called the file binary: there are no lines.</param>
/// <param name="OldBytes">The blob's size before; null when the file did not exist.</param>
/// <param name="TooLarge">A side passed <see cref="DiffLimits.MostBlobBytes"/>: git was not asked for the patch and there are no lines.</param>
/// <param name="Lines">Marker removed, decoded as UTF-8; not yet made safe to draw. At most <see cref="DiffLimits.MostLines"/>.</param>
/// <param name="TotalLines">Every line after the patch's header, hunk headers and notes included, those beyond <paramref name="Lines"/> too.</param>
/// <param name="TotalIsAtLeast">The output bound was reached: <paramref name="TotalLines"/> is a lower bound.</param>
public sealed record FilePatch(bool Binary, long? OldBytes, long? NewBytes, bool TooLarge, IReadOnlyList<PatchLine> Lines, int TotalLines, bool TotalIsAtLeast);

/// <param name="Marker">One of <see cref="PatchMarkers"/>.</param>
/// <param name="Text">
/// The line without its marker. For a hunk header, the whole line as git printed it (<c>@@ -a,b +c,d @@ …</c>); for a note,
/// git's words without the backslash and the space.
/// </param>
/// <param name="OldNumber">The line's number before the change: context and removed lines, and a hunk header's first line on that side.</param>
/// <param name="NewNumber">The line's number after the change: context and added lines, and a hunk header's first line on that side (DQ-69).</param>
public sealed record PatchLine(char Marker, string Text, int? OldNumber, int? NewNumber);

/// <summary>What a <see cref="PatchLine"/> is, by the character a unified diff starts the line with.</summary>
public static class PatchMarkers
{
    public const char Context = ' ';
    public const char Added = '+';
    public const char Removed = '-';

    /// <summary>A hunk header. Also where a type change starts its second section (section 8.2): the lines after it count from its numbers.</summary>
    public const char Hunk = '@';

    /// <summary>Git's <c>\ No newline at end of file</c>, about the line before it.</summary>
    public const char Note = '\\';
}

/// <summary>A snapshot's kind, in the <c>git_snapshot</c> row, the <c>snapshot</c> event and the commit's message (sections 6.1 and 7).</summary>
public static class SnapshotKinds
{
    public const string Baseline = "baseline";
    public const string LateBaseline = "late_baseline";
    public const string BeforeTurn = "before_turn";
    public const string AfterTurn = "after_turn";
}

/// <summary>What the private index started from (section 3.4, step 3). <see cref="Kept"/>: it already existed.</summary>
public static class SnapshotSeeds
{
    public const string Kept = "kept";
    public const string CheckoutIndex = "checkout_index";
    public const string HeadTree = "head_tree";
    public const string Empty = "empty";
}

/// <summary>The fixed codes a snapshot or a diff fails with (section 6.3). A <see cref="GitOperationException"/> carries one; so does a failed <c>snapshot</c> event.</summary>
public static class SnapshotCodes
{
    public const string GitMissing = "git_missing";
    public const string GitChanged = "git_changed";
    public const string TimedOut = "timed_out";
    public const string StoreFailed = "store_failed";
    public const string StoreChanged = "store_changed";
    public const string RepositoryUnreachable = "repository_unreachable";

    /// <summary>The repository keeps its references outside its git folder (<see cref="ReferenceStorage"/>).</summary>
    public const string RepositoryUnsupported = "repository_unsupported";
    public const string WorkspaceMissing = "workspace_missing";
    public const string TooManyFiles = "too_many_files";
    public const string TooMuchData = "too_much_data";
    public const string TooManyFilters = "too_many_filters";
    public const string TreeChanging = "tree_changing";
    public const string GitFailed = "git_failed";

    /// <summary>The row and event could not be written. The engine's own: git never fails with it.</summary>
    public const string StoreWriteFailed = "store_write_failed";

    /// <summary>
    /// Only from <see cref="IGitTool.WriteSnapshotAsync"/>: a ref with that number is already there, left by a crash between
    /// the ref and its row. The engine prunes and retries once (section 3.4, step 10); it is never written to an event.
    /// </summary>
    public const string RefExists = "ref_exists";
}
