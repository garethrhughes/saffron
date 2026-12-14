namespace Saffron.Contracts.Threads;

/// <summary>Why the file view refused a path (feature 0018, AC-7; DQ-194 for its sentences).</summary>
public enum FileViewRefusal
{
    /// <summary>It resolves, after links, outside the thread's working folder and the project's <c>.saffron/reports/</c>, or into a git folder.</summary>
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
    /// links, to a regular file of at most 2 MiB of UTF-8 inside the thread's working folder or its project's
    /// <c>.saffron/reports/</c>; otherwise why not.
    /// </summary>
    Task<FileViewResult> ReadForViewAsync(ThreadId thread, string path, CancellationToken cancellationToken);
}
