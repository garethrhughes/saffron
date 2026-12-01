namespace Saffron.Contracts.Changes;

/// <summary>
/// How one file's change is shown (feature 0005, section 8.3). Text: its lines follow. For every other kind no line
/// follows, and the panel says what the file is from the header alone: its sizes, its modes, <see cref="FileDiffHeader.IsLink"/>.
/// </summary>
public enum FileDiffKind { Text, Binary, TooLarge, ModeOnly, NestedRepository, Empty, Unreadable }

/// <summary>
/// Hunk: a hunk's header as git printed it (<c>@@ -a,b +c,d @@</c>), sent for every hunk, the first included; the panel
/// draws <c>@@ &lt;path&gt;</c> in place of a file's first (section 10.1). Note: a sentence the service writes about the line
/// before it, such as a missing final newline; it is not a line of the file.
/// </summary>
public enum DiffLineKind { Hunk, Context, Added, Removed, Note }

/// <param name="Text">Without its marker; safe to draw.</param>
/// <param name="OldNumber">The line's number before the change; null for an added line, a hunk header and a note.</param>
/// <param name="NewNumber">The line's number after the change; null for a removed line, a hunk header and a note.</param>
public sealed record DiffLine(DiffLineKind Kind, string Text, int? OldNumber = null, int? NewNumber = null);

/// <param name="FileId">The <see cref="ChangedFile.Id"/> that was opened.</param>
/// <param name="Path">For display only, as <see cref="ChangedFile.Path"/>.</param>
/// <param name="OldBytes">The file's size before; null when it did not exist.</param>
/// <param name="NewBytes">The file's size after; null when it no longer exists.</param>
/// <param name="IsLink">Either side is a symbolic link: its lines are the link's text.</param>
/// <param name="OldMode">The file's mode before as git writes it, such as <c>100644</c>; null when it did not exist.</param>
public sealed record FileDiffHeader(
    string FileId, string Path, ChangeKind Change, FileDiffKind Kind, long? OldBytes, long? NewBytes, bool IsLink,
    string? OldMode, string? NewMode);

/// <summary>A change to one open file's view state. A closed set; the view model ignores a kind it does not know.</summary>
public abstract record FileDiffDelta;

/// <summary>Always the first delta of a file's subscription.</summary>
public sealed record FileDiffOpened(FileDiffHeader Header) : FileDiffDelta;

/// <summary>Lines to append, in order. At most 2,000 in one delta (section 8.4).</summary>
public sealed record DiffLinesAppended(IReadOnlyList<DiffLine> Lines) : FileDiffDelta;

/// <summary>The last delta of every file's stream: no line follows, and the stream ends.</summary>
/// <param name="OmittedAtLeast">True when the count is a lower bound (the output bound was reached).</param>
/// <param name="LineEndingsOnly">The two sides differ only in their line endings.</param>
public sealed record FileDiffCompleted(int ShownLines, int OmittedLines, bool OmittedAtLeast, bool LineEndingsOnly) : FileDiffDelta;

public sealed record FileDiffBatch(IReadOnlyList<FileDiffDelta> Deltas);
