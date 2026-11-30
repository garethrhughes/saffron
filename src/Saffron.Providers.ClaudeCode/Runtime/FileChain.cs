using Saffron.Core.Diagnostics;

namespace Saffron.Providers.ClaudeCode.Runtime;

/// <summary>What walking a program's link chain found.</summary>
/// <param name="Refusal">Null when every file and folder passed; otherwise a refusal code.</param>
/// <param name="TargetPath">The final target with every link on its way followed, when the walk got that far.</param>
/// <param name="Target">The final target's identity, when the walk got that far.</param>
/// <param name="Hops">The number of links followed.</param>
internal sealed record ChainWalk(string? Refusal, string? TargetPath, FileIdentity? Target, int Hops);

/// <summary>
/// Walks a program's chain from where it was found on PATH to its final target (feature 0002, section 2.2, step
/// 2): each link, and the target, and the folder that holds each, and every folder above that up to the root
/// (infosec F8). Refused when any of them is owned by anyone but
/// the user or root, or (not a link) has other-write, or group-write unless the group is the user's private group
/// (departure X-4). A link's own mode bits are not read: Linux gives every link 0777 and never consults them.
/// </summary>
internal static class FileChain
{
    public const string Missing = "runtime_missing";
    public const string RefusedOwner = "refused_owner";
    public const string RefusedMode = "refused_mode";
    public const string RefusedNotFile = "refused_not_file";

    private const int MostHops = 40;
    private const uint GroupWrite = 0x10;
    private const uint OtherWrite = 0x2;
    private const uint Sticky = 0x200;
    private const uint RootUser = 0;

    /// <param name="readLink">A link's target as written in it, or null when it is not a link.</param>
    public static ChainWalk Walk(string found, IFileIdentityReader reader, Func<string, string?> readLink)
    {
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(readLink);
        string current = Path.GetFullPath(found);
        for (int hops = 0; hops <= MostHops; hops++)
        {
            string? parent = Path.GetDirectoryName(current);
            if (parent is null)
            {
                return new ChainWalk(RefusedNotFile, null, null, hops);
            }

            if (FolderPaths.Resolved(parent) is not string folder)
            {
                // A folder on the way whose links cannot be read, or too many links: as for one that cannot be read.
                return new ChainWalk(Missing, null, null, hops);
            }

            current = Path.Combine(folder, Path.GetFileName(current));
            FileIdentity? holder = reader.Read(folder);
            FileIdentity? file = reader.Read(current);
            if (holder is null || file is null)
            {
                return new ChainWalk(Missing, null, null, hops);
            }

            if (!holder.IsDirectory)
            {
                return new ChainWalk(RefusedNotFile, null, null, hops);
            }

            if ((Refusal(holder, reader) ?? AncestorRefusal(folder, reader) ?? Refusal(file, reader)) is string refused)
            {
                return new ChainWalk(refused, current, file.IsLink ? null : file, hops);
            }

            if (!file.IsLink)
            {
                return file.IsRegularFile ? new ChainWalk(null, current, file, hops) : new ChainWalk(RefusedNotFile, current, file, hops);
            }

            string? next = readLink(current);
            if (string.IsNullOrEmpty(next))
            {
                return new ChainWalk(Missing, null, null, hops);
            }

            current = Path.GetFullPath(next, folder);
        }

        // A loop, or a chain longer than the kernel itself would follow.
        return new ChainWalk(RefusedNotFile, null, null, MostHops);
    }

    /// <summary>The same file: device, inode, size, and modification and status-change times (infosec F7).</summary>
    public static bool SameFile(FileIdentity left, FileIdentity right) =>
        left.Device == right.Device && left.Inode == right.Inode && left.Size == right.Size && left.ModifiedUnixMs == right.ModifiedUnixMs
        && left.ChangedUnixMs == right.ChangedUnixMs;

    /// <summary>
    /// Infosec F8: whoever can write a folder above the chain can rename the chain away and put another in its
    /// place, so every folder from the holder's parent up to the root is held to the same rules. One that cannot be
    /// read is treated as missing. The second review (pending the owner's review): a root-owned folder with the
    /// sticky bit (<c>/tmp</c>) is accepted, because others can add entries to it but cannot rename or remove the
    /// entry the walk goes through, which the next folder down is checked to be the user's or root's.
    /// </summary>
    private static string? AncestorRefusal(string folder, IFileIdentityReader reader)
    {
        for (string? above = Path.GetDirectoryName(folder); above is not null; above = Path.GetDirectoryName(above))
        {
            if (reader.Read(above) is not FileIdentity identity)
            {
                return Missing;
            }

            if (identity is { IsDirectory: true, IsLink: false, OwnerId: RootUser } && (identity.Mode & Sticky) != 0)
            {
                continue;
            }

            if (Refusal(identity, reader) is string refused)
            {
                return refused;
            }
        }

        return null;
    }

    private static string? Refusal(FileIdentity identity, IFileIdentityReader reader)
    {
        if (identity.OwnerId != reader.CurrentUserId && identity.OwnerId != RootUser)
        {
            return RefusedOwner;
        }

        if (identity.IsLink)
        {
            return null;
        }

        // A sticky holder is not excused: the bit stops others deleting a file, not adding one beside it.
        if ((identity.Mode & OtherWrite) != 0 || ((identity.Mode & GroupWrite) != 0 && !reader.IsPrivateGroup(identity.GroupId)))
        {
            return RefusedMode;
        }

        return null;
    }
}
