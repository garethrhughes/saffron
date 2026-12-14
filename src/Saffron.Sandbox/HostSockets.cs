using System.Globalization;
using System.Text;
using Saffron.Core.Commands;
using Saffron.Core.Diagnostics;

namespace Saffron.Sandbox;

/// <summary>
/// ADR 0067, point 2, as built (feature 0023, re-review): commands may make Unix sockets, so every host socket a command could
/// still reach is covered with an empty, read-only file after every other mount, so connecting to it fails. The host's sockets
/// come from one <c>NETLINK_SOCK_DIAG</c> dump (<see cref="UnixDiag"/>): each name raw, and the device and inode of each
/// socket's file. A socket counts only by its file: one on a device no mount shows (the sandbox's own <c>/tmp</c>, <c>/run</c>
/// and <c>/dev</c> replace the host's) or named under a hidden place is passed over unread. Any other is found by its name and
/// checked by its inode; one that is not where its name says, or has more names than are found, refuses the command
/// (<see cref="SandboxReasons.HostSocketUnsafe"/>), as does a name that cannot be read. Abstract sockets are cut off by the
/// command's own network namespace. Nothing about a path is logged; the caller logs a count.
/// </summary>
internal static class HostSockets
{
    /// <summary>The most sockets one command may have covered: each takes a descriptor of its own.</summary>
    public const int MostCovers = 1024;

    /// <summary>Where the kernel lists this process's mounts.</summary>
    public const string MountInfo = "/proc/self/mountinfo";

    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);
    /// <summary>The mount options whose last argument is a place in the sandbox where nothing of the host shows.</summary>
    private static readonly Dictionary<string, int> Hiding = new(StringComparer.Ordinal)
    {
        ["--tmpfs"] = 1,
        ["--dev"] = 1,
        ["--proc"] = 1,
        ["--ro-bind-data"] = 2,
        ["--bind-data"] = 2,
    };

    /// <summary>The mount options that show a host folder (their first argument) at a place (their second).</summary>
    private static readonly HashSet<string> Showing = new(StringComparer.Ordinal) { "--ro-bind", "--bind", "--dev-bind" };

    /// <summary>Options that change no mount, by how many arguments they take.</summary>
    private static readonly Dictionary<string, int> Other = new(StringComparer.Ordinal)
    {
        ["--unshare-all"] = 0,
        ["--die-with-parent"] = 0,
        ["--new-session"] = 0,
        ["--perms"] = 1,

        // Makes an empty folder where none is: a folder already there is left as it was, showing what it showed.
        ["--dir"] = 1,
    };

    /// <summary>Where the mounts end: what follows is the command's own setup.</summary>
    private static readonly HashSet<string> MountsEnd = new(StringComparer.Ordinal) { "--chdir", "--clearenv", "--setenv", "--seccomp", "--" };

    /// <summary>
    /// The paths in the sandbox to lay over, for each socket of <paramref name="sockets"/> a command with <paramref name="mounts"/>
    /// could reach by a name in a shown place. <paramref name="visibleDevices"/> are the file systems a command sees any part of.
    /// Throws <see cref="SandboxStartException"/> (<see cref="SandboxReasons.HostSocketUnsafe"/>) for a socket that could be
    /// reachable and cannot be placed safely, unless <paramref name="stillListed"/> (a second dump, asked only then) says it
    /// has closed since: a socket closed and unlinked between the dump and the look is not there to reach.
    /// </summary>
    public static IReadOnlyList<string> Covers(
        IReadOnlyList<string> mounts, IReadOnlyList<DiagSocket> sockets, IReadOnlySet<HostDevice> visibleDevices, IHostFiles files, Func<uint, HostDevice, bool>? stillListed = null)
    {
        ArgumentNullException.ThrowIfNull(mounts);
        ArgumentNullException.ThrowIfNull(sockets);
        ArgumentNullException.ThrowIfNull(visibleDevices);
        ArgumentNullException.ThrowIfNull(files);
        List<(string Target, string? Source)> laid = Laid(mounts);
        List<(string Target, string? Source)> raw = [.. laid.Select(mount => (Raw(mount.Target), mount.Source is null ? null : Raw(mount.Source)))];
        SortedSet<string> covers = new(StringComparer.Ordinal);
        foreach (DiagSocket socket in sockets)
        {
            // Only a socket with a file can be reached by a path; an abstract, unnamed or accepted one has none.
            if (socket.IsAbstract || socket.Name is not byte[] name || socket.FileInode is not uint inode || socket.FileDevice is not HostDevice device)
            {
                continue;
            }

            // Point 4, before anything is read or resolved: a file system no mount shows.
            if (!visibleDevices.Contains(device))
            {
                continue;
            }

            // A name in a hidden place never refuses a command. Its folder is still resolved where it can be: a host process
            // may have bound through a link there that leads to a shown folder.
            if (Hidden(raw, name))
            {
                if (ThroughHidden(laid, name, files) is string shown)
                {
                    covers.UnionWith(Unless(() => Places(laid, shown, inode, device, files), inode, device, stillListed));
                }

                continue;
            }

            covers.UnionWith(Unless(() => Places(laid, Readable(name), inode, device, files), inode, device, stillListed));
        }

        return [.. covers];
    }

    /// <summary>
    /// The file systems a command with <paramref name="mounts"/> sees any part of: each device with a mount point shown in the
    /// sandbox (from <c>/proc/self/mountinfo</c>, <paramref name="mountInfo"/>), and each device a shown folder is on.
    /// Throws when the mount list cannot be read.
    /// </summary>
    public static IReadOnlySet<HostDevice> VisibleDevices(IReadOnlyList<string> mounts, string mountInfo, IHostFiles files)
    {
        ArgumentNullException.ThrowIfNull(mounts);
        ArgumentNullException.ThrowIfNull(mountInfo);
        ArgumentNullException.ThrowIfNull(files);
        List<(string Target, string? Source)> laid = Laid(mounts);
        HashSet<HostDevice> visible = [];
        foreach (string line in mountInfo.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            // "36 35 98:0 /mnt1 /mnt2 rw,noatime master:1 - ext3 /dev/root rw": the device, then the root, then the mount point.
            string[] fields = line.Split(' ');
            if (fields.Length < 5 || Device(fields[2]) is not HostDevice device || Unescaped(fields[4]) is not string point)
            {
                throw new SandboxStartException(SandboxReasons.HostSocketUnsafe);
            }

            if (SeenAt(laid, point).Count > 0)
            {
                visible.Add(device);
            }
        }

        foreach ((_, string? source) in laid)
        {
            try
            {
                if (source is not null && files.Lstat(source) is EntryStat shown)
                {
                    visible.Add(shown.Device);
                }
            }
            catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
            {
                // A shown folder bwrap will fail to bind: the command does not start.
            }
        }

        return visible;
    }

    /// <summary>
    /// The paths in the sandbox at which each socket found by the walk of a writable shared folder (<see cref="SocketWalk"/>)
    /// shows: all are covered, whoever holds them.
    /// </summary>
    public static IReadOnlyList<string> CoversOf(IReadOnlyList<string> mounts, IEnumerable<string> hostSockets)
    {
        ArgumentNullException.ThrowIfNull(mounts);
        ArgumentNullException.ThrowIfNull(hostSockets);
        List<(string Target, string? Source)> laid = Laid(mounts);
        SortedSet<string> covers = new(StringComparer.Ordinal);
        foreach (string host in hostSockets)
        {
            covers.UnionWith(SeenAt(laid, host));
        }

        return [.. covers];
    }

    /// <summary>The host folders a command may write and shares with the host (each <c>--bind</c>), the outermost of each nest only.</summary>
    public static IReadOnlyList<string> WritableShared(IReadOnlyList<string> mounts)
    {
        ArgumentNullException.ThrowIfNull(mounts);
        List<string> sources = [];
        for (int index = 0; index + 2 < mounts.Count; index++)
        {
            if (MountsEnd.Contains(mounts[index]))
            {
                break;
            }

            if (mounts[index] == "--bind")
            {
                sources.Add(mounts[index + 1]);
            }
        }

        return [.. sources.Distinct(StringComparer.Ordinal).Where(source => !sources.Any(other => !string.Equals(other, source, StringComparison.Ordinal) && BwrapArguments.IsInside(source, other))).Order(StringComparer.Ordinal)];
    }

    /// <summary>The paths in the sandbox at which the host path <paramref name="host"/> shows, as <paramref name="mounts"/> lay it out.</summary>
    public static IReadOnlyList<string> SeenAt(IReadOnlyList<string> mounts, string host)
    {
        ArgumentNullException.ThrowIfNull(mounts);
        ArgumentException.ThrowIfNullOrEmpty(host);
        return SeenAt(Laid(mounts), host);
    }

    private static List<string> SeenAt(List<(string Target, string? Source)> laid, string host)
    {
        List<string> seen = [];
        for (int index = 0; index < laid.Count; index++)
        {
            if (laid[index].Source is not string source || !BwrapArguments.IsInside(host, source))
            {
                continue;
            }

            string below = host[source.TrimEnd('/').Length..];
            string at = laid[index].Target.TrimEnd('/') + below;

            // Shown here only when no later mount lays anything over this place.
            if (!laid.Skip(index + 1).Any(later => BwrapArguments.IsInside(at, later.Target)) && !seen.Contains(at, StringComparer.Ordinal))
            {
                seen.Add(at);
            }
        }

        return seen;
    }

    /// <summary>Each mount in order: where it is in the sandbox, and the host folder it shows there (null for one that shows nothing of the host).</summary>
    private static List<(string Target, string? Source)> Laid(IReadOnlyList<string> arguments)
    {
        List<(string, string?)> laid = [];
        for (int index = 0; index < arguments.Count;)
        {
            string option = arguments[index];
            if (MountsEnd.Contains(option))
            {
                return laid;
            }

            if (Showing.Contains(option) && index + 2 < arguments.Count)
            {
                laid.Add((arguments[index + 2], arguments[index + 1]));
                index += 3;
            }
            else if (Hiding.TryGetValue(option, out int count) && index + count < arguments.Count)
            {
                laid.Add((arguments[index + count], null));
                index += count + 1;
            }
            else if (Other.TryGetValue(option, out int skip))
            {
                index += skip + 1;
            }
            else
            {
                // An option added to the arguments but not here: the reader would be wrong about what shows. Fail closed.
                throw new SandboxStartException(SandboxReasons.HostSocketUnsafe);
            }
        }

        return laid;
    }

    /// <summary>
    /// Point 2: where the socket with this file is, under its name. Its name's folder is resolved; the entry there must be a
    /// socket with the same device and inode and one link, and is covered. Otherwise (renamed, replaced, hard-linked) its
    /// folder is searched for every entry with that file, each covered; fewer found than it has links, or none, refuses the
    /// command. A folder on the way this user cannot search is out of every command's reach too (each runs as the same user,
    /// with no capability over the host's files).
    /// </summary>
    private static IEnumerable<string> Places(List<(string Target, string? Source)> laid, string name, uint inode, HostDevice device, IHostFiles files)
    {
        string leaf = Path.GetFileName(name);
        if (leaf is "" or "." or ".." || Path.GetDirectoryName(name) is not string parent)
        {
            throw Unsafe();
        }

        string? folder;
        EntryStat? entry;
        try
        {
            folder = files.Resolved(parent);
            if (folder is null)
            {
                return files.OutOfReach(name) ? [] : throw Unsafe();
            }

            entry = files.Lstat(Path.Combine(folder, leaf));
        }
        catch (UnauthorizedAccessException)
        {
            return [];
        }
        catch (IOException failure)
        {
            throw new SandboxStartException(SandboxReasons.HostSocketUnsafe, failure);
        }

        if (entry is EntryStat here && IsIt(here, inode, device) && here.Links == 1)
        {
            return SeenAt(laid, Path.Combine(folder, leaf));
        }

        IReadOnlyList<(byte[] Name, EntryStat Stat)> entries;
        try
        {
            entries = files.EntriesOf(folder);
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            throw new SandboxStartException(SandboxReasons.HostSocketUnsafe, failure);
        }

        List<(byte[] Name, EntryStat Stat)> found = [.. entries.Where(each => IsIt(each.Stat, inode, device))];
        if (found.Count == 0 || found.Count < found[0].Stat.Links)
        {
            throw Unsafe();
        }

        return found.SelectMany(each => SeenAt(laid, Path.Combine(folder, Text(each.Name))));
    }

    /// <summary>Where the socket is covered; none when it cannot be placed and has closed since the dump.</summary>
    private static IEnumerable<string> Unless(Func<IEnumerable<string>> places, uint inode, HostDevice device, Func<uint, HostDevice, bool>? stillListed)
    {
        try
        {
            return [.. places()];
        }
        catch (SandboxStartException) when (stillListed is not null && !stillListed(inode, device))
        {
            return [];
        }
    }

    /// <summary>
    /// The name in a hidden place, at the path its folder resolves to, when that is a shown place; null when it stays hidden
    /// or cannot be read or resolved. A name through <c>/proc</c> names another process's descriptors and is not resolved here.
    /// </summary>
    private static string? ThroughHidden(List<(string Target, string? Source)> laid, byte[] name, IHostFiles files)
    {
        string text;
        try
        {
            text = Text(name);
        }
        catch (SandboxStartException)
        {
            return null;
        }

        if (text.StartsWith("/proc/", StringComparison.Ordinal) || Path.GetDirectoryName(text) is not string parent)
        {
            return null;
        }

        try
        {
            string? folder = files.Resolved(parent);
            string? resolved = folder is null ? null : Path.Combine(folder, Path.GetFileName(text));
            return resolved is not null && SeenAt(laid, resolved).Count > 0 ? resolved : null;
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>The entry is the socket whose file the dump named: a socket, on its device, with its inode (the low 32 bits the dump gives).</summary>
    private static bool IsIt(EntryStat entry, uint inode, HostDevice device) =>
        entry.IsSocket && entry.Device == device && (uint)entry.Inode == inode;

    /// <summary>
    /// Point 4: the name, read byte for byte with no decoding, is a clean absolute path (no empty, "." or ".." step) that
    /// <paramref name="raw"/> (the mounts, each place as its UTF-8 bytes) shows nowhere. A name that is not clean is not
    /// taken to be hidden: it is resolved like any other.
    /// </summary>
    private static bool Hidden(List<(string Target, string? Source)> raw, byte[] name)
    {
        if (name.Length < 2 || name[0] != (byte)'/')
        {
            return false;
        }

        string text = Encoding.Latin1.GetString(name);
        return !text[1..].Split('/').Any(step => step is "" or "." or "..") && SeenAt(raw, text).Count == 0;
    }

    /// <summary>A place as its UTF-8 bytes, one character for each, to compare with a raw name.</summary>
    private static string Raw(string place) => Encoding.Latin1.GetString(Encoding.UTF8.GetBytes(place));

    /// <summary>
    /// The name as text, for a socket that may be reachable: it must be UTF-8 (no lossy decoding), hold no control character,
    /// and be absolute; any other is refused, a name relative to a folder Saffron cannot know among them.
    /// </summary>
    private static string Readable(byte[] name)
    {
        string text = Text(name);
        return text.StartsWith('/') ? text : throw Unsafe();
    }

    /// <summary>The bytes as UTF-8 text with no control character; refused otherwise.</summary>
    private static string Text(byte[] name)
    {
        string text;
        try
        {
            text = StrictUtf8.GetString(name);
        }
        catch (DecoderFallbackException failure)
        {
            throw new SandboxStartException(SandboxReasons.HostSocketUnsafe, failure);
        }

        return text.Length == 0 || text.Any(char.IsControl) ? throw Unsafe() : text;
    }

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
        StringBuilder text = new();
        for (int index = 0; index < field.Length; index++)
        {
            if (field[index] != '\\')
            {
                text.Append(field[index]);
                continue;
            }

            if (index + 3 >= field.Length || !field[(index + 1)..(index + 4)].All(digit => digit is >= '0' and <= '7'))
            {
                return null;
            }

            text.Append((char)Convert.ToInt32(field[(index + 1)..(index + 4)], 8));
            index += 3;
        }

        string unescaped = text.ToString();
        return unescaped.StartsWith('/') ? unescaped : null;
    }

    private static SandboxStartException Unsafe() => new(SandboxReasons.HostSocketUnsafe);
}
