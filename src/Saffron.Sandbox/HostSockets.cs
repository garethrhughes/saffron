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
/// and <c>/dev</c> replace the host's) is passed over unread; one named under a hidden place is passed over only when its file
/// is still there alone. Any other is found by its name and checked by its inode; one that is not where its name says, or has more names than are found, refuses the command
/// (<see cref="SandboxReasons.HostSocketUnsafe"/>), as does a name that cannot be read. Abstract sockets are cut off by the
/// command's own network namespace; a network run shares the host's, and reaches them (feature 0024, R-078). Nothing about a
/// path is logged; the caller logs a count.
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

        // Feature 0024, AC-4: a network run shares the host's network namespace, which changes no mount.
        ["--share-net"] = 0,
        ["--die-with-parent"] = 0,
        ["--new-session"] = 0,
        ["--perms"] = 1,

        // What is mounted there stays; it can only no longer be written to.
        ["--remount-ro"] = 1,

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
    /// <param name="processes">Who holds a socket (<see cref="IProcessTable"/>); null: no one can be found, and a socket
    /// named in a hidden place that is not there alone refuses the command.</param>
    /// <param name="counts">Told how many places are covered so far, for the log of a refusal, and the socket it is for (issue #31).</param>
    public static IReadOnlyList<string> Covers(
        IReadOnlyList<string> mounts,
        IReadOnlyList<DiagSocket> sockets,
        IReadOnlySet<HostDevice> visibleDevices,
        IHostFiles files,
        Func<DiagSocket, bool>? stillListed = null,
        IProcessTable? processes = null,
        SocketCounts? counts = null)
    {
        ArgumentNullException.ThrowIfNull(mounts);
        ArgumentNullException.ThrowIfNull(sockets);
        ArgumentNullException.ThrowIfNull(visibleDevices);
        ArgumentNullException.ThrowIfNull(files);
        List<(string Target, string? Source)> laid = Laid(mounts);
        List<(string Target, string? Source)> raw = [.. laid.Select(mount => (Raw(mount.Target), mount.Source is null ? null : Raw(mount.Source)))];
        SortedSet<string> covers = new(StringComparer.Ordinal);
        Dictionary<(string Name, uint Inode, HostDevice Device), (IReadOnlyList<string> Places, SandboxStartException? Problem)> looked = [];
        foreach (DiagSocket socket in sockets)
        {
            // Only a socket with a file can be reached by a path; an abstract or unnamed one has none. An accepted connection
            // is listed with its listener's name and file (infosec M-1, issue #63), so it is placed as the listener is.
            if (socket.IsAbstract || socket.Name is not byte[] name || socket.FileInode is not uint inode || socket.FileDevice is not HostDevice device)
            {
                continue;
            }

            // Point 4, before anything is read or resolved: a file system no mount shows.
            if (!visibleDevices.Contains(device))
            {
                continue;
            }

            // Review of round 2: a name in a hidden place says where the socket was bound, not where its file is now. Its
            // file is looked for there; anywhere else (renamed or hard-linked out, or the name now another file's) it could
            // be in a shown folder under a name the dump does not give, and the command is refused.
            if (Hidden(raw, name))
            {
                DiagSocket hidden = socket;
                covers.UnionWith(Unless(() => ThroughHidden(laid, hidden, files, processes), hidden, stillListed, counts));
                counts?.Covered = covers.Count;
                continue;
            }

            DiagSocket listed = socket;
            covers.UnionWith(Unless(() => PlacesOnce(looked, laid, Readable(name), listed, files, processes), listed, stillListed, counts));
            counts?.Covered = covers.Count;
        }

        return [.. covers];
    }

    /// <summary>
    /// The file systems a command with <paramref name="mounts"/> sees any part of: each device with a mount point shown in the
    /// sandbox (from <paramref name="table"/>), and the device of the mount each shown folder is on. Each is a superblock's
    /// device, as the dump gives a socket's (infosec F-1, F-2), never a Btrfs subvolume's own.
    /// </summary>
    public static IReadOnlySet<HostDevice> VisibleDevices(IReadOnlyList<string> mounts, MountTable table, IHostFiles files)
    {
        ArgumentNullException.ThrowIfNull(mounts);
        ArgumentNullException.ThrowIfNull(table);
        ArgumentNullException.ThrowIfNull(files);
        List<(string Target, string? Source)> laid = Laid(mounts);
        HashSet<HostDevice> visible = [];
        foreach ((string point, HostDevice device) in table.Mounts)
        {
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

    /// <summary>The place in the sandbox of each mount, in their order.</summary>
    public static IEnumerable<string> Targets(IReadOnlyList<string> arguments) => Laid(arguments).Select(mount => mount.Target);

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
    /// command. A name behind a folder this user cannot search (<see cref="Unreachable"/>) tells nothing of where the file is.
    /// </summary>
    private static IEnumerable<string> Places(List<(string Target, string? Source)> laid, string name, DiagSocket socket, IHostFiles files, IProcessTable? processes)
    {
        uint inode = socket.FileInode!.Value;
        HostDevice device = socket.FileDevice!.Value;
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
                return Unreachable(files, name, socket, processes);
            }

            entry = files.Lstat(Path.Combine(folder, leaf));
        }
        catch (UnauthorizedAccessException)
        {
            return Unreachable(files, name, socket, processes);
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

    /// <summary>
    /// <see cref="Places"/>, looked for once for each name and file: a listener and its connections, thousands on a busy service,
    /// have one between them. Only what does not depend on who holds the socket is kept: where it is, or why it was not
    /// found. Each socket not found is still asked about by itself (<see cref="Unless"/>).
    /// </summary>
    private static IReadOnlyList<string> PlacesOnce(
        Dictionary<(string Name, uint Inode, HostDevice Device), (IReadOnlyList<string> Places, SandboxStartException? Problem)> looked,
        List<(string Target, string? Source)> laid,
        string name,
        DiagSocket socket,
        IHostFiles files,
        IProcessTable? processes)
    {
        (string, uint, HostDevice) one = (name, socket.FileInode!.Value, socket.FileDevice!.Value);
        if (looked.TryGetValue(one, out (IReadOnlyList<string> Places, SandboxStartException? Problem) known))
        {
            return known.Problem is null ? known.Places : throw new SandboxStartException(known.Problem.Reason, known.Problem) { Socket = known.Problem.Socket };
        }

        try
        {
            IReadOnlyList<string> places = [.. Places(laid, name, socket, files, processes)];
            if (places.Count > 0)
            {
                looked[one] = (places, null);
            }

            return places;
        }
        catch (SandboxStartException problem) when (problem.HeldBy is null)
        {
            looked[one] = ([], problem);
            throw;
        }
    }

    /// <summary>
    /// Where the socket is covered; none when it cannot be placed and has closed since the dump. One still open refuses the
    /// command, and <paramref name="counts"/> is told which when the socket is at fault, not the host (<see cref="Unsafe"/>).
    /// </summary>
    private static IEnumerable<string> Unless(Func<IEnumerable<string>> places, DiagSocket socket, Func<DiagSocket, bool>? stillListed, SocketCounts? counts)
    {
        try
        {
            return [.. places()];
        }
        catch (SandboxStartException problem)
        {
            // Asked here, not in a filter, which swallows what it throws: a stop while the host is listed again must end the start.
            if (stillListed is not null && !stillListed(socket))
            {
                return [];
            }

            counts?.Refused = problem.Socket is null ? null : socket;
            throw;
        }
    }

    /// <summary>
    /// The refusal as the user's row tells it (issue #31): the name the socket was made with, and who holds it. For the last
    /// refusal of a start only, as every process is read for it. A refusal the host is to blame for, not a socket (a file whose
    /// mount the kernel does not say, a folder that cannot be read), names none, and the row says what the agent is told.
    /// </summary>
    public static SandboxStartException Naming(SandboxStartException refused, DiagSocket? socket, IProcessTable? processes)
    {
        ArgumentNullException.ThrowIfNull(refused);
        if (socket is null)
        {
            return new SandboxStartException(refused.Reason, refused);
        }

        HostSocketAtFault fault = AtFault(socket, processes);
        return new SandboxStartException(refused.Reason, refused) { HeldBy = fault.Holder?.Program, Socket = fault };
    }

    /// <summary>
    /// The socket and its holder, in any mount namespace, Saffron's own first; of those, part of the user's session first, as
    /// closing it does harm. It decides nothing: processes that cannot be read leave the holder out.
    /// </summary>
    private static HostSocketAtFault AtFault(DiagSocket socket, IProcessTable? processes)
    {
        HostSocketAtFault fault = new(Encoding.UTF8.GetString(socket.Name!));
        if (processes is null)
        {
            return fault;
        }

        List<(SocketOwner Owner, SocketHolderKind Kind)> owners;
        try
        {
            owners = [.. processes.OwnersOf(socket.SocketInode).Select(owner => (owner, processes.KindOf(owner)))
                .OrderByDescending(each => each.owner.InOurMountNamespace)
                .ThenByDescending(each => each.Item2 is SocketHolderKind.UserSession or SocketHolderKind.SaffronCommand)];
        }
        catch (SandboxStartException)
        {
            return fault;
        }

        if (owners.Count == 0)
        {
            return fault;
        }

        (SocketOwner first, SocketHolderKind kind) = owners[0];
        return fault with { Holder = new SocketHolder(first.Command, first.Process, kind, Elsewhere: !first.InOurMountNamespace), OtherHolders = owners.Count - 1 };
    }

    /// <summary>
    /// Where a socket named in a hidden place shows, if anywhere. Its folder is resolved: through a link to a shown folder, it
    /// is placed there as any other (<see cref="Places"/>). Otherwise its name is looked at on the host, byte for byte: the
    /// socket itself there with one link is out of every command's reach. When the name is gone, another file's, one of
    /// several, or behind a folder this user cannot search (review M-1), its holders decide (infosec N-1, the owner's answer,
    /// 2026-12-15): one in Saffron's own mount namespace refuses the command, named (it may have renamed or linked the file
    /// into a shown folder); one only in another mount namespace (a snap's or a PrivateTmp service's own <c>/tmp</c>), or none
    /// this user can see, is passed over (R-076 (d)). A name under <c>/proc</c>, which named the binding process's own
    /// descriptors, always refuses.
    /// </summary>
    private static IEnumerable<string> ThroughHidden(List<(string Target, string? Source)> laid, DiagSocket socket, IHostFiles files, IProcessTable? processes)
    {
        byte[] name = socket.Name!;
        uint inode = socket.FileInode!.Value;
        HostDevice device = socket.FileDevice!.Value;
        if (name.AsSpan().StartsWith("/proc/"u8))
        {
            throw Unsafe();
        }

        if (Shown(laid, name, files) is string shown)
        {
            return Places(laid, shown, socket, files, processes);
        }

        EntryStat? entry;
        try
        {
            entry = files.Lstat(name);
        }
        catch (UnauthorizedAccessException)
        {
            // Review M-1: a name this user cannot reach is not the file there alone; its holders decide.
            return Held(processes, socket.SocketInode);
        }
        catch (IOException failure)
        {
            throw new SandboxStartException(SandboxReasons.HostSocketUnsafe, failure);
        }

        if (entry is EntryStat here && IsIt(here, inode, device) && here.Links == 1)
        {
            return [];
        }

        return Held(processes, socket.SocketInode);
    }

    /// <summary>
    /// A socket whose name is behind a folder this user cannot search (review B-1, M-1): a folder on the way this user owns
    /// refuses the command, as a command where it is writable could <c>chmod</c> it back; otherwise its holders decide
    /// (<see cref="Held"/>). No folder found that cannot be searched refuses too.
    /// </summary>
    private static IEnumerable<string> Unreachable(IHostFiles files, string name, DiagSocket socket, IProcessTable? processes)
    {
        EntryStat? blocking;
        try
        {
            blocking = files.Blocking(name);
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            throw new SandboxStartException(SandboxReasons.HostSocketUnsafe, failure);
        }

        if (blocking is not EntryStat folder)
        {
            throw Unsafe();
        }

        // The folder is at fault here, not the socket.
        return folder.Uid == files.User ? throw new SandboxStartException(SandboxReasons.HostSocketUnsafe) : Held(processes, socket.SocketInode);
    }

    /// <summary>
    /// A socket whose name tells nothing of where its file is: a holder in Saffron's own mount namespace refuses the command,
    /// named; none, or only in another, passes it over (R-076 (d)). With no process table, refused.
    /// </summary>
    private static IEnumerable<string> Held(IProcessTable? processes, uint socketInode)
    {
        if (processes is null)
        {
            throw Unsafe();
        }

        return HolderHere(processes, socketInode) is string holder
            ? throw new SandboxStartException(SandboxReasons.HostSocketUnsafe) { HeldBy = holder, Socket = ToBeNamed }
            : [];
    }

    /// <summary>The program name of a holder of the socket in Saffron's own mount namespace; null when there is none this user can see.</summary>
    private static string? HolderHere(IProcessTable? processes, uint socketInode) =>
        processes?.OwnersOf(socketInode).Where(owner => owner.InOurMountNamespace).Select(owner => owner.Command).FirstOrDefault();

    /// <summary>The name, its folder resolved, when that is a shown place; null when it stays hidden or cannot be read or resolved.</summary>
    private static string? Shown(List<(string Target, string? Source)> laid, byte[] name, IHostFiles files)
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

        if (Path.GetDirectoryName(text) is not string parent)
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
            throw new SandboxStartException(SandboxReasons.HostSocketUnsafe, failure) { Socket = ToBeNamed };
        }

        return text.Length == 0 || text.Any(char.IsControl) ? throw Unsafe() : text;
    }

    /// <summary>Marks a refusal that is the socket's own doing; <see cref="Naming"/> puts the socket in its place.</summary>
    private static readonly HostSocketAtFault ToBeNamed = new(string.Empty);

    /// <summary>The socket is at fault: its name, or where its file is. A refusal without this mark is the host's fault: something could not be read.</summary>
    private static SandboxStartException Unsafe() => new(SandboxReasons.HostSocketUnsafe) { Socket = ToBeNamed };
}

/// <summary>Issue #31: what one look at the host's sockets met. The counts are for the log of a refusal; the socket never is.</summary>
internal sealed class SocketCounts
{
    /// <summary>Unix sockets the host's list held, of every kind, reachable or not.</summary>
    public int Listed { get; set; }

    /// <summary>Of those, how many the kernel says are listening.</summary>
    public int Listening { get; set; }

    /// <summary>Places found to cover, up to the refusal.</summary>
    public int Covered { get; set; }

    /// <summary>The socket that refused the command, when one is at fault, for the user's row (<see cref="HostSockets.Naming"/>).</summary>
    public DiagSocket? Refused { get; set; }
}
