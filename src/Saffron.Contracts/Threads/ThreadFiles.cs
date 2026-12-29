namespace Saffron.Contracts.Threads;

/// <summary>Why the file view refused a path (feature 0018, AC-7; DQ-194 for its sentences).</summary>
public enum FileViewRefusal
{
    /// <summary>It resolves, after links, outside the thread's working folder and its reports in Saffron's store, or into a git folder.</summary>
    OutsideThread,

    /// <summary>Nothing is there.</summary>
    Missing,

    /// <summary>Over <see cref="FileViewText.MaxBytes"/>.</summary>
    TooLarge,

    /// <summary>Not valid UTF-8 text.</summary>
    NotText,

    /// <summary>A pipe, a socket, a device or anything else that is not a regular file (DQ-199).</summary>
    NotAFile,

    /// <summary>The user may not read it (DQ-199).</summary>
    NotAllowed,

    /// <summary>A folder (DQ-199).</summary>
    Folder,
}

/// <summary>What the file view was given.</summary>
public abstract record FileViewResult;

/// <summary>Why a Markdown file is shown as its source only (feature 0050, AC-12).</summary>
public enum FileNotFormatted
{
    /// <summary>More blocks than the parser cuts a text into.</summary>
    TooManyBlocks,

    /// <summary>A line over <see cref="FileViewText.MostLineCharacters"/>.</summary>
    LongLine,

    /// <summary>A block over <see cref="FileViewText.MostBlockCharacters"/>.</summary>
    LargeBlock,

    /// <summary>The parser failed on it.</summary>
    NotRead,
}

/// <summary>The file's text, read-only. <paramref name="IsMarkdown"/>: it can be drawn as a reply is too, from <see cref="Blocks"/>.</summary>
public sealed record FileViewText(string Text, bool IsMarkdown) : FileViewResult
{
    public const int MostLineCharacters = 2000;
    public const int MostBlockCharacters = 30_000;

    /// <summary>A Markdown file as a reply's blocks, with nothing of it left out; empty for any other file, an empty one, and where <see cref="NotFormatted"/> says why not.</summary>
    public IReadOnlyList<TextBlock> Blocks { get; init; } = [];

    /// <summary>Why a Markdown file has no <see cref="Blocks"/>.</summary>
    public FileNotFormatted? NotFormatted { get; init; }

    /// <summary>
    /// The file that was opened is one an agent is told by, or is among such files (AC-11a, 4): a folder that agents read their files from is on its real path, or its name is
    /// one such as <c>AGENTS.md</c>. It is shown as its source first, wherever it was opened from.
    /// </summary>
    public bool InstructsAgents { get; init; }

    /// <summary>
    /// The name of the file that was opened, links resolved: another than the one asked for where that is a symbolic link. A card that waits can name it by either
    /// (AC-11a, 3). Null: not known.
    /// </summary>
    public string? OpenedName { get; init; }

    /// <summary>Its name alone: a log or an exception must never hold a file's text.</summary>
    public override string ToString() => nameof(FileViewText);

    /// <summary>The largest file the view opens: 2 MiB.</summary>
    public const int MaxBytes = 2 * 1024 * 1024;
}

public sealed record FileViewRefused(FileViewRefusal Reason) : FileViewResult;

/// <summary>Files a thread's steps named, opened read-only inside Saffron (feature 0018, section 4). Nothing is handed to the OS.</summary>
public interface IThreadFiles
{
    /// <summary>
    /// The text of <paramref name="path"/> (relative to the thread's working folder, or absolute) when it resolves, after
    /// links, to a regular file of at most 2 MiB of UTF-8 inside the thread's working folder or its reports in Saffron's
    /// store (ADR 0063, point 10); otherwise why not.
    /// </summary>
    Task<FileViewResult> ReadForViewAsync(ThreadId thread, string path, CancellationToken cancellationToken);

    /// <summary>
    /// Copies the thread's report <paramref name="report"/> (a path its <c>report_written</c> gave) into
    /// <paramref name="folder"/>, relative to the project, through the folder policy (ADR 0063, point 10): the user's choice,
    /// never a workflow's. Saving changes the project's files, so a review of the tree before it no longer covers it. The file is
    /// made new, never replacing one (a name taken gets <c>-2</c>); under <c>.saffron/</c> only <c>reports</c> may be named.
    /// </summary>
    Task<ReportSaveResult> SaveReportToProjectAsync(ThreadId thread, string report, string folder, CancellationToken cancellationToken);
}

/// <summary>Saving a report into the project (feature 0020, AC-13).</summary>
public static class ReportSaving
{
    /// <summary>The folder the save dialog offers first, relative to the project; the user can change it.</summary>
    public const string DefaultFolder = ".saffron/reports";
}

/// <summary>What saving a report into the project did.</summary>
public abstract record ReportSaveResult;

/// <summary>Saved, at <paramref name="Path"/> relative to the project, '/'-separated.</summary>
public sealed record ReportSaved(string Path) : ReportSaveResult;

public sealed record ReportNotSaved(ReportSaveRefusal Reason) : ReportSaveResult;

/// <summary>Why a report was not saved into the project.</summary>
public enum ReportSaveRefusal
{
    /// <summary>Not offered by this service.</summary>
    NotBuilt,

    /// <summary>The thread has no such report.</summary>
    NoReport,

    /// <summary>The thread has no project: a Scratchpad thread.</summary>
    NoProject,

    /// <summary>
    /// The folder policy refused the folder: outside the project, a link, a git folder, a folder the thread may not write, or
    /// <c>.saffron/</c> anywhere but its <c>reports</c>.
    /// </summary>
    FolderRefused,
}
