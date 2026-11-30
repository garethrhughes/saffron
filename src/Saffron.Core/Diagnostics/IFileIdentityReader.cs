namespace Saffron.Core.Diagnostics;

/// <summary>What the pinning checks read about a path (feature 0002, section 2.4). Times are Unix milliseconds.</summary>
/// <param name="Mode">The permission bits, as in <c>st_mode &amp; 07777</c>.</param>
/// <param name="ChangedUnixMs">The status-change time (ctime), which every write, chmod or rename moves and no user call can set (infosec F7).</param>
public sealed record FileIdentity(
    bool IsLink, bool IsRegularFile, bool IsDirectory, uint OwnerId, uint GroupId, uint Mode,
    ulong Device, ulong Inode, long Size, long ModifiedUnixMs, long ChangedUnixMs = 0);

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

    /// <summary>The identity of the path itself (a link is not followed). Null when it does not exist.</summary>
    FileIdentity? Read(string path);

    /// <summary>
    /// True when <paramref name="groupId"/> is the current user's private group: the user's primary group, named as
    /// the user, with no other members listed (feature 0002, departure X-4). Group write is tolerated only then.
    /// </summary>
    bool IsPrivateGroup(uint groupId);
}
