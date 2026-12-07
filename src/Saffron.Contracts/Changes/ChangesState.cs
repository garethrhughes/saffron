namespace Saffron.Contracts.Changes;

/// <summary>Which two snapshots are compared (feature 0005, section 5): the last turn's two ends, or the thread's first and newest.</summary>
public enum ChangesScope { ThisRound, WholeThread }

/// <summary>Why there is no list. None: there is one.</summary>
public enum ChangesEmpty
{
    None, Scratchpad, NotARepository, GitUnavailable, NothingRecorded, NoRoundYet, NoChanges, Unreadable, TooLargeToList,
}

/// <summary>Renamed: git paired a removed path with an added one by their content (DQ-65).</summary>
public enum ChangeKind { Added, Modified, Deleted, Renamed }

/// <param name="Id">Opaque. The UI hands it back to open the file and never reads it.</param>
/// <param name="Path">For display only: '/'-separated, made safe to draw by Core.</param>
/// <param name="OldPath">A rename's path before, as <paramref name="Path"/>; null for every other kind.</param>
public sealed record ChangedFile(string Id, ChangeKind Kind, string Path, string? OldPath = null);

/// <param name="RecordedFrom">Set when the thread's first snapshot is a late baseline: changes before it were not recorded.</param>
/// <param name="OutsideChanges">The folder changed between this thread's turns: Whole thread includes changes made outside it.</param>
/// <param name="Gap">An attempt failed between the two snapshots compared: earlier turns' changes are included.</param>
/// <param name="SkippedLarge">Files too large to record.</param>
/// <param name="SkippedNested">Nested repositories, which are not recorded.</param>
/// <param name="SkippedOther">Anything else that could not be recorded.</param>
public sealed record ChangesNotes(
    DateTimeOffset? RecordedFrom, bool OutsideChanges, bool Gap, int SkippedLarge, int SkippedNested, int SkippedOther);

/// <summary>Recording: a snapshot is being taken. Failed: the last one could not be written.</summary>
public enum RecordingState { Idle, Recording, Failed }

/// <param name="MoreFiles">Files beyond the list's bound.</param>
/// <param name="ThreadIsWorking">A turn is running: what is listed is the last finished round.</param>
/// <param name="SharedFolder">A My checkout thread: the folder is the user's, and other hands may change it.</param>
/// <param name="Round">The round the list ends at, counted from 1 (DQ-82); 0 when no round has ended.</param>
/// <param name="MostListed">
/// When <paramref name="Empty"/> is <see cref="ChangesEmpty.TooLargeToList"/>: the most files the engine lists, which this
/// list passed (DQ-95); 0 when the listing passed its size bound first, so no count is known.
/// </param>
public sealed record ChangesSnapshot(
    ChangesScope Scope, ChangesEmpty Empty, IReadOnlyList<ChangedFile> Files, int MoreFiles, ChangesNotes Notes,
    RecordingState Recording, bool ThreadIsWorking, bool SharedFolder, int Round = 0, int MostListed = 0);

/// <summary>A change to one Changes subscription's view state. A closed set; the view model ignores a kind it does not know.</summary>
public abstract record ChangesDelta;

/// <summary>Always the first delta of a subscription, and sent again whenever a snapshot is written for the thread.</summary>
public sealed record ChangesReset(ChangesSnapshot Snapshot) : ChangesDelta;

/// <summary>A snapshot started, finished or failed, or a turn started or ended; the list is unchanged.</summary>
public sealed record RecordingChanged(RecordingState Recording, bool ThreadIsWorking) : ChangesDelta;

public sealed record ChangesBatch(IReadOnlyList<ChangesDelta> Deltas);
