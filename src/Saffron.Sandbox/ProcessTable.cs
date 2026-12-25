using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Saffron.Core.Commands;

namespace Saffron.Sandbox;

/// <summary>A process holding a socket: whether it shares Saffron's mount namespace, its program name (<c>comm</c>), raw, and its id.</summary>
internal readonly record struct SocketOwner(bool InOurMountNamespace, string Command, uint Process);

/// <summary>Who holds a socket, by its own inode; a test stands in for it (infosec N-1).</summary>
internal interface IProcessTable
{
    /// <summary>
    /// Each process this user can see holding the socket <paramref name="socketInode"/>; none when none can be found. Throws
    /// <see cref="SandboxStartException"/> (<see cref="SandboxReasons.HostSocketUnsafe"/>) when the processes cannot be read.
    /// </summary>
    IReadOnlyList<SocketOwner> OwnersOf(uint socketInode);

    /// <summary>What the holder is, for the user's row (issue #31); <see cref="SocketHolderKind.Program"/> when that cannot be read.</summary>
    SocketHolderKind KindOf(SocketOwner owner);
}

/// <summary>
/// The host's processes, through <c>/proc</c>, for one command: read once, when the first socket needs it (infosec C-2), into
/// a map from each socket's inode to the processes whose descriptors link to <c>socket:[N]</c>. Only this user's processes can
/// be read; another user's or root's, or one gone since the list was read, is passed over. Saffron's own mount namespace
/// that cannot be read, a <c>/proc</c> that cannot be listed, or a listing that fails part way refuses the command (C-1): a
/// holder in Saffron's namespace could otherwise be missed. A program's name is for the user's row only and never logged.
/// </summary>
/// <param name="proc">Where <c>/proc</c> is; a test lays out its own.</param>
/// <param name="list">Lists the folders of <paramref name="proc"/>; a test makes it fail.</param>
/// <param name="self">Saffron's own process id; a test gives its own.</param>
/// <param name="stop">Ends the reading of the processes: a stop never waits for it.</param>
internal sealed partial class SystemProcessTable(
    string proc = "/proc", Func<string, IEnumerable<string>>? list = null, uint? self = null, CancellationToken stop = default) : IProcessTable
{
    private Dictionary<uint, List<SocketOwner>>? _owners;

    public IReadOnlyList<SocketOwner> OwnersOf(uint socketInode)
    {
        _owners ??= Read();
        return _owners.TryGetValue(socketInode, out List<SocketOwner>? owners) ? owners : [];
    }

    /// <summary>The most of a command line read: what tells a .NET server is at its start.</summary>
    private const int MostOfCommandLine = 16 * 1024;

    /// <summary>
    /// In another mount namespace, only its parents are asked: a process there, a command's own among them, says what it likes
    /// of itself. Here, the user's session by its control group, which systemd set and no command can change; then .NET's by its
    /// command line.
    /// </summary>
    public SocketHolderKind KindOf(SocketOwner owner)
    {
        if (!owner.InOurMountNamespace)
        {
            return StartedBySaffron(owner.Process) ? SocketHolderKind.SaffronCommand : SocketHolderKind.Program;
        }

        string folder = Path.Combine(proc, owner.Process.ToString(CultureInfo.InvariantCulture));
        return InSession(folder) ? SocketHolderKind.UserSession : DotnetKindOf(folder);
    }

    /// <summary>
    /// The user's own systemd, or a service in its <c>session.slice</c>, where a desktop started by systemd has what the session
    /// needs. A session started otherwise (a login's own scope) holds the user's programs too, so it tells nothing.
    /// </summary>
    [GeneratedRegex(@"^(0:|\d+:name=systemd):/user\.slice/user-(?<user>\d+)\.slice/user@\k<user>\.service/(init\.scope|session\.slice/.+)$", RegexOptions.ExplicitCapture | RegexOptions.CultureInvariant)]
    private static partial Regex SessionGroup { get; }

    private static bool InSession(string process)
    {
        try
        {
            return File.ReadLines(Path.Combine(process, "cgroup")).Any(line => SessionGroup.IsMatch(line));
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>Saffron is among its parents. A command cannot leave them: one whose parent ends goes to the first process of its own namespace.</summary>
    private bool StartedBySaffron(uint process)
    {
        uint saffron = self ?? (uint)Environment.ProcessId;
        HashSet<uint> seen = [];
        for (uint? each = ParentOf(process); each is uint parent && parent > 1 && seen.Add(parent); each = ParentOf(parent))
        {
            if (parent == saffron)
            {
                return true;
            }
        }

        return false;
    }

    private uint? ParentOf(uint process) => ParentIn(proc, process);

    /// <summary>The number of a process's parent, by <paramref name="proc"/>; null when that cannot be read.</summary>
    internal static uint? ParentIn(string proc, uint process)
    {
        const string Field = "PPid:";
        try
        {
            string? line = File.ReadLines(Path.Combine(proc, process.ToString(CultureInfo.InvariantCulture), "status")).FirstOrDefault(each => each.StartsWith(Field, StringComparison.Ordinal));
            return line is not null && uint.TryParse(line.AsSpan(Field.Length).Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out uint parent) ? parent : null;
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static SocketHolderKind DotnetKindOf(string process)
    {
        try
        {
            using FileStream file = File.OpenRead(Path.Combine(process, "cmdline"));
            byte[] start = new byte[MostOfCommandLine];
            int length = file.ReadAtLeast(start, start.Length, throwOnEndOfStream: false);

            // Each argument ends with a NUL. It may hold a secret: nothing of it is kept or shown.
            return DotnetPrograms.KindOf(Encoding.UTF8.GetString(start, 0, length).TrimEnd('\0').Split('\0'));
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            return SocketHolderKind.Program;
        }
    }

    private Dictionary<uint, List<SocketOwner>> Read()
    {
        string ours = LinkOf(Path.Combine(proc, "self", "ns", "mnt")) ?? throw new SandboxStartException(SandboxReasons.HostSocketUnsafe);
        Dictionary<uint, List<SocketOwner>> owners = [];
        try
        {
            foreach (string process in (list ?? Directory.EnumerateDirectories)(proc))
            {
                stop.ThrowIfCancellationRequested();
                if (!uint.TryParse(Path.GetFileName(process), NumberStyles.None, CultureInfo.InvariantCulture, out uint id))
                {
                    continue;
                }

                List<uint> held = SocketsOf(process);
                if (held.Count == 0
                    || LinkOf(Path.Combine(process, "ns", "mnt")) is not string theirs
                    || ReadCommand(process) is not string command)
                {
                    continue;
                }

                SocketOwner owner = new(string.Equals(theirs, ours, StringComparison.Ordinal), command, id);
                foreach (uint socket in held)
                {
                    if (!owners.TryGetValue(socket, out List<SocketOwner>? each))
                    {
                        owners[socket] = each = [];
                    }

                    each.Add(owner);
                }
            }
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            throw new SandboxStartException(SandboxReasons.HostSocketUnsafe, failure);
        }

        return owners;
    }

    /// <summary>The inode of each socket the process holds; none when its descriptors cannot be read.</summary>
    private static List<uint> SocketsOf(string process)
    {
        List<uint> sockets = [];
        try
        {
            foreach (string descriptor in Directory.EnumerateFileSystemEntries(Path.Combine(process, "fd")))
            {
                if (LinkOf(descriptor) is string link && link.StartsWith("socket:[", StringComparison.Ordinal) && link.EndsWith(']')
                    && uint.TryParse(link.AsSpan(8, link.Length - 9), NumberStyles.None, CultureInfo.InvariantCulture, out uint inode))
                {
                    sockets.Add(inode);
                }
            }
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            // Another user's, or gone since the list was read.
            return [];
        }

        return sockets;
    }

    private static string? LinkOf(string path)
    {
        try
        {
            return new FileInfo(path).LinkTarget;
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static string? ReadCommand(string process)
    {
        try
        {
            return File.ReadAllText(Path.Combine(process, "comm")).TrimEnd('\n');
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
