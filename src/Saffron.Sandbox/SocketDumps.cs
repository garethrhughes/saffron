using System.Text;
using Saffron.Core.Commands;

namespace Saffron.Sandbox;

/// <summary>
/// The host's Unix sockets for one command, from <c>NETLINK_SOCK_DIAG</c> dumps (feature 0023, infosec F-4). One dump is not
/// a single moment across its datagrams: a socket can move between parts of the list while it is read and be missed. So the
/// sockets listed are those of two dumps together, and a socket is taken to have closed only when two further dumps both
/// leave it out. A dump that cannot be made or read refuses the command; a further one that cannot leaves the socket listed.
/// </summary>
internal sealed class SocketDumps(Func<byte[], IReadOnlyList<byte[]>> dump, Func<uint> nextSequence)
{
    private HashSet<(uint Inode, HostDevice Device)>? _again;

    /// <summary>Every socket either of two dumps lists, once each.</summary>
    public IReadOnlyList<DiagSocket> Listed()
    {
        List<DiagSocket> listed = [];
        HashSet<string> seen = new(StringComparer.Ordinal);
        foreach (DiagSocket socket in Once().Concat(Once()))
        {
            if (seen.Add(Key(socket)))
            {
                listed.Add(socket);
            }
        }

        return listed;
    }

    /// <summary>The socket with this file is in one of two further dumps, or they could not be made.</summary>
    public bool StillListed(uint inode, HostDevice device)
    {
        try
        {
            _again ??= [.. Once().Concat(Once())
                .Where(socket => socket.FileInode is not null && socket.FileDevice is not null)
                .Select(socket => (socket.FileInode!.Value, socket.FileDevice!.Value))];
        }
        catch (SandboxStartException)
        {
            return true;
        }

        return _again.Contains((inode, device));
    }

    private IReadOnlyList<DiagSocket> Once()
    {
        uint sequence = nextSequence();
        try
        {
            return UnixDiag.Parse(dump(UnixDiag.Request(sequence)), sequence);
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            throw new SandboxStartException(SandboxReasons.HostSocketUnsafe, failure);
        }
    }

    private static string Key(DiagSocket socket) =>
        string.Join(
            '|',
            socket.IsAbstract ? "a" : "p",
            socket.Name is null ? "-" : Encoding.Latin1.GetString(socket.Name),
            socket.FileInode?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "-",
            socket.FileDevice?.ToString() ?? "-");
}
