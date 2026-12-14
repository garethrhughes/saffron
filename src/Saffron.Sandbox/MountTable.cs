using System.Globalization;
using System.Text;
using Saffron.Core.Commands;

namespace Saffron.Sandbox;

/// <summary>
/// The host's mounts, from <c>/proc/self/mountinfo</c>: for each, its id, the device of its file system (the superblock's,
/// <c>s_dev</c>, the one a <c>NETLINK_SOCK_DIAG</c> dump gives), its mount point and whether it is writable. A file's device
/// is its mount's, found by the mount id <c>statx</c> gives; never the device <c>statx</c> gives, which on Btrfs is a
/// subvolume's own and on overlayfs may be a layer's (feature 0023, infosec F-1, F-2). A mount id the list does not hold has
/// the list read again, then refuses the command; so does no mount id at all (a kernel older than 5.8; infosec N-2). The
/// list is decoded as strict UTF-8, its escaped bytes too (infosec N-3).
/// </summary>
internal sealed class MountTable
{
    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    private readonly Func<string>? _reread;
    private Dictionary<ulong, Mount> _byId = [];
    private List<Mount> _inOrder = [];

    private MountTable(List<Mount> inOrder, Func<string>? reread)
    {
        _reread = reread;
        Take(inOrder);
    }

    private void Take(List<Mount> inOrder)
    {
        _inOrder = inOrder;
        _byId = [];
        foreach (Mount mount in inOrder)
        {
            _byId[mount.Id] = mount;
        }
    }

    /// <summary>The mount list's bytes as text, decoded strictly: bytes that are not UTF-8 refuse the command.</summary>
    public static string Decode(byte[] bytes)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        try
        {
            return StrictUtf8.GetString(bytes);
        }
        catch (DecoderFallbackException failure)
        {
            throw new SandboxStartException(SandboxReasons.HostSocketUnsafe, failure);
        }
    }

    /// <summary>Each mount's point and device, in the order they were mounted.</summary>
    public IEnumerable<(string Point, HostDevice Device)> Mounts => _inOrder.Select(mount => (mount.Point, mount.Device));

    /// <summary>
    /// Reads the mount list. Throws <see cref="SandboxStartException"/> (<see cref="SandboxReasons.HostSocketUnsafe"/>) for a
    /// line it cannot read: what a command sees cannot then be told. <paramref name="reread"/> gives the list again, for a
    /// mount made since.
    /// </summary>
    public static MountTable Parse(string mountInfo, Func<string>? reread = null) => new(Read(mountInfo), reread);

    private static List<Mount> Read(string mountInfo)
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

        return mounts;
    }

    /// <summary>
    /// The device of a file reached through mount <paramref name="mountId"/>: that mount's. An id the list does not hold has it
    /// read again; still missing, or 0 (the kernel did not say), throws <see cref="SandboxStartException"/>.
    /// </summary>
    /// <param name="path">The file, for nothing but the caller's reading; the mount id alone decides.</param>
    public HostDevice DeviceOf(ulong mountId, string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        if (mountId == 0)
        {
            throw new SandboxStartException(SandboxReasons.HostSocketUnsafe);
        }

        if (_byId.TryGetValue(mountId, out Mount? mount))
        {
            return mount.Device;
        }

        if (_reread is not null)
        {
            try
            {
                Take(Read(_reread()));
            }
            catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
            {
                throw new SandboxStartException(SandboxReasons.HostSocketUnsafe, failure);
            }

            if (_byId.TryGetValue(mountId, out mount))
            {
                return mount.Device;
            }
        }

        throw new SandboxStartException(SandboxReasons.HostSocketUnsafe);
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

        try
        {
            return StrictUtf8.GetString([.. bytes]);
        }
        catch (DecoderFallbackException)
        {
            return null;
        }
    }

    private sealed record Mount(ulong Id, HostDevice Device, string Point, bool Writable);
}
