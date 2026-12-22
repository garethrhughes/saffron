using System.Globalization;
using System.Text;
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

    /// <summary>What the process is, by its command line, for the user's row (issue #31); <see cref="SocketHolderKind.Program"/> when it cannot be read.</summary>
    SocketHolderKind KindOf(uint process);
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
internal sealed class SystemProcessTable(string proc = "/proc", Func<string, IEnumerable<string>>? list = null) : IProcessTable
{
    private Dictionary<uint, List<SocketOwner>>? _owners;

    public IReadOnlyList<SocketOwner> OwnersOf(uint socketInode)
    {
        _owners ??= Read();
        return _owners.TryGetValue(socketInode, out List<SocketOwner>? owners) ? owners : [];
    }

    /// <summary>The most of a command line read: what tells a .NET server is at its start.</summary>
    private const int MostOfCommandLine = 16 * 1024;

    public SocketHolderKind KindOf(uint process)
    {
        try
        {
            using FileStream file = File.OpenRead(Path.Combine(proc, process.ToString(CultureInfo.InvariantCulture), "cmdline"));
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
