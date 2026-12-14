using System.Globalization;

namespace Saffron.Sandbox;

/// <summary>A process holding a socket: whether it shares Saffron's mount namespace, and its program name (<c>comm</c>), raw.</summary>
internal readonly record struct SocketOwner(bool InOurMountNamespace, string Command);

/// <summary>Who holds a socket, by its own inode; a test stands in for it (infosec N-1).</summary>
internal interface IProcessTable
{
    /// <summary>Each process this user can see holding the socket <paramref name="socketInode"/>; none when none can be found.</summary>
    IReadOnlyList<SocketOwner> OwnersOf(uint socketInode);
}

/// <summary>
/// The host's processes, through <c>/proc</c>: each process's descriptors are read for a link to <c>socket:[N]</c>. Only this
/// user's processes can be read; another user's or root's are passed over unread. A process's program name is read for the
/// refusal only and never logged.
/// </summary>
internal sealed class SystemProcessTable : IProcessTable
{
    private const string Proc = "/proc";

    public IReadOnlyList<SocketOwner> OwnersOf(uint socketInode)
    {
        string? ours = LinkOf("/proc/self/ns/mnt");
        if (ours is null)
        {
            return [];
        }

        string wanted = "socket:[" + socketInode.ToString(CultureInfo.InvariantCulture) + "]";
        List<SocketOwner> owners = [];
        IEnumerable<string> processes;
        try
        {
            processes = Directory.EnumerateDirectories(Proc);
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            return [];
        }

        foreach (string process in processes)
        {
            if (!uint.TryParse(Path.GetFileName(process), NumberStyles.None, CultureInfo.InvariantCulture, out _) || !Holds(process, wanted))
            {
                continue;
            }

            string? theirs = LinkOf(Path.Combine(process, "ns", "mnt"));
            string? command = ReadCommand(process);
            if (theirs is not null && command is not null)
            {
                owners.Add(new SocketOwner(string.Equals(theirs, ours, StringComparison.Ordinal), command));
            }
        }

        return owners;
    }

    private static bool Holds(string process, string wanted)
    {
        try
        {
            foreach (string descriptor in Directory.EnumerateFileSystemEntries(Path.Combine(process, "fd")))
            {
                if (string.Equals(LinkOf(descriptor), wanted, StringComparison.Ordinal))
                {
                    return true;
                }
            }
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            // Another user's, or gone since the list was read.
        }

        return false;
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
