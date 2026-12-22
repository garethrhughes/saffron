using System.Text;
using Saffron.Core.Commands;

namespace Saffron.Sandbox;

/// <summary>
/// The host's Unix sockets for one command, from <c>NETLINK_SOCK_DIAG</c> dumps (feature 0023, infosec F-4). One dump is not
/// a single moment across its datagrams: a socket can move between parts of the list while it is read and be missed. So the
/// sockets listed are those of two dumps together, and a socket is taken to have closed only when two further dumps both
/// leave it out, and still to be open only by two made after it was looked for. A dump that cannot be made or read refuses the
/// command; a further one that cannot leaves the socket listed.
/// </summary>
internal sealed class SocketDumps(Func<byte[], IReadOnlyList<byte[]>> dump, Func<uint> nextSequence)
{
    private HashSet<(uint Socket, uint? File, HostDevice? Device)>? _again;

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

    /// <summary>
    /// This socket is in one of two further dumps, or they could not be made. It is known by its own inode and its file's, not by
    /// its file's alone (issue #63): a file system gives a removed file's number to the next one made, so another program's new
    /// socket was taken for one that had closed. A further dump made for an earlier socket proves only that one is gone: what it
    /// still lists may have closed since, so it is looked for again.
    /// </summary>
    public bool StillListed(DiagSocket socket)
    {
        ArgumentNullException.ThrowIfNull(socket);
        (uint, uint?, HostDevice?) one = (socket.SocketInode, socket.FileInode, socket.FileDevice);
        if (_again is not null && !_again.Contains(one))
        {
            return false;
        }

        try
        {
            _again = [.. Once().Concat(Once()).Select(listed => (listed.SocketInode, listed.FileInode, listed.FileDevice))];
        }
        catch (SandboxStartException)
        {
            return true;
        }

        return _again.Contains(one);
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
