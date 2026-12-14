using System.Text;
using Saffron.Core.Diagnostics;

namespace Saffron.Sandbox;

/// <summary>What the host-socket cover reads of the host's files; a test stands in for it.</summary>
internal interface IHostFiles
{
    /// <summary>The entry at <paramref name="path"/>, not followed; null when there is none. Throws <see cref="UnauthorizedAccessException"/> when a folder on the way cannot be searched.</summary>
    EntryStat? Lstat(string path);

    /// <summary>As <see cref="Lstat(string)"/>, at a path given as raw bytes, as a socket's name is.</summary>
    EntryStat? Lstat(byte[] path);

    /// <summary>The folder as the kernel reaches it, links followed (<see cref="FolderPaths.Resolved"/>); null when it cannot be resolved.</summary>
    string? Resolved(string folder);

    /// <summary>
    /// The first folder on the way to <paramref name="path"/> this user cannot search, links followed; null when there is
    /// none, which includes a folder on the way that is missing (a host-network container's own in-container path: the
    /// caller then refuses, R-077).
    /// </summary>
    EntryStat? Blocking(string path);

    /// <summary>The user Saffron and its commands run as.</summary>
    uint User { get; }

    /// <summary>Each entry of the folder, by its raw name, with what <c>statx</c> says of it, not followed.</summary>
    IReadOnlyList<(byte[] Name, EntryStat Stat)> EntriesOf(string folder);
}

/// <summary>
/// The host's own files, through <see cref="Posix"/>. With a <see cref="MountTable"/>, each entry's device is its mount's
/// (<see cref="MountTable.DeviceOf"/>), the one a socket dump gives, not the one <c>statx</c> gives (infosec F-1, F-2).
/// </summary>
internal sealed class SystemHostFiles(MountTable? mounts) : IHostFiles
{
    public EntryStat? Lstat(string path) => Mapped(Posix.Lstat(path), path);

    public EntryStat? Lstat(byte[] path)
    {
        ArgumentNullException.ThrowIfNull(path);
        return Mapped(Posix.Lstat(path), Encoding.UTF8.GetString(path));
    }

    private EntryStat? Mapped(EntryStat? entry, string path)
    {
        if (mounts is null || entry is not EntryStat found)
        {
            return entry;
        }

        HostDevice device = mounts.DeviceOf(found.MountId, path);
        return found with { DeviceMajor = device.Major, DeviceMinor = device.Minor };
    }

    public string? Resolved(string folder) => FolderPaths.Resolved(folder);

    public uint User => Posix.EffectiveUser;

    public EntryStat? Blocking(string path)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        string[] steps = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
        string folder = "/";
        for (int index = 0; index < steps.Length; index++)
        {
            if (!Posix.CanSearch(folder))
            {
                // Its own parent could be searched, or the loop would have stopped there: it can be looked at.
                return Posix.Stat(folder);
            }

            if (index == steps.Length - 1)
            {
                break;
            }

            folder = folder.TrimEnd('/') + "/" + steps[index];
        }

        return null;
    }

    public IReadOnlyList<(byte[] Name, EntryStat Stat)> EntriesOf(string folder)
    {
        int descriptor = Posix.OpenFolder(Posix.FromRoot, Encoding.UTF8.GetBytes(folder));
        if (descriptor < 0)
        {
            throw new IOException("The folder could not be opened.");
        }

        try
        {
            List<(byte[], EntryStat)> entries = [];
            foreach ((byte[] name, _) in Posix.Entries(descriptor))
            {
                // An entry gone since the folder was read is not there to reach.
                if (Mapped(Posix.LstatAt(descriptor, name), folder.TrimEnd('/') + "/" + Encoding.UTF8.GetString(name)) is EntryStat stat)
                {
                    entries.Add((name, stat));
                }
            }

            return entries;
        }
        finally
        {
            Posix.Close(descriptor);
        }
    }
}
