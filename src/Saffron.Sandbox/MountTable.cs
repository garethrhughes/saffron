using System.Globalization;
using System.Text;
using Saffron.Core.Commands;

namespace Saffron.Sandbox;

/// <summary>
/// The host's mounts, from <c>/proc/self/mountinfo</c>: for each, its id, the device of its file system (the superblock's,
/// <c>s_dev</c>, the one a <c>NETLINK_SOCK_DIAG</c> dump gives), its mount point and whether it is writable. A file's device
/// is its mount's, found by the mount id <c>statx</c> gives, else by the longest mount point over its path; never the device
/// <c>statx</c> gives, which on Btrfs is a subvolume's own and on overlayfs may be a layer's (feature 0023, infosec F-1, F-2).
/// </summary>
internal sealed class MountTable
{
    private readonly Dictionary<ulong, Mount> _byId;
    private readonly List<Mount> _inOrder;

    private MountTable(List<Mount> inOrder)
    {
        _inOrder = inOrder;
        _byId = [];
        foreach (Mount mount in inOrder)
        {
            _byId[mount.Id] = mount;
        }
    }

    /// <summary>Each mount's point and device, in the order they were mounted.</summary>
    public IEnumerable<(string Point, HostDevice Device)> Mounts => _inOrder.Select(mount => (mount.Point, mount.Device));

    /// <summary>
    /// Reads the mount list. Throws <see cref="SandboxStartException"/> (<see cref="SandboxReasons.HostSocketUnsafe"/>) for a
    /// line it cannot read: what a command sees cannot then be told.
    /// </summary>
    public static MountTable Parse(string mountInfo)
    {
        ArgumentNullException.ThrowIfNull(mountInfo);
        List<Mount> mounts = [];
        foreach (string line in mountInfo.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            // "36 35 98:0 /mnt1 /mnt2 rw,noatime master:1 - ext3 /dev/root rw": id, parent, device, root, point, options.
            string[] fields = line.Split(' ');
            if (fields.Length < 6
                || !ulong.TryParse(fields[0], NumberStyles.None, CultureInfo.InvariantCulture, out ulong id)
                || Device(fields[2]) is not HostDevice device
                || Unescaped(fields[4]) is not string point)
            {
                throw new SandboxStartException(SandboxReasons.HostSocketUnsafe);
            }

            mounts.Add(new Mount(id, device, point, fields[5].Split(',')[0] == "rw"));
        }

        return new MountTable(mounts);
    }

    /// <summary>
    /// The device of the file at <paramref name="path"/> reached through mount <paramref name="mountId"/>: that mount's; for
    /// an id it does not list (0: the kernel did not say), the top mount at the longest mount point over the path. Throws
    /// <see cref="SandboxStartException"/> when no mount is over it.
    /// </summary>
    public HostDevice DeviceOf(ulong mountId, string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        if (mountId != 0 && _byId.TryGetValue(mountId, out Mount? mount))
        {
            return mount.Device;
        }

        Mount? over = null;
        foreach (Mount each in _inOrder)
        {
            // The later of two mounts at one point is the one on top.
            if (BwrapArguments.IsInside(path, each.Point) && (over is null || each.Point.Length >= over.Point.Length))
            {
                over = each;
            }
        }

        return over?.Device ?? throw new SandboxStartException(SandboxReasons.HostSocketUnsafe);
    }

    /// <summary>Whether mount <paramref name="mountId"/> is writable; null for one it does not list.</summary>
    public bool? Writable(ulong mountId) => _byId.TryGetValue(mountId, out Mount? mount) ? mount.Writable : null;

    /// <summary>A <c>major:minor</c> field.</summary>
    private static HostDevice? Device(string field)
    {
        string[] parts = field.Split(':');
        return parts.Length == 2 && uint.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out uint major)
            && uint.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out uint minor)
            ? new HostDevice(major, minor)
            : null;
    }

    /// <summary>A mountinfo path, its octal escapes (<c>\040</c> for a space) undone; null when one is not three octal digits or the path is not absolute.</summary>
    private static string? Unescaped(string field)
    {
        if (!field.StartsWith('/'))
        {
            return null;
        }

        List<byte> bytes = [];
        for (int index = 0; index < field.Length; index++)
        {
            if (field[index] != '\\')
            {
                bytes.AddRange(Encoding.UTF8.GetBytes(field[index].ToString()));
                continue;
            }

            if (index + 3 >= field.Length || !field[(index + 1)..(index + 4)].All(digit => digit is >= '0' and <= '7'))
            {
                return null;
            }

            bytes.Add(Convert.ToByte(field.Substring(index + 1, 3), 8));
            index += 3;
        }

        return Encoding.UTF8.GetString([.. bytes]);
    }

    private sealed record Mount(ulong Id, HostDevice Device, string Point, bool Writable);
}
