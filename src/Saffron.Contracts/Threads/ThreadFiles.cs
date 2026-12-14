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

/// <summary>The file's text, read-only. <paramref name="IsMarkdown"/>: drawn as the Agents screen draws Markdown; otherwise as mono text.</summary>
public sealed record FileViewText(string Text, bool IsMarkdown) : FileViewResult
{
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
