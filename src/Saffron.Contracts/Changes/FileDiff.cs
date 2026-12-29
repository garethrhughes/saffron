namespace Saffron.Contracts.Changes;

/// <summary>
/// How one file's change is shown (feature 0005, section 8.3). Text: its lines follow. For every other kind no line
/// follows, and the panel says what the file is from the header alone: its sizes, its modes, its link's target. Link: a
/// symbolic link after the change, <see cref="FileDiffHeader.LinkTarget"/> where it points (DQ-68). RenamedOnly: a
/// rename whose content and mode did not change.
/// </summary>
public enum FileDiffKind { Text, Binary, TooLarge, ModeOnly, NestedRepository, Empty, Unreadable, Link, RenamedOnly }

/// <summary>
/// Hunk: a hunk's header as git printed it (<c>@@ -a,b +c,d @@</c>), sent for every hunk, the first included; the panel
/// draws <c>@@ &lt;path&gt;</c> in place of a file's first (section 10.1) and a divider naming its first new line in place of
/// each later one (DQ-69). Note: a sentence the service writes about the line before it, such as a missing final
/// newline; it is not a line of the file.
/// </summary>
public enum DiffLineKind { Hunk, Context, Added, Removed, Note }

/// <param name="Text">Without its marker; safe to draw. Tabs are spaces to the next multiple of four (DQ-74).</param>
/// <param name="OldNumber">The line's number before the change; null for an added line and a note. A hunk's: its first line before.</param>
/// <param name="NewNumber">The line's number after the change; null for a removed line and a note. A hunk's: its first line after (DQ-69).</param>
/// <param name="Hidden">The characters that would draw as nothing or move other text, each standing in <paramref name="Text"/> as one U+FFFD; null when there are none (DQ-74).</param>
public sealed record DiffLine(DiffLineKind Kind, string Text, int? OldNumber = null, int? NewNumber = null, IReadOnlyList<HiddenCharacter>? Hidden = null);

/// <summary>A hidden character of a diff line: the panel draws its code point in a warn tag (DQ-74).</summary>
/// <param name="Index">Where its U+FFFD stands in <see cref="DiffLine.Text"/>, in UTF-16 units.</param>
/// <param name="CodePoint">What it was.</param>
public sealed record HiddenCharacter(int Index, int CodePoint);

/// <param name="FileId">The <see cref="ChangedFile.Id"/> that was opened.</param>
/// <param name="Path">For display only, as <see cref="ChangedFile.Path"/>.</param>
/// <param name="OldBytes">The file's size before; null when it did not exist.</param>
/// <param name="NewBytes">The file's size after; null when it no longer exists.</param>
/// <param name="IsLink">Either side is a symbolic link: its lines are the link's text.</param>
/// <param name="OldMode">The file's mode before as git writes it, such as <c>100644</c>; null when it did not exist.</param>
/// <param name="LinkTarget">For <see cref="FileDiffKind.Link"/>: where the link points, safe to draw.</param>
/// <param name="Lines">For <see cref="FileDiffKind.Text"/>: how many lines the change has, those beyond the bound too, before any of them is sent; no hunk's header is counted.</param>
/// <param name="LinesAtLeast">That count is a lower bound.</param>
public sealed record FileDiffHeader(
    string FileId, string Path, ChangeKind Change, FileDiffKind Kind, long? OldBytes, long? NewBytes, bool IsLink,
    string? OldMode, string? NewMode, string? LinkTarget = null, int Lines = 0, bool LinesAtLeast = false);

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
