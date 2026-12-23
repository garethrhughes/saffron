using Microsoft.Win32.SafeHandles;

namespace Saffron.Core.Diagnostics;

/// <summary>Why <see cref="IFileIdentityReader.OpenRegularFile"/> opened nothing (DQ-199: each has its own sentence).</summary>
public enum FileOpenRefusal
{
    /// <summary>It opened: <see cref="FileOpening.Handle"/> is set.</summary>
    None,

    /// <summary>Nothing is there, or a folder on the way is not.</summary>
    Missing,

    /// <summary>The user may not read it (EACCES, EPERM).</summary>
    NotAllowed,

    /// <summary>A folder.</summary>
    Folder,

    /// <summary>A pipe, a socket, a device, a link, or anything else that is not a regular file.</summary>
    NotRegular,

    /// <summary>The path leads out of the root it was opened beneath (R-070: <c>RESOLVE_BENEATH</c>'s EXDEV), or the root is gone.</summary>
    Outside,
}

/// <summary>A regular file opened read-only, or why not.</summary>
public readonly record struct FileOpening(SafeFileHandle? Handle, FileOpenRefusal Refusal = FileOpenRefusal.None)
{
    /// <summary>How many names the open file has in its file system (hard links); 0 when that isn't known.</summary>
    public ulong Links { get; init; }

    public static FileOpening Refused(FileOpenRefusal refusal) => new(null, refusal);
}
