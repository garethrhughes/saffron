using Microsoft.Win32.SafeHandles;

namespace Saffron.Core.Diagnostics;

/// <summary>What the pinning checks read about a path (feature 0002, section 2.4). Times are Unix milliseconds.</summary>
/// <param name="Mode">The permission bits, as in <c>st_mode &amp; 07777</c>.</param>
/// <param name="ChangedUnixMs">The status-change time (ctime), which every write, chmod or rename moves and no user call can set (infosec F7).</param>
public sealed record FileIdentity(
    bool IsLink, bool IsRegularFile, bool IsDirectory, uint OwnerId, uint GroupId, uint Mode,
    ulong Device, ulong Inode, long Size, long ModifiedUnixMs, long ChangedUnixMs = 0);

/// <summary>What looking at a path found: its identity; or none, with whether that is because nothing is there.</summary>
/// <param name="IsAbsent">True only when nothing is there (ENOENT). False with no identity: the path could not be read.</param>
public readonly record struct FileLookup(FileIdentity? Identity, bool IsAbsent);

/// <summary>
/// Reads a path's identity without following a link. The Linux implementation calls <c>statx</c>; on a platform
/// without one every check fails closed (D-16). Registered by the heads.
/// </summary>
public interface IFileIdentityReader
{
    /// <summary>False where identities cannot be read: every pinning check then refuses (<c>refused_unsupported_platform</c>).</summary>
    bool IsSupported { get; }

    /// <summary>The effective user id of this process.</summary>
    uint CurrentUserId { get; }

    /// <summary>The identity of the path itself (a link is not followed). Null when it does not exist or cannot be read.</summary>
    FileIdentity? Read(string path);

    /// <summary>
    /// As <see cref="Read"/>, telling "not there" from "could not be read" (infosec N4 of the second round of slice
    /// 2a): a check that accepts an absent path must refuse one it could not read.
    /// </summary>
    FileLookup Lookup(string path);

    /// <summary>
    /// True when <paramref name="groupId"/> is the current user's private group: the user's primary group, named as
    /// the user, with no other members listed (feature 0002, departure X-4). Group write is tolerated only then.
    /// </summary>
    bool IsPrivateGroup(uint groupId);

    /// <summary>
    /// <paramref name="relative"/> below <paramref name="root"/> opened read-only when it is a regular file and not itself a
    /// link (feature 0018, section 4; infosec over 4c streams A and D, M-2); for anything else, or when it cannot be opened, why
    /// not (DQ-199). <paramref name="root"/> is a real path, links already resolved; <see cref="FileOpenRefusal.Outside"/> when
    /// the path leads out of it. The Linux implementation opens the root, then the path beneath it with <c>openat2</c> and
    /// <c>RESOLVE_BENEATH</c> (R-070), never following the last link or waiting, and checks the open file is regular, so
    /// nothing outside the root is opened and a pipe or a device swapped in after any look is neither read nor waited on.
    /// There is no default that looks and then opens: every reader says how it opens (infosec over 4c, so a production reader
    /// cannot fall back to the racy order silently).
    /// </summary>
    FileOpening OpenRegularFile(string root, string relative);

    /// <summary>
    /// As <see cref="OpenRegularFile"/>, but a link anywhere on the way is refused too, one that stays beneath <paramref name="root"/> included (feature 0051, infosec L-6): the
    /// file opened is the one at that very path. The Linux implementation has <c>openat2</c> refuse them as it opens; where that is missing, it looks at each step first.
    /// </summary>
    FileOpening OpenWithoutLinks(string root, string relative);

    /// <summary>
    /// The bytes of a small file that is not Saffron's own (feature 0005, infosec F-2), only when the path is a regular
    /// file, not a link, of at most <paramref name="most"/> bytes. Null for anything else: nothing there, a link, a
    /// folder, a FIFO, a device, a larger file, or a file that cannot be read. The Linux implementation opens without
    /// following a link and without blocking, then checks the open file itself, so nothing swapped in between the look and
    /// the open is read or waited on. This default looks first and then reads, for a platform or a fake without that.
    /// </summary>
    byte[]? ReadSmallRegularFile(string path, long most)
    {
        if (Read(path) is not { IsRegularFile: true, IsLink: false } identity || identity.Size > most)
        {
            return null;
        }

        try
        {
            byte[] content = File.ReadAllBytes(path);
            return content.LongLength <= most ? content : null;
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
